using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services.Meta;

/// <summary>
/// Decides and sends the Luftcrete Messenger auto-reply. See
/// <see cref="IMetaAutoReplyService"/>. Content lives in
/// <see cref="MetaAutoReplyContent"/>; sending in <see cref="IMetaSendService"/>.
/// </summary>
public class MetaAutoReplyService : IMetaAutoReplyService
{
    private readonly IMetaRepository _repo;
    private readonly IMetaSendService _sendService;
    private readonly IMetaLeadService _leadService;
    private readonly ILogger<MetaAutoReplyService> _logger;
    private readonly bool _enabled;
    private readonly int _windowHours;

    public MetaAutoReplyService(
        IMetaRepository repo,
        IMetaSendService sendService,
        IMetaLeadService leadService,
        IConfiguration config,
        ILogger<MetaAutoReplyService> logger)
    {
        _repo = repo;
        _sendService = sendService;
        _leadService = leadService;
        _logger = logger;
        _enabled = config.GetValue("Meta:AutoReply:Enabled", false);
        _windowHours = config.GetValue("Meta:AutoReply:WindowHours", 24);
    }

    public async Task MaybeReplyAsync(
        MetaPageConnection connection, string pageAccessToken, string senderPsid,
        string? senderName, MetaLastMessage last, CancellationToken ct)
    {
        if (!_enabled) return;

        try
        {
            var conv = await _repo.GetConversationByPsidAsync(connection.Id, senderPsid, ct);
            if (conv == null) return;

            // A human agent has taken over this thread — stay silent for good.
            if (conv.AutoReplyDisabledAtUtc != null) return;

            // Only reply when the customer spoke last (don't talk over the Page),
            // within the 24h messaging window, and not to a message we already
            // answered (prevents re-replying on every poll).
            if (!last.IsInbound) return;
            if ((DateTime.UtcNow - last.SentAtUtc).TotalHours > _windowHours) return;
            if (!string.IsNullOrEmpty(last.Mid) && conv.AutoReplyLastInboundMid == last.Mid) return;

            // "Qualified" = the lead-form gate already opened a deal for this thread.
            var qualified = conv.OpportunityId != null;
            var name = MetaAutoReplyContent.FirstName(senderName ?? conv.SenderName);

            // Has the bot already spoken on this thread? A bare "yes" only routes to
            // a human when it's answering an offer we've already sent.
            var botHasOffered = conv.AutoReplyPromptedAtUtc != null
                || conv.AutoReplyConfirmedAtUtc != null
                || conv.AutoReplyLastInboundMid != null;

            string? reply = null;
            string kind = "";
            if (MetaAutoReplyContent.WantsHuman(last.Text, botHasOffered))
            {
                // Customer asked to talk to a person — acknowledge, collect details,
                // then hand the thread to a human (bot stays silent afterwards).
                reply = MetaAutoReplyContent.Handoff(name);
                kind = "handoff";
            }
            else if (qualified && conv.AutoReplyConfirmedAtUtc == null)
            {
                reply = MetaAutoReplyContent.Confirmation(name);
                kind = "confirm";
            }
            else if (!qualified)
            {
                var faq = MetaAutoReplyContent.MatchFaq(last.Text);
                if (faq != null) { reply = $"{faq}\n\n{MetaAutoReplyContent.TalkToPersonOffer}"; kind = "faq"; }
                else if (conv.AutoReplyPromptedAtUtc == null) { reply = MetaAutoReplyContent.Prompt(name); kind = "prompt"; }
            }
            if (reply == null) return; // nothing to say (e.g. qualified+confirmed, or already prompted)

            var mid = await _sendService.SendTextAsync(connection, pageAccessToken, senderPsid, reply, ct);
            if (mid == null) return; // send failed (logged) — guards untouched, retried next poll

            if (kind == "confirm") conv.AutoReplyConfirmedAtUtc = DateTime.UtcNow;
            if (kind == "prompt") conv.AutoReplyPromptedAtUtc = DateTime.UtcNow;
            // Customer wants a person: hand the thread over so the bot stays silent
            // and a sales agent takes it from here (same flag a human reply would set).
            if (kind == "handoff") conv.AutoReplyDisabledAtUtc = DateTime.UtcNow;
            conv.AutoReplyLastInboundMid = last.Mid;

            // Mirror our own reply into the thread + deal activity (isAutoReply=true so
            // it does NOT trip the human-takeover flag; dedupes on the sent mid).
            await _leadService.IngestOutboundMessageAsync(
                connection, senderPsid, mid, reply, null, DateTime.UtcNow, ct, connection.PageName, isAutoReply: true);

            await _repo.SaveChangesAsync(ct);
            _logger.LogInformation(
                "Meta auto-reply: page {PageId} psid {Psid} → {Kind} (mid {Mid})",
                connection.PageId, senderPsid, kind, mid);
        }
        catch (Exception ex)
        {
            // Never break the sync loop over one thread's auto-reply.
            _logger.LogError(ex, "Meta auto-reply failed: page {PageId} psid {Psid}", connection.PageId, senderPsid);
        }
    }
}
