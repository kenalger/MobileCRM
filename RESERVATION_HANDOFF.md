# Reservation Handoff (Deal → Reservation, REALTY only)

**Date:** 2026-06-02
**Status:** Phase 1 shipped — backend (CRM API) + web frontend (CRMMHIWEB) + mobile frontend (MHIMOBILECRM) all green. Two migrations (`AddReservations`, `AddReservationItems`) auto-apply at startup. Build clean on all three projects.

**2026-06-02 update — multi-unit support added.** Trading-mode REALTY deals can carry multiple lots; the reservation now snapshots every `OpportunityItem` into a sibling `ReservationItem` table. The view page shows a Units table on multi-unit reservations and keeps the inline form-style rows on single-unit ones.

**2026-06-02 update — re-sync items.** New endpoint `POST /api/reservations/{id}/resync-items` re-pulls the items[] list from the linked deal while in Draft. Surfaced as a "Re-sync items from deal" button on the web + mobile view pages. Use this when (a) the reservation predates the Phase 9 items table (legacy rows have `items.length === 0`), or (b) the deal's items were edited after the original convert and the reservation needs a fresh snapshot. Also refreshes TCP and the headline single-unit fields, then recomputes Net using the existing Discount.

**2026-06-02 update — transfer fees removed.** Re-read of F-SAM-004 confirmed the 6.5% "MOVE IN and TRANSFER fees" line is **Exclusive of** the contract price — the buyer pays it separately at turnover, NOT on the reservation. `RecomputePricing` and the convert flow now both set `TransferFeeRate` / `TransferFees` to 0 and `GrandTotal == NetTotal`. Web + mobile UI dropped the Transfer Fees row; the bottom line is now "Total (Net of discount)" with a small footnote explaining the off-reservation fee. Columns kept in the schema (no migration) so older reservations still parse — they're just always zero from here on.

Spec: [Skills/Reservation.md](./MobileCRM/Skills/Reservation.md). Builds on [INVENTORY_SYNC_HANDOFF.md](./INVENTORY_SYNC_HANDOFF.md) for the deal/unit data that gets snapshotted at convert time, and on [ORGANIZATION_TYPE_HANDOFF.md](./MobileCRM/ORGANIZATION_TYPE_HANDOFF.md) for the REALTY gate.

---

## TL;DR

A sales rep on a REALTY-typed org clicks **Convert to Reservation** on a deal. The server snapshots the deal (customer, unit label, TCP) into a Reservation row in `Draft` status, generates a unique `RSV-{yyyy}-{seq}` number, and returns the new id. The frontend routes the user to the **Reservation View page** at `/reservations/{id}` where they finish entering payment terms + reservation-fee details, then click **Submit**. An **Admin or CoAdmin** opens the same page, sees an **Approve** card, and clicks Approve — the server records `ApprovedByUserId` + `ApprovedAtUtc` and flips status to `Approved`. Cancellation works from any non-cancelled status.

No customer email, no PDF generation, no PDMS sync-back. Records-only.

Lifecycle: `Draft → Pending → Approved`. `Cancelled` is the terminal flip from any non-cancelled state.

---

## What's where

```
CRM API (MobileCRM/)
├── Models/
│   ├── Reservation.cs                    (status + signatures + pricing + fee fields)
│   ├── ReservationPaymentTerms.cs        (1:1; all 4 payment modes' fields nullable)
│   ├── ReservationCoBuyer.cs             (0..N; the "We" half of "I/We")
│   ├── ReservationItem.cs                (1-N; one row per source-deal OpportunityItem)
│   └── ReservationStatusEvent.cs         (append-only audit log)
├── DTOs/Reservations/
│   └── ReservationDtos.cs                (Save/Submit/Approve/Cancel requests, list + detail responses, ReservationConstants)
├── Repositories/
│   ├── IReservationRepository.cs
│   └── ReservationRepository.cs          (paged list with org+status+search, GetByDeal active-only filter)
├── Services/Reservations/
│   ├── IReservationService.cs
│   ├── ReservationService.cs             (all lifecycle methods + mapping)
│   └── ReservationNumberGenerator.cs     (per-org+year sequence)
├── Filters/
│   └── RequireRealtyOrgAttribute.cs      (NEW: 403s when OrganizationType != REALTY)
├── Controllers/
│   └── ReservationsController.cs         (8 endpoints under /api/reservations)
└── Migrations/
    ├── 20260602__AddReservations.cs      (auto-applied at startup via db.Database.Migrate())
    └── 20260602__AddReservationItems.cs  (1-N items table for multi-unit deals)

CRM Web (CRMMHIWEB/crmmhiweb/)
├── src/types/reservation.types.ts
├── src/services/reservationsService.ts
├── src/store/useReservationsStore.ts     (registered in resetOrgStores.ts)
├── src/pages/Reservations/
│   ├── Reservations.tsx                  (list + status chips + search + pagination)
│   ├── ReservationDetail.tsx             (view page — convert landing)
│   └── components/
│       ├── PaymentTermsCard.tsx          (mode-specific sub-form)
│       ├── ApprovalCard.tsx              (single-step approval card)
│       └── StatusTimeline.tsx            (audit log render)
├── src/pages/Opportunities/components/OpportunityDetailModal.tsx  (Convert/View CTA added)
├── src/router/routes.ts                  (RESERVATIONS, RESERVATION_DETAIL)
├── src/router/index.tsx                  (routes registered under AppLayout)
└── src/layouts/AppLayout/AppSidebar.tsx  (new "Realty" group, REALTY-org gated)

CRM Mobile (MHIMOBILECRM/)
├── src/models/reservation.ts
├── src/services/reservations-api.ts
├── src/stores/use-reservations-store.ts  (registered in reset-org-stores.ts)
├── app/reservations/
│   ├── index.tsx                          (list screen route)
│   └── [id].tsx                           (detail screen route)
├── src/features/reservations/components/
│   ├── reservations-list-screen.tsx       (list + StatusPill export)
│   └── reservation-detail-screen.tsx      (view + payment terms + acknowledge + actions + timeline)
└── src/features/opportunities/components/opportunity-detail-screen.tsx  (Convert CTA added)
```

---

## API endpoints

All under `/api/reservations`, gated by `[Authorize] + [RequireOrganization] + [RequireRealtyOrg]`.

### Read
| Method | Path | Notes |
|--------|------|-------|
| GET | `/api/reservations` | Paged. Query: `page`, `pageSize`, `status?`, `search?` (matches reservation number, customer name, project name) |
| GET | `/api/reservations/{id:guid}` | Full detail with payment terms, co-buyers, status events |
| GET | `/api/reservations/by-deal/{opportunityId:guid}` | Active (non-cancelled) reservation for a deal, or 404. Used by the deal detail to decide Convert vs View |

### Lifecycle (POST-only)
| Method | Path | Body | Effect |
|--------|------|------|--------|
| POST | `/api/reservations/from-deal/{opportunityId:guid}` | empty | Creates Draft from deal. 409 with body `{ reservationId, reservationNumber }` when active reservation already exists. |
| POST | `/api/reservations/{id:guid}/save-draft` | `SaveReservationDraftRequest` | Partial-update edits while Draft. Recomputes Net/Transfer/Grand on every save. |
| POST | `/api/reservations/{id:guid}/submit` | `{ nonRefundableAcknowledged: true }` | Draft → Pending. Validates payment mode + fee method (+ check no. when method=Check). Freezes pricing. |
| POST | `/api/reservations/{id:guid}/approve` | `{ notes? }` | Pending → Approved. **Admin or CoAdmin only** (403 otherwise). Records `ApprovedByUserId` + `ApprovedAtUtc`. |
| POST | `/api/reservations/{id:guid}/cancel` | `{ reason }` | Any non-Cancelled status → Cancelled. Records `CancelledByUserId` + `CancelledAtUtc` + reason. |
| POST | `/api/reservations/{id:guid}/resync-items` | empty | **Draft only.** Replaces items[] with a fresh snapshot of the source deal's `OpportunityItems`. Refreshes TCP + headline unit fields and recomputes pricing. Recovers pre-Phase-9 reservations and ones that got out of sync after the deal was edited. |

### Role gating
| Endpoint | Role required |
|---|---|
| convert / save-draft / submit | Reservation's `AgentUserId` (the rep) or any Admin/CoAdmin |
| approve | **Admin** or **CoAdmin** (enforced server-side via JWT Role claim) |
| cancel | The rep who created it, or Admin/CoAdmin |
| read endpoints | Any org member |

---

## Data model

### `Reservations` (main row)

Frozen-at-convert: `OpportunityId`, `PersonId`, `AgentUserId`, `ProjectName`, `UnitTypeCode`, `UnitNumber`, `TotalContractPrice`, `ReservationNumber`.

Rep-editable while Draft: `ReservationDate`, `BuyerResidence`, `ProjectLocation`, `DiscountAmount`, `PaymentMode`, `ReservationFeeAmount/Method/CheckNo/CheckDate/Branch/Purpose`.

Server-managed: `Status`, `NetTotal`, `TransferFeeRate`, `TransferFees`, `GrandTotal` (recomputed every save while Draft; frozen on submit), `SubmittedAtUtc`, `NonRefundableAcknowledgedAtUtc`, `ApprovedByUserId`, `ApprovedAtUtc`, `CancelledAtUtc`, `CancellationReason`, `CancelledByUserId`, timestamps.

### `ReservationPaymentTerms` (1:1)

All nullable. The rep picks a `PaymentMode` and fills the relevant subset:
- **SpotCash** → `RemainingBalance`, `BalanceDueDate`
- **Financing** → `DownPayment*`, `MonthlyPayment`, `TermFrom/To`, `Balloon*`, `BalancePercent`
- **BankFinancing** / **PagIbigFinancing** → financing fields + `LenderName`, `LenderRatio` (default 15/85 vs 20/80)

### `ReservationCoBuyers` (0..N)

`DisplayName` + `SortOrder`. Replace-wholesale on every save-draft.

### `ReservationItems` (1-N)

Every `OpportunityItem` on the source deal becomes one row here at convert time. Fields:

```text
Id                  Guid (PK)
ReservationId       Guid FK (cascade)
ItemName            string(200)   -- original deal-item label
UnitNumber          string(50)?   -- parsed from "L08 · EXP-626" format if applicable
UnitTypeCode        string(50)?   -- parsed from same
FloorAreaSqm        decimal(18,2)?
RemoteUnitId        string(64)?   -- not populated today (see "Items[0] heuristic" gotcha)
Quantity            decimal(18,2)
Price               decimal(18,2)
LineTotal           decimal(18,2) -- Quantity × Price, frozen at convert
SortOrder           int
```

The headline `Unit*` fields on `Reservation` mirror `Items[0]` for back-compat with the single-unit form-style display. The view pages show the full table when `items.length > 1` and hide the inline single-unit rows in that case.

### `ReservationStatusEvents` (append-only)

`(FromStatus, ToStatus, ActorUserId, Notes, CreatedAtUtc)`. One row written on every transition (convert, submit, approve, cancel). Drives the timeline card on the view page.

### Constraints

- Unique filtered index on `(OpportunityId)` where `Status <> 'Cancelled'` — at most one non-cancelled reservation per deal. Allows re-conversion after a cancel.
- Unique index on `(OrganizationId, ReservationNumber)` — number is server-generated as `RSV-{yyyy}-{seq}` per org. Sequence resets each year.

---

## Frontend behavior

### Convert flow

1. CRM Web/Mobile: deal detail (modal/screen) probes `GET /api/reservations/by-deal/{id}` on open. The button label flips between **Convert to Reservation** and **View Reservation** based on the response.
2. Click Convert → `POST /api/reservations/from-deal/{id}`. On 200: navigate to `/reservations/{newId}`. On 409: redirect to the existing reservation id from the response body (handles race conditions and double-clicks).

### View page (the convert landing)

Single scrollable layout. Renders the same shape regardless of status — fields gate edit-ability on `status === 'Draft'`. Sections:

1. **Customer** — name (read-only from deal), date, residence, co-buyer chip list.
2. **Property** — name + unit details from the snapshot (read-only); location is editable since PDMS doesn't carry it.
3. **Pricing** — TCP read-only, Discount editable; Net/Transfer/Grand recompute live as the rep types.
4. **Payment Terms** — mode selector + per-mode sub-form (`PaymentTermsCard` on web, inline `PaymentTermsFields` on mobile).
5. **Reservation Fee** — amount (default 10,000 PHP, editable), Cash/Check toggle, check details when Check.
6. **Acknowledgment** — non-refundable checkbox (required before Submit).
7. **Approval card** — visible from Pending onward. Admin/CoAdmin sees Approve button; everyone else sees "Awaiting approval" with the approver's name + timestamp once Approved.
8. **Action bar** — Save Draft / Submit / Cancel, gated by status + role.
9. **Status timeline** — collapsed by default. Lists every `ReservationStatusEvent` with actor + when + notes.

### Listing page

`/reservations`. Paged list, status chip filters (All / Draft / Pending / Approved / Cancelled), search box (matches reservation number, customer name, project name). Each row shows: number, status pill, customer, project + unit, agent, approver (if any), grand total, created date. Click → view page.

### Sidebar / navigation

- Web: new **Realty** group below the main nav, only renders when `organization.organizationType === 'REALTY'`. Single entry: **Reservations**.
- Mobile: no nav drawer changes; users reach the list via the Reservations route after going through a converted deal, or directly via the URL. (Future: add to the tab bar or settings menu.)

---

## Defaults baked in (Phase 1)

These are hardcoded in `DTOs/Reservations/ReservationDtos.cs::ReservationConstants`. Refactor to per-org settings later if a non-MPDI realty org ever onboards:

- `DefaultReservationFee` = 10000 PHP
- `DefaultTransferFeeRate` = 0.065 (6.5%)
- `NumberFormat` = `RSV-{yyyy}-{seq:0000}`
- `DownPaymentPercent` default = 15%, `BalancePercent` default = 85%, `DownPaymentMonths` default = 24
- Bank ratio default = 15/85, PAG-IBIG ratio default = 20/80

---

## Deployment checklist

### CRM API

1. EF migration `20260602__AddReservations` auto-applies on startup via `db.Database.Migrate()` — no manual step.
2. No new env vars or secrets.
3. The new `[RequireRealtyOrg]` filter relies on the existing `Organization.OrganizationType` column (added in the [Organization Type handoff](./MobileCRM/ORGANIZATION_TYPE_HANDOFF.md)). If you have a production org without an explicit type set, the gate 403s — admins go through the existing setup-status popup to pick a type.

### CRM Web

1. Hard-refresh after deploy so the new sidebar entry shows up.
2. Route `/reservations` and `/reservations/:id` are now under the protected AppLayout.

### CRM Mobile

1. First `expo start` after pulling will regenerate typed routes for `/reservations/index` and `/reservations/[id]`. The two `as any` casts in `reservations-list-screen.tsx` and `opportunity-detail-screen.tsx` can be removed once typegen has run (cosmetic; runtime works either way).

---

## Gotchas / lessons

### 1. Items[0] heuristic at convert

The reservation snapshots `Opportunity.Items[0].ItemName` and parses it as `"L08 · EXP-626"` → `UnitNumber = "L08"`, `UnitTypeCode = "EXP-626"`. For deals that were created through the [inventory picker](./INVENTORY_SYNC_HANDOFF.md), this works because the picker writes that exact format. For free-text deals it's best-effort — the parser falls back to `(label, null)`. The rep edits any wrong values on the view page while still in Draft.

A cleaner fix would be to store `RemoteUnitId` directly on `OpportunityItem` so the snapshot resolves the unit deterministically. Not in scope for Phase 1; tracked under § Future work.

### 2. Single approval step (not three)

The paper form has three signature lines (SAE, SMD, VPP/BUH). On purpose, the CRM models a **single** approval step done by Admin or CoAdmin — see Skills/Reservation.md § "Approval (system-side)" for the rationale. The other two signatures continue to happen on the physical form, outside the system. If the business later wants the full 3-step workflow, the data model can accommodate it by extending `Reservation` with two more nullable `*ApprovedByUserId/AtUtc` pairs and adding more endpoints; the current `Pending → Approved` transition becomes `Pending → AwaitingSmd → AwaitingBuh → Approved`.

### 3. Number generator is sequence-by-count

`ReservationNumberGenerator.NextAsync` counts existing rows for the (org, year) bucket and adds 1. Two concurrent converts in the same second could pick the same sequence and one of them gets a unique-violation. In dev that's fine; for production volume, swap to a real DB sequence (`CREATE SEQUENCE reservations_seq_{org}_{year}`) or a per-org row lock. Today the unique index `(OrganizationId, ReservationNumber)` is the safety net.

### 4. Pricing freeze on submit

`NetTotal`, `TransferFees`, `GrandTotal` are stored on the row (not computed-on-read) so the printed audit always matches what was signed. `RecomputePricing()` runs on every save-draft AND once more inside Submit before flipping status. After submit, these fields don't change unless the row is cancelled and a new reservation is created from the deal.

### 5. Re-conversion after cancel

The unique filtered index on `(OpportunityId)` excludes `Status = 'Cancelled'`. So if a reservation is cancelled, the rep can immediately convert the deal again — a fresh Reservation is born in Draft. The cancelled row stays in the database (audit), and the deal's reservation history can be seen by listing reservations filtered by `OpportunityId` (no UI for that yet — `by-deal` only returns the active one).

### 6. Mobile typed-routes lag

Expo Router writes a `.expo/types/router.d.ts` from `app/` on dev-server start. Newly added routes aren't in the type union until `expo start` runs once. The list + Convert CTA cast the pathname `as any` so TS doesn't choke before the regen. Remove the casts once your dev cycle picks them up.

---

## Future work

- [ ] **PDMS sync-back on Approved.** When a reservation hits `Approved`, push the unit's status `Available → Reserved` to PDMS via the connection bridge with a new `kind: 'unit.status'` ingest payload. Reuses everything from INVENTORY_SYNC_HANDOFF.
- [ ] **Persist `RemoteUnitId` on `OpportunityItem`.** Stops the parse-the-label heuristic; convert becomes deterministic. Small schema change + frontend tweak.
- [ ] **PDF / print of the F-SAM-004 form.** A browser-print route (HTML/CSS template that matches the docx) is the cheapest path; server-side PDF (Puppeteer/QuestPDF) is the durable path.
- [ ] **Reservation expiry.** Auto-flip to `Expired` (new status) when no down-payment activity within a configurable window (default 30 days). Hosted service pattern, like `ConnectionCleanupService`.
- [ ] **Receipt / OR tracking.** Link the 10K reservation fee to the finance-issued Official Receipt number.
- [ ] **Bulk re-assign.** When a rep leaves, hand-off their open reservations to another agent. Mirrors the existing prospect re-assignment plumbing.
- [ ] **Per-org reservation-fee + transfer-rate settings.** Lift `ReservationConstants` defaults into per-org columns or a settings JSON so non-MPDI realty orgs can override.
- [ ] **3-step approval (if product asks).** Extend the model with SAE/SMD/BUH nullable approval pairs; add endpoints; reshape the approval card into a 3-pill rail.

---

## Open follow-ups (acknowledged but skipped in Phase 1)

- **`Organization.LegalName`** — only mattered for the printed "Payable to MPDI" line, which Phase 1 doesn't generate.
- **3-step approval workflow** — see § Future work above.
- **Multi-buyer with full PII for each co-buyer** — current model only stores the co-buyer's display name. Add fields if product wants residence/phone/etc. per co-buyer.
- **Unit-lock at reservation create** — concurrent reservations on the same unit aren't blocked at the DB layer. Last-to-submit wins; rare in practice since one rep owns a deal. Add a unit-lock table if business needs it.
