using System.Text;
using System.Text.Json;

namespace MobileCRM.Services;

public class GeminiService : IGeminiService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<GeminiService> _logger;
    private string? _cachedPromptTemplate;

    public GeminiService(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<GeminiService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<string> GenerateWeeklyInsightsAsync(string reportData)
    {
        var apiKey = _configuration["GeminiSettings:ApiKey"];
        var model = _configuration["GeminiSettings:ProModel"] ?? "gemini-1.5-pro";

        if (string.IsNullOrWhiteSpace(apiKey))
            return "Gemini API key is not configured.";

        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={apiKey}";

        var promptTemplate = await LoadPromptTemplateAsync();
        var prompt = promptTemplate + "\n\n--- WEEKLY CRM DATA ---\n" + reportData;

        var requestBody = new
        {
            contents = new[]
            {
                new
                {
                    parts = new[]
                    {
                        new { text = prompt }
                    }
                }
            },
            generationConfig = new
            {
                temperature = 0.3,
                maxOutputTokens = 8192
            }
        };

        try
        {
            var client = _httpClientFactory.CreateClient("Gemini");
            var json = JsonSerializer.Serialize(requestBody);
            var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };

            var response = await client.SendAsync(request);
            var responseBody = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Gemini API error {StatusCode}: {Body}", response.StatusCode, responseBody);
                return $"Gemini API error: {response.StatusCode}";
            }

            using var doc = JsonDocument.Parse(responseBody);
            var text = doc.RootElement
                .GetProperty("candidates")[0]
                .GetProperty("content")
                .GetProperty("parts")[0]
                .GetProperty("text")
                .GetString();

            return text ?? "No insights generated.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to call Gemini API");
            return $"Failed to generate insights: {ex.Message}";
        }
    }

    private async Task<string> LoadPromptTemplateAsync()
    {
        if (_cachedPromptTemplate != null)
            return _cachedPromptTemplate;

        var templatePath = Path.Combine(AppContext.BaseDirectory, "Templates", "WeeklyReportPrompt.md");

        if (!File.Exists(templatePath))
        {
            _logger.LogWarning("Prompt template not found at {Path}, using fallback", templatePath);
            return "You are a senior sales operations analyst. Analyze the following weekly CRM data and produce a professional executive summary report in markdown.";
        }

        _cachedPromptTemplate = await File.ReadAllTextAsync(templatePath);
        _logger.LogInformation("Loaded prompt template from {Path} ({Length} chars)", templatePath, _cachedPromptTemplate.Length);
        return _cachedPromptTemplate;
    }
}
