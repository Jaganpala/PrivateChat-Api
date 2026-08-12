using Microsoft.Extensions.Options;
using PrivateChat.Api.Configuration;

namespace PrivateChat.Api.Services;

public interface IPrivateChatAuthorizationService
{
    bool IsAuthorized(string? mobileNumber);
    string? Normalize(string? mobileNumber);
    string? GetChatPartner(string mobileNumber);
    string ConversationId { get; }
    int MaxMessageLength { get; }
    (bool Ok, string? Error) ValidatePair(string? sender, string? receiver);
    (bool Ok, string? Error) ValidateMessageContent(string? message);
}

public class PrivateChatAuthorizationService : IPrivateChatAuthorizationService
{
    private readonly PrivateChatOptions _options;
    private readonly HashSet<string> _authorized;

    public PrivateChatAuthorizationService(IOptions<PrivateChatOptions> options)
    {
        _options = options.Value;
        _authorized = new HashSet<string>(StringComparer.Ordinal)
        {
            Normalize(_options.User1)!,
            Normalize(_options.User2)!
        };
    }

    public string ConversationId => _options.ConversationId;
    public int MaxMessageLength => _options.MaxMessageLength;

    public string? Normalize(string? mobileNumber)
    {
        if (string.IsNullOrWhiteSpace(mobileNumber))
        {
            return null;
        }

        var digits = new string(mobileNumber.Where(char.IsDigit).ToArray());
        return string.IsNullOrEmpty(digits) ? null : digits;
    }

    public bool IsAuthorized(string? mobileNumber)
    {
        var normalized = Normalize(mobileNumber);
        return normalized is not null && _authorized.Contains(normalized);
    }

    public string? GetChatPartner(string mobileNumber)
    {
        var normalized = Normalize(mobileNumber);
        if (normalized is null || !_authorized.Contains(normalized))
        {
            return null;
        }

        var user1 = Normalize(_options.User1)!;
        var user2 = Normalize(_options.User2)!;
        return normalized == user1 ? user2 : user1;
    }

    public (bool Ok, string? Error) ValidatePair(string? sender, string? receiver)
    {
        var s = Normalize(sender);
        var r = Normalize(receiver);

        if (s is null || !_authorized.Contains(s))
        {
            return (false, "Sender is not authorized.");
        }

        if (r is null || !_authorized.Contains(r))
        {
            return (false, "Receiver is not authorized.");
        }

        if (s == r)
        {
            return (false, "Sender and receiver must be different.");
        }

        var user1 = Normalize(_options.User1)!;
        var user2 = Normalize(_options.User2)!;
        var valid =
            (s == user1 && r == user2) ||
            (s == user2 && r == user1);

        if (!valid)
        {
            return (false, "Unauthorized sender/receiver combination.");
        }

        return (true, null);
    }

    public (bool Ok, string? Error) ValidateMessageContent(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return (false, "Please enter a message.");
        }

        if (message.Length > MaxMessageLength)
        {
            return (false, $"Message exceeds maximum length of {MaxMessageLength} characters.");
        }

        return (true, null);
    }
}
