# Super Admin Space — Handoff (as built)

**Date:** 2026-08-07
**Status:** Code complete, builds clean, database migrated. **Not deployed, not runtime-tested.**
**Super admin account:** `it@gmail.com` (Users.Id = 1) — currently the only one.

> Supersedes the access decision in `DEVOPERSPACE_HANDOFF.md` and implements two
> of its three planned features. The design rationale lives in
> `SUPERADMIN_PLAN.md`; this file is what actually exists.

---

## What it is

A platform-wide operator space at `/super-admin/*` in the web app, with its own
login page and layout. It can **monitor and control access**. It cannot delete
or edit business data.

That guarantee is structural, not a convention: `SuperAdminController` exposes
**18 endpoints — 7 GET and 11 POST, with no DELETE, PUT, or PATCH**. Verify with:

```bash
grep -oE "Http(Get|Post|Put|Patch|Delete)" Controllers/SuperAdminController.cs | sort | uniq -c
```

If that ever prints a Delete/Put/Patch, the guarantee has been broken.

---

## Current state

| | |
|---|---|
| API build | ✅ `dotnet build` — 0 errors |
| Web typecheck | ✅ `tsc --noEmit` — clean |
| Web build | ✅ `npm run build` — 8 SuperAdmin chunks emitted |
| ESLint (new files) | ✅ clean |
| Migrations applied to prod DB | ✅ both |
| API deployed | ❌ **no** |
| Web deployed | ❌ **no** |
| Runtime tested | ❌ **no endpoint has ever been called** |

**Nothing works in a browser yet.** The deployed API at
`api-crmmobile.myvancloud.com` is still the old build: no `/api/super-admin`
routes, no session middleware, and its login response omits `isSuperAdmin` —
which the web gate reads, so even `it@gmail.com` would be rejected. Deploy both
before testing anything.

---

## Two facts that shaped the design

### 1. There are two JWT issuers

`Services/CurrentUser.cs` resolves callers two ways: legacy CRM tokens (claims
trusted directly, no DB hit) and Paylalo Supabase tokens (resolved from the DB).

Consequences, both load-bearing:

- `RequireSuperAdminAttribute` reads `Users.IsSuperAdmin` **from the database**,
  never from a claim. A claim would be invisible to Paylalo tokens and would go
  stale for 7 days on legacy ones. The `IsSuperAdmin` JWT claim exists but is a
  UI hint only.
- `LastLoginAtUtc` is stamped in `AuthService.Login`, which **Paylalo sessions
  never reach**. `LastSeenAtUtc` (written by the session middleware) is the
  issuer-agnostic activity signal. Both are shown in the UI.

### 2. Disabled users were only half-blocked before this work

`CurrentUser.LoadFromPaylaloAsync` already rejected `IsDisabled` users, but the
legacy-claims path never checked. With `JwtSettings:ExpiryMinutes = 10080`
(7 days), a suspended user on a legacy token kept full access for a week.
`SessionInvalidationMiddleware` closes that.

### 3. Suspension used to be self-reversible

`AccountService.RequestEnableAsync` / `VerifyEnableAsync` let **any** disabled
user restore themselves with a 6-digit emailed code. Correct for the
self-service `POST /api/account/disable` flow it was built for — but without a
distinction, super-admin suspension was bypassable in ~30 seconds. Hence
`DisabledBySuperAdmin`.

---

## Capabilities

| Capability | Notes |
|---|---|
| Cross-org user monitoring | Paged, searchable; filters: active / suspended / self-disabled / unverified / **dormant 90+d** / **never signed in** / super admins |
| Activity tracking | `LastLoginAtUtc` + `LastLoginIp` at login; `LastSeenAtUtc` throttled to once per 15 min |
| Suspend / reinstate | Blocks login **and** kills live sessions. Not self-reversible by the user |
| Force sign-out | Kills sessions **without** disabling — for a suspected compromised session |
| Grant / revoke super admin | Blocked for unverified or suspended targets; cannot revoke the last super admin |
| Send password reset | Triggers the existing self-service email. Refused for Paylalo accounts |
| Bulk suspend / reinstate | One audit row **per user**, not one per batch |
| Org-wide suspend / reinstate | Suspends every member; org data untouched; super admins skipped |
| Background job health | All 5 workers report start/success/failure |
| Maintenance mode | 503 at login and mid-session for everyone except super admins |
| Audit log | Append-only, 10 action types, never editable or deletable |

### Guardrails (all enforced server-side in `SuperAdminService`)

- Cannot suspend yourself.
- Cannot suspend another super admin.
- Cannot revoke the **last** super admin — otherwise nobody can reach the space
  that grants the role, and recovery needs raw DB access.
- Cannot grant super admin to an unverified or suspended account.
- Cannot reinstate a **self**-disabled account (that's the user's own choice;
  they re-enable by email).
- A reason is mandatory on every suspend, single or bulk.

---

## Endpoints — `/api/super-admin`

`[Authorize]` + `[RequireSuperAdmin]`. Deliberately **no `[RequireOrganization]`**:
a super admin is platform-wide and may belong to no org.

**GET** `/stats` · `/users` · `/users/{id}` · `/organizations` · `/audit` · `/jobs` · `/maintenance`

**POST** `/users/{id}/suspend` · `/reinstate` · `/force-signout` ·
`/grant-super-admin` · `/revoke-super-admin` · `/send-password-reset` ·
`/users/bulk-suspend` · `/users/bulk-reinstate` ·
`/organizations/{id}/suspend` · `/organizations/{id}/reinstate` · `/maintenance`

---

## Files

### API — new
```
Controllers/SuperAdminController.cs
Filters/RequireSuperAdminAttribute.cs
Middleware/SessionInvalidationMiddleware.cs
Models/SuperAdminAuditLog.cs
Models/BackgroundJobHeartbeat.cs
Models/PlatformMaintenance.cs
DTOs/SuperAdmin/SuperAdminDtos.cs
Repositories/ISuperAdminRepository.cs  +  SuperAdminRepository.cs
Services/ISuperAdminService.cs         +  SuperAdminService.cs
Services/IJobHeartbeatService.cs       +  JobHeartbeatService.cs
Services/MaintenanceState.cs
Services/MaintenanceModeException.cs
Migrations/20260807055743_AddSuperAdminAndSuspension.cs
Migrations/20260807064532_AddSuperAdminPowerPack.cs
```

### API — modified
```
Models/User.cs           +IsSuperAdmin, +DisabledBySuperAdmin, +DisabledByUserId,
                         +SuspensionReason, +SessionsInvalidAfterUtc,
                         +LastLoginAtUtc, +LastLoginIp, +LastSeenAtUtc
Data/AppDbContext.cs     3 DbSets + Fluent config + indexes
Program.cs               DI, AddMemoryCache, middleware registration, bootstrap hook
Services/AuthService.cs  maintenance gate, login stamping, IsSuperAdmin claim,
                         split disabled-vs-suspended message
Services/AccountService.cs  refuses re-enable for super-admin-suspended accounts
Services/IAuthService.cs    Login() gained optional ipAddress
Controllers/AuthController.cs  passes IP; 503 for MaintenanceModeException
DTOs/UserDto.cs          +IsSuperAdmin
appsettings.json         +SuperAdmin:BootstrapEmails
5 background workers     heartbeat start/success/failure
```

### Web (`CRMMHIWEB/crmmhiweb`) — new
```
src/pages/SuperAdmin/          7 pages (Login, Dashboard, Users, UserDetail,
                               Organizations, Audit, Jobs, Maintenance)
src/pages/SuperAdmin/components/  SuspendUserDialog, SuspendOrganizationDialog,
                               UserStatusBadge, UserRowActions, LastActiveCell,
                               MaintenanceNoticeForm, auditLabels
src/layouts/SuperAdminLayout/  SuperAdminLayout, SuperAdminAuthLayout
src/router/SuperAdminRoute.tsx
src/services/superAdminService.ts
src/store/useSuperAdminStore.ts
src/types/superAdmin.types.ts
```

### Web — modified
```
src/router/index.tsx     routes + lazy imports
src/router/routes.ts     SUPER_ADMIN_* entries
src/services/api.ts      401 session-ended + 503 maintenance handling,
                         consumeSessionEndedReason()
src/types/auth.types.ts  +isSuperAdmin
```

---

## Design decisions worth not re-litigating

**`SuperAdminRepository` skips the `OrganizationId` filter.** It is the *only*
repository allowed to, and the file carries a loud comment saying so. Platform-wide
visibility is the whole feature. Do not copy the pattern; do not add business-data
queries here (scope is accounts and organizations only).

**Bootstrap is grant-only.** `SuperAdmin:BootstrapEmails` promotes on every boot
and is idempotent + self-healing, but **never demotes**. Removing an email does
nothing; revoke deliberately. This keeps a config typo from locking you out.

**Maintenance `ScheduledEndUtc` is advisory.** Nothing auto-unlocks. An automatic
flip-off could unlock the platform mid-deploy.

**`MaintenanceStateCache` fails open.** If the DB read throws, maintenance reads
as *off* — a transient blip must not lock every user out.

**"No activity recorded" is hedged in the UI.** Accounts predating this work have
no data because none was collected, not because the person never signed in.
Someone could otherwise suspend an active user over a blank column.

**Bulk actions write one audit row per user** and report partial outcomes
("suspended 12, skipped 2 super admins") rather than blanket success.

---

## Known gaps

1. **Nothing is runtime-tested.** No endpoint has been called; no worker has
   recorded a heartbeat. The 11-case matrix in `SUPERADMIN_PLAN.md` is unrun.
2. **Mobile client not updated.** The React Native app (outside this repo) needs
   `account_suspended` / `session_invalidated` / `maintenance` handled in its
   api-client. **Enforcement works regardless** — suspended mobile users are
   blocked; they just see generic errors instead of a clean logout.
3. **Maintenance has an exempt surface.** `SessionInvalidationMiddleware` skips
   `/api/auth/*` and `/api/account/*` so login and recovery keep working. During
   maintenance a user holding a valid token can still reach `/api/auth/me` and
   the account endpoints. All CRM data endpoints are blocked, so this is
   cosmetic — closing it means threading the check into those two controllers.
4. **Single super admin.** `it@gmail.com` is the only one. The guardrails mean
   losing it requires DB access to recover. The grant button fixes this once
   deployed — **create a second super admin early**.
5. **Session middleware costs one cached DB read per authenticated request**
   (60s TTL, explicitly evicted on suspend). Single-instance: effectively
   instant. Multi-instance: up to 60s revocation lag — decide and document if
   the API is ever scaled out.
6. **`router/index.tsx` lint.** It reports 38 `react-refresh/only-export-components`
   errors; 32 predate this work (one per lazy route) and 6 are the new routes
   following the identical pattern. Repo-wide lint was already at 73 problems.

---

## Database — already applied to production

Supabase project `tvqqqcqvzlnfmztxvkrv`. Both migrations are live.

`20260807055743_AddSuperAdminAndSuspension`
- `Users`: `IsSuperAdmin`, `DisabledBySuperAdmin`, `DisabledByUserId`,
  `SuspensionReason`, `SessionsInvalidAfterUtc`
- new table `SuperAdminAuditLogs`; filtered index on `IsSuperAdmin`

`20260807064532_AddSuperAdminPowerPack`
- `Users`: `LastLoginAtUtc`, `LastLoginIp`, `LastSeenAtUtc`
- `SuperAdminAuditLogs`: `Action` widened 20→40, `TargetUserId`/`TargetEmail`
  made nullable, `+TargetOrganizationId`, `+TargetOrganizationName`
- new tables `BackgroundJobHeartbeats`, `PlatformMaintenances`

All operations additive or widening. Platform at time of writing: 52 users,
12 organizations, 1 super admin, 0 suspended, 0 audit rows.

---

## Next session

1. **Deploy the API, then the web app.** Migrations auto-apply at startup via
   `db.Database.Migrate()`, and the bootstrap hook re-promotes `it@gmail.com`.
   Watch the startup log for the promotion line.
2. **Smoke test**, in this order:
   - Sign in at `/super-admin/login` as `it@gmail.com` → lands on the dashboard.
   - Sign in there as a normal user → "does not have Super Admin access."
   - **Create a second super admin** (gap 4).
   - Suspend a throwaway account while it's signed in → its next request 401s.
   - That account tries `POST /api/account/request-enable` → generic message,
     **no email sent**. This is the one most worth confirming.
   - Reinstate it → signs in fine.
   - Toggle maintenance on, confirm a normal user gets 503, toggle off.
3. Work the rest of the matrix in `SUPERADMIN_PLAN.md`.
4. Mobile api-client codes (gap 2).

---

## Do not

- Add `DELETE` / `PUT` / `PATCH` to `SuperAdminController`.
- Add impersonation ("log in as user") — explicitly declined; it grants full
  read/write to a tenant's data under the user's identity and in many
  jurisdictions requires disclosure to that user.
- Add user or organization deletion — explicitly declined; contacts, deals, and
  activities cascade, so it destroys business records, not just accounts.
- Re-enable JWT claim mapping, or trust the `IsSuperAdmin` claim for authorization.
- Copy `SuperAdminRepository`'s missing tenant filter anywhere else.
