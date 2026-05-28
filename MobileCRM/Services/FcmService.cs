using FirebaseAdmin;
using FirebaseAdmin.Messaging;

namespace MobileCRM.Services;

public class FcmService : IFcmService
{
    private readonly ILogger<FcmService> _logger;
    private readonly bool _isInitialized;

    public FcmService(ILogger<FcmService> logger)
    {
        _logger = logger;
        _isInitialized = FirebaseApp.DefaultInstance != null;
        if (!_isInitialized)
            _logger.LogWarning("Firebase is not initialized — FCM calls will be skipped.");
    }

    public async Task SubscribeToTopicAsync(string token, string topic)
    {
        if (!_isInitialized) return;

        var response = await FirebaseMessaging.DefaultInstance
            .SubscribeToTopicAsync(new[] { token }, topic);

        _logger.LogInformation("FCM subscribe to '{Topic}': {Success} success, {Fail} errors",
            topic, response.SuccessCount, response.FailureCount);
    }

    public async Task UnsubscribeFromTopicAsync(string token, string topic)
    {
        if (!_isInitialized) return;

        var response = await FirebaseMessaging.DefaultInstance
            .UnsubscribeFromTopicAsync(new[] { token }, topic);

        _logger.LogInformation("FCM unsubscribe from '{Topic}': {Success} success, {Fail} errors",
            topic, response.SuccessCount, response.FailureCount);
    }

    public async Task SendToTopicAsync(
        string topic, string title, string body, Dictionary<string, string>? data = null)
    {
        if (!_isInitialized)
        {
            _logger.LogWarning("FCM not initialized — skipping topic notification '{Topic}'", topic);
            return;
        }

        var message = new Message
        {
            Topic = topic,
            Notification = new Notification { Title = title, Body = body },
            Webpush = new WebpushConfig
            {
                Notification = new WebpushNotification
                {
                    Title = title,
                    Body = body,
                    Icon = "/logo192.png",
                },
            },
            Data = data,
        };

        try
        {
            var messageId = await FirebaseMessaging.DefaultInstance.SendAsync(message);
            _logger.LogInformation("FCM sent to topic '{Topic}': {MessageId}", topic, messageId);
        }
        catch (FirebaseMessagingException ex)
        {
            _logger.LogError(ex, "FCM send to topic '{Topic}' failed", topic);
        }
    }

    public async Task SendToTokenAsync(
        string token, string title, string body, Dictionary<string, string>? data = null)
    {
        if (!_isInitialized) return;

        var message = new Message
        {
            Token = token,
            Notification = new Notification { Title = title, Body = body },
            Webpush = new WebpushConfig
            {
                Notification = new WebpushNotification
                {
                    Title = title,
                    Body = body,
                    Icon = "/logo192.png",
                },
            },
            Data = data,
        };

        try
        {
            var messageId = await FirebaseMessaging.DefaultInstance.SendAsync(message);
            _logger.LogInformation("FCM sent to token: {MessageId}", messageId);
        }
        catch (FirebaseMessagingException ex)
        {
            _logger.LogError(ex, "FCM send to token failed");
        }
    }
}
