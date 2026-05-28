namespace MobileCRM.Services;

public class ExpoPushMessage
{
    public string To { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public object? Data { get; set; }
    public string Sound { get; set; } = "default";
}

public interface IExpoPushService
{
    Task SendAsync(IEnumerable<ExpoPushMessage> messages);
}
