namespace MobileCRM.Services;

public interface IEmailService
{
    Task SendPasswordResetCodeAsync(string toEmail, string firstName, string code);
    Task SendWeeklyReportAsync(List<(string Email, string FirstName)> recipients, string subject, string htmlBody);
    Task SendEmailVerificationAsync(string toEmail, string firstName, string verificationUrl);
    Task SendAccountEnableCodeAsync(string toEmail, string firstName, string code);
}
