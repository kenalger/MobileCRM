# Contact-Level Activities — Handoff (as built)

**Date:** 2026-08-12
**Status:** API + web + mobile code complete, all three build clean.
**Migration APPLIED to production** (see §Migration). Routing verified live.
**NOT DONE:** no data has flowed through the feature yet — the end-to-end smoke
test is blocked on an authenticated token (§To finish). Nothing is deployed.

Lets an activity be logged against a **contact that has no deal yet**, surfaces
that pre-deal history on any deal later created for the contact, and credits it
to the rep's activity KPI.

---

## The three decisions

| Decision | Choice | Why |
|---|---|---|
| How activity "syncs" to a deal | **Read-time union**, never re-parented or copied | A contact can have N deals (`Opportunity.PersonId` is many-to-one). Re-parenting to the *first* deal permanently misattributes history and leaves deal #2 blank; copying double-counts in every aggregate |
| `ActivityAdded` history for contact activities | **Not written** | `OpportunityHistory.OpportunityId` is a non-null FK. Consequence: contact-level activity does **not** appear in "Movement of Sales Representative" or `InsightsResponse.ActivitiesLogged` |
| Cross-org KPI leak | **Fixed in the same change** | `Activity.OrganizationId` makes it a one-line filter, and CLAUDE.md's tenant invariant demands it |

---

## Schema

```
Activities
  + OrganizationId  integer  NOT NULL   → FK Organizations (Restrict)
  + PersonId        uuid     NULL       → FK Persons (SetNull)
  ~ DealId          uuid     NULL       (was NOT NULL)
  + CK_Activities_DealOrPerson          ("DealId" IS NOT NULL OR "PersonId" IS NOT NULL)
  + IX (OrganizationId, Timestamp)
  + IX (OrganizationId, SalesPersonId, Timestamp)
  + IX (PersonId, Timestamp)
```

`OrganizationId` exists because tenant scoping for activities was previously
derived *only* by joining through `Opportunity` — which silently drops every
deal-less row. **Never scope an activity query by joining Opportunity for the
org.** Filter `Activity.OrganizationId`.

`PersonId` is denormalized: stamped from the deal for deal activities, set
outright for contact ones. It also removes the old `Activity → Opportunity →
Person` hop.

### Migration `20260812062833_AddContactLevelActivities` — ✅ APPLIED 2026-08-12

Applied to `tvqqqcqvzlnfmztxvkrv` via `dotnet ef database update`. It was the only
pending migration (previous head: `20260807064532_AddSuperAdminPowerPack`).

**Hand-edited after scaffolding.** EF generated `OrganizationId` as
`NOT NULL DEFAULT 0`, which would have stamped all 7,217 rows with org 0 and
then failed on the FK. Rewritten to: drop NOT NULL on `DealId` → add both
columns nullable → `UPDATE ... FROM Opportunities` backfill → tighten
`OrganizationId` to NOT NULL → indexes → constraints.

Validated read-only against prod (`tvqqqcqvzlnfmztxvkrv`) before writing:

| Check | Result |
|---|---|
| Activities total | 7,217 |
| Rows with a valid deal | 7,217 / 7,217 |
| Deals with `PersonId IS NULL` | 0 |
| Rows that would end up NULL org | **0** |
| Organizations / Persons FK violations | **0 / 0** |
| Check-constraint violations | **0** |
| `ActivityTypeId IS NULL` | 0 (KPI matches by FK, exactly) |

So the backfill reaches 100% coverage, needs no batching, and fits inside the
Supabase pooler's `Command Timeout=60`.

**Post-apply verification** (run immediately after):

| Check | Result |
|---|---|
| Rows in `Activities` | 7,218 |
| Rows that still have their `DealId` | **7,218 — nothing lost** |
| `OrganizationId IS NULL` | 0 |
| `PersonId` backfilled | 7,218 |
| Backfilled values mismatching their deal | **0** |
| Final schema | `DealId uuid NULL` · `OrganizationId integer NOT NULL` · `PersonId uuid NULL` |
| 3 indexes + `CK_Activities_DealOrPerson` | all present |

> The count was **7,217** at pre-flight and **7,218** after. A real user logged an
> activity in between — this ran against a live database. The backfill covered the
> newer row too (0 mismatches).

The whole `Up` is additive: 7 `ALTER TABLE`, 3 `CREATE INDEX`, 1 `UPDATE`, 1
`INSERT` (the history row). **No `DROP TABLE`, `DELETE FROM`, or `TRUNCATE`.**
The `DROP` that appears in it is `ALTER COLUMN "DealId" DROP NOT NULL` — a
constraint removal, not a data or column removal; `DealId` keeps every value.

`Down()` is **destructive by necessity** — it deletes deal-less activities,
because such a row cannot exist once `DealId` is NOT NULL again. Export first if
a real rollback is ever needed. **Applying is additive; reverting is the
destructive direction.**

---

## API changes

**New:** `Controllers/PersonActivitiesController.cs` —
`GET`/`POST /api/people/{personId:guid}/activities` and
`POST .../{activityId:int}/attachments`.

| File | Change |
|---|---|
| `Models/Activity.cs` | new columns; `Opportunity`/`Person` navs nullable |
| `Data/AppDbContext.cs` | FKs, 3 indexes, check constraint |
| `Repositories/ActivityRepository.cs` | union query, `GetByPersonIdAsync`, org filter on type counts, **real SQL paging** (was in-memory behind a stale "SQL Server 2008" comment) |
| `Services/ActivityService.cs` | shared `BuildAndSaveAsync`, `CreateForPersonAsync`, `GetByPersonIdAsync`, `AttachFileToActivityAsync` |
| `Services/ActivityKpiService.cs` | org filter (leak fix); contact report reads `PersonId` directly |
| **`Services/Meta/MetaLeadService.cs`** | both direct `Activity` writes now set `OrganizationId` + `PersonId` |
| `WeeklyReportService`, `DashboardService`, `NotificationService`, `ClaudeService`, `OpportunityRepository` | org filter + the same union |
| `DTOs/Activities/ActivityResponse.cs` | `OpportunityId` → `Guid?`, `+PersonId`, `+IsFromContact` |
| `DTOs/Dashboard/MemberPerformanceResponse.cs` | `OpportunityId` → `Guid?` |

### The union, in one place

```csharp
WHERE OrganizationId = @orgId
  AND (OpportunityId = @dealId
       OR (OpportunityId IS NULL AND PersonId = @dealPersonId))
```

Applied consistently in: the deal timeline, `NoActivity` notifications,
`ClaudeService` AI context, weekly-report inactive deals,
`GetStaleDealsAsync`, and `GetIdleOpenDealsForOwnersAsync`. **Keep them in
lockstep** — a deal whose contact was worked yesterday must not read as idle.

### ⚠️ Two traps this work exposed

1. **`MetaLeadService` writes `Activity` directly**, bypassing `ActivityService`
   (`MetaRepository.AddActivityAsync`). Without the `OrganizationId` fix, every
   inbound Messenger lead would have thrown an FK violation. It also already
   solves "activity before deal" its own way — backfilling the whole prior
   conversation onto the deal when one first appears (`MetaLeadService.cs`
   ~L246-264). Two strategies for one problem; if Messenger history ever looks
   doubled, that's why.
2. **The breakage is mostly silent.** Of the sites that needed changing, only
   **4** produced compile errors. `a.Opportunity != null && a.Opportunity.OrganizationId == x`
   still compiles and just quietly excludes the new rows. One more was caught
   only via a `CS8714` warning: `WeeklyReportService` grouped activities into a
   dictionary keyed on the now-nullable `OpportunityId`, collapsing every
   contact activity in the org into a single bogus "null deal" bucket.

### Deliberate behavior

Re-pointing a deal at a different contact does **not** rewrite `Activity.PersonId`
on existing activities (`OpportunityService.cs` ~L174). They record who was
actually contacted. So an old activity stays on the *original* contact's
timeline even though the deal now points elsewhere.

---

## Web (`CRMMHIWEB/crmmhiweb`)

Typecheck clean · lint clean on changed files · `npm run build` succeeds.

- **`hooks/useContactActivity.ts`** — was **one request per deal**, capped at 25
  deals, existing only because activities couldn't be reached without a deal.
  Now a single `GET /api/people/{id}/activities`. Deals + activities fetch in
  parallel. Added `refresh()`. Loading is *derived* from a request key rather
  than set synchronously in the effect (fixes an inherited
  `react-hooks/set-state-in-effect` error).
- **`components/shared/LogActivityDialog/`** (new) — the composer extracted from
  `ActivityLog.tsx`: type picker, optional subject, image staging, mandatory
  geolocation incl. the Brave-Shields error branch. Both surfaces inject their
  own `onSubmit`; that is the only difference between them.
- **`ContactRecord.tsx`** — "Log Activity" used to *bounce the user to the newest
  linked deal, or force them to create one*. It now writes straight to the contact.
- **`ContactActivityTimeline.tsx`** — each entry shows the deal name or
  "Logged on contact — no deal". `hasDeals` prop dropped.
- **`ActivityLog.tsx`** — "From contact" chip + a header count of pre-deal rows.

## Mobile (`MHIMOBILECRM`, Expo 54)

- **`app/person/[personId]/activity/create.tsx`** (new) + registered in
  `app/_layout.tsx`. Mirrors the existing `opportunity/[opportunityId]/...`
  pattern exactly (leaf `[id].tsx` + `[personId]/` directory), which already
  coexists safely in this project.
- **`create-activity-screen.tsx`** — now target-aware (`opportunityId` **or**
  `personId`) with an optional `contextNote`.
- **`person-detail-screen.tsx`** — new ACTIVITY section (timeline + Log Activity
  button, refreshed via `useFocusEffect`) and a "Log" quick action.
- **`opportunity-detail-screen.tsx`** — "From contact" pill in `ActivityFeedItem`.
- `activities-api.ts` gained `getByPersonId` / `createForPerson` /
  `uploadAttachmentsForPerson`; the multipart upload is now shared by path.
  Store gained `fetchPersonActivities` / `createPersonActivity`.

**`.expo/types/router.d.ts` was 3 months stale** (2026-05-15) and had to be
regenerated by briefly running `npx expo start`. That also fixed a pre-existing
`/settings/profile` type error. **Regenerate after adding any route.**

Pre-existing, NOT introduced here and left alone: 6 typecheck errors
(`person-form.tsx` ×1, `reservation-detail-screen.tsx` ×5 — including a real
`Cannot find name 'isApproved'`) and 3 `simple-import-sort` errors.

---

## Verified live (2026-08-12)

API started locally with `ASPNETCORE_ENVIRONMENT=Development dotnet run` against
the migrated DB:

| Check | Result |
|---|---|
| Startup against migrated schema | ✅ `Application started`, no migration errors |
| `GET /api/people/{id}/activities` | **401** — not 404, so the controller is registered and tenant-gated |
| `POST /api/people/{id}/activities` | **401** — same |
| Existing `GET /api/opportunities/{id}/activities`, `/api/activities/summary` | **401** — unbroken |
| Swagger | both new paths listed: `/api/people/{personId}/activities` and `.../{activityId}/attachments` |
| **Sustained run** | ~1.5 h with background workers doing continuous EF reads/writes (`BackgroundJobHeartbeats` selects + updates) against the migrated schema. **No exception, no stack trace**; process ended by external termination, not a crash |

Ports: `http://localhost:5036`, `https://localhost:7298`. Swagger at `/swagger`.

The sustained run is the strongest signal so far: if the new columns, FKs or the
check constraint broke the normal request/worker path, it would have surfaced
there. Post-run DB state: 7,218 rows, 0 null orgs, **0 contact-level rows** —
i.e. nothing exercised the new write path.

**That is routing + schema stability only.** No activity has been created, read
back, or counted.

### ⚠️ The `MetaLeadService` fix is still UNVERIFIED

The Meta poller ran every cycle but logged:

```
Meta sync poller: token decrypt failed for page 204323436089372 — skipping.
```

so it never reached the activity-write path — the exact code changed here. This
is the pre-existing per-machine DataProtection issue (`SESSION_HANDOFF_2026-08-03.md`
§2), **not** a regression from this work. But it means the highest-risk item in
the change set — the one that would otherwise have thrown an FK violation on
every inbound Messenger lead — has never been exercised. Verifying it needs a
machine where that page token decrypts, or a re-Connect of the Meta page.

---

## To finish

1. **Run the end-to-end smoke test.** Blocked on an authenticated admin JWT —
   the same wall as `SESSION_HANDOFF_2026-08-03.md` §6. Minting an HS256 token
   locally trips the Claude Code safety classifier, so the token has to come from
   a real login run by Ken via `!`:
   ```
   ! (Invoke-RestMethod -Uri 'http://localhost:5036/api/Auth/login' -Method Post -ContentType 'application/json' -Body '{"email":"kadimaymay.mhi@gmail.com","password":"REPLACE_ME"}').token
   ```
   (Or copy the bearer token out of the web app's devtools.)

   ⚠️ **Then `POST /api/Auth/select-organization {"organizationId":1}` first.**
   User 9's memberships are org 1 (PENTA HIVE) and org 6, and
   `CurrentOrganizationId` is null, so the login token may bind to org 6 — which
   has none of the test data.

   Sequence, in the order that proves the most:
   - Log an activity on a contact with **no deals** (`379bf254-c56a-48d8-85f3-14f8330b2588`
     "Pam pam BOI", org 1) → read it back with `opportunityId: null`
   - Confirm it counts in the KPI report for that rep, current Manila month.
     Caveat: the report excludes `Admin`/`Supervisor` roles and needs an active
     KPI row for the chosen type — Ken is Admin on org 1, so his own row may not
     appear. Verify against the DB if so; same query path.
   - Create a deal for that contact → `GET /api/opportunities/{newId}/activities`
     returns the pre-deal activity with **`isFromContact: true`**
   - Confirm that deal is not reported idle/stale and gets no `NoActivity` nag
   - Log a contact activity with only a type + image (no subject) — exercises the
     contact attachment route
   - Confirm an inbound Messenger lead still lands (the `MetaLeadService` fix —
     the one thing that would have broken production outright)
2. **Commit.** The working tree was already dirty on `AppDbContext.cs`,
   `WeeklyReportService.cs`, `DashboardService.cs` before this work, on top of a
   single `78e5117 update` commit; the mobile and web repos likewise carry
   substantial uncommitted work. (The generated migration was checked: it
   contains **only** `Activities` changes, nothing swept in.)
3. **Deploy.** `api-crmmobile.myvancloud.com` is still an old build — it has
   neither `/api/people/{id}/activities` nor the Super Admin routes, so the web
   and mobile contact timelines return empty against it. Web + mobile need
   deploying after the API.
4. Decide whether contact-level activity should appear in "Movement of Sales
   Representative" (needs a contact-side history trail — see decision #2).
