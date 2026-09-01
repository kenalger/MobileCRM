# CRM → Movere (ACS) cross-project connection

**Status:** BUILT 2026-06-17 (code complete across CRM API + web + mobile + Movere app; all typecheck/build clean). **Not yet deployed** — see "Deploy / go-live steps" at the very bottom. Models the proven CRM↔PDMS connection bridge, adapted to Movere's Next.js stack.

**What shipped (symmetric bridge + full dispatch vertical):**
- **CRM** — was already bridge-ready (`RemoteSystems.Movere`, `PathFor` MOVERE routes, `AcceptAsync`/`ConfirmAsync` accept MOVERE tokens, `SendDispatchAsync`, `GetActiveMovereConnectionAsync`, `POST /api/opportunities/{id}/convert-to-dispatch` gated `[RequireManufacturingOrg]` = OrganizationType MANUFACTURING). Added: the **[Convert to Dispatch]** button + "Dispatched ✓" chip on the deal-detail screens in web (`crmmhiweb` `OpportunityDetailModal.tsx`) and mobile (`MHIMOBILECRM` `opportunity-detail-screen.tsx`), gated on `status==='Won' && organizationType==='MANUFACTURING' && !convertedToDispatchAtUtc`.
- **Movere** (`Movere/movere`) — migration `0003_connections.sql` (organization_connections, connection_events, dispatch_clients, dispatches, dispatch_items; RLS deny-all). Libs: `connection-crypto.ts` (AES-256-GCM via `MOVERE_CONNECTION_ENC_KEY` + sha256 + key/code gen), `token-codec.ts` (byte-compatible `mhi_` port), `connection-key-auth.ts` (X-Connection-Key + 5-fail/15-min lockout), `crm-client.ts` (outbound to CRM confirm/revoke-remote/rotate-remote/ingest), `movere-db/connections.ts` (repo + dispatch helpers). Routes under `src/app/api/connections/` (confirm, revoke, rotate, ingest, receive-dispatch + admin create/accept/decode-token/list/[id] revoke+rotate+events/companies) and `src/app/api/dispatches/` (list, [id], [id]/status). UI: admin **Connections** page (`/connections`, create/accept-with-company-picker/list/revoke/rotate/events) and **dispatch console** (`/dispatch` list + `/dispatch/[id]` detail with Received→Scheduled→In Production→Delivered stepper), in the MOVERE design system; rbac + middleware matcher wired.

> Sections below are the original design playbook — still accurate as the architecture reference. The §3/§4/§5 "what to build" lists are now DONE.

## THE ACTUAL GOAL (keep it simple — mirror PDMS exactly)

This is the **deal → dispatch** analog of the PDMS **reservation → property-management** flow (`Skills/PDMSReservationHandoff.md`):

> **When an Opportunity (deal) is `Won`, show a `[Convert to Dispatch]` button. Clicking it pushes the deal to Movere, which creates a dispatch record. This feature is available only for `Manufacturing` organizations.**

That's it. The PDMS pattern was: reservation gets **Approved** → `[Send to PDMS]` button → `POST /api/reservations/{id}/push-to-pdms` (gated `[RequireRealtyOrg]`, idempotent) → posts a snapshot over the connection to PDMS. The Movere version is the same shape:

| PDMS (reservation) | Movere (dispatch) |
|---|---|
| Trigger: reservation `Status == "Approved"` | Trigger: opportunity `Status == "Won"` |
| Gate: `[RequireRealtyOrg]` (OrganizationType=REALTY) | Gate: `[RequireManufacturingOrg]` (OrganizationType=MANUFACTURING — see §9) |
| Button: `[Send to PDMS]` | Button: `[Convert to Dispatch]` |
| Endpoint: `POST /api/reservations/{id}/push-to-pdms` | Endpoint: `POST /api/opportunities/{id}/convert-to-dispatch` |
| Idempotency cols: `PushedToPdmsAtUtc`, `RemotePdmsReservationId` | Idempotency cols: `ConvertedToDispatchAtUtc`, `RemoteDispatchId` |
| Remote receiver: PDMS Edge Fn `receive-reservation` | Remote receiver: Movere Next route `/api/connections/receive-dispatch` (or `ingest`) |
| Transport: existing connection + `X-Connection-Key` | Same connection bridge + `X-Connection-Key` |

The connection/pairing bridge (§2–§8 below) is the **transport** this feature rides on — it must exist first (the CRM org must be paired to Movere), but the feature itself is just the push button + endpoint + snapshot, exactly like the reservation push. **Don't over-build a generic bidirectional sync — build the one-way "convert Won deal to dispatch" push.**

### The push feature (the real deliverable)

**CRM side — ✅ IMPLEMENTED 2026-06-17 (API). Build clean.**
- ✅ `Filters/RequireManufacturingOrgAttribute.cs` — copy of `RequireRealtyOrgAttribute`, gates on `OrganizationType == MANUFACTURING` (see §9).
- ✅ `Opportunity` got `ConvertedToDispatchAtUtc DateTime?` + `RemoteDispatchId Guid?` → migration `20260617021015_AddOpportunityDispatchTracking` (two nullable cols; auto-applies at startup).
- ✅ `OpportunityService.ConvertToDispatchAsync(orgId, userId, id, force)` — modeled on `ReservationService.PushToPdmsAsync`: `Won`-only gate, contact-required gate, idempotent short-circuit on `ConvertedToDispatchAtUtc`, `GetActiveMovereConnectionAsync`, builds the `deal.won` snapshot (`BuildDispatchSnapshot`), pushes, stores the remote dispatch id. (Injected `IConnectionRepository` / `IConnectionCrypto` / `IRemoteConnectionClient` / logger into `OpportunityService`.)
- ✅ `POST /api/opportunities/{id}/convert-to-dispatch?force=` on `OpportunitiesController`, gated `[RequireManufacturingOrg]` (class already `[Authorize][RequireOrganization]`). 404/400 mapping like the reservation push.
- ✅ `RemoteConnectionClient.SendDispatchAsync` + `RemoteDispatchPushResult` + `MOVERE` rows in `PathFor` (Next routes `api/connections/{confirm,revoke,rotate,ingest,receive-dispatch}`); `RemoteSystems.Movere` constant added.
- ✅ `IConnectionRepository.GetActiveMovereConnectionAsync` + impl.
- ✅ `convertedToDispatchAtUtc` / `remoteDispatchId` surfaced on `OpportunityResponse` (+ `MapToResponse`). New `ConvertToDispatchResponse` DTO.
- ⏳ **Web + mobile button** — NOT done. In the deal detail screen, when `status === "Won" && organizationType === "MANUFACTURING" && !convertedToDispatchAtUtc`, show `[Convert to Dispatch]` (POST the endpoint); once converted show a "Dispatched ✓" chip. (Web `CRMMHIWEB/crmmhiweb`, mobile `MHIMOBILECRM`.)

**Movere side — ⏳ NOT built (needed for the end-to-end round-trip):**
- A `receive-dispatch` Next API route (`/api/connections/receive-dispatch/route.ts`) authed by `X-Connection-Key`, which upserts a `dispatch` row (idempotent on the CRM deal id) into the Movere domain DB. Plus the dispatch table migration and a dispatch list/detail in the dispatch console.

**Define the snapshot** (what a "dispatch" needs from a Won deal): customer/contact, the won deal's items (manufacturing line items / products + quantities), amounts, owner/agent, dates. Mirror `BuildReservationSnapshot`'s envelope shape (`kind: "deal.won"`, `schemaVersion`, `source: {crmOrgId, crmOpportunityId}`, payload).

---

**Underlying connection bridge** (transport layer — required, build/verify first):

stand up a secure, organization-scoped connection between the CRM (.NET API) and **Movere** so the two can pair and exchange data over HTTPS — exactly like the CRM↔PDMS pairing, but targeting Movere instead of PDMS.

> **Name note.** Movere was previously called **"ACSDispatch" / "ACS"** (see `Movere/CLAUDE.md`). That's why this skill is `connectiontoacs.md`. "ACS" and "Movere" are the same product. Throughout this doc the remote system is **Movere**.

> **First, read these (do not skip):**
> - `Skills/crossplatform.md` — the original cross-project connection design brief (verification-code pairing + connection keys). The architecture rules there are binding.
> - `Skills/PDMSReservationHandoff.md` — the most recent worked example of pushing CRM data over the bridge to a remote, including the **deploy gotchas** ("code complete ≠ shipped").
> - The CRM connection code (this repo) — listed in §2.
> - `Movere/CLAUDE.md` + `Movere/HANDOFF.md` — Movere's stack, the two-database split, and the "service-role-only via Next API routes" convention.

---

## 1. The single most important difference: Movere is NOT PDMS

The CRM-side connection machinery is **system-agnostic by design** — it was built to "plug in future systems" (see `OrganizationConnection.RemoteSystem` and `RemoteConnectionClient.PathFor`). The CRM barely changes. What changes is **the remote side**, and Movere's remote side is architecturally different from PDMS's:

| Concern | PDMS (existing) | Movere (this skill) |
|---|---|---|
| Frontend | Angular | **Next.js 15 App Router + React 19** |
| Server-side compute | **Supabase Edge Functions** (Deno) at `https://<ref>.supabase.co/functions/v1/<slug>` | **Next.js API route handlers** at `https://<movere-host>/api/...` |
| Inbound endpoints | `confirm-connection`, `revoke-connection`, `rotate-keys`, `ingest`, `dump-inventory`, `receive-reservation` (each a deployed Edge Function) | New route handlers under `movere/src/app/api/connections/...` |
| DB access | Edge Function uses service role directly | Next route handler uses the **service-role key** (`MOVERE_SUPABASE_SERVICE_ROLE_KEY`) via `src/lib/movere-db/client.ts` |
| Connection-key auth | `authenticateConnectionRequest()` shared helper in `_shared/` | New shared helper in `movere/src/lib/movere-db/connections.ts` + `src/lib/api-auth.ts` style guard |
| Org concept | `organizations` (uuid) | **`companies`** (uuid) — Movere's tenant unit (see `0002_onboarding.sql`) |
| Deploy step | `supabase functions deploy <slug>` + apply migrations | `next build` / redeploy the Next app + `supabase db push` for the Movere domain DB migration |

**Consequence:** there are **no Edge Functions to deploy** on the Movere side. The PDMS "404 — function not deployed" gotcha (PDMSReservationHandoff §2026-06-05) does not apply. Instead the analogous trap is: **a Next.js API route that wasn't redeployed**, and a **Movere domain-DB migration that wasn't `db push`-ed**. Same lesson, different mechanics.

---

## 2. How the CRM connection bridge works today (the reusable part)

All of this is **already built and shipped** for PDMS. Read it as the template — almost none of it needs to change for Movere.

### 2.1 Files (CRM side)

| File | Role |
|---|---|
| `Models/OrganizationConnection.cs` | The pairing row. `OrganizationId` (local CRM org), `RemoteSystem`, `RemoteOrgId`, `RemoteName`, `RemoteFunctionsUrl`, `Status`, `Direction`, `VerificationCodeHash`, `OutboundKeyCiphertext`, `InboundKeyHash`, `InboundKeyLastFour`, lockout fields. |
| `Models/ConnectionEvent.cs` | Append-only audit log per connection. |
| `Controllers/ConnectionsController.cs` | Admin endpoints (`/api/connections` …) + anonymous server-to-server endpoints (`confirm`, `revoke-remote`, `rotate-remote`, `ingest`). |
| `Services/Connections/ConnectionService.cs` | Pairing state machine: `CreateAsync`, `AcceptAsync`, `ConfirmAsync`, `RevokeAsync`, `RotateKeysAsync`, `UpdateOutboundKeyAsync`, `IngestAsync`. |
| `Services/Connections/RemoteConnectionClient.cs` | Outbound HTTP client. `PathFor(remoteSystem, action)` maps an action to the remote URL path; sends `X-Connection-Key`. |
| `Services/Connections/ConnectionTokenCodec.cs` | `mhi_<base64url(json)>` pairing-token encode/decode. |
| `Services/Connections/ConnectionCrypto.cs` | 256-bit API keys, SHA-256 hashing, DataProtection encrypt/decrypt, constant-time compare. |
| `Filters/ConnectionKeyAuthAttribute.cs` | `[ConnectionKeyAuth]` — authenticates inbound calls by hashing `X-Connection-Key` and matching `InboundKeyHash`; lockout after 5 fails for 15 min. |
| `Filters/RequireConnectionAdminAttribute.cs` | Gates the admin endpoints. |
| `DTOs/Connections/ConnectionDtos.cs` | `RemoteSystems` whitelist, `ConnectionStatuses`, `ConnectionDirections`, request/response DTOs. |
| `Repositories/ConnectionRepository.cs` | Lookups by verification hash / inbound-key hash / org. |
| DI: `Program.cs` lines ~103-119 | All registered `AddScoped`; named `HttpClient` `"Connections"`. |

### 2.2 The pairing handshake (verification-code + key exchange)

Two rows exist, one per side. The initiator's row is `Direction = outbound`; the acceptor's is `inbound`. Either side can be CRM. Concretely for CRM→Movere, the **CRM creates** and **Movere accepts** (or vice-versa — the flow is symmetric):

```
ISSUER (e.g. CRM)                                ACCEPTOR (e.g. Movere)
─────────────────                                ──────────────────────
CreateAsync:
  • generate 12-hex verification code
  • store SHA256(code), status=pending_outbound
  • emit token  mhi_<base64url({                  paste token into Movere UI
        v:1, sys:"CRM", org, name,
        url:<MOBILECRM_PUBLIC_URL>/api/connections,
        code, exp })>
                                                 AcceptAsync(token):
                                                   • decode token (validates exp, https url)
                                                   • generate keyForRemote (K_O)  ← issuer will use this to call acceptor
                                                   • store SHA256(K_O) as inbound_key_hash, status=pending_inbound
                                                   • POST issuer  /confirm  {
                                                        verificationCode: code,
                                                        remoteSystem: "Movere",
                                                        remoteOrgId: <movere company id>,
                                                        remoteName, remoteFunctionsUrl: <movere base>,
                                                        outboundKey: K_O }
ConfirmAsync(body):  (anonymous, authed by code)
  • lookup row by SHA256(code); reject if expired
  • generate keyForRemote (K_A)  ← acceptor will use this to call issuer
  • store Protect(K_O) as OUR outbound_key   (issuer→acceptor calls send K_O)
  • store SHA256(K_A) as OUR inbound_key_hash (acceptor→issuer calls send K_A)
  • burn the verification code
  • status=active
  • return { localOrgId, localName, outboundKey: K_A, activatedAtUtc }
                                                   • store Protect(K_A) as outbound_key
                                                   • status=active
                                                 ✅ both sides active, bidirectional keys
```

Key facts to preserve:
- **Two keys cross the wire in opposite directions.** Each side stores the *other side's* key encrypted (its outbound) and the *hash* of the key it issued (its inbound). Never store an inbound key in plaintext.
- The **verification code is the bearer credential** for the one `/confirm` call, single-use, 15-min TTL, hashed at rest. Burned on confirm.
- After activation, every cross-call carries `X-Connection-Key: <that side's outbound key>`; the receiver hashes it and matches `InboundKeyHash`.
- The token wire format is `mhi_<base64url(JSON)>`, version 1. `ConnectionTokenCodec` already validates `https://`, expiry, and required fields.
- `MOBILECRM_PUBLIC_URL` **must be set** in CRM ops env or `CreateAsync` throws (it's embedded in the token so the remote can call back). Movere needs the equivalent public URL.

### 2.3 Outbound action routing (`RemoteConnectionClient.PathFor`)

```csharp
("PDMS", "confirm")             => "confirm-connection",
("PDMS", "revoke")              => "revoke-connection",
("PDMS", "rotate")              => "rotate-keys",
("PDMS", "ingest")              => "ingest",
("PDMS", "dump-inventory")      => "dump-inventory",
("PDMS", "receive-reservation") => "receive-reservation",
```
These are PDMS Edge Function slugs appended to `RemoteFunctionsUrl` (`https://<ref>.supabase.co/functions/v1`). For Movere the same actions map to **Next.js route paths** appended to Movere's base (`https://<movere-host>`):
```csharp
("MOVERE", "confirm")  => "api/connections/confirm",
("MOVERE", "revoke")   => "api/connections/revoke",
("MOVERE", "rotate")   => "api/connections/rotate",
("MOVERE", "ingest")   => "api/connections/ingest",
// + whatever domain push action Movere needs, e.g.:
("MOVERE", "<push-xyz>") => "api/connections/<push-xyz>",
```

---

## 3. CRM-side changes for Movere (small)

The bridge is already system-agnostic, so the CRM work is mostly whitelisting Movere and routing.

1. **`DTOs/Connections/ConnectionDtos.cs` → `RemoteSystems`** — add `Movere`:
   ```csharp
   public const string Pdms   = "PDMS";
   public const string Movere = "MOVERE";

   public static bool IsKnown(string? v) =>
       string.Equals(v, Pdms, StringComparison.OrdinalIgnoreCase) ||
       string.Equals(v, Movere, StringComparison.OrdinalIgnoreCase);

   public static string? Normalize(string? v) =>
       string.IsNullOrWhiteSpace(v) ? null
       : string.Equals(v, Pdms,   StringComparison.OrdinalIgnoreCase) ? Pdms
       : string.Equals(v, Movere, StringComparison.OrdinalIgnoreCase) ? Movere
       : null;
   ```
   This single change makes `AcceptAsync` / `ConfirmAsync` accept Movere tokens (today `AcceptAsync` even special-cases "another CRM instance" — Movere is fine because it isn't `sys=="CRM"`).

2. **`RemoteConnectionClient.PathFor`** — add the `MOVERE` rows from §2.3.

3. **Whatever domain data you push** — if CRM needs to push records to Movere (the eventual point of the connection), add a typed client method mirroring `SendReservationAsync` (a `PostSigned`-style call to the Movere `ingest`/`receive-*` route) and a CRM endpoint/service method that builds the snapshot. Until the domain payload is decided, the generic `IngestAsync` → `api/connections/ingest` path is enough to prove the pairing end-to-end.

4. **No new migration needed** on the CRM side for pairing itself — `OrganizationConnection.RemoteSystem` is already free-text (`MaxLength(32)`) and `RemoteOrgId` is text (Movere company ids are uuids — fits).

5. **Frontend (web + mobile)** — the existing Connections UI (create/accept/list/revoke/rotate, paste-token modal, decode-token preview) is remote-system-agnostic. Confirm it renders a Movere pairing without code changes; only labels/branding may need a tweak. Web lives at `CRMMHIWEB/crmmhiweb`, mobile at `MHIMOBILECRM` (see `Skills/route.md`).

---

## 4. Movere-side new work (the bulk of it)

Movere has **no connection scaffolding today** (`src/app/api/` has only `auth`, `movere`, `onboarding`; migrations stop at `0002`). Build the remote side following Movere's own conventions (HANDOFF.md): **SQL migration → RLS deny-all → service-role-only access through Next API routes → DB helpers in `src/lib/movere-db/`**.

### 4.1 Migration `0003_connections.sql` (Movere domain DB `lzbhunypyjfdjwgfyptq`)

Create `public.organization_connections` mirroring the CRM model, snake_case, uuid PKs, scoped to a Movere **company**:
```sql
create table public.organization_connections (
  id uuid primary key default gen_random_uuid(),
  company_id uuid not null references public.companies(id) on delete cascade,
  remote_system text not null default 'CRM',          -- the CRM is the remote, from Movere's POV
  remote_org_id text,                                  -- CRM org id (int, stringified)
  remote_name text,
  remote_functions_url text not null default '',       -- CRM callback base (…/api/connections)
  status text not null default 'pending_outbound',     -- pending_outbound|pending_inbound|active|revoked|expired
  direction text not null default 'inbound',           -- outbound|inbound
  verification_code_hash text,
  verification_code_expires_at_utc timestamptz,
  outbound_key_ciphertext text,                        -- key WE use to call CRM (encrypt at rest)
  inbound_key_hash text,                               -- SHA256 of key CRM uses to call US
  inbound_key_last_four text,
  failed_attempts int not null default 0,
  last_failed_attempt_at_utc timestamptz,
  locked_until_utc timestamptz,
  activated_at_utc timestamptz,
  revoked_at_utc timestamptz,
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);
create index on public.organization_connections(company_id, status);
create unique index on public.organization_connections(inbound_key_hash) where inbound_key_hash is not null;

create table public.connection_events (
  id bigint generated always as identity primary key,
  connection_id uuid not null references public.organization_connections(id) on delete cascade,
  direction text not null,
  event_type text not null,
  status_code int,
  message text,
  created_at timestamptz not null default now()
);
-- RLS: deny-all. Only the service role (Next API routes) touches these tables.
alter table public.organization_connections enable row level security;
alter table public.connection_events enable row level security;
```
Apply with `cd movere && supabase db push` (after `supabase link --project-ref lzbhunypyjfdjwgfyptq`).

**Secret-at-rest note:** the CRM uses ASP.NET DataProtection to encrypt the outbound key. Movere has no DataProtection equivalent. Use a Movere-side symmetric encryption (e.g. AES-GCM with a server-only `MOVERE_CONNECTION_ENC_KEY` env var) in the DB helper, or — acceptable for v1 given RLS-deny-all + service-role-only — store the outbound key with the same scrutiny as the existing service-role secrets. **Inbound keys must still be hashed (SHA-256), never reversible.** Match `crossplatform.md`: "Inbound keys must ALWAYS be hashed."

### 4.2 DB helper `src/lib/movere-db/connections.ts`

Port the CRM `ConnectionCrypto` + `ConnectionRepository` essentials (Web Crypto / Node `crypto`):
- `generateApiKey()` — 32 random bytes → base64url (256-bit).
- `generateVerificationCode()` — 6 bytes → 12 hex.
- `sha256Hex(value)`.
- `fixedTimeEquals(a, b)` — `crypto.timingSafeEqual`.
- `encryptOutbound` / `decryptOutbound` (see 4.1 note).
- repo fns: `getByVerificationHash`, `getByInboundKeyHash`, `getForCompany`, `addConnection`, `saveConnection`, `addEvent` — all via the service-role client (`src/lib/movere-db/client.ts`).
- token codec: port `ConnectionTokenCodec` (`mhi_<base64url(json)>`, version 1, same field names `v/sys/org/name/url/code/exp`). **Must be byte-compatible with the CRM codec** so tokens round-trip both directions.

### 4.3 Connection-key guard `src/lib/api-auth.ts` (extend) or new `requireConnectionKey()`

Port `ConnectionKeyAuthAttribute`: read `X-Connection-Key` header → `sha256Hex` → `getByInboundKeyHash` → reject 401 `invalid_connection_key` if no match; 423 `connection_locked` if locked; increment `failed_attempts` + lock after 5 for 15 min; on success clear counters and return `{ connectionId, companyId }`. This is the gate for every inbound CRM→Movere call.

### 4.4 Next API route handlers under `movere/src/app/api/connections/`

| Route | Auth | Mirrors CRM | Behavior |
|---|---|---|---|
| `POST /api/connections/confirm/route.ts` | verification code (in body) | `ConnectionsController.Confirm` → `ConfirmAsync` | Look up row by `sha256(verificationCode)`, reject if expired, generate `K_A`, store `Protect(body.outboundKey)` as our outbound + `sha256(K_A)` as our inbound, burn code, activate, return `{ localOrgId, localName, outboundKey: K_A, activatedAtUtc }`. **Enforce `https://` on `remoteFunctionsUrl`.** |
| `POST /api/connections/revoke/route.ts` | `X-Connection-Key` | `revoke-remote` | Flip our row to `revoked`, burn secrets, log event, return `{ ok:true }`. |
| `POST /api/connections/rotate/route.ts` | `X-Connection-Key` | `rotate-remote` | Body `{ newOutboundKey }` → re-encrypt + store as our outbound, log, `{ ok:true }`. |
| `POST /api/connections/ingest/route.ts` | `X-Connection-Key` | `ingest` | Parse `{ kind, ... }`, typed dispatch on `kind`, log event + size, return `{ ok:true }` even for unknown kinds (forward-compat). This is where CRM-pushed domain data lands. |
| `POST /api/connections/create/route.ts` | session (`requireAuth`) | admin `Create` | (If Movere should be able to *initiate* pairing.) Generate code + `mhi_` token for a Movere company. |
| `POST /api/connections/accept/route.ts` | session (`requireAuth`) | admin `Accept` → `AcceptAsync` | Decode pasted CRM token, generate `K_O`, create inbound row, POST CRM `/api/connections/confirm`, store returned outbound key, activate. |
| `GET /api/connections/route.ts` + `POST /{id}/revoke`, `/{id}/rotate`, `GET /{id}/events` | session (`requireAuth`) | admin list/revoke/rotate/events | Management surface. |

All session-gated routes use `requireAuth()` (`src/lib/api-auth.ts`) and scope by the caller's active **company**. All `X-Connection-Key`-gated routes use the §4.3 guard. Return 503 if `MOVERE_SUPABASE_*` env is unset (match Movere's existing convention).

### 4.5 Movere UI — Organization/Company Connections page

Add a dispatch-console (or settings) page: create connection (show token + copy), accept connection (paste CRM token → preview via a decode call → confirm), list connections with status, revoke, rotate, view events. Use Movere's design system (`mv-*` classes, `AuthShell`/primitives where appropriate — see `Movere/CLAUDE.md` "Design system"). RBAC: gate to `admin` via `src/middleware/rbac.ts` and add the matcher to `src/middleware.ts`.

### 4.6 Movere env / ops

- A **public HTTPS base URL** for Movere (its deployed host) — the equivalent of `MOBILECRM_PUBLIC_URL`. Embedded in tokens Movere issues and sent as `remoteFunctionsUrl` when Movere accepts.
- `MOVERE_CONNECTION_ENC_KEY` (if doing AES-GCM outbound encryption, §4.1).
- Reuse existing `MOVERE_SUPABASE_URL` + `MOVERE_SUPABASE_SERVICE_ROLE_KEY` for DB access.

---

## 5. End-to-end test (the real ship gate)

Mirror PDMSReservationHandoff §7.8. "Code complete" is not "shipped" — prove the live round-trip:
1. Set `MOBILECRM_PUBLIC_URL` (CRM) and Movere's public URL; both reachable over HTTPS.
2. **Apply the Movere migration** (`supabase db push`) — verify `organization_connections` + `connection_events` exist on `lzbhunypyjfdjwgfyptq`.
3. **Redeploy the Movere Next app** so the new `/api/connections/*` routes are live (the Movere analog of "deploy the Edge Functions"). A route that only exists on disk 404s in production.
4. CRM admin → Create connection → copy `mhi_` token.
5. Movere admin → Accept connection → paste token → confirm. Expect both rows `active`.
6. CRM → push a test `ingest` payload → expect `200 { ok:true }` and a `connection_events` row on Movere.
7. Rotate inbound key from CRM → expect Movere's `/rotate` to update its outbound ciphertext; subsequent calls still authenticate.
8. Revoke from either side → expect the other side flips to `revoked` and secrets are burned.

---

## 6. Security invariants (from `crossplatform.md` — non-negotiable)

- HTTPS-only between projects; **no direct DB-to-DB**. All communication is HTTP through the documented endpoints.
- Inbound keys **always hashed** (SHA-256); outbound keys encrypted at rest. 256-bit key entropy.
- Verification codes expire (15 min) and are single-use; hashed at rest; burned on confirm.
- Failed-attempt lockout (5 → 15 min) on the inbound-key guard.
- Company/org-scoped access on every query — never trust a `company_id`/`org_id` from the wire without it resolving through the authenticated connection row.
- Revocation + key rotation supported on both sides. Service-role-only DB access; connection tables RLS deny-all; no public access.
- Don't break Movere's existing auth (paylalo IdP + `mv_at` cookie) or the two-database split. The connection feature lives entirely in the Movere domain DB + Next API routes — it does **not** touch paylalo `auth.users`.

---

## 7. Open decisions (resolve before building)

1. **Who initiates?** CRM-creates / Movere-accepts, or symmetric (both `create` + `accept`)? Recommend symmetric — it's only one extra route pair and matches the CRM's existing both-directions design.
2. **What domain data flows, and which way?** The pairing is plumbing; decide the actual payload (CRM → Movere push of what? e.g. customers, deals, dispatch jobs?). Until decided, ship the generic `ingest` path to prove pairing, then add a typed `receive-*` route + a CRM `Send*Async` client method like the reservation flow.
3. **Outbound-key encryption on Movere** — AES-GCM with a dedicated env key (recommended) vs. plaintext-behind-service-role for v1. Inbound stays hashed regardless.
4. **Movere "org" granularity** — connections scope to a `company`. Confirm a company maps 1:1 to a CRM organization, or whether one Movere company can pair with multiple CRM orgs (the schema allows many rows per company).

---

## 8. Files that will land

**CRM (small):**
- `DTOs/Connections/ConnectionDtos.cs` — add `Movere` to `RemoteSystems`.
- `Services/Connections/RemoteConnectionClient.cs` — add `MOVERE` rows to `PathFor`.
- (If pushing domain data) a new typed client method + CRM service method + controller endpoint, modeled on `SendReservationAsync` / `PushToPdmsAsync`.

**Movere (bulk):**
- `movere/supabase/migrations/0003_connections.sql`
- `movere/src/lib/movere-db/connections.ts` (crypto + repo + token codec)
- `movere/src/lib/api-auth.ts` (extend) or `requireConnectionKey()` guard
- `movere/src/app/api/connections/{confirm,revoke,rotate,ingest}/route.ts` (X-Connection-Key authed)
- `movere/src/app/api/connections/{create,accept}/route.ts` + `route.ts` (list) + `[id]/{revoke,rotate}/route.ts` + `[id]/events/route.ts` (session authed)
- `movere/src/app/(app)/.../connections/page.tsx` + components (design-system styled)
- `movere/src/middleware/rbac.ts` + `movere/src/middleware.ts` — protect the connections page (admin)
- `movere/src/services/connections.ts` — browser API client for the UI

**Reference locations:**
- CRM API: `C:\Users\Ken\Documents\MyvanHoldingsIncAPI\MobileCRM\MobileCRM\MobileCRM`
- Movere (ACS): `C:\Users\Ken\Documents\MyvanHoldingsIncAPI\Movere\movere`
- CRM web: `C:\Users\Ken\Documents\MyvanHoldingsIncAPI\CRMMHIWEB\crmmhiweb`
- CRM mobile: `C:\Users\Ken\Documents\MyvanHoldingsIncAPI\MHIMOBILECRM`

---

## 9. Manufacturing org type → the gate for Convert-to-Dispatch

> **2026-06-17 — IMPLEMENTED ✅ across API + web + mobile.** Manufacturing is a value of **`OrganizationType`**, the single org-classification axis. (The old separate `BusinessType` field was removed and consolidated into `OrganizationType` the same day — see `ORGANIZATION_TYPE_HANDOFF.md` "Consolidation" section. Earlier drafts of this doc put Manufacturing on `BusinessType`; that was reverted.)

**Current model — one axis:** `Organization.OrganizationType` ∈ { `GENERAL`, `REALTY`, `MANUFACTURING` } (nullable until set; `DTOs/Organizations/OrganizationTypeConstants.cs`). It drives **both** feature-module gating **and** the per-opportunity item rule:
- `GENERAL` → multi-item opportunities.
- `REALTY` → single-item opportunities; unlocks PDMS reservations/inventory (`[RequireRealtyOrg]`).
- `MANUFACTURING` → multi-item opportunities; unlocks Convert-to-Dispatch (`[RequireManufacturingOrg]`).

The item rule lives in `OpportunityService.EnforceItemRules(organizationType, …)` (REALTY → exactly 1; else ≥1). Admins can change the type any time via `POST /api/organizations/type` (no longer locked).

**The Convert-to-Dispatch gate** is `Filters/RequireManufacturingOrgAttribute.cs` — sibling of `RequireRealtyOrg`, same axis, different value:
```csharp
var orgType = OrganizationTypes.Normalize(org?.OrganizationType);
if (orgType != OrganizationTypes.Manufacturing)  => 403 { error = "ManufacturingOrgRequired" }
```
Web/mobile show the `[Convert to Dispatch]` button only when `organizationType === 'MANUFACTURING'` (the server filter is the real enforcement).

### Open questions

- **Should the Movere-paired CRM org be auto-stamped `MANUFACTURING`**, or left to the admin's explicit selection? (Pairing and org type are independent today.)
- **Item structure for manufacturing deals** — currently just "≥1 line item" (qty + product). If manufacturing needs bill-of-materials / finished-good structure, that's a future `EnforceItemRules` refinement.

---

## 10. Deploy / go-live steps (code is done; these are NOT done — "code complete ≠ shipped")

The same trap as PDMSReservationHandoff §2026-06-05: the code exists but the pairing won't work until the remote pieces are live. Do these, in order:

1. **Movere migration** — from `Movere/movere/`: `supabase link --project-ref lzbhunypyjfdjwgfyptq` then `supabase db push` (applies `0003_connections.sql`). Verify the 5 tables exist on the remote project.
2. **Movere env** (deployment + `.env.local`): set `MOVERE_CONNECTION_ENC_KEY` (base64 of 32 random bytes — `openssl rand -base64 32`) and `NEXT_PUBLIC_APP_URL` (Movere's public HTTPS base, e.g. `https://movere.example.com`). Without the enc key the connection routes throw on outbound-key encryption.
3. **Redeploy the Movere Next app** so `/api/connections/*`, `/api/dispatches/*`, `/connections`, and `/dispatch` are live. (A route that only exists on disk 404s in prod — the Next analog of "deploy the Edge Function".)
4. **CRM env**: set `MOBILECRM_PUBLIC_URL` to the CRM's public HTTPS base, then **restart the CRM API** so it (a) runs on the post-consolidation build and (b) applies pending migrations at startup.
5. **End-to-end pairing test:** in CRM (admin) Settings → Connections → Create → copy the `mhi_` token → in Movere `/connections` (admin) pick the company → Accept → paste → Confirm. Both sides should flip to `active`. (Or initiate from Movere; it's symmetric.)
6. **Dispatch test:** set the CRM org's type to `MANUFACTURING`, win a deal, click **Convert to Dispatch** → confirm a row appears in Movere `/dispatch`, open it, advance the status. Re-clicking Convert should be a no-op (idempotent) unless `?force=true`.

Gotcha parity with PDMS: a 401 `invalid_connection_key` on the first cross-call usually means a key-direction or hashing mismatch; a 404 means the Movere route isn't deployed; a 503 means `MOVERE_SUPABASE_*` (or the enc key) env isn't set.
