namespace MobileCRM.Services;

public interface IGeminiService
{
    Task<string> GenerateWeeklyInsightsAsync(string reportData);
}
