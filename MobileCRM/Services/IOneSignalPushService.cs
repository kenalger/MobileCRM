namespace MobileCRM.Services;

public class OneSignalMessage
{
    public string ExternalUserId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public Dictionary<string, string>? Data { get; set; }
}

public interface IOneSignalPushService
{
    Task SendAsync(IEnumerable<OneSignalMessage> messages);
}
