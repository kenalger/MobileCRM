# Super Admin Space — Implementation Plan

> ⚠️ **This plan has been executed. For the current state, read
> [`SUPERADMIN_HANDOFF.md`](./SUPERADMIN_HANDOFF.md).**
>
> This file is kept for the *why* — the design rationale, the two-issuer
> analysis, and the manual test matrix (still unrun). It describes only the
> first round of work; a second round added activity tracking, force sign-out,
> super admin grant/revoke, job health, maintenance mode, and bulk/org-wide
> suspend. Where the two disagree, the handoff is correct.

**Date:** 2026-08-07
**Status:** Executed 2026-08-07. Superseded by `SUPERADMIN_HANDOFF.md`.
**Super admin account:** `it@gmail.com`

---

## Goal

A platform-wide Super Admin space with its own login page, where `it@gmail.com` can:

- **Monitor** every user across every organization (not org-scoped).
- **Suspend / reinstate** a user's ability to log in.
- **Nothing else.** No delete, no edit of business data, no impersonation.

The "no destructive power" rule is enforced structurally, not by convention: the
Super Admin controller exposes only `GET` endpoints plus two `POST` toggles.
There is no `DELETE` verb and no `PUT`/`PATCH` anywhere in the surface.

---

## Locked decisions

| Question | Decision |
|---|---|
| How is Super Admin identified? | `User.IsSuperAdmin` DB column, seeded for `it@gmail.com`, checked against the DB on every gated request |
| Where does the space live? | New `/super-admin/*` section inside the existing web app `CRMMHIWEB/crmmhiweb`, with its own login page and layout |
| Disable semantics | Blocks new logins **and** kills live sessions immediately |
| Can a suspended user self-reinstate? | **No.** Only the Super Admin can lift a suspension |

### Relationship to `DEVOPERSPACE_HANDOFF.md`

That doc locked an **email-allowlist** gate (`Developer:EmailAllowlist`) with no
DB column and no role. This plan supersedes that access decision with a DB flag,
because a `SuperAdmin` needs to be revocable without a redeploy and needs to work
under both token issuers. The Developer Space feature set (audit log viewer,
job monitor, maintenance mode) is **not** part of this plan and stays unbuilt.

Nothing from `devoperspace.md` has been implemented, so there is no code to
unwind — `appsettings.json` has no `Developer` section today.

---

## Two facts about this codebase that drive the design

### 1. There are two JWT issuers

`Services/CurrentUser.cs` resolves the caller two different ways:

- **Legacy CRM token** (`AuthService.GenerateJwtToken`, issuer `MobileCRM`) —
  `UserId` / `OrganizationId` / `Role` are read straight off the claims. **No DB
  round-trip.**
- **Paylalo Supabase token** — only `sub` + `email` are on the token; everything
  else is resolved from the `Users` table.

**Consequence:** an `IsSuperAdmin` *claim* would be invisible to Paylalo-issued
tokens, and would go stale on legacy tokens for up to 7 days after revocation.
So the gate (`RequireSuperAdminAttribute`) does its own DB lookup. The claim is
still emitted on legacy tokens, but only as a UI hint for the web client —
**it is never the authorization source.**

### 2. Disabled users are only half-blocked today

- `AuthService.Login` (line ~90) refuses `IsDisabled` users at login. ✅
- `CurrentUser.LoadFromPaylaloAsync` (line ~128) returns unauthenticated for
  `IsDisabled` users mid-session. ✅
- `CurrentUser.LoadFromLegacyClaims` (line ~61) **never checks `IsDisabled`.** ❌

`JwtSettings:ExpiryMinutes` is `10080` (7 days). A user suspended today, holding
a legacy token, keeps full access for up to a week. Phase 2 closes this.

### 3. A suspended user can currently un-suspend themselves

`AccountService.RequestEnableAsync` / `VerifyEnableAsync` let **any** disabled
user restore their own account with a 6-digit emailed code. That flow exists for
*self*-disable (`POST /api/account/disable`) and is correct for that case — but
with no distinction between "I disabled myself" and "an admin suspended me,"
super-admin suspension would be bypassable in about 30 seconds. Phase 4 fixes it.

---

## Phase 1 — Backend: identity

**1.1 `Models/User.cs`** — add five columns:

```csharp
// Platform-wide super admin. Not an org role — this is orthogonal to
// OrganizationMember.Role and applies across every organization.
public bool IsSuperAdmin { get; set; }

// ── Super-admin suspension ───────────────────────────────────────────
// Distinct from the self-service IsDisabled flow (POST /api/account/disable).
// When true, the emailed re-enable code is refused — only a super admin
// can lift it. IsDisabled stays the single source of truth for "can this
// account log in"; these columns record *who* turned it off and why.
public bool DisabledBySuperAdmin { get; set; }
public int? DisabledByUserId { get; set; }
[MaxLength(500)] public string? SuspensionReason { get; set; }

// Force-logout cutoff. Any token whose `iat` predates this instant is
// rejected by SessionInvalidationMiddleware. Stamped on suspend.
public DateTime? SessionsInvalidAfterUtc { get; set; }
```

**1.2 `Data/AppDbContext.cs`** — Fluent config in the `User` block:

- `IsSuperAdmin` default `false`, filtered index `WHERE "IsSuperAdmin" = true`
  (a handful of rows out of all users).
- `DisabledBySuperAdmin` default `false`.
- No FK on `DisabledByUserId` — a self-referencing FK on `Users` complicates
  cascade behavior for no benefit. Treat it as an audit stamp.

**1.3 Migration**

```bash
dotnet ef migrations add AddSuperAdminAndSuspension
```

Applied automatically at startup by `db.Database.Migrate()` in `Program.cs`.

**1.4 Seeding `it@gmail.com`**

Do **not** seed inside the migration. If the `it@gmail.com` row doesn't exist at
migration time, the `UPDATE` is a permanent no-op and the account silently never
becomes super admin.

Instead — `appsettings.json`:

```json
"SuperAdmin": {
  "BootstrapEmails": [ "it@gmail.com" ]
}
```

and a startup hook in `Program.cs`, immediately after `db.Database.Migrate()`:
set `IsSuperAdmin = true` for any `Users` row whose email matches (case-insensitive).
Runs every boot, so it is idempotent and self-healing — if the account is created
later, the next restart promotes it.

> Bootstrap only ever **grants**. It never revokes, so removing an email from the
> list does not demote anyone — revoke with a deliberate `UPDATE` instead. This
> keeps a config typo from silently locking you out of your own admin space.

**1.5 `Filters/RequireSuperAdminAttribute.cs`** (new)

Mirrors the shape of `RequireAdminAttribute.cs`:

- `await currentUser.LoadAsync()`.
- `!IsAuthenticated` → **401** `{ error: "Unauthenticated" }`.
- Query `_db.Users.Where(u => u.Id == currentUser.UserId).Select(u => u.IsSuperAdmin)`.
- Not super admin → **403** `{ error: "SuperAdminRequired", code: "not_super_admin" }`.

One DB query, only on super-admin routes. Issuer-agnostic, and revocation takes
effect on the very next request.

**1.6 `AuthService.GenerateJwtToken`** — add `new Claim("IsSuperAdmin", "true")`
when the flag is set, and `IsSuperAdmin` to `UserDto` + `MapToDto`. UI hint only.

---

## Phase 2 — Backend: session kill switch

**2.1 `Middleware/SessionInvalidationMiddleware.cs`** (new)

Registered in `Program.cs` **between** `app.UseAuthentication()` (line 405) and
`app.UseAuthorization()` (line 406). For authenticated requests only:

1. Resolve the caller's `UserId` (skip anonymous requests entirely).
2. Look up `IsDisabled`, `DisabledBySuperAdmin`, `SessionsInvalidAfterUtc`.
3. `IsDisabled` → **401** `{ code: "account_disabled" }`.
4. Token `iat` < `SessionsInvalidAfterUtc` → **401** `{ code: "session_invalidated" }`.

**Cost:** one extra DB query per authenticated request. Mitigate with
`IMemoryCache` keyed on `userId`, 60-second TTL, evicted explicitly by
`SuperAdminService.SuspendAsync`. Worst case a suspended user survives 60 more
seconds on a warm cache node; the explicit eviction makes that near-instant on a
single instance. If the API ever runs multi-instance, drop the TTL or accept the
window — document whichever is chosen.

**Skip the middleware for** `/api/auth/*` and `/api/account/*` so the login and
re-enable flows can still return their own specific error messages.

---

## Phase 3 — Backend: monitoring + suspend endpoints

**3.1 `Models/SuperAdminAuditLog.cs`** (new, append-only)

`Id`, `ActorUserId`, `ActorEmail`, `Action` (`"Suspend"` / `"Reinstate"`),
`TargetUserId`, `TargetEmail`, `Reason`, `IpAddress`, `CreatedAtUtc`.
DbSet + Fluent config + index on `CreatedAtUtc DESC`. Written on every toggle.
Never updated, never deleted — including by the Super Admin.

**3.2 `DTOs/SuperAdmin/`** (new folder)

`SuperAdminUserListItem`, `SuperAdminUserDetail`, `SuspendUserRequest`
(`{ reason }`), `PlatformStatsResponse`, `SuperAdminOrgListItem`,
`SuperAdminAuditEntry`.

**3.3 `Repositories/ISuperAdminRepository` + `SuperAdminRepository`**

> ⚠️ **Documented exception to the multi-tenancy invariant.** Every other
> repository in this codebase filters by `OrganizationId`. This one deliberately
> does not — platform-wide visibility is the entire point. Put that comment at
> the top of the file so a future reader doesn't "fix" it. It is the *only*
> repository allowed to skip the filter, and it is read-only apart from the two
> suspension writes.

Paged list per the repo convention: returns `(List<T> items, int totalCount)`.

**3.4 `Services/ISuperAdminService` + `SuperAdminService`**

Guardrails enforced here:

- A super admin **cannot suspend another super admin** → 400.
- A super admin **cannot suspend themselves** → 400.
- Suspend is idempotent (already-suspended is a no-op success).
- `SuspendAsync` sets `IsDisabled = true`, `DisabledBySuperAdmin = true`,
  `DisabledByUserId`, `SuspensionReason`, `DisabledDate`,
  `SessionsInvalidAfterUtc = UtcNow`; deletes the user's `DevicePushTokens`
  (same as `AccountService.DisableAsync` does); writes the audit row; evicts the
  session cache.
- `ReinstateAsync` clears `IsDisabled`, `DisabledBySuperAdmin`, `DisabledByUserId`,
  `SuspensionReason`, `DisabledDate`. Leaves `SessionsInvalidAfterUtc` alone —
  the user re-logs in, which is correct.

**3.5 `Controllers/SuperAdminController.cs`** (new)

`[ApiController] [Route("api/super-admin")] [Authorize] [RequireSuperAdmin]`

**No `[RequireOrganization]`** — the Super Admin is platform-wide and may not
belong to any org. This is intentional and worth a comment.

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/stats` | Totals: users, active, suspended, unverified, orgs, new signups 7d |
| `GET` | `/users` | Paged. `page`, `pageSize` (1–100, default 20), `search`, `status`, `organizationId` |
| `GET` | `/users/{id}` | Detail: org memberships + roles, verification, suspension history |
| `POST` | `/users/{id}/suspend` | Body `{ reason }`. Blocks login + kills sessions |
| `POST` | `/users/{id}/reinstate` | Lifts suspension |
| `GET` | `/organizations` | Read-only org roster + member counts |
| `GET` | `/audit` | Paged suspend/reinstate log |

That is the **complete** surface. Seven endpoints, no `DELETE`, no `PUT`, no
`PATCH`. Adding one later should require a deliberate argument.

**3.6 `Program.cs`** — `AddScoped` for the repository and service; register the
middleware; add the bootstrap hook.

---

## Phase 4 — Close the self-reinstate hole

**4.1 `Services/AccountService.cs`**

- `RequestEnableAsync`: after loading the user, `if (user.DisabledBySuperAdmin) return;`
  — no code issued. The caller still gets the generic
  "if the account exists…" message, so nothing is leaked.
- `VerifyEnableAsync`: if `user.DisabledBySuperAdmin`, throw
  `InvalidOperationException("Your account has been suspended by an administrator. Please contact support.")`.
- `DisableAsync` (self-disable): explicitly set `DisabledBySuperAdmin = false`
  so a self-disable after a lifted suspension can't inherit a stale flag.

**4.2 `Services/AuthService.cs` — `Login`**

Split the existing `IsDisabled` message in two:

- `DisabledBySuperAdmin` → "Your account has been suspended by an administrator.
  Please contact support." (Do **not** route to the re-enable flow.)
- otherwise → the existing self-disable message, unchanged.

**4.3 `CurrentUser.LoadFromLegacyClaims`** — no change needed; Phase 2's
middleware covers it. Noted here so nobody adds a redundant second check.

---

## Phase 5 — Web: the Super Admin space

Target: `C:\Users\Ken\Documents\MyvanHoldingsIncAPI\CRMMHIWEB\crmmhiweb`

**5.1 `src/services/superAdminService.ts`** — one function per endpoint above,
using the existing `api.ts` axios instance.

**5.2 `src/store/useSuperAdminStore.ts`** — Zustand, matching the shape of
`useAdminStore.ts`. Must be added to `resetOrgStores.ts`? **No** — super admin
state is not org-scoped, so it deliberately stays out of that reset.

**5.3 `src/router/routes.ts`** — add:

```ts
SUPER_ADMIN_LOGIN:  '/super-admin/login',
SUPER_ADMIN:        '/super-admin',
SUPER_ADMIN_USERS:  '/super-admin/users',
SUPER_ADMIN_USER_DETAIL: (id: number) => `/super-admin/users/${id}`,
SUPER_ADMIN_ORGS:   '/super-admin/organizations',
SUPER_ADMIN_AUDIT:  '/super-admin/audit',
```

**5.4 `src/router/SuperAdminRoute.tsx`** (new gate — **not** `ProtectedRoute`)

`ProtectedRoute` redirects anyone without `isEmailVerified` or `organizationId`,
which would bounce a super admin who belongs to no org. The new gate checks only:
authenticated **and** `user.isSuperAdmin`. Anything else → `/super-admin/login`.

**5.5 `src/layouts/SuperAdminLayout/`** (new) — visually distinct chrome: dark
header, `SUPER ADMIN` badge, its own nav (Overview / Users / Organizations /
Audit). **No org switcher, no CRM sidebar** — this space is not part of the CRM.

**5.6 `src/pages/SuperAdmin/`** (new)

- `SuperAdminLogin.tsx` — standalone login form. Posts to the existing login
  endpoint, then checks `isSuperAdmin` on the response; if false, clears auth and
  shows "This account does not have Super Admin access." Never lands a normal
  user in the space.
- `SuperAdminDashboard.tsx` — stat tiles from `/stats`.
- `SuperAdminUsers.tsx` — the main screen. Table with search, status filter
  (All / Active / Suspended / Unverified), org filter, pagination. Row action is
  **Suspend** or **Reinstate** only. Suspend opens a dialog requiring a reason.
- `SuperAdminUserDetail.tsx` — read-only profile, org memberships, suspension history.
- `SuperAdminOrganizations.tsx` — read-only roster.
- `SuperAdminAudit.tsx` — paged log.

**No delete button, no edit form, anywhere in this folder.** If a future screen
needs one, it belongs in the org Admin space, not here.

**5.7 `src/services/api.ts`** — response interceptor: on 401 with
`code === 'session_invalidated'` or `'account_disabled'`, clear the auth store
and hard-redirect to login with an explanatory message. Without this the web app
shows a generic error loop when someone is suspended mid-session.

**5.8 `src/types`** — add `isSuperAdmin: boolean` to the `User` type.

---

## Phase 6 — Verify

1. `dotnet build` from `MobileCRM/MobileCRM/`.
2. `dotnet run` — confirm the migration applies and the bootstrap promotes
   `it@gmail.com` in the log.
3. `npm run build` in `crmmhiweb`.

Manual matrix:

| # | Test | Expected |
|---|---|---|
| 1 | Log in as `it@gmail.com` at `/super-admin/login` | Lands on the dashboard |
| 2 | Log in as a normal user at `/super-admin/login` | Rejected, "no Super Admin access" |
| 3 | Hit `/api/super-admin/users` with a normal user's token | 403 `not_super_admin` |
| 4 | Suspend user B while B is logged in (web) | B's next request 401s; app returns to login |
| 5 | B tries to log in | "suspended by an administrator" |
| 6 | B tries `POST /api/account/request-enable` | Generic message, **no email sent** |
| 7 | Reinstate B, B logs in | Works |
| 8 | Super admin tries to suspend themselves | 400 |
| 9 | Super admin tries to suspend another super admin | 400 |
| 10 | Audit log after 4 + 7 | Two rows, correct actor/target/reason |
| 11 | Suspend user B who is on **mobile** with a legacy token | Blocked (this is the case that fails today) |

---

## Explicitly out of scope

- Deleting users, organizations, or any business data.
- Editing user profiles, roles, or org membership.
- Impersonation / "log in as user."
- Resetting a user's password on their behalf.
- Developer Space features from `DEVOPERSPACE_HANDOFF.md` (audit viewer for
  business entities, background-job monitor, org maintenance mode).

---

## Risks and call-outs

1. **Per-request DB query.** Phase 2's middleware adds one lookup to every
   authenticated request. The 60s cache keeps it cheap but introduces a small
   revocation lag. Decide and document the multi-instance behavior before deploy.
2. **Mobile app needs the same 401 handling.** The React Native client lives
   outside this repo. Until its api-client handles `session_invalidated` /
   `account_disabled`, a suspended mobile user sees generic errors instead of a
   clean logout. The *enforcement* works regardless — this is UX only.
3. **Multi-tenancy exception.** `SuperAdminRepository` is the one repository that
   does not filter by `OrganizationId`. Loudly commented; must stay the only one.
4. **Bootstrap is grant-only by design.** Demotion requires a deliberate DB
   update. This is a safety property, not an oversight.
5. **`appsettings.json` holds live secrets.** Adding the `SuperAdmin` section
   means touching that file — don't let the surrounding Supabase password, SMTP
   app password, or Gemini key leak into a commit, log, or new file.
6. **Order of work matters.** Phase 4 (self-reinstate fix) must ship *with*
   Phase 3, not after. Suspension without it is trivially bypassed.

---

## Suggested build order

Phase 1 → 2 → 4 → 3 → 5 → 6.

Phase 4 is pulled ahead of Phase 3 so the enforcement path is airtight before the
UI that exercises it exists.
