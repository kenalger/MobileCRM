# Deal → Reservation conversion (REALTY only)

**Date:** 2026-06-02
**Status:** IN PROGRESS — implementing per §10.

**Open-question decisions (sign-off taken 2026-06-02):**
- Q1 Project Location → leave blank for the rep to type. PDMS doesn't carry it today.
- Q2 Reservation fee (PHP 10,000) → hardcoded constant in `ReservationConstants.cs` for MVP. Refactor to per-org settings later if any other realty org onboards.
  - ~~Transfer rate (6.5%)~~ → **REMOVED in Phase 11.** Re-read of the form showed the fee is "Exclusive of" the contract price — paid by the buyer at turnover, not on the reservation.
- Q3 Organization legal name → skip. Only mattered for the printed form, which is out of Phase 1 scope.

**Phase progress:**
- [x] Phase 1 — data model + migration ✅ done 2026-06-02 (4 models, AppDbContext fluent config, migration `20260602__AddReservations`)
- [x] Phase 2 — `RequireRealtyOrg` filter ✅ done 2026-06-02 (`Filters/RequireRealtyOrgAttribute.cs`)
- [x] Phase 3 — read endpoints + service + repository ✅ done 2026-06-02 (`Repositories/{I,}ReservationRepository.cs`, `Services/Reservations/{I,}ReservationService.cs`, `Controllers/ReservationsController.cs`, DTOs, DI). Implements `GET /api/reservations`, `GET /api/reservations/{id}`, `GET /api/reservations/by-deal/{opportunityId}`. Lifecycle methods stubbed with NotImplementedException.
- [x] Phase 4 — convert endpoint ✅ done 2026-06-02 (`POST /api/reservations/from-deal/{opportunityId}`, `ReservationNumberGenerator`, snapshots deal name + parsed unit label + TCP + transfer fees, writes Draft StatusEvent). 409 with existing id when active reservation already exists.
- [x] Phase 5 — save-draft + submit ✅ done 2026-06-02 (`POST /api/reservations/{id}/save-draft`, `POST /api/reservations/{id}/submit`). Save-draft only writes fields the client supplied (partial-update semantics) and recomputes pricing. Submit validates payment mode + fee method + check no. when method=Check, locks pricing, writes a `Draft→Pending` StatusEvent.
- [x] Phase 6 — approve + cancel endpoints ✅ done 2026-06-02 (`POST /api/reservations/{id}/approve`, `POST /api/reservations/{id}/cancel`). Approve gated on JWT Role == Admin|CoAdmin (403 otherwise); records `ApprovedByUserId` + `ApprovedAtUtc`. Cancel records reason + actor and writes a StatusEvent. **Backend complete** — all 8 endpoints live and building clean.
- [x] Phase 7 — Web list + view page ✅ done 2026-06-02. Files: `src/types/reservation.types.ts`, `src/services/reservationsService.ts`, `src/store/useReservationsStore.ts` (registered in `resetOrgStores`), `src/pages/Reservations/Reservations.tsx` (list with status chips + search + pagination), `src/pages/Reservations/ReservationDetail.tsx` (view page with all sections + actions), `src/pages/Reservations/components/{PaymentTermsCard,ApprovalCard,StatusTimeline}.tsx`, routes registered, sidebar gets a Realty group with the Reservations entry (gated on `organizationType === 'REALTY'`), Convert/View CTA wired into `OpportunityDetailModal`.
- [x] Phase 8 — Mobile list + view page ✅ done 2026-06-02. Files: `src/models/reservation.ts`, `src/services/reservations-api.ts`, `src/stores/use-reservations-store.ts` (registered in `reset-org-stores`), `app/reservations/index.tsx`, `app/reservations/[id].tsx`, `src/features/reservations/components/{reservations-list-screen,reservation-detail-screen}.tsx`. Convert CTA wired into `opportunity-detail-screen.tsx` (REALTY only).
- [x] Phase 9 — multi-unit reservation items ✅ done 2026-06-02. New `ReservationItem` table (1-N with `Reservation`) snapshots every `OpportunityItem` at convert time. Migration `AddReservationItems` auto-applies. Read endpoints + DTOs surface `items[]`. Web + mobile view pages render a Units table when `items.length > 1`; single-unit reservations keep the inline form-style rows.
- [x] Phase 10 — re-sync items from deal ✅ done 2026-06-02. `POST /api/reservations/{id}/resync-items` (Draft-only) re-snapshots the items[] list from the linked deal's current `OpportunityItems`, also refreshes TCP/headline-unit fields, recomputes pricing, and writes a status event. Web + mobile view pages get a "Re-sync items from deal" button in the action bar. Recovers reservations that pre-date the items table or got out of sync because the deal was edited after the original convert. Frontend also guards `current.items ?? []` so a stale CRM API (pre-Phase 9) can't crash the page.
- [x] Phase 11 — drop transfer fees ✅ done 2026-06-02. Re-read of F-SAM-004 confirms the 6.5% "MOVE IN and TRANSFER fees" line is **Exclusive of** the contract price — buyer pays it separately at turnover, NOT on the reservation. Removed the transfer-fee math everywhere: `RecomputePricing` sets `TransferFeeRate` / `TransferFees` to 0 and `GrandTotal = NetTotal`; convert-from-deal same; web + mobile UI removed the Transfer Fees row and renamed Grand Total to "Total (Net of discount)" with a small footnote about the off-reservation fee. Columns kept in the schema (no migration) so old data still parses.
- [x] Phase 12 — Payment Computation & Transactions (backend) ✅ done 2026-06-03. Ports the equity → amortization schedule generator + per-row receipt tracking from `RealtyReservationAPI`. New tables: `ReservationPaymentPlan` (1:1), `ReservationPaymentScheduleRow` (1-N, types Equity/Balloon/Amortization), `ReservationPaymentTransaction` (append-only, FK→row is SetNull). Migration `AddReservationPayments` auto-applies. Pure schedule math lives in `Services/Reservations/ReservationScheduleBuilder.cs` (Validate / Compute / BuildEquitySchedule / BuildAmortization). Repository `IReservationPaymentRepository` provides single-pass detail read, equity-lock signal, and add/remove helpers. Service `IReservationPaymentService` enforces: REALTY gate, **status ∈ {Pending, Approved} for all compute + record paths** (Drafts blocked — see status-gate revision below), equity-lock on `Compute` once any Reservation/Equity txn exists (409 `EquityLocked`), equity-completion required for `UpdateAmortization` and stage=Amortization payments (409 `EquityNotComplete`), per-row anti-overpayment, stage/type alignment. 5 new endpoints on `ReservationsController`: `POST /api/reservations/{id}/payments/compute-equity` (dry-run preview), `POST .../compute` (persist), `POST .../update-amortization`, `POST .../record`, `GET /api/reservations/{id}/payments`. DI registered in `Program.cs`. See `Skills/paymentreservationprocess.md` for the full spec.
- [x] Phase 12.1 — Status gate revision ✅ done 2026-06-04. Original implementation required `Approved` for compute/update-amortization and let `ReservationFee` receipts happen at any status (including Draft). User flagged that a still-mutable Draft shouldn't accept payment terms or money. Replaced `LoadApprovedReservationAsync` with `LoadActionableReservationAsync` (allows Pending or Approved). `RecordPaymentAsync` now enforces the same gate for **every** stage — the carve-out that let ReservationFee receipts happen pre-Approval is gone. Drafts and Cancelled reservations return 400 with a "must be submitted for approval" message. Saved as feedback memory `feedback_reservation_payment_gate.md` so the rule survives future sessions.
- [x] Phase 13a — Web payment UI ✅ done 2026-06-03 (UI), gate change applied 2026-06-04. New folder `CRMMHIWEB/.../pages/Reservations/components/payments/` with `PaymentsCard` (entry), `FinancialBreakdownCard`, `PaymentScheduleTable`, `ComputePaymentDialog`, `RecordPaymentDialog`. Companion `reservationPayment.types.ts`, `reservationPaymentsService.ts`, `useReservationPaymentsStore.ts` (registered in `resetOrgStores`). `ReservationDetail.tsx` mounts `<PaymentsCard>` when status ∈ {Pending, Approved, Cancelled} — Cancelled stays for the read-only ledger. Action buttons (Compute, Record Reservation Fee, per-row Record) are gated on `canTakeActions = isPending || isApproved`. Phase tabs auto-flip to Amortization when equity is paid; Compute button morphs to "Recompute" → "View terms" depending on equity-lock state. Stat strip surfaces reservation/equity/amortization/grand. Per-row Record button is hidden on Paid rows and capped by the row balance client-side; server still enforces.
- [ ] ~~Phase 13b — Mobile payment UI~~ — **CANCELLED 2026-06-04**. Payment compute + tracking moves out of CRM entirely (see `Skills/PDMSReservationHandoff.md`). Mobile only needs the new "Send to PDMS" button now, not a payments UI.
- [x] Phase 15 — CRM teardown of Phase-12 payment system + push-to-PDMS handoff ✅ done 2026-06-04. CRM no longer owns payment computation; PDMS does. CRM keeps only the lightweight `ReservationPaymentTerms` form header + `ReservationFeeAmount` receipt. New `POST /api/reservations/{id}/push-to-pdms` endpoint (manual button on web + mobile when Approved && !pushed). Full details in `Skills/PDMSReservationHandoff.md`.
- [x] Phase 14 — Drop BuyerResidence + Co-buyers from the form ✅ done 2026-06-04. User feedback: the "of legal age, resident of…" residence field and the co-buyers chip list weren't useful on the system side (they exist on the F-SAM-004 paper form but reps weren't filling them in). Removed from web (`ReservationDetail.tsx` — Row + Textarea + chip UI + draft seeding + coBuyerInput state + add/remove helpers) and mobile (`reservation-detail-screen.tsx` — Residence Field + draft seeding). Dropped `BuyerResidence` and `CoBuyerNames` from `SaveReservationDraftRequest` on both clients and the C# DTO; removed the corresponding apply blocks in `ReservationService.SaveDraftAsync`. **Kept intentionally:** `Reservation.BuyerResidence` column + `ReservationCoBuyer` table + response-DTO fields stay so historical data isn't lost and no migration is needed. If we later want to scrub the schema, write a `DropBuyerResidenceAndCoBuyers` migration.

Source form: `F-SAM-004 Reservation Agreement.docx` (MYVAN PROPERTIES AND DEVELOPMENT, INC. — MPDI). Internal record that captures the unit a buyer has reserved and the payment plan that locks it.

---

## ⚠️ Hard rules

- Feature gates on **`Organization.OrganizationType == 'REALTY'`** — the module flag, not the legacy `BusinessType`. Same gate pattern as the existing PDMS inventory pickers ([INVENTORY_SYNC_HANDOFF.md](../../INVENTORY_SYNC_HANDOFF.md)).
- Only **GET** and **POST** — no PUT/PATCH/DELETE. Status changes go through POST action endpoints.
- **No hard deletes.** Cancellation flips status; row stays for audit.
- Multi-tenant isolation: every query scopes by `OrganizationId` from the JWT claim.
- **Records-only feature.** No email to customers, no PDF download in Phase 1. The reservation is an internal record in the CRM, period.

---

## 1. Goal

A sales rep on a REALTY org converts a **Deal** into a **Reservation** with one click. The convert action routes them straight to the Reservation View page, where they finish entering payment terms.

```
[Deal Detail]  ─── click "Convert to Reservation" ──►  POST /api/reservations/from-deal/{opportunityId}
                                                              │
                                                              │ creates Draft, pre-fills the customer + unit
                                                              │ from the deal, returns the new id
                                                              ▼
                                                       redirect: /reservations/{newId}
                                                              │
                                                              ▼
                                                       ┌────────────────────────────────┐
                                                       │ Reservation View page          │
                                                       │ (= the page user lands on)     │
                                                       │                                │
                                                       │ Rep fills in:                  │
                                                       │   • discount                   │
                                                       │   • payment terms              │
                                                       │   • reservation fee details    │
                                                       │   • acknowledgment             │
                                                       │ → Save Draft / Submit          │
                                                       └────────────────────────────────┘
```

Two pages total:

- **Listing page** at `/reservations` — all reservations for the org, with status chip, search, filter.
- **View page** at `/reservations/{id}` — post-conversion landing. Same page used for editing the draft AND for read-only display once Approved.

---

## 2. What converts vs what the rep enters

### Auto-populated at conversion time (from the Deal)

| Reservation field | Source on the Deal |
|---|---|
| Customer name (the "I / We") | `Opportunity.Person.FirstName + LastName` (display only) — and `PersonId` is stored as FK |
| Customer residence | `Opportunity.Person.Address` if present, else blank for the rep to fill |
| Project Name | `OpportunityItem.ItemName` (or the inventory project name when picked via PDMS) |
| Unit Type | from the PDMS unit on the deal item (`InventoryUnit.UnitTypeCodeName`) |
| Unit No. | `InventoryUnit.UnitNumber` |
| Total Floor Area | `InventoryUnit.FloorAreaSqm` |
| Location | `InventoryUnit` doesn't carry location today — see Open Question #1 |
| Total Contract Price | `Opportunity.Amount` |
| Agent / Broker | `Opportunity.OwnerUser` — the rep who owns the deal becomes the agent on the reservation |
| Date | `now()` server-side |

If the deal's `Items` is empty or has multiple items, the conversion picks `Items[0]` and surfaces a warning in the view that the rep should verify. (Realty-business-mode normally enforces single-item; multi-item realty deals are rare but possible.)

### Filled by the salesperson in the Reservation View page

Editable while `Status = Draft`:

1. **Customer details** — confirm/edit residence, optionally add co-buyers (names only).
2. **Pricing** — discount amount. TCP is read-only (it came from the deal). The Total (Net of discount) is computed live as the rep types. **Transfer fees are NOT part of the reservation** — per F-SAM-004 the 6.5% is "Exclusive of" the contract price and paid by the buyer separately at turnover.
3. **Payment Terms** — pick one mode, fill its sub-fields:
   - **Spot Cash** — reservation fee paid date, remaining balance, balance due date
   - **Financing (in-house)** — down payment % (default 15), down payment months (default 24), monthly payment, term from/to, balloon amount + date, balance %
   - **Bank Financing** — bank name, ratio (default 15/85), down payment + balance fields
   - **PAG-IBIG Financing** — ratio (default 20/80), same fields
4. **Reservation Fee** — fixed at PHP 10,000 default (overridable). Cash or Check. If Check: check number, date, drawn-against branch. "By way of" free text.
5. **Acknowledgment** — checkbox: "I acknowledge the reservation fee is strictly non-refundable." Required before submit. Records timestamp.

### Approval (system-side)

The paper form has three signature lines (Sales Account Executive, Sales and Marketing Director, VPP/Business Unit Head) plus a client wet-ink signature. **None of that is modelled in the system** — those happen on the physical print-out off-system.

In the CRM, approval is a single step:

- An **Admin** or **CoAdmin** clicks **Approve** on the Pending reservation.
- Server records `ApprovedByUserId` (FK Users) and `ApprovedAtUtc` (timestamp).
- Status flips `Pending → Approved`.

Anyone else (Member, Supervisor) gets 403 on the approve endpoint.

---

## 3. Data relationships

```
Organization (1) ──── (N) Opportunity ──── (1) Person                          (existing)
                            │
                            │ One non-cancelled reservation per deal at a time.
                            │ Multiple over time if previous attempts were cancelled.
                            │
                            └──── (N) Reservation                              (NEW)
                                       │
                                       ├──── (1) Person          (= Opportunity.Person, denormalized FK for list-query speed)
                                       ├──── (1) User AgentUser  (= Opportunity.OwnerUser, frozen at convert time)
                                       ├──── (1) PaymentTerms    (1:1, all the financing/cash detail fields)
                                       ├──── (0..N) CoBuyer      (the "We" case in the form — just names)
                                       └──── (N) StatusEvent     (append-only audit of every flip)
```

### Unique constraints

- `(OpportunityId)` filtered where `Status <> 'Cancelled'` — at most one non-cancelled reservation per deal. Allows re-conversion after a cancel without leaving orphans.
- `(OrganizationId, ReservationNumber)` — server-generated identifier (`RSV-{yyyy}-{seq}` per org).

### Cascade behavior

- `Reservation` restricts deleting the parent `Opportunity` (FK Restrict). Deleting a deal that has reservations is forbidden.
- `PaymentTerms`, `CoBuyer`, `StatusEvent` cascade-delete with the parent `Reservation`. (We never hard-delete a `Reservation` in normal flow — cascade is just a safety net.)

---

## 4. Tables

### `Reservations`

```text
Id                          Guid (PK)
OrganizationId              int  (tenant scope)
OpportunityId               Guid FK Opportunities (RESTRICT delete)
PersonId                    Guid FK Persons        (denormalized from Opportunity.Person at convert time)
AgentUserId                 int  FK Users          (= Opportunity.OwnerUser, frozen at convert)
CoAssistedByUserId          int? FK Users          (rep who assisted but didn't own the deal — optional)

ReservationNumber           string(50)    -- 'RSV-{yyyy}-{seq}' per org, server-generated, unique
ReservationDate             date          -- defaults to convert-day, editable while Draft

-- Buyer details (primary buyer = Person; co-buyers in a sibling table)
BuyerResidence              string(500)?

-- Property snapshot (from deal/PDMS at convert time — frozen after conversion)
ProjectName                 string(200)
ProjectLocation             string(200)?
UnitTypeCode                string(50)?
UnitNumber                  string(50)?
FloorAreaSqm                decimal(18,2)?
RemoteUnitId                string(64)?   -- PDMS unit uuid if the deal item came from inventory; null for free-text items

-- Pricing (TCP frozen from deal; Discount/Net/Transfer/Grand recompute live until submit, then frozen)
TotalContractPrice          decimal(18,2)
DiscountAmount              decimal(18,2)  default 0
NetTotal                    decimal(18,2)  -- TCP - Discount
TransferFeeRate             decimal(5,4)   default 0      -- legacy column; F-SAM-004 fee is exclusive
TransferFees                decimal(18,2)  default 0      -- always 0 (see Phase 11)
GrandTotal                  decimal(18,2)  -- == NetTotal (transfer fees are off-reservation)

-- Payment mode discriminator (detail fields live in PaymentTerms 1:1)
PaymentMode                 string(20)?   -- 'SpotCash' | 'Financing' | 'BankFinancing' | 'PagIbigFinancing' | null until rep picks

-- Reservation fee
ReservationFeeAmount        decimal(18,2)  default 10000
ReservationFeeMethod        string(10)?   -- 'Cash' | 'Check' | null until rep picks
ReservationFeeCheckNo       string(50)?
ReservationFeeCheckDate     date?
ReservationFeeBranch        string(100)?
ReservationFeePurpose       string(200)?  -- the "by way of" line

-- Acknowledgment + approval (system-side only; paper-form signatures aren't modelled)
NonRefundableAcknowledgedAtUtc  datetime?
ApprovedByUserId            int? FK Users   -- Admin or CoAdmin only; set when status flips to Approved
ApprovedAtUtc               datetime?

-- Lifecycle
Status                      string(20)    -- Draft | Pending | Approved | Cancelled
SubmittedAtUtc              datetime?     -- Draft → Pending
CancelledAtUtc              datetime?
CancellationReason          string(500)?
CancelledByUserId           int? FK Users

CreatedAtUtc                datetime
UpdatedAtUtc                datetime
```

### `ReservationPaymentTerms` (1:1)

All fields nullable — only the ones relevant to `PaymentMode` are populated.

```text
Id                  Guid (PK)
ReservationId       Guid FK Reservations (cascade)

-- Spot Cash leg
RemainingBalance    decimal(18,2)?
BalanceDueDate      date?

-- Financing common
DownPaymentAmount   decimal(18,2)?
DownPaymentPercent  decimal(5,2)?     default 15
DownPaymentMonths   int?              default 24
PromoNote           string(200)?
MonthlyPayment      decimal(18,2)?
TermFrom            date?
TermTo              date?
BalloonAmount       decimal(18,2)?
BalloonDate         date?
BalancePercent      decimal(5,2)?     default 85

-- Bank / PAG-IBIG
LenderName          string(100)?      -- bank name or "PAG-IBIG"
LenderRatio         string(10)?       -- '15/85' or '20/80'
```

### `ReservationCoBuyers` (0..N)

```text
Id                  Guid (PK)
ReservationId       Guid FK (cascade)
DisplayName         string(200)
SortOrder           int
```

### `ReservationStatusEvents` (append-only audit)

```text
Id                  long (PK)
ReservationId       Guid FK (cascade)
FromStatus          string(20)
ToStatus            string(20)
ActorUserId         int FK Users
Notes               string(1000)?
CreatedAtUtc        datetime
```

### EF migration

`AddReservations` — creates the four tables, FKs, the two unique indexes, plus performance indexes for:
- `(OrganizationId, Status, CreatedAtUtc)` — list page filter/sort.
- `(OpportunityId)` — lookup from deal page.
- `(PersonId)` — customer reservation history.

---

## 5. Status lifecycle

```
                          ┌──────────┐
   POST /from-deal/:id    │  Draft   │  ← rep lands here right after conversion;
                          └────┬─────┘    payment terms editable
                               │
                               │ POST /:id/submit
                               │ (validates: PaymentMode set, fee details, acknowledgment)
                               ▼
                          ┌──────────┐
                          │ Pending  │  ← payment terms read-only; awaiting Admin/CoAdmin approve
                          └────┬─────┘
                               │ POST /:id/approve   (Admin or CoAdmin only)
                               ▼
                          ┌──────────┐    POST /:id/cancel (any non-Cancelled status)
                          │ Approved │ ─────────────────────────────────────────► ┌───────────┐
                          └──────────┘                                             │ Cancelled │
                                                                                   └───────────┘
```

Only four statuses: `Draft`, `Pending`, `Approved`, `Cancelled`. No separate "Active" — once Admin/CoAdmin approves, the unit is reserved.

### Side-effects per transition

- **convert (Opportunity → Reservation):** snapshot deal fields, set `Status = Draft`, return new id (frontend routes to the View page).
- **submit (Draft → Pending):** validate required fields (PaymentMode + fee details + acknowledgment), freeze `NetTotal` / `GrandTotal` (TransferFees always 0; off-reservation).
- **approve (Pending → Approved):** record `ApprovedByUserId` + `ApprovedAtUtc`. Caller's role must be `Admin` or `CoAdmin` — 403 otherwise. *Future:* push unit status `Available → Reserved` to PDMS (out of scope, see §9).
- **cancel:** record actor + reason. Frees the unique-index slot so a fresh reservation can be created on the same deal.

---

## 6. API endpoints

All under `/api/reservations`, `[Authorize] + [RequireOrganization] + [RequireRealtyOrg]`. The last is a new filter (mirrors `RequireConnectionAdmin`) that 403s when `OrganizationType != 'REALTY'`.

### Read

| Method | Path | Returns |
|--------|------|---------|
| GET | `/api/reservations` | Paged list. Query: `page`, `pageSize`, `status?`, `search?` (matches ReservationNumber, customer name, project name) |
| GET | `/api/reservations/{id:guid}` | Full detail incl. payment terms + co-buyers + status timeline |
| GET | `/api/reservations/by-deal/{opportunityId:guid}` | Active (non-cancelled) reservation for a deal, or 404. Used by the deal detail to decide "Convert to Reservation" vs "View Reservation" CTA |

### Lifecycle (POST-only)

| Method | Path | Body | Effect |
|--------|------|------|--------|
| POST | `/api/reservations/from-deal/{opportunityId:guid}` | empty | Creates Draft from the deal, returns `{ id, reservationNumber }`. 409 if the deal already has a non-cancelled reservation. |
| POST | `/api/reservations/{id:guid}/save-draft` | `SaveReservationDraftRequest` | Persists in-progress edits. Only allowed while `Status == Draft`. |
| POST | `/api/reservations/{id:guid}/submit` | `{ nonRefundableAcknowledged: true }` | Validates required fields, freezes pricing, flips to Pending. Available to the deal's owner / agent (the rep themselves). |
| POST | `/api/reservations/{id:guid}/approve` | `{ notes? }` | Admin or CoAdmin only. Records `ApprovedByUserId` + `ApprovedAtUtc`. Flips Pending → Approved. 403 for Member / Supervisor. |
| POST | `/api/reservations/{id:guid}/cancel` | `{ reason }` | Cancels from any non-Cancelled state. |

### Role gating

| Endpoint | Role required |
|---|---|
| convert / save-draft / submit | Reservation's `AgentUserId` (the rep) or any Admin/CoAdmin |
| approve | **Admin** or **CoAdmin** only |
| cancel | The rep who created it, or Admin/CoAdmin |
| read endpoints | Any org member (no PII filter needed beyond org scope) |

---

## 7. Frontend flow

### Web (`CRMMHIWEB/crmmhiweb`)

Routes:
- `/reservations` — list page (`Reservations.tsx`)
- `/reservations/:id` — **view page** (`ReservationDetail.tsx`), which is also where the user lands right after converting.

Components:
- `src/pages/Reservations/Reservations.tsx` — list with status chips, search, pagination.
- `src/pages/Reservations/ReservationDetail.tsx` — view page. Single scrollable layout:
  - **Header card** — Reservation Number, status pill, customer, project/unit, agent.
  - **Pricing card** — TCP read-only, Discount editable (Draft), Net/Transfer/Grand live.
  - **Payment Terms card** — mode selector + sub-form per mode (`PaymentTermsCard.tsx`).
  - **Reservation Fee card** — amount, method (radio: Cash/Check), check fields when Check.
  - **Acknowledgment** — non-refundable checkbox.
  - **Approval card** — when Pending and the viewer is Admin/CoAdmin, shows an Approve button. Once approved, displays `Approved by {Name} · {timestamp}` (read-only).
  - **Action bar** — Save Draft / Submit / Approve / Cancel, each shown only when the current status + viewer's role allow it.
  - **Status timeline** — collapsible card showing the audit events (every `StatusEvent` row).
- `src/pages/Opportunities/components/OpportunityDetailModal.tsx` — add a "Convert to Reservation" button on the deal modal when org is REALTY. Click:
  1. POSTs `/api/reservations/from-deal/:opportunityId`
  2. On 200, `navigate(\`/reservations/\${newId}\`)` → user lands on the view page
  3. On 409, button label flips to "View Reservation" and links to the existing one

State:
- `src/store/useReservationsStore.ts` (zustand) — list cache + selected reservation cache. Registered in `resetOrgStores`.

Gate:
- `const isRealtyOrg = organization?.organizationType === 'REALTY'` — sidebar entry, CTA, and route guard.

### Mobile (`MHIMOBILECRM`)

Same shape with Expo Router:
- `app/reservations/index.tsx` — list
- `app/reservations/[id].tsx` — view (the convert landing)
- Convert CTA on deal detail (`opportunity-detail-screen.tsx`).

After convert → `router.push(\`/reservations/\${newId}\`)`.

---

## 8. Open questions (need answers before coding)

1. **Project Location** — PDMS doesn't store a `location` field on `Project` today. (a) Add one to PDMS so the snapshot carries it, (b) leave blank and let the rep type it on the reservation, or (c) drop the field. Suggest (b) for Phase 1.
2. **Reservation fee default** — form has 10,000 PHP hard-coded. Org-configurable, or fixed in code? Suggest storing as a default on `Organization` (`DefaultReservationFee`) so future realty orgs can override. (Transfer fee removed in Phase 11 — see lifecycle note.)
3. **Organization legal name** for "Payable to MPDI" lines anywhere in the system — keep hard-coded, or add `Organization.LegalName`? Suggest adding the field (defaults to `Name`).

---

## 9. Out of scope for Phase 1

- **No email** to customers — confirmed.
- **No PDF export** — records-only.
- **No PDMS sync-back** on activation (unit `Available → Reserved`). The hook would go through the existing connection bridge with a new `kind: 'unit.status'` payload. Reasonable Phase 2.
- **No buyer-facing portal.**
- **No receipt/OR tracking** — finance still issues the actual OR off-system.

---

## 10. Implementation order once approved

1. Data model + migration.
2. `[RequireRealtyOrg]` filter (reusable for any future REALTY-only module).
3. Read endpoints (`GET /reservations`, `/:id`, `/by-deal/:opportunityId`) + service + repository — testable via Swagger.
4. Convert endpoint (`POST /from-deal/:id`) — first user-visible action.
5. Save-draft + submit — completes the rep's create flow.
6. Approval endpoints + role checks.
7. Web list page + view page — ship to staging.
8. Mobile parity.

Estimated 3–5 working days for Phase 1 across API + web + mobile (with the simplified-approval option from §8 Q3 picked).

---

## 11. Files that will land

### CRM API
- `Models/Reservation.cs`, `ReservationPaymentTerms.cs`, `ReservationCoBuyer.cs`, `ReservationStatusEvent.cs`
- `DTOs/Reservations/*.cs`
- `Repositories/IReservationRepository.cs` + impl
- `Services/Reservations/IReservationService.cs` + impl
- `Services/Reservations/ReservationNumberGenerator.cs` (per-org sequence)
- `Controllers/ReservationsController.cs`
- `Filters/RequireRealtyOrgAttribute.cs`
- `Migrations/{timestamp}_AddReservations.cs`
- `Program.cs` — DI
- `Data/AppDbContext.cs` — DbSets + fluent config

### CRM Web
- `src/types/reservation.types.ts`
- `src/services/reservationsService.ts`
- `src/store/useReservationsStore.ts` (+ registered in `resetOrgStores.ts`)
- `src/pages/Reservations/Reservations.tsx`, `ReservationDetail.tsx`
- `src/pages/Reservations/components/{PaymentTermsCard,ApprovalCard,StatusTimeline}.tsx`
- `src/pages/Opportunities/components/OpportunityDetailModal.tsx` — add Convert CTA
- `src/router/routes.ts` — add `RESERVATIONS` + `RESERVATION_DETAIL`
- `src/components/layout/Sidebar.tsx` — Realty group entry

### CRM Mobile
- `src/models/reservation.ts`
- `src/services/reservations-api.ts`
- `src/stores/use-reservations-store.ts` (+ reset registration)
- `app/reservations/index.tsx`, `app/reservations/[id].tsx`
- `src/features/reservations/components/{reservations-list,reservation-detail,payment-terms-card,approval-card}.tsx`
- `src/features/opportunities/components/opportunity-detail-screen.tsx` — Convert CTA

### Skills
- `Reservation.md` (this file)

---

## 12. Sign-off

Answer the three §8 questions (or say "your call") and I'll start at the migration and work down the §10 list. Nothing gets written until you give the go-ahead.
