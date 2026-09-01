---
name: devoperspace
description: Build or extend the CRM "Developer Space" — a web-only, Developer-role-gated section of the app with three surfaces (Audit / Activity log viewer, Background-job monitor, Maintenance-mode toggle with force-logout). Use this skill when adding any of those three surfaces, when adding the Developer role itself, or when extending these screens with new sub-features. Source of truth for the design decisions Ken locked in 2026-06-11.
---

# Developer Space

A new top-level section in `CRMMHIWEB/crmmhiweb` accessible only to users with the **Developer** role. Web only — there is no mobile UI for Developer Space and the mobile `SideMenu` should not link to it. Three first-class surfaces, plus the role itself.

## When to invoke this skill

Trigger this skill when the user asks to:
- Build the Developer Space or any of its three sections.
- Add the Developer role / Developer JWT claim plumbing.
- Add maintenance mode, force-logout, or anything that invalidates active JWTs.
- Surface background-worker status, last-run, or manual trigger UI.
- Build an org-wide audit / activity log viewer that aggregates across entity types (not just per-deal history).

Don't invoke for: per-entity history pages (those already exist and live with their feature), the existing `ConnectionsController` (separate concern — kept in Settings), or Admin/CoAdmin-only admin pages.

## Project layout reminders (locked, do not change)

- API: `MobileCRM/MobileCRM/` — ASP.NET Core 6 (`net6.0`), PostgreSQL via Npgsql on Supabase. Never change `<TargetFramework>`.
- Web: `CRMMHIWEB/crmmhiweb/` — React + Vite + TypeScript, Zustand stores in `src/store/`, services in `src/services/`, pages in `src/pages/`.
- Mobile: `MHIMOBILECRM/` — Expo / React Native. Out of scope for Developer Space.
- The deployed web API is at `https://api-crmmobile.myvancloud.com`. Publish via `dotnet publish -c Release` and upload `bin/Release/net6.0/publish/`.

Every backend query MUST filter by `OrganizationId` (multi-tenancy invariant — see CLAUDE.md). Developer Space is no exception except for the maintenance-mode flag itself if it's modelled as a global toggle rather than per-org.

---

## Foundation: Developer access gate (email-only, no role)

Mandatory before any of the three surfaces ship.

### No Developer role exists

**Locked decision (Ken, 2026-06-11, refined later same day):** Developer Space is gated purely by **email match**. There is NO Developer role, NO new JWT claim, NO change to the existing `Role` claim, and NO change to `RequireAdmin`.

- No "Make Developer" / "Remove Developer" UI anywhere. Do not add it.
- No `Developer` value in any role dropdown.
- No JWT mint override. The user's stored role passes through unchanged — an Admin stays an Admin, a Sales stays a Sales.
- The user's existing JWT already carries an `Email` claim (see CLAUDE.md — "Token carries `NameIdentifier`, `OrganizationId`, `Role`, `Email`, `Name`"). That claim is what the gate reads.
- The developer is also a normal user — they can be Admin or Sales in any org. Their Admin/Sales status is unaffected by Developer-Space access; the two systems are independent.

### Configuration

- New `appsettings.json` section:
  ```json
  "Developer": {
    "EmailAllowlist": ["it@gmail.com"]
  }
  ```
  Use a list (not a single string) so a second developer can be added later without a code change.
- The value is case-insensitive. Trim whitespace. Reject malformed entries silently at startup (log a warning, don't crash).
- Bind via `IConfiguration` in `Program.cs`. Inject as `IOptions<DeveloperOptions>` where needed.
- POCO:
  ```csharp
  public sealed class DeveloperOptions
  {
      public List<string> EmailAllowlist { get; set; } = new();
      public bool IsDeveloper(string? email) =>
          !string.IsNullOrWhiteSpace(email)
          && EmailAllowlist.Any(e => string.Equals(e.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase));
  }
  ```

### Filter

- New file: `Filters/RequireDeveloperAttribute.cs`. Reads the `Email` claim from `context.HttpContext.User`, looks up `IOptions<DeveloperOptions>`, calls `IsDeveloper(email)`. 403 with `{ code: "not_developer" }` when false.
- Decorate every Developer Space controller with `[Authorize]` + `[RequireOrganization]` + `[RequireDeveloper]`.
- Do NOT touch `RequireAdmin`. The developer's JWT might say `Role == Admin` (and that still works for admin endpoints), or it might say `Role == Sales` (in which case admin endpoints stay forbidden). The two filters are orthogonal.

### Front-end gate

- Web reads the email from the auth store: `useAuthStore((s) => s.user?.email)`.
- The Developer-allowed check is computed on the client too, against a `VITE_DEVELOPER_EMAILS` env var (comma-separated, case-insensitive). Mirror the same list as `appsettings.json:Developer:EmailAllowlist` — they have to stay in sync. Document this in the relevant `.env.example`.
- Why a client-side mirror: the sidebar needs to know whether to render the "Developer" entry BEFORE the user clicks anything. Without the mirror, the only way to find out is to hit the API and 403.
- If the API later issues a `is_developer` boolean in the auth response, drop the env var and read that instead.

### Display

- Show a small "DEV" badge next to the user's name in the sidebar / header when the email matches.
- The sidebar "Developer" nav entry renders off the same client-side check.

---

## Feature 1 — Audit / Activity Log viewer

Org-scoped, read-only feed of mutations across entities — NOT a per-entity history page. The viewer answers "what happened in our org today" across opportunities, contacts, connections, reassignments, role grants, and maintenance-mode toggles.

### Data model

There are several existing per-entity history tables already:
- `OpportunityHistory` — deal-level events.
- `ProspectReassignmentHistory` — reassignment audit.
- `OrganizationConnection` row state changes (no dedicated history table, but the connection rows themselves carry status timestamps).

**Two options — pick (a) for v1.**

**(a) Aggregator view (Recommended for v1).** New `IAuditLogService` that UNION-projects rows from the existing per-entity history tables into a common `AuditLogEntry` DTO (`{ id, organizationId, occurredAtUtc, actorUserId, actorName, action, entityType, entityId, entityLabel, metadataJson }`). No new tables required for existing entities. Add a new `DeveloperAuditLog` table for Developer-Space-specific events (role grants, maintenance toggles) since those don't fit any existing history table.

**(b) Single unified table.** Add `AuditLog` table + writers in every service. Cleaner long-term but a bigger lift and risks divergence between AuditLog and the per-entity tables. Defer until v2 if needed.

### API

- New controller: `Controllers/AuditLogController.cs`, route `/api/audit-log`.
- `GET /api/audit-log` — paged, filterable by:
  - `entityType` (multi-select: `Opportunity`, `Person`, `Connection`, `Role`, `Maintenance`)
  - `actorUserId` (multi-select)
  - `fromUtc` / `toUtc`
  - `search` (substring match against `entityLabel` and `metadataJson`)
- Pagination: same `(page, pageSize)` convention as the rest of the API; clamp pageSize ≤ 500. Return shape: `PagedResponse<AuditLogEntry>`.
- Tenant filter is mandatory (`OrganizationId == claim`). No cross-org leakage even though only Developers see this — Developers in org A still must not see org B activity.

### Web

- New page: `src/pages/Developer/AuditLog.tsx`.
- New service: `src/services/auditLogService.ts` mirroring `opportunitiesService.ts` shape.
- New store: `src/store/useAuditLogStore.ts` (zustand). Standard `fetchEntries(page, filters, pageSize)` + state shape `{ entries, total, page, pageSize, totalPages, isLoading, error }`.
- UI: `DataTable` (reuse `@/components/shared/DataTable`) with columns: time (relative + tooltip absolute UTC), actor (avatar + name + DEV badge if applicable), action, entity (clickable link to the entity's detail page if it still exists), summary. Multi-select filter row mirrors the Opportunities page (`MultiSelectFilter` for entityType + actor; date range pickers for from/to; search input).
- Expand-row reveals the raw `metadataJson` — pretty-printed JSON, monospace.

---

## Feature 2 — Background-job monitor

Surfaces every `IHostedService` registered in `Program.cs`. Currently:
- `WeeklyReportBackgroundService` — generates Gemini-backed weekly reports.
- `ConnectionCleanupService` — deletes revoked/expired cross-project connection rows.

Future hosted services should plug in automatically — design for discoverability rather than hardcoding the two known names.

### Approach

Each hosted service writes a heartbeat to a new `BackgroundJobRun` table after every iteration: `{ id, jobName, startedAtUtc, finishedAtUtc, success, message, rowsAffected }`. Existing services emit logs but no structured row — add `IBackgroundJobReporter` (singleton) that any worker can call to record a run.

- New service interface: `Services/Background/IBackgroundJobReporter.cs` with `Task RecordRunAsync(string jobName, DateTime startedAtUtc, DateTime finishedAtUtc, bool success, string? message, int rowsAffected)`.
- Inject into the two existing workers; add a `using` around each iteration's work that records start/end/outcome. Failures are recorded with `success=false` and the exception message (truncated to ~1KB).
- Manual trigger: a `[HttpPost("/api/dev/jobs/{jobName}/run")]` endpoint that resolves the named `IHostedService` and invokes its core method out-of-band. Keep the implementation defensive — never throw inside the manual trigger; capture and surface failures via the audit log.

### API

- `GET /api/dev/jobs` — list of registered hosted services with their last `BackgroundJobRun` (latest row per `jobName`).
- `GET /api/dev/jobs/{jobName}/runs?page=&pageSize=` — paged run history for one job.
- `POST /api/dev/jobs/{jobName}/run` — manual trigger. Returns 202 Accepted + a `BackgroundJobRun.Id` the client can poll.

All three behind `[RequireDeveloper]`. Write a `Role: 'Maintenance'` audit-log entry on every manual trigger.

### Web

- `src/pages/Developer/JobsMonitor.tsx`.
- Two-column layout: left list of jobs (name + status pill + last-run timestamp), right detail pane with the 50 most-recent runs (start, duration, success/failure, rowsAffected, message). "Run now" button at the top of the detail pane (confirmation dialog).
- Status pill colors match the existing `STATUS_COLOR` palette (Open=blue, Won=teal, Lost=red) but remapped: Success=teal (`#1f8eaa`), Failed=red (`#E11D48`), Running=blue (`#2563EB`), Stale=amber.

---

## Feature 3 — Maintenance mode + force-logout

The killer feature Ken specifically called out. When a Developer flips maintenance mode on, all non-Developer JWTs become invalid immediately and new non-Developer logins are blocked until they flip it off. Developers themselves retain access (otherwise they couldn't turn it off).

### Data model

New table `MaintenanceMode` — single row keyed by `OrganizationId` (per-org maintenance, not global; lets one org test a deploy without taking down everyone).

```
MaintenanceMode {
  OrganizationId  int  (PK, FK → Organization)
  IsEnabled       bool
  EnabledAtUtc    DateTime?     // when the current window started
  ScheduledEndUtc DateTime?     // null = "until manually disabled"
  Message         string?       // shown on the user-facing block screen
  EnabledByUserId int?
  UpdatedAtUtc    DateTime
}
```

Migration name suggestion: `AddMaintenanceMode`.

### Force-logout mechanism

JWTs cannot be "deleted" — they're stateless. To force-logout, the API needs a server-side check that says "this JWT is older than the current invalidation cutoff, reject."

Implementation: add a `TokenInvalidationCutoffUtc` column to `Organization`. Every authenticated request runs through new middleware (after the JWT bearer middleware) that:
1. Reads the JWT's `iat` (issued-at) claim.
2. Looks up the caller's org's `TokenInvalidationCutoffUtc`.
3. If `iat < cutoff`, the JWT is stale. Return 401 with `{ code: "session_invalidated", message: "Your session ended. Please sign in again." }`. **Exempt the developer** by checking the JWT's `Email` claim against `DeveloperOptions.IsDeveloper(email)` — so the developer keeps working through the cutoff and can turn maintenance back off.

When `IsEnabled` flips to true:
1. Set `TokenInvalidationCutoffUtc = DateTime.UtcNow` on the org row.
2. Set `IsEnabled = true` on `MaintenanceMode`.
3. Write a Maintenance-type audit log entry.

When `IsEnabled` flips to false:
1. Leave `TokenInvalidationCutoffUtc` alone (don't lower it — users still need to re-login from the cutoff).
2. Set `IsEnabled = false`, clear `ScheduledEndUtc`.
3. Audit log.

### Login gate

Modify `AuthController.Login` (or wherever the JWT is minted): if the caller's org has `MaintenanceMode.IsEnabled == true` AND `DeveloperOptions.IsDeveloper(email) == false`, refuse with 503 `{ code: "maintenance", message: MaintenanceMode.Message ?? "System under maintenance." }`. The developer (email-matched) still gets a valid JWT during maintenance.

### Scheduled end

If `ScheduledEndUtc` is set, a hosted service (`MaintenanceWatchdogService`) polls every minute; when `DateTime.UtcNow >= ScheduledEndUtc`, it flips `IsEnabled = false`. Register alongside the other hosted services in `Program.cs`.

### Client behavior

- Web `src/services/api.ts` axios interceptor: on a 401 with `code: "session_invalidated"` or a 503 with `code: "maintenance"`, clear the auth store, show a fullscreen `MaintenancePage`, and refuse all further requests until reload. The page shows `MaintenanceMode.Message` plus "Try again in N min" if `ScheduledEndUtc` is in the response.
- Mobile clients see the same 503 — they should display a similar message but no Developer Space UI. The existing axios interceptor in `MHIMOBILECRM/src/services/api-client.ts` needs the same 401/503 handling.

### Web UI

- `src/pages/Developer/MaintenanceMode.tsx`.
- Big toggle (off/on) with a confirmation dialog that lists exactly how many active non-Developer sessions will be killed (count from the latest JWT-iat heuristic — approximate; OK).
- Optional schedule picker: "Disable automatically at" (date + time, local timezone, sent as UTC).
- Optional message textarea (max 280 chars; rendered on the block screen).
- Below the toggle: history of past maintenance windows (start, end, who flipped, message) — driven by the audit log query filtered to entityType=Maintenance.

---

## Routing & navigation

- New route group: `/developer/*`.
- Sidebar: a single "Developer" entry at the bottom of the nav, only rendered when the user's email is in the developer allowlist (the client-side `VITE_DEVELOPER_EMAILS` mirror, see Foundation section). Icon: `Terminal` from lucide-react (or `Code` — pick the one not already used).
- Within `/developer/`, three subpages:
  - `/developer/audit-log`
  - `/developer/jobs`
  - `/developer/maintenance`
- Default redirect from `/developer` → `/developer/audit-log` (the surface a Developer is most likely to need at any given moment).

Implement the layout as `src/pages/Developer/DeveloperLayout.tsx` with a tab bar across the top. Reuse the existing tab style from `Opportunities.tsx` so it feels native to the app.

---

## Design conventions to follow

These are non-negotiable — straying creates churn for the next session.

1. **Tenant scoping.** Every backend query filters by `OrganizationId` from the JWT claim. The single global exception is the JWT-invalidation middleware that reads the org row to find the cutoff (still org-scoped, just one extra round-trip).
2. **Error mapping.** `InvalidOperationException` → 400 (or 409 when message contains "already exists"). `UnauthorizedAccessException` → 400. `KeyNotFoundException` → 404. Match `OpportunitiesController` exception handling exactly.
3. **Pagination.** Repository methods return `(List<T> items, int totalCount)`. Services wrap in `DTOs/Common/PagedResponse.cs`. List endpoints accept `page` (default 1) and `pageSize` (default 20, clamp 1–500).
4. **Timestamps.** Always `DateTime.UtcNow` on `*AtUtc` columns. The web renders relative time but stores absolute UTC.
5. **DI lifetimes.** Everything `AddScoped` in `Program.cs`. `IBackgroundJobReporter` is the exception — register as `AddSingleton` since hosted services need it across scopes.
6. **EF Core.** Entity config in `Data/AppDbContext.cs` via Fluent API. Add `HasIndex` for any column the new viewer filters by — at minimum `(OrganizationId, OccurredAtUtc)` on `AuditLogEntry` rows, `(JobName, StartedAtUtc)` on `BackgroundJobRun`.
7. **JWT.** Do not re-enable claim mapping. `Program.cs` clears `JwtSecurityTokenHandler.DefaultInbound/OutboundClaimTypeMap` and sets `MapInboundClaims = false` — keep it that way or `User.FindFirst(ClaimTypes.NameIdentifier)` silently breaks.
8. **No automatic ownership changes.** The Developer Space is read-mostly; manual triggers are explicit user actions. Never reintroduce background workers that mutate ownership of contacts or deals (see MEMBER_PERFORMANCE_HANDOFF.md 2026-06-10).

---

## Sequencing (suggested order of work)

1. **Developer access gate** — foundation; everything else depends on it. Concrete steps:
   - `DeveloperOptions.cs` POCO + `services.Configure<DeveloperOptions>(...)` in `Program.cs`.
   - `appsettings.json` adds `Developer:EmailAllowlist`.
   - `Filters/RequireDeveloperAttribute.cs` (reads `Email` claim, not `Role`).
   - Web `.env` adds `VITE_DEVELOPER_EMAILS`. Sidebar entry + DEV badge gated on it.
   - `DeveloperLayout.tsx` shell with the three (empty) tabs. Smoke-test the navigation works while logged in as `it@gmail.com`.
2. **Maintenance mode** — most user-impactful; ship it next so Ken can actually use the kill switch.
3. **Background-job monitor** — small surface, mostly read; nice quick win after maintenance.
4. **Audit log** — last because it's the most data-modeling work (the UNION approach across history tables is non-trivial).

Each step is its own PR / handoff section. Keep MEMBER_PERFORMANCE_HANDOFF.md and the other *_HANDOFF.md docs in this repo as the model — one section per session with clear "Files touched" and "Build status" subsections.

---

## Open questions to raise with Ken when you start work

- **Maintenance scope: per-org or global?** Spec above says per-org (one column on the `Organization` row). Confirm before building.
- **Audit log retention.** No retention policy specified — start with infinite, add a janitor later if the table grows.
- **Manual job-trigger safety.** Should `POST /api/dev/jobs/{jobName}/run` queue (return 202) or run inline (return 200 with the BackgroundJobRun row)? Spec above says 202; inline is fine for fast jobs but ConnectionCleanup can run for several seconds.
- **Naming.** "Developer Space" is the working name from Ken. Confirm the user-facing label before the sidebar entry ships.

### Resolved decisions (do not relitigate)

- **No Developer role exists.** The gate is the JWT `Email` claim matched against `DeveloperOptions.EmailAllowlist`. No new role, no new claim, no JWT mint override, no `RequireAdmin` change. (Ken, 2026-06-11, refined later same day.)
- **Developer access is platform-scoped, not org-scoped.** The email allowlist is global — `it@gmail.com` opens Developer Space in every org they sign into. (Ken, 2026-06-11.)
- **Developer access is not grantable.** No UI to assign it; no API endpoint to assign it. The only way to add a developer is editing `appsettings.json:Developer:EmailAllowlist` and redeploying. (Ken, 2026-06-11.)
