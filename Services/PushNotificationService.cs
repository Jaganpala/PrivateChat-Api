using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PrivateChat.Api.Configuration;

namespace PrivateChat.Api.Services;

public interface IPushNotificationService
{
    Task SendNewMessageAlertAsync(string receiverNumber, string senderNumber, CancellationToken cancellationToken = default);
}

/// <summary>
/// Sends minimal FCM alerts via HTTP v1. Does not include message body content.
/// Requires Fcm:Enabled=true and a service account JSON path.
/// </summary>
public class PushNotificationService : IPushNotificationService
{
    private readonly IConnectionManager _connections;
    private readonly FcmOptions _options;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<PushNotificationService> _logger;
    private string? _cachedAccessToken;
    private DateTime _tokenExpiryUtc = DateTime.MinValue;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    public PushNotificationService(
        IConnectionManager connections,
        IOptions<FcmOptions> options,
        IHttpClientFactory httpClientFactory,
        ILogger<PushNotificationService> logger)
    {
        _connections = connections;
        _options = options.Value;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task SendNewMessageAlertAsync(
        string receiverNumber,
        string senderNumber,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return;
        }

        var token = _connections.GetDeviceToken(receiverNumber);
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogDebug("No FCM device token for {Receiver}", receiverNumber);
            return;
        }

        try
        {
            var accessToken = await GetAccessTokenAsync(cancellationToken);
            if (string.IsNullOrEmpty(accessToken) || string.IsNullOrWhiteSpace(_options.ProjectId))
            {
                _logger.LogWarning("FCM is enabled but access token or ProjectId is missing.");
                return;
            }

            var payload = new
            {
                message = new
                {
                    token,
                    notification = new
                    {
                        title = "New Message",
                        body = $"{senderNumber} sent you a message"
                    },
                    data = new Dictionary<string, string>
                    {
                        ["type"] = "new_message",
                        ["senderNumber"] = senderNumber
                    },
                    android = new
                    {
                        priority = "high"
                    },
                    apns = new
                    {
                        headers = new Dictionary<string, string>
                        {
                            ["apns-priority"] = "10"
                        },
                        payload = new
                        {
                            aps = new
                            {
                                sound = "default",
                                badge = 1
                            }
                        }
                    }
                }
            };

            var client = _httpClientFactory.CreateClient("fcm");
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"https://fcm.googleapis.com/v1/projects/{_options.ProjectId}/messages:send");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning("FCM send failed ({Status}): {Body}", response.StatusCode, body);
            }
            else
            {
                _logger.LogInformation("FCM alert sent to {Receiver}", receiverNumber);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send FCM alert to {Receiver}", receiverNumber);
        }
    }

    private async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(_cachedAccessToken) && DateTime.UtcNow < _tokenExpiryUtc.AddMinutes(-2))
        {
            return _cachedAccessToken;
        }

        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (!string.IsNullOrEmpty(_cachedAccessToken) && DateTime.UtcNow < _tokenExpiryUtc.AddMinutes(-2))
            {
                return _cachedAccessToken;
            }

            if (string.IsNullOrWhiteSpace(_options.ServiceAccountPath) ||
                !File.Exists(_options.ServiceAccountPath))
            {
                _logger.LogWarning("FCM service account file not found at {Path}", _options.ServiceAccountPath);
                return null;
            }

            var json = await File.ReadAllTextAsync(_options.ServiceAccountPath, cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var clientEmail = root.GetProperty("client_email").GetString();
            var privateKey = root.GetProperty("private_key").GetString();
            if (string.IsNullOrEmpty(clientEmail) || string.IsNullOrEmpty(privateKey))
            {
                return null;
            }

            var now = DateTimeOffset.UtcNow;
            var header = Base64Url(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"));
            var claimSet = Base64Url(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                iss = clientEmail,
                scope = "https://www.googleapis.com/auth/firebase.messaging",
                aud = "https://oauth2.googleapis.com/token",
                iat = now.ToUnixTimeSeconds(),
                exp = now.AddHours(1).ToUnixTimeSeconds()
            })));

            var unsigned = $"{header}.{claimSet}";
            var signature = SignRs256(unsigned, privateKey);
            var jwt = $"{unsigned}.{signature}";

            var client = _httpClientFactory.CreateClient("fcm");
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = jwt
            });

            using var response = await client.PostAsync("https://oauth2.googleapis.com/token", content, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Failed to obtain FCM access token: {Body}", responseBody);
                return null;
            }

            using var tokenDoc = JsonDocument.Parse(responseBody);
            _cachedAccessToken = tokenDoc.RootElement.GetProperty("access_token").GetString();
            var expiresIn = tokenDoc.RootElement.TryGetProperty("expires_in", out var expEl)
                ? expEl.GetInt32()
                : 3600;
            _tokenExpiryUtc = DateTime.UtcNow.AddSeconds(expiresIn);
            return _cachedAccessToken;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private static string SignRs256(string data, string pemPrivateKey)
    {
        var key = pemPrivateKey
            .Replace("-----BEGIN PRIVATE KEY-----", string.Empty)
            .Replace("-----END PRIVATE KEY-----", string.Empty)
            .Replace("\\n", string.Empty)
            .Replace("\n", string.Empty)
            .Replace("\r", string.Empty)
            .Trim();

        var keyBytes = Convert.FromBase64String(key);
        using var rsa = RSA.Create();
        rsa.ImportPkcs8PrivateKey(keyBytes, out _);
        var signature = rsa.SignData(Encoding.UTF8.GetBytes(data), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return Base64Url(signature);
    }

    private static string Base64Url(byte[] input) =>
        Convert.ToBase64String(input).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
