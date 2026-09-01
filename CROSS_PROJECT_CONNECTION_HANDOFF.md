# Cross-Project Connection Handoff (CRM ↔ PDMS)

**Date:** 2026-05-29
**Last updated:** 2026-06-02 (key-hash bug fixed in `confirm-connection`; new inventory feature consumed the bridge — see INVENTORY_SYNC_HANDOFF.md)
**Status:** Code complete on both sides. **Existing pairings created before 2026-06-02 should be revoked + re-paired** — the `confirm-connection` bug below left the wrong value in PDMS's `inbound_key_hash`, breaking any CRM→PDMS server-to-server call.

> **2026-06-02 cross-ref:** The first concrete feature built on this bridge — PDMS realty inventory in the CRM deal form — shipped today. Architecture, endpoints, and the new pull direction are in [INVENTORY_SYNC_HANDOFF.md](./INVENTORY_SYNC_HANDOFF.md). The handoff also documents the `confirm-connection` key-hash bug that this session found and fixed.
>
> **2026-06-02 bug fix in the bridge itself:**
> - `PDMS/supabase/functions/confirm-connection/index.ts` — `inbound_key_hash` and `inbound_key_last_four` now use `keyForRemote` (the key we generate, which the acceptor sends back when calling us), not `body.outboundKey` (the key the acceptor generated, which WE use to call them). Symmetric bug also fixed in `MobileCRM/Services/Connections/ConnectionService.cs::ConfirmAsync`. The push direction (PDMS→CRM) never tripped this because CRM's `AcceptAsync` was correct on the acceptor side; the pull direction surfaces it the moment CRM dials in with `X-Connection-Key`.
>
> **2026-06-02 earlier cross-ref (Contacts/Insights/Reassign):** The CRM-side changes (Contacts owner-name, Insights modal scoping, deal Reassign route) are documented in `MobileCRM/MEMBER_PERFORMANCE_HANDOFF.md`. None of them affect the `OrganizationConnection` schema, the connection bridge, or the inbound/outbound key flow.

**Done 2026-06-01:**
- PDMS Edge Functions deployed (all 9 ACTIVE on `fhovwwwsxsgeeabfsyxs`). Four inbound-from-CRM functions (`confirm-connection`, `revoke-connection`, `rotate-keys`, `ingest`) marked `verify_jwt = false` in `supabase/config.toml` and redeployed — CRM's server-to-server calls now reach the function code instead of being rejected by the Supabase gateway with 401. Smoke-tested.
- `safeLoad` env-load hardening on all 9 functions — missing env now returns CORS-enabled `{ error: "config_error", … }` instead of an opaque "Failed to fetch."
- `PDMS_CONNECTION_SECRET` set on PDMS (48-byte CSPRNG base64).
- Migrations `0015_pdms_organization_connections` (tables) + `0016_pdms_connections_cleanup` (cleanup function + daily pg_cron job at 03:17 UTC) applied to remote PDMS DB via `supabase db query --linked --file` (out-of-band — see Migration ledger drift in Gotchas).
- `pg_cron` 1.6.4 extension enabled on PDMS.
- CRM `ConnectionCleanupService` hosted service added — runs every 24h, deletes `revoked` / `expired` rows older than 7 days.

**Pending:**
- CRM API redeploy (so the new `ConnectionCleanupService` runs in prod and the dev `MOBILECRM_PUBLIC_URL` env var override is no longer relevant).
- CRM public URL / tunnel for bidirectional ops (PDMS-initiated revoke / rotate / ingest needs CRM reachable from the public internet — only matters once we exercise those paths).
- First successful end-to-end pair confirmed in `active` status on both sides. Use the reverse-direction flow documented in Local dev setup (PDMS issues, CRM accepts) — no tunnel required for the handshake.

---

## Direction split (UX-level)

By product decision (locked 2026-06-01): **PDMS is the sole issuer, CRM is the sole acceptor.** The "New connection" button on the CRM Web + CRM Mobile Connections pages was removed, and the "Accept token" button on the PDMS Connections page was removed. The pairing flow is now:

1. PDMS admin opens **Connections → New connection → Generate token**.
2. PDMS hands the `mhi_…` token to the CRM admin out-of-band (DM, call, in-person).
3. CRM admin opens **Settings → Connections → Accept token**, pastes, **Accept and pair**.

This matches the network topology (PDMS is hosted, always publicly reachable; CRM-on-laptop in dev is not), avoids the tunnel requirement for the handshake, and keeps the UX opinionated so admins aren't given a button that produces dead tokens.

**Backend endpoints are unchanged.** CRM's `POST /api/connections` and PDMS's `accept-connection` Edge Function are still wired and functional — only the UI surfaces were removed. If a future product change re-enables both directions, restore the buttons + modals from git history (the change is purely additive to the UI; no service / store changes).

---

## TL;DR

Two organizations — one on the MobileCRM (`.NET 6` API + PostgreSQL on Supabase) and one on PDMS (Angular + Supabase Edge Functions) — can now pair with each other via a single **connection token** (GitHub-PAT-style: `mhi_<base64url>`) and exchange data over an HTTPS bridge authenticated by per-pairing API keys.

The user-facing UX is a one-input flow on each side:
- **Initiator** clicks New connection, optionally labels it, clicks **Generate token** → gets a long string starting with `mhi_…`.
- **Acceptor** clicks Accept token, pastes the string. The app decodes it server-side and shows a preview of which org + URL they're about to pair with. Click **Accept and pair** to commit.

The token itself is self-contained: the source system, source org id + name, callback URL, verification secret, and expiry are all base64url-encoded inside. No URL paste, no system-name dropdown — just one token.

The architecture treats both projects symmetrically:

- Each side stores its own `OrganizationConnection` row pointing at the remote.
- Each side issues an **inbound key** (the secret the remote uses when calling us) and stores only its SHA-256 hash + last 4 chars.
- Each side stores the **outbound key** (the secret the remote issued for us to call them) **encrypted at rest** — ASP.NET Core DataProtection on CRM, AES-GCM with a derived key on PDMS.
- All cross-project HTTP calls use `X-Connection-Key`. Server-to-server confirm is authenticated by the one-time verification code (the key exchange is *what confirm sets up*, so we can't rely on a key yet).
- The verification code lives 15 minutes, is stored hashed only, and is burned on confirm or expiry.

---

## Lifecycle

### 1. Create (initiator side)

User on side A picks **New connection**, optionally labels it. The server:

1. Pulls its own public URL from config (`MOBILECRM_PUBLIC_URL` / `PDMS_PUBLIC_FUNCTIONS_URL`). Throws a clear error if unset — no silent fallback for production paths.
2. Generates a 12-char hex verification code (`crypto.getRandomValues` / `RandomNumberGenerator.Fill`).
3. Inserts a `pending_outbound` row with `verification_code_hash = SHA256(code)`, `verification_code_expires_at = now + 15 min`, and `remote_system + remote_functions_url` left blank (we don't know who'll redeem the token until confirm runs).
4. Builds a token payload `{ v:1, sys, org, name, url, code, exp }`, JSON-encodes it, then `mhi_<base64url(json)>`.
5. Returns the **plaintext token** once. The UI shows it in a copy-able box with an in-modal countdown.

### 2. Accept (acceptor side)

User on side B picks **Accept token**, pastes the `mhi_…` string. The frontend debounces a call to the local decode endpoint (`POST /api/connections/decode-token` on CRM, `decode-connection-token` Edge Function on PDMS) and shows a preview card: `<system>` · `<org name>` · `<callback URL>` · expiry timestamp. Once the user confirms, the server:

1. Decodes the token, validates version + expiry + https URL.
2. Generates `keyForRemote` (the API key the originator will use to call us when we activate). Stores `inbound_key_hash = SHA256(keyForRemote)`, `inbound_key_last_four = last 4 of keyForRemote` on a new `pending_inbound` row.
3. Calls `POST {token.url}/confirm` (CRM) or `POST {token.url}/confirm-connection` (PDMS) with body `{ verificationCode: token.code, remoteSystem, remoteOrgId, remoteName, remoteFunctionsUrl, outboundKey: keyForRemote }`.
4. Awaits the remote's response.

### 3. Confirm (originator side, server-to-server)

The originator's confirm endpoint:

1. Hashes the presented code and looks up a `pending_outbound` row by hash.
2. Validates the row isn't expired (otherwise flips to `expired` and 410s).
3. Generates `keyForRemote` — the secret the acceptor should use when calling us.
4. Stores: `outbound_key_ciphertext = Protect(body.outboundKey)`, `inbound_key_hash = SHA256(body.outboundKey)`, `inbound_key_last_four`, `remote_org_id`, `remote_functions_url`, `status = active`, `activated_at = now`, burns the verification code.
5. Returns `{ localOrgId, localName, outboundKey: keyForRemote, activatedAtUtc }`.

### 4. Accept completes

Back on the acceptor:

1. Stores `outbound_key_ciphertext = Protect(response.outboundKey)`, `remote_org_id = response.localOrgId`, `status = active`, `activated_at = now`.
2. Returns the active connection row to the UI.

Both sides are now active: each holds the other's outbound key (encrypted) and the hash of its own inbound key.

### 5. Send (data sync)

Either side can call:

- `POST {remote}/ingest` (PDMS) or `POST {remote}/api/connections/ingest` (CRM)
- `X-Connection-Key: <plaintext outbound key from local row>`
- Body: arbitrary JSON; convention: include a `kind` field for the audit log.

The receiver hashes the header, looks up the active connection by `inbound_key_hash`, does a constant-time compare, applies the lockout policy (5 failed attempts → 15-minute lock), then dispatches to the ingest handler.

### 6. Revoke

Either side can revoke. The local side:

1. Best-effort calls the remote's revoke endpoint with the outbound key (so the remote can flip its own row).
2. Sets `status = revoked`, `revoked_at = now`, and burns the local secrets (`outbound_key_ciphertext`, `inbound_key_hash`, verification code/expiry).
3. Returns the revoked row.

The inbound revoke path on the other side flips status without trying to call back (the revoking side is already in flight).

### 7. Retention / auto-cleanup

Dead rows (status `revoked` or `expired` — the latter covers both explicit expiry of a 15-minute verification code AND failed pairings, since `accept-connection` flips the row to `expired` when the remote confirm round-trip fails) are deleted after **7 days** of no movement. `ConnectionEvent` / `connection_events` rows cascade-delete via the FK.

Enforcement is symmetric on both sides:

- **CRM**: `MobileCRM.Services.Connections.ConnectionCleanupService` — `IHostedService` registered in `Program.cs`. Runs every 24 hours; configurable via `appsettings.json`:
  ```jsonc
  "ConnectionCleanup": {
    "Enabled": true,        // master kill-switch
    "IntervalHours": 24,    // how often to scan
    "RetentionDays": 7      // age threshold (status revoked/expired AND updated_at < now - this)
  }
  ```
- **PDMS**: `public.cleanup_dead_organization_connections(retention_days int default 7)` function plus a daily `pg_cron` schedule at 03:17 UTC (jobname `cleanup-dead-organization-connections`). Defined in `supabase/migrations/0016_pdms_connections_cleanup.sql`. Re-running the migration replaces the schedule rather than duplicating it (pg_cron's `cron.schedule(jobname, ...)` upserts on jobname).

`pending_outbound` / `pending_inbound` rows are deliberately spared — they may still pair, and a stale one gets reaped automatically as soon as the 15-minute verification code TTL flips it to `expired`.

### 8. Rotate (inbound key)

Local admin rotates **only the inbound key** (the one the remote uses to call us):

1. Generate `newInboundKey`.
2. Call remote's rotate endpoint with current `outbound_key` (proof we're authorized) + body `{ newOutboundKey: newInboundKey }`.
3. On success, replace `inbound_key_hash` + `inbound_key_last_four` locally. The plaintext is returned to the UI **once** so the admin can re-share with remote ops if needed.

Outbound rotation is **remote-initiated**: the other side runs the inbound flow, and we receive the new key on our rotate endpoint (which encrypts and stores it as the new `outbound_key_ciphertext`).

---

## Data model

### Shared shape

```text
id                            primary key
organization_id               local org FK
remote_system                 'PDMS' (CRM side) | 'CRM' (PDMS side)
remote_org_id                 string (CRM int as text, PDMS uuid as text)
remote_name                   string (display)
remote_functions_url          string (https only)
status                        pending_outbound | pending_inbound | active | revoked | expired
direction                     outbound | inbound
verification_code_hash        sha256 hex (nulled on activation)
verification_code_expires_at  timestamptz (nulled on activation)
outbound_key_ciphertext       encrypted-at-rest (DataProtection on CRM, AES-GCM on PDMS)
inbound_key_hash              sha256 hex
inbound_key_last_four         display-only
failed_attempts               int (incremented on bad inbound key)
last_failed_attempt_at        timestamptz
locked_until                  timestamptz (set when threshold tripped)
activated_at, revoked_at, created_by, created_at, updated_at
```

Unique index on `(organization_id, remote_system, remote_org_id, direction)` filtered to non-revoked rows — so the same pairing can't exist twice while active, but a fresh pairing can replace a revoked one.

### CRM (PostgreSQL via EF Core)

- `Models/OrganizationConnection.cs` — `int` PK, FK to `Organizations`.
- `Models/ConnectionEvent.cs` — `long` PK, FK to `OrganizationConnections`.
- Migration `20260529062109_AddOrganizationConnections` — applied automatically by `db.Database.Migrate()` in `Program.cs` on startup.

### PDMS (Supabase Postgres)

- `supabase/migrations/0015_pdms_organization_connections.sql` — `uuid` PK, FK to `public.organizations`. RLS deny-all; service-role-only access through Edge Functions.
- `public.connection_events` — `bigserial` PK, FK to `organization_connections`.

---

## Endpoints

### CRM (`/api/connections/...`)

| Method | Path                                | Auth              | Notes                                                  |
|--------|-------------------------------------|-------------------|--------------------------------------------------------|
| GET    | `/api/connections`                  | JWT + admin       | List rows for caller's org                             |
| POST   | `/api/connections`                  | JWT + admin       | Create + return verification code (shown once)         |
| POST   | `/api/connections/accept`           | JWT + admin       | Accept a code, call remote `/confirm-connection`       |
| POST   | `/api/connections/{id}/revoke`      | JWT + admin       | Local-initiated revoke, best-effort notifies remote    |
| POST   | `/api/connections/{id}/rotate`      | JWT + admin       | Inbound-side rotation; outbound rotation is remote-initiated |
| GET    | `/api/connections/{id}/events`      | JWT + admin       | Audit log for one connection                           |
| POST   | `/api/connections/confirm`          | Verification code | Server-to-server entry from PDMS                       |
| POST   | `/api/connections/revoke-remote`    | `X-Connection-Key`| Inbound revoke notification                            |
| POST   | `/api/connections/rotate-remote`    | `X-Connection-Key`| Inbound outbound-key rotation                          |
| POST   | `/api/connections/ingest`           | `X-Connection-Key`| Inbound data push from PDMS                            |

Lockout: 5 failed connection-key attempts → 15-minute lock (returns 423 with `lockedUntil`).

### PDMS (Edge Functions, all `POST`)

| Function                | Auth                                  | Notes                                                |
|-------------------------|---------------------------------------|------------------------------------------------------|
| `list-connections`      | `X-Pdms-Auth` + `X-Pdms-Org` (Owner)  | List rows for caller's org                           |
| `create-connection`     | same                                  | Create + return verification code (shown once)       |
| `accept-connection`     | same                                  | Accept a code, call remote `/api/connections/confirm`|
| `revoke-connection`     | same **OR** `X-Connection-Key`        | Two-mode: local-initiated or inbound notification    |
| `rotate-keys`           | same **OR** `X-Connection-Key`        | Two-mode: inbound rotation or inbound `newOutboundKey` push |
| `confirm-connection`    | verification code (in body)           | Server-to-server entry from CRM                      |
| `ingest`                | `X-Connection-Key`                    | Inbound data push from CRM                           |
| `list-connection-events`| `X-Pdms-Auth` + `X-Pdms-Org` (Owner)  | Audit log for one connection                         |

Same lockout policy as CRM, implemented in `_shared/conn_auth.ts`.

---

## Frontend

### CRM Web (`CRMMHIWEB/crmmhiweb`)

- `src/types/connection.types.ts` — TypeScript shape.
- `src/services/connectionsService.ts` — axios client for the 6 endpoints + events.
- `src/store/useConnectionsStore.ts` — zustand store; refetch-on-mutate.
- `src/pages/Connections/Connections.tsx` — full CRUD UI: list, create modal, accept modal, secret-reveal modal (verification code + new inbound key), expiry countdown chip, revoke confirm, rotate, events viewer. Accepts an `embedded` prop so the Settings panel can mount the same component without the page-level header.
- `src/pages/Settings/Settings.tsx` — new `'connections'` section (gated by `CONNECTION_ADMIN_ROLES = {Admin, CoAdmin}`) renders `<ConnectionsPanel embedded />`. Supervisor is intentionally excluded — matches the `RequireConnectionAdmin` server filter.
- `src/router/routes.ts` — `ROUTES.CONNECTIONS = '/connections'` kept as a deep-link alias.
- `src/router/index.tsx` — protected route under `AppLayout` retained.
- `src/store/resetOrgStores.ts` — added the new store so it clears on org switch.

The standalone sidebar link was removed — admins reach Connections via Settings → Connections. The `/connections` route stays around so existing deep links / bookmarks keep working.

`tsc -b --noEmit` is clean.

### CRM Mobile (`MHIMOBILECRM`)

- `src/models/connection.ts` — TypeScript shape.
- `src/services/connections-api.ts` — fetch client.
- `src/stores/use-connections-store.ts` — zustand store.
- `src/features/connections/components/connections-screen.tsx` — list + create/accept/revoke/rotate modals + events. The screen's own `canEdit` already restricts mutating actions to `Admin` / `CoAdmin` (no Supervisor). Verification-code countdown ticks every second. Inbound-key plaintext is shown in an `Alert` (no `expo-clipboard` dep added — the text is selectable; the "Show" button surfaces it via `Alert` so devices without text-selection can still grab it).
- `app/settings/connections.tsx` — primary entry point for Connections, under Settings.
- `app/connections.tsx` — kept as a deep-link alias to the same screen.
- `app/settings/workspace.tsx` — "INTEGRATIONS → Connections" row is gated on `isConnectionAdmin` (Admin/CoAdmin only — Supervisor sees Workspace but not the Integrations section). Pushes `/settings/connections`.
- `src/stores/reset-org-stores.ts` — added the new store so it clears on org switch.

The three pre-existing TS errors in `app/(tabs)/settings.tsx`, `src/components/layout/side-menu.tsx`, and `src/features/people/components/person-form.tsx` are unrelated and were already present on `main`.

### PDMS Angular (`PDMS/src/app`)

- `src/app/connections/connection.types.ts` — TypeScript shape.
- `src/app/connections/connections.service.ts` — Edge-Function client + `connections` signal.
- `src/app/pages/connections/connections.component.ts` — standalone component with inline template + styles (matches the rest of the PDMS pages). Uses the existing CSS variables (`--ink`, `--surface`, `--primary`, `--border`, etc.) so it inherits dark theme automatically.
- `src/app/app.routes.ts` — new `/connections` route under the `AppShell` parent (so it's behind `profileGuard + orgGuard`).
- `src/app/layout/app-shell/app-shell.component.ts` — new "Connections" entry under the System group, using the new `link` icon.
- `src/app/shared/icon.component.ts` — added the `link` icon SVG.

`tsc --noEmit -p tsconfig.app.json` is clean.

---

## Security model

- **Outbound keys** encrypted at rest:
  - CRM: ASP.NET Core `IDataProtectionProvider` with purpose `MobileCRM.OrganizationConnection.OutboundKey.v1`. Keys persist under the default key ring (machine-keyed on Windows; recommend mounting a key ring to durable storage in containerised deployments).
  - PDMS: AES-GCM with a 256-bit key derived (SHA-256) from `PDMS_CONNECTION_SECRET`. IV is random 12 bytes, prepended to ciphertext, the lot is base64-url encoded.
- **Inbound keys**: hash-only — never reversible. Constant-time compare on every inbound call.
- **Verification codes**: hash-only at rest, 15-minute TTL, single-use (the row's hash is nulled on confirm).
- **Lockout**: 5 failed inbound key attempts → 15-minute lock per connection. Resets on first successful call.
- **Transport**: HTTPS enforced. Both `accept` and `create` reject `remoteFunctionsUrl` that doesn't start with `https://`.
- **Authorization**: All admin endpoints require `[Authorize]` + `[RequireOrganization]` + `[RequireConnectionAdmin]` on CRM. `RequireConnectionAdmin` is *tighter* than `RequireAdmin` — it allows only `Admin` and `CoAdmin` (Supervisor is excluded, because a leaked or mis-rotated key on the cross-project bridge has blast radius outside this CRM instance). On PDMS, `authenticateAdminRequest` (Owner / Admin) gates the lifecycle functions. Inbound server-to-server endpoints use `X-Connection-Key`.
- **No service-role exposure**: PDMS Edge Functions use the service role under the hood; the frontend never sees it.
- **No direct DB-to-DB**: all cross-project traffic is HTTP; the two Supabase projects don't know about each other at the database layer.

---

## Deployment checklist

### CRM (`.NET 6` API)

1. Run the app — the migration `20260529062109_AddOrganizationConnections` applies automatically via `db.Database.Migrate()` on startup.
2. **Set `MOBILECRM_PUBLIC_URL`** env var to the production hostname (e.g. `https://crm.example.com`). The accept flow embeds `{public}/api/connections` in the body when calling PDMS so PDMS can call us back. Without this, the URL defaults to `https://localhost` and the pairing will fail outside of dev tunneling.
3. Ensure ASP.NET Core DataProtection keys persist across restarts in production (mount a key directory or use Azure Key Vault / Redis / blob storage providers).
4. Optional: route `/api/connections/ingest` through a WAF / rate-limit ingress.

### PDMS (Supabase Edge Functions)

1. Apply migrations: `supabase db push` (or apply surgically via `supabase db query --linked --file ...` if the ledger has drifted — see Gotchas § 6). Required files: `0015_pdms_organization_connections.sql` (tables) and `0016_pdms_connections_cleanup.sql` (cleanup function + daily pg_cron job at 03:17 UTC). The latter requires `pg_cron` to be enabled — `create extension if not exists pg_cron` (no admin password required on Supabase managed projects).
2. Set Edge Function secrets:
   - `PDMS_CONNECTION_SECRET` — a 32+ byte high-entropy value (e.g. `openssl rand -base64 48`). Used to derive the AES-GCM key for outbound-key encryption at rest. **Required** — without it `accept-connection` / `confirm-connection` / `rotate-keys` throw at startup and return no-CORS 500s.
   - `PDMS_PUBLIC_FUNCTIONS_URL` — `https://<ref>.supabase.co/functions/v1`. Used as the callback URL when accepting CRM codes. Defaults to the project's own Functions URL if unset (works for the canonical case, fine to leave unset).
3. Deploy the functions. **Done 2026-06-01 on `fhovwwwsxsgeeabfsyxs`** — all nine functions are at v1 ACTIVE. To redeploy after a code change:
   ```powershell
   cd C:\Users\Ken\Documents\MyvanHoldingsIncAPI\PDMS
   supabase functions deploy list-connections decode-connection-token create-connection accept-connection confirm-connection revoke-connection rotate-keys list-connection-events ingest --project-ref fhovwwwsxsgeeabfsyxs
   ```
4. Sanity-check: `supabase secrets list --project-ref fhovwwwsxsgeeabfsyxs` should show `PDMS_CONNECTION_SECRET`. As of 2026-06-01 it does **not** — set it before the next pairing attempt.

### First pairing

1. Both admins sign in. Open **Settings → Connections** on either system (admin / co-admin only — for CRM that's `RequireConnectionAdmin`; for PDMS that's Owner or Admin).
2. Side A clicks **New connection**, optionally labels it, clicks **Generate token**.
3. Side A copies the `mhi_…` token and sends it to side B over a trusted channel (call, in-person, or separate messenger — **not** the connection itself, it doesn't exist yet).
4. Side B clicks **Accept token**, pastes the token. The app decodes it server-side and shows a preview ("You'll be connecting to PDMS · Production · https://...supabase.co/functions/v1"). Side B confirms by clicking **Accept and pair**.
5. Both sides should land in `active` status. Verify the audit log on each side (**Connections → Activity** clock icon) — you should see `create` + `confirm` events.

If anything goes wrong (token expired, wrong system, network error), the Accept dialog surfaces the specific error inline — no need to dig through logs.

---

## Local dev setup (laptop ↔ Supabase cloud)

Pairing locally is awkward because PDMS Edge Functions run in Supabase's cloud and **cannot reach `localhost:7298`** on your laptop. Two valid paths — **prefer Option A unless you specifically need bidirectional ops in dev**.

### Option A — Default direction (no install, no tunnel)

This is the **only direction the UI now exposes** (see Direction split above). PDMS issues, CRM accepts.

1. **PDMS** (`http://localhost:4200/connections`) → **New connection** → label → **Generate token**.
2. Copy the `mhi_…` (preview should say `sys=PDMS`).
3. **CRM Web** → **Settings → Connections** → **Accept token** → paste → **Accept and pair**.

The token's `url` field embeds PDMS's public Supabase URL (`https://fhovwwwsxsgeeabfsyxs.supabase.co/functions/v1`), which CRM (on your laptop) reaches via plain outbound HTTPS during the `/confirm-connection` round-trip. Both rows flip to `active`. No tunnel required.

**What you lose:** PDMS-initiated operations against CRM still need CRM to be publicly reachable — that's revoke pushed from PDMS, key rotation initiated on PDMS, and any ingest data PDMS pushes at CRM. For local dev where you only test the pairing handshake and CRM-side operations, that's fine. Switch to Option B once you actually need to exercise those PDMS→CRM paths.

### Option B — Tunnel CRM (only needed for PDMS-initiated ops back into CRM)

### One-time setup

1. **Set the dev `MOBILECRM_PUBLIC_URL`.** Already wired into `MobileCRM/Properties/launchSettings.json` for both the `MobileCRM` and `IIS Express` profiles, defaulting to `https://localhost:7298`. This satisfies the strict guard in `ConnectionService.ResolveLocalConnectionsBaseUrl(strict: true)` so token *generation* succeeds. But any token generated with this value embeds an unreachable URL, so the *acceptor* (PDMS in the cloud) will get a 502 `remote_confirm_failed` when it tries to call back.

2. **Set `PDMS_CONNECTION_SECRET` on the PDMS Supabase project** (one-time, durable):
   ```powershell
   # Generate a 48-byte CSPRNG base64 secret
   $bytes = New-Object byte[] 48
   [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
   $secret = [Convert]::ToBase64String($bytes)

   # Push to PDMS Edge Functions
   cd C:\Users\Ken\Documents\MyvanHoldingsIncAPI\PDMS
   supabase secrets set --project-ref fhovwwwsxsgeeabfsyxs PDMS_CONNECTION_SECRET="$secret"
   ```
   **Store the value somewhere durable** — losing it makes existing pairings unrecoverable (AES-GCM-wrapped outbound keys can't be decrypted without the original secret).

### Each dev session

1. Start a public HTTPS tunnel pointing at the CRM's local port:
   ```powershell
   # Pick one
   cloudflared tunnel --url https://localhost:7298
   ngrok http https://localhost:7298
   devtunnel host -p 7298 --allow-anonymous --protocol https
   ```
2. Copy the resulting `https://<random>.trycloudflare.com` (or equivalent) and either:
   - Edit `MOBILECRM_PUBLIC_URL` in `launchSettings.json` to the tunnel URL and restart the API, **or**
   - Set the env var inline for the run: `$env:MOBILECRM_PUBLIC_URL = "<tunnel>"` before `dotnet run`.
3. **Generate a fresh CRM token** from the Connections panel — tokens minted before the env-var change have the old URL baked in and are dead.
4. Paste into PDMS Accept dialog. Both rows should land in `active`.

PDMS → CRM direction works the same in reverse for prod, but for local dev (where PDMS is hosted, not on your laptop) you don't need a tunnel on the PDMS side — its functions are already publicly reachable at `https://fhovwwwsxsgeeabfsyxs.supabase.co/functions/v1`.

---

## Gotchas / lessons from the first deploy attempt (2026-06-01)

These bit during the first end-to-end attempt and are worth knowing before the next deploy:

1. **Edge Function deploys are explicit, per-function.** Pushing new function source to `supabase/functions/<name>/` only changes your local copy. Until you run `supabase functions deploy <name>` (or `... --no-verify-jwt` if applicable), the remote project returns 404 for that slug. A 404 from the Supabase gateway has **no CORS headers**, which the browser surfaces as `Response to preflight request doesn't pass access control check: It does not have HTTP ok status` — a misleading error that looks like a CORS config bug. Always verify with `supabase functions list --project-ref <ref>` before debugging CORS.

2. **Missing env vars used to produce no-CORS 500s.** `accept-connection/index.ts` (and any function that called `requireConnectionSecret(env)` / `loadEnv()` outside a try/catch) let the throw escape `Deno.serve`. The runtime then returned a default 500 **without** invoking `jsonResponse(...)`, so no CORS headers. Browsers surfaced this as `No 'Access-Control-Allow-Origin' header is present on the requested resource` / "Failed to fetch" even though the function code was fine — the real cause was a missing secret. **Fixed 2026-06-01 (v2 deploy)** by adding `safeLoad(...)` in `_shared/env.ts` and wrapping every `loadEnv()` / `require*(env)` call in all nine connection functions. Missing env now returns `{ error: "config_error", message: "Missing env: PDMS_CONNECTION_SECRET" }` with CORS headers so the browser console shows the real cause.

3. **`localhost` callbacks don't work cross-network.** The token embeds `{public_url}/api/connections` (CRM) or `{public_url}/functions/v1` (PDMS) as the callback URL. For local dev where CRM is on your laptop, this must be a public tunnel (see Local dev setup above). The strict-mode guard at `ConnectionService.ResolveLocalConnectionsBaseUrl(strict: true)` enforces that *some* value is set, but doesn't and can't check reachability.

4. **Token URLs are baked in at create time.** Once a token is generated, its `url` field is fixed. Changing `MOBILECRM_PUBLIC_URL` mid-session requires generating a fresh token; old tokens still point at the old URL. The verification code's 15-minute TTL limits the blast radius.

5. **Auto-mode classifier blocks production secret writes / function deploys.** Both `supabase functions deploy ...` and `supabase secrets set ...` are flagged as production changes that need explicit user approval. Either run them yourself or add Bash permission rules (`/permissions` → `Bash(supabase functions deploy:*)`, `Bash(supabase secrets set:*)`) to pre-approve.

6. **Migration ledger drift on PDMS remote.** As of 2026-06-01 the remote `supabase_migrations.schema_migrations` ledger has 0001-0006 from local + timestamp-named entries (`20260521*`, `20260528*`) for what local tracks as 0007-0014 — applied historically through the Studio SQL editor / direct `db push` without keeping the numeric naming. Running `supabase db push --linked` blindly would try to re-apply 0007-0014 (every numbered local migration absent from remote) and fail on existing tables. **Migration 0015 was applied surgically via `supabase db query --linked --file supabase/migrations/0015_pdms_organization_connections.sql`** so it doesn't enter the ledger but does create the tables. The migration is fully idempotent (`create table if not exists`, `drop trigger if exists` + `create trigger`, etc.) so re-running is safe.

   **Cleanup path (recommended before the next migration):** run `supabase migration repair --status applied --linked 0007 0008 0009 0010 0011 0012 0013 0014 0015` to backfill the ledger so 0015 is tracked as applied and future `db push` works cleanly. Don't do this without first confirming each numbered migration's schema is equivalent to the corresponding 20260521* timestamp entry — easiest to skim by reading the local `.sql` files and the dashboard's migration log side-by-side.

7. **PostgREST schema cache.** Tables created via direct `db query` (or any out-of-band DDL) are invisible to the REST/Functions layer until PostgREST reloads its schema cache. Error in browser console: `Could not find the table 'public.<name>' in the schema cache`. Force a reload with `supabase db query --linked "notify pgrst, 'reload schema'"` — takes effect within seconds, no function redeploy needed.

8. **Supabase gateway `verify_jwt` blocks cross-project server-to-server.** By default, every Edge Function has `verify_jwt = true` — the platform gateway requires a valid `Authorization: Bearer <anon-key>` header on every call (including server-to-server inbound from another organization's backend) and returns `401 Missing authorization header` before the function code runs. CRM has no reason to know PDMS's anon key, and shipping it would defeat the per-pairing key model. **Fix:** opt the four inbound-from-CRM functions out of platform JWT verification in `supabase/config.toml`:
   ```toml
   [functions.confirm-connection]
   verify_jwt = false
   [functions.revoke-connection]
   verify_jwt = false
   [functions.rotate-keys]
   verify_jwt = false
   [functions.ingest]
   verify_jwt = false
   ```
   Redeploy those four. Authentication is still enforced — `confirm-connection` validates the verification code in the body; the others check `X-Connection-Key`. `revoke-connection` and `rotate-keys` keep their admin-side `X-Pdms-Auth` path because that check happens inside the function regardless of the gateway setting. Smoke-test with `Invoke-WebRequest` POSTing `{}` (no headers) — you should now see `400 missing_verification_code` (function-level), not `401 Missing authorization` (gateway-level).

---

## Open follow-ups

- [x] **Concrete sync feature.** ✅ Shipped 2026-06-02 — PDMS realty inventory in the CRM deal form. The dispatcher map landed on `kind`: today only `inventory.snapshot` is wired, but the pattern is in place. Also added the pull-direction counterpart (`dump-inventory`) so the bridge isn't push-only. Full design + endpoints + UI surfaces in [INVENTORY_SYNC_HANDOFF.md](./INVENTORY_SYNC_HANDOFF.md).
- [ ] **Outbound rate-limit.** The named HttpClient on CRM (`"Connections"`) has a 15s timeout but no rate limiter. If a runaway sync feature starts hammering ingest, add `Polly` retry/circuit-breaker policies via `AddHttpClient(...).AddPolicyHandler(...)`.
- [ ] **Pgsodium / Vault upgrade for PDMS.** `outbound_key_ciphertext` on PDMS is encrypted by the function code, not by the database. For defence-in-depth, migrate to `pgsodium.crypto_secretbox` or Supabase Vault once it's available on the plan. The Edge Function code already centralises encryption in `_shared/connections.ts`, so the swap is one-file.
- [ ] **Audit retention for ACTIVE rows.** `ConnectionEvents` / `connection_events` on still-active connections grow forever. Shipping the 7-day cleanup of dead rows (Lifecycle § 7) prunes events on dropped pairings via FK cascade, but a long-lived active pair will accumulate audit history indefinitely. Add a 90-day per-connection trim once volume is non-trivial — easiest as a second `pg_cron` job on PDMS + an extra `DELETE FROM ConnectionEvents` pass in `ConnectionCleanupService` on CRM.
- [ ] **UI: bulk revoke / re-pair.** No "re-pair" flow today; admins revoke + create a fresh row. Cheap to add: a "regenerate code" action on a `pending_outbound` row that bumps the expiry instead of recreating.
- [ ] **Telemetry.** No metrics. Track `ingest` throughput + `auth_failed` / `connection_locked` counters in whatever observability stack is wired up.
- [ ] **Key ring durability (CRM).** `AddDataProtection()` without persistent storage means a fresh deployment can't decrypt previously-stored outbound keys. Wire `PersistKeysToFileSystem(...)` or `PersistKeysToAzureBlobStorage(...)` once the deploy target is known.
