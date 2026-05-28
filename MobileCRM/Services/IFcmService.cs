namespace MobileCRM.Services;

public interface IFcmService
{
    /// <summary>Subscribe a device token to a topic.</summary>
    Task SubscribeToTopicAsync(string token, string topic);

    /// <summary>Unsubscribe a device token from a topic.</summary>
    Task UnsubscribeFromTopicAsync(string token, string topic);

    /// <summary>Send a notification to all subscribers of a topic.</summary>
    Task SendToTopicAsync(string topic, string title, string body, Dictionary<string, string>? data = null);

    /// <summary>Send a notification to a specific device token.</summary>
    Task SendToTokenAsync(string token, string title, string body, Dictionary<string, string>? data = null);
}
