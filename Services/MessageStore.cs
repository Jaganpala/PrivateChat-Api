using System.Collections.Concurrent;
using PrivateChat.Api.Models;

namespace PrivateChat.Api.Services;

public interface IMessageStore
{
    void Add(ChatMessage message, bool queueForOfflineDelivery);
    IReadOnlyList<ChatMessage> GetConversation(string conversationId, int limit = 200);
    IReadOnlyList<ChatMessage> TakePendingFor(string receiverNumber);
    void MarkStatus(string messageId, string status);
}

/// <summary>
/// In-memory conversation history + per-user pending delivery queue.
/// Messages remain available while the API process is running.
/// </summary>
public class MessageStore : IMessageStore
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<ChatMessage>> _conversations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentQueue<ChatMessage>> _pendingByReceiver = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ChatMessage> _byId = new(StringComparer.Ordinal);
    private readonly object _trimLock = new();
    private const int MaxMessagesPerConversation = 500;

    public void Add(ChatMessage message, bool queueForOfflineDelivery)
    {
        _byId[message.MessageId] = message;

        var conversationId = BuildConversationId(message.SenderNumber, message.ReceiverNumber);
        var queue = _conversations.GetOrAdd(conversationId, _ => new ConcurrentQueue<ChatMessage>());
        queue.Enqueue(message);
        Trim(queue);

        if (queueForOfflineDelivery)
        {
            var pending = _pendingByReceiver.GetOrAdd(message.ReceiverNumber, _ => new ConcurrentQueue<ChatMessage>());
            pending.Enqueue(message);
        }
    }

    public IReadOnlyList<ChatMessage> GetConversation(string conversationId, int limit = 200)
    {
        if (!_conversations.TryGetValue(conversationId, out var queue))
        {
            return Array.Empty<ChatMessage>();
        }

        return queue
            .OrderBy(m => m.Timestamp)
            .TakeLast(Math.Max(1, limit))
            .ToList();
    }

    public IReadOnlyList<ChatMessage> TakePendingFor(string receiverNumber)
    {
        if (!_pendingByReceiver.TryGetValue(receiverNumber, out var queue))
        {
            return Array.Empty<ChatMessage>();
        }

        var pending = new List<ChatMessage>();
        while (queue.TryDequeue(out var message))
        {
            pending.Add(message);
        }

        return pending
            .OrderBy(m => m.Timestamp)
            .ToList();
    }

    public void MarkStatus(string messageId, string status)
    {
        if (_byId.TryGetValue(messageId, out var message))
        {
            message.Status = status;
        }
    }

    private void Trim(ConcurrentQueue<ChatMessage> queue)
    {
        if (queue.Count <= MaxMessagesPerConversation)
        {
            return;
        }

        lock (_trimLock)
        {
            while (queue.Count > MaxMessagesPerConversation && queue.TryDequeue(out var removed))
            {
                _byId.TryRemove(removed.MessageId, out _);
            }
        }
    }

    public static string BuildConversationId(string a, string b)
    {
        var first = string.CompareOrdinal(a, b) <= 0 ? a : b;
        var second = string.CompareOrdinal(a, b) <= 0 ? b : a;
        return $"{first}_{second}";
    }
}
