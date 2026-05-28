using Google.Cloud.Firestore;

namespace MobileCRM.Services;

/// <summary>
/// Sends emails by writing documents to a Firestore "mail" collection.
/// Requires the Firebase "Trigger Email from Firestore" extension installed
/// in your Firebase project. The extension watches the collection and
/// delivers emails via your configured SMTP/SendGrid provider.
///
/// Document schema expected by the extension:
///   { to, message: { subject, html }, from? }
/// </summary>
public class FirebaseEmailService : IEmailService
{
    private readonly FirestoreDb _firestore;
    private readonly IConfiguration _configuration;
    private readonly ILogger<FirebaseEmailService> _logger;

    public FirebaseEmailService(
        FirestoreDb firestore,
        IConfiguration configuration,
        ILogger<FirebaseEmailService> logger)
    {
        _firestore = firestore;
        _configuration = configuration;
        _logger = logger;
    }

    public Task SendPasswordResetCodeAsync(string toEmail, string firstName, string code) =>
        SendCodeEmailAsync(
            toEmail,
            firstName,
            code,
            subject: "VANT - Password Reset Code",
            heading: "Password Reset",
            intro: $"Hi {firstName}, we received a request to reset your password. Use the code below to proceed:");

    public Task SendAccountEnableCodeAsync(string toEmail, string firstName, string code) =>
        SendCodeEmailAsync(
            toEmail,
            firstName,
            code,
            subject: "Account Re-Enable Verification",
            heading: "Re-Enable Your Account",
            intro: $"Hi {firstName}, we received a request to re-enable your account. Use the code below to proceed:");

    // Shared code-email rendering — same brand-styled layout used by both
    // password-reset and account-re-enable so they look like one product.
    private async Task SendCodeEmailAsync(
        string toEmail, string firstName, string code,
        string subject, string heading, string intro)
    {
        var senderName = _configuration["Firebase:DefaultSenderName"] ?? "VANT";
        var senderEmail = _configuration["Firebase:DefaultSenderEmail"] ?? "noreply@mobilecrm.app";

        var htmlBody = $@"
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
            </div>";

        await WriteMailDocumentAsync(
            toEmails: new[] { toEmail },
            subject: subject,
            htmlBody: htmlBody,
            from: $"{senderName} <{senderEmail}>");
    }

    public async Task SendEmailVerificationAsync(string toEmail, string firstName, string verificationUrl)
    {
        var senderName = _configuration["Firebase:DefaultSenderName"] ?? "VANT";
        var senderEmail = _configuration["Firebase:DefaultSenderEmail"] ?? "noreply@mobilecrm.app";

        var htmlBody = $@"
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
            </div>";

        await WriteMailDocumentAsync(
            toEmails: new[] { toEmail },
            subject: "VANT - Verify your email",
            htmlBody: htmlBody,
            from: $"{senderName} <{senderEmail}>");
    }

    public async Task SendWeeklyReportAsync(
        List<(string Email, string FirstName)> recipients,
        string subject,
        string htmlBody)
    {
        var senderName = _configuration["Firebase:DefaultSenderName"] ?? "VANT";
        var senderEmail = _configuration["Firebase:DefaultSenderEmail"] ?? "noreply@mobilecrm.app";

        var toEmails = recipients.Select(r => r.Email).ToArray();

        await WriteMailDocumentAsync(
            toEmails: toEmails,
            subject: subject,
            htmlBody: htmlBody,
            from: $"{senderName} <{senderEmail}>");
    }

    private async Task WriteMailDocumentAsync(
        string[] toEmails, string subject, string htmlBody, string? from = null)
    {
        var collection = _configuration["Firebase:MailCollection"] ?? "mail";

        var mailDoc = new Dictionary<string, object>
        {
            ["to"] = toEmails.ToList(),
            ["message"] = new Dictionary<string, object>
            {
                ["subject"] = subject,
                ["html"] = htmlBody,
            },
        };

        if (!string.IsNullOrWhiteSpace(from))
            mailDoc["from"] = from;

        var docRef = await _firestore.Collection(collection).AddAsync(mailDoc);

        _logger.LogInformation(
            "Email queued in Firestore collection '{Collection}', doc {DocId}, to: [{Recipients}]",
            collection, docRef.Id, string.Join(", ", toEmails));
    }
}
