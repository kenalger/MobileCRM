using System.Text;
using System.Text.Json;

namespace MobileCRM.Services;

public class ExpoPushService : IExpoPushService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ExpoPushService> _logger;
    private const string ExpoPushUrl = "https://exp.host/--/api/v2/push/send";

    public ExpoPushService(IHttpClientFactory httpClientFactory, ILogger<ExpoPushService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task SendAsync(IEnumerable<ExpoPushMessage> messages)
    {
        var messageList = messages.ToList();
        if (messageList.Count == 0) return;

        try
        {
            var client = _httpClientFactory.CreateClient();

            // Expo accepts batches of push messages
            var payload = messageList.Select(m => new
            {
                to = m.To,
                title = m.Title,
                body = m.Body,
                data = m.Data,
                sound = m.Sound,
            });

            var json = JsonSerializer.Serialize(payload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await client.PostAsync(ExpoPushUrl, content);
            var responseBody = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Expo push failed: {StatusCode} - {Body}",
                    response.StatusCode, responseBody);
            }
        }
        catch (Exception ex)
        {
            // Push failures should never break the app — log and move on
            _logger.LogError(ex, "Failed to send Expo push notifications");
        }
    }
}
