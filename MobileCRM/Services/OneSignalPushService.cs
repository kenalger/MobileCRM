using System.Text;
using System.Text.Json;

namespace MobileCRM.Services;

public class OneSignalPushService : IOneSignalPushService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<OneSignalPushService> _logger;

    public OneSignalPushService(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<OneSignalPushService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task SendAsync(IEnumerable<OneSignalMessage> messages)
    {
        var messageList = messages.ToList();
        if (messageList.Count == 0) return;

        var appId = _configuration["OneSignal:AppId"];
        var apiKey = _configuration["OneSignal:RestApiKey"];

        if (string.IsNullOrEmpty(appId) || string.IsNullOrEmpty(apiKey))
        {
            _logger.LogWarning("OneSignal AppId or RestApiKey not configured — skipping push");
            return;
        }

        // Group messages by external user ID to batch where possible
        foreach (var msg in messageList)
        {
            try
            {
                await SendSingleAsync(appId, apiKey, msg);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send OneSignal push to user {UserId}", msg.ExternalUserId);
            }
        }
    }

    private async Task SendSingleAsync(string appId, string apiKey, OneSignalMessage msg)
    {
        var client = _httpClientFactory.CreateClient();

        var payload = new
        {
            app_id = appId,
            include_aliases = new { external_id = new[] { msg.ExternalUserId } },
            target_channel = "push",
            headings = new { en = msg.Title },
            contents = new { en = msg.Body },
            data = msg.Data,
        };

        var json = JsonSerializer.Serialize(payload);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var request = new HttpRequestMessage(HttpMethod.Post, "https://api.onesignal.com/notifications")
        {
            Content = content,
        };
        request.Headers.Add("Authorization", $"Key {apiKey}");

        var response = await client.SendAsync(request);
        var responseBody = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning(
                "OneSignal push failed: {StatusCode} - {Body}",
                response.StatusCode, responseBody);
        }
    }
}
