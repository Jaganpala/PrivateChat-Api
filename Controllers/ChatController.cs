using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PrivateChat.Api.Models;
using PrivateChat.Api.Services;

namespace PrivateChat.Api.Controllers;

[ApiController]
[Route("api/chat")]
public class ChatController : ControllerBase
{
    private readonly IPrivateChatAuthorizationService _auth;
    private readonly IConnectionManager _connections;
    private readonly ILogger<ChatController> _logger;

    public ChatController(
        IPrivateChatAuthorizationService auth,
        IConnectionManager connections,
        ILogger<ChatController> logger)
    {
        _auth = auth;
        _connections = connections;
        _logger = logger;
    }

    /// <summary>
    /// Validates an authorized mobile number. Does not create accounts.
    /// </summary>
    [HttpPost("validate-number")]
    [EnableRateLimiting("validate")]
    public ActionResult<ValidateNumberResponse> ValidateNumber([FromBody] ValidateNumberRequest request)
    {
        var number = _auth.Normalize(request.MobileNumber);
        if (number is null || !_auth.IsAuthorized(number))
        {
            _logger.LogWarning("Unauthorized number validation attempt.");
            return Unauthorized(new ValidateNumberResponse
            {
                Success = false,
                Authorized = false,
                Message = "This mobile number is not authorized to access this application."
            });
        }

        return Ok(new ValidateNumberResponse
        {
            Success = true,
            Authorized = true,
            MobileNumber = number,
            ChatWith = _auth.GetChatPartner(number),
            ConversationId = _auth.ConversationId
        });
    }

    /// <summary>
    /// Lightweight handshake confirming the number may connect to SignalR.
    /// </summary>
    [HttpPost("connect")]
    public ActionResult Connect([FromBody] ConnectRequest request)
    {
        var number = _auth.Normalize(request.MobileNumber);
        if (number is null || !_auth.IsAuthorized(number))
        {
            return Unauthorized(new ApiErrorResponse
            {
                Message = "This mobile number is not authorized."
            });
        }

        return Ok(new
        {
            success = true,
            mobileNumber = number,
            chatWith = _auth.GetChatPartner(number),
            conversationId = _auth.ConversationId,
            hubPath = "/chatHub",
            partnerOnline = _connections.IsOnline(_auth.GetChatPartner(number)!)
        });
    }

    /// <summary>
    /// Returns whether the chat partner is currently connected.
    /// </summary>
    [HttpGet("status")]
    public ActionResult<PartnerStatusResponse> Status([FromQuery] string mobileNumber)
    {
        var number = _auth.Normalize(mobileNumber);
        if (number is null || !_auth.IsAuthorized(number))
        {
            return Unauthorized(new ApiErrorResponse
            {
                Message = "This mobile number is not authorized."
            });
        }

        var partner = _auth.GetChatPartner(number)!;
        var online = _connections.IsOnline(partner);
        return Ok(new PartnerStatusResponse
        {
            MobileNumber = number,
            PartnerNumber = partner,
            PartnerOnline = online,
            Status = online ? "Online" : "Offline"
        });
    }

    /// <summary>
    /// Registers an FCM/APNs device token in memory for background alerts.
    /// Tokens are not permanently stored.
    /// </summary>
    [HttpPost("register-device")]
    public ActionResult RegisterDevice([FromBody] RegisterDeviceRequest request)
    {
        var number = _auth.Normalize(request.MobileNumber);
        if (number is null || !_auth.IsAuthorized(number))
        {
            return Unauthorized(new ApiErrorResponse
            {
                Message = "This mobile number is not authorized."
            });
        }

        if (string.IsNullOrWhiteSpace(request.DeviceToken))
        {
            return BadRequest(new ApiErrorResponse { Message = "Device token is required." });
        }

        _connections.SetDeviceToken(number, request.DeviceToken.Trim());
        return Ok(new { success = true });
    }
}
