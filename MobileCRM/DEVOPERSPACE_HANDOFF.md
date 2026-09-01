# Developer Space Handoff

> ⚠️ **Largely superseded by the Super Admin space (2026-08-07).** See
> [`SUPERADMIN_HANDOFF.md`](./SUPERADMIN_HANDOFF.md) before building anything
> from this document.
>
> - **Access gate — superseded.** This doc locked an *email allowlist* with
>   explicitly no role and no DB column. That was replaced by a
>   `Users.IsSuperAdmin` column checked against the database, because the role
>   must be revocable without a redeploy and must work under both JWT issuers
>   (an allowlist keyed off the `Email` claim was fine, but a claim-based
>   *authorization* decision is not — see the handoff's two-issuer section).
>   `Developer:EmailAllowlist` was never added to `appsettings.json`;
>   `SuperAdmin:BootstrapEmails` exists instead.
> - **Background-job monitor — built**, as `/super-admin/jobs`. All five workers
>   report heartbeats.
> - **Maintenance mode + force-logout — built**, as `/super-admin/maintenance`,
>   but **platform-wide rather than per-org** (a partial lockout would leave the
>   cross-org connection/trading features half-live). The `iat`-vs-cutoff
>   force-logout mechanism described below was implemented essentially as
>   specified, on `Users.SessionsInvalidAfterUtc` rather than on `Organization`.
> - **Audit / activity log viewer over business entities — NOT built.** The
>   Super Admin audit log covers super-admin actions only, not opportunities,
>   contacts, connections, or reassignments. This is the one item from this spec
>   still genuinely outstanding.
>
> Nothing from this document was ever implemented under its own name, so there
> is no Developer-Space code to unwind.

**Date:** 2026-06-11
**Status:** Spec locked, never implemented. Superseded 2026-08-07 — see note above.

## Route

### Skill spec
`C:\Users\Ken\Documents\MyvanHoldingsIncAPI\MobileCRM\.claude\skills\devoperspace.md` — full design doc invokable as `/devoperspace`. All architectural decisions, file paths, conventions, and sequencing live there. This handoff documents the meta-setup; the skill documents the build.

### Web target
`C:\Users\Ken\Documents\MyvanHoldingsIncAPI\CRMMHIWEB\crmmhiweb` — Developer Space is web-only. Three pages will live under `src/pages/Developer/`.

### API target
`C:\Users\Ken\Documents\MyvanHoldingsIncAPI\MobileCRM\MobileCRM\` — new controller(s), middleware, filter, hosted services, and migrations.

---

## What was decided this session

Ken locked four design questions via AskUserQuestion, then corrected the Developer-role decision in a follow-up. The corrected design is final.

### 1. Skill location
Project-level `.claude/skills/devoperspace.md` (not user-level). The skill is CRM-specific.

### 2. Feature set
Three surfaces, sequenced in the skill in this order:
1. **Audit / activity log viewer** — org-scoped read-only feed across opportunities, contacts, connections, reassignments, role grants, and maintenance toggles.
2. **Background-job monitor** — `WeeklyReportBackgroundService` and `ConnectionCleanupService` get heartbeat rows + manual-trigger endpoint + run-history view.
3. **Maintenance mode + force-logout** — the marquee feature. Per-org toggle that invalidates non-Developer JWTs and blocks non-Developer logins until disabled.

### 3. Access — **email-only gate, NO Developer role**

Ken refined this twice during the session. Final design:

- **No Developer role exists.** No new JWT claim. No JWT mint override. No `RequireAdmin` change.
- The gate reads the existing `Email` JWT claim against `appsettings.json:Developer:EmailAllowlist`.
- Initial allowlist: `["it@gmail.com"]`. List shape (not single string) so a second developer can be added later without code change.
- **No UI to grant or revoke.** No "Make Developer" button. No `Developer` option in any role dropdown. Adding a developer = edit `appsettings.json` + redeploy.
- The user's stored `Role` passes through unchanged. The developer can be Admin, Sales, or anything else — those gates work independently from Developer Space access.
- New file `Filters/RequireDeveloperAttribute.cs` reads the `Email` claim, looks up `IOptions<DeveloperOptions>`, calls `IsDeveloper(email)`. Returns 403 `{ code: "not_developer" }` when false.
- Web has a parallel client-side check via `VITE_DEVELOPER_EMAILS` env var (kept in sync with the backend allowlist) so the sidebar can render the Developer entry before the user clicks anything.
- Developer access is **platform-scoped** — same email = developer in every org they sign into.

### 4. Platforms
Web only. Mobile gets the 503/401 maintenance interceptor for lockout, but no Developer Space nav, no audit log viewer, no job monitor.

---

## Force-logout mechanism (locked design)

JWTs are stateless — can't be "deleted." The skill specifies a server-side cutoff approach:

- New column on `Organization`: `TokenInvalidationCutoffUtc DateTime?`.
- New middleware (after JWT bearer): for every authenticated request, compare the JWT's `iat` claim to the caller's org cutoff. If `iat < cutoff` AND `DeveloperOptions.IsDeveloper(email) == false`, return 401 `{ code: "session_invalidated" }`.
- When maintenance flips ON: set `TokenInvalidationCutoffUtc = DateTime.UtcNow`. All in-flight non-Developer sessions die on next request.
- When maintenance flips OFF: leave the cutoff alone (users still need to re-login from that moment forward).
- Login gate: `AuthController.Login` refuses callers with `DeveloperOptions.IsDeveloper(email) == false` while `MaintenanceMode.IsEnabled == true`, returning 503 `{ code: "maintenance" }`.
- `MaintenanceWatchdogService` (new `IHostedService`) polls every minute and flips off when `ScheduledEndUtc <= now`.

Client behavior on `code: "session_invalidated"` or `code: "maintenance"`: clear auth store, show fullscreen `MaintenancePage`, refuse further requests until reload. Same handler needed in mobile `api-client.ts` for the lockout to work end-to-end.

---

## Supabase MCP server

Registered at `.mcp.json` (repo root, alongside `CLAUDE.md` and `.claude/`):
```json
{
  "mcpServers": {
    "supabase": {
      "type": "http",
      "url": "https://mcp.supabase.com/mcp?project_ref=tvqqqcqvzlnfmztxvkrv"
    }
  }
}
```

`project_ref=tvqqqcqvzlnfmztxvkrv` is the CRM's Supabase project (separate from PDMS's `fhovwwwsxsgeeabfsyxs`, see CROSS_PROJECT_CONNECTION_HANDOFF.md).

### Authenticate (Ken)

In a regular Windows terminal (not the IDE extension), from `C:\Users\Ken\Documents\MyvanHoldingsIncAPI\MobileCRM`:
```
claude /mcp
```
Select `supabase` → Authenticate → finish OAuth in the browser → close the tab. After that the Supabase MCP tools are available to any Claude Code session in this project.

Authentication is **interactive** — it cannot be run from inside this IDE session. If it appears not to work, the cause is almost always running it from the IDE rather than a standalone terminal.

### Optional — Supabase agent-skills bundle

```
npx skills add supabase/agent-skills
```

Run from the repo root if you want Supabase's curated skill set installed alongside `devoperspace.md`. Skip if you'd rather keep the skills folder lean — `devoperspace.md` doesn't depend on it.

---

## Build status

Nothing built this session — spec-only work.

- API code: untouched (compiles clean as of the prior session's `dotnet publish`).
- Web code: untouched (same).
- Mobile code: untouched (same).

The contact-filter work that overlapped this session is documented in `MEMBER_PERFORMANCE_HANDOFF.md` — see the 2026-06-11 feature section there. Build / typecheck status for that work is captured in the same doc.

---

## Files touched

```
MobileCRM/
  .mcp.json                                NEW — Supabase MCP server (HTTP transport)
  .claude/skills/devoperspace.md           NEW — full Developer Space design + invocation prompt
  MobileCRM/DEVOPERSPACE_HANDOFF.md        NEW — this file
```

---

## Suggested next session

Start with the **email-only access gate** (sequencing step 1 in `devoperspace.md`):

1. `appsettings.json` — add `Developer:EmailAllowlist`.
2. `DeveloperOptions.cs` POCO with `IsDeveloper(email)` helper + `services.Configure<DeveloperOptions>(...)` in `Program.cs`.
3. `Filters/RequireDeveloperAttribute.cs` — reads the `Email` JWT claim, calls `IsDeveloper`, returns 403 `{ code: "not_developer" }` when false. Does **not** check `Role`. Does **not** modify `RequireAdmin`.
4. Web `.env` — add `VITE_DEVELOPER_EMAILS=it@gmail.com` (case-insensitive, comma-separated). Document in `.env.example`. Keep in sync with `appsettings.json`.
5. Web sidebar — render the "Developer" nav entry when the logged-in user's email is in `VITE_DEVELOPER_EMAILS`. Small "DEV" badge next to their name in the header.
6. `src/pages/Developer/DeveloperLayout.tsx` shell with three (empty) tabs (Audit Log / Jobs / Maintenance). Smoke-test navigation while logged in as `it@gmail.com`.

After that lands, build maintenance mode (step 2). Audit log and job monitor follow.

Open questions to surface at session start (also captured in the skill file):

- Maintenance scope per-org or global? (Spec says per-org.)
- Audit log retention policy?
- Manual job-trigger 202 vs 200?
- Final user-facing label for "Developer Space"?
