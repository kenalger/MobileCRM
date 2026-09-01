using System.Text;
using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Services.GoogleChat;

namespace MobileCRM.Services;

/// <summary>
/// Builds and sends the daily "new contacts &amp; deals" digest to each sales
/// rep's Google Chat space. A rep receives a digest only when they have opted
/// into Google Chat (<c>User.GoogleChatSpace</c> is set) AND they own at least
/// one contact or deal created in the last <c>NewLeadsDigest:LookbackHours</c>
/// hours.
///
/// Sibling of <see cref="IIdleLeadDigestService"/> — same per-rep DM channel
/// (<see cref="IGoogleChatService.SendToSpaceAsync"/>) and the same
/// active-rep/opt-in gating, but the payload is what's <b>new</b> since
/// yesterday rather than what's gone stale. Fired once a day by
/// <c>NewLeadsDailyDigestBackgroundService</c> (default 10:00 PHT).
/// </summary>
public interface INewLeadsDailyDigestService
{
    /// <summary>Send today's new-leads digest to every eligible rep. Returns the
    /// number of digests actually delivered.</summary>
    Task<int> SendDailyDigestsAsync(CancellationToken ct = default);
}

public class NewLeadsDailyDigestService : INewLeadsDailyDigestService
{
    // Cap each section so a rep with a big intake gets a readable card, not a
    // wall of text. Overflow is summarised as "+N more".
    private const int MaxRowsPerSection = 10;

    private readonly AppDbContext _db;
    private readonly IGoogleChatService _chat;
    private readonly IConfiguration _config;
    private readonly ILogger<NewLeadsDailyDigestService> _log;

    public NewLeadsDailyDigestService(
        AppDbContext db,
        IGoogleChatService chat,
        IConfiguration config,
        ILogger<NewLeadsDailyDigestService> log)
    {
        _db = db;
        _chat = chat;
        _config = config;
        _log = log;
    }

    public async Task<int> SendDailyDigestsAsync(CancellationToken ct = default)
    {
        if (!_chat.IsConfigured)
        {
            _log.LogInformation("New-leads digest: Google Chat bot not configured — nothing sent.");
            return 0;
        }

        var lookbackHours = Math.Max(1, _config.GetValue("NewLeadsDigest:LookbackHours", 24));
        var webBase = (_config["GoogleChat:CrmWebBaseUrl"] ?? "https://crm.myvancloud.com").TrimEnd('/');
        var cutoffUtc = DateTime.UtcNow.AddHours(-lookbackHours);

        // Reps who have opted into Google Chat and are still active.
        var reps = await _db.Users
            .AsNoTracking()
            .Where(u => u.GoogleChatSpace != null && u.GoogleChatSpace != "" && !u.IsDisabled)
            .Select(u => new { u.Id, u.FirstName, u.GoogleChatSpace })
            .ToListAsync(ct);

        if (reps.Count == 0)
        {
            _log.LogInformation("New-leads digest: no reps have opted into Google Chat.");
            return 0;
        }

        var ownerIds = reps.Select(r => r.Id).ToList();

        // New deals created since the cutoff (skip released — those aren't a
        // rep's active intake). Scoped by owner, mirroring the idle-lead digest:
        // the isolation boundary for a per-rep DM is the individual owner.
        var newDeals = await _db.Opportunities
            .AsNoTracking()
            .Where(d => ownerIds.Contains(d.OwnerUserId)
                        && d.CreatedAtUtc >= cutoffUtc
                        && !d.IsReleased)
            .Select(d => new NewDealRow(d.OwnerUserId, d.Id, d.Name, d.Amount, d.CreatedAtUtc))
            .ToListAsync(ct);

        // New contacts created since the cutoff (owned by an opted-in rep).
        var newContacts = await _db.Persons
            .AsNoTracking()
            .Where(p => p.OwnerUserId != null
                        && ownerIds.Contains(p.OwnerUserId.Value)
                        && p.CreatedAtUtc >= cutoffUtc)
            .Select(p => new NewContactRow(p.OwnerUserId!.Value, p.Id, p.FirstName, p.LastName, p.CompanyName, p.CreatedAtUtc))
            .ToListAsync(ct);

        var dealsByOwner = newDeals
            .GroupBy(d => d.OwnerUserId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.CreatedAtUtc).ToList());
        var contactsByOwner = newContacts
            .GroupBy(c => c.OwnerUserId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.CreatedAtUtc).ToList());

        var sent = 0;
        var eligible = 0;
        foreach (var rep in reps)
        {
            if (ct.IsCancellationRequested) break;

            dealsByOwner.TryGetValue(rep.Id, out var deals);
            contactsByOwner.TryGetValue(rep.Id, out var contacts);
            var dealCount = deals?.Count ?? 0;
            var contactCount = contacts?.Count ?? 0;
            if (dealCount == 0 && contactCount == 0) continue; // nothing new — no ping

            eligible++;
            var text = BuildCard(rep.FirstName, deals, contacts, lookbackHours, webBase);
            if (await _chat.SendToSpaceAsync(rep.GoogleChatSpace, text, ct))
            {
                sent++;
                _log.LogInformation(
                    "New-leads digest sent to user {UserId} ({Deals} deal(s), {Contacts} contact(s)).",
                    rep.Id, dealCount, contactCount);
            }
        }

        _log.LogInformation("New-leads digest run complete — {Sent}/{Eligible} rep(s) notified.", sent, eligible);
        return sent;
    }

    private static string BuildCard(
        string firstName,
        List<NewDealRow>? deals,
        List<NewContactRow>? contacts,
        int lookbackHours,
        string webBase)
    {
        deals ??= new List<NewDealRow>();
        contacts ??= new List<NewContactRow>();

        var window = lookbackHours == 24 ? "today" : $"in the last {lookbackHours}h";
        var sb = new StringBuilder();
        var hi = string.IsNullOrWhiteSpace(firstName) ? "Hi" : $"Hi {firstName.Trim()}";
        sb.Append("🆕 *").Append(hi).Append(" — your new leads ").Append(window).Append("*\n");

        var summary = new List<string>();
        if (deals.Count > 0) summary.Add($"*{deals.Count}* new deal{(deals.Count == 1 ? "" : "s")}");
        if (contacts.Count > 0) summary.Add($"*{contacts.Count}* new contact{(contacts.Count == 1 ? "" : "s")}");
        sb.Append(string.Join(" · ", summary));

        var totalDealValue = deals.Sum(d => d.Amount);
        if (totalDealValue > 0) sb.Append(" — ₱").Append(totalDealValue.ToString("N2")).Append(" in new pipeline");
        sb.Append(".\n");

        if (deals.Count > 0)
        {
            sb.Append("\n*Deals*");
            foreach (var d in deals.OrderByDescending(x => x.Amount).Take(MaxRowsPerSection))
            {
                var name = string.IsNullOrWhiteSpace(d.Name) ? "(untitled)" : d.Name;
                sb.Append("\n• *").Append(name).Append('*');
                if (d.Amount > 0) sb.Append(" — ₱").Append(d.Amount.ToString("N2"));
                sb.Append("\n   <").Append(webBase).Append("/opportunities/").Append(d.Id).Append("|Open deal>");
            }
            var overflow = deals.Count - Math.Min(deals.Count, MaxRowsPerSection);
            if (overflow > 0) sb.Append("\n…and *").Append(overflow).Append("* more deal(s).");
        }

        if (contacts.Count > 0)
        {
            sb.Append("\n\n*Contacts*");
            foreach (var c in contacts.Take(MaxRowsPerSection))
            {
                var name = $"{Clean(c.FirstName)} {Clean(c.LastName)}".Trim();
                if (string.IsNullOrWhiteSpace(name)) name = "(unnamed)";
                sb.Append("\n• *").Append(name).Append('*');
                var company = Clean(c.CompanyName);
                if (company != null) sb.Append(" (").Append(company).Append(')');
                sb.Append("\n   <").Append(webBase).Append("/contacts/").Append(c.Id).Append("|Open contact>");
            }
            var overflow = contacts.Count - Math.Min(contacts.Count, MaxRowsPerSection);
            if (overflow > 0) sb.Append("\n…and *").Append(overflow).Append("* more contact(s).");
        }

        return sb.ToString();
    }

    private static string? Clean(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        return v.Trim();
    }

    private record NewDealRow(int OwnerUserId, Guid Id, string Name, decimal Amount, DateTime CreatedAtUtc);
    private record NewContactRow(int OwnerUserId, Guid Id, string FirstName, string LastName, string? CompanyName, DateTime CreatedAtUtc);
}
