using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using PrivateChat.Api.Models;
using PrivateChat.Api.Services;

namespace PrivateChat.Api.Hubs;

[AllowAnonymous]
public class ChatHub : Hub
{
    public const string HubPath = "/chatHub";

    private readonly IPrivateChatAuthorizationService _auth;
    private readonly IConnectionManager _connections;
    private readonly IMessageStore _messages;
    private readonly IPushNotificationService _push;
    private readonly ILogger<ChatHub> _logger;

    public ChatHub(
        IPrivateChatAuthorizationService auth,
        IConnectionManager connections,
        IMessageStore messages,
        IPushNotificationService push,
        ILogger<ChatHub> logger)
    {
        _auth = auth;
        _connections = connections;
        _messages = messages;
        _push = push;
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext();
        var mobileNumber = _auth.Normalize(
            http?.Request.Query["mobileNumber"].FirstOrDefault()
            ?? http?.Request.Headers["X-Mobile-Number"].FirstOrDefault());

        if (mobileNumber is null || !_auth.IsAuthorized(mobileNumber))
        {
            _logger.LogWarning("Rejected unauthorized SignalR connection attempt.");
            Context.Abort();
            return;
        }

        Context.Items["MobileNumber"] = mobileNumber;
        _connections.AddConnection(mobileNumber, Context.ConnectionId);
        await Groups.AddToGroupAsync(Context.ConnectionId, _auth.ConversationId);

        var partner = _auth.GetChatPartner(mobileNumber);

        await Clients.Caller.SendAsync("ConnectionReady", new
        {
            mobileNumber,
            conversationId = _auth.ConversationId,
            partnerNumber = partner
        });

        // Mark previously queued offline messages as delivered and notify senders.
        var pending = _messages.TakePendingFor(mobileNumber);
        foreach (var message in pending)
        {
            message.Status = "delivered";
            _messages.MarkStatus(message.MessageId, "delivered");

            var senderConnection = _connections.GetConnectionId(message.SenderNumber);
            if (senderConnection is not null)
            {
                await Clients.Client(senderConnection).SendAsync("MessageStatusUpdated", new
                {
                    messageId = message.MessageId,
                    status = "delivered"
                });
            }
        }

        // Sync conversation so messages sent while offline appear when the app opens.
        var historyKey = partner is null
            ? _auth.ConversationId
            : MessageStore.BuildConversationId(mobileNumber, partner);
        var history = _messages.GetConversation(historyKey);
        if (history.Count > 0)
        {
            await Clients.Caller.SendAsync("ConversationHistory", history);
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _connections.RemoveConnection(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    public async Task<object> SendMessage(SendMessageRequest request)
    {
        var authenticated = GetAuthenticatedNumber();
        if (authenticated is null)
        {
            return Fail("Unauthorized connection.");
        }

        var sender = authenticated;
        var receiver = _auth.Normalize(request.ReceiverNumber);

        var pair = _auth.ValidatePair(sender, receiver);
        if (!pair.Ok)
        {
            _logger.LogWarning("SendMessage rejected for {Sender}: {Error}", sender, pair.Error);
            return Fail(pair.Error!);
        }

        var content = _auth.ValidateMessageContent(request.Message);
        if (!content.Ok)
        {
            return Fail(content.Error!);
        }

        var expectedPartner = _auth.GetChatPartner(sender);
        if (!string.Equals(receiver, expectedPartner, StringComparison.Ordinal))
        {
            return Fail("Unauthorized sender/receiver combination.");
        }

        var receiverConnectionId = _connections.GetConnectionId(receiver!);
        var partnerOnline = receiverConnectionId is not null;

        var message = new ChatMessage
        {
            MessageId = Guid.NewGuid().ToString(),
            SenderNumber = sender,
            ReceiverNumber = receiver!,
            Message = request.Message.Trim(),
            Timestamp = DateTime.UtcNow,
            Status = partnerOnline ? "delivered" : "sent"
        };

        _messages.Add(message, queueForOfflineDelivery: !partnerOnline);

        if (partnerOnline)
        {
            await Clients.Client(receiverConnectionId!).SendAsync("ReceiveMessage", message);
            await Clients.Caller.SendAsync("MessageStatusUpdated", new
            {
                messageId = message.MessageId,
                status = "delivered"
            });
        }
        else
        {
            _logger.LogInformation(
                "Queued message {MessageId} for offline receiver {Receiver}",
                message.MessageId,
                receiver);
        }

        // Always notify the opposite number (works even if app is closed).
        _ = _push.SendNewMessageAlertAsync(receiver!, sender);

        return new
        {
            success = true,
            delivered = partnerOnline,
            queued = !partnerOnline,
            message
        };
    }

    public async Task Typing()
    {
        await NotifyPartner("Typing");
    }

    public async Task StopTyping()
    {
        await NotifyPartner("StopTyping");
    }

    public async Task MarkRead(string messageId)
    {
        var authenticated = GetAuthenticatedNumber();
        if (authenticated is null || string.IsNullOrWhiteSpace(messageId))
        {
            return;
        }

        _messages.MarkStatus(messageId, "read");

        var partner = _auth.GetChatPartner(authenticated);
        if (partner is null)
        {
            return;
        }

        var partnerConnection = _connections.GetConnectionId(partner);
        if (partnerConnection is null)
        {
            return;
        }

        await Clients.Client(partnerConnection).SendAsync("MessageStatusUpdated", new
        {
            messageId,
            status = "read"
        });
    }

    public Task RegisterDeviceToken(string deviceToken, string platform = "android")
    {
        var authenticated = GetAuthenticatedNumber();
        if (authenticated is null || string.IsNullOrWhiteSpace(deviceToken))
        {
            return Task.CompletedTask;
        }

        _connections.SetDeviceToken(authenticated, deviceToken.Trim());
        _logger.LogInformation("Device token registered via hub for {Mobile} ({Platform})", authenticated, platform);
        return Task.CompletedTask;
    }

    private async Task NotifyPartner(string eventName)
    {
        var authenticated = GetAuthenticatedNumber();
        if (authenticated is null)
        {
            return;
        }

        var partner = _auth.GetChatPartner(authenticated);
        if (partner is null)
        {
            return;
        }

        var partnerConnection = _connections.GetConnectionId(partner);
        if (partnerConnection is null)
        {
            return;
        }

        await Clients.Client(partnerConnection).SendAsync(eventName, new
        {
            mobileNumber = authenticated
        });
    }

    private string? GetAuthenticatedNumber()
    {
        if (Context.Items.TryGetValue("MobileNumber", out var value) && value is string number)
        {
            return number;
        }

        return _connections.GetMobileNumber(Context.ConnectionId);
    }

    private static object Fail(string error) => new
    {
        success = false,
        delivered = false,
        queued = false,
        error
    };
}
