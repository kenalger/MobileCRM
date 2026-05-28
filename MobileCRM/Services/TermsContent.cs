namespace MobileCRM.Services;

/// <summary>
/// Source-of-truth for the current Terms &amp; Conditions document.
/// Bump <see cref="CurrentVersion"/> any time <see cref="Content"/> changes
/// in a way that requires re-acceptance — the mobile app will detect the
/// version bump and re-present the modal on next login.
/// </summary>
public static class TermsContent
{
    public const string CurrentVersion = "1.0";

    public static readonly DateTime LastUpdatedUtc = new DateTime(2026, 5, 11, 0, 0, 0, DateTimeKind.Utc);

    public const string Content =
@"# Terms and Conditions

**Effective Date:** May 11, 2026
**Version:** 1.0
**Operator:** Myvan Holdings Inc. (""we"", ""our"", ""us"")
**Application:** VANT — Visionary Analytics &amp; Network Tracker (the ""Service"")

Please read these Terms and Conditions (""Terms"") carefully. By creating an account, signing in, or otherwise using the Service, you (""you"" or ""User"") agree to be bound by these Terms. If you do not agree, you must not access or use the Service.

---

## 1. The Service

VANT (Visionary Analytics &amp; Network Tracker) is a multi-tenant, organization-scoped customer relationship management platform that supports sales pipeline management, customer contact records, activity logging, itinerary planning, KPI tracking, weekly reports, and team notifications. Access is granted on a per-organization basis. Features available to you depend on your role within your organization (Admin, Co-Admin, or Member).

## 2. Eligibility and Account Registration

2.1 You must be at least 18 years of age and legally capable of entering into binding contracts to register an account.

2.2 You agree to provide accurate, current, and complete information during registration and to keep your profile information up to date.

2.3 Each account is for a single individual. You may not share credentials or allow any other person to use your account.

## 3. Account Security

3.1 You are responsible for safeguarding your password and any verification codes (including temporary passwords, email verification tokens, and account re-enable codes) issued to you.

3.2 Verification codes and temporary credentials are time-limited and one-time use. You must not share, forward, or store these codes outside the Service.

3.3 You must verify your email address before gaining full access to the Service.

3.4 You agree to notify us immediately of any unauthorized access to, or use of, your account.

3.5 We may, at our discretion, require you to re-verify your identity, reset your password, or accept an updated version of these Terms before continuing to use the Service.

## 4. Organizations and Roles

4.1 Data in the Service is partitioned by organization. When you join or create an organization, the records you create or are assigned within that organization (contacts, prospects, activities, tasks, itineraries, notifications, KPIs, etc.) belong to and are visible to that organization in accordance with your role.

4.2 Administrators may invite, remove, disable, re-enable, reassign records from, and adjust the roles of members within their organization. Administrators may also configure organization settings such as sales stages, activity types, prospect sources, and member KPI targets.

4.3 If you leave or are removed from an organization, you lose access to that organization's data. The organization retains ownership of all data created within it.

## 5. Account Disabling and Re-enabling

5.1 We or your organization's administrators may disable an account if these Terms are breached, if the account shows signs of unauthorized use, if it has been inactive for an extended period, or for any other lawful business reason.

5.2 A disabled account is blocked from signing in and is excluded from team listings, reports, and KPI rollups. Disabled users may request re-enablement using the email-verified code flow provided in the Service. Re-enablement is granted at our discretion and may require administrator approval.

## 6. Acceptable Use

You agree NOT to:

- use the Service for any unlawful, fraudulent, or deceptive purpose;
- upload, store, or transmit content that is defamatory, harassing, infringing, obscene, or otherwise objectionable;
- enter records about individuals without a lawful basis to do so (see Section 8);
- impersonate any person or misrepresent your affiliation with any person or organization;
- attempt to access data belonging to another organization, another user, or any account other than your own;
- reverse-engineer, decompile, scrape, or otherwise probe the Service except as permitted by law;
- interfere with the operation of the Service, including by introducing malware, performing denial-of-service activity, or bypassing security or rate limits;
- use the Service to send spam, unsolicited marketing, or bulk messaging in violation of applicable law;
- export, re-sell, sublicense, or commercially exploit any portion of the Service or its data without our prior written consent.

## 7. Location Data

7.1 The Service may request access to your device's location when you log an activity, so that the activity can be tagged with an approximate address.

7.2 You may decline location access at the operating-system level; doing so will prevent activities from being logged if location is required by your organization's workflow.

7.3 Location is captured only at the moment you create an activity. We do not perform background location tracking.

## 8. Customer Data and Privacy

8.1 You acknowledge that records you create about third parties (such as contact details of prospects and customers) may constitute personal data under applicable privacy laws. You are responsible for ensuring you have a lawful basis to collect, process, and store such data within the Service.

8.2 We process data on behalf of your organization. Your organization's administrators determine retention, access, and deletion policies for their records.

8.3 We employ commercially reasonable security measures, including encrypted credential storage, hashed passwords and verification codes, JWT-based session tokens, and organization-level data isolation. No system is perfectly secure; you use the Service at your own risk.

## 9. Notifications

9.1 The Service may deliver in-app notifications, push notifications (via OneSignal, Firebase Cloud Messaging, or Expo Push), and email messages relating to your account, your organization's activity, and reminders such as overdue prospects or task deadlines.

9.2 You may disable push notifications at the operating-system level. Transactional notifications (such as email verification and password reset) cannot be disabled while your account is active.

## 10. Intellectual Property

10.1 We retain all rights, title, and interest in and to the Service, including all software, design, branding, and documentation. No license is granted except as expressly stated in these Terms.

10.2 Data records you and your organization enter into the Service remain owned by your organization. By using the Service, you grant us a limited, non-exclusive license to host, process, transmit, and display that data solely for the purpose of operating the Service.

## 11. Service Changes and Availability

11.1 We may add, modify, suspend, or discontinue features at any time, with or without notice. We may impose limits on storage, request rates, or feature use.

11.2 The Service is provided on an ""as is"" and ""as available"" basis. We do not guarantee uninterrupted, timely, secure, or error-free operation.

## 12. Disclaimer of Warranties

To the maximum extent permitted by law, we disclaim all warranties, express or implied, including merchantability, fitness for a particular purpose, non-infringement, and any warranty arising from course of dealing or usage of trade.

## 13. Limitation of Liability

13.1 To the maximum extent permitted by law, in no event will Myvan Holdings Inc., its affiliates, officers, employees, agents, or licensors be liable for any indirect, incidental, special, consequential, exemplary, or punitive damages, including loss of profits, revenue, data, goodwill, or business opportunities, arising from or in connection with your use of, or inability to use, the Service, even if advised of the possibility of such damages.

13.2 Our aggregate liability for any claim arising out of or relating to these Terms or the Service will not exceed the greater of (a) the fees paid by your organization to us for the Service in the twelve (12) months preceding the event giving rise to the claim, or (b) one hundred Philippine pesos (PHP 100).

## 14. Indemnification

You agree to defend, indemnify, and hold harmless Myvan Holdings Inc., its affiliates, and their respective officers, employees, and agents from and against any claims, liabilities, damages, losses, and expenses (including reasonable legal fees) arising out of or in any way connected with: (i) your access to or use of the Service; (ii) your violation of these Terms; (iii) your violation of any third-party right, including any privacy or intellectual-property right; or (iv) any data you submit through the Service.

## 15. Termination

15.1 We may suspend or terminate your access to the Service at any time, with or without cause, with or without notice.

15.2 Upon termination, your right to access the Service ceases immediately. Sections that by their nature should survive termination (including Sections 8, 10, 12, 13, 14, and 17) will survive.

## 16. Changes to These Terms

16.1 We may revise these Terms from time to time. When we do, we will publish the updated Terms in the Service and increment the version number.

16.2 Continued use of the Service after a new version becomes effective constitutes acceptance of the revised Terms. We may require you to expressly accept the updated Terms before allowing further use of the Service.

## 17. Governing Law and Disputes

17.1 These Terms are governed by the laws of the Republic of the Philippines, without regard to conflict-of-laws principles.

17.2 Any dispute arising under these Terms will be brought exclusively in the courts of competent jurisdiction located in the Philippines, and you consent to the personal jurisdiction of those courts.

## 18. Contact

For questions about these Terms or the Service, contact us at: **itmyvanholdings@gmail.com**.

---

By tapping ""I agree to the Terms and Conditions"" and ""Accept and Continue"", you acknowledge that you have read, understood, and agreed to be bound by these Terms.
";
}
