# CRM → Meta Messenger auto-reply (Send API) — EXTENDS `Skills/meta.md`

**Status:** 🟢 **SHIPPED 2026-06-25 — in the .NET API as a pull-based background bot** (no webhook). **Ken chose to skip the Meta-developer/webhook setup**, so auto-reply runs inside the existing Graph **sync poller** (`MetaSyncBackgroundService` → `MetaGraphReader`): when you deploy to IIS it just runs. A standalone **Node script** (`Scripts/meta-auto-reply.mjs`) also exists as a manual/testing tool. The original .NET+**webhook** design (locked decisions A1–A10) is kept lower down as a deferred alternative.

> ### ✅ SHIPPED — .NET pull-based auto-reply bot (the live path)
> Runs inside the API's Graph sync poll — **no webhook, no separate process, no Meta-developer setup**. On each poll, after a conversation's messages are ingested, `MetaAutoReplyService` decides one reply:
> - **confirm** — lead qualified (deal opened by the lead-form gate) & not yet confirmed → "forwarded to our engineer";
> - **FAQ** — message matches a Level-1 topic → that answer + the lead CTA;
> - **prompt** — not a lead yet & not yet prompted → the lead-form ask.
>
> **Stops on human takeover (Ken's requirement):** when the poller pulls a Page-side reply the bot did NOT send (a real agent), `MetaConversation.AutoReplyDisabledAtUtc` is set and the bot goes **silent on that thread permanently**. (The bot's own replies are mirrored with `isAutoReply=true` and deduped by mid, so they never trip this.)
>
> **Other guardrails:** only within the 24h window; only when the customer spoke last; one prompt + one confirmation per thread; `AutoReplyLastInboundMid` stops it re-replying to the same message each poll; rides the `LeadCutoffUtc` cutoff so old backfill is never touched.
>
> **Config:** `appsettings.json` → `Meta:AutoReply:{Enabled,WindowHours}` (mirrors `Meta:Sync`). Default Enabled=true; needs `Meta:Sync:Enabled=true` too (it rides the poller). **Templates + FAQ:** `Services/Meta/MetaAutoReplyContent.cs` (seeded from the FAQ PDF; `[NEEDS INPUT]` items fall through to the prompt).
>
> **Files:** `MetaSendService` (Graph `POST /{pageId}/messages`), `MetaAutoReplyService` (decision), `MetaAutoReplyContent` (copy), 4 cols on `MetaConversation` (migration `20260625085352_AddMetaAutoReply`), `IngestOutboundMessageAsync(+isAutoReply)` for human-takeover detection, call wired in `MetaGraphReader`, DI in `Program.cs`. `dotnet build` 0 errors.
>
> **⚠️ App Review still applies:** sends reach only admin/dev/tester accounts until `pages_messaging` Advanced Access clears. Deploy to IIS → runs automatically.

---

> ### 🛠️ Also available — standalone Node script (manual/testing tool)
> **File:** `Scripts/meta-auto-reply.mjs` (Node 18+, no deps, no .NET, no DB, no webhook, no deploy). Sibling of `Scripts/meta-send-test.mjs`.
>
> **What it does each run:** pulls the Page's recent Messenger threads (`GET /{pageId}/conversations`), and for any thread whose latest message is **from the customer** and **within the 24h window**:
> - filled the lead form (Project + phone/email) and not yet confirmed → sends the **confirmation**;
> - else matches an **FAQ** topic → sends that answer + the lead CTA;
> - else not yet prompted → sends the **lead-form prompt**.
> A local `Scripts/meta-auto-reply-state.json` tracks `{prompted, confirmed, lastSeenMid}` per PSID so it never spams (one prompt + one confirmation per thread; FAQ answers fire once per *new* customer message).
>
> **It does NOT create CRM contacts/deals** — that stays the .NET pipeline's job (`MetaLeadService` via Graph sync, with the lead-form gate). This script is purely the **outbound reply** layer; the two are complementary.
>
> **Run it:**
> ```powershell
> $env:PAGE_TOKEN = "EAAG..."                       # raw Page token (Messenger → Generate access tokens)
> node Scripts/meta-auto-reply.mjs                   # DRY-RUN — prints what it WOULD send (no sends, no state saved)
> node Scripts/meta-auto-reply.mjs --live            # actually sends + saves state
> node Scripts/meta-auto-reply.mjs --live --watch    # loop every POLL_INTERVAL_MIN (default 15)
> ```
> Defaults: `PAGE_ID` = Luftcrete `204323436089372`; `REPLY_WINDOW_HOURS=24`; `MAX_THREADS=100`. Schedule with Windows Task Scheduler / cron (single run) or use `--watch`.
>
> **Content source:** templates + the Level-1 FAQ map are seeded from `Luftcrete Philippines — FB Messenger FAQ v1.pdf`, editable at the top of the script. Items still `[NEEDS INPUT]` in that doc (exact SRP/prices, delivery rates, Viber #) deliberately fall through to the lead-capture prompt instead of guessing.
>
> **⚠️ Two hard limits (Meta policy, not code):** (1) replies reach only **admin/dev/tester** accounts until `pages_messaging` **Advanced Access (App Review)** clears; (2) only within the **24h** window. Always `--dry-run` first; test with a tester account.
>
> **Lead-form regex fix (2026-06-25):** the real Luftcrete form labels are `Project Type & Location:` and `Complete Name/ Company Name:` — the original `Project:`-only regex never matched. Both the Node script AND the .NET `MetaLeadParser` (`ProjectRx`/`NameRx`) were widened to lenient `^project\b[^:\n]*[:\-]` matching. Without this the .NET lead-form gate would never qualify a real Luftcrete lead.

---

## (Below: original .NET + webhook design — DEFERRED, kept for reference)

**Status of this section:** 🟡 **PLANNED — not built.** This was the design playbook for a *webhook-driven .NET* implementation of the outbound half. Superseded for v1 by the Node script above (Ken didn't want the Meta-developer/webhook setup). Build from here only if/when moving auto-reply into the .NET real-time path.

> **Read `Skills/meta.md` first.** This extends it; every invariant there still holds (per-org encrypted credentials, tenancy by `PageId`→`OrganizationId`, the lead-form gate, FacebookId dedupe). This doc only adds the reply path.

---

## THE GOAL

> When a customer messages a connected Page, the CRM **auto-replies via the Graph API** asking for the lead form (**Name / Number / Project**). The customer fills it → the existing **lead-form gate** (`MetaLeadParser.IsQualifiedLead`) creates the Contact + Deal → the bot sends a **thank-you confirmation**. The bot is the *front half* that collects the lead; the lead-form gate is the *back half* that saves it.

The Send API is **not a separate API** — it is the Graph endpoint `POST /{pageId}/messages` on `graph.facebook.com`, called with the **same encrypted Page token** the conversation reader already uses. `Scripts/meta-send-test.mjs` already proves the call works.

---

## LOCKED DECISIONS (answered 2026-06-25 — build to these)

| # | Decision | Choice |
|---|---|---|
| A1 | **Bot behavior** | **Ask + confirm.** On first inbound on a thread with no qualified lead, send the lead-form **prompt** (once per thread). When the lead-form gate qualifies (Contact + Deal created), send a **thank-you confirmation** (once per thread). **No nagging / no re-prompt** in between. |
| A2 | **Message config** | **Per-org + toggle.** An `AutoReplyEnabled` flag + editable **prompt** and **confirmation** templates live on `MetaPageConnection`; the admin edits them in Settings. Code supplies sensible defaults when a template is null. |
| A3 | **Trigger source** | **Webhook only / real-time.** The reply is sent from the **inbound webhook path** the instant a message arrives. The **Graph pull/sync poller NEVER auto-replies** (avoids up-to-15-min stale replies and re-sync loops). |
| A4 | **Rollout** | **Opt-in, default OFF, testers first.** Ships disabled (`AutoReplyEnabled = false`). Enabled per-org explicitly. Reaches real customers only after `pages_messaging` **Advanced Access (App Review)** clears; testers/admins/devs work before that. |
| A5 | **Read-only invariant** | **Explicitly broken, by design.** This is the first outbound path. Supersedes `meta.md` decision #2 **only when `AutoReplyEnabled` is true**; with the flag off, the system stays fully read-only. |
| A6 | **Messaging window** | Send with `messaging_type = "RESPONSE"`. Because the reply is triggered by a fresh inbound message, we are **always inside the 24-hour window** — no message tags needed. Never send from a stale/poller context. |
| A7 | **Once-per-thread guard** | Prompt and confirmation are each sent **at most once per conversation**, tracked by timestamps on `MetaConversation` (`AutoReplyPromptedAtUtc`, `AutoReplyConfirmedAtUtc`). Idempotent across webhook retries. |
| A8 | **Loop / echo safety** | Only **inbound** customer messages can trigger a reply. Never reply to the Page's own echoes (`is_echo`) or to `from.id == pageId`. The message we send is mirrored as an **outbound `MetaMessage`** using the **mid returned by the Send API**, so the `message_echoes` redelivery dedupes on it. |
| A9 | **Message format** | **Plain text only** in v1 of auto-reply. No quick-reply buttons, no templates/cards, no attachments. (Revisit later.) |
| A10 | **Channels** | **Messenger DMs only** — same as base. No IG / comments / WhatsApp. |

---

## ARCHITECTURE (planned)

### New: `Services/Meta/IMetaSendService` + `MetaSendService`
- `Task<string?> SendTextAsync(MetaPageConnection conn, string psid, string text, CancellationToken ct)` —
  `POST {GraphBase}/{conn.PageId}/messages?access_token=<decrypted>` with body:
  ```json
  { "recipient": { "id": "<PSID>" }, "messaging_type": "RESPONSE", "message": { "text": "<text>" } }
  ```
  Returns the sent **`message_id`** (mid) on success, `null` on a non-fatal failure (logged).
- Uses the named `"Meta"` `IHttpClientFactory` client + `IConnectionCrypto.Unprotect` for the token (mirror `MetaGraphReader`). Decode Graph errors the same way (`190` bad token, `10/200` needs App Review, `10/2018278` outside 24h window, `100/2018001` PSID not from this Page).
- Register `AddScoped` in `Program.cs`. Reuses Graph version `v21.0` (keep in lockstep with `MetaGraphReader`/`meta-send-test.mjs`).

### Wiring — orchestrate in the **webhook controller**, not the lead service
Keep `MetaLeadService` pure (it must stay usable by the read-only poller). Plan:
1. `IMetaLeadService.IngestInboundMessageAsync` returns a small **result** instead of `void`, e.g. `enum IngestOutcome { Skipped, MirroredOnly, Qualified, ContinuedThread }` (`Qualified` = a Contact+Deal was created *on this message*).
2. `MetaWebhookController.ProcessEvent`, after ingest, calls a thin **auto-reply orchestrator** only for **inbound** events:
   - `if (!conn.AutoReplyEnabled) return;`
   - Load the conversation (by `connectionId` + psid).
   - **Confirmation:** if outcome == `Qualified` and `AutoReplyConfirmedAtUtc == null` → send confirmation template, stamp `AutoReplyConfirmedAtUtc`, mirror the sent message (outbound) with the returned mid.
   - **Prompt:** else if outcome == `MirroredOnly` (not yet a lead) and `AutoReplyPromptedAtUtc == null` → send prompt template, stamp `AutoReplyPromptedAtUtc`, mirror the sent message.
   - Never both in the same turn; never on `ContinuedThread`/`Skipped`.
3. The **poller path (`MetaGraphReader`/`MetaSyncBackgroundService`) does NOT call the orchestrator** (decision A3).

> Mirroring the sent reply reuses `MetaLeadService.IngestOutboundMessageAsync` (already exists) with the Send-API mid, so the activity feed shows `"{Page} (Page): <reply>"` and the later `message_echoes` webhook dedupes on the mid (A8).

---

## DATA MODEL DELTAS (1 migration)

### `MetaPageConnection` (+4 columns)
```
AutoReplyEnabled       bool        NOT NULL  default false   -- master switch (A4)
AutoReplyPromptText    string?     (nullable)                -- lead-form ask; null → code default
AutoReplyConfirmText   string?     (nullable)                -- thank-you; null → code default
-- (optional later) AutoReplyLastErrorUtc / AutoReplyStatus for surfacing send failures
```

### `MetaConversation` (+2 columns — once-per-thread guards, A7)
```
AutoReplyPromptedAtUtc    DateTime?   -- set when the prompt was sent (null = never)
AutoReplyConfirmedAtUtc   DateTime?   -- set when the confirmation was sent (null = never)
```

Migration name suggestion: `AddMetaAutoReply`. Auto-applies at startup via `db.Database.Migrate()`.

**Default templates (code constants, used when the per-org text is null):**
- Prompt: `"Hi! Thanks for messaging {PageName}. To help you faster, please send:\nName:\nNumber:\nProject:"`
- Confirmation: `"Thanks {FirstName}! We've logged your inquiry for \"{Project}\" and a team member will reach out shortly."`
- Token substitution is a tiny string replace (`{PageName}`, `{FirstName}`, `{Project}`) — no templating engine.

---

## ORG-FACING CONFIG (API + web + mobile)

- **DTOs** — extend `MetaPageConnectionResponse` (+ `autoReplyEnabled`, `autoReplyPromptText`, `autoReplyConfirmText`) and `UpdatePageConnectionRequest` (same, all optional → fill-blanks/update semantics like the existing token fields).
- **`MetaService.UpdateConnectionAsync`** — persist the three fields when supplied.
- **Web (`CRMMHIWEB/crmmhiweb`)** — in `src/pages/Settings/MetaSection.tsx`'s active-connection card: an **Auto-reply** section = a toggle + two textareas (prompt, confirmation) + Save. Show a note: *"Replies real customers only after App Review; testers work now."*
- **Mobile (`MHIMOBILECRM`)** — optional; mirror into `meta-connection-screen.tsx` if desired. Not required for go-live.
- Still **GET + POST only** (house convention) — config writes go through the existing `POST /api/meta/page-connection/update`.

---

## GATES & LIMITS (document; mostly external)

- **`pages_messaging` Advanced Access** — required to message the general public. Standard Access = testers/admins/devs only. Same App-Review pole as receiving public messages (Business Verification + privacy policy + screencast — see `META_HANDOFF.md` "Going public").
- **24-hour window** — satisfied automatically (A6); reply is immediate. Do not build a delayed/scheduled sender on this path.
- **Webhook must be live** — auto-reply rides the webhook (A3). Until `messages` is subscribed + the build is deployed, the poller mirrors messages but **cannot** auto-reply. (Subscribe `message_echoes` too if you want the echo-dedupe path in A8.)
- **Rate** — one prompt + one confirmation per thread (A7); negligible volume.

---

## BUILD / GO-LIVE CHECKLIST (when implementing)

1. Models: +4 cols on `MetaPageConnection`, +2 on `MetaConversation`; Fluent config; `dotnet ef migrations add AddMetaAutoReply`.
2. `IMetaSendService` + `MetaSendService` (Graph `POST /{pageId}/messages`); register `AddScoped`.
3. `IngestInboundMessageAsync` returns `IngestOutcome`; add the auto-reply orchestrator to `MetaWebhookController` (inbound only); poller untouched.
4. Mirror sent replies via `IngestOutboundMessageAsync` with the Send-API mid.
5. DTOs + `UpdateConnectionAsync` + web Settings UI.
6. `dotnet build` clean.
7. **Deploy** API + web (auto-reply only fires once the **webhook is live** — `messages` subscribed + new build deployed).
8. **Tester smoke test:** enable auto-reply for Luftcrete → as a tester, message the Page with no form → confirm the **prompt** arrives once (and only once on a retry). Reply with `Name/Number/Project` → confirm the Contact+Deal are created (gate) AND the **confirmation** arrives once. Confirm the sent replies appear as outbound `MetaMessage` + `(Page)` activities, with no duplicate from the `message_echoes` redelivery.
9. Public launch only after `pages_messaging` Advanced Access is approved.

---

## OPEN QUESTIONS (for Ken, before/while building)

1. **Exact template wording** — confirm the default prompt + confirmation text (and whether the confirmation should name the assigned rep / give next steps / hours).
2. **Re-prompt on partial form?** A1 says no nagging. If a customer sends only a name (no project), do we stay silent, or send one gentle "we still need your Project" nudge? (Currently: silent until fully qualified.)
3. **Confirmation when a human already replied?** If a sales rep jumps in before the form is complete, should the bot still send its confirmation later? (Default plan: yes, once qualified — it's harmless and once-only.)
4. **Surface send failures** — add `AutoReplyLastErrorUtc`/status to the Settings card so an admin sees a dead token, or just log? (Default: log only in v1.)

---

## TL;DR
Opt-in (default OFF) per-org auto-reply that **extends the read-only base**. On an inbound Messenger message, the **webhook** (never the poller) sends a Graph `POST /{pageId}/messages` reply using the existing encrypted Page token: a **lead-form prompt** if the thread isn't a qualified lead yet, or a **thank-you confirmation** the moment the lead-form gate creates the Contact+Deal — each **once per thread**, always within the 24h window, never to echoes. Sent replies are mirrored as outbound `MetaMessage` + `(Page)` activities (deduped by the Send-API mid). New config columns on `MetaPageConnection` (+ guards on `MetaConversation`); admin edits the toggle + templates in Settings. Public reach needs `pages_messaging` Advanced Access; testers work now. Build to the locked decisions above.
