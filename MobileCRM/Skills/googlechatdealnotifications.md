# Google Chat deal notifications — two paths (webhook script is the chosen one)

**Date started:** 2026-06-30
**Last updated:** 2026-07-10
**Status:** Three implementations exist; **③ is the current/live approach**:
- **③ OAuth "post as user" daily digest (CURRENT — 2026-07-09)** — 🟢 **BUILT, builds
  clean. Config 2/3 done (2026-07-10).** The ONLY method that works in this locked-down
  Workspace. The CRM posts a daily per-rep digest to each rep's space **as
  `admin@myvanpropertiesph.com`** via a stored OAuth refresh token (same mechanism the EA
  Workspace MCP uses). Runs entirely in the CRM API on **IIS**. ⏳ Last step: get the
  `RefreshToken` from OAuth Playground + deploy (ClientId + ClientSecret already filled in
  `appsettings.json`). **See the 2026-07-10 progress note and the 2026-07-09 section — ①
  and ② below are DEAD-ENDS in this org.**
- **① Incoming-webhook script/notifier (dead-end in this org)** — built + dry-run-verified,
  but **incoming webhooks are blocked in any space with External members** (all the
  Luftcrete rep spaces are External). Cannot be used here.
- **② Per-owner DM bot (.NET, dead-end in this org)** — CRM API implemented 2026-06-30,
  builds clean. **Blocked**: service-account **key creation is disabled org-wide** by
  policy `iam.disableServiceAccountKeyCreation` ("Secure by Default"), so the bot can't
  get a key. Superseded by ③, which needs no key.

Separate feature from the Trading Inventory connection (`generaltradingconnection.md`).

---

## 2026-07-10 — Progress: OAuth config 2/3 filled, refresh token + deploy remain

Walked Ken through getting the OAuth credentials for path ③. Current state:

- ✅ **`GoogleChat:OAuth:ClientId`** filled in `appsettings.json` —
  `640260552093-rbjjntd35hk63559l2apdb33ss11ln57.apps.googleusercontent.com` (the
  "EA MCP Web Client" in GCP project `ea-workspace-mcp`). Not a secret.
- ✅ **`GoogleChat:OAuth:ClientSecret`** filled — `GOCSPX-…` (last4 differs from the
  original `****rJLI`). **NOTE:** Google no longer lets you *view* an existing client
  secret, so Ken clicked **"+ ADD SECRET"** to mint a **new** one. The old `****rJLI`
  secret was **left enabled** so the EA MCP keeps working — do NOT delete/disable it.
  Both secrets are valid simultaneously.
- ⏳ **`GoogleChat:OAuth:RefreshToken`** — STILL EMPTY. This is the last blocker.
  Only Google can issue it, and only after an interactive login as
  `admin@myvanpropertiesph.com`. Get it via **OAuth Playground**
  (https://developers.google.com/oauthplayground):
  1. ⚙️ gear → tick **"Use your own OAuth credentials"** → paste the ClientId + the
     new `GOCSPX-…` secret. (Watch for junk accidentally appended to the ClientId
     field — it must end cleanly at `.apps.googleusercontent.com`.)
  2. Scope box: `https://www.googleapis.com/auth/chat.messages` → **Authorize APIs**.
  3. Sign in as `admin@myvanpropertiesph.com` → Allow (bypass "unverified app" via
     Advanced → Go to… (unsafe)).
  4. **Exchange authorization code for tokens** → copy the **Refresh token** (`1//…`).
  - Redirect URI `https://developers.google.com/oauthplayground` must be listed under
    the Web client's **Authorized redirect URIs** or step 3 throws `redirect_uri_mismatch`.

**Remaining to go live:** paste the `1//…` into `GoogleChat:OAuth:RefreshToken`,
`dotnet build`, deploy to IIS + restart → `UseOAuth`/`IsConfigured` flip true → digest
fires next 10:00 AM PHT (02:00 UTC). Secrets are in `appsettings.json` (matching this
repo's existing pattern) — treat as sensitive, do not commit to a public remote.

---

## 2026-07-09 — Daily 10 AM "new contacts & deals" digest via OAuth post-as-user (CURRENT)

**What Ken wanted:** every day at **10:00 AM Manila (02:00 UTC)**, auto-send each rep
their **new contacts & deals** to that rep's own Google Chat space. Everything must run
on **IIS** (Ken's private server) — he does not use Vercel for the API.

**Hard discovery — the Workspace is locked down; both prior paths are dead-ends:**
- **Incoming webhooks (①)** — blocked by Google in any space with **External** members.
  The Luftcrete rep spaces + "Luftcrete Philippines" are all tagged External, so
  "app management is restricted" even for the Workspace admin. Verified 2026-07-09.
- **Service-account key / bot (②)** — key creation is disabled org-wide by policy
  **`iam.disableServiceAccountKeyCreation`** ("Secure by Default"). Confirmed the block
  on-screen. A service account (`crm-387@ea-workspace-mcp.iam.gserviceaccount.com`) was
  created but **no key could be downloaded**.

**What actually works here:** the **"EA Workspace MCP"** automation posts to *every*
space (Cold-Deal Triage/Recap digests) by authenticating as the **user**
`admin@myvanpropertiesph.com` (interactive OAuth) in GCP project **`ea-workspace-mcp`**.
A member-user can post to any space they belong to — including External ones — with no
webhook and no SA key.

**Chosen solution (③) — CRM posts as that user via OAuth refresh token, on IIS:**
```
Services/NewLeadsDailyDigestService.cs            per-rep digest: new Opportunities + Persons
                                                  (last NewLeadsDigest:LookbackHours, default 24h),
                                                  grouped by owner, card via IGoogleChatService.SendToSpaceAsync
Services/NewLeadsDailyDigestBackgroundService.cs  fires daily at NewLeadsDigest:HourUtc (default 2 = 10:00 PHT);
                                                  1-min poll + once-per-UTC-date guard (mirrors idle-lead digest)
Services/GoogleChat/GoogleChatService.cs          NEW OAuth path: UseOAuth + GetOAuthAccessTokenAsync
                                                  (refresh-token grant, cached), PREFERRED over the SA-JWT.
                                                  IsConfigured now true when the OAuth trio is set.
Program.cs                                        AddScoped INewLeadsDailyDigestService + AddHostedService
appsettings.json                                  NewLeadsDigest {Enabled:true,HourUtc:2,LookbackHours:24};
                                                  GoogleChat:OAuth {ClientId,ClientSecret,RefreshToken} (empty);
                                                  GoogleChat:Enabled=true
```
`dotnet build` — **0 errors**. Only reps with ≥1 new item get pinged; each goes to that
rep's `Users.GoogleChatSpace` (`spaces/AAQA…`, the 7 org-9 reps already populated).

**Card format** (Google Chat text markup): `🆕 *Hi {First} — your new leads today*`, a
summary line (`*N* new deals · *M* new contacts — ₱X in new pipeline`), then a **Deals**
section (name, `— ₱amount` if >0, `<…/opportunities/{id}|Open deal>`; top 10 by amount)
and a **Contacts** section (`*First Last* (Company)`, `<…/contacts/{id}|Open contact>`;
newest 10). Placeholder junk (N/A, -, none) stripped.

**⏳ LAST STEP (Ken):** fill 3 OAuth values, then deploy/restart. **See the 2026-07-10
note above for current status — ClientId + ClientSecret are now filled; only RefreshToken
+ deploy remain.**
- ✅ `ClientId` + `ClientSecret` — from GCP `ea-workspace-mcp` → APIs & Services → Credentials →
  OAuth 2.0 Client IDs → **"EA MCP Web Client"** (Client ID `640260552093-rbjjntd35hk63559l2apdb33ss11ln57.apps.googleusercontent.com`).
  DONE 2026-07-10 (new secret minted via "+ ADD SECRET"; old one left enabled for the EA MCP).
- ⏳ `RefreshToken` — either copy from the EA's own config, OR mint via **OAuth Playground**
  (add redirect `https://developers.google.com/oauthplayground` to the Web client; gear →
  use own creds; scope `https://www.googleapis.com/auth/chat.messages`; sign in as
  `admin@myvanpropertiesph.com`; exchange code → copy `1//…` refresh token). STILL NEEDED.
- Put them in `GoogleChat:OAuth` (or env `GoogleChat__OAuth__ClientId` etc.); **do not commit**.
- Deploy to IIS → fires next 10 AM PHT.

**Fallback:** a plug-in spec to have the EA/MCP send it instead lives at
`Scripts/googlechat-new-leads-digest-SPEC.md` (SQL + JS `buildCard` + delivery).

---

## 2026-07-02 — Why auto-send to the rep did NOT work after deploying API + frontend

Ken deployed the frontend + API and expected Messenger→Google Chat auto-send to
work. It doesn't, and **it's not a deploy bug** — the forwarding was never
connected to the Messenger lead-save flow:

- **Messenger → CRM save works** (in the API): `MetaWebhookController` →
  `MetaLeadService.IngestInboundMessageAsync` creates Person + Opportunity +
  Activity for a qualified lead.
- **CRM → Google Chat does NOT fire for Messenger leads:**
  - The **bot** (`GoogleChatService.NotifyDealOwnerAsync`) is only called from
    `OpportunityService.CreateAsync` (line ~117) and `ReassignAsync` (line ~303)
    — the **manual** deal path. `MetaLeadService` builds the Opportunity directly
    via `_repo.AddOpportunityAsync` and **never calls the notifier.** (This is the
    "Easy 1-liner to add later: Meta-lead … (MetaLeadService)" gap noted below.)
    Also `GoogleChat:Enabled=false`, no service-account key, blocked on Workspace
    admin — the reason the webhook script was chosen instead.
  - The **webhook script** (①, the chosen path) is a **standalone Node process,
    not part of the API.** Deploying the API does nothing to it. It also still
    has no `GCHAT_WEBHOOK_URL` and per the 2026-07-01 note has **never sent.**

### ✅ FIX IMPLEMENTED 2026-07-02 — in-API webhook post (Ken chose this)

Ken picked **"in-API webhook post"** (over running the script on the server, or
enabling the DM bot). The forwarding now lives inside the API and fires the
moment a Messenger lead's Opportunity is saved — no separate process, no bot, no
service account. Build: `dotnet build` 0 errors.

**What was added:**
```
Services/GoogleChat/IGoogleChatWebhookNotifier.cs   interface (IsConfigured + PostNewLeadAsync)
Services/GoogleChat/GoogleChatWebhookNotifier.cs     posts a new-lead card to GoogleChat:WebhookUrl
                                                     (same formatLead() card as the .mjs script;
                                                     no-op when URL unset; never throws)
Program.cs                                           AddScoped IGoogleChatWebhookNotifier (reuses the
                                                     existing named HttpClient "GoogleChat")
Services/Meta/MetaLeadService.cs                     injects it; after the final SaveChanges of an
                                                     inbound lead, if a BRAND-NEW deal was created,
                                                     calls PostNewLeadAsync (owner name resolved from
                                                     the sales pool). Reused/open deals do NOT re-post.
appsettings.json                                     GoogleChat:WebhookUrl (empty placeholder)
```

**Flow now:** customer messages Messenger → `MetaWebhookController` →
`MetaLeadService.IngestInboundMessageAsync` (saves Person+Opportunity+Activity in
CRM) → on a new deal, posts the lead card to the Google Chat space webhook. All
in the deployed API.

**⛔ HARD BLOCKER — still needs the webhook URL.** It no-ops until
`GoogleChat:WebhookUrl` is set (empty in appsettings). Supply it via appsettings
on the server OR env var `GoogleChat__WebhookUrl` (double underscore). Get it in
Google Chat: target space → **Apps & integrations → Add webhooks** → copy the
`https://chat.googleapis.com/v1/spaces/…/messages?key=…&token=…` URL. Once set +
redeployed, the next Messenger lead posts automatically.

**Notes / scope:**
- Space-scoped (one shared team room) — same tradeoff as the script. Per-owner
  private DMs still require the bot (②). Per-owner routing (a webhook map) can be
  added later if reps want separate rooms.
- Fires on **new-deal creation only** (the "new lead" moment), matching the
  script's intent. The standalone `Scripts/googlechat-new-leads.mjs` still exists
  for manual/backfill runs but is no longer needed for live forwarding.
- Card uses `GoogleChat:CrmWebBaseUrl` for the `/opportunities/{id}` deep link.

---

## ① Incoming-webhook script — `Scripts/googlechat-new-leads.mjs` (2026-07-01)

**Why:** the per-owner DM bot (②) needs a Google Cloud bot + service account, which
is blocked on Workspace admin access. Ken asked for a plain script instead. A Google
Chat **incoming webhook** POSTs `{"text":...}` to a URL with no bot/OAuth — the
lightweight path.

**What it does.** Standalone Node script (sibling of `meta-auto-reply.mjs`): polls
the CRM Postgres for **newly-created `Opportunities`** (leads) in an org and posts a
formatted card (deal, contact, phone/email, owner, stage, amount, + the
`{web}/opportunities/{id}` deep link) to a Google Chat space via its incoming webhook.

**Files:**
```
Scripts/googlechat-new-leads.mjs   the poller/sender (read-only SQL; dry-run by default)
Scripts/package.json               one dep: pg (installed); type=module + npm run scripts
Scripts/googlechat-new-leads-state.json      (runtime) watermark + sent-ids, so no double-send
Scripts/googlechat-new-leads-webhooks.json   (optional) { "<ownerUserId>": "<webhookUrl>" } per-owner routing
```

**Key behavior / decisions:**
- **Read-only** on the DB — SELECT only, never writes to Postgres.
- **Watermark + sent-ids** in the state file → a lead is never posted twice. First
  live run starts the watermark at *now*, so it does **not** blast the ~200 existing
  deals; `--backfill <hours>` opts into history.
- **DB creds:** `CRM_DB` env accepts the exact .NET connection string from
  `appsettings.json` (parsed in-script), or `DATABASE_URL=postgres://…`.
- **Webhook:** `GCHAT_WEBHOOK_URL` env (one shared team space). Optional per-owner
  map file overrides per `ownerUserId`, falling back to the default.
- **Flags:** `--live` (default dry-run), `--watch`+`--interval`, `--org` (default 9),
  `--since`/`--backfill`, `--source <name>`, `--fb-only` (Messenger-sourced only).
- **Tradeoff (hard limit):** an incoming webhook is **space-scoped** — it posts to a
  room everyone in it sees; it **cannot** deliver a private per-rep DM. True per-owner
  DMs are the ONLY thing that requires bot ② (or one webhook per rep's own space).

**Verified 2026-07-01:** dry-run against live org 9 rendered correct messages
(contact/owner/stage/amount/link) for real deals. Placeholder values ("N/A", "-",
"none") are stripped from phone/email/company. **Not yet sent** — needs the webhook URL.

**To make it send:**
1. Google Chat → target space → **Apps & integrations → Add webhooks** → copy the URL
   (`https://chat.googleapis.com/v1/spaces/…/messages?key=…&token=…`). If the option is
   missing, a Workspace admin enables webhooks (Admin console → Apps → Google Chat).
2. `cd Scripts && npm install` (already done here).
3. PowerShell: `$env:CRM_DB="…"; $env:GCHAT_WEBHOOK_URL="…"; node googlechat-new-leads.mjs --live`
   (add `--watch` to keep polling). Optionally schedule it (Task Scheduler / server cron).

**Open:** whether to run it as a scheduled/always-on task on the server (vs `--watch`
on a workstation) is not decided. `GCHAT_CRM_WEB_BASE_URL` defaults to
`https://crm.myvancloud.com` — override if the web host differs.

---

## NOTE — org 9 reps' `GoogleChatSpace` populated (2026-07-01)

Per Ken, the 7 Luftcrete (org 9) sales reps' `Users.GoogleChatSpace` values were
written directly to prod from the Chat links he provided (normalized to `spaces/<id>`):

| User (Id) | GoogleChatSpace |
|---|---|
| Kristine Joyce Jucal (8) | `spaces/AAQAFDHlkWE` |
| Earl John Gala (7) | `spaces/AAQAsUKyDmY` |
| Bryan Paul Cabrera (51) | `spaces/AAQADuN4V0s` |
| Ma. Theresa Tactay (20) | `spaces/AAQAdPQWgOo` |
| Ian Concepcion (50) | `spaces/AAQAuc-ll8U` |
| Jane Fuerte (27) | `spaces/AAQA92l0Moo` |
| Dennis Carl Jalandoni (30) | `spaces/AAQAh7VP6ug` |

⚠️ **These were derived from `chat.google.com/app/chat/…` deep-links, not from the
Chat API.** They feed the DM-bot path (② `NotifyDealOwnerAsync` → POST `spaces/{id}/messages`),
NOT the webhook script (① uses space webhook URLs, not per-user spaces). A send to
these ids only succeeds if (a) the bot service account is configured + `GoogleChat:Enabled=true`
+ deployed, AND (b) the bot is a member of each space. If a send returns 404/403, re-resolve
the correct space via `POST /api/google-chat/register` (findDirectMessage by email). Values
are reversible — null the column to undo.

## ② Per-owner DM bot (.NET) — deferred, needs bot creds

## ✅ What was built (CRM API — `MobileCRM/MobileCRM`)
```
Models/User.cs                              + GoogleChatSpace (nullable, 128) — the bot↔user DM space
Migrations/…_AddUserGoogleChatSpace.cs      adds the one column (auto-applies at startup)
Services/GoogleChat/IGoogleChatService.cs   IsConfigured, NotifyDealOwnerAsync, ResolveDirectMessageSpaceAsync,
                                            GetStatusAsync/RegisterAsync/DisconnectAsync, GoogleChatStatus record
Services/GoogleChat/GoogleChatService.cs    service-account RS256-JWT → OAuth token (built-in crypto, no new NuGet),
                                            cached; posts to chat.googleapis.com; all failures swallowed+logged
DTOs/GoogleChat/GoogleChatDtos.cs           RegisterGoogleChatRequest, GoogleChatStatusResponse
Controllers/GoogleChatController.cs         [Authorize] GET status, POST register, POST disconnect (self-service)
Services/OpportunityService.cs              injects IGoogleChatService; notifies owner on Create + Reassign
Program.cs                                  named HttpClient "GoogleChat" + AddScoped IGoogleChatService
appsettings.json                            GoogleChat: { Enabled:false, ServiceAccountKeyPath, CrmWebBaseUrl }
```
**Notify events wired:** deal **Create** ("New deal assigned to you") and
**Reassign** ("Deal reassigned to you"). Each sends a text DM with
`{CrmWebBaseUrl}/opportunities/{id}`. The owner's `GoogleChatSpace` rides in on
the repo's existing `OwnerUser` include. Easy 1-liners to add later: **Claim**,
**Won** (`ChangeStatusAsync`), Meta-lead round-robin assignment (`MetaLeadService`).

## ⏭️ To go live (needs you / Workspace admin)
1. Create a Google Chat **bot/app** in Google Cloud (enable Chat API), download
   its **service-account JSON key**, place it at the configured
   `GoogleChat:ServiceAccountKeyPath`, set `GoogleChat:Enabled=true`, and set
   `GoogleChat:CrmWebBaseUrl` to the real CRM web host.
2. Each rep **messages the bot once** (so the bot↔user DM exists), then hits
   **Connect** in the CRM (`POST /api/google-chat/register`, no body) — the
   server resolves their DM space by email. Or paste a space explicitly.
3. Redeploy the API (migration auto-applies). Reassign a deal to a registered
   rep → they get a Chat DM with the deal link.
4. **Web + mobile** "Connect Google Chat" button (calls the 3 endpoints) — NOT
   built yet (clients live in `CRMMHIWEB` / `MHIMOBILECRM`).

## ⚠️ Known gaps / decisions deferred
- **No bot event webhook yet.** Auto-capturing a user's space the instant they
  message the bot (a `POST /api/google-chat/events` receiver with Google
  token verification) is not built — opt-in currently goes through
  `register` (email-resolve or paste). Add the verified webhook later if the
  email-resolve path proves clunky.
- **Which deal events** beyond Create+Reassign is still open (Ken said "the
  deals itself"); add Won/stage/Meta-lead when confirmed.

## The goal (Ken, 2026-06-30)
Send a Google Chat message **about a deal to that deal's OWNER only** (the
assigned sales rep) — not to the whole team. The message **includes a link to
that deal**. Plus a **self-service setup** so each member registers their own
Google Chat themselves ("no longer need [IT/manual]").

### The "deal link" (per META_HANDOFF 2026-06-26 "Share with sales rep")
The link is the existing **authenticated deep link** to the deal:
`<crm-web-base>/opportunities/{opportunityId}` (the modal's share feature can
also target `/contacts/{personId}`). It is **authenticated, no public token** —
which is correct here because the recipient is the **owner** (a logged-in CRM
user), so clicking it opens the deal after normal login. The Google Chat message
embeds this URL. Web base comes from config (the CRM web host).

Luftcrete (org 9) member → Google Chat DM links were provided (Kristine Joyce
Jucal, Earl John "EJ" Gala, Bryan Paul Cabrera, Ma. Theresa Tactay, Ian
Concepcion, Jane Fuerte, Dennis Carl Jalandoni). **⚠️ These `chat.google.com/app/chat/AAQA…`
links only *open* a DM — they are NOT send-able webhook URLs.** See mechanism below.

## What exists in the CRM today
- `Services/NotificationService.cs` + `NotificationsController.cs` — in-app
  notifications. Mobile push via FCM / OneSignal / Expo. Email via MailKit.
- **No Google Chat integration of any kind.** This is all-new work.
- Deals (`Opportunity`) have an **`OwnerUserId`** — that's the "owner" to notify.

## Mechanism — only one option really fits
**Per-owner DM requires a Google Chat BOT/app** (Google Cloud project + Chat API
+ service account; each user opens a 1:1 with the bot once → bot can DM them).
- Webhooks are **space-scoped**, post as a generic webhook, and can't target an
  individual's DM — so they DON'T satisfy "only send to the owner" and aren't
  self-service. Ruled out for this requirement.
- The bot path is ALSO what enables "users set themselves up": a member messages
  the bot (or clicks an add link) → the CRM stores their Chat user id. No admin
  per-user wiring, no IT.

## ⛔ THE GATE (blocks everything)
**Who has admin on the Luftcrete Google Workspace / Google Cloud?** Building the
bot needs someone to: create/enable a Google Cloud project, enable the Chat API,
configure the Chat app, and (for a Workspace-internal bot) have a Workspace admin
approve it. Without this access, a per-owner DM bot can't be built — and webhooks
can't do per-owner DMs. So this is the first thing to confirm.

## Open questions
1. **Workspace/Cloud admin access?** (the gate above)
2. **Which deal moments fire a message?** assigned-to-me / stage change / Won /
   Lost / new deal — TBD (Ken said "the deals itself"; needs the exact events).
3. **Replace or augment?** Google Chat in addition to existing in-app/push, or
   instead of? (Assume *in addition* unless told otherwise.)
4. **Identity mapping.** Bot path: store each user's Google Chat user id on their
   CRM profile, populated when they opt in. The pasted DM links are not usable
   directly — confirm we go the bot/opt-in route.
5. **Scope.** Luftcrete (org 9) only, or any org? (Assume per-user opt-in, so any
   org whose members register works.)

## Likely shape (once the gate clears) — for discussion
- A `GoogleChatService` (named `HttpClient`, like `"Anthropic"`/`"Gemini"`), bot
  credentials from config/secret.
- Store `GoogleChatUserId` (or DM space name) per `User`; a self-service
  "Connect Google Chat" action that captures it on opt-in.
- Hook deal events (in `OpportunityService` where owner is set / stage changes /
  Won) → if the owner has a registered Chat id, send a card/message.
- Gracefully no-op when the owner hasn't opted in.
