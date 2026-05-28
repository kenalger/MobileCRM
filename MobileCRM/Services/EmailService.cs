using MailKit.Net.Smtp;
using MimeKit;

namespace MobileCRM.Services;

public class EmailService : IEmailService
{
    private readonly IConfiguration _configuration;

    public EmailService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public async Task SendWeeklyReportAsync(List<(string Email, string FirstName)> recipients, string subject, string htmlBody)
    {
        var smtp = _configuration.GetSection("SmtpSettings");

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(smtp["SenderName"], smtp["SenderEmail"]));

        foreach (var (email, firstName) in recipients)
            message.To.Add(new MailboxAddress(firstName, email));

        message.Subject = subject;
        message.Body = new TextPart("html") { Text = htmlBody };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var client = new SmtpClient();
        client.Timeout = 30_000;
        await client.ConnectAsync(smtp["Host"], int.Parse(smtp["Port"]!), MailKit.Security.SecureSocketOptions.StartTls, cts.Token);
        await client.AuthenticateAsync(smtp["SenderEmail"], smtp["Password"], cts.Token);
        await client.SendAsync(message, cts.Token);
        await client.DisconnectAsync(true, cts.Token);
    }

    public async Task SendEmailVerificationAsync(string toEmail, string firstName, string verificationUrl)
    {
        var smtp = _configuration.GetSection("SmtpSettings");

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(smtp["SenderName"], smtp["SenderEmail"]));
        message.To.Add(new MailboxAddress(firstName, toEmail));
        message.Subject = "VANT - Verify your email";

        message.Body = new TextPart("html")
        {
            Text = $@"
            <div style=""font-family: Arial, sans-serif; max-width: 480px; margin: 0 auto; padding: 24px;"">
                <div style=""text-align: center; margin-bottom: 24px;"">
                    <div style=""display: inline-block; background-color: #1F8EAA; border-radius: 10px; padding: 10px 14px;"">
                        <span style=""color: white; font-size: 18px; font-weight: bold;"">VANT</span>
                    </div>
                </div>
                <h2 style=""color: #0f172a; margin-bottom: 8px;"">Verify your email</h2>
                <p style=""color: #6b7280; font-size: 14px; line-height: 1.5;"">
                    Hi {firstName}, thanks for signing up! Please confirm your email address to activate your account.
                </p>
                <div style=""text-align: center; margin: 32px 0;"">
                    <a href=""{verificationUrl}""
                       style=""display: inline-block; background-color: #1F8EAA; color: white; text-decoration: none;
                              font-weight: 600; font-size: 16px; padding: 14px 32px; border-radius: 8px;"">
                        Verify Email
                    </a>
                </div>
                <p style=""color: #6b7280; font-size: 13px; line-height: 1.5;"">
                    This link will expire in <strong>24 hours</strong>. If the button above doesn't work, paste this URL into your browser:
                </p>
                <p style=""color: #374151; font-size: 12px; word-break: break-all;"">{verificationUrl}</p>
                <p style=""color: #6b7280; font-size: 13px; line-height: 1.5;"">
                    If you did not create an account, you can safely ignore this email.
                </p>
                <hr style=""border: none; border-top: 1px solid #E5E7EB; margin: 24px 0;"" />
                <p style=""color: #9CA3AF; font-size: 11px; text-align: center;"">
                    This is an automated message from VANT. Please do not reply.
                </p>
            </div>"
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var client = new SmtpClient();
        client.Timeout = 30_000;
        await client.ConnectAsync(smtp["Host"], int.Parse(smtp["Port"]!), MailKit.Security.SecureSocketOptions.StartTls, cts.Token);
        await client.AuthenticateAsync(smtp["SenderEmail"], smtp["Password"], cts.Token);
        await client.SendAsync(message, cts.Token);
        await client.DisconnectAsync(true, cts.Token);
    }

    public Task SendAccountEnableCodeAsync(string toEmail, string firstName, string code) =>
        SendCodeEmailAsync(
            toEmail,
            firstName,
            code,
            subject: "Account Re-Enable Verification",
            heading: "Re-Enable Your Account",
            intro: $"Hi {firstName}, we received a request to re-enable your account. Use the code below to proceed:");

    public Task SendPasswordResetCodeAsync(string toEmail, string firstName, string code) =>
        SendCodeEmailAsync(
            toEmail,
            firstName,
            code,
            subject: "VANT - Password Reset Code",
            heading: "Password Reset",
            intro: $"Hi {firstName}, we received a request to reset your password. Use the code below to proceed:");

    // Shared code-email rendering — same brand-styled layout used by both
    // password-reset and account-re-enable so they look like one product.
    private async Task SendCodeEmailAsync(
        string toEmail, string firstName, string code,
        string subject, string heading, string intro)
    {
        var smtp = _configuration.GetSection("SmtpSettings");

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(smtp["SenderName"], smtp["SenderEmail"]));
        message.To.Add(new MailboxAddress(firstName, toEmail));
        message.Subject = subject;

        message.Body = new TextPart("html")
        {
            Text = $@"
            <div style=""font-family: Arial, sans-serif; max-width: 480px; margin: 0 auto; padding: 24px;"">
                <div style=""text-align: center; margin-bottom: 24px;"">
                    <div style=""display: inline-block; background-color: #1F8EAA; border-radius: 10px; padding: 10px 14px;"">
                        <span style=""color: white; font-size: 18px; font-weight: bold;"">VANT</span>
                    </div>
                </div>
                <h2 style=""color: #0f172a; margin-bottom: 8px;"">{heading}</h2>
                <p style=""color: #6b7280; font-size: 14px; line-height: 1.5;"">
                    {intro}
                </p>
                <div style=""text-align: center; margin: 24px 0;"">
                    <div style=""display: inline-block; background-color: #EAF7EE; border: 2px solid #5BBB6A; border-radius: 12px; padding: 16px 32px;"">
                        <span style=""font-size: 32px; font-weight: 800; letter-spacing: 8px; color: #1F8EAA;"">{code}</span>
                    </div>
                </div>
                <p style=""color: #6b7280; font-size: 13px; line-height: 1.5;"">
                    This code will expire in <strong>15 minutes</strong>. If you did not request this, you can safely ignore this email.
                </p>
                <hr style=""border: none; border-top: 1px solid #E5E7EB; margin: 24px 0;"" />
                <p style=""color: #9CA3AF; font-size: 11px; text-align: center;"">
                    This is an automated message from VANT. Please do not reply.
                </p>
            </div>"
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var client = new SmtpClient();
        client.Timeout = 30_000;
        await client.ConnectAsync(smtp["Host"], int.Parse(smtp["Port"]!), MailKit.Security.SecureSocketOptions.StartTls, cts.Token);
        await client.AuthenticateAsync(smtp["SenderEmail"], smtp["Password"], cts.Token);
        await client.SendAsync(message, cts.Token);
        await client.DisconnectAsync(true, cts.Token);
    }
}
