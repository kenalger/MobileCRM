# Member Performance, Owner Display & Deal Reassign Handoff

**Date:** 2026-06-02
**Last updated:** 2026-06-25
**Status:** Code complete across backend + web + mobile. Restart API and reload clients to exercise.

---

## Route

### location of web files
C:\Users\Ken\Documents\MyvanHoldingsIncAPI\CRMMHIWEB\crmmhiweb

### location of mobile files
C:\Users\Ken\Documents\MyvanHoldingsIncAPI\MHIMOBILECRM

---

## 2026-06-10 update — automatic reassign/release REMOVED

Ken asked to remove all *automatic* ownership changes on deals and contacts. Ownership now only changes through explicit user actions (Reassign / Release / Claim).

**What was removed (backend `MobileCRM`):**
- `Services/ProspectAutoReassignService.cs` — old worker that reassigned overdue prospects to the top seller. (Was already deleted in a prior session.)
- `Services/ProspectAutoReleaseService.cs` — its replacement, which auto-released overdue deals (`ExpectedCloseDateUtc` passed) into the org claim pool. Deleted this session, along with its `AddHostedService` registration in `Program.cs`. No `ProspectAutoRelease:*` keys existed in `appsettings.json`, so no config cleanup needed.
- `ConnectionCleanupService.cs` XML doc no longer cross-references the deleted service.

**What was deliberately KEPT:**
- Manual **Release to org** / **Claim** / **Reassign** on deals — all unchanged.
- The `AutoReleased` notification-type rendering in mobile `notifications-screen.tsx` and the `"DealReleased"` history rows — production data already contains these; the display code stays so old notifications/history still render.
- `ProspectReassignmentHistory` and all reassignment-history surfaces.

**Release scope decision (Ken, 2026-06-10):** the Release feature is intended for **deals only**, not contacts. However, the contacts release UI is already in production, so it is left as-is for now — do NOT extend it, but also do NOT remove:
- Web: `src/pages/Contacts/components/ReassignContactModal.tsx` — the "Release contact (no owner)" option.
- Mobile: `src/features/people/components/person-detail-screen.tsx` — the "Release (make unowned)" button in the reassign sheet.
When contacts release is eventually retired, those are the two surfaces to touch (contact "release" is just `newOwnerUserId = null` through the reassign endpoint — there is no `IsReleased` flag on `Person`).

**Web text touched this session:**
- `src/pages/Opportunities/Opportunities.tsx` — Released-tab comment no longer mentions the auto-release rule.
- `src/pages/Settings/Settings.tsx` — Workspace ComingSoonCard description no longer lists "prospect auto-release threshold".

---

## 2026-06-11 follow-up — mobile copy sync + full audit

Re-audited API, web, and mobile to confirm no auto-reassign/auto-release trigger survives anywhere. Result: all clear. Ownership on contacts AND deals only changes through explicit user actions (manual Reassign / Release / Claim endpoints).

**One stale string found and fixed:**
- `MHIMOBILECRM/app/settings/workspace.tsx:126` — `ComingSoonCard` description still listed `"prospect auto-reassign threshold"` in the Phase 2 feature blurb. Removed to match the web copy in `CRMMHIWEB/crmmhiweb/src/pages/Settings/Settings.tsx:765`. The two strings are now identical: `"Org name, logo, currency, timezone, weekly report schedule, business hours. Lands in Phase 2."`

**Verified-clean surfaces (no action needed):**
- **API:** Only two hosted services registered in `Program.cs` — `WeeklyReportBackgroundService` (read-only over `OwnerUserId`) and `ConnectionCleanupService` (no ownership refs). No `ProspectAuto*` files. `PeopleService.ReassignAsync` (`Services/PeopleService.cs:112`) is the only writer to `Person.OwnerUserId` and is only invoked from the explicit `POST /api/people/{id}/reassign` route.
- **Web:** Zero matches for `auto-reassign` / `auto-release` anywhere in `CRMMHIWEB/crmmhiweb/src`.
- **Mobile:** The remaining `'AutoReleased'` matches in `MHIMOBILECRM/src/features/notifications/components/notifications-screen.tsx:36,45` are the **display label** for historical "Deal Released" notifications already in production data — they render an icon + title and trigger nothing. Keep as-is (matches the 2026-06-10 decision).

**Scope clarification from Ken (2026-06-11):** "just remove the auto reassign and auto release. meaning no more trigger auto release or reassign." Manual reassign/release UI on contacts (web `ReassignContactModal`, mobile `person-detail-screen` release button) was NOT touched and remains intact per the 2026-06-10 decision.

---

## 2026-06-11 fix — released deals leaking into My Deals + list perf

Ken: *"why is it displaying on the my deals? it should only be on the release tab. also make it load faster."* Two bugs in one repo method.

### Bug 1 — leak into My Deals (and All Deals)

`OpportunityRepository.GetPagedAsync` used to OR `IsReleased` into the owner predicate:
```csharp
query = includeReleased
    ? query.Where(d => d.OwnerUserId == ownerUserId.Value || d.IsReleased)
    : query.Where(d => d.OwnerUserId == ownerUserId.Value);
```
…which meant My Deals showed *owned-by-me OR released*. The original intent was "show sellers the claim pool alongside their own work" — Ken explicitly retired that decision. Released deals now live exclusively on the Released tab.

**New filter precedence (`Repositories/OpportunityRepository.cs:42-53`):**
```csharp
if (releasedOnly)
    query = query.Where(d => d.IsReleased);
else
{
    query = query.Where(d => !d.IsReleased);
    if (ownerUserId.HasValue)
        query = query.Where(d => d.OwnerUserId == ownerUserId.Value);
}
```
- `releasedOnly=true` → only released deals, org-wide (owner filter ignored — Released tab is shared across the org).
- otherwise → `!IsReleased` is enforced, owner filter applies when supplied.

Net effect: My Deals = `OrgId == X AND OwnerUserId == me AND !IsReleased`. All Deals = `OrgId == X AND !IsReleased`. Released = `OrgId == X AND IsReleased`. Each tab is mutually exclusive.

**`includeReleased` parameter removed.** It was the only consumer of the OR branch and is no longer meaningful. Stripped from `IOpportunityRepository.GetPagedAsync`, `IOpportunityService.GetPagedAsync`, `OpportunityService.GetPagedAsync`, and the three call sites in `OpportunitiesController` (`/by-organization`, `/by-user`, `/by-organization-and-user`). Controller XML comments rewritten to describe the new tab semantics.

### Bug 2 — list endpoint loaded every filtered row before paginating

The repo method had this gem at `OpportunityRepository.cs:83-91` (old line numbers):
```csharp
// Use in-memory pagination — SQL Server 2008 does not support OFFSET...FETCH
var ordered = await query.Include(...).OrderByDescending(...).ToListAsync();
var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
```
The comment was **stale** — this project is PostgreSQL on Supabase (see `Program.cs` connection string, CLAUDE.md). PostgreSQL has always supported `LIMIT/OFFSET`, and EF Core 6 + Npgsql translate `Skip/Take` to it natively. The in-memory pagination was hauling the entire filtered set across the wire on every page request, then throwing away all but ~20 rows.

**Fix (`OpportunityRepository.cs:56-67`):**
- `Skip`/`Take` moved before `ToListAsync()` → generates `LIMIT n OFFSET m` SQL.
- Added `.AsNoTracking()` at the top of the chain → no change-tracker overhead for read-only DTO listings.
- Added `.AsSplitQuery()` after the includes → the `OpportunityItems` collection include no longer cartesian-multiplies the parent rows. EF issues a small set of follow-up `SELECT … WHERE OpportunityId IN (…)` queries instead of one huge join.
- `CountAsync` and `SumAsync` were already SQL aggregates — left alone.

Expected wall-clock win is large (was O(rows in org) per page; now O(pageSize)). Hardest-hit surfaces: web **Opportunities → All Deals** for admins on big orgs, and the Kanban view which requests `BOARD_PAGE_SIZE = 250`.

### Existing index that keeps this fast

`AppDbContext.cs:136` already declares `entity.HasIndex(d => new { d.OrganizationId, d.IsReleased });`. That covers both `releasedOnly=true` (Released tab) and `!IsReleased` (My Deals / All Deals) lookups. No migration needed.

**Optional future index** (not added): `(OrganizationId, OwnerUserId, IsReleased)` would tighten My Deals further. Skip unless the My Deals list still feels slow after this fix on real data.

### Client impact

The API change alone is the real fix. Both clients only send the public `released` boolean query param — `includeReleased` was always backend-internal.

### Defensive client-side scope guard (added later same day)

Ken caught that the production web app (pointed at `https://api-crmmobile.myvancloud.com`) was still showing "Released" badges on the My Deals kanban — because the deployed API hadn't been refreshed yet (the repo had the fix, the running server didn't). To make the UI correct **even while waiting for the API deploy**, a thin client-side filter was added in two places. Once the deployed API ships, this is a no-op.

- `CRMMHIWEB/crmmhiweb/src/pages/Opportunities/Opportunities.tsx` — new `visibleOpportunities` useMemo that filters by scope:
  ```ts
  opportunities.filter((o) => (scope === 'released' ? o.isReleased : !o.isReleased))
  ```
  `boardOpportunities` now derives from `visibleOpportunities` (instead of the raw store list), and the DataTable's `data` prop also points at `visibleOpportunities`. Both Board and Table views share the same guard.

- `MHIMOBILECRM/src/features/opportunities/components/opportunities-list-screen.tsx` — `filteredOpportunities` was the literal assignment `= opportunities` with the comment "Backend has already applied the filter; render as-is." Replaced with the same scope-aware useMemo.

**Counts caveat:** the summary tiles (`Total deals`, `Pipeline` total) keep reading from the server's `total` / `totalAmount` for now. While the old API is still live those numbers are slightly inflated (they include released deals); the *list* stays correct. After the API deploy the counts and the list align automatically.

### Deploy step (Ken)

`dotnet publish -c Release` already produced `MobileCRM/MobileCRM/bin/Release/net6.0/publish/`. Upload the contents to whatever hosts `api-crmmobile.myvancloud.com` to make the server-side fix take effect (so the released deals don't even reach the wire).

### Build / typecheck status

- `dotnet build` — 0 errors, 11 pre-existing warnings.
- `dotnet publish -c Release` — clean.
- Web `tsc -p tsconfig.app.json --noEmit` — clean.
- Mobile `tsc -p tsconfig.json --noEmit` — same pre-existing errors as the 2026-06-02 baseline (`app/(tabs)/settings.tsx`, `src/components/layout/side-menu.tsx`, `src/features/people/components/person-form.tsx`, `src/features/reservations/components/reservation-detail-screen.tsx`). No new errors in modified files.

### Files touched

```
MobileCRM/MobileCRM/
  Repositories/OpportunityRepository.cs    rewrite release filter; SQL-side paging; AsNoTracking; AsSplitQuery
  Repositories/IOpportunityRepository.cs   drop includeReleased
  Services/OpportunityService.cs           drop includeReleased
  Services/IOpportunityService.cs          drop includeReleased
  Controllers/OpportunitiesController.cs   drop includeReleased on 3 endpoints; rewrite comments

CRMMHIWEB/crmmhiweb/
  src/pages/Opportunities/Opportunities.tsx
                                           + visibleOpportunities useMemo (scope-aware release filter)
                                           board + table both derive from it

MHIMOBILECRM/
  src/features/opportunities/components/opportunities-list-screen.tsx
                                           filteredOpportunities → scope-aware useMemo
```

---

## 2026-06-11 feature — Contact filter on the deals page

Ken: *"add filter in the deals page to filter the data by contacts."* Multi-select Contact dropdown added to the web Opportunities toolbar, sitting next to the existing Status / Rating / Sales Owner filters. Wired end-to-end through the same filter pipeline so it works on Board AND Table views, and across all three scopes (My Deals / All / Released).

### Backend — multi-select `personId` filter

- **`Repositories/OpportunityRepository.cs`** — `GetPagedAsync` accepts `IReadOnlyList<Guid>? personIds`. Applied as `query.Where(d => d.PersonId.HasValue && personIds.Contains(d.PersonId.Value))` between the `ownerUserIds` and `search` predicates. Deals with `PersonId == null` are excluded when the filter is set — that's the correct semantic ("show me deals for contacts X, Y, Z" implies the deal HAS a contact).
- **`Repositories/IOpportunityRepository.cs`**, **`Services/IOpportunityService.cs`**, **`Services/OpportunityService.cs`** — same signature change threaded through.
- **`Controllers/OpportunitiesController.cs`** — new `[FromQuery] string? personId = null` (comma-separated GUIDs) on all three list endpoints (`/by-organization`, `/by-user`, `/by-organization-and-user`). New `ParseGuids` helper mirrors `ParseInts` / `ParseStrings` — bad tokens dropped silently rather than 400-ing, consistent with list-endpoint conventions.

### Backend — People list pageSize cap raised

- **`Controllers/PeopleController.cs`** — `GetAll` pageSize cap bumped from 100 to 500 to match the Opportunities controller cap. Allows the web's contact-options dropdown to populate in a single fetch for typical org books. `GetMyContacts` cap was left at 100 since that endpoint feeds the My Contacts paginated list, not a filter dropdown.

### Web

- **`src/services/opportunitiesService.ts`** — `OpportunityListFilters` adds `personIds?: string[]`; `buildListParams` emits `params.personId = filters.personIds.join(',')` when non-empty.
- **`src/pages/Opportunities/Opportunities.tsx`**:
  - New state `contactFilter: string[]` and `contacts: PersonResponse[]`.
  - One-shot mount effect calls `peopleService.getAll(1, 500)` and stores the result. Pulled directly (not through `usePeopleStore`) so the Contacts page's filter state isn't disturbed. Failure swallowed silently — the filter is nice-to-have, a fetch error shouldn't break the page.
  - `contactOptions` useMemo derives `{ value: contact.id, label: "FirstName LastName — Company" }`, alpha-sorted. Company suffix disambiguates duplicate-named contacts.
  - `filters` useMemo now includes `personIds: contactFilter.length > 0 ? contactFilter : undefined` — triggers a server re-fetch when toggled, same as every other filter.
  - New `MultiSelectFilter label="Contact"` in the toolbar (right after Sales Owner) with `contentClassName="w-72"` for the longer labels.
  - `hasActiveFilter` and the Clear button both reset `contactFilter` alongside the others.
  - Filter is shown across all scopes — unlike Sales Owner (admin-only), contact filtering is meaningful for any seller looking at their own deals.

### Mobile

Added in a follow-up the same day. The pattern matches web but adapts to the existing sectioned filter sheet (`FilterDropdown` in `opportunities-list-screen.tsx`) instead of inline filter chips.

- **`src/services/opportunities-api.ts`** — `OpportunityListFilters` gains `personIds?: string[]`; `buildParams` emits `personId=guid1,guid2,...`.
- **`src/features/opportunities/components/opportunities-list-screen.tsx`**:
  - `FilterSelection` interface adds `personIds: string[]`. Initial state and all reset paths include it.
  - New `ContactOption = { id: string; name: string }` type. One-shot mount fetch via `peopleApi.getAll(1, 500)` builds the option list ("FirstName LastName — Company", alpha-sorted). Failure swallowed silently.
  - `FilterDropdown` modal accepts a new `contacts` prop and renders a CONTACT section after SALES OWNER. Section header includes the active count (`CONTACT (3)`) so users can tell it's narrowed without opening it. **No "Select All" row** — with potentially hundreds of contacts the UX pattern is "narrow from empty", not "deselect from full". `tempPersonIds: Set<string>` starts empty and mirrors `currentFilters.personIds` on each open.
  - `handleClearAll` resets contacts to empty Set. `handleApply` emits `personIds: [...tempPersonIds]` unchanged (no all-selected → empty mapping like Status/Rating).
  - `serverFilters` includes `personIds: filters.personIds.length > 0 ? filters.personIds : undefined`.
  - `activeFilterCount` and `filterSummary` both account for contact selections — selected contact names appear in the summary button label up to the 2-name cutoff.
- **`peopleApi` imported** at the top of the screen alongside the other services.

### Mobile typecheck status

`tsc -p tsconfig.json --noEmit` — same baseline pre-existing errors in `app/(tabs)/settings.tsx`, `src/components/layout/side-menu.tsx`, `src/features/people/components/person-form.tsx`, `src/features/reservations/components/reservation-detail-screen.tsx`. No new errors in `opportunities-list-screen.tsx` or `opportunities-api.ts`.

### Build / typecheck status

- `dotnet build` — 0 errors, 11 pre-existing warnings.
- `dotnet publish -c Release` — clean; publish folder regenerated at `MobileCRM/MobileCRM/bin/Release/net6.0/publish/` (now includes BOTH the release-filter rewrite AND the contact filter — deploy once for both).
- Web `tsc -p tsconfig.app.json --noEmit` — clean.

### Files touched

```
MobileCRM/MobileCRM/
  Repositories/OpportunityRepository.cs    + personIds parameter and WHERE clause
  Repositories/IOpportunityRepository.cs   + personIds parameter
  Services/OpportunityService.cs           + personIds parameter (passthrough)
  Services/IOpportunityService.cs          + personIds parameter
  Controllers/OpportunitiesController.cs   + ?personId query param on 3 endpoints; + ParseGuids helper
  Controllers/PeopleController.cs          GetAll pageSize cap 100 → 500

CRMMHIWEB/crmmhiweb/
  src/services/opportunitiesService.ts     + personIds in OpportunityListFilters and buildListParams
  src/pages/Opportunities/Opportunities.tsx
                                           + contactFilter state, contacts state, fetch effect
                                           + contactOptions useMemo
                                           + Contact MultiSelectFilter in toolbar
                                           + Clear-button + hasActiveFilter cover contactFilter

MHIMOBILECRM/
  src/services/opportunities-api.ts        + personIds in OpportunityListFilters and buildParams
  src/features/opportunities/components/opportunities-list-screen.tsx
                                           + FilterSelection.personIds, ContactOption type
                                           + peopleApi mount fetch (pageSize 500)
                                           + CONTACT section in FilterDropdown (narrow-from-empty UX)
                                           + serverFilters / activeFilterCount / filterSummary updated
```

---

## 2026-06-16 audit — claim-then-view flow (deals and contacts)

Traced the full claim flow end-to-end across API, web, and mobile to verify users can view a deal and its linked contact after clicking **Claim deal** on the Released tab.

### What works correctly

**Backend (`POST /api/opportunities/{id}/claim`)**
- `ClaimAsync` sets `OwnerUserId = claimingUserId`, flips `IsReleased = false`, writes a `ProspectReassignmentHistory` row (`Reason = "Claimed from released pool"`) and an `OpportunityHistory` row (`Type = "DealClaimed"`). Returns the updated opportunity. Tenant gate + active-member check both in place.

**Web — after claiming from the Released tab:**
- `handleClaim` → `opportunitiesService.claim(id)` → toast "Deal claimed" → `refresh()`.
- `refresh()` re-fetches the current scope (Released) so the claimed deal disappears from that tab (it is no longer released).
- Switching to **My Deals** tab triggers a fresh server fetch (`scope = 'mine'`) — the claimed deal appears there correctly because `OwnerUserId == me && !IsReleased`.
- The client-side scope guard in `visibleOpportunities` (`useMemo` on `Opportunities.tsx`) also filters by `!o.isReleased` for non-released scopes, so even if the store has stale data the list stays correct.

**Mobile — after claiming from the deal detail screen:**
- `claimOpportunity(opp.id)` hits the API and updates **both** `selectedOpportunity` and the `opportunities` array in the Zustand store with the returned data.
- The detail screen re-renders immediately: `opp.isReleased` is now `false`, so the "Claim deal" button swaps to the "Reassign…" / "Release to org" buttons and the deal shows the new owner.
- The **Contact row** (`opp.personId`) is still rendered and is tappable: `router.push('/person/${opp.personId}')` opens the person detail screen. Contact is fully accessible from the claimed deal detail.
- When the user navigates back to the list, `filteredOpportunities` (`scope === 'released' ? o.isReleased : !o.isReleased`) filters the claimed deal OUT of the Released tab — correct. Switching to "My" triggers a fresh fetch and the deal appears there.

**Contact visibility after a deal claim:**
- Claiming a deal does **not** change the contact's `OwnerUserId`. The contact remains in whatever ownership state it was in.
- Unowned contacts appear in the **My Contacts / My** tab on both platforms (the `GetMyContacts` query includes contacts where `OwnerUserId IS NULL` — so unowned contacts linked to released deals are already visible to any seller without a separate claim action on the contact).

### UX gaps (no code change made — document only)

| Gap | Platform | Detail |
|---|---|---|
| No auto-switch to My Deals after claiming | Web + Mobile | Deal disappears from Released tab after claim. User must manually switch to "My Deals" to find it. Could add `setScope('mine')` (web) or `setScope('mine')` store dispatch (mobile) after a successful claim. |
| No success toast on mobile claim | Mobile | `opportunity-detail-screen.tsx` wraps `claimOpportunity` in a bare try/catch with no `Alert.alert` or toast. Web shows "Deal claimed" toast; mobile is silent. |
| Contact in web deal detail modal is text-only | Web | `OpportunityDetailModal.tsx:110` renders `{ label: 'Contact', value: opp.personName ?? '—' }` as a plain string in a definition list — no link to navigate to the contact's page. Mobile detail screen navigates via `router.push('/person/${opp.personId}')`. |

### Files verified (no changes)

```
MobileCRM/MobileCRM/
  Services/OpportunityService.cs                ClaimAsync — correct
  Controllers/OpportunitiesController.cs        POST /{id}/claim — correct

CRMMHIWEB/crmmhiweb/
  src/pages/Opportunities/Opportunities.tsx     handleClaim + refresh() — correct
  src/pages/Opportunities/components/OpportunityDetailModal.tsx
                                                Contact shown as text (no link) — gap noted above
  src/pages/Contacts/Contacts.tsx               handleClaim (contacts) — correct
  src/pages/Contacts/components/ContactColumns.tsx
                                                "Claim contact" dropdown item — correct

MHIMOBILECRM/
  src/features/opportunities/components/opportunity-detail-screen.tsx
                                                Claim button + contact nav — correct except no toast
  src/features/opportunities/components/opportunities-list-screen.tsx
                                                filteredOpportunities scope guard — correct
  src/stores/use-opportunities-store.ts         claimOpportunity — correct
```

---

## 2026-06-25 fix — Assign Activity KPI returned 500 (column too short)

Ken: *"error on when creating a new kpi target Assign Activity KPI ... fix it."* The web "Assign Activity KPI" form (`POST /api/activity-kpis`) was returning **500 Internal Server Error** when the chosen activity type had a longer name (the org's `"Message/Call/Follow up"` type — 22 chars).

### Root cause

`ActivityKpi.ActivityTypeName` is a **denormalized copy** of the activity type's name (DB column `ActivityType` on table `ActivityKpis`, kept for legacy/unlinked rows alongside the `ActivityTypeId` FK). It was capped at `varchar(20)`, but `ActivityType.Name` allows up to **100** chars. When `ActivityKpiService.CreateAsync` copied the resolved name into that column and called `SaveChangesAsync`, PostgreSQL rejected it with *"value too long for type character varying(20)"*.

That surfaces as a `DbUpdateException` — **not** the `InvalidOperationException` the controller's `catch` handles — so it fell through to the global exception handler as an unhandled **500** instead of a clean 400. Short type names ("Call"/"Message"/"Meeting") fit in 20 chars, which is why the bug only showed up with longer custom type names.

### Fix — widen the column to match the source (20 → 100)

- `Models/ActivityKpi.cs` — `[MaxLength(20)]` → `[MaxLength(100)]` on `ActivityTypeName`.
- `Data/AppDbContext.cs` (ActivityKpi config) — `HasMaxLength(20)` → `HasMaxLength(100)`.
- New migration `20260625011851_WidenActivityKpiTypeName` — `AlterColumn` `ActivityKpis.ActivityType` from `character varying(20)` to `character varying(100)`. Pure widening, no data loss (the scaffold's standard data-loss warning is spurious here). Auto-applies on startup via `db.Database.Migrate()`.

### Build status

- `dotnet build` — 0 errors.

### Deploy step (Ken)

Restart / redeploy `api-crmmobile.myvancloud.com` so the migration runs and the new column width takes effect. Until then the deployed server still has the 20-char column and the 500 persists.

### Not done (optional follow-up)

`ResolveTypeAsync` could additionally throw `InvalidOperationException` for over-long names so any future overflow returns a clean 400 instead of a 500. With the column now matching `ActivityType.Name` (100), it's no longer reachable in practice, so left alone.

### Files touched

```
MobileCRM/MobileCRM/
  Models/ActivityKpi.cs                                    MaxLength 20 → 100
  Data/AppDbContext.cs                                     HasMaxLength 20 → 100
  Migrations/20260625011851_WidenActivityKpiTypeName.cs    new — AlterColumn varchar(20)→(100)
```

---

## TL;DR

Three threads landed in one session, all centered on **attribution accuracy** for the Insights Team Performance modal and the Contacts/Deals surfaces:

1. **Contacts table now shows the owner's name** instead of a generic "Assigned" label, end-to-end (DTO → web column → mobile detail/list).
2. **Team Performance modal no longer leaks other reps' work.** Activities on a rep's deals that were logged by a *different* rep (because the deal was reassigned) used to surface in their modal. They now don't.
3. **Deals can now be reassigned**, mirroring the contacts reassign flow. The backend service + DTO already existed (`OpportunityService.ReassignAsync`, `ReassignOpportunityRequest`) but had no route or UI — wired both. Release / claim / reassignment-history surfaces are untouched.

The Team Performance modal is the throughline: every change either tightens the data shown there or makes the surfaces it links to more accurate.

---

## Surfaces touched

| Surface | Backend | Web | Mobile |
|---|---|---|---|
| Contacts list — Owner column | `PersonResponse.OwnerName` | `ContactColumns.tsx` "Owner" cell | `people-screen.tsx` row detail line |
| Contact detail — Ownership card | (same DTO field) | n/a (no detail page change) | `person-detail-screen.tsx` "ASSIGNED" badge → owner name |
| Insights Team Performance modal — Deals table | `GetMemberPerformanceAsync` deal filter | `MemberPerformanceModal.tsx` `DealsDrill` | n/a (modal is web-only) |
| Insights Team Performance modal — Activity feed | `ActivitiesController` + service + repo | same modal | n/a |
| Deals list/board — Reassign action | `POST /api/opportunities/{id}/reassign` | `OpportunityColumns.tsx` + `OpportunityCard.tsx` + `Opportunities.tsx` | `opportunity-detail-screen.tsx` ownership card |

---

## 1. Owner name on Person

### Why
The Contacts table rendered a hardcoded "Assigned" pill whenever `ownerUserId` was non-null. Users couldn't tell *who* the sales rep was without opening the row. The mobile detail screen had the same hardcoded "Assigned" badge.

### Backend (`MobileCRM`)
- `DTOs/People/PersonResponse.cs` — added `string? OwnerName` (null when the contact is unowned).
- `Repositories/PersonRepository.cs` — every `Persons` query now `.Include(p => p.OwnerUser)`. Both `GetByIdAsync` and `GetPagedAsync` were missing it.
- `Services/PeopleService.cs` `MapToResponse` — populates `OwnerName` as `"{FirstName} {LastName}".Trim()` when the navigation is loaded, else `null`.

### Web (`CRMMHIWEB/crmmhiweb`)
- `src/types/person.types.ts` — added `ownerName: string \| null`.
- `src/pages/Contacts/components/ContactColumns.tsx:71` — Owner cell:
  - `ownerUserId == null` → amber "Unowned" pill (unchanged).
  - Otherwise → plain text `ownerName ?? '—'` (was: literal "Assigned").

### Mobile (`MHIMOBILECRM`)
- `src/models/person.ts` — same `ownerName` field added.
- `src/features/people/components/person-detail-screen.tsx:301` — OWNERSHIP card replaces the green "Assigned" pill with the owner's name (fallback `User #${ownerUserId}` if name didn't come through).
- `src/features/people/components/people-screen.tsx:459` — owner name appended to the row's detail line alongside company / email / source.

### Gotcha
Older clients still read `PersonResponse` without the new field — that's fine (extra field is silently ignored on the wire). No version negotiation needed.

---

## 2. Team Performance modal — activity leak

### Why
The modal opens for one rep, lists their deals, and shows a per-deal activity feed in the right pane. Activities were filtered only by `OpportunityId`, so when a deal had been **reassigned between sellers**, activities logged by the previous owner appeared in the new owner's timeline. The user (Ken) flagged this with "why is it picking up and displaying data that doesn't belong to that owneruserid or salesrepresentative id."

### Root cause
`Activity` has two FKs: `OpportunityId` (the deal) and `SalesPersonId` (the user who logged the activity). The list query only matched on the first.

### Backend (`MobileCRM`)
- `Services/DashboardService.cs:408` — `activityRows` query now filters `a.SalesPersonId == userId` as well as `dealIds.Contains(a.OpportunityId)`. This cascades into every aggregate that flows from `activityRows`: `lastActivityByDeal`, `interactionsByPerson`, `lastTouchByPerson`, `recentActivities`. The deal table's "Last activity" column, the per-contact touch counts, and the recent-timeline strip on the Contacts drill all tighten in lockstep.
- `Repositories/IActivityRepository.cs` + `Repositories/ActivityRepository.cs:23` — `GetByOpportunityIdAsync` accepts an optional `int? salesPersonId` filter.
- `Services/IActivityService.cs` + `Services/ActivityService.cs:103` — pass-through.
- `Controllers/ActivitiesController.cs:28` — `GET /api/opportunities/{id}/activities` accepts `?salesPersonId=<int>`. Default behavior (no param) is unchanged so existing callers (Deal detail page, mobile activity log) still see the full deal history.

### Web (`CRMMHIWEB/crmmhiweb`)
- `src/services/opportunitiesService.ts:90` — `getActivities(id, { salesPersonId?, page?, pageSize? })`.
- `src/pages/Insights/components/MemberPerformanceModal.tsx` — `DealsDrill` now receives `userId` from `MemberPerformanceResponse` and threads it into the per-deal activity fetch. Effect dependency includes `userId` so switching members re-fetches.

### Behavior contract
- **Modal activity feed** (this surface) → scoped to the rep.
- **Standard deal detail / activity log** → still shows the full cross-rep history (no `salesPersonId` param sent). That's intentional: those views answer "what happened on this deal," not "what did *I* do."

---

## 3. Team Performance modal — deal leak

### Why
After fixing activities, Ken flagged that the **deal list itself** was inflated. The query was `OrganizationId == org && OwnerUserId == userId`, which includes deals the rep received via **reassign or claim**. Those deals' pipeline value, stage progression, and won/lost outcomes reflect previous owners' work, not the current owner's.

### Root cause
Current-owner filter alone can't distinguish "I built this deal" from "someone handed me this deal."

### Backend (`MobileCRM`)
- `Services/DashboardService.cs:377` (`GetMemberPerformanceAsync`) — added a subquery:

  ```csharp
  var reassignedInDealIds = _db.ProspectReassignmentHistories
      .Where(h => h.OrganizationId == organizationId && h.ToUserId == userId)
      .Select(h => h.OpportunityId);

  var oppsQuery = _db.Opportunities
      .Where(o => o.OrganizationId == organizationId
          && o.OwnerUserId == userId
          && !reassignedInDealIds.Contains(o.Id));
  ```

  Filter chain: **org → current owner == userId → never received via reassignment**. `ClaimAsync` writes a `ProspectReassignmentHistory` row with the same shape (`ToUserId = claimingUserId`), so claims of released deals are caught by the same filter — no separate handling.

  All modal aggregates derive from `oppsQuery`, so deal count, pipeline value, monthly closed revenue, stage performance, loss reasons, and recent activities all tighten consistently.

### Scope NOT changed (deliberate)
- **Insights leaderboard** (`GetInsightsAsync.prospectsByUser` / `LeaderboardMember` rollups). Still uses simple `OwnerUserId == userId`. The leaderboard answers "what's in this rep's book right now" — inherited deals are part of their book. The modal answers "what did this rep build" — inherited deals aren't. If you want them consistent, apply the same exclusion in `GetInsightsAsync` — but that changes leaderboard ranks and AdminLanding numbers org-wide.
- **My Deals / All Deals pages.** Those are CRUD views, not performance views — current ownership is the right model there.
- **Contacts**. `PeopleService.ReassignAsync` does **not** write any history row (there's no `PersonReassignmentHistory` model), so we have no audit trail to filter against. If you want symmetric behavior, the next step is: add `PersonReassignmentHistory` (mirror of `ProspectReassignmentHistory`), wire it from `PeopleService.ReassignAsync`, migration, then apply the same exclusion to `peopleQuery` in `GetMemberPerformanceAsync`. Not done in this session.

---

## 4. Deal reassign feature

### Why
Contacts had a "Reassign…" action; deals only had "Release to org" (which makes the deal claimable by anyone, removing the directed handoff). Direct rep-to-rep handoff for deals had no UI even though the service method existed.

### What already existed (no changes)
- `DTOs/Opportunities/ReassignOpportunityRequest.cs`
- `OpportunityService.ReassignAsync` and `IOpportunityService.ReassignAsync`
- `ProspectReassignmentHistory` table + entity
- `GET /api/opportunities/{id}/reassignment-history` route
- Admin-only mobile reassign flow (via `adminApi.reassignProspect` — kept intact)

### Backend (`MobileCRM`)
- `Controllers/OpportunitiesController.cs:171` — new route:
  ```
  POST /api/opportunities/{id:guid}/reassign
  Body: { newOwnerUserId: int, reason?: string }
  ```
  Calls the existing `ReassignAsync`, which writes a `ProspectReassignmentHistory` row, validates that the target user is a member of the same org, and rejects same-owner-already with `InvalidOperationException` → 400. `IsReleased` is left untouched — release/claim semantics are unchanged.

### Web (`CRMMHIWEB/crmmhiweb`)
- `src/services/opportunitiesService.ts:84` — `reassign(id, { newOwnerUserId, reason? })` (was already exported but never called from a UI surface).
- `src/store/useOpportunitiesStore.ts` — added `reassign(id, data)` action.
- `src/pages/Opportunities/components/ReassignOpportunityModal.tsx` (new) — mirrors `ReassignContactModal`: pick-a-member dropdown + optional reason textbox, filters out the current owner.
- `src/pages/Opportunities/Opportunities.tsx` — wires `handleReassign` and renders the modal.
- `src/pages/Opportunities/components/OpportunityColumns.tsx:120` — table row dropdown now shows `Reassign…` above `Release to org` for non-released deals.
- `src/pages/Opportunities/components/OpportunityCard.tsx:133` — same action on the kanban card menu.
- `src/pages/Opportunities/components/OpportunityKanban.tsx` — threads `onReassign` from `Opportunities.tsx` down to each card.

### Mobile (`MHIMOBILECRM`)
- `src/services/opportunities-api.ts:81` — `reassign(id, newOwnerUserId, reason?)`.
- `src/stores/use-opportunities-store.ts` — added `reassignDeal` action calling the new endpoint. Existing `reassignProspect` (admin-only, via `adminApi`) is **kept intact** — the user explicitly asked not to remove features.
- `src/features/opportunities/components/opportunity-detail-screen.tsx`:
  - New `Reassign…` button in the OWNERSHIP card, above the existing `Release to org`. Visible to anyone viewing the deal (not admin-gated, matching contact-reassign accessibility).
  - New bottom-sheet picker (`ownerReassignStyles`) mirroring `person-detail-screen.tsx`'s reassign sheet.
  - Existing admin `Reassign Deal` button + admin modal at the bottom of the screen are unchanged.

### Why two reassign paths on mobile
The admin-only flow uses `adminApi.reassignProspect` (older admin route). The new flow uses `opportunitiesApi.reassign` (the per-deal route added this session). Both write the same history row. The admin one stays because the user asked to preserve existing features.

---

## Filter-chain mental model

The user (Ken) explicitly framed the data-scoping invariant in this session:

> "it should be by org then by userid of sales rep then display the data"

Apply this in *every* per-rep query in `DashboardService` / per-deal scoped endpoint. Concretely:

- Step 1: `OrganizationId == organizationId` (tenant gate — required everywhere).
- Step 2: per-row owner predicate. For deals/contacts use current `OwnerUserId == userId`. For activities use `SalesPersonId == userId`.
- Step 3: for *performance* views (the modal), additionally exclude rows whose ownership arrived via reassignment — `!ProspectReassignmentHistories.Any(h => h.OpportunityId == o.Id && h.ToUserId == userId)`. Not applied to CRUD/list views.

When adding new per-rep aggregates in `DashboardService`, restate the full chain — don't just grab one of the steps.

---

## Build / typecheck status

- Backend `dotnet build` — 0 errors, 11 pre-existing warnings (none from this session's diffs).
- Web `tsc -p tsconfig.app.json --noEmit` — clean.
- Mobile `tsc -p tsconfig.json --noEmit` — 3 errors, all pre-existing in unrelated files (`app/(tabs)/settings.tsx`, `src/components/layout/side-menu.tsx`, `src/features/people/components/person-form.tsx`). No new errors in modified files.

---

## Pending / open questions

1. **Leaderboard symmetry.** Apply the reassigned-in exclusion to `GetInsightsAsync.prospectsByUser` and `GetAdminLandingAsync.memberAggs` so leaderboard counts match modal counts. Not done this session — would change Admin landing numbers and rank order org-wide. Confirm with Ken before applying.
2. **Contact reassign history.** Add `PersonReassignmentHistory` model + migration, wire from `PeopleService.ReassignAsync`, then mirror the deal exclusion in `peopleQuery`. Contact list/detail surfaces already display the owner name, but the modal can't distinguish original-owner contacts from reassigned-in ones.
3. **Mobile admin reassign flow** (`reassignProspect` via `adminApi`) is now redundant with `reassignDeal` (via `opportunitiesApi`). Both work, both write the same history row. Consolidating to one is a future cleanup — left alone this session because Ken asked not to remove features.
4. **TypeScript debt in mobile** — three pre-existing errors flagged above. Unrelated but should be cleaned up in a separate pass.

---

## Files at a glance

```
MobileCRM/MobileCRM/
  DTOs/People/PersonResponse.cs                  + OwnerName
  Repositories/PersonRepository.cs                Include(OwnerUser)
  Services/PeopleService.cs                       MapToResponse → OwnerName
  Controllers/ActivitiesController.cs             + ?salesPersonId
  Services/IActivityService.cs                    + salesPersonId? param
  Services/ActivityService.cs                     pass-through
  Repositories/IActivityRepository.cs             + salesPersonId? param
  Repositories/ActivityRepository.cs              + WHERE SalesPersonId
  Services/DashboardService.cs                    activity SalesPersonId filter
                                                  oppsQuery reassigned-in exclusion
  Controllers/OpportunitiesController.cs          + POST /reassign

CRMMHIWEB/crmmhiweb/
  src/types/person.types.ts                       + ownerName
  src/pages/Contacts/components/ContactColumns.tsx Owner cell → ownerName
  src/services/opportunitiesService.ts            getActivities params; reassign already exported
  src/store/useOpportunitiesStore.ts              + reassign action
  src/pages/Insights/components/MemberPerformanceModal.tsx
                                                  DealsDrill → salesPersonId fetch
  src/pages/Opportunities/components/ReassignOpportunityModal.tsx  new
  src/pages/Opportunities/Opportunities.tsx       wire reassign
  src/pages/Opportunities/components/OpportunityColumns.tsx  + Reassign… menu
  src/pages/Opportunities/components/OpportunityCard.tsx     + Reassign… menu
  src/pages/Opportunities/components/OpportunityKanban.tsx   thread onReassign

MHIMOBILECRM/
  src/models/person.ts                            + ownerName
  src/features/people/components/person-detail-screen.tsx    badge → owner name
  src/features/people/components/people-screen.tsx           detail line → owner name
  src/services/opportunities-api.ts               + reassign(id, newOwnerUserId, reason)
  src/stores/use-opportunities-store.ts           + reassignDeal action
  src/features/opportunities/components/opportunity-detail-screen.tsx
                                                  + Reassign… button + bottom sheet
```

---

## Why this doc exists separate from the others

`AUTH_HANDOFF`, `SETTINGS_HANDOFF`, `ORGANIZATION_TYPE_HANDOFF`, `CROSS_PROJECT_CONNECTION_HANDOFF` are scoped to other concerns. The work here cuts across Contacts, Deals, and Insights — surfaces that aren't owned by any of those threads. If a future session wants to extend the reassign / attribution work (leaderboard symmetry, contact reassignment history, etc.), continue in this doc.
