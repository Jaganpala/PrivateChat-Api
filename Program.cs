using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using PrivateChat.Api.Configuration;
using PrivateChat.Api.Hubs;
using PrivateChat.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// Render (and most PaaS) inject PORT. Bind to all interfaces.
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

builder.Services.Configure<PrivateChatOptions>(
    builder.Configuration.GetSection(PrivateChatOptions.SectionName));
builder.Services.Configure<FcmOptions>(
    builder.Configuration.GetSection(FcmOptions.SectionName));

builder.Services.AddSingleton<IPrivateChatAuthorizationService, PrivateChatAuthorizationService>();
builder.Services.AddSingleton<IConnectionManager, ConnectionManager>();
builder.Services.AddSingleton<IMessageStore, MessageStore>();
builder.Services.AddSingleton<IPushNotificationService, PushNotificationService>();

builder.Services.AddHttpClient("fcm");
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
    options.MaximumReceiveMessageSize = 64 * 1024;
}).AddJsonProtocol(options =>
{
    options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("PrivateChatCors", policy =>
    {
        policy
            .AllowAnyHeader()
            .AllowAnyMethod()
            .SetIsOriginAllowed(_ => true)
            .AllowCredentials();
    });
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("validate", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

var app = builder.Build();

// Enable Swagger in all environments so LAN/production hosts can open /swagger.
app.UseSwagger();
app.UseSwaggerUI();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}
app.UseCors("PrivateChatCors");
app.UseRateLimiter();
app.UseWebSockets();
app.UseRouting();
app.MapControllers();
app.MapHub<ChatHub>(ChatHub.HubPath);
app.MapGet("/", () => Results.Ok(new
{
    name = "Private Chat API",
    hub = ChatHub.HubPath,
    message = "Private chat with offline queue and push alerts."
}));

app.Run();
