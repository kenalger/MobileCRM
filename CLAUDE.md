# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Layout

Solution root: `MobileCRM.sln` (at repo root). The single project lives one directory down: `MobileCRM/MobileCRM.csproj`. All source, `appsettings.json`, and migrations are under `MobileCRM/MobileCRM/` — run `dotnet` commands from that directory (or pass `--project MobileCRM/MobileCRM`).

## Common Commands

From `MobileCRM/MobileCRM/`:

```bash
dotnet build                                 # build
dotnet run                                   # run API (Swagger mounted in Development)
dotnet ef migrations add <Name>              # add a migration after editing entities / AppDbContext
dotnet ef database update                    # apply pending migrations manually
dotnet ef migrations remove                  # drop the last (unapplied) migration
```

There is no test project in the repo. `dotnet run` auto-applies pending migrations at startup via `db.Database.Migrate()` in `Program.cs`, so you rarely need `database update` manually.

Target framework: **.NET 6.0** (`net6.0`). Nullable reference types and implicit usings are enabled.

> ⚠️ **DO NOT CHANGE THE TARGET FRAMEWORK.** This project must stay on `net6.0` — do not upgrade to `net7.0`, `net8.0`, `net9.0`, or anything else. Do not edit `<TargetFramework>` in `MobileCRM.csproj`. Do not bump `Microsoft.AspNetCore.*`, `Microsoft.EntityFrameworkCore.*`, or `Npgsql.EntityFrameworkCore.PostgreSQL` to a major version that drops net6 support. If a NuGet warning suggests upgrading the TFM, suppress it (`<SuppressTfmSupportBuildWarnings>true</SuppressTfmSupportBuildWarnings>`) — do not act on it. Stale `bin/Debug/net8.0` or `obj/Debug/net8.0` folders may exist from older attempts; ignore them (they can be deleted manually) but do not "fix" them by changing the TFM.

## High-Level Architecture

ASP.NET Core 6 Web API, strictly layered: **Controller → Service → Repository → EF Core (AppDbContext) → PostgreSQL (Supabase)**. Mobile clients (React Native) are the intended consumer; CORS is wide-open (`AllowAll`) for dev.

### Multi-tenancy is a hard invariant
Every domain row carries an `OrganizationId`. The `OrganizationId` is embedded in the JWT as a claim and **every repository query must filter by it**. There is no global row-level security — tenant isolation lives entirely in the query layer. When adding new endpoints/queries, always extract `orgId` from claims and filter.

**One deliberate exception:** `Repositories/SuperAdminRepository.cs` does not filter by `OrganizationId` — the Super Admin space exists to monitor accounts and organizations *across* tenants. It is gated by `[RequireSuperAdmin]` and is scoped to accounts/organizations only (no business data). It carries a loud comment saying so. Do not "fix" it, and do not copy the pattern anywhere else.

### Auth / claims pipeline
- JWT bearer auth (HS256), secret in `JwtSettings:Key`. Token carries `NameIdentifier` (userId), `OrganizationId`, `Role`, `Email`, `Name`.
- `Program.cs` **clears `JwtSecurityTokenHandler.DefaultInbound/OutboundClaimTypeMap`** and sets `MapInboundClaims = false`. Do not re-enable claim mapping — it silently breaks `User.FindFirst(ClaimTypes.NameIdentifier)` and makes `GetUserId()`/`GetOrgId()` return `0`.
- Controllers read claims via tiny private helpers (`GetUserId()`, `GetOrgId()`) that `int.TryParse` the claim — duplicated in each controller on purpose; follow the same pattern.
- Two custom action filters layered on `[Authorize]`:
  - `[RequireOrganization]` — 403 if `OrganizationId` claim is missing/zero (user hasn't created or joined an org yet).
  - `[RequireAdmin]` — 403 if `Role` claim is not `Admin` or `CoAdmin`.
  - `[RequireSuperAdmin]` — 403 if `Users.IsSuperAdmin` is false. Reads the **database, not the claim** (there are two token issuers, and tokens live 7 days). Deliberately does *not* imply `[RequireOrganization]`.
- `Middleware/SessionInvalidationMiddleware.cs` runs between `UseAuthentication()` and `UseAuthorization()`. It 401s disabled/suspended accounts and tokens issued before `Users.SessionsInvalidAfterUtc`, 503s non-super-admins during maintenance, and refreshes `LastSeenAtUtc` (throttled to once per 15 min). Keep that ordering.
- Org switching: when a user creates/joins an org, issue a **new JWT** with the updated `OrganizationId` — do not mutate the existing token client-side.

### Super Admin space
Platform-wide operator surface at `/api/super-admin` (API) and `/super-admin/*` (web). **Monitor and disable, never destroy:** the controller has 7 `GET` + 11 `POST` endpoints and **no `DELETE`/`PUT`/`PATCH`** — the absence of the verbs *is* the security control, not a convention. Do not add them, and do not add impersonation or user/org deletion (both explicitly declined). Super admins are seeded via `SuperAdmin:BootstrapEmails` (grant-only, runs every boot, never demotes). Full detail in `MobileCRM/SUPERADMIN_HANDOFF.md`.

### Database / EF Core
- PostgreSQL via Npgsql, hosted on Supabase. The connection string in `Program.cs` is **appended with `;Command Timeout=60;Keepalive=60;No Reset On Close=true`** — this is required for the Supabase pooler (PgBouncer/Supavisor). Do not remove these; do not enable implicit prepared statements.
- All entity configuration lives in `Data/AppDbContext.cs` via Fluent API (indexes, cascade behaviors, precision, unique constraints). Prefer editing this over data annotations on models when adding relationships or composite indexes.
- Mixed key types by design: `User`, `Organization`, `Activity`, `Source`, `SalesStage` use `int` PKs; `Person`, `Opportunity`, `Itinerary`, `Task_Itinerary`, `Notification` use `Guid`. Match the existing convention when adding entities.
- Historical column name: `Activity.OpportunityId` is mapped to column `DealId` (`HasColumnName("DealId")`) — older migrations used "Deal" terminology. Keep the mapping when touching this entity.
- **`Activity` carries its own `OrganizationId`** (since 2026-08-12). `Activity.OpportunityId` is **nullable** — an activity can be logged against a contact that has no deal yet. Never scope activity queries by joining through `Opportunity` for the tenant key: that compiles fine but silently drops every contact-level row. Filter `Activity.OrganizationId` directly. `Activity.PersonId` is denormalized (stamped from the deal on deal activities) and a check constraint enforces that at least one of `DealId` / `PersonId` is set.
- A deal's activity timeline is a **read-time union**: the deal's own activities plus the contact's deal-less ones (`ActivityRepository.GetByOpportunityIdAsync`). Contact activities are never re-parented or copied to a deal — that would misattribute history on the second deal for a contact and double-count in every aggregate. The same union is applied in `NotificationService` (NoActivity), `ClaudeService`, `WeeklyReportService` (inactive deals), `DashboardService.GetStaleDealsAsync`, and `OpportunityRepository.GetIdleOpenDealsForOwnersAsync` — keep them consistent.
- KPI attainment (`ActivityKpiService.GetReportAsync`) deliberately does **not** join `Opportunity`; it keys off org + rep + type + Manila-month window, which is why contact-level activities are credited automatically.
- `Task` entity is named `Task_Itinerary` in code to avoid colliding with `System.Threading.Tasks.Task`. DbSet is `TaskItineraries`.

### DI lifetimes
Everything is `AddScoped` (see `Program.cs`). Two `HttpClient` factories are registered by name: `"Anthropic"` (Claude) and `"Gemini"`. Two `IHostedService` background workers run:
- `WeeklyReportBackgroundService` — generates AI weekly reports via Gemini on the `WeeklyReport:DayOfWeek` / `HourUtc` schedule.
- `ConnectionCleanupService` — janitor that deletes revoked/expired cross-project connection rows after a retention window.

There is **no automatic reassign/release of deals or contacts** — the old `ProspectAutoReassignService` / `ProspectAutoReleaseService` workers were removed (2026-06-10). Ownership only changes via the manual Reassign / Release / Claim endpoints. Do not reintroduce automatic ownership changes.

### External integrations
- **Anthropic Claude** (`claude-sonnet-4-6`) — `ClaudeService` builds CRM-context prompts for summarize / draft-email / lead-score / chat.
- **Gemini** (`gemini-2.0-flash`) — used by the weekly report service.
- **Firebase Admin SDK** — FCM push. Initialized only if `Firebase:ServiceAccountKeyPath` exists on disk. `FirebaseEmailService` writes to a Firestore `mail` collection (Firebase Extensions trigger the actual send).
- **OneSignal** and **Expo** push services also exist alongside FCM.
- **MailKit** over Gmail SMTP for transactional email (verification, password reset).

### Error handling
- A global `UseExceptionHandler` in `Program.cs` catches unhandled exceptions, logs them, and returns JSON 500 responses — it is registered **after `UseCors`** on purpose so CORS headers are present on error responses. Keep that ordering.
- Controllers use try/catch with specific exception→status mapping: `InvalidOperationException` → 400 (or 409 when message contains "already exists"), `UnauthorizedAccessException` → 400, `KeyNotFoundException` → 404.

### Pagination convention
Repository list methods return `(List<T> items, int totalCount)` tuples. Services wrap them in `DTOs/Common/PagedResponse.cs`. List endpoints accept `page` (default 1) and `pageSize` (default 20, clamp 1–100) query params.

## Conventions When Adding Features

- Add a new entity → model in `Models/`, DbSet + Fluent config in `AppDbContext.cs`, then `dotnet ef migrations add <Name>`.
- New endpoint set → interface+impl in `Services/` and `Repositories/`, register both as `AddScoped` in `Program.cs`, controller in `Controllers/` decorated with `[Authorize]` + `[RequireOrganization]` (and `[RequireAdmin]` for admin-only).
- All tenant-scoped queries: filter by `OrganizationId` first, then apply search/status/owner filters.
- Timestamps are `DateTime.UtcNow` on the `*AtUtc` properties — always UTC, never local time.

## Notes for Editing

- `appsettings.json` in this repo currently contains real-looking secrets (Supabase password, SMTP app password, Gemini API key). Treat them as sensitive and do not copy into commits, logs, or new files.
- Swagger UI is only mounted when `ASPNETCORE_ENVIRONMENT=Development`.
- `README.md` under `MobileCRM/MobileCRM/README.md` is a long narrative/interview doc — useful background but partly out of date (it describes SQL Server and 13 controllers; the project is on PostgreSQL with 17+ controllers). Trust the code over the README when they conflict.
