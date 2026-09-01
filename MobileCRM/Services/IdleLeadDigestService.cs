using System.Text;
using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Repositories;
using MobileCRM.Services.GoogleChat;

namespace MobileCRM.Services;

/// <summary>
/// Builds and sends the daily "idle leads — follow up today" digest to each
/// sales rep's Google Chat DM. A rep receives a digest only when they have
/// opted into Google Chat (<c>User.GoogleChatSpace</c> is set) AND they own at
/// least one open, un-released deal that has gone quiet for
/// <c>IdleLeadDigest:IdleDays</c> days.
///
/// This is the sanctioned, in-app equivalent of the external "cold-lead triage"
/// tool: same idea (nudge reps about stale pipeline), but it runs inside the API
/// against live data through the normal service/repository layers and delivers
/// over the existing bot DM channel — no third-party host, no separate DB creds.
/// </summary>
public interface IIdleLeadDigestService
{
    /// <summary>Send today's digest to every eligible rep. Returns the number of
    /// digests actually delivered.</summary>
    Task<int> SendDailyDigestsAsync(CancellationToken ct = default);
}

public class IdleLeadDigestService : IIdleLeadDigestService
{
    // Cap the per-rep card so a rep with a huge stale backlog gets a readable
    // message, not a wall of text. Overflow is summarised as "+N more".
    private const int MaxDealsPerCard = 10;

    private readonly AppDbContext _db;
    private readonly IOpportunityRepository _opportunities;
    private readonly IGoogleChatService _chat;
    private readonly IConfiguration _config;
    private readonly ILogger<IdleLeadDigestService> _log;

    public IdleLeadDigestService(
        AppDbContext db,
        IOpportunityRepository opportunities,
        IGoogleChatService chat,
        IConfiguration config,
        ILogger<IdleLeadDigestService> log)
    {
        _db = db;
        _opportunities = opportunities;
        _chat = chat;
        _config = config;
        _log = log;
    }

    public async Task<int> SendDailyDigestsAsync(CancellationToken ct = default)
    {
        if (!_chat.IsConfigured)
        {
            _log.LogInformation("Idle-lead digest: Google Chat bot not configured — nothing sent.");
            return 0;
        }

        var idleDays = Math.Max(1, _config.GetValue("IdleLeadDigest:IdleDays", 7));
        var minAmount = _config.GetValue("IdleLeadDigest:MinAmount", 0m);
        var webBase = (_config["GoogleChat:CrmWebBaseUrl"] ?? "https://crm.myvancloud.com").TrimEnd('/');
        var cutoffUtc = DateTime.UtcNow.AddDays(-idleDays);

        // Reps who have opted into Google Chat and are still active.
        var reps = await _db.Users
            .AsNoTracking()
            .Where(u => u.GoogleChatSpace != null && u.GoogleChatSpace != "" && !u.IsDisabled)
            .Select(u => new { u.Id, u.FirstName, u.GoogleChatSpace })
            .ToListAsync(ct);

        if (reps.Count == 0)
        {
            _log.LogInformation("Idle-lead digest: no reps have opted into Google Chat.");
            return 0;
        }

        var ownerIds = reps.Select(r => r.Id).ToList();
        var idleDeals = await _opportunities.GetIdleOpenDealsForOwnersAsync(ownerIds, cutoffUtc, ct);

        // Group each rep's stale deals together, newest-quiet last.
        var byOwner = idleDeals
            .Where(d => d.Amount >= minAmount)
            .GroupBy(d => d.OwnerUserId)
            .ToDictionary(g => g.Key, g => g.OrderBy(d => d.LastTouchUtc).ToList());

        var sent = 0;
        foreach (var rep in reps)
        {
            if (ct.IsCancellationRequested) break;
            if (!byOwner.TryGetValue(rep.Id, out var deals) || deals.Count == 0) continue;

            var text = BuildCard(rep.FirstName, deals, idleDays, webBase);
            if (await _chat.SendToSpaceAsync(rep.GoogleChatSpace, text, ct))
            {
                sent++;
                _log.LogInformation("Idle-lead digest sent to user {UserId} ({Count} deal(s)).", rep.Id, deals.Count);
            }
        }

        _log.LogInformation("Idle-lead digest run complete — {Sent}/{Eligible} rep(s) notified.", sent, byOwner.Count);
        return sent;
    }

    private static string BuildCard(string firstName, List<IdleOpenDeal> deals, int idleDays, string webBase)
    {
        var nowUtc = DateTime.UtcNow;
        var total = deals.Sum(d => d.Amount);
        // Most valuable stale deals first for the (capped) visible list.
        var shown = deals.OrderByDescending(d => d.Amount).Take(MaxDealsPerCard).ToList();

        var sb = new StringBuilder();
        var hi = string.IsNullOrWhiteSpace(firstName) ? "Hi" : $"Hi {firstName.Trim()}";
        sb.Append("🕒 *").Append(hi).Append(" — leads to follow up today*\n");
        sb.Append("You have *").Append(deals.Count).Append("* open deal")
          .Append(deals.Count == 1 ? "" : "s")
          .Append(" with no activity in ").Append(idleDays).Append("+ days");
        if (total > 0) sb.Append(" — ₱").Append(total.ToString("N2")).Append(" in pipeline at risk");
        sb.Append(".\n");

        foreach (var d in shown)
        {
            var quietDays = Math.Max(0, (int)(nowUtc - d.LastTouchUtc).TotalDays);
            var name = string.IsNullOrWhiteSpace(d.Name) ? "(untitled)" : d.Name;
            sb.Append("\n• *").Append(name).Append('*');
            if (d.Amount > 0) sb.Append(" — ₱").Append(d.Amount.ToString("N2"));
            sb.Append(" · quiet ").Append(quietDays).Append('d');
            sb.Append("\n   <").Append(webBase).Append("/opportunities/").Append(d.Id).Append("|Open deal>");
        }

        var overflow = deals.Count - shown.Count;
        if (overflow > 0) sb.Append("\n\n…and *").Append(overflow).Append("* more. Tap *Deals → sort by Last activity* in the app.");

        return sb.ToString();
    }
}
