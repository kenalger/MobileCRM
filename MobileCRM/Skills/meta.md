# CRM ↔ Meta (Facebook Page) connection — Messenger lead ingestion

**Status:** BUILT 2026-06-22 across **API + web + mobile** — all builds/typechecks clean. **Not yet deployed / not runtime-tested** (needs a live Meta app + public HTTPS callback — see "Deploy / go-live" at the bottom). Connects a CRM organization to a Facebook **Page**, ingests that Page's **Messenger** conversations into the CRM via the **Graph API** webhook, persists each thread, and **auto-converts every conversation into a Person (contact) + an Opportunity (deal) + (org-conditionally) deal Activities**. Modeled on the per-organization, encrypted-secret pattern in `Skills/connectiontoacs.md` / `Skills/crossplatform.md`.

## What shipped (2026-06-22)

**API (`MobileCRM`)** — migration `20260622072217_AddMetaConnection` (Person.Email → nullable; +`MetaPageConnections`/`MetaConversations`/`MetaMessages`). Models, `Data/AppDbContext.cs` config, DTOs under `DTOs/Meta/`, `Repositories/IMetaRepository`+`MetaRepository`, `Services/Meta/{IMetaService,MetaService,IMetaLeadService,MetaLeadService,MetaLeadParser}`, `Controllers/MetaController` (org API, **GET+POST only**) + `Controllers/MetaWebhookController` (`[AllowAnonymous]`, GET verify + POST with raw-body HMAC `X-Hub-Signature-256`). Reuses `IConnectionCrypto` for token/app-secret encryption. Registered scoped in `Program.cs`. Build clean (0 errors).

**Web (`CRMMHIWEB/crmmhiweb`)** — `src/types/meta.types.ts`, `src/services/metaService.ts` (GET/POST only), `src/pages/Settings/MetaSection.tsx` (admin Settings card → connect/manage + copyable callback URL + verify token), `src/pages/Inbox/Inbox.tsx` (read-only inbox, links to Contact + Deal), route `/inbox` + sidebar "Inbox" nav. `tsc` + `npm run build` clean. (Uses the `MessageCircle` lucide icon — lucide dropped its `Facebook` brand glyph.)

**Mobile (`MHIMOBILECRM`)** — `src/models/meta.ts`, `src/services/meta-api.ts` (GET/POST only), `src/stores/use-meta-store.ts`, admin connect screen `app/meta.tsx` (linked from Settings → Workspace → Integrations), read-only inbox `app/messenger/index.tsx` + `app/messenger/[id].tsx` (SideMenu "MESSAGING" entry; links to `/person/[id]` + `/opportunity/[id]`). Copy uses an `Alert` fallback (no `expo-clipboard` dep). New routes use `as never` casts pending an Expo Router typed-manifest regen (`expo start` once clears them). New files typecheck clean.

> Sections below are the design playbook + locked decisions — still the accurate architecture reference. The §2–§6 "what to build" lists are now DONE.

> **First, read these (do not skip):**
> - `Skills/crossplatform.md` + `Skills/connectiontoacs.md` — the per-org connection + encrypted-secret rules. Binding here too: **every Meta credential is scoped to one `OrganizationId`, stored encrypted, never in `appsettings.json`/logs/source.**
> - `Skills/route.md` — file locations. Web: `C:\Users\Ken\Documents\MyvanHoldingsIncAPI\CRMMHIWEB\crmmhiweb`. Mobile: `C:\Users\Ken\Documents\MyvanHoldingsIncAPI\MHIMOBILECRM`.
> - `Models/OrganizationConnection.cs` — encryption pattern to copy. `Services/Connections/ConnectionCrypto.cs` — the crypto helper to **reuse** for the Page token + app secret.
> - `Models/Person.cs`, `Models/Opportunity.cs`, `Models/Source.cs`, `Models/OrganizationMember.cs` — the targets the auto-convert writes to.

---

## LOCKED DECISIONS (answered 2026-06-22 — build to these)

| # | Decision | Choice |
|---|---|---|
| 1 | **Channels in scope** | **Messenger DMs only** (webhook field `messages`). No comments / IG / Lead Ads / WhatsApp in v1. |
| 2 | **Direction** | **Read-only mirror.** Conversations + contacts flow Meta → CRM only. Agents still reply *inside Messenger*. **No Send API, no reply endpoint.** |
| 3 | **History** | ~~**Webhook-only.** No backfill — threads/contacts appear as new messages arrive. No Graph read of `/conversations`.~~ **SUPERSEDED 2026-06-24** — added a Graph **pull/sync** path (`POST /api/meta/page-connection/sync` + opt-in poller) that reads `/{pageId}/conversations?...messages{...}` and feeds the **same idempotent pipeline**. Lets messages be mirrored before the webhook/App-Review is live. Webhook + pull now coexist (dedupe on each message's Graph id). See `META_HANDOFF.md` → "Graph pull/sync path". |
| 4 | **Convert trigger** | **On first inbound message** — every new sender immediately becomes a Person. |
| 5 | **Person.Email** | **Make Email nullable** (migration on `Person`). No placeholder emails. |
| 6 | **Lead owner** | **Round-robin among non-admin members** (salesperson-role only; admins/co-admins excluded). |
| 7 | **Identity / dedupe** | **PSID is the conversation key** (threads messages, required by Meta). **Person dedupe** matches an existing contact by **name OR company name OR email OR phone**; else create. |
| 8 | **Extraction** | **Regex/label matcher only** (no AI call). Parse `name` / `number`·`phone`·`mobile` / `company`·`business` / `email` from free text. |
| 9 | **Meta App model** | **Per-org app + secret.** Each org brings `pageId` + Page token + **App Secret**. Verify per-connection. |
| 10 | **What to create** | **Person + Opportunity.** Every conversation maps to a deal: new contact → new Opportunity; returning contact → their **open** Opportunity, or a new one if none is open (decision #16). |
| 11 | **Field updates on return** | **Fill blanks only.** Never overwrite data already on the contact (preserves agent edits). |
| 12 | **Notifications** | **None** in v1. Leads appear silently in the Inbox. |
| 13 | **Token expiry** | **Ignore in v1.** If a token dies, ingestion stops until someone re-pastes it. No expiry detection. |
| 14 | **Messages → deal Activities** | Each inbound Messenger message is **also logged as an `Activity` on the linked deal** — **one Activity per message** (decision answered 2026-06-22). |
| 15 | **Activity type / org-conditional** | Activity is created **only if the org has an active `ActivityType` with `Code == "message"`**. If not, the message is **mirrored to `MetaMessage` only** (no Activity). This is the "depending on that org" behavior. |
| 16 | **Deal linkage for returning leads** | Attach to the contact's **open** Opportunity; if none is open, **create a new one**. (Supersedes the earlier "no deal for returning contacts.") |
| 17 | **Message body storage** | **`MetaMessage` is the source of truth** (full text). `Activity.Subject` holds a **200-char preview** only — no schema change to the shared `Activity` table. |

---

## THE ACTUAL GOAL

> **An org admin pastes their Facebook App's Page ID + Page Access Token + App Secret into a CRM settings screen. From then on, every Messenger conversation that Page receives is mirrored into the CRM (read-only): the thread is saved, and the sender is auto-created/updated as a Person — pulling name, phone number, and company name out of the conversation. A brand-new contact also gets an Opportunity opened, assigned round-robin to a non-admin member.**

Inbound pipeline: **Meta webhook → resolve org by Page ID → upsert `MetaConversation` + `MetaMessage` → regex-extract lead fields → upsert `Person` (dedupe by name/company/email/phone) → link the contact's deal (open Opportunity, else new) + round-robin assign → if the org has a "message" activity type, log the message as an `Activity` on that deal.**

---

## Sample Page data (Luftcrete) — for testing

| Field | Value |
|---|---|
| Page | **Luftcrete Philippines** |
| Page ID | `204323436089372` |
| Page Access Token | `EAAa8gYZBwDyw…` (long-lived Page token — **secret**) |

> ⚠️ **Do not commit the token.** Provided out-of-band for testing only. Entered through the web UI (§6), stored **encrypted** in `MetaPageConnection.PageAccessTokenCiphertext` — never in this file, `appsettings.json`, logs, or committed source. Page **name + ID** are not secret; the **token + app secret** are.

---

## 1. Per-organization, always — the hard invariant

Same rule as every table here (`CLAUDE.md` → multi-tenancy): **a Page belongs to exactly one CRM org, and every Meta row carries `OrganizationId`.**

- The webhook is org-agnostic — it only says "Page `204323436089372` got a message." Resolve `OrganizationId` by the `MetaPageConnection` whose `PageId` matches. **That lookup is the only place tenancy is established on the inbound path;** everything created (conversation, message, person, opportunity) inherits that `OrganizationId`.
- Unique index on `PageId` (one Page → one CRM org) and on `(OrganizationId, PageId)`.
- All read endpoints filter by the caller's `orgId` claim, like every existing repository.

---

## 2. Data model (3 new entities + 1 column change + migration)

Models in `Models/`, DbSets + Fluent config in `Data/AppDbContext.cs`, then `dotnet ef migrations add AddMetaConnection`. Key types per house convention: credential row = `int` PK; conversation/message = `Guid` PK.

### 2.0 Change to existing `Person` (decision #5)
Make `Person.Email` **nullable** — drop `[Required]`, change column to nullable in the migration. Audit code that assumes non-null Email (peopleService, response DTOs, search). This is the only edit to an existing table.

### 2.1 `MetaPageConnection` (per-org credential — `int` PK)
```
Id                         int (PK)
OrganizationId             int (FK)                 -- tenancy
PageId                     string(64)  UNIQUE       -- "204323436089372"
PageName                   string(200)              -- "Luftcrete Philippines"
PageAccessTokenCiphertext  string (NOT NULL)        -- encrypted Page token (DataProtection)
AppSecretCiphertext        string (NOT NULL)        -- encrypted per-org App Secret (decision #9)
WebhookVerifyToken         string(128)              -- random; echoed on GET verify
Status                     string(20) = "active"    -- active | revoked | error
LastSyncAtUtc              DateTime?
CreatedAtUtc / UpdatedAtUtc
RrCursor                   int = 0                  -- round-robin pointer (decision #6)
```
- **Reuse `IConnectionCrypto`** with purposes `"MetaPageConnection.AccessToken"` / `"MetaPageConnection.AppSecret"`. The DTO returns only a masked token tail; plaintext is decrypted only for an outbound Graph call (profile lookup) or for HMAC verify.

### 2.2 `MetaConversation` (thread — `Guid` PK)
```
Id                 Guid (PK)
OrganizationId     int                              -- tenancy
MetaPageConnectionId int (FK)
PersonId           Guid? (FK Person)                -- auto-converted contact (§4)
SenderPsid         string(64)                       -- page-scoped user id — THE thread key (decision #7)
SenderName         string(200)?                     -- profile name (best-effort Graph lookup)
LastMessageAtUtc   DateTime
LastMessagePreview string(500)?
UnreadCount        int = 0
CreatedAtUtc / UpdatedAtUtc
```
- Unique index `(MetaPageConnectionId, SenderPsid)` — one thread per (page, sender).

### 2.3 `MetaMessage` (one message — `Guid` PK)
```
Id              Guid (PK)
ConversationId  Guid (FK)
OrganizationId  int
MetaMessageId   string(128)? UNIQUE-nullable        -- Meta's mid → idempotency on webhook retries
Direction       string(10) = "inbound"              -- read-only mirror; always inbound in v1
Text            string(4000)?
AttachmentsJson string?                             -- raw attachments metadata
SentAtUtc       DateTime
CreatedAtUtc
```
- Unique index on `MetaMessageId` so a redelivered webhook can't duplicate a message (Meta retries).

> `MetaMessage` is the **full-fidelity source of truth** for the thread (`Models/Activity.cs` has no long body — only `Subject`, max 200). When the org has a `"message"` activity type, each message is **also projected** into an `Activity` on the deal (§4 Step E) — `MetaMessage` keeps the complete text, the `Activity` is a 200-char preview pointing at the same deal. The two are not mutually exclusive.

---

## 3. Webhook ingestion (Meta → CRM, Graph API)

New `Controllers/MetaWebhookController.cs`, base `/api/meta/webhook`, **`[AllowAnonymous]`** (Meta is unauthenticated; verify with signature + verify token).

### 3.1 `GET /api/meta/webhook` — subscription verification
Echo `hub.challenge` **only if** `hub.verify_token` matches a known `MetaPageConnection.WebhookVerifyToken`; else 403.

### 3.2 `POST /api/meta/webhook` — message delivery
1. **Verify `X-Hub-Signature-256`** = `sha256=HMAC(appSecret, rawBody)`, constant-time, using the matching connection's decrypted `AppSecretCiphertext`. Buffer the **raw** body before model binding for the HMAC. (Per-org app secret — decision #9.)
2. Parse `entry[].messaging[]`, handle only the **`message`** event (decision #1):
   - `entry[].id` = Page ID → `MetaPageConnection` → `OrganizationId`. No match → 200 + ignore.
   - `sender.id` = PSID → upsert `MetaConversation` on `(connectionId, psid)`.
   - Idempotency: skip if `message.mid` already a `MetaMessage.MetaMessageId`.
   - Insert inbound `MetaMessage`; update conversation preview/timestamp/unread.
   - **Auto-convert** (§4).
3. **Always return 200 fast.** Meta retries non-200 and disables the webhook after repeated failures.
4. Best-effort: `GET /{psid}?fields=first_name,last_name` with the decrypted Page token to fill `SenderName`.

---

## 4. Auto-convert conversation → Person (+ Opportunity)

On the **first inbound message** (decision #4), and again whenever new info is parsed, run `IMetaLeadService`:

**Step A — extract fields (regex only, decision #8):** from the message text, label-match `name`, `number`/`phone`/`mobile`, `company`/`business`, `email`. No AI.

**Step B — find or create Person (decision #7), scoped to the conversation's org:**
Match an existing `Person` where **name** matches (FirstName+LastName) **OR** `CompanyName` matches **OR** `Email` matches **OR** `Phone` matches. If found → reuse. Else → create.
> Caveat to watch: name/company matching can collide (two different "Juan"s). The `SenderPsid` on the conversation is the authoritative thread link; treat the field-match as a best-effort merge and prefer an exact phone/email match over a name match when both exist.

**Field mapping → `Models/Person.cs` (fill-blanks-only on updates, decision #11):**
| From convo | Person field | Notes |
|---|---|---|
| name (split first space) | `FirstName` / `LastName` | fallback `FirstName = SenderName`, `LastName = "(Messenger)"` |
| number/phone | `Phone` | — |
| company/business | `CompanyName` | — |
| email | `Email` | **nullable now** (decision #5) — leave null if none |
| — | `Status` | default `"Contacted"` |
| — | `SourceId` | org's **"Facebook / Messenger"** `Source` (auto-create if missing) |
| — | `OrganizationId` | conversation's org |
| — | `OwnerUserId` | round-robin (Step D) |

On a returning lead, **only populate empty fields** — never overwrite existing values.

**Step C — link the deal (every conversation → an Opportunity, decisions #10/#16):**
- **New Person** → create one `Opportunity` (default first `SalesStage` for the org, name e.g. `"Messenger lead — {FirstName} {LastName}"`, link the contact, amount null/0).
- **Returning Person** → find their **open** Opportunity (status not in a closed/Won/Lost stage). If one exists → use it. If none is open → create a new one (same defaults).
- Store the chosen `OpportunityId` on the `MetaConversation` so later messages in the thread reuse the same deal.

**Step D — round-robin owner (decision #6):**
- Pool = active **non-admin** `OrganizationMember`s (exclude `Admin`/`CoAdmin`).
- Assign using `MetaPageConnection.RrCursor` advanced modulo pool size; persist the cursor. Set both `Person.OwnerUserId` and the `Opportunity` owner to the chosen member (only when newly created — don't reassign an existing deal).
- Empty pool → leave unowned (`OwnerUserId = null`).

**Step E — log the message as a deal Activity (decisions #14/#15/#17):**
- Resolve the org's message activity type: the **active `ActivityType` whose `Code == "message"`** — matched on the **stable slug, NOT the display `Name`**.
  > Worked example — this org's seeded "message" default was renamed: **`Name = "Message/Call/Follow up"`, `Category = "Communication"`, `Code = "message"`**. Matching by `Code` still finds it; matching by `Name == "Message"` would miss it. (Its other types — "Meeting/ Site Visit", "Quotation", both `Category = "Engagement"` — are irrelevant here.)
- **If found** → create an `Activity` per inbound message:
  - `OpportunityId` = the deal from Step C; `SalesPersonId` = the deal owner (round-robin member, or the admin if unowned);
  - `ActivityTypeId` = the resolved type's `Id`; legacy `Type = "Message"` (backward-compat column);
  - `Subject` = first **200 chars** of the message text (preview only — full text lives in `MetaMessage`, decision #17);
  - `Timestamp` = the message's `SentAtUtc`;
  - message attachments → `ActivityAttachment` rows (`FileUrl` = the Meta CDN URL, best-effort).
- **If not found** (no active type with `Code == "message"`) → **mirror only**: the `MetaMessage` is still saved, but **no Activity** is created (decision #15).
- **Idempotency:** create the Activity only when a *new* `MetaMessage` is inserted (i.e. inside the `message.mid` dedupe guard from §3.2), so a redelivered webhook never double-logs an activity.

**No push notification** (decision #12).

---

## 5. Org-facing API (all `[Authorize]` + `[RequireOrganization]`; credential writes `[RequireAdmin]`)

New `Controllers/MetaController.cs` + `Services/Meta/IMetaService.cs` + `Repositories/IMetaRepository.cs` — register `AddScoped` in `Program.cs`. Use `GetOrgId()`/`GetUserId()` helpers. **No reply endpoint** (read-only — decision #2).

| Method + route | Gate | Purpose |
|---|---|---|
| `GET /api/meta/page-connection` | RequireOrganization | Org's connection (token + secret masked). |
| `POST /api/meta/page-connection` | RequireAdmin | Connect: `{ pageId, pageName, pageAccessToken, appSecret }`. Encrypts, generates `WebhookVerifyToken`, returns it for Meta-side setup. |
| `POST /api/meta/page-connection/update` | RequireAdmin | Re-paste token / update name (manual reconnect — decision #13). |
| `POST /api/meta/page-connection/disconnect` | RequireAdmin | Disconnect (status → revoked). |
| `GET /api/meta/conversations?page=&pageSize=` | RequireOrganization | Paged thread list (`(items,total)` → `PagedResponse`). |
| `GET /api/meta/conversations/{id}/messages` | RequireOrganization | Messages in a thread (org-filtered). |

Error mapping per house pattern (`InvalidOperationException`→400/409, `KeyNotFoundException`→404). DTOs under `DTOs/Meta/`: `MetaPageConnectionResponse` (masked), `ConnectPageRequest`, `MetaConversationResponse`, `MetaMessageResponse`.

> **Controllers expose GET + POST only** (house convention — no PUT/DELETE). Update and disconnect are POST sub-routes (`/update`, `/disconnect`).

---

## 6. Web frontend (MUST be updated here — `CRMMHIWEB\crmmhiweb`)

Mirror the existing Connections feature shape:
- **Service** `src/services/metaService.ts` (clone `connectionsService.ts`; uses `src/services/api.ts`): `getConnection`, `connectPage`, `updateConnection`, `disconnect`, `listConversations`, `getMessages`. (No `reply`.)
- **Types** `src/types/meta.types.ts`. **Store** `src/store/useMetaStore.ts` if needed.
- **Settings card** in `src/pages/Settings/Settings.tsx` (admin-only): form for **Page ID + Page Access Token + App Secret**, [Connect], then show the generated **verify token + callback URL** (`https://<api-host>/api/meta/webhook`) to paste into the Meta App dashboard.
- **Inbox page** `src/pages/Inbox/` (model after `src/pages/Connections/Connections.tsx`): conversation list + **read-only** thread view (no reply box) + link to the linked Contact (`src/pages/Contacts`). Register route in `src/router/routes.ts` + `index.tsx`, add sidebar nav.
- Show "Linked to {contact}" / "Deal opened" indicators so the auto-convert is visible.

**Mobile (`MHIMOBILECRM`) — BUILT.** Mirrors the web feature: `src/models/meta.ts`, `src/services/meta-api.ts` (GET/POST only), `src/stores/use-meta-store.ts`, admin connect/manage screen (`app/meta.tsx` + `src/features/meta/components/meta-connection-screen.tsx`, linked from Settings → Workspace → Integrations next to Connections), and a read-only Messenger inbox (`app/messenger/index.tsx` list + `app/messenger/[id].tsx` thread, reachable from the SideMenu "MESSAGING" section, links to `/person/[id]` and `/opportunity/[id]`). Copy actions use an `Alert` fallback (no `expo-clipboard` dep). New routes use `as never` casts pending an Expo Router typed-manifest regen (run the dev server once to clear). Typecheck clean for all new files.

---

## 7. Meta App / dashboard setup (per-org, one-time)

Each org's admin, in **their own** Meta Developer app (decision #9):
1. Add **Messenger** product, subscribe the app to the Page (`pages_messaging`), generate the **long-lived Page Access Token**.
2. Add **Webhook**: callback `https://<api-host>/api/meta/webhook`, verify token = value from §5 `POST`, subscribe the **`messages`** field only.
3. Copy the **App Secret** into the CRM connect form (used for `X-Hub-Signature-256` verify).

API host must be **HTTPS + publicly reachable** (use `ngrok http 5036` for local testing — Meta rejects `localhost`).

> **Operational step-by-step + gotchas** (Business-Suite-vs-Developers, same-app token/secret invariant, App-Review-not-needed-for-dev) are in `META_HANDOFF.md` → "Meta App dashboard setup".

---

## 8. Build / go-live checklist (from `MobileCRM/MobileCRM/`)

**Build — DONE 2026-06-22 (see "What shipped" at top):**
1. ✅ `Person.Email` nullable; 3 new models + Fluent config in `AppDbContext.cs`.
2. ✅ Migration `20260622072217_AddMetaConnection` (auto-applies at startup).
3. ✅ Repo + services + controllers; registered `AddScoped` in `Program.cs`; reuses `IConnectionCrypto`.
4. ✅ `dotnet build` clean.
5. ✅ Web (`crmmhiweb`) Settings card + Inbox + route — `tsc`/`npm run build` clean. ✅ Mobile (`MHIMOBILECRM`) connect screen + inbox — new files typecheck clean.

**Remaining — deploy / go-live (NOT done; needs ops + a live Meta app):**
6. Deploy the API to a **public HTTPS** host (Meta can't verify a localhost webhook — the "code-complete ≠ live" trap from `connectiontoacs.md`). On mobile, run `expo start` once to regenerate the typed-route manifest and drop the `as never` casts.
7. In the org's Meta App (§7): generate the long-lived Page token + app secret, then via the CRM Settings → Facebook Page screen connect the Page (which returns the callback URL + verify token); paste those into Meta → Messenger → Webhooks and subscribe the **`messages`** field.
8. Connect the **Luftcrete** Page (paste real token at runtime), send a test Messenger message, confirm: `MetaConversation` + `MetaMessage` appear, a `Person` is auto-created with mapped name/phone/company, an `Opportunity` is linked (open one reused, else new), ownership lands on a round-robin non-admin member, and — because this org has a `Code == "message"` type ("Message/Call/Follow up") — an `Activity` of that type appears on the deal with the message as its `Subject` preview. Re-send the same `mid` (or trigger a Meta retry) and confirm **no duplicate** message/activity.

**Verify at build time (the one runtime-unknown):** that the org's "Message/Call/Follow up" `ActivityType` row actually has `Code == "message"` (true if seeded by `SeedDefaultsAsync`; a manually-created type may have null `Code`, in which case no Activity is logged — §4 Step E falls back to MetaMessage-only).

---

## TL;DR
Per-org `MetaPageConnection` (encrypted Page token + app secret, keyed by Page ID) → Messenger webhook resolves org by Page ID → persist `MetaConversation`/`MetaMessage` (read-only, full text) → regex-extract fields → upsert `Person` (Email now nullable; dedupe by name/company/email/phone; fill-blanks-only) → link the contact's deal (open `Opportunity` reused, else new) and round-robin to a non-admin member → **if the org has an active `ActivityType` with `Code == "message"`** (this org's is displayed "Message/Call/Follow up"), log each message as an `Activity` on the deal (`Subject` = 200-char preview); otherwise mirror to `MetaMessage` only. No replies, no backfill, no notifications, no token-expiry handling in v1. Web work in `CRMMHIWEB/crmmhiweb` (Settings card + read-only Inbox). Sample Page: **Luftcrete Philippines / 204323436089372**, token entered at runtime, never committed.
