namespace PrivateChat.Api.Models;

public class ChatMessage
{
    public string MessageId { get; set; } = Guid.NewGuid().ToString();
    public string SenderNumber { get; set; } = string.Empty;
    public string ReceiverNumber { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public string Status { get; set; } = "sent";
}

public class ValidateNumberRequest
{
    public string MobileNumber { get; set; } = string.Empty;
}

public class ValidateNumberResponse
{
    public bool Success { get; set; }
    public bool Authorized { get; set; }
    public string? MobileNumber { get; set; }
    public string? ChatWith { get; set; }
    public string? ConversationId { get; set; }
    public string? Message { get; set; }
}

public class SendMessageRequest
{
    public string SenderNumber { get; set; } = string.Empty;
    public string ReceiverNumber { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

public class SendMessageResult
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public ChatMessage? Message { get; set; }
    public bool Delivered { get; set; }
}

public class RegisterDeviceRequest
{
    public string MobileNumber { get; set; } = string.Empty;
    public string DeviceToken { get; set; } = string.Empty;
    public string Platform { get; set; } = "android";
}

public class PartnerStatusResponse
{
    public string MobileNumber { get; set; } = string.Empty;
    public string PartnerNumber { get; set; } = string.Empty;
    public bool PartnerOnline { get; set; }
    public string Status { get; set; } = "Offline";
}

public class ConnectRequest
{
    public string MobileNumber { get; set; } = string.Empty;
}

public class ApiErrorResponse
{
    public bool Success { get; set; } = false;
    public string Message { get; set; } = string.Empty;
}
