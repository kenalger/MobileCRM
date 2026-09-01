# Plan — ERP sales-order approval → CRM deal Won (notify & confirm)

**Status:** 🟡 **BUILT (API + web), NOT YET TESTED against a live ERP.** Written and
implemented 2026-09-01. API builds clean, web `tsc --noEmit` clean. The worker is
**disabled by default** (`TradingSoStatus:Enabled = false`) — see §7 and §10.

**Decision (Ken, 2026-09-01):** **notify & confirm**, not auto-flip. When a sales order
pushed from a deal reaches `Approved` in the General Trading ERP, the CRM raises a
notification on the deal owner; a human confirms and the deal closes as Won.

Related: `Skills/generaltradingsalesorder.md` (the one-way push this extends),
`Skills/contactcustomerlink.md`, `SESSION_HANDOFF_2026-08-24.md` (connection state).

---

## 1. Why this doesn't exist yet

The GENTRADE integration is deliberately one-way. The CRM pushes a Draft sales order
via `crm_create_sales_order`, receives `{id, soNo, grandTotal}`, stamps three columns on
the deal, and never reads the order again. Locked decision #3 in
`generaltradingsalesorder.md` even says the push is *"not gated on Won"* — the deal
stage and the ERP order were intentionally uncoupled.

This plan adds the return leg only: **ERP status → CRM notification**. It does not
change the push.

## 2. What already exists (the load-bearing parts)

| Piece | Where | Why it matters |
|---|---|---|
| `Opportunity.TradingSalesOrderId` (long?), `TradingSalesOrderNo`, `TradingSalesOrderAtUtc` | `Models/Opportunity.cs`, migration `20260713062606` | The join key to the ERP order **already exists**. Added for idempotency; it is exactly what a status read needs. |
| `birReference = CRM:<orgId>:<dealId>` on every pushed ERP order | `TradingErpService.CreateSalesOrderAsync` | The **reverse** lookup — finds *all* SOs for a deal, not just the last one. See §4. |
| `sales_orders.status` = `Draft/Approved/Partial/Delivered/Closed/Cancelled/Rejected` | ERP schema (`generaltradingsalesorder.md:75`) | `Approved` is a real, checked state. |
| `GetJsonAsync(baseUrl, key, query, ct)` + `EnsureEnabledAsync` | `Services/Trading/TradingErpService.cs` | PostgREST GET plumbing is done. A status read is one more query in the same shape as `GetCustomersAsync` (line 371). |
| `Notification` with `ProspectId` → `Opportunity` | `Models/Notification.cs` | A notification can already point at the deal. `Type` is `MaxLength(30)`. |
| `IJobHeartbeatService` + `JobNames` | `Services/IJobHeartbeatService.cs` | Worker health shows on the Super Admin jobs page. |
| `ChangeStatusAsync(id, status, closeReason, orgId, changedByUserId)` | `Services/OpportunityService.cs:239` | Already writes an `OpportunityHistory` row on status change. The confirm step reuses this — do not write a second close path. |

## 3. Design — poll, don't webhook

**Chosen: a polling background worker.** Rejected the Supabase DB webhook →
`POST /api/trading/so-status` alternative: it needs a new inbound endpoint outside the
JWT pipeline with its own shared-secret auth, plus per-company ERP configuration on a
Supabase project we only half control. Polling needs **zero ERP-side change** and reads
with the key we already hold. Lag of a few minutes is irrelevant for a human-confirmed
step.

```
TradingSoStatusBackgroundService  (every N minutes, default 15)
  └─ for each ACTIVE GENTRADE connection (all orgs)
       └─ TradingSoStatusService.SyncOrgAsync(orgId)
            1. CRM: deals in this org with TradingSalesOrderId != null
                    and TradingSoApprovalNotifiedAtUtc == null
                    and Status not in (Won, Lost)
            2. ERP: GET sales_orders?id=in.(...)&select=id,soNo,status,grandTotal
            3. for each order whose status is Approved (or beyond — see §5)
                 - stamp TradingSoApprovedStatus / TradingSoApprovalNotifiedAtUtc
                 - Notification{ Type="TradingSoApproved", UserId=deal.OwnerUserId,
                                 ProspectId=deal.Id, Message="SO-2026-0042 approved
                                 in <Company> — mark this deal Won?" }
                 - OpportunityHistory "TradingSoApproved" (audit, not a status change)
       (deal Status is NOT touched here)

User taps the notification → deal detail → "Mark Won" (existing UI, prefilled)
  └─ POST /api/opportunities/{id}/status { status: "Won", closeReason: "ERP SO SO-… approved" }
       └─ existing ChangeStatusAsync — all Won side-effects fire normally
```

**The worker never writes deal status.** That is the whole point of notify-and-confirm,
and it keeps the blast radius to one new column set plus a notification row.

## 4. The multi-SO problem — read it, decide it

Locked decision #5 allows **multiple sales orders per deal, no upsert guard**, and the
deal stores only the **most recent** push. So `TradingSalesOrderId` alone is ambiguous:
a deal with three SOs will only ever be checked against the third.

Two options:

- **(a) Last-SO-wins.** Poll `TradingSalesOrderId` only. Trivial, but a deal whose first
  SO is approved and second is a correction will notify on the wrong one — or not at all.
- **(b) Reverse lookup via `birReference`.** Query
  `sales_orders?birReference=eq.CRM:<orgId>:<dealId>&select=id,soNo,status`. Catches
  every SO for the deal. Costs one query per deal instead of one batched `id=in.(…)`
  for the whole org.

**Recommended: (a) for v1, with the notification naming the specific `soNo`** so a human
can tell which order approved. Revisit if anyone actually pushes multiple SOs per deal —
which, as of today, nobody has. Note (b) would need an ERP index on `birReference` to be
sane at volume.

**Do not** add an `OpportunitySalesOrder` link table for v1. It is the correct long-term
model but it is a migration plus a backfill for a problem no org has hit.

## 5. Which ERP statuses count

`Approved` is the trigger. But an order can move `Draft → Approved → Delivered` between
two polls and we would miss the edge. **Treat `Approved`, `Partial`, `Delivered` and
`Closed` as "approved or beyond"** — all four mean the ERP accepted the order. Ignore
`Draft`; treat `Cancelled` / `Rejected` as no-ops for v1 (a "deal may be dead" notice is
a separate, later feature — do not silently mark anything Lost).

Store the observed status verbatim so the notification can say *"delivered"* rather than
mis-stating *"approved"*.

## 6. Changes required

### API (`MobileCRM/MobileCRM`)

| File | Change |
|---|---|
| `Models/Opportunity.cs` | + `string? TradingSoApprovedStatus` (MaxLength 20), `DateTime? TradingSoApprovedAtUtc`, `DateTime? TradingSoApprovalNotifiedAtUtc`. The last one is the idempotency guard — set once, never notify again. |
| `Data/AppDbContext.cs` | Fluent config for the three; index on `(OrganizationId, TradingSalesOrderId)` filtered `TradingSalesOrderId IS NOT NULL` so the worker's scan is cheap. |
| migration `AddOpportunityTradingSoApproval` | three nullable columns + the index. |
| `Repositories/IConnectionRepository.cs` + impl | + `Task<List<OrganizationConnection>> ListActiveTradingConnectionsAsync(CancellationToken ct)` — **the only method here that is deliberately cross-tenant**, same justification as the other background workers; it enumerates connections, not business data. Comment it so nobody "fixes" it. |
| `Repositories/IOpportunityRepository.cs` + impl | + `GetPushedAwaitingApprovalAsync(int organizationId, CancellationToken ct)` — org-scoped: `TradingSalesOrderId != null && TradingSoApprovalNotifiedAtUtc == null && Status != "Won" && Status != "Lost"`. |
| `Services/Trading/ITradingErpService.cs` + impl | + `Task<List<TradingSalesOrderStatusDto>> GetSalesOrderStatusesAsync(int organizationId, IEnumerable<long> soIds, CancellationToken ct)`. Same shape as `GetCustomersAsync` — `EnsureEnabledAsync`, then `sales_orders?id=in.(…)&companyId=eq.{companyId}&select=id,soNo,status,grandTotal`. **Keep the `companyId` filter** — defence in depth against a cross-company id. Batch ids ~50 per URL to stay under URL length limits. |
| `DTOs/Trading/TradingDtos.cs` | + `TradingSalesOrderStatusDto { long Id; string? SoNo; string? Status; decimal? GrandTotal; }`. |
| `Services/Trading/ITradingSoStatusService.cs` + impl | `SyncAllAsync(ct)` / `SyncOrgAsync(orgId, ct)`. Holds the status-set logic from §5 and the notification write. |
| `Services/Trading/TradingSoStatusBackgroundService.cs` | `BackgroundService`, modelled on `IdleLeadDigestBackgroundService` — interval poll, `TradingSoStatus:Enabled` (default **false**) + `TradingSoStatus:IntervalMinutes` (default 15), wrapped in `IJobHeartbeatService`. |
| `Services/IJobHeartbeatService.cs` | + `JobNames.TradingSoStatus` + entries in `All` and `DisplayName`. |
| `Program.cs` | `AddScoped<ITradingSoStatusService>`, `AddHostedService<TradingSoStatusBackgroundService>`. |
| `DTOs/Opportunities/OpportunityResponse.cs` | surface the three new fields (the web needs them for the banner). |
| `Controllers/TradingSalesOrderController.cs` | + `POST /api/trading/sync-so-status` — `[RequireAdmin]`, runs `SyncOrgAsync` for the caller's org on demand. Makes this testable without waiting on the timer and without a redeploy. |

**No new close endpoint.** Confirmation goes through the existing
`POST /api/opportunities/{id}/status`.

### Web (`CRMMHIWEB/crmmhiweb`)

- `OpportunityDetailModal` — when `tradingSoApprovedStatus` is set and the deal is still
  Open, show an inline banner: *"SO-2026-0042 was approved in the ERP"* + a **Mark Won**
  button that calls the existing status endpoint with a prefilled close reason.
- Notification list — render `TradingSoApproved` with a deal deep-link. Check whether the
  list has a `switch` on `Type` needing a new arm, or falls through to a generic row.
- `src/models/opportunity.ts` + `src/types/opportunity.types.ts` — the three new fields.

### Mobile

Out of scope — mobile is already out of sync with the July token pivot
(`generaltradingsalesorder.md`, 🟡 Medium). This ships API + web only.

## 7. Ordering — do these first

1. **The DataProtection key-ring fix** (`SESSION_HANDOFF_2026-08-24.md` §4/§10). This
   worker decrypts a stored connection key **on every tick**, on the server, unattended.
   With the current bare `AddDataProtection()`, the first container restart turns this
   feature into a log full of decryption failures. **Non-negotiable prerequisite.**
2. **Commit the working tree** (§9 of that handoff). There is still no commit that
   matches the production database; building on top of that is building on sand.
3. Only three of six connected orgs have real ERP data (Penta Hive, LUFTCRETE, Fortify).
   ACS / Paylalo / APEX are empty shells with no `accounting_branches`, so they cannot
   create sales orders at all — **this feature is dark for them until the ERP is populated.**

## 8. Test plan

Local, against the live ERP with a real connection (LUFTCRETE / org 9 is the control —
it has branches and inventory):

1. Push a Draft SO from a deal → confirm the three existing `TradingSalesOrder*` columns stamp.
2. Approve it **in the ERP** (a direct status update on `sales_orders` — this is a write to
   the live ERP; use the ZZ-TEST company, and clean up afterwards).
3. `POST /api/trading/sync-so-status` → expect exactly one notification, deal still Open.
4. Call it again → **expect zero new notifications** (the `NotifiedAtUtc` guard).
5. Mark Won from the banner → verify `OpportunityHistory` records the status change and
   the dashboard `WonValue` moves.
6. Negative: a `Draft` order produces nothing; a `Cancelled` order produces nothing.
7. Negative: an org with no GENTRADE connection is skipped silently, not thrown on.

## 9. Open questions for Ken

1. **Who gets the notification** — the deal owner only, or org Admins too? (Assumed:
   owner only, matching every other notification in the system.)
2. **Google Chat?** There is a Chat notification path (`Services/GoogleChat`,
   `NotifyDealOwnerAsync`). Should an ERP approval also post to Chat, or stay in-app?
   (Assumed: in-app only for v1.)
3. **Cancelled / Rejected** — silent for now, per §5. Confirm that's acceptable, or
   whether a "your ERP order was rejected" notice is wanted in the same pass.

---

## 10. 2026-09-01 — IMPLEMENTED (API + web)

Built to the plan above. Nothing has run against the live ERP yet — §8 is still the
outstanding work.

### API — files changed

| File | Change |
|---|---|
| `Models/Opportunity.cs` | + `TradingSoApprovedStatus` (20), `TradingSoApprovedAtUtc`, `TradingSoApprovalNotifiedAtUtc` |
| `Data/AppDbContext.cs` | max-length + filtered index `(OrganizationId, TradingSalesOrderId) WHERE TradingSalesOrderId IS NOT NULL` |
| `Migrations/…_AddOpportunityTradingSoApproval` | 3 nullable columns + the index. **Clean** — nothing else swept in, which also confirms the model and the DB were otherwise in sync. |
| `Repositories/IConnectionRepository.cs` + impl | + `ListActiveTradingConnectionsAsync` (cross-tenant by design, commented) |
| `Repositories/IOpportunityRepository.cs` + impl | + `GetPushedAwaitingApprovalAsync(orgId, ct)` |
| `Services/Trading/ITradingErpService.cs` + impl | + `GetSalesOrderStatusesAsync` — PostgREST `sales_orders?companyId=eq.N&id=in.(…)`, batched 50/URL |
| `DTOs/Trading/TradingDtos.cs` | + `TradingSalesOrderStatusDto`, `TradingSoSyncResult` |
| `Services/Trading/ITradingSoStatusService.cs` + `TradingSoStatusService.cs` | **new** — the sweep |
| `Services/Trading/TradingSoStatusBackgroundService.cs` | **new** — interval worker, heartbeat-wrapped |
| `Services/IJobHeartbeatService.cs` | + `JobNames.TradingSoStatus` (+ `All`, `DisplayName`) |
| `Program.cs` | scoped service + hosted service registration |
| `Controllers/TradingSalesOrderController.cs` | + `POST /api/trading/sync-so-status` `[RequireAdmin]` |
| `DTOs/Opportunities/OpportunityResponse.cs`, `Services/OpportunityService.cs` | surface + map the 3 new fields |
| `appsettings.json` | `TradingSoStatus: { Enabled: false, IntervalMinutes: 15 }` |

Two deviations from the plan, both deliberate:

- **The sweep writes notifications through `AppDbContext` directly**, not
  `INotificationRepository.CreateRangeAsync`. That repo method calls `SaveChangesAsync`
  itself and takes no `CancellationToken`; going through the context puts the deal
  stamps, the history rows and the notifications in **one** save, so a deal can never
  end up marked notified without its notification existing.
- **The web banner is not gated on org type or the trading `/status` probe.** The
  approval stamp only ever exists on a GENERAL deal that was actually pushed, and an
  approved deal should stay closable even if the connection is later revoked.

### Web — files changed

`src/types/trading.types.ts` (+`TradingSoSyncResult`), `src/services/tradingService.ts`
(+`syncSoStatus`), `src/types/opportunity.types.ts` (+3 fields),
`src/pages/Opportunities/components/OpportunityDetailModal.tsx` (approval banner +
`handleMarkWon`, which calls the existing `opportunitiesService.changeStatus`).

### ⚠️ Gap found during implementation — the web has no notification UI

`Notification` rows are consumed by **mobile only**. The web app has no bell, no
notification list — `AppLayout` only registers FCM. So on web, the *notify* half of
"notify & confirm" is currently **invisible**: the owner sees the prompt only when they
open the deal, via the new banner.

Three ways to close it, needing a decision (see §9 Q1/Q2):
1. Build a notification bell + list on web (largest, and useful well beyond this feature).
2. Fan out to Google Chat via the existing `NotifyDealOwnerAsync` path — cheapest real
   nudge, since Chat is already how reps get told about deals.
3. Send Expo/FCM push from the sweep the way `NotificationService` does for its own
   notifications — reaches mobile devices, but mobile's trading UI is still broken.

**The banner works today regardless.** But do not describe this as "the owner gets
notified" on web until one of the above is done.

### Still to do

1. **Everything in §8** — no part of this has touched a live ERP.
2. The §7 prerequisites (key-ring fix; commit the working tree) remain unmet.
3. Decide the notification-delivery gap above.
