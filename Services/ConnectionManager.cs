using System.Collections.Concurrent;

namespace PrivateChat.Api.Services;

public interface IConnectionManager
{
    void AddConnection(string mobileNumber, string connectionId);
    void RemoveConnection(string connectionId);
    string? GetConnectionId(string mobileNumber);
    string? GetMobileNumber(string connectionId);
    bool IsOnline(string mobileNumber);
    IReadOnlyCollection<string> GetOnlineNumbers();
    void SetDeviceToken(string mobileNumber, string token);
    string? GetDeviceToken(string mobileNumber);
    void RemoveDeviceToken(string mobileNumber);
}

/// <summary>
/// In-memory connection and device-token map. Nothing is persisted.
/// </summary>
public class ConnectionManager : IConnectionManager
{
    private readonly ConcurrentDictionary<string, string> _numberToConnection = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _connectionToNumber = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _deviceTokens = new(StringComparer.Ordinal);
    private readonly ILogger<ConnectionManager> _logger;

    public ConnectionManager(ILogger<ConnectionManager> logger)
    {
        _logger = logger;
    }

    public void AddConnection(string mobileNumber, string connectionId)
    {
        if (_numberToConnection.TryGetValue(mobileNumber, out var existing) &&
            !string.Equals(existing, connectionId, StringComparison.Ordinal))
        {
            _connectionToNumber.TryRemove(existing, out _);
            _logger.LogInformation("Replacing previous connection for {MobileNumber}", mobileNumber);
        }

        _numberToConnection[mobileNumber] = connectionId;
        _connectionToNumber[connectionId] = mobileNumber;
        _logger.LogInformation("Connected {MobileNumber} with connection {ConnectionId}", mobileNumber, connectionId);
    }

    public void RemoveConnection(string connectionId)
    {
        if (_connectionToNumber.TryRemove(connectionId, out var mobileNumber))
        {
            if (_numberToConnection.TryGetValue(mobileNumber, out var current) &&
                string.Equals(current, connectionId, StringComparison.Ordinal))
            {
                _numberToConnection.TryRemove(mobileNumber, out _);
            }

            _logger.LogInformation("Disconnected {MobileNumber} connection {ConnectionId}", mobileNumber, connectionId);
        }
    }

    public string? GetConnectionId(string mobileNumber) =>
        _numberToConnection.TryGetValue(mobileNumber, out var id) ? id : null;

    public string? GetMobileNumber(string connectionId) =>
        _connectionToNumber.TryGetValue(connectionId, out var number) ? number : null;

    public bool IsOnline(string mobileNumber) =>
        _numberToConnection.ContainsKey(mobileNumber);

    public IReadOnlyCollection<string> GetOnlineNumbers() =>
        _numberToConnection.Keys.ToArray();

    public void SetDeviceToken(string mobileNumber, string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        _deviceTokens[mobileNumber] = token;
        _logger.LogInformation("Registered device token for {MobileNumber}", mobileNumber);
    }

    public string? GetDeviceToken(string mobileNumber) =>
        _deviceTokens.TryGetValue(mobileNumber, out var token) ? token : null;

    public void RemoveDeviceToken(string mobileNumber) =>
        _deviceTokens.TryRemove(mobileNumber, out _);
}
