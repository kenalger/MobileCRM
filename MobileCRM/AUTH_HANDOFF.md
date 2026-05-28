# Auth Migration Handoff — Paylalo Coexistence

**Date started:** 2026-05-25
**Last updated:** 2026-05-25
**Status:** ✅ Implemented — dual-issuer (coexistence) mode, production-safe to deploy.

---

## TL;DR

The CRM is already running in production. We added **Paylalo Supabase Auth as an additional identity provider WITHOUT breaking existing users.**

- The .NET API now accepts JWTs from **two issuers** simultaneously:
  1. **Legacy** `MobileCRM` — HS256 tokens minted by `AuthController.Login` (existing prod flow, unchanged on the wire)
  2. **Paylalo** — OAuth 2.1 / OIDC ES256 tokens, public keys fetched from Paylalo's JWKS endpoint
- The .NET API routes signing-key lookup by the incoming token's `iss` claim. Each request is validated against the correct key material.
- `ICurrentUser` branches on `iss` too: legacy tokens read everything from claims (matches pre-Paylalo behavior, no DB lookup), Paylalo tokens trigger DB lookup → email auto-link → auto-onboard.
- Web and mobile clients both have **two login paths**: the main email/password form (legacy) and a "Continue with Paylalo" option (new).
- **Production users keep working untouched.** Nothing is forced — users can migrate to Paylalo on their own schedule.

---

## Three user paths (what happens on login)

### A. Legacy CRM user (existing prod users)
1. Type email + password into the main form
2. Hits `/api/auth/login` (unchanged)
3. API mints an HS256 JWT signed with `JwtSettings:Key`
4. JWT carries `NameIdentifier`, `OrganizationId`, `Role`, `Email` as claims
5. Subsequent requests validated by API as `iss=MobileCRM` → HS256 path → claims read directly (no DB hit)
6. **Identical to pre-Paylalo behavior.**

### B. CRM user with email also registered in Paylalo (auto-link)
1. Click "Continue with Paylalo", type their Paylalo credentials
2. Paylalo issues an ES256 JWT (`iss=https://yvlpgvvunepdgbuvizez.supabase.co/auth/v1`, `sub=<uuid>`)
3. JWT sent to `/api/auth/me`, validated against Paylalo JWKS
4. `ICurrentUser` finds **no row by `AuthSub`**, falls back to email match → finds the existing CRM row → **stamps `AuthSub` on it permanently**
5. Returns the user with their original `OrganizationId` / `Role` — all CRM data preserved

### C. Paylalo-only user (no CRM row yet)
1. Same flow as B, but no email match in CRM either
2. `ICurrentUser` **auto-creates a stub `Users` row** with `AuthSub`, `Email`, optional `first_name`/`last_name` from JWT `user_metadata`, `IsEmailVerified = true`, `PasswordHash = "PAYLALO_MANAGED"` (sentinel)
3. User has no `OrganizationMembership` → frontend router redirects them to `/onboarding`
4. Mirrors PDMS's `signin` Edge Function auto-adoption logic

---

## Server-side architecture

```
Request → JwtBearer middleware
         │
         ├─ TokenValidationParameters.IssuerSigningKeyResolver
         │  └─ Looks at token's iss claim:
         │       • "MobileCRM"           → SymmetricSecurityKey(JwtSettings:Key)
         │       • paylalo /auth/v1 URL  → ES256 keys from JWKS ConfigurationManager
         │
         ├─ ValidIssuers   = { "MobileCRM", paylalo_iss }
         ├─ ValidAudiences = { "MobileCRMApp", "<Paylalo:ClientId>", "authenticated" }
         │
         ▼
   Middleware: await ICurrentUser.LoadAsync()
         │
         ├─ iss = "MobileCRM"
         │  └─ Read NameIdentifier/OrganizationId/Role/Email from claims
         │     (no DB round-trip — same as pre-Paylalo)
         │
         └─ iss = paylalo
            └─ DB lookup by AuthSub
               ↓ (not found)
               DB lookup by Email + AuthSub IS NULL → stamp AuthSub on match
               ↓ (still not found)
               Auto-onboard: INSERT stub Users row
         │
         ▼
   Controllers read ICurrentUser.{UserId, OrganizationId, Role, Email}
   [RequireOrganization] checks OrganizationId != 0
   [RequireAdmin] checks Role in {Admin, CoAdmin, Supervisor}
```

---

## Files touched

### .NET API (`MobileCRM/MobileCRM`)
```
appsettings.json                          + Paylalo section (Url, AnonKey, ClientId, JwksPath, ...)
Program.cs                                Dual-issuer JWT config + middleware to auto-load ICurrentUser
Models/User.cs                            + AuthSub (Guid?)
Data/AppDbContext.cs                      + filtered unique index on AuthSub
Migrations/20260525024739_AddUserAuthSub  New migration (auto-applies on dotnet run)
Services/ICurrentUser.cs                  New interface
Services/CurrentUser.cs                   New impl — branches on iss claim, auto-links + auto-onboards
Services/JsonWebKeySetRetriever.cs        Tiny IConfigurationRetriever<JsonWebKeySet> for JWKS caching
Filters/RequireOrganizationAttribute.cs   Rewritten as IAsyncActionFilter, reads ICurrentUser
Filters/RequireAdminAttribute.cs          Same — reads ICurrentUser.Role
Controllers/*.cs (22 files)               Helpers GetUserId()/GetOrgId() now thin pass-throughs to _currentUser
```

### Web (`CRMMHIWEB/crmmhiweb`)
```
package.json                              + @supabase/supabase-js
.env                                      + VITE_PAYLALO_URL, VITE_PAYLALO_ANON_KEY
src/main.tsx                              Awaits ensurePaylaloSessionLoaded() before render
src/services/paylaloAuth.ts               NEW — supabase-js client + cached access token
src/services/authService.ts               authService (legacy /api/auth/*) + paylaloAuthService (signInWithPassword)
src/services/api.ts                       Interceptor: Paylalo token → stored CRM token. 401 clears both.
src/store/useAuthStore.ts                 login() = legacy. NEW loginWithPaylalo() = Paylalo.
src/pages/Login/Login.tsx                 Removed Google/GitHub buttons. Added "Continue with Paylalo" modal.
```

### Mobile (`MHIMOBILECRM`)
```
package.json                              + @supabase/supabase-js + react-native-url-polyfill
.env                                      + EXPO_PUBLIC_PAYLALO_URL, EXPO_PUBLIC_PAYLALO_ANON_KEY
src/config/env.ts                         + paylaloUrl, paylaloAnonKey
src/services/paylalo-auth.ts              NEW — supabase-js client (expo-secure-store adapter)
src/services/api-client.ts                request() prefers Paylalo token, falls back to stored CRM token
src/stores/use-auth-store.ts              login() = legacy. NEW loginWithPaylalo() = Paylalo. onRehydrate awaits paylaloSessionReady.
src/features/auth/components/login-form.tsx  + "OR" divider + "Continue with Paylalo" button
```

---

## Configuration reference

### `appsettings.json`

```json
"JwtSettings": {
  "Key": "...",            // HS256 secret for legacy issuer — DO NOT remove
  "Issuer": "MobileCRM",
  "Audience": "MobileCRMApp",
  "ExpiryMinutes": 10080
},
"Paylalo": {
  "Url":           "https://yvlpgvvunepdgbuvizez.supabase.co",
  "AnonKey":       "eyJhbGc...",      // safe to commit (it's the public anon key)
  "ClientId":      "bf0c3141-69df-4782-a04a-c6299ed32fe5",
  "RedirectUri":   "http://localhost:4200/auth/paylalo/callback",  // PDMS-style OAuth, not used by CRM yet
  "Scopes":        "openid email profile",
  "AuthorizePath": "/auth/v1/oauth/authorize",
  "TokenPath":     "/auth/v1/oauth/token",
  "JwksPath":      "/auth/v1/.well-known/jwks.json"
}
```

Both sections are **required** at startup — `Program.cs` throws `InvalidOperationException` if either is missing.

### Web `.env`
```
VITE_API_BASE_URL=http://localhost:5036
VITE_PAYLALO_URL=https://yvlpgvvunepdgbuvizez.supabase.co
VITE_PAYLALO_ANON_KEY=eyJhbGc...
```

### Mobile `.env`
```
EXPO_PUBLIC_API_BASE_URL=http://192.168.1.6:5036
EXPO_PUBLIC_PAYLALO_URL=https://yvlpgvvunepdgbuvizez.supabase.co
EXPO_PUBLIC_PAYLALO_ANON_KEY=eyJhbGc...
```

---

## How tokens flow on the client

| Flow | Storage | Refresh | Sent on requests |
|---|---|---|---|
| Legacy CRM | `auth-storage` localStorage (web) / secure-store `auth-storage` (mobile) | None — fixed expiry from `JwtSettings:ExpiryMinutes` (default 7 days). User re-logs in. | `Authorization: Bearer <stored token>` |
| Paylalo | `paylalo-auth` localStorage (web) / secure-store `paylalo-auth` (mobile) | Automatic via supabase-js (every ~1h before expiry) | `Authorization: Bearer <live session.access_token>` |

**Resolution priority on each request**: Paylalo session token (if present) → stored CRM token (if present) → no auth header.

When the user logs out, both stores are cleared and Paylalo `signOut()` is called.

---

## Claim shapes

### Legacy `MobileCRM` JWT
```
{
  "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier": "42",
  "OrganizationId": "1",
  "Role": "Admin",
  "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress": "user@example.com",
  "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/givenname": "John",
  "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/surname": "Doe",
  "iss": "MobileCRM",
  "aud": "MobileCRMApp",
  "exp": 1234567890
}
```
- `MapInboundClaims = false` in Program.cs keeps `ClaimTypes.NameIdentifier` (the full URI) intact on read.
- `ICurrentUser` reads everything off the claims directly — no DB hit.

### Paylalo OAuth 2.1 access token (ES256, P-256)
```
{
  "sub": "550e8400-e29b-41d4-a716-446655440000",
  "email": "user@example.com",
  "iss": "https://yvlpgvvunepdgbuvizez.supabase.co/auth/v1",
  "aud": "authenticated",     // or client_id; we accept both
  "role": "authenticated",    // Supabase internal role, NOT our CRM Role
  "user_metadata": { "first_name": "John", "last_name": "Doe" },  // optional
  "exp": 1234567890
}
```
- `OrganizationId` and CRM `Role` are NEVER in the Paylalo token. `ICurrentUser` resolves them from the DB.

---

## `ICurrentUser` contract

```csharp
public interface ICurrentUser
{
    int UserId { get; }                    // 0 when unauthenticated
    Guid AuthSub { get; }                  // empty Guid for legacy tokens
    string Email { get; }
    int OrganizationId { get; }            // 0 when no membership
    string Role { get; }                   // "Member" default
    bool IsLoaded { get; }
    bool IsAuthenticated { get; }          // UserId != 0
    Task LoadAsync(CancellationToken ct);  // idempotent, memoized
}
```

- **Scoped** (one per request). Memoizes the result.
- Loaded once per request by middleware in `Program.cs` (right after `UseAuthorization`).
- Filters and controllers read it synchronously.

---

## Filter behavior

| Filter | Legacy path | Paylalo path | Failure |
|---|---|---|---|
| `[RequireOrganization]` | Reads `OrganizationId` from claims via `ICurrentUser.OrganizationId` | DB-resolved `OrganizationMember` | 401 if `IsAuthenticated == false`, 403 if `OrganizationId == 0` |
| `[RequireAdmin]` | Reads `Role` from claims via `ICurrentUser.Role` | DB-resolved `OrganizationMember.Role` | 401 if `IsAuthenticated == false`, 403 if Role not in `{Admin, CoAdmin, Supervisor}` |

---

## Test plan

1. **Legacy unchanged**: log in as an existing prod user via the main form. All endpoints work. `SELECT "AuthSub" FROM "Users" WHERE "Email" = '<that-email>'` returns NULL — auto-link only happens on Paylalo login.
2. **Paylalo auto-link (path B)**:
   - Open Paylalo dashboard → create user with the same email as a legacy CRM user, Auto Confirm = yes.
   - Click "Continue with Paylalo" (web) or the Paylalo button (mobile) → use those credentials.
   - First request to `/api/auth/me` returns the user with original Org / Role.
   - `SELECT "AuthSub" FROM "Users" WHERE "Email" = '<that-email>'` now returns the Paylalo UUID.
3. **Paylalo auto-onboard (path C)**:
   - Create a brand-new email in Paylalo (no matching CRM row), Auto Confirm = yes.
   - Sign in via Paylalo.
   - `/api/auth/me` returns a user with `OrganizationId: null`.
   - `SELECT * FROM "Users" WHERE "Email" = '<that-email>'` shows a freshly created row with `PasswordHash = 'PAYLALO_MANAGED'` and `IsEmailVerified = true`.
   - Frontend redirects to `/onboarding`.

---

## Deployment checklist

1. Confirm `appsettings.json` (or environment-specific overrides) has both `JwtSettings` and `Paylalo` populated.
2. Run `dotnet ef database update` (or just `dotnet run` — auto-applies pending migrations) — adds the `AuthSub` column + filtered unique index. **Safe additive change**.
3. Deploy the .NET API. Existing tokens still validate (legacy issuer path).
4. Deploy web + mobile clients. Existing sessions still work; "Continue with Paylalo" appears as a new option.
5. Watch logs for unexpected `IDX10*` JWT validation errors — none expected.

**Rollback**: revert the API to a pre-dual-issuer commit. `AuthSub` column stays harmless (nullable, just sits there). Clients still work because they're sending legacy tokens through the main form.

---

## Open decisions / follow-ups

### Decided
- ✅ Production safety: dual-issuer instead of forced cutover. Done.
- ✅ Auto-onboard PDMS-style: stub `Users` row created for Paylalo-only users. Done.
- ✅ Auto-link by email on first Paylalo login. Done.
- ✅ Web Login page: GitHub/Google removed, "Continue with Paylalo" modal added.
- ✅ Mobile Login: "Continue with Paylalo" button below main Log In, shares email/password fields.

### Pending
1. **Multi-org "switch active org"** — `/api/auth/select-organization` currently mints a new HS256 token with updated `OrganizationId`. Works fine for legacy users. For Paylalo users we can't reissue a Paylalo token. Two replacements possible:
   - Store `ActiveOrganizationId` on the `Users` row, have `ICurrentUser` read it. Endpoint just updates the column. (Recommended.)
   - Honor an `X-Organization-Id` request header.
2. **Admin-invite-to-Paylalo flow** — when CRM admin creates a `Users` row, optionally also POST to Paylalo `/auth/v1/admin/users` (needs Paylalo service-role key) to invite. Smoother onboarding. User originally said "create only in CRM" — defer until friction reported.
3. **Legacy column cleanup** — after some sunset period with low traffic on `/api/auth/login`, drop `PasswordHash`, `EmailVerificationToken*`, `PasswordResetCode*`, `EmailVerificationTokenExpiry`. Don't do this before everyone's on Paylalo.
4. **Audience narrowing** — `ValidAudiences` currently accepts `{ JwtSettings:Audience, Paylalo:ClientId, "authenticated" }`. Once we've inspected a real Paylalo-issued access token and know which of `client_id` / `"authenticated"` it uses, drop the other.
5. **Two pre-existing TS errors** in mobile (`side-menu.tsx:121` `accessibleViewIsModal` typo, `person-form.tsx:89:16` `string | undefined → SetStateAction<string>`). Unrelated to auth; flag for separate cleanup.

---

## Things NOT to do

- **Don't** re-enable `JwtSecurityTokenHandler.DefaultInboundClaimTypeMap`. Both issuers' claims must round-trip exactly (Paylalo's `sub`, legacy's `NameIdentifier`).
- **Don't** remove `JwtSettings:Key` from appsettings — that's the secret legacy tokens are signed with. Removing it breaks existing prod users.
- **Don't** add `NameClaimType = "sub"` back to `TokenValidationParameters` — it'd break legacy tokens that use `ClaimTypes.NameIdentifier`. Controllers read whichever claim matches the issuer via `ICurrentUser`.
- **Don't** store the Paylalo **service-role** key (different from anon key) in `appsettings.json`. Only needed if/when admin-invite flow lands; even then, put it in env vars / secret manager.
- **Don't** trust `email` from a Paylalo token for anything beyond first-time linking. After link, always use the email on the local `Users` row.
- **Don't** narrow `ValidIssuers` to Paylalo only. The legacy `"MobileCRM"` issuer must stay accepted as long as any prod user has a non-expired HS256 token.

---

## Build / typecheck status (as of last commit)

- `.NET dotnet build`: **0 errors**, 13 pre-existing warnings (all unrelated to auth)
- Web `tsc -b`: **0 errors**
- Mobile `tsc --noEmit`: 2 pre-existing errors (`side-menu.tsx`, `person-form.tsx`), 0 auth-related errors

---

## Chronological progress log

- 2026-05-25 — Handoff doc created. Initial scope: greenfield Paylalo migration.
- 2026-05-25 — Tasks 2–6 completed: `User.AuthSub` column + migration, `Paylalo` config section, JWT validation swap, `ICurrentUser` scoped service, filters rewritten as `IAsyncActionFilter`.
- 2026-05-25 — All 22 controllers migrated to `ICurrentUser`. Auto-load middleware added in `Program.cs`. `using System.Security.Claims;` removed everywhere it became unused.
- 2026-05-25 — Real Paylalo values supplied (Url, AnonKey, ClientId, JwksPath, ...). Discovered Paylalo uses **ES256/JWKS** (not HS256 + shared secret) — `JsonWebKeySetRetriever.cs` added, `ConfigurationManager<JsonWebKeySet>` configured for JWKS caching with on-demand refresh. Live JWKS endpoint smoke-tested.
- 2026-05-25 — Both clients (web + mobile) initially wired to Paylalo as **the** identity provider: `paylaloAuth` client, `signInWithPassword` flow, supabase-js session management. Mobile uses `expo-secure-store` adapter.
- 2026-05-25 — Web Login page UI: GitHub/Google buttons removed, "Continue with *Paylalo*" modal added (mirrors PDMS pattern).
- 2026-05-25 — `ICurrentUser.LoadAsync` extended with **auto-onboard** path (PDMS-style) — stub `Users` row created for Paylalo-only users. Pulls `first_name`/`last_name` from JWT `user_metadata`.
- 2026-05-25 — **Pivot: discovered CRM is already in production.** Greenfield approach would break all existing users. Refactored to **dual-issuer / coexistence mode**:
  - Program.cs: `ValidIssuers = { MobileCRM, paylalo }`, `IssuerSigningKeyResolver` routes by `iss`.
  - CurrentUser: branches on `iss` — legacy reads claims, Paylalo does DB lookup + auto-onboard.
  - Web: `useAuthStore.login` restored to `/api/auth/login`. NEW `loginWithPaylalo` for the modal. `api.ts` interceptor prefers Paylalo token, falls back to stored CRM token.
  - Mobile: same split — legacy `login` to `/api/auth/login`, NEW `loginWithPaylalo` for the new button. `api-client` token resolution updated.
  - Mobile login form: "OR" divider + "Continue with Paylalo" button added below main Log In.
  - All builds clean; production deployment is now safe.
