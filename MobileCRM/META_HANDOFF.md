# Meta (Facebook Page) Messenger Integration — Handoff

**Date started:** 2026-06-22
**Last updated:** 2026-07-15
**Status:** Two layers, two deploy states:
- **Webhook layer (push)** — BUILT across **API + web + mobile** and **DEPLOYED** to the public host; the **GET verify handshake is confirmed live** against production. Awaiting the first inbound message (`Last Synced = never`) pending the Meta dashboard `messages` subscription + a tester smoke test (see "Remaining: go-live"). **2026-06-29:** the webhook now also triggers the auto-reply bot in **real time** (no longer poller-only) — see 2026-06-29 section.
- **Graph pull/sync layer (poll)** — BUILT 2026-06-24 (API endpoint + reader + 15-min poller + web **Sync now** button; all builds/typechecks clean) but **NOT DEPLOYED** — lives only in local source. The live server still runs the pre-sync build, so on-demand/auto sync does nothing on prod until a redeploy (see the ⚠️ callout below). Not yet runtime-tested against the live Graph API.
- **Auto-reply bot (.NET)** — BUILT 2026-06-25 in the API. Originally poller-only; **2026-06-29** it now fires on **both** the live webhook (instant) **and** the poller (safety net), and gained a **"talk to a person" handoff** + FAQ content aligned to the PDF. **NOT DEPLOYED.** See sections below.
- **Rep self-introduction → owner assignment (.NET)** — BUILT 2026-06-26; when a sales rep replies "This is Earl" in a thread, the lead is assigned to **Earl** instead of round-robin. Code **NOT DEPLOYED**, but its **DB migration IS already applied** to prod (see 2026-06-26 section). The "send the assigned rep a link" half is a **web-only** change in `CRMMHIWEB` (also built, not deployed).

### Session changelog — 2026-07-15 (quick reference)

**Decision (Ken): both "remaining gates" are DISREGARDED — they no longer block go-live.**
1. ~~**Meta App Review** for `pages_messaging` Advanced Access (public reach)~~ — **disregarded.** Ken is fine with tester/admin-only reach; not pursuing Advanced Access / Business Verification for now.
2. ~~**`[NEEDS INPUT]` content** (prices/SRP, delivery rates, Viber #)~~ — **disregarded.** Those questions keep falling through to the lead-capture prompt on purpose; no need to source values from Gavin/EJ.

**Net effect:** the only work left is a pure **deploy**, no code:
1. **Commit** the Meta codebase (still all `??`/untracked in git).
2. **Deploy** the `MobileCRM` API to `api-crmmobile.myvancloud.com` (migrations auto-apply at startup; the two Meta migrations `AddMetaAutoReply` + `AddMetaConversationSelectedOwner` are **already applied to prod** → skipped).
3. **Flip 2 Meta-dashboard toggles** — subscribe `messages` (+ `message_echoes` for page-reply capture) and confirm the Page is connected under "Generate access tokens → Connect Pages".

Everywhere below that says "App Review still gates non-tester reach" or "`[NEEDS INPUT]` from Gavin/EJ" is now **moot per this decision** — left in place for history, but not a blocker.

### Session changelog — 2026-07-01 (quick reference)

**✅ Features / work accomplished today:**
1. **Google Chat new-lead notification script** — NEW, built + dry-run-verified against the live DB. Posts each newly-created lead (deal + contact + owner + stage + amount + deep link) to a Google Chat space via an incoming webhook (no Cloud bot). `Scripts/googlechat-new-leads.mjs` + `Scripts/package.json`. Only a webhook URL is needed to go live.
2. **Verified the auto-reply bot + rep self-intro features are complete** — confirmed both are fully coded, wired, and building clean (0/0); no implementation work remains, only deploy + Meta-dashboard toggles.
3. **Duplicate contacts/deals merge — plan designed** (decisions locked; not yet built).
4. **Docs/memory updated** — `Skills/googlechatdealnotifications.md` rewritten to lead with the webhook path; new memory `googlechat-webhook-not-bot`; this handoff entry.

**🔴 PRODUCTION ACTIONS TAKEN (live DB, via Supabase SQL):**
- **Deleted duplicate org 5** (`LUFTCRETE PHILIPPINES`) — was a near-empty dupe (1 member = Kristine/user 8, 1 contact = Mary Mae Amaca, 0 deals). Deleted the contact first (Persons→Organizations is RESTRICT), then the org, in one transaction. Verified: org 5 gone; Kristine intact + still Admin in org 9. **There are still 3→2 Luftcrete orgs:** org **4** (`Luftcrete Philippines ` trailing space, fully empty — left in place, flagged for optional cleanup) and org **9** (`LUFTCRETE PHILIPPINES OPC`, the real one: 10 members, 813 contacts, 355 deals). ⚠️ Do NOT confuse orgs — **9 is the live Luftcrete**; the Meta connection + all real data live there.
- **Populated `Users.GoogleChatSpace` for the 7 org-9 reps** from Ken's Chat links (normalized `spaces/<id>`). Mapping + caveats recorded in `Skills/googlechatdealnotifications.md` ("NOTE — org 9 reps' GoogleChatSpace populated"). ⚠️ Derived from `chat.google.com/app/chat/…` deep-links (not the Chat API); feed the DM-bot path only, which still needs bot creds + deploy to actually send. Reversible (null the column).

**Verify + plan + adjacent-feature session — NO Meta code changed.** No new migration; `dotnet build` still 0 errors.

| # | What | Outcome |
|---|------|---------|
| 1 | **Verified the two "built, not deployed" Meta features** (auto-reply bot, rep self-intro → owner) | Both are **fully implemented, wired end-to-end, config flags `true`, build clean**. Nothing left to code. Confirmed `MetaWebhookController` real-time auto-reply wiring (lines 173–187) + `MetaLeadService` `MatchRepIntro`/`AssignLeadToRepAsync` are real, not stubs. |
| 2 | **Discovered: the entire Meta codebase is UNCOMMITTED** | Every Meta file shows `??` (untracked) in git; the API is also running only locally (`dotnet run`, prod DB, Sync+AutoReply enabled). "Functional on the server" = commit → deploy → 2 Meta-dashboard toggles (`messages`, `message_echoes`). No code work. |
| 3 | **Duplicate contacts/deals — merge PLAN drafted (not implemented)** | Decisions locked: admin-confirmed review (no auto-merge); match on PSID / normalized phone / email / fuzzy name+company; **admin picks surviving record + resolves each field**. Mapped every FK to re-point (Reservation is RESTRICT → re-point before delete; `Itinerary`/`Task` `OpportunityId` are unconstrained columns). Proposed a `MergeAudit` table. Source-agnostic (not just FB leads). |
| 4 | **Google Chat lead notifications — incoming-webhook script BUILT + dry-run-verified** | Ken chose a webhook script over the Cloud bot. New: `Scripts/googlechat-new-leads.mjs` + `Scripts/package.json`. Full detail in `Skills/googlechatdealnotifications.md §①`. Needs a webhook URL to send. |

⚠️ **Deploy blocker unchanged:** the Meta features (and the merge plan, once built) still need the API committed + redeployed; App Review still gates non-tester reach.

### Session changelog — 2026-06-29 (quick reference)

All BUILT this session, `dotnet build` 0 errors, **NOT deployed**. **No migration** — reuses existing columns only.

| # | Change | Surface | Notes |
|---|--------|---------|-------|
| 1 | **Auto-reply now fires on the live webhook (real time)** — not just the 15-min poller | API | `MetaWebhookController.ProcessEvent` calls `MaybeReplyAsync` after ingesting an inbound msg; poller stays as safety net |
| 2 | **"Talk to a person" handoff** — replies offer it; on "yes"/explicit request the bot hands the thread to a human | API | reuses `AutoReplyDisabledAtUtc`; no new column |
| 3 | **FAQ content aligned to the PDF** — full Mega 3/4/5/6 + Flexi 3/4/5/6 panel list; tech-specs answer now asks for email/Viber | API | `MetaAutoReplyContent.cs` only |

---

## 2026-06-29 — real-time webhook auto-reply + "talk to a person" handoff + FAQ alignment

> Mark O (via Ken): replies *"should answer their questions… level 1 replies, if location → location reply, if product → product reply… and ask if they want to talk to a person… dapat naay reply sah"* (there should be a reply, in real time). Then: *"make sure we are following [the FAQ PDF] process."*

Three changes, all in the **.NET API**, **no DB migration** (reuse existing `MetaConversation` columns), `dotnet build` 0 errors, **NOT deployed**.

### A. Auto-reply fires in real time on the webhook (was poller-only)

**Problem found:** `MaybeReplyAsync` was called from **exactly one place** — `MetaGraphReader` (the 15-min Graph poller). The **webhook** (`MetaWebhookController`) only *ingested* inbound messages; it never triggered the bot. So even with `Meta:AutoReply:Enabled=true`, a live customer message got no reply until the next poll (up to ~15 min) — or never, if that connection wasn't being polled.

**Fix:** `MetaWebhookController.ProcessEvent` now, right after `IngestInboundMessageAsync`, decrypts the Page token (`IConnectionCrypto.Unprotect(conn.PageAccessTokenCiphertext)`, skip + log on failure) and calls `_autoReply.MaybeReplyAsync(conn, token, psid, null, new MetaLastMessage(IsInbound:true, mid, text, sentAtUtc), ct)`.

**Why it's safe to run on both paths:** `MaybeReplyAsync` is self-contained and re-checks every gate (enabled, `AutoReplyDisabledAtUtc`, 24h window, **idempotency by `AutoReplyLastInboundMid`**). The mid-idempotency is the key: if the poller later re-sees the same webhook message, the guard already matches → no second reply. Webhook = normal real-time path; poller = safety net for missed deliveries. `IMetaAutoReplyService` is already `AddScoped`, so injecting it into the controller is fine.

### B. "Talk to a person" handoff

> The FAQ process (and Mark O) want every reply to offer a human, and a "yes" to connect them.

- **Offer:** `MetaAutoReplyContent.TalkToPersonOffer` is appended to FAQ answers and embedded in the first-touch prompt ("Would you like to talk to one of our Luftcrete engineers? Just reply YES…").
- **Intent detection:** `WantsHuman(text, botHasOffered)` — explicit requests (EN/TL: "talk to a person/someone", "human", "agent", "representative", "call me", "makausap", "may tao", "kausapin"…) always match; a **bare affirmative** ("yes/oo/opo/sige/sure/ok") matches **only when the bot has already offered** (so a stray "yes" with no context doesn't misfire). `botHasOffered` = prompted OR confirmed OR `AutoReplyLastInboundMid != null`.
- **On handoff:** sends `Handoff(name)` (acknowledges + collects the same business details) and sets **`AutoReplyDisabledAtUtc = now`** — the *existing* human-takeover flag — so the bot goes silent and a sales agent takes over. **No new column.** The customer's "yes" already bumped `UnreadCount` on ingest, surfacing the thread in the Inbox.

### C. FAQ content aligned to `Luftcrete Philippines — FB Messenger FAQ v1.pdf`

Verified each coded FAQ entry against the PDF. Two were updated to match:
- **Product line** — now the full list: `MEGA ALC (3m × 0.6m): Mega 3 75mm / 4 100mm / 5 125mm / 6 150mm` + `FLEXI ALC (2.44m × 0.6m): Flexi 3 75mm / 4 100mm / 5 125mm / 6 150mm` (was a condensed 2-line summary).
- **Tech specs / catalog** — now asks for the customer's **email (or Viber)** so the team can send the PDF (per the PDF's wording).

Other entries (AAC/legit, location, areas served, delivery, MOQ, payment, lead time, installers, confirmation) already matched. **Respected `[NEEDS INPUT]`:** prices/SRP, exact delivery rates, and the Viber # have **no FAQ entry on purpose** — those questions fall through to the lead-capture prompt instead of guessing. Gavin/EJ must still supply those before they can answer with real data.

### Files (API — `MobileCRM/MobileCRM`)

```
Controllers/MetaWebhookController.cs   inject IMetaAutoReplyService; call MaybeReplyAsync on inbound (real-time)
Services/Meta/MetaAutoReplyContent.cs  TalkToPersonOffer, Handoff(), WantsHuman(); product + tech-specs copy aligned to PDF
Services/Meta/MetaAutoReplyService.cs  handoff branch (sets AutoReplyDisabledAtUtc); FAQ now appends TalkToPersonOffer
```

### Deploy + still-open

- **Deploy:** redeploy the `MobileCRM` API. No migration to run (additive logic on existing columns). Once deployed, a live customer message should get an instant reply (subject to the same gates + App Review).
- **Level 2 (Claude contextual draft)** from the FAQ doc's "3-layer system" is **still not built** — we are on Level 1 (regex FAQ) only.
- **App Review** still gates non-tester reach; **prices/SRP/delivery rates/Viber #** still `[NEEDS INPUT]` from Gavin/EJ.

---

### Session changelog — 2026-06-26 (quick reference)

| # | Change | Surface | Notes |
|---|---|---|---|
| 1 | **Rep self-intro → owner assignment** — a sales rep's "This is Earl" reply assigns the lead to Earl (overrides round-robin); reassigns an existing deal too | API | migration `AddMetaConversationSelectedOwner`; new col `MetaConversation.SelectedOwnerUserId` |
| 2 | **Contact → linked deals list** + **deal "Share with sales rep" copy-link** | Web (`CRMMHIWEB`) | web-only; no API change (reuses `personId` deal filter); `tsc -b` clean |
| 3 | **DB migrations APPLIED to prod** — `AddMetaAutoReply` + `AddMetaConversationSelectedOwner` ran via `dotnet ef database update` | Database | schema now ahead of the deployed API; columns verified present |

**Verified (no change):** `Person.FacebookId` dedupe is **live in the DB** (column + `IX_Persons_OrganizationId_FacebookId` index applied; 3 of 2,876 contacts carry a PSID). Dedupe order in `MetaLeadService` is intact: linked person → PSID → field match; new contacts saved with `FacebookId`, phone/email-matched contacts get the PSID stamped (fill-blanks-only).

⚠️ **App Review still gates non-tester reach** — same as the rest of the Meta flow.

---

## 2026-06-26 — rep self-introduction assigns the lead (overrides round-robin)

> Ken: *"the auto reply checks on who replys… there should be a 'this is earl' sample so when this is clicked that contact and deal will be assigned to earl not round robin… the sales will introduce themselves… names from the organization member of sales not admins."*

**Behavior.** When a genuine **agent/Page reply** introduces a sales rep by name — `this is Earl`, `I'm Earl`, `I am Earl` — that rep **claims the lead**, overriding the round-robin pick. The form rule is unchanged (no Person/Opportunity until the lead form is filled); the intro only decides the **owner**.

**Locked decisions (Ken, 2026-06-26):**
- **Detection = parse the self-intro text.** Graph can't tell which human sent a Page reply, so we match on text. Requires the intro phrase **AND** an active sales member's first name — a name mentioned in passing does NOT match.
- **Names = active, non-admin sales pool** — the exact pool round-robin uses (`Admin`/`CoAdmin`/`Supervisor` and disabled users excluded).
- **If a deal already exists → reassign to the introducing rep** (logs reassignment history), even if round-robin already gave it to someone else.
- **No intro → round-robin fallback** (unchanged).
- **Implemented in the .NET API** this session.

**How it works.**
- New nullable column **`MetaConversation.SelectedOwnerUserId`** remembers the rep, so a deal the lead-form gate opens *later* is owned by them.
- Detection lives in **`MetaLeadService.IngestOutboundMessageAsync`** (genuine agent replies only — `isAutoReply` bot replies never match). `MatchRepIntro` regex: `\b(?:this is|i\s+am|i'?m)\s+{FirstName}\b` (case-insensitive); first member in pool order wins a duplicate-first-name tie.
- `AssignLeadToRepAsync` reassigns the existing Person (fill-only) and Opportunity, logging `ProspectReassignmentHistory` + `OpportunityHistory` (`Type="DealReassigned"`, `ReassignedByUserId` = the rep, `Reason="Self-assigned via Messenger introduction"`).
- On lead **creation** (`IngestInboundMessageAsync`): `OwnerUserId = SelectedOwnerUserId ?? round-robin`. Round-robin (and its cursor advance) only runs when no rep has self-assigned, so intros don't skew the rotation.
- Coexists with the existing **human-takeover** flag (a real agent reply already silences the bot). **~15-min pull latency** — the intro is captured on the next Graph sync.

**Files (API — `MobileCRM/MobileCRM`):**
```
Models/MetaConversation.cs          + SelectedOwnerUserId (nullable int)
Repositories/IMetaRepository.cs     + MetaSalesMember record; + GetSalesMembersAsync,
                                      GetOpportunityByIdAsync, AddReassignmentHistoryAsync, AddOpportunityHistoryAsync
Repositories/MetaRepository.cs        implementations
Services/Meta/MetaLeadService.cs    MatchRepIntro, AssignLeadToRepAsync, inbound owner override
Migrations/20260626033525_AddMetaConversationSelectedOwner.cs
```
`dotnet build` — 0 errors.

**⚠️ Ownership-rule note.** This is a NEW *automatic* ownership change driven by a chat message — the area the codebase otherwise guards (the time-based `ProspectAutoReassign/Release` workers were deliberately removed; see `MEMBER_PERFORMANCE_HANDOFF.md`). This one is **scoped strictly to the Messenger-lead path** and is **rep-initiated** (they chose to introduce themselves). It does **not** reintroduce any time/SLA-based reassignment.

### Web half — "send the assigned rep a link" (`CRMMHIWEB/crmmhiweb`, web-only)

Ken: generate a link on the created contact/deal to send to the assigned rep, and show the contact's linked deals.
- **`src/pages/Contacts/components/ContactDeals.tsx`** (new) — lists a contact's deals (role-aware: elevated → `/by-organization`, members → `/by-organization-and-user`, both with the existing `personId` filter — **no new API endpoint**); each row routes to `/opportunities/{id}`. Wired into both `ContactDetail.tsx` (page) and `ContactDetailModal.tsx` (modal closes itself before routing).
- **`OpportunityDetailModal.tsx`** — "Share with sales rep" row: read-only link + **Copy** button. Authenticated deep link to the **contact** page (`/contacts/{personId}`, which now lists the deal); falls back to `/opportunities/{id}` when the deal has no contact. One-line swap to point straight at the deal instead.
- Decisions: link → **contact detail**; **manual copyable** link (no auto push/notification); **authenticated** deep link (no public token). `tsc -b` clean. **Not deployed** — Ken builds/deploys the web himself.

### Database — migrations applied to prod (2026-06-26)

Ran **`dotnet ef database update`** against the live Supabase DB, applying the two pending migrations **in order** and recording them in `__EFMigrationsHistory` (so the next API deploy skips them — no "column already exists"):
- `20260625085352_AddMetaAutoReply` — 4 auto-reply cols on `MetaConversations`.
- `20260626033525_AddMetaConversationSelectedOwner` — `SelectedOwnerUserId`.

All columns nullable → additive, non-breaking. **Verified present** via `information_schema`. **The DB schema is now ahead of the deployed API** — the columns exist but nothing writes to them until the API is redeployed. Deploy the `MobileCRM` API to bring the rep-intro + auto-reply features live.

---

### Session changelog — 2026-06-25 (quick reference)

All BUILT this session, `dotnet build` 0 errors, **NOT deployed** (live API still pre-session). Migrations auto-apply at startup on deploy. Details in the dated sections below.

| # | Change | Surface | Notes |
|---|---|---|---|
| 1 | **Recent-chats-only cutoff** — per-connection `LeadCutoffUtc`; old messages create nothing | API | migration `AddMetaLeadCutoff`; backfills existing conn to deploy time |
| 2 | **Lead-form gate** — contact+deal only when form filled (Project + phone/email); else mirror only; backfill thread as activities on qualify | API | supersedes "every convo → a deal" |
| 3 | **`Person.FacebookId`** — PSID stored; returning-customer dedupe | API | migration `AddPersonFacebookId` |
| 4 | **Lead-form regex fix** — real labels `Project Type & Location:` / `Complete Name/ Company Name:` (Node + .NET `MetaLeadParser`) | API + script | gate never qualified before this |
| 5 | **Auto-reply bot (.NET, pull-based)** — prompt → FAQ → confirmation in the sync poll; **stops on human takeover**; opt-in `Meta:AutoReply:Enabled` | API | migration `AddMetaAutoReply`; content in `MetaAutoReplyContent.cs` |
| 6 | **Auto-reply Node script** — `Scripts/meta-auto-reply.mjs` (manual/test tool) | script | no .NET/DB; dry-run by default |

**PRODUCTION ACTION TAKEN (live now):** the **518 flood contacts/deals/conversations + 9,313 messages were hard-deleted** from org 9 (Ken reversed the earlier "do not delete"). All 518 were old backfill (messages back to Sept 2024). Verified 0 rows remain. See "lead-form gate + Facebook-id dedupe + production flood cleanup".

⚠️ **App Review still gates public messaging** (read + reply): only admin/dev/tester accounts work until `pages_messaging` Advanced Access clears.

### Session changelog — 2026-06-24 (quick reference)

Everything below was BUILT this session and **builds clean**, but **NOTHING is deployed yet** — the live API + web still run the pre-session build. Deploy matrix at the bottom of "Flood incident". Details in the linked sections.

| # | Change | Surface | Deploy needed |
|---|---|---|---|
| 1 | **Graph pull/sync** — read conversations via Page token → existing pipeline; `POST /api/meta/page-connection/sync` + 15-min poller (`Meta:Sync:Enabled=true`) | API | API |
| 2 | **Sync now** button on the Settings → Facebook Page card | Web | Web |
| 3 | **Sender attribution** — deal activities labelled `"{name} (Customer): …"` | API | API + re-sync |
| 4 | **Outbound (Page) replies captured** — `IngestOutboundMessageAsync`; logged `"{page} (Page): …"`. Both paths: Graph reader + webhook `is_echo` (needs `message_echoes` subscription for the webhook path) | API | API + re-sync |
| 5 | **Deals board per-stage load** — fixes "only INQUIRY shows" when one stage is huge | Web | Web |
| 6 | **Deals search broadened** — server-side across deal + contact (name/company/email/phone) + items + owner; sent to server in both views | API + Web | API + Web |

**Decisions taken (owner: Ken):** cleanup of the 502 flooded deals → **DO NOT DELETE** (nothing was deleted; investigation was read-only). Going-forward → **"deals only for NEW chats"** — ✅ **IMPLEMENTED 2026-06-25** as a per-connection `LeadCutoffUtc` recency gate (old threads create nothing; re-flood risk closed once the API redeploys). See "recent-chats-only cutoff" + "Flood incident".

> **NEW 2026-06-24 — Graph pull/sync path (read messages → save a copy now).** Added a second ingestion source so messages can be mirrored into the CRM **without** waiting on the webhook + App Review: a **Graph-API conversation reader** that pulls `GET /{pageId}/conversations?...messages{...}` with the stored Page token and runs every inbound message through the **same idempotent `MetaLeadService` pipeline** the webhook uses. Trigger it on demand with **`POST /api/meta/page-connection/sync`** (RequireAdmin), or via the **background poller — ENABLED in `appsettings.json`** (`Meta:Sync:Enabled=true`, `Meta:Sync:IntervalMinutes=15`; the code default is off, the config turns it on). Build clean. See "Graph pull/sync path" below.
>
> ⚠️ **NOT DEPLOYED YET (as of 2026-06-24).** The Graph pull/sync (API endpoint + reader + poller) and the web **Sync now** button exist **only in local source** — they build clean but have **not** been pushed to `api-crmmobile.myvancloud.com` or the web host. The live server still runs the **pre-sync build**, so:
> - The card on production shows the connection from the DB (real data — token tail `ORZC`, etc.) but **`Last Synced = never`** because no sync code is running there.
> - Clicking **Sync now** on the live site will hit a route the deployed API doesn't have yet (→ error / 404), and the 15-min poller isn't running on prod (its config isn't deployed).
> **To make sync actually work: (1) redeploy the `MobileCRM` API, (2) deploy the `crmmhiweb` web build, then (3) press Sync now.** Only then does the Graph read run and `Last Synced` flip. Also note the first sync will return conversations **only for admin/dev/tester accounts** until `pages_messaging` clears App Review (Graph error code 10/200 = permissions, not a bug).

**Production webhook (live):** `https://api-crmmobile.myvancloud.com/api/meta/webhook`
Verified 2026-06-24 — `GET ...?hub.mode=subscribe&hub.verify_token=<token>&hub.challenge=test12345` → echoes `test12345` (HTTP 200). That only succeeds if the verify token matches a stored connection, so the **Luftcrete connection exists in the DB** and Meta's "Verify and Save" will pass.

> **Full design playbook + locked decisions live in `Skills/meta.md`.** This file is the cross-surface handoff (what shipped, where, and what's left). When the two disagree, the code wins; then fix both docs.

---

## TL;DR

Connect a CRM **organization** to a Facebook **Page**. Every inbound **Messenger** message hits a webhook, gets mirrored read-only into the CRM, and is **auto-converted into a Person (contact) + an Opportunity (deal)**; each message is also logged as a deal **Activity** when the org has a `"message"` activity type. Credentials (Page token + app secret) are **per-org, encrypted at rest**, reusing the existing `IConnectionCrypto` DataProtection seam.

- **One Page ↔ one org** (both `PageId` and `OrganizationId` are unique). Tenancy on the inbound path is resolved **only** by matching the webhook's Page id to a `MetaPageConnection`.
- **Read-only** — agents reply inside Messenger; the CRM never sends. No backfill, no notifications, no token-expiry handling in v1.
- **Controllers expose GET + POST only** (house convention) — update/disconnect are POST sub-routes.

Sample test Page: **Luftcrete Philippines / 204323436089372** (token entered at runtime via the UI, never committed).

---

## What shipped, by surface

### API — `MobileCRM/MobileCRM`
- **Migration** `20260622072217_AddMetaConnection`: `Person.Email` → **nullable**; new tables `MetaPageConnections`, `MetaConversations`, `MetaMessages`. Auto-applies at startup via `db.Database.Migrate()`.
- **Models** `Models/MetaPageConnection.cs` (int PK, `RrCursor`, `CreatedByUserId` fallback owner), `MetaConversation.cs` + `MetaMessage.cs` (Guid PKs); Fluent config in `Data/AppDbContext.cs` (unique `PageId`, unique `OrganizationId`, unique conversation `(connection, psid)`, filtered-unique `MetaMessageId`).
- **DTOs** `DTOs/Meta/` — `MetaPageConnectionResponse` (secrets masked), `ConnectPageRequest`, `UpdatePageConnectionRequest`, `MetaConversationResponse`, `MetaMessageResponse`.
- **Repository** `Repositories/IMetaRepository.cs` + `MetaRepository.cs` — connection CRUD, conversation/message upserts, and all the auto-convert lookups (dedupe-find Person, get-or-create Source, open-deal lookup, default sales stage, `Code=="message"` activity-type match, round-robin member picker).
- **Services** `Services/Meta/` — `MetaService` (org CRUD + reads), `MetaLeadService` (the inbound pipeline), `MetaLeadParser` (regex-only field extraction), interfaces.
- **Controllers** — `Controllers/MetaController.cs` (`/api/meta/...`, `[Authorize]`+`[RequireOrganization]`; credential writes `[RequireAdmin]`) and `Controllers/MetaWebhookController.cs` (`/api/meta/webhook`, `[AllowAnonymous]`: GET verify + POST with raw-body HMAC `X-Hub-Signature-256`).
- **DI** — three scoped registrations in `Program.cs` (reuse the already-registered `IConnectionCrypto`).
- `dotnet build` clean (0 errors).

**Endpoints (GET + POST only):**
| Route | Gate |
|---|---|
| `GET /api/meta/page-connection` | RequireOrganization |
| `POST /api/meta/page-connection` | RequireAdmin |
| `POST /api/meta/page-connection/update` | RequireAdmin |
| `POST /api/meta/page-connection/disconnect` | RequireAdmin |
| `POST /api/meta/page-connection/sync` | RequireAdmin |
| `GET /api/meta/conversations?page=&pageSize=` | RequireOrganization |
| `GET /api/meta/conversations/{id}/messages?page=&pageSize=` | RequireOrganization |
| `GET` + `POST /api/meta/webhook` | AllowAnonymous (verify token / HMAC) |

### Web — `CRMMHIWEB/crmmhiweb`
- `src/types/meta.types.ts`, `src/services/metaService.ts` (GET/POST only).
- `src/pages/Settings/MetaSection.tsx` — admin Settings card (connect/manage, masked token tail, copyable callback URL + verify token), wired into `Settings.tsx` as the "Facebook Page" section.
- `src/pages/Inbox/Inbox.tsx` — read-only inbox (conversation list + thread, links to Contact + Deal); route `/inbox` + sidebar "Inbox" nav.
- `tsc` + `npm run build` clean. Uses the `MessageCircle` lucide icon (lucide dropped its `Facebook` brand glyph).

### Mobile — `MHIMOBILECRM`
- `src/models/meta.ts`, `src/services/meta-api.ts` (GET/POST only; 404 → null), `src/stores/use-meta-store.ts` (store-backed, like Connections; wired into `reset-org-stores.ts`).
- Admin connect screen `app/meta.tsx` + `src/features/meta/components/meta-connection-screen.tsx`, linked from **Settings → Workspace → Integrations** next to Connections.
- Read-only inbox `app/messenger/index.tsx` (list) + `app/messenger/[id].tsx` (thread) + `src/features/meta/components/`, reachable from the **SideMenu "MESSAGING"** section; links to `/person/[id]` + `/opportunity/[id]`.
- New files typecheck clean. Copy uses an `Alert` fallback (no `expo-clipboard` dep). New routes use `as never` casts pending an Expo Router typed-manifest regen (`expo start` once clears them).

---

## Locked behavioral decisions (see `Skills/meta.md` for the full table #1–#17)

- **Channels:** Messenger DMs only. **Direction:** read-only. **History:** webhook-only (no backfill).
- **Convert trigger:** ~~on first inbound message~~ → **SUPERSEDED 2026-06-25**: only when the customer fills the lead form (project + contact method) — see "lead-form gate". **Email:** `Person.Email` nullable, no placeholder emails.
- **Lead owner:** round-robin among active **non-admin** members (Admin/CoAdmin/Supervisor excluded); empty pool → unowned Person, deal owner falls back to `CreatedByUserId`.
- **Dedupe:** PSID threads messages; Person matched by **Facebook id (PSID)** first (2026-06-25), then name OR company OR email OR phone (prefer exact phone/email). **Extraction:** regex only.
- **Deal:** ~~every convo → a deal~~ → **SUPERSEDED 2026-06-25**: a deal is created only when a chat qualifies (lead-form gate). Then reuse the contact's **open** Opportunity, else create one named after the project. Round-robin owner only on create.
- **Updates on return:** fill-blanks-only (never overwrite). **App model:** per-org app + secret. **Notifications/token-expiry:** none in v1.
- **Messages → Activities:** one Activity per message, **only if** the org has an active `ActivityType` with `Code == "message"` — matched on the stable **slug**, not display name (this org's is shown "Message/Call/Follow up"). Otherwise mirror to `MetaMessage` only. `Activity.Subject` = 200-char preview; full text lives in `MetaMessage`. Idempotent on Meta's `mid`. **2026-06-25:** activities are only created once a chat qualifies (lead-form gate); on qualifying, the whole prior thread is **backfilled** as activities under the new deal.

---

## Remaining: go-live

1. ~~**Public HTTPS endpoint.**~~ ✅ **DONE.** API is deployed at `https://api-crmmobile.myvancloud.com`; webhook verify confirmed live 2026-06-24 (see header). No tunnel needed.
2. On mobile, run `expo start` once to regenerate `.expo/types/router.d.ts` and drop the `as never` route casts.
3. **Configure the Meta App** (see the step-by-step below), then **Update credentials** in CRM so the stored Page token + App Secret come from that same app.
4. **Subscribe the `messages` field** in Messenger → Settings → Configure webhooks. ← This is the missing step keeping `Last Synced = never`. The GET verify works without it, but no message POSTs are delivered until `messages` is subscribed AND the Page is connected under "Generate access tokens → Connect Pages".
5. **End-to-end smoke test (Luftcrete):** message the Page from an admin/developer/tester account → confirm `MetaConversation` + `MetaMessage`, an auto-created `Person`, a linked `Opportunity` (open reused else new), round-robin owner, and an `Activity` on the deal (this org has the `message` type). Re-send the same `mid` → confirm **no duplicate**. "Last Synced" flips from `never` to a timestamp.

### Hard facts settled this session (2026-06-24) — re-asked repeatedly, all confirmed against how Meta works

- **The Graph API IS the Meta developer platform** — there is no way to call Graph or receive Messenger webhooks without a registered Meta developer app (it issues App ID, App Secret, Page token). You cannot drop the developer app.
- **Graph API CANNOT fetch a customer's email or phone.** The only profile endpoint, `GET /{PSID}?fields=first_name,last_name,profile_pic`, returns **name + avatar only**. Email/phone come **solely from what the customer types** in chat, which `MetaLeadParser` regex-extracts and saves. (Name/photo Graph lookup itself is still not wired — see follow-ups.)
- **App Review is unavoidable to let the general public message the Page.** Access tiers: **Standard Access** (current) = only people with an **admin/dev/tester** role on the app can message and have it sync, regardless of Dev/Live mode; **Advanced Access** = the public, and it requires **App Review of `pages_messaging`** (icon + privacy-policy URL + category + usually Business Verification). Flipping Dev→Live alone does NOT lift the role restriction.
- **An auto-reply (Send API `POST /me/messages`) does not change any of the above.** It can automate *asking* the customer for details, but it's gated by the same `pages_messaging` Standard/Advanced rules (testers only until review) and still can't fetch email/phone. It also breaks the v1 read-only invariant. Deferred.
- **Storing directly in Supabase (skip .NET) buys nothing.** All Meta gates are upstream of storage; there's no Meta→Postgres direct pipe (something must receive + HMAC-verify + dedupe + resolve tenant). Doing it as a Supabase Edge Function would mean rewriting the entire pipeline (incl. the no-RLS multi-tenant isolation) for zero benefit. Not pursued.
- **"Graph API without the developer app" is impossible.** Graph IS the developer-app API — every call needs an `access_token` the app issues; no app → 401 on everything. A Page has no setting to push its messages anywhere; the **webhook subscription lives inside the developer app**, and each POST is signed with the App Secret. The app already exists (Luftcrete connected, verify passed) — nothing to skip. (This was asked ~5 times; all variations resolve to the same fact.)
- **"Graph API without a webhook" — technically real but worse.** You *can* poll `GET /{PAGE_ID}/conversations?fields=participants,messages{...}` instead of receiving webhooks. But it still needs the developer app + Page token, still needs App Review for the public (`pages_messaging` Advanced Access), and is slower (poll-interval latency), heavier (constant Graph calls / rate limits), and more complex (you track "seen" yourself) than the **webhook that is already built and working**. Not pursued — would replace a working push path with a new background poller for zero gain on the gates.

### Send-API test tool — `Scripts/meta-send-test.mjs` (added 2026-06-24)
Node 18+ standalone script (no deps, uses global `fetch`). Mark O's requested order: prove outbound `POST /me/messages` works *before* building auto-reply. The script (1) looks up the sender profile (`first_name,last_name,profile_pic` — the ONLY contact info Graph returns; never email/phone) and (2) sends a message to a PSID, with decoded error hints (code 190 = bad token, 10/2018278 = outside 24h window, 100/2018001 = PSID not from this Page, perms = needs App Review for non-testers).

```powershell
$env:PAGE_TOKEN = "EAAG..."   # raw token from Messenger -> Settings -> Generate access tokens (the CRM-stored one is encrypted)
node Scripts/meta-send-test.mjs <PSID> "Hello from the CRM"
```

Prereq: a **PSID**, which only exists *after* the customer/tester messages the Page (also opens the 24h send window). Pull it from `MetaConversation.SenderPsid`. The script deliberately **does NOT write Person/Conversation/Deal** — the deployed webhook (`MetaLeadService`) already does that on the inbound side; duplicating it would bypass the no-RLS `OrganizationId` isolation. Script proves outbound only.

### Going public — App Review checklist (decided to pursue; nothing submitted yet)
Going public = **App Review for `pages_messaging` Advanced Access**. It does NOT skip testing — Meta requires a **screencast of the flow working**, which means the tester smoke test must pass first (and gets recorded as the submission). Order, slowest first:
1. **Business Verification** (client; legal docs in Business Manager) — the long pole, days–weeks. Start first.
2. **App icon** 512–1024px. 3. **Privacy Policy URL** (public, non-geoblocked) — *Claude can build a `/privacy` page on `CRMMHIWEB`*. 4. **App category**. 5. **Data handling** answers. 6. **Request Advanced Access → `pages_messaging`**. 7. **Usage description + reviewer step-by-step** — *Claude can draft*. 8. **Screencast** of message → Contact + Deal. 9. Submit + iterate.

Independent of verification and buildable now: the **privacy-policy page** and the **reviewer submission text**.

### Tester smoke test — exact steps (no App Review needed)

1. **developers.facebook.com → My Apps → (app) → App roles → Roles → Testers → Add testers** → enter the FB name/username/numeric ID of the account that will play "customer" → Submit (shows Pending).
2. As that account: **facebook.com/settings → Business Integrations** (or the emailed invite) → **Accept** the tester invite. (An app **Admin** can message in dev mode without this; an explicit Tester cleanly simulates a real customer.)
3. Confirm Part 4 above (webhook saved + `messages` subscribed + Page connected).
4. As the tester, message the **Luftcrete Philippines** page with a lead-form body:
   ```
   Name: Juan Dela Cruz
   Number: 0917 123 4567
   Company: ABC Builders
   Email: juan@abc.com
   ```
5. Verify Person + Opportunity + Activity + Inbox conversation; `Last Synced` flips. Re-send same `mid` → no duplicate. A plain message (no parseable fields) → Person named `"Messenger Lead"`, proving the asked-and-typed vs. nothing-to-parse difference.

> **When testing, tail prod logs** to catch the silent-failure case: a `401` on POST = `X-Hub-Signature-256` HMAC mismatch = the Page token and App Secret came from **different apps**. Re-grab both from the same app and re-paste via CRM **Update credentials**.

### Meta App dashboard setup — step-by-step (verified against the live UI 2026-06-23)

> **Wrong tool trap:** the webhook config is **NOT** in Meta Business Suite (`business.facebook.com`). It's in **Meta for Developers** (`developers.facebook.com`) → **My Apps** → your App → **Messenger → Settings** ("Messenger API Setup"). The **App Secret** is under **App settings → Basic**. If **My Apps** is empty, no app exists yet → Create App → "Other" → **Business** type → add the **Messenger** product.

1. **Messenger → Settings → Configure webhooks:** paste the public Callback URL (step 1) + the CRM's Verify Token → **Verify and Save** (this hits our `GET /api/meta/webhook`). Then **subscribe the `messages` field**.
2. **Generate access tokens → Connect Pages:** connect **Luftcrete Philippines** here. This generates the Page Access Token **and** subscribes the Page to the webhook. (A fresh app shows "No FB pages yet" until this is done.)
3. **App Review → skip for dev.** Not required to test: during development the Page receives messages from anyone with an **admin/developer/tester** role on the app. App Review is only needed to go live for the general public.

**Same-app invariant (silent-failure trap):** the Page Access Token (from step 2) **and** the App Secret (App settings → Basic) must both belong to **this same app**. If the token/secret pasted into the CRM came from a different app, the webhook's `X-Hub-Signature-256` HMAC won't match and every message is rejected with a 401 — no error surfaces to the user. After connecting the Page, re-grab the token + secret here and re-paste via CRM **Update credentials**.

**Build-time check (the one runtime unknown):** verify the org's message `ActivityType` actually has `Code == "message"` (true if seeded by `SeedDefaultsAsync`; a manually-created type may have null `Code`, in which case no Activity is logged — falls back to MetaMessage-only).

---

## Graph pull/sync path (added 2026-06-24)

**Why:** the webhook is verified but delivers nothing until the Meta dashboard `messages` subscription + App Review are done. The pull path reads the Page's existing Messenger threads directly with the Page token (the same token the `luftcrete-send` skill / `meta-send-test.mjs` use) and mirrors them in **now** — for any account that can already see the Page's conversations (admin/dev/tester before App Review; everyone after).

**This deliberately reverses Skills/meta.md decision #3** ("webhook-only, no backfill, no Graph read of `/conversations`"). Both sources now feed the one pipeline.

**Files:**
- `Services/Meta/IMetaGraphReader.cs` + `MetaGraphReader.cs` — pages `GET /{pageId}/conversations?platform=messenger&fields=participants,updated_time,messages.limit(50){id,message,from,created_time,attachments}`, follows `paging.next` at both the conversation and message level (caps: 500 convos / 1000 msgs per convo per pass), token passed as a **query param** (never a header — matches the send script), Graph errors decoded like `meta-send-test.mjs` (190 = bad token, 10/200 = needs App Review for non-testers). Graph version `v21.0`.
- `Services/Meta/MetaSyncBackgroundService.cs` — `IHostedService` poller. Code-default off; **turned ON in `appsettings.json`** (`Meta:Sync:Enabled=true`, `IntervalMinutes=15`). Scoped DI per tick, 30s startup delay, one bad/expired token doesn't stop other orgs (mirrors `ConnectionCleanupService`).
- `MetaService.SyncConversationsAsync` + `POST /api/meta/page-connection/sync` (RequireAdmin) — on-demand pull; returns `{ conversationsScanned, messagesIngested, syncedAtUtc }`.
- `IMetaLeadService.IngestInboundMessageAsync` gained an optional `senderName` arg — the pull supplies the real FB display name from conversation participants (the webhook can't), which **closes the "Messenger user <psid>" naming follow-up** for pulled threads.
- `IMetaRepository.GetActiveConnectionsAsync` for the poller.

**Invariants preserved:** read-only (page-side replies `from.id == pageId` are skipped); tenancy via the connection (token is per-org, decrypted through `IConnectionCrypto`); idempotent — dedupe is on each message's **Graph id** stored as `MetaMessage.MetaMessageId`, so re-syncing (and running alongside the webhook once live) never duplicates.

**Caveats / not done:**
- A message's **Graph conversation id ≠ its webhook `mid`**. They don't currently cross-dedupe, but in practice the webhook delivers nothing yet, so the pull is the sole source; once the webhook is live the overlap window is small and both are read-only mirrors. Revisit only if double rows actually appear.
- **Sender attribution + outbound replies — DONE 2026-06-24.** Each inbound deal Activity's `Subject` is now labelled with the **customer's name + role** (`"{name} (Customer): {text}"`); the Page's own replies (sales side) are captured too via `IMetaLeadService.IngestOutboundMessageAsync` — stored as `Direction="outbound"` MetaMessages and logged as deal Activities labelled `"{PageName} (Page): {text}"`. So the feed reads e.g. `Shanley Sebial (Customer): hiiiii` then `Luftcrete Philippines (Page): yow`. The outbound path never creates/edits a Person and never opens a deal (a reply isn't a lead); it only logs on the thread's existing deal. **Both ingestion paths now handle outbound:** the Graph reader (`MetaGraphReader`) no longer skips `from.id == pageId`, and the **webhook** (`MetaWebhookController.ProcessEvent`) now routes `is_echo` events to `IngestOutboundMessageAsync` (customer = the `recipient.id` on an echo). ⚠️ The webhook only *receives* echoes if the app subscribes the **`message_echoes`** field in the Meta dashboard (alongside `messages`) — without it, page replies are captured only by the Graph sync. **Caveat:** attribution applies to messages ingested *after* this change — the 502 already-ingested activities keep their original (un-prefixed) subjects because ingestion is idempotent on `mid` and won't re-process them; the page's past replies (e.g. "yow") were never stored, so they DO get picked up on the next sync.
- Re-pulling history inflates `MetaConversation.UnreadCount` (the shared pipeline `+1`s per inbound message). Cosmetic for a mirror; left as-is.
- **Web "Sync now" button — DONE** (`CRMMHIWEB/crmmhiweb`: `metaService.sync()` + `MetaSyncResultResponse` type + a button in `MetaSection.tsx`'s active-connection card; toasts the ingested/scanned counts and refreshes Last Synced). `tsc -b && vite build` clean. **Mobile** still has no button — the endpoint exists; wire it into the connect screen if desired.

## Flood incident + open decisions (2026-06-24, later session)

**What happened:** a full backfill (Graph pull, or a burst of webhook ingestion) ran and auto-created **502 deals** named `Messenger lead — %` — confirmed by read-only SQL: **one org**, all created **2026-06-24 03:16–05:05 UTC**. Per spec decision #10 the auto-convert opens a deal for **every** conversation, so ingesting the Page's whole Messenger history produced 502 deals, all defaulted into the **INQUIRY** sales stage.

**Symptom on the Deals board:** the board loaded only the 250 newest deals (flat page) and grouped them into columns; the 502 brand-new INQUIRY leads consumed the entire 250-deal budget, so every other stage (Presentation/Estimate/Quotation/Negotiation/Won/Lost) rendered "No deals" even though ~486 real deals still exist. **No data was lost or modified** — the auto-convert only inserts rows.

**Board display FIX — DONE (web, `CRMMHIWEB/crmmhiweb`), builds clean, NOT deployed.** The board now loads **per stage** (`useOpportunitiesStore.fetchBoard`: one request per active stage for Open deals + one for Won/Lost, merged), so no single crowded stage can starve the others. Headline Pipeline/Total come from a scope-wide aggregate. Cap is 100 per column (banner warns if exceeded). `src/pages/Opportunities/Opportunities.tsx` board view calls it; `BOARD_PAGE_SIZE` (flat 250) replaced by `BOARD_PER_STAGE = 100`.

**Decisions taken (owner: Ken):**
- **Cleanup of the 502 → DO NOT DELETE.** Explicitly declined. The 502 deals stay. (Investigation was read-only; nothing was deleted.)
- **Going-forward behavior → "only auto-create deals for NEW chats."** ✅ **IMPLEMENTED 2026-06-25** (see "recent-chats-only cutoff" section below). Final shape went further than the original "Contact only" idea: old threads (before the per-connection `LeadCutoffUtc`) generate **nothing** — no contact, no deal, no mirror — on both the Graph-sync and webhook paths. Cutoff = connect/reconnect time for new rows, deploy time for the existing connection. ⚠️ Was: "until this is built, a fresh full sync will re-flood" — that risk is now closed once the API is redeployed.

**Deals search — broadened (2026-06-24).** The Deals search bar now searches the **whole org server-side**, not just loaded board cards. `OpportunityRepository.GetPagedAsync` `search` was expanded from deal-name-only to also match deal description/item/status/rating/close-reason, the linked **contact's** name/company/email/phone, **line items**, and **owner** name. Web (`Opportunities.tsx`): search is now sent to the server in **both** board and table views (debounced 400ms); the board's old client-side-only search (which missed anything past the page cap, and couldn't match email/phone) was removed. ⚠️ The broad matching only works once the **API is redeployed** — until then the deployed API still does name-only search.

**Rebuild/deploy needed to make this session's work live:**
- **Web** (`npm run build` → deploy `dist/`): board per-stage fix + Sync-now button + search-to-server.
- **API** (`dotnet publish -c Release` → deploy to `api-crmmobile.myvancloud.com`): Graph sync endpoint + poller, sender attribution, outbound capture, **broadened deal search**.
- **Mobile**: untouched this session — nothing to rebuild.

## 2026-06-25 — recent-chats-only cutoff IMPLEMENTED (stops the backfill flood)

Ken: *"the contact + deals that will came from the facebook ... should only generate that if the chat is recent ... not old message from facebook page ... only the recent chat based on this update of crm."* This implements the "only auto-create for NEW chats" decision taken 2026-06-24 (previously CHOSEN but not built) — and goes one step further than the original framing: old threads now generate **nothing at all** (not even a contact), not "contact only".

### Behavior

Every Messenger message older than a per-connection **`LeadCutoffUtc`** is **skipped wholesale** on **both** ingestion paths (Graph sync + webhook) — no `Person`, no `Opportunity`, no `Activity`, and no `MetaMessage` mirror. Only chats active **at/after** the cutoff auto-convert. Live webhook messages are real-time so they always pass; a Graph backfill of the Page's whole archive is filtered out.

**What sets the cutoff:**
- **New connection** → `LeadCutoffUtc = now` at connect (`MetaService.ConnectPageAsync`).
- **Reconnect** (reactivating a revoked row) → reset to `now` — the lead clock starts fresh; the cascaded thread history stays.
- **Existing Luftcrete connection** → backfilled to **deploy time** via the migration's `defaultValueSql: "now()"`. So "based on this update of crm" is literal: only chats from the moment this ships forward become leads. The 502 already-created deals are untouched (Ken: do not delete), but **no new ones** are minted from old history on the next sync.

### Why a fixed per-connection cutoff (not a rolling "last N days")

A rolling window would stop converting a 3-day-old thread that's still active. A fixed cutoff = the "new chats since I connected" semantic the flood fix needs, and it matches the 2026-06-24 framing ("conversations that arrive after the Page is connected"). An active returning customer still works: their **new** message (>= cutoff) passes the gate and creates/reuses the contact+deal as normal; only their pre-cutoff messages are dropped.

### Files (API — `MobileCRM/MobileCRM`)

```
Models/MetaPageConnection.cs        + LeadCutoffUtc (DateTime, init = UtcNow)
Data/AppDbContext.cs                LeadCutoffUtc HasDefaultValueSql("now()")  ← backfills existing rows
Services/Meta/MetaService.cs        set LeadCutoffUtc = now on connect AND reconnect
Services/Meta/MetaLeadService.cs    recency gate (early return) at top of IngestInbound + IngestOutbound
Services/Meta/MetaGraphReader.cs    filter ordered messages by >= LeadCutoffUtc (skips DB round-trips too)
Migrations/20260625021534_AddMetaLeadCutoff.cs   AddColumn NOT NULL defaultValueSql "now()"
```

Gate lives authoritatively in `MetaLeadService` (covers both paths); the reader filter is an optimization so old messages don't even round-trip to `MessageExistsByMidAsync`. `dotnet build` — 0 errors. Migration auto-applies at startup.

### Deploy + caveats

- **Deploy:** redeploy the `MobileCRM` API. The migration backfills `LeadCutoffUtc` to deploy time, so the very next sync (manual or 15-min poller) stops creating leads for old threads with **no further action**.
- **Not retroactive:** the 502 existing deals stay (idempotent on `mid` — they're not re-touched). This only governs *future* ingestion.
- **Mirror dropped for old threads too:** old threads won't appear in the Inbox at all (Ken: "not old message from facebook page"). If a read-only archive of old threads is later wanted, that would be a separate "mirror-without-convert" path — not built.
- **Web/mobile:** no client change needed. The cutoff is entirely server-side.

## 2026-06-25 — lead-form gate + Facebook-id dedupe + production flood cleanup

Three related changes after the recency cutoff (above) still wasn't selective enough — Ken wanted contacts/deals created **only when the customer actually fills the lead form**, returning customers de-duplicated, and the existing flood purged.

### A. Production cleanup — 518 flood rows hard-deleted (Ken reversed the earlier "do not delete")

Earlier decision (2026-06-24) was *keep* the 502. Ken reversed it: *"hard delete the contact and deals that we created yesterday ... it is populating the database with old convo."* Investigated read-only first, then deleted.

- **Scope confirmed before deleting:** org 9 (Luftcrete) had **518** Messenger-sourced contacts + 518 `Messenger lead —%` deals + 518 conversations + 9,313 messages. Message timestamps ran back to **Sept 2024** — i.e. ALL 518 were old backfill, not real leads (the "513 yesterday + 5 today" split was just when the poller ran; both batches were old convos).
- **Deleted** all of it in one transaction (`MetaMessages` → `MetaConversations` → `Opportunities` → `Persons` for org 9). Cascades removed the child `Activities`/items/history automatically; verified `Reservations` (the only RESTRICT child of Opportunity/Person) referenced none of them first. Post-delete verification: **0 rows** of each remain.
- The `LeadCutoffUtc` migration was **not yet deployed** when this ran, so the delete was done directly against prod via SQL. Once the API redeploys, the gate below + the cutoff prevent re-creation.

### B. Lead-form gate — contact + deal only when the form is filled

> Ken: *"it should only create the contact + deal if the customer replies ... contact details + project name. if those forms are filled it should now save those in the crm and the rest of the convo under that as activity."*

**This supersedes locked decisions #9 (convert on first inbound message) and #10 (every convo → a deal).** Conversations + messages are still mirrored for every (recent) chat, but **no Person/Opportunity/Activity** is created until a message **qualifies as a filled lead form**.

- **Qualified =** `MetaLeadParser.ParsedLead.IsQualifiedLead` = a **Project** name **AND** at least one contact method (**phone or email**). The display name is taken from Facebook, so it isn't required in the text. New parser field `Project` (labels: `project`, `project name/type/location/details`, `proyekto`).
- **Until qualified:** the chat is mirrored only (`MetaMessage` rows + `MetaConversation`), then the pipeline returns early. No junk leads from greetings/old history.
- **On qualifying:** create the contact + deal, then **backfill the whole prior thread as activities** under the deal (greeting, the form, any page replies) — oldest first, labelled `(Customer)` / `(Page)`. Implemented via `IMetaRepository.GetMessagesForConversationAsync`. After that, each new message logs its own activity as before. Backfill fires only the first time a thread gets a deal (`dealWasLinked` flag), so re-syncs never duplicate.
- **Deal naming:** the deal `Name` and `Item` now come from the parsed **Project** (fallback `Messenger lead — {name}` only if somehow unparsed).
- **Known/returning contacts skip the gate:** if the thread already has a linked contact, or the customer is matched by Facebook id / dedupe, the message continues the thread (ensures a deal, logs activity) without re-requiring the form.

⚠️ **Tuning knob:** the qualification rule lives entirely in `MetaLeadParser.IsQualifiedLead` and the `ProjectRx` labels. If real customers phrase the form differently (no "Project:" label, etc.), widen `ProjectRx` or relax the rule there — it's the single source of truth for both webhook and Graph paths.

### C. Facebook-id dedupe for returning customers

> Ken: *"add a new column facebook id to save the id of the customer to avoid duplicate ... make it nullable and add that to the logic to check facebook id if creating contact from the meta."*

- **`Person.FacebookId`** (nullable `varchar(64)`) stores the customer's **PSID**. Index `(OrganizationId, FacebookId)` for lookup. Migration `20260625031414_AddPersonFacebookId`.
- **Dedupe order in the pipeline:** thread's linked person → **`FindPersonByFacebookIdAsync` (PSID)** → field dedupe (phone/email/name/company). A returning customer reuses their existing contact instead of spawning a duplicate.
- New contacts are created **with** `FacebookId = senderPsid`. A pre-existing contact matched by phone/email gets its `FacebookId` stamped on first touch, so the next chat dedupes by id directly.

### Files (API — `MobileCRM/MobileCRM`)

```
Models/Person.cs                              + FacebookId (nullable, [MaxLength(64)])
Data/AppDbContext.cs                          + index (OrganizationId, FacebookId)
Services/Meta/MetaLeadParser.cs               + Project field, ProjectRx, IsQualifiedLead
Repositories/IMetaRepository.cs               + FindPersonByFacebookIdAsync, GetMessagesForConversationAsync
Repositories/MetaRepository.cs                  implementations
Services/Meta/MetaLeadService.cs              lead-form gate, FacebookId dedupe/stamp, whole-thread activity backfill, project-named deal
Migrations/20260625031414_AddPersonFacebookId.cs
```

`dotnet build` — 0 errors. Migrations auto-apply at startup. **Web/mobile:** no change required; `FacebookId` is server-side only (not yet surfaced in `PersonResponse` — add it there if the UI should show it).

## Facebook auto-reply — SHIPPED in .NET as a pull-based bot (2026-06-25)

**Ken chose to skip the Meta-developer/webhook setup.** Auto-reply runs **inside the .NET API's existing Graph sync poller** (`MetaSyncBackgroundService` → `MetaGraphReader` → `MetaAutoReplyService`) — so deploying to **IIS runs it automatically**, no webhook, no separate process. On each poll, after ingesting a thread it sends one reply: **prompt** (not a lead yet) → **FAQ answer** (keyword match) → **confirmation** (lead-form gate opened a deal).

- **Stops on human takeover:** a Page-side reply the bot didn't send flips `MetaConversation.AutoReplyDisabledAtUtc` → bot silent on that thread forever. (Bot's own replies use `isAutoReply=true` + mid dedupe, so they don't trip it.)
- **Guardrails:** 24h window; only when the customer spoke last; one prompt + one confirmation per thread; `AutoReplyLastInboundMid` prevents re-replying each poll; rides `LeadCutoffUtc` (no old backfill).
- **Config:** `appsettings.json` → `Meta:AutoReply:{Enabled,WindowHours}` (needs `Meta:Sync:Enabled=true` too). Templates + FAQ in `Services/Meta/MetaAutoReplyContent.cs` (from the FAQ PDF; `[NEEDS INPUT]` items fall through to the prompt).
- **Files:** `MetaSendService`, `MetaAutoReplyService`, `MetaAutoReplyContent`, 4 cols on `MetaConversation` (migration `20260625085352_AddMetaAutoReply`), `IngestOutboundMessageAsync(+isAutoReply)`, wired in `MetaGraphReader`, DI in `Program.cs`. `dotnet build` 0 errors.
- ⚠️ **App Review:** reaches only admin/dev/tester accounts until `pages_messaging` Advanced Access clears. Full design: `Skills/metaautoreply.md`.

**Also:** a standalone Node script — **`Scripts/meta-auto-reply.mjs`** (sibling of `meta-send-test.mjs`) — does the same thing without .NET/DB, as a manual/testing tool. Polls `GET /{pageId}/conversations` with the Page token and replies via the Send API (`POST /{pageId}/messages`):
- not-yet-a-lead thread → **lead-form prompt**; FAQ-topic message → **FAQ answer + CTA**; form filled → **confirmation**. Once-per-thread via `Scripts/meta-auto-reply-state.json`. Only within the 24h window; skips old backfill.
- Templates + Level-1 FAQ seeded from `Luftcrete Philippines — FB Messenger FAQ v1.pdf` (editable at the top of the script). `[NEEDS INPUT]` items (prices, delivery rates, Viber #) fall through to the prompt.
- Run: `$env:PAGE_TOKEN=...; node Scripts/meta-auto-reply.mjs` (DRY-RUN) → `--live` → `--live --watch`. Defaults to Luftcrete page `204323436089372`.
- **It does NOT create contacts/deals** — that's still the .NET pipeline (lead-form gate). This is the outbound reply layer only.
- ⚠️ **App Review:** sends reach only admin/dev/tester accounts until `pages_messaging` Advanced Access clears. 24h window applies.
- **Lead-form regex fix (same day):** real form labels are `Project Type & Location:` / `Complete Name/ Company Name:` — widened both the Node parser and the .NET `MetaLeadParser` (`ProjectRx`/`NameRx`) to lenient `^project\b[^:\n]*[:\-]` matching, else the .NET gate never qualifies a real Luftcrete lead.

Full design playbook + the (deferred) .NET-webhook alternative: `Skills/metaautoreply.md`.

### Background — the two tiers of FB auto-reply (reference)

There are two tiers:

### Tier 1 — native Meta automations (no code, no app)
Configured in **Meta Business Suite → Inbox → Automations** (or Page settings). Facebook sends these itself: **Greeting/Welcome**, **Instant reply**, **Away message**, **FAQs**, **keyword-triggered replies**, **Ice breakers**. No developer app, no App Review. Limitation: simple rules only — can't read the CRM or branch on customer data. Ken can turn these on today without any code.

### Tier 2 — programmatic auto-reply (Send API, via the developer app)
Flow: inbound webhook → our server decides a reply → `POST /me/messages` with the stored Page token → Meta delivers it. Governed by:
- **24-hour messaging window** — free-form replies allowed for 24h after the customer's last message; outside that, only approved **message tags** or paid sponsored messages.
- **`pages_messaging`** — Standard Access reaches only admin/dev/tester accounts; the **public requires App Review + Advanced Access** (+ usually Business Verification). Same gate as receiving public messages.
- Can do anything code decides: ask for details, look up CRM data, run Claude on the message, route to a human.

**Already in the repo:** `Scripts/meta-send-test.mjs` proves the outbound `POST /me/messages` call works (profile lookup + send, with decoded error hints) before building the full loop.

### The natural fit with the lead-form gate
Auto-reply is the missing front half of the lead pipeline: a bot **asks** "Name / Number / Project", the customer fills it, and the existing **lead-form gate** (`MetaLeadParser.IsQualifiedLead`) detects the filled form and creates the Contact + Deal. Classic "bot collects the lead → CRM saves it." To build it:
1. Add an outbound send method (reuse the encrypted Page token via `IConnectionCrypto`); model it on `meta-send-test.mjs`.
2. Trigger from the webhook inbound path (e.g. send the lead-form prompt on first contact, or when the gate hasn't qualified yet).
3. Respect the 24h window; get `pages_messaging` Advanced Access for non-tester traffic.
4. ⚠️ Sending breaks the v1 **read-only invariant** — make it an explicit, opt-in change and update the locked decisions when it lands.

## Known follow-ups / not built
- **Graph profile-name lookup (webhook path only)** — on the **webhook** path, senders with no parsed name still fall back to "Messenger" / "Lead"; the best-effort `GET /{psid}?fields=first_name,last_name` in `Skills/meta.md §3` is still not wired there. **The pull/sync path already supplies the real FB name** from conversation participants, so threads brought in via sync are named correctly.
- **`expo-clipboard`** not installed — mobile copy uses an `Alert` fallback.
- **Reply path / auto-reply** — out of scope for v1; design + wiring captured in "Facebook auto-reply" above.
- **Lead-ads/comments/IG, backfill, push notifications, token-expiry detection** — all explicitly out of scope for v1 (see locked decisions).
