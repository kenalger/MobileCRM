# Reservation Payment Computation & Transactions (CRM port from RealtyReservationAPI)

**Date:** 2026-06-03
**Status:** ⚠️ SUPERSEDED 2026-06-04 by `PDMSReservationHandoff.md`. The user reversed course — payment compute + schedule + transactions move out of CRM and into PDMS. Phases A–F of this doc are being torn down (see PDMS handoff §3). The CRM keeps only the lightweight `ReservationPaymentTerms` 1:1 (the form-only header) and the `ReservationFeeAmount` receipt; everything else listed below is scheduled for removal.

**Sign-off taken 2026-06-03:** "all suggestions" — all §14 defaults accepted.

**Phase progress:**
- [x] A — Models + migration `AddReservationPayments` ✅ done 2026-06-03 (3 models, fluent config, migration auto-applies on startup)
- [x] B — `ReservationScheduleBuilder` ✅ done 2026-06-03 (`Services/Reservations/ReservationScheduleBuilder.cs`). Pure functions: `Validate`, `Compute`, `BuildEquitySchedule`, `BuildAmortization`. No I/O.
- [x] C — Repository ✅ done 2026-06-03 (`Repositories/{I,}ReservationPaymentRepository.cs`). `LoadDetailAsync` for the single-pass detail read, `HasEquityOrReservationTransactionsAsync` for the lock guard, helpers for adds + amortization-only removal.
- [x] D — `IReservationPaymentService` + impl ✅ done 2026-06-03 (`Services/Reservations/{I,}ReservationPaymentService.cs`). 5 methods (ComputeEquityPreview / ComputeAndPersist / UpdateAmortization / RecordPayment / GetDetail). Enforces: REALTY gate, **status ∈ {Pending, Approved}** for compute + record (Drafts blocked — user clarified 2026-06-04 that payments require the reservation to have been submitted for approval; locking terms or money against a Draft is a reconciliation hazard), equity-lock guard on Compute, equity-completion guard on UpdateAmortization + Amortization-stage payments, per-row anti-overpayment, stage/type alignment.
- [x] E — Controller + DI ✅ done 2026-06-03 (`Controllers/ReservationsController.cs` + `Program.cs`). 5 endpoints — `compute-equity` (preview), `compute`, `update-amortization`, `record`, `GET /payments`. Returns 409+code for `EquityLocked` / `EquityNotComplete`, 400 for other validation, 404 for not-found.
- [x] F — Web frontend ✅ done 2026-06-03. Files: `src/types/reservationPayment.types.ts`, `src/services/reservationPaymentsService.ts`, `src/store/useReservationPaymentsStore.ts` (wired into `resetOrgStores`), and the `pages/Reservations/components/payments/` folder — `FinancialBreakdownCard.tsx`, `PaymentScheduleTable.tsx`, `ComputePaymentDialog.tsx`, `RecordPaymentDialog.tsx`, `PaymentsCard.tsx`. PaymentsCard renders inside `ReservationDetail.tsx` once the reservation is Approved (or Cancelled, so historical ledger stays visible). UX: phase tabs auto-switch to Amortization when equity is complete; Compute is replaced by "Recompute" once a plan exists and falls to a read-only "View terms" once any Reservation/Equity transaction locks equity. Stat strip shows reservation/equity/amortization/grand. Records both per-row payments (with anti-overpayment cap on the row balance) and ad-hoc Reservation Fee receipts.
- [ ] G — Mobile frontend (same surface, bottom-sheet flavour)

Ports the payment-computation + transaction-recording logic from `RealtyReservationAPI` (Sinz) into the existing CRM reservation feature. Adds a financial breakdown, an Equity → Amortization schedule generator, and a per-row "Record Payment" flow — so an approved reservation actually tracks money in instead of just acting as a record.

Sources studied:
- `RealtyReservationAPI/Controllers/PaymentComputationController.cs` — 4 endpoints: `ComputeEquity` (preview), `ComputePayment` (persist schedule), `UpdateAmortization`, `GetByReservation`.
- `RealtyReservationAPI/Controllers/PaymentTransactionController.cs` — 3 endpoints: `RecordPayment`, `GetByReservation`, `EquityStatus`.
- `RealtyReservationAPI/Models/PaymentComputation.cs` — `PaymentComputation`, `PaymentSchedule`, `PaymentTransaction` shapes.
- `Sinz/.../reservation-agreement-list/reservation-agreement-view/*` — the consuming UI (stage tabs, equity-lock badges, Record Payment swal modal).
- `RealtyReservationAPI/Skills/PaymentScheduling.md` Parts 1–4 — the canonical spec the source system implements.

---

## ⚠️ Hard rules

- REALTY-only — gated by `[RequireRealtyOrg]` (existing).
- GET + POST only. No PUT/PATCH/DELETE.
- Multi-tenant isolation by `OrganizationId` on every query.
- **No hard deletes.** Schedule rows get replaced wholesale only in legitimate paths (recompute while no transactions exist, update-amortization after equity is done). Transactions are append-only.
- Equity-first rule: amortization payments are blocked until the equity schedule is fully paid.
- Equity-lock rule: once any Reservation or Equity transaction has been recorded, the equity layer is frozen. Recompute is blocked; only `UpdateAmortization` is allowed.
- Pricing on the reservation header (`TotalContractPrice`, `DiscountAmount`, `NetTotal`) is the **input** to computation. Net Total drives TCP for the equity math. The 6.5% "Move-in and Transfer" fee remains exclusive (Phase 11 of [Reservation.md](./Reservation.md)) — NOT included in equity or amortization.

---

## 1. Goal

Take an **Approved** Reservation, give the rep a "Compute Payment" action that generates a full schedule (equity rows + optional balloon + amortization row), and record actual payments per schedule row across three stages:

```
[Reservation Detail page]
     │
     │  Reservation in Approved status (existing CRM flow)
     │
     ▼
┌────────────────────────────────────────────────┐
│ Financial Breakdown card                       │
│ ─ TCP, Discount, Total Payable                 │
│ ─ Payment Plan: {Bank|PagIbig} · {15/85|20/80} │
│                                                │
│ Phase pills:                                   │
│   1. Reservation  (Paid · Active · Locked)    │
│   2. Equity       (Paid · Active · Locked)    │
│   3. Amortization (Active · Locked)           │
│                                                │
│ Active stage table:                            │
│   Month | Type | Due | Amount | Paid | Bal    │
│         | Status | [Record] action            │
└────────────────────────────────────────────────┘
     │
     │  Rep clicks Record on a row → modal:
     │    amount, payment date, method, ref no, remarks
     │
     ▼
   POST /api/reservations/{id}/payments
     → new ReservationPaymentTransaction row
     → row status recomputed (Paid / Partial / Unpaid)
     → stage status recomputed
```

After equity is fully paid, the Amortization tab becomes the active one, and the user can record loan payments against the amortization row.

---

## 2. How this maps onto the existing CRM reservation

| Source system (`RealtyReservationAPI`) | CRM (current `Reservation` model) | Mapping notes |
|---|---|---|
| `ReservationAgreement.GrandTotal` | `Reservation.NetTotal` | TCP for equity math. (Source uses GrandTotal; CRM's GrandTotal == NetTotal since transfer fees are exclusive — see Phase 11 of [Reservation.md](./Reservation.md).) |
| `ReservationAgreement.StatusId == 3` (Approved) | `Reservation.Status == "Approved"` | Same gate, different encoding. |
| `PaymentComputation` (per-reservation) | NEW table `ReservationPaymentPlan` (1:1) | Stores the snapshotted computation. Drops the unused `ProcessingFee` / `MoveInFee` columns per § Defaults below. |
| `PaymentSchedule` (1:N) | NEW table `ReservationPaymentScheduleRow` | Same shape with Guid FK to Reservation. |
| `PaymentTransaction` (1:N) | NEW table `ReservationPaymentTransaction` | Same shape with Guid FK to Reservation. |
| `EmployeeId` (CreatedById on txn) | `UserId` (int) from JWT claim | Stamp the rep who recorded the payment. |
| Frontend `ReservationAgreementViewComponent` | Web `ReservationDetail.tsx` + Mobile `reservation-detail-screen.tsx` | Add a Financial Breakdown card + Phase tabs + schedule table + Record Payment modal. |

The existing CRM `ReservationPaymentTerms` table (Phase 1 of Reservation.md) stays as the **input layer** — it captures what the rep entered (DP%, DP months, monthly amount, balloon, lender, ratio). The new `ReservationPaymentPlan` is the **output** of running compute against those inputs.

---

## 3. Data model (additions)

### `ReservationPaymentPlan` (1:1 with Reservation)

```text
Id                       Guid (PK)
ReservationId            Guid FK Reservations (cascade)

-- Snapshotted inputs at compute time
PaymentMode              string(20)    -- SpotCash | Financing | BankFinancing | PagIbigFinancing
DownPaymentPercent       decimal(5,2)  -- 15 or 20
NumberOfMonths           int           -- equity term (e.g. 12 / 24)
PaymentOption            string(20)    -- Straight | Promo
MonthlyPaymentOverride   decimal(18,2) -- only used in Promo mode
LessReservationFee       bool          -- "Reservation fee deducted from DP?"
IsBankFinancing          bool
IsPagIbigFinancing       bool

-- Computed values (derived from Reservation.NetTotal + the inputs above)
TotalContractPrice       decimal(18,2) -- snapshot of Reservation.NetTotal at compute time
ReservationFeeAmount     decimal(18,2) -- snapshot of Reservation.ReservationFeeAmount
DownPaymentAmount        decimal(18,2) -- TCP × DP%
NetEquity                decimal(18,2) -- DP - ReservationFee (when LessReservationFee)
MonthlyEquity            decimal(18,2) -- NetEquity / NumberOfMonths (or override)
MonthlyFromDate          date
MonthlyToDate            date
BalloonPayment           decimal(18,2) default 0
BalloonTerm              int           default 0
BalloonDate              date?

BalancePercent           decimal(5,2)  -- 100 - DownPaymentPercent
BalanceAmount            decimal(18,2) -- TCP - DownPaymentAmount  (= the loan principal)
FinancingSplit           string(10)    -- '15/85' | '20/80' (display)

ComputedAtUtc            datetime      -- when the plan row was created
ComputedByUserId         int FK Users
UpdatedAtUtc             datetime
```

### `ReservationPaymentScheduleRow` (1-N with Reservation)

```text
Id                       Guid (PK)
ReservationId            Guid FK (cascade)

Type                     string(20)    -- 'Equity' | 'Balloon' | 'Amortization'
Term                     int           -- 1..N for equity; 1 for balloon; 1 for amortization
Amount                   decimal(18,2) -- frozen at generate time
DueDate                  date
FromDate                 date?
ToDate                   date?

CreatedAtUtc             datetime
```

Indexes:
- `(ReservationId, DueDate, Term)` for ordered retrieval.
- `(ReservationId, Type)` for fast stage filtering.

### `ReservationPaymentTransaction` (1-N with Reservation)

```text
Id                       Guid (PK)
ReservationId            Guid FK (cascade)
PaymentScheduleRowId     Guid? FK ReservationPaymentScheduleRow  -- nullable for ad-hoc (e.g. reservation fee)

Stage                    string(20)    -- 'Reservation' | 'Equity' | 'Amortization'
Type                     string(30)    -- 'ReservationFee' | 'Equity' | 'Balloon' | 'Amortization'

Amount                   decimal(18,2)
PaymentDate              date
PaymentMethod            string(20)    -- 'Cash' | 'Check' | 'BankTransfer' | 'Other'
ReferenceNo              string(100)   -- OR / cheque / txn ref
Remarks                  string(500)?

CreatedByUserId          int FK Users
CreatedAtUtc             datetime
```

Indexes:
- `(ReservationId, Stage, PaymentDate)` for the activity log and stage totals.
- `(PaymentScheduleRowId)` for per-row paid totals.

### Relationship summary

```
Reservation (1)
  ├── (1) ReservationPaymentPlan
  ├── (N) ReservationPaymentScheduleRow
  └── (N) ReservationPaymentTransaction
         └── (?) ReservationPaymentScheduleRow  (nullable; ReservationFee is ad-hoc)
```

---

## 4. Computation formulas (verbatim from source system)

Input: a `Reservation` in `Status == "Approved"` + a `ComputePaymentRequest` body from the rep.

```
TCP                  = Reservation.NetTotal
ReservationFee       = Reservation.ReservationFeeAmount   (defaults to 10000)
DownPaymentAmount    = TCP × DownPaymentPercent / 100
                      (subtract ReservationFee here if LessReservationFee)
NetEquity            = LessReservationFee
                          ? DownPaymentAmount
                          : DownPaymentAmount - ReservationFee
MonthlyEquity        = NetEquity / NumberOfMonths
                      (Promo mode: use MonthlyPaymentOverride instead)
BalancePercent       = 100 - DownPaymentPercent
BalanceAmount        = TCP - DownPaymentAmount

MonthlyFrom          = today + 1 month
MonthlyTo            = MonthlyFrom + (NumberOfMonths - 1) months
BalloonDate          = BalloonPayment > 0
                          ? MonthlyTo + max(BalloonTerm, 1) months
                          : null
RemainingBalance     = BalanceAmount - BalloonPayment   (informational)
```

Validation (server-side, copied from source):

- TCP > 0.
- `ReservationFee` in `[0, TCP]`.
- `DownPaymentPercent` is exactly 15 or 20 (the form's two options).
- `NumberOfMonths > 0`.
- Exactly one of `IsBankFinancing` / `IsPagIbigFinancing` is true (the two financing modes from the form).

---

## 5. Schedule generation

Two phases generated together at `ComputePayment` time:

### Phase 1 — Equity

`NumberOfMonths` rows of `Type = "Equity"` with `Amount = MonthlyEquity`. Each row's `DueDate = MonthlyFrom + (term-1) months`.

If `BalloonPayment > 0`: one extra row of `Type = "Balloon"`, `Amount = BalloonPayment`, `DueDate = BalloonDate`.

### Phase 2 — Amortization (financed only)

One row of `Type = "Amortization"`, `Amount = BalanceAmount`, `DueDate = lastEquityDueDate + 1 month`. Skipped entirely when neither bank nor PAG-IBIG is selected (Spot Cash path) or when `BalanceAmount <= 0`.

The amortization row is **deliberately a single line** — the loan is taken out by the bank / PAG-IBIG at turnover. The single row captures the entire balance the buyer must hand over to the financing institution; further per-month loan amortization happens off-system after the loan is approved.

---

## 6. Lifecycle / state machine

```
                        Reservation.Status = Approved   (existing flow)
                                  │
                                  │  POST /api/reservations/{id}/payments/compute
                                  │  body: { downPaymentPercent, numberOfMonths, ... }
                                  ▼
                        ┌────────────────────────┐
                        │ Plan + Schedule rows   │
                        │ generated.             │
                        │ Status: "Computed"     │
                        └────────────────────────┘
                                  │
                  ┌───────────────┴───────────────┐
                  │                                │
                  │  /payments/record              │  /payments/recompute
                  │  (any stage)                   │  (allowed only while no
                  │                                │   Reservation/Equity txns
                  ▼                                ▼   exist — equity-lock guard)
       ┌─────────────────────────┐      ┌─────────────────────────┐
       │ Transactions accumulate │      │ Plan rebuilt, schedule  │
       │ — row balances drop     │      │ replaced wholesale.     │
       └─────────────────────────┘      └─────────────────────────┘
                  │
                  │  When equity (Reservation + Equity stage) = full equity scheduled
                  ▼
       ┌─────────────────────────┐
       │ Equity COMPLETE          │
       │ Amortization unlocks.    │
       │ /payments/update-amort   │
       │ now allowed.             │
       └─────────────────────────┘
```

Two server-side guards mirror the source system's rules:

1. **Equity-lock** (on `ComputePayment` / "recompute"): if any `Stage in (Reservation, Equity)` transaction exists for this reservation, return 400 `{ code: "EquityLocked" }`. The rep must use `/update-amortization` instead.
2. **Amortization eligibility** (on `RecordPayment` when `Stage == Amortization`): reject 400 `{ code: "EquityNotComplete" }` if equity isn't fully paid (`Σ(Reservation + Equity transactions) < Σ(equity scheduled rows)`).

---

## 7. API endpoints

All under `/api/reservations/{id}/payments`, gated by `[Authorize] + [RequireOrganization] + [RequireRealtyOrg]`. The reservation `id` (Guid) is part of the route so the controller stays scoped to a single reservation.

### Computation

| Method | Path | Body | Effect |
|--------|------|------|--------|
| POST | `/api/reservations/{id:guid}/payments/compute-equity` | `ComputePaymentRequest` | Preview-only. Returns the would-be equity schedule + totals. No DB writes. |
| POST | `/api/reservations/{id:guid}/payments/compute` | `ComputePaymentRequest` | Persists a `ReservationPaymentPlan` + generates the full schedule (equity + balloon + amortization). 400 with `code: EquityLocked` if any equity transaction exists. |
| POST | `/api/reservations/{id:guid}/payments/update-amortization` | `{ isBankFinancing, isPagIbigFinancing }` | Replaces just the `Amortization` schedule row. Requires equity to be fully paid. Mirrors the source's `UpdateAmortization`. |

### Recording / reading

| Method | Path | Body / Query | Effect |
|--------|------|-------|--------|
| POST | `/api/reservations/{id:guid}/payments/record` | `RecordPaymentRequest` | Append a `ReservationPaymentTransaction`. Validates stage rules, anti-overpayment of the row, and amortization eligibility. |
| GET | `/api/reservations/{id:guid}/payments` | — | One-shot detail: plan + schedule (with paid/balance per row) + transactions + stage totals + equity completion flag. Same envelope as the source's `GetByReservation`. |

### Request / response shapes

```ts
// Frontend → server
interface ComputePaymentRequest {
  reservationFee: number               // usually equal to Reservation.ReservationFeeAmount, but explicit
  downPaymentPercent: 15 | 20
  lessReservationFee: boolean
  numberOfMonths: number
  paymentOption: 'Straight' | 'Promo'
  monthlyPaymentOverride?: number      // used iff paymentOption === 'Promo'
  balloonPayment?: number
  balloonTerm?: number
  isBankFinancing: boolean
  isPagIbigFinancing: boolean
}

interface RecordPaymentRequest {
  paymentScheduleRowId?: string        // null for ad-hoc (Reservation Fee)
  stage: 'Reservation' | 'Equity' | 'Amortization'
  type: 'ReservationFee' | 'Equity' | 'Balloon' | 'Amortization'
  amount: number
  paymentDate: string                  // ISO yyyy-mm-dd
  paymentMethod: 'Cash' | 'Check' | 'BankTransfer' | 'Other'
  referenceNo?: string
  remarks?: string
}

// Server → frontend (GET /payments)
interface PaymentDetailResponse {
  plan: ReservationPaymentPlan | null  // null when not yet computed
  equity: {
    netEquity: number
    monthlyEquity: number
    term: number
    fromDate: string
    toDate: string
    balloonPayment: number
    balloonDate: string | null
    scheduledTotal: number
    paid: number
    remaining: number
    isComplete: boolean
    rows: EnrichedScheduleRow[]        // each row carries paid + balance + status
  }
  amortization: {
    applies: boolean                   // financed and BalanceAmount > 0
    eligible: boolean                  // equity fully paid
    financingType: 'Bank' | 'PagIbig' | 'None'
    loanBalance: number
    paid: number
    remaining: number
    startsAfter: string                // = equity.toDate
    rows: EnrichedScheduleRow[]
  }
  transactions: ReservationPaymentTransaction[]
  stageTotals: {
    reservation: number
    equity: number
    amortization: number
    grand: number
  }
}

interface EnrichedScheduleRow {
  id: string
  type: 'Equity' | 'Balloon' | 'Amortization'
  term: number
  amount: number
  dueDate: string
  paid: number
  balance: number
  status: 'Paid' | 'Partial' | 'Unpaid'
}
```

### Role gating

| Endpoint | Who can call |
|---|---|
| `compute-equity` (preview) | Reservation's `AgentUserId`, or any Admin/CoAdmin |
| `compute` | Same — anyone authorised to edit the reservation |
| `update-amortization` | Admin or CoAdmin only (financial-terms change) |
| `record` | Reservation's `AgentUserId` OR Admin/CoAdmin |
| `GET /payments` | Any org member who can read the reservation |

---

## 8. Backend file layout (additions)

```
MobileCRM/MobileCRM/
├── Models/
│   ├── ReservationPaymentPlan.cs
│   ├── ReservationPaymentScheduleRow.cs
│   └── ReservationPaymentTransaction.cs
├── DTOs/Reservations/
│   └── ReservationPaymentDtos.cs            (Compute/Record requests, Detail response, EnrichedScheduleRow)
├── Repositories/
│   ├── IReservationPaymentRepository.cs
│   └── ReservationPaymentRepository.cs
├── Services/Reservations/
│   ├── IReservationPaymentService.cs
│   ├── ReservationPaymentService.cs         (Compute, Record, UpdateAmortization, GetDetail; calls into the existing IReservationRepository for read access)
│   └── ReservationScheduleBuilder.cs        (pure functions: BuildEquitySchedule, BuildAmortization, Compute)
├── Controllers/
│   └── (extend) ReservationsController.cs   (new sub-route /{id}/payments/*)
└── Migrations/
    └── 20260603__AddReservationPayments.cs  (3 new tables, auto-applies)
```

Service is **stateless and pure** for the math — `ReservationScheduleBuilder` mirrors the source's private `Compute()` / `BuildEquitySchedule()` / `BuildLoanAmortization()`. The service just composes those with the repo for I/O.

---

## 9. Frontend (web)

### Reservation View page changes

The existing layout adds a new **Financial Breakdown** section between Pricing and Payment Terms when `Status === "Approved"`:

```
┌─────────────────────────────────────────────┐
│ Financial Breakdown                         │
│ TCP:               ₱14,400,000             │
│ Less Discount:     ₱0                      │
│ Total Payable:     ₱14,400,000             │
│                                             │
│ Payment Plan: Bank Financing · 15/85       │
│                                             │
│ ┌────┬─────────────┬─────────────┐         │
│ │ 1  │ Reservation │ Paid        │ <pill>  │
│ │ 2  │ Equity      │ Active      │ <pill>  │
│ │ 3  │ Amortization│ Locked      │ <pill>  │
│ └────┴─────────────┴─────────────┘         │
│                                             │
│ [stage table — Month, Type, Due Date,      │
│  Amount, Paid, Balance, Status, Record]    │
│                                             │
│ ─ Net Equity:        ₱160,000              │
│ ─ Monthly Equity:    ₱13,333.33 × 12 mo    │
│ ─ Total Equity Paid: ₱20,000               │
└─────────────────────────────────────────────┘
```

When no plan exists yet → a single "Compute Payment" button (opens a modal mirroring `payment-computation.component.ts` from Sinz). On submit → POST `/compute` → server returns the full detail → UI renders the breakdown.

When equity is locked (any txn exists) → the modal's title flips to "Update Amortization" with only the two financing-type fields editable.

Files:

```
CRMMHIWEB/crmmhiweb/src/
├── types/reservation-payment.types.ts
├── services/reservationPaymentsService.ts
├── store/useReservationPaymentsStore.ts          (registered in resetOrgStores)
├── pages/Reservations/components/
│   ├── FinancialBreakdownCard.tsx                (the section)
│   ├── PhaseTabs.tsx                             (1-2-3 pill stepper)
│   ├── PaymentScheduleTable.tsx                  (per-stage table with Record buttons)
│   ├── ComputePaymentDialog.tsx                  (the modal)
│   └── RecordPaymentDialog.tsx                   (the per-row modal — amount, date, method, ref, remarks)
└── pages/Reservations/ReservationDetail.tsx      (mount the section under Pricing)
```

### Stage logic on the frontend (mirrors Sinz)

```ts
function pickDefaultStage(detail: PaymentDetailResponse): Stage {
  if (!detail.plan) return 'reservation'        // nothing computed yet
  const fee = detail.plan.reservationFeeAmount
  const reservationPaid = detail.stageTotals.reservation >= fee && fee > 0
  if (!reservationPaid) return 'reservation'
  if (!detail.equity.isComplete) return 'equity'
  if (detail.amortization.applies && detail.amortization.eligible) return 'amortization'
  return 'equity'
}
```

Each stage tab is disabled / shown as "Locked" when not applicable (amortization until equity is done; cash-mode reservations skip amortization entirely).

### Reservation list page

Add a "Paid / Scheduled" mini-progress column showing `stageTotals.grand` over `(equity.scheduledTotal + amortization.loanBalance)` so admins can spot stalled reservations at a glance. Optional — flag for Phase 2.

---

## 10. Frontend (mobile)

Same conceptual sections, single-scroll layout (no tabs — three collapsible cards). Adds:

```
MHIMOBILECRM/
├── src/models/reservation-payment.ts
├── src/services/reservation-payments-api.ts
├── src/stores/use-reservation-payments-store.ts        (registered in reset-org-stores)
└── src/features/reservations/components/
    ├── financial-breakdown-card.tsx
    ├── payment-schedule-list.tsx                       (cards, not a table — each row is its own pressable item)
    ├── compute-payment-sheet.tsx                       (bottom sheet)
    └── record-payment-sheet.tsx                        (bottom sheet)
```

The mobile detail screen embeds the breakdown when `current.status === 'Approved'` and `plan != null`. Tap a row → Record Payment sheet opens with the row's balance pre-filled.

---

## 11. Migration / coexistence with existing draft fields

The existing `ReservationPaymentTerms` row (Phase 1 of [Reservation.md](./Reservation.md)) stays as the **rep-entered input** while in Draft. When the rep clicks "Compute Payment" on an Approved reservation:

1. Server reads `Reservation.NetTotal`, `Reservation.ReservationFeeAmount`, and the existing `ReservationPaymentTerms` for defaults of `DownPaymentPercent` / `NumberOfMonths` / `BalloonPayment` etc.
2. The Compute modal pre-fills those values so the rep can confirm or override.
3. On submit, the server creates a `ReservationPaymentPlan` (the computed snapshot). The existing `ReservationPaymentTerms` row is left untouched — it's the input record, the plan is the output record.

No data migration needed: every existing Approved reservation will simply show the "Compute Payment" button on first load until the rep runs it.

---

## 12. Defaults baked in

Per the source system + the F-SAM-004 reading:

- `ReservationFee` default: 10,000 PHP (already on `Reservation.ReservationFeeAmount`).
- `DownPaymentPercent`: 15 (Bank) or 20 (PAG-IBIG) — enforced on the server.
- `NumberOfMonths`: 12 by default (the Sinz modal uses 12; the source spec allows any positive integer).
- `BalloonPayment`: 0 by default; the form's balloon is optional.
- `ProcessingFeeRate` (5%) and `MoveInFeeRate` (1.5%) from the source system: **dropped**. They were display-only fields the Sinz UI showed below the breakdown but never charged. F-SAM-004 marks the 6.5% transfer fee as exclusive, and processing fees are a separate finance-team workflow that doesn't belong on the reservation record. If the user later wants them back, add two columns on `ReservationPaymentPlan` and surface them in the breakdown card.

---

## 13. Implementation order (once approved)

1. Models + migration (`AddReservationPayments`). Auto-applies at startup.
2. `ReservationScheduleBuilder` (pure compute + schedule generation) — ported one-for-one from the source's private methods.
3. Repository + service + controller endpoints (compute-equity, compute, update-amortization, record, GET). Testable through Swagger.
4. Web frontend: types, service, store, FinancialBreakdownCard + PhaseTabs + PaymentScheduleTable + dialogs. Wire into `ReservationDetail.tsx`.
5. Mobile frontend: model, api, store, sheets, embed in `reservation-detail-screen.tsx`.
6. Smoke test: convert a deal → approve → compute → record reservation fee → record equity rows one-by-one → verify amortization unlocks → record amortization → verify all stage totals.

Estimated 4–6 working days end-to-end with the equity-lock + amortization-eligibility guards mirrored faithfully.

---

## 14. Open questions (need sign-off before coding)

1. **Should `Reservation.Status` get an extra "Computed" / "PaymentActive" state**, or do we leave it as `Approved` and rely on `plan != null` to drive the UI? The source system stays on a single Approved status; the CRM could match that to avoid status sprawl. **Suggest: stay on Approved; UI gates on `plan != null` and stage totals.**
2. **Recording the ReservationFee as a transaction** — should the convert-from-deal path auto-create a `Stage = Reservation, PaymentScheduleRowId = null` transaction with the fee amount, OR should the rep always explicitly hit "Record Reservation Fee" from the breakdown? **Suggest: always explicit, mirroring Sinz.** No assumption about whether the buyer has actually paid yet at convert time.
3. **Processing / Move-in fees** — keep dropped (per § 12 Defaults), OR add them as display-only chips on the breakdown card? **Suggest: dropped for now.** Reintroduce only if finance asks.
4. **Amortization row granularity** — single line for the loan balance (as in the source), OR break it into per-month rows over the bank/PAG-IBIG term? The source intentionally keeps it as one row because the loan itself amortizes off-system. **Suggest: one row.**
5. **Editing a recorded transaction** — source system is append-only (no edit, no delete). Mistakes are corrected by recording a **negative** transaction or by adjusting at the receipt level off-system. **Suggest: same — append-only.** Don't add an Edit action even though it's tempting.
6. **Overpayment policy** — source rejects overpayment of a single row but allows overpayment at the stage level (e.g., paying 13,500 against a 13,333.33 monthly row is rejected). Should the CRM relax this to allow "advance payment toward next month"? **Suggest: match source's strict per-row cap.** Rep records two transactions if they want to pay across two months.

---

## 15. Files that will land

### CRM API
- `Models/{ReservationPaymentPlan,ReservationPaymentScheduleRow,ReservationPaymentTransaction}.cs`
- `DTOs/Reservations/ReservationPaymentDtos.cs`
- `Repositories/{I,}ReservationPaymentRepository.cs`
- `Services/Reservations/{I,}ReservationPaymentService.cs`
- `Services/Reservations/ReservationScheduleBuilder.cs` (pure)
- `Controllers/ReservationsController.cs` — 5 new endpoints under `/{id:guid}/payments`
- `Migrations/{ts}__AddReservationPayments.cs`
- `Program.cs` — DI
- `Data/AppDbContext.cs` — DbSets + fluent config

### CRM Web
- `src/types/reservation-payment.types.ts`
- `src/services/reservationPaymentsService.ts`
- `src/store/useReservationPaymentsStore.ts` (+ registered in `resetOrgStores.ts`)
- `src/pages/Reservations/components/{FinancialBreakdownCard,PhaseTabs,PaymentScheduleTable,ComputePaymentDialog,RecordPaymentDialog}.tsx`
- `src/pages/Reservations/ReservationDetail.tsx` — mount the section

### CRM Mobile
- `src/models/reservation-payment.ts`
- `src/services/reservation-payments-api.ts`
- `src/stores/use-reservation-payments-store.ts` (+ reset registration)
- `src/features/reservations/components/{financial-breakdown-card,payment-schedule-list,compute-payment-sheet,record-payment-sheet}.tsx`
- `src/features/reservations/components/reservation-detail-screen.tsx` — embed the section

### Skills
- `paymentreservationprocess.md` (this file)

---

## 16. Sign-off

Answer the six §14 questions (or say "your call") and I'll start at the migration and work down the §13 list. Nothing gets written until you give the go-ahead.
