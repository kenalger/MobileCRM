using System.Text.RegularExpressions;
using MobileCRM.Models;
using MobileCRM.Repositories;
using MobileCRM.Services.GoogleChat;

namespace MobileCRM.Services.Meta;

public class MetaLeadService : IMetaLeadService
{
    private const string MessengerSourceName = MetaConstants.MessengerSourceName;
    private static readonly string[] NamePlaceholders = { "Messenger", "Lead", "(Messenger)" };

    private readonly IMetaRepository _repo;
    private readonly IGoogleChatWebhookNotifier _chat;
    private readonly ILogger<MetaLeadService> _logger;

    public MetaLeadService(IMetaRepository repo, IGoogleChatWebhookNotifier chat, ILogger<MetaLeadService> logger)
    {
        _repo = repo;
        _chat = chat;
        _logger = logger;
    }

    public async Task IngestInboundMessageAsync(
        MetaPageConnection connection,
        string senderPsid,
        string? mid,
        string? text,
        string? attachmentsJson,
        DateTime sentAtUtc,
        CancellationToken ct,
        string? senderName = null)
    {
        var orgId = connection.OrganizationId;

        // 0. Recency gate — only auto-convert chats that are recent relative to
        //    when the Page was connected/reconnected (see LeadCutoffUtc). A Graph
        //    backfill of the Page's whole archive is skipped wholesale: no Person,
        //    Opportunity, Activity, or MetaMessage for a long-dead thread. Prevents
        //    the 2026-06-24 502-deal flood. Live webhook messages are always >= cutoff.
        if (sentAtUtc < connection.LeadCutoffUtc)
            return;

        // 1. Idempotency — a redelivered webhook (same mid) is a no-op.
        if (!string.IsNullOrEmpty(mid) && await _repo.MessageExistsByMidAsync(mid, ct))
            return;

        // 2. Upsert the conversation (one per page-connection + sender PSID).
        var conversation = await _repo.GetConversationByPsidAsync(connection.Id, senderPsid, ct);
        if (conversation == null)
        {
            conversation = new MetaConversation
            {
                Id = Guid.NewGuid(),
                OrganizationId = orgId,
                MetaPageConnectionId = connection.Id,
                SenderPsid = senderPsid,
                CreatedAtUtc = DateTime.UtcNow,
                LastMessageAtUtc = sentAtUtc,
            };
            await _repo.AddConversationAsync(conversation, ct);
        }

        // 2b. The Graph pull supplies the sender's real Facebook display name
        //     (from conversation participants); the webhook does not. Fill it
        //     once when blank — never overwrite an agent's edit.
        if (!string.IsNullOrWhiteSpace(senderName) && string.IsNullOrWhiteSpace(conversation.SenderName))
            conversation.SenderName = Truncate(senderName, 200);

        // 3. Persist the message (full-fidelity source of truth).
        var message = new MetaMessage
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            OrganizationId = orgId,
            MetaMessageId = string.IsNullOrEmpty(mid) ? null : mid,
            Direction = "inbound",
            Text = Truncate(text, 4000),
            AttachmentsJson = attachmentsJson,
            SentAtUtc = sentAtUtc,
            CreatedAtUtc = DateTime.UtcNow,
        };
        await _repo.AddMessageAsync(message, ct);

        // 4. Update thread metadata.
        conversation.LastMessageAtUtc = sentAtUtc;
        conversation.LastMessagePreview = Truncate(text, 500) ?? "[attachment]";
        conversation.UnreadCount += 1;
        conversation.UpdatedAtUtc = DateTime.UtcNow;

        // 5. Extract lead fields (regex only).
        var parsed = MetaLeadParser.Parse(text);

        // 6. Resolve the contact: reuse the thread's linked person, else match a
        //    returning customer by Facebook PSID, else dedupe on supplied fields.
        Person? person = null;
        if (conversation.PersonId is Guid linkedId)
            person = await _repo.GetPersonByIdAsync(orgId, linkedId, ct);
        if (person == null)
            person = await _repo.FindPersonByFacebookIdAsync(orgId, senderPsid, ct);
        if (person == null)
            person = await _repo.FindPersonForLeadAsync(
                orgId, parsed.FirstName, parsed.LastName, parsed.CompanyName, parsed.Email, parsed.Phone, ct);

        // 6b. LEAD-FORM GATE. If this thread has no contact yet AND the customer
        //     has not filled the lead form (a project name + a contact method),
        //     keep mirroring the chat only — create NO Person, Opportunity, or
        //     Activity. This stops greeting/casual chats and old backfilled
        //     history from creating junk leads (the 2026-06-24 flood). The
        //     contact + deal are created the moment the form arrives, and the
        //     earlier messages are then backfilled as activities (step 9).
        if (person == null && !parsed.IsQualifiedLead)
        {
            connection.LastSyncAtUtc = DateTime.UtcNow;
            await _repo.SaveChangesAsync(ct);
            _logger.LogInformation(
                "Meta ingest: org {OrgId} page {PageId} psid {Psid} → mirrored only (no qualified lead yet)",
                orgId, connection.PageId, senderPsid);
            return;
        }

        // 7. Create or update the contact. New contacts carry the Facebook PSID
        //    so a future chat from the same customer dedupes straight to this row.
        var isNewPerson = false;
        if (person == null)
        {
            isNewPerson = true;
            // The rep who introduced themselves ("This is Earl") owns the lead;
            // otherwise fall back to round-robin (only advancing the cursor when
            // no rep has self-assigned, so intros don't skew the rotation).
            var owner = conversation.SelectedOwnerUserId
                ?? await _repo.PickRoundRobinMemberAsync(connection, ct);

            var (fbFirst, fbLast) = MetaLeadParser.SplitName(conversation.SenderName);
            person = new Person
            {
                Id = Guid.NewGuid(),
                OrganizationId = orgId,
                OwnerUserId = owner,            // null = unowned (claimable) when pool empty
                Status = "Contacted",
                FirstName = Coalesce(parsed.FirstName, fbFirst, "Messenger")!,
                LastName = Coalesce(parsed.LastName, fbLast, "Lead")!,
                Email = parsed.Email,
                Phone = parsed.Phone,
                CompanyName = parsed.CompanyName,
                FacebookId = senderPsid,
                Source = await _repo.GetOrCreateSourceAsync(orgId, MessengerSourceName, ct),
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow,
            };
            await _repo.AddPersonAsync(person, ct);
        }
        else
        {
            // Fill blanks only — never overwrite existing contact data. Stamp the
            // PSID on a contact matched by phone/email so the next chat dedupes
            // by Facebook id directly.
            var changed = false;
            if (string.IsNullOrWhiteSpace(person.FacebookId))
            { person.FacebookId = senderPsid; changed = true; }
            if (!string.IsNullOrWhiteSpace(parsed.FirstName) && IsBlankOrNamePlaceholder(person.FirstName))
            {
                person.FirstName = parsed.FirstName!;
                if (!string.IsNullOrWhiteSpace(parsed.LastName)) person.LastName = parsed.LastName!;
                changed = true;
            }
            if (!string.IsNullOrWhiteSpace(parsed.Phone) && string.IsNullOrWhiteSpace(person.Phone))
            { person.Phone = parsed.Phone; changed = true; }
            if (!string.IsNullOrWhiteSpace(parsed.CompanyName) && string.IsNullOrWhiteSpace(person.CompanyName))
            { person.CompanyName = parsed.CompanyName; changed = true; }
            if (!string.IsNullOrWhiteSpace(parsed.Email) && string.IsNullOrWhiteSpace(person.Email))
            { person.Email = parsed.Email; changed = true; }
            if (changed) person.UpdatedAtUtc = DateTime.UtcNow;
        }

        conversation.PersonId = person.Id;
        if (string.IsNullOrWhiteSpace(conversation.SenderName))
        {
            var name = $"{person.FirstName} {person.LastName}".Trim();
            conversation.SenderName = string.IsNullOrWhiteSpace(name) ? null : name;
        }

        // 8. Resolve the deal: reuse the thread's deal, else the contact's open
        //    deal, else create one named after the project. `dealWasLinked` marks
        //    whether this thread is getting a deal for the first time — if so we
        //    backfill the earlier mirrored messages as activities in step 9.
        var dealWasLinked = conversation.OpportunityId is Guid;
        var dealOwner = person.OwnerUserId ?? connection.CreatedByUserId;
        Guid dealId;
        Opportunity? createdDeal = null; // set only when a brand-new deal is created (drives the Google Chat post)
        if (conversation.OpportunityId is Guid linkedDeal)
        {
            dealId = linkedDeal;
        }
        else
        {
            var open = await _repo.GetOpenOpportunityForPersonAsync(orgId, person.Id, ct);
            if (open != null)
            {
                dealId = open.Id;
                dealOwner = open.OwnerUserId;
            }
            else
            {
                var name = $"{person.FirstName} {person.LastName}".Trim();
                var opp = new Opportunity
                {
                    Id = Guid.NewGuid(),
                    OrganizationId = orgId,
                    OwnerUserId = dealOwner,
                    // Title the deal after the project the customer named; fall
                    // back to the lead label if it somehow wasn't parsed.
                    Name = Truncate(parsed.Project, 200) ?? Truncate($"Messenger lead — {name}", 200)!,
                    Item = Truncate(parsed.Project, 200) ?? Truncate(parsed.CompanyName, 200) ?? "Messenger inquiry",
                    Amount = 0m,
                    Rating = "Cold",
                    Status = "Open",
                    SalesStageId = await _repo.GetDefaultSalesStageIdAsync(orgId, ct),
                    PersonId = person.Id,
                    // Messenger-originated leads get a calendar +1 month close
                    // horizon (matches OpportunityService's Messenger rule).
                    ExpectedCloseDateUtc = DateTime.UtcNow.AddMonths(1),
                    CreatedAtUtc = DateTime.UtcNow,
                    UpdatedAtUtc = DateTime.UtcNow,
                };
                await _repo.AddOpportunityAsync(opp, ct);
                dealId = opp.Id;
                createdDeal = opp;
            }
            conversation.OpportunityId = dealId;
        }

        // 9. Log message(s) as deal Activities — only if the org has an active
        //    "message" activity type (matched by Code, not display name). When the
        //    thread first gets a deal we backfill the WHOLE prior conversation
        //    (greeting, the lead form, any page replies) so the deal carries the
        //    full history; afterwards each new message logs on its own. Labels
        //    show WHO spoke: "{name} (Customer):" vs "{page} (Page):".
        var msgType = await _repo.GetMessageActivityTypeAsync(orgId, ct);
        if (msgType != null)
        {
            var customerLabel = $"{person.FirstName} {person.LastName}".Trim() + " (Customer)";
            var pageLabel = $"{connection.PageName} (Page)";

            if (!dealWasLinked)
            {
                // Backfill the already-mirrored messages. The current message
                // isn't persisted yet, so it's added separately just below.
                var prior = await _repo.GetMessagesForConversationAsync(conversation.Id, ct);
                foreach (var h in prior)
                {
                    var label = h.Direction == "outbound" ? pageLabel : customerLabel;
                    await _repo.AddActivityAsync(new Activity
                    {
                        OrganizationId = orgId,
                        OpportunityId = dealId,
                        PersonId = person.Id,
                        SalesPersonId = dealOwner,
                        ActivityTypeId = msgType.Id,
                        Type = "Message",
                        Subject = BuildSubject(label, h.Text),
                        Timestamp = h.SentAtUtc,
                    }, ct);
                }
            }

            // The current (triggering) inbound message.
            await _repo.AddActivityAsync(new Activity
            {
                OrganizationId = orgId,
                OpportunityId = dealId,
                PersonId = person.Id,
                SalesPersonId = dealOwner,
                ActivityTypeId = msgType.Id,
                Type = "Message",
                Subject = BuildSubject(customerLabel, text),
                Timestamp = sentAtUtc,
            }, ct);
        }

        connection.LastSyncAtUtc = DateTime.UtcNow;

        await _repo.SaveChangesAsync(ct);
        _logger.LogInformation(
            "Meta ingest: org {OrgId} page {PageId} psid {Psid} → person {PersonId} (new={IsNew}) deal {DealId} backfilled={Backfill} activity={Activity}",
            orgId, connection.PageId, senderPsid, person.Id, isNewPerson, dealId, !dealWasLinked, msgType != null);

        // Forward the saved lead to the sales team's Google Chat space (path ①:
        // incoming webhook, no bot). Only on a brand-new deal — reusing an
        // existing/open deal must not re-notify. The notifier no-ops when no
        // webhook URL is configured and never throws, so it's safe post-save.
        if (createdDeal != null)
        {
            var ownerName = await ResolveOwnerName(dealOwner, orgId, ct);
            await _chat.PostNewLeadAsync(createdDeal, person, ownerName, MessengerSourceName, ct);
        }
    }

    /// <summary>Resolve a display name for the deal owner from the active sales
    /// pool. Returns null (→ "Unassigned" in the card) when the id isn't a
    /// current sales member (e.g. the admin who connected the Page).</summary>
    private async Task<string?> ResolveOwnerName(int ownerUserId, int orgId, CancellationToken ct)
    {
        var members = await _repo.GetSalesMembersAsync(orgId, ct);
        var m = members.FirstOrDefault(x => x.UserId == ownerUserId);
        return m == null ? null : $"{m.FirstName} {m.LastName}".Trim();
    }

    public async Task IngestOutboundMessageAsync(
        MetaPageConnection connection,
        string senderPsid,
        string? mid,
        string? text,
        string? attachmentsJson,
        DateTime sentAtUtc,
        CancellationToken ct,
        string? pageName = null,
        bool isAutoReply = false)
    {
        var orgId = connection.OrganizationId;

        // 0. Recency gate — mirror the Page's own replies only for recent threads
        //    (same cutoff as inbound). Skips old page replies pulled by a backfill.
        if (sentAtUtc < connection.LeadCutoffUtc)
            return;

        // 1. Idempotency — re-syncing the same message is a no-op.
        if (!string.IsNullOrEmpty(mid) && await _repo.MessageExistsByMidAsync(mid, ct))
            return;

        // 2. The thread must exist for us to attribute the reply. If a customer
        //    never messaged in (page-initiated), mirror the thread so the reply
        //    isn't lost — but never create a Person/deal off an outbound message.
        var conversation = await _repo.GetConversationByPsidAsync(connection.Id, senderPsid, ct);
        if (conversation == null)
        {
            conversation = new MetaConversation
            {
                Id = Guid.NewGuid(),
                OrganizationId = orgId,
                MetaPageConnectionId = connection.Id,
                SenderPsid = senderPsid,
                CreatedAtUtc = DateTime.UtcNow,
                LastMessageAtUtc = sentAtUtc,
            };
            await _repo.AddConversationAsync(conversation, ct);
        }

        // 3. Persist the outbound message (full-fidelity source of truth).
        await _repo.AddMessageAsync(new MetaMessage
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            OrganizationId = orgId,
            MetaMessageId = string.IsNullOrEmpty(mid) ? null : mid,
            Direction = "outbound",
            Text = Truncate(text, 4000),
            AttachmentsJson = attachmentsJson,
            SentAtUtc = sentAtUtc,
            CreatedAtUtc = DateTime.UtcNow,
        }, ct);

        // 4. Update thread metadata. An outbound (agent) reply does NOT add to
        //    the unread count — it's our own message.
        var pageLabel = string.IsNullOrWhiteSpace(pageName) ? connection.PageName : pageName!.Trim();
        conversation.LastMessageAtUtc = sentAtUtc;
        conversation.LastMessagePreview = Truncate($"{pageLabel}: {text}", 500) ?? $"{pageLabel}: [attachment]";
        conversation.UpdatedAtUtc = DateTime.UtcNow;

        // Human takeover: a genuine agent reply (NOT the bot's own mirrored reply)
        // permanently silences the auto-reply bot on this thread. The bot's own
        // replies pass isAutoReply=true; its echoes are deduped away by the mid
        // idempotency check above before reaching here.
        if (!isAutoReply && conversation.AutoReplyDisabledAtUtc == null)
            conversation.AutoReplyDisabledAtUtc = DateTime.UtcNow;

        // 4b. Rep self-assignment. A genuine agent reply that introduces a sales
        //     member by name ("This is Earl") claims the lead for that rep:
        //     remember them on the thread (so a deal created later by the
        //     lead-form gate is owned by them, not round-robin) and reassign the
        //     contact + deal now if they already exist. Bot replies never match.
        if (!isAutoReply)
        {
            var reps = await _repo.GetSalesMembersAsync(orgId, ct);
            var introUserId = MatchRepIntro(text, reps);
            if (introUserId is int repId)
            {
                conversation.SelectedOwnerUserId = repId;
                await AssignLeadToRepAsync(conversation, orgId, repId, ct);
            }
        }

        // 5. Log as a deal Activity — only if the thread already has a linked
        //    deal (created by an earlier inbound message) and the org has a
        //    "message" activity type. Attributed to the Page (sales side).
        if (conversation.OpportunityId is Guid dealId)
        {
            var msgType = await _repo.GetMessageActivityTypeAsync(orgId, ct);
            if (msgType != null)
            {
                // The deal owner is the rep who handles this thread; fall back to
                // the admin who connected the Page when the lead is unowned.
                var salesPersonId = connection.CreatedByUserId;
                if (conversation.PersonId is Guid pid)
                {
                    var owner = (await _repo.GetPersonByIdAsync(orgId, pid, ct))?.OwnerUserId;
                    if (owner is int oid) salesPersonId = oid;
                }

                await _repo.AddActivityAsync(new Activity
                {
                    OpportunityId = dealId,
                    SalesPersonId = salesPersonId,
                    ActivityTypeId = msgType.Id,
                    Type = "Message",
                    Subject = BuildSubject($"{pageLabel} (Page)", text),
                    Timestamp = sentAtUtc,
                }, ct);
            }
        }

        connection.LastSyncAtUtc = DateTime.UtcNow;
        await _repo.SaveChangesAsync(ct);
        _logger.LogInformation(
            "Meta ingest (outbound): org {OrgId} page {PageId} psid {Psid} → conversation {ConvId} activity={Activity}",
            orgId, connection.PageId, senderPsid, conversation.Id, conversation.OpportunityId != null);
    }

    /// <summary>
    /// Matches a rep self-introduction ("this is Earl", "I'm Earl", "I am Earl")
    /// against the active sales pool and returns the member's user id, else null.
    /// Requires the intro phrase AND a member's first name — a bare name mentioned
    /// in passing does NOT match (decision: parse the self-intro, not any mention).
    /// First member in the pool order wins on the rare duplicate-first-name tie.
    /// </summary>
    private static int? MatchRepIntro(string? text, IReadOnlyList<MetaSalesMember> reps)
    {
        if (string.IsNullOrWhiteSpace(text) || reps.Count == 0) return null;
        foreach (var rep in reps)
        {
            var first = rep.FirstName?.Trim();
            if (string.IsNullOrWhiteSpace(first)) continue;
            // e.g. "Hi, this is Earl from Luftcrete" / "I'm Earl" / "I am Earl".
            var pattern = $@"\b(?:this is|i\s+am|i'?m)\s+{Regex.Escape(first)}\b";
            if (Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase))
                return rep.UserId;
        }
        return null;
    }

    /// <summary>
    /// Assigns the lead to the rep who introduced themselves: reassigns the
    /// contact (fill-only, like the manual contact reassign) and the deal —
    /// the deal change logs reassignment + Opportunity history, mirroring the
    /// manual <c>OpportunityService.ReassignAsync</c>. No-op when nothing yet
    /// exists or it is already owned by that rep.
    /// </summary>
    private async Task AssignLeadToRepAsync(MetaConversation conversation, int orgId, int repId, CancellationToken ct)
    {
        if (conversation.PersonId is Guid personId)
        {
            var person = await _repo.GetPersonByIdAsync(orgId, personId, ct);
            if (person != null && person.OwnerUserId != repId)
            {
                person.OwnerUserId = repId;
                person.UpdatedAtUtc = DateTime.UtcNow;
            }
        }

        if (conversation.OpportunityId is Guid dealId)
        {
            var deal = await _repo.GetOpportunityByIdAsync(orgId, dealId, ct);
            if (deal != null && deal.OwnerUserId != repId)
            {
                var fromUserId = deal.OwnerUserId;
                deal.OwnerUserId = repId;
                deal.UpdatedAtUtc = DateTime.UtcNow;

                await _repo.AddReassignmentHistoryAsync(new ProspectReassignmentHistory
                {
                    OpportunityId = dealId,
                    OrganizationId = orgId,
                    FromUserId = fromUserId,
                    ToUserId = repId,
                    ReassignedByUserId = repId, // self-assigned by the introducing rep
                    Reason = "Self-assigned via Messenger introduction",
                }, ct);

                await _repo.AddOpportunityHistoryAsync(new OpportunityHistory
                {
                    Id = Guid.NewGuid(),
                    OpportunityId = dealId,
                    OrganizationId = orgId,
                    Type = "DealReassigned",
                    OldValue = $"OwnerUserId:{fromUserId}",
                    NewValue = $"OwnerUserId:{repId}",
                    ChangedByUserId = repId,
                    CreatedAtUtc = DateTime.UtcNow,
                }, ct);

                _logger.LogInformation(
                    "Meta rep intro: deal {DealId} reassigned {From} → {To} (org {OrgId})",
                    dealId, fromUserId, repId, orgId);
            }
        }
    }

    /// <summary>Activity subject = "{sender}: {message}" (or "[attachment]"),
    /// clamped to the Activity.Subject 200-char limit. The sender label makes
    /// the deal's activity feed show who spoke — the customer or the Page.</summary>
    private static string BuildSubject(string sender, string? text)
    {
        var body = string.IsNullOrWhiteSpace(text) ? "[attachment]" : text!.Trim();
        return Truncate($"{sender}: {body}", 200)!;
    }

    private static string? Coalesce(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static bool IsBlankOrNamePlaceholder(string? s) =>
        string.IsNullOrWhiteSpace(s) || NamePlaceholders.Contains(s.Trim(), StringComparer.OrdinalIgnoreCase);

    private static string? Truncate(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return null;
        s = s.Trim();
        return s.Length <= max ? s : s[..max];
    }
}
