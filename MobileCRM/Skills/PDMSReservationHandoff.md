# CRM → PDMS Reservation handoff (architecture move)

**Date:** 2026-06-04
**Status:** SHIPPED 2026-06-04 (code) + DEPLOYED 2026-06-05 (remote PDMS). End-to-end push works.

**2026-06-05 late session (data-fillout + Clients master/detail).** After the 404 + 500 hot-fixes earlier in the day surfaced the deploy gap, a third pass closed the **display gap**: when the user opened the reservation in PDMS, the detail page had almost no data even though the snapshot landed. Root cause: the original `0019_pdms_reservations.sql` only stored a thin slice of what CRM sends in `reservation.approved` (project name + unit label + headline totals + a few payment-terms fields). The Customer / Property / Pricing / Payment Terms cards on the PDMS detail page therefore had nothing to render — the data was discarded at insert time, not at the wire.

Closing the gap (all shipped + deployed 2026-06-05 late):
- **PDMS migration `0021_pdms_reservation_fillout.sql`** — added `project_location`, `down_payment_amount`, `term_from`, `term_to`, `balloon_date` columns on `reservations`, and a sibling `public.reservation_items` table (1-N: item_name, unit_number, unit_type_code, floor_area_sqm, remote_unit_id, quantity, price, line_total, sort_order) for multi-unit deals. Idempotent. Applied to remote via `supabase db query --linked --file` + `notify pgrst, 'reload schema'`.
- **PDMS `receive-reservation`** — now persists the wider header (project_location + the extended payment-terms set + `client.address`) and **replaces-wholesale** the snapshot's `items[]` into `reservation_items` on every push. The same upsert idempotency on `(source_crm_org_id, source_crm_reservation_id)` still applies; calling with `?force=true` from CRM back-fills new columns on previously-pushed rows.
- **PDMS `get-reservation-payments`** — response widened to include the linked `client` (display_name, email, phone, company_name, address), the `items[]` (camelCased), and the full set of payment-terms fields (downPaymentAmount, monthlyPayment, termFrom/To, balloonAmount/Date, balancePercent, lenderName/Ratio) so the detail page renders without any extra round-trips.
- **PDMS `list-clients`** — now embeds each client's reservations[] via Supabase's nested-select (number, project, unit_label, status, grand_total, reservation_fee_amount, approved_at_utc, reservation_date) so the master/detail Clients page works in one call.
- **PDMS Angular** — `reservation-detail.component.ts` got four new cards (Customer / Property / Pricing / Payment Terms) above the Financial Breakdown, mirroring CRM's section layout. `clients.component.ts` was rewritten as a master/detail: each client is an expandable card with avatar + full contact info + nested mini-table of their reservations (click any row to drill into `/reservations/:id`). `reservations.component.ts` got a "View clients →" link in the header so the Clients page is reachable from the reservations area.

**Snapshot ↔ schema parity is now the load-bearing invariant** — any new field added to `BuildReservationSnapshot` MUST get a matching column (or 1-N child table for arrays) on the PDMS side and a matching field in the `get-reservation-payments` response. Otherwise the data lands in the JSON envelope, gets accepted by the function, and silently disappears at insert time. Repeat the receive-reservation→get-reservation-payments→detail-component triad whenever the snapshot grows.

---

**2026-06-05 hot-fix session.** First end-to-end test (§7.8) surfaced two missed deploy steps from the original ship — both fixed:

1. **404 `Requested function was not found`** when CRM clicked Send-to-PDMS. Root cause: all 6 new Edge Functions (`receive-reservation`, `compute-reservation-payment`, `record-reservation-payment`, `get-reservation-payments`, `list-reservations`, `list-clients`) were only on disk; they were never `supabase functions deploy`-ed to the remote `fhovwwwsxsgeeabfsyxs` project. The Supabase gateway returns that exact 404 shape for any undeployed slug (same gotcha documented in the connection handoff — pushing source into `supabase/functions/<name>/` is not a deploy). **Fix:** deployed all 6 to remote. Verified ACTIVE v1 via `supabase functions list`. Also added `[functions.receive-reservation] verify_jwt = false` to `PDMS/supabase/config.toml` (was missing — without it the gateway would 401 CRM's `X-Connection-Key` call once deployed, since CRM has no Bearer anon token). Deployed `receive-reservation` with `--no-verify-jwt` to match.
2. **500 `client_insert_failed: Could not find the table 'public.clients' in the schema cache`** on retry. Root cause: migrations 0018/0019/0020 were committed locally but never applied to remote PDMS. **Fix:** applied all three via `supabase db query --linked --file …` (same pattern as 0015/0016 — see migration-ledger drift in the connection handoff), then `notify pgrst, 'reload schema'` to force PostgREST to pick up the new tables. Verified all 5 tables (`clients`, `reservations`, `reservation_payment_plans`, `reservation_payment_schedule_rows`, `reservation_payment_transactions`) exist on remote.

**Lesson for future cross-project skills:** "code complete" ≠ "shipped." Every PDMS-side skill must end with two explicit deploy steps for the remote project (`fhovwwwsxsgeeabfsyxs`): (a) `supabase functions deploy <new fns> --project-ref …` (use `--no-verify-jwt` for any function CRM dials in to without a Bearer token), and (b) apply new migrations via `supabase db query --linked --file …` + `notify pgrst, 'reload schema'`. The auto-mode classifier blocks both as production actions — surface them to the user explicitly rather than burying them in §7.

§6 sign-off (unchanged from 2026-06-04): all 3 recommended options accepted (full drop migration, manual button, trust CRM snapshot).

**Session-2 follow-ups (2026-06-04, later):**
- Dropped the `ReservationCoBuyers` table from the CRM side. User had manually dropped the table in DB; we removed `Models/ReservationCoBuyer.cs`, its DbSet + Fluent config, the `CoBuyers` nav on `Reservation`, `ReservationCoBuyerResponse` DTO + the `CoBuyers` list on `ReservationDetailResponse`, the `.Include(r => r.CoBuyers…)` in the repo, the mapping in the service. Generated migration `20260604063409_DropReservationCoBuyersTable` using `DROP TABLE IF EXISTS … CASCADE;` so it's idempotent against the manual drop. Folded the previously-unmigrated `PushedToPdmsAtUtc` / `RemotePdmsReservationId` column adds into the same migration (was sitting as an empty `AddReservationPdmsPushTracking` placeholder — deleted). Frontend: removed `ReservationCoBuyer` type + `coBuyers` on `ReservationDetail` in `src/types/reservation.types.ts`.
- Added detail page wiring on PDMS so the reservation row is actually openable: new `get-reservation-payments` Edge Function (one-shot enriched detail with paid/balance/status per row + stage totals + equity completion flag), new `src/app/pages/reservations/reservation-detail.component.ts` (Financial Breakdown KPIs, Stage tabs with locked/active/paid pills, schedule tables with per-row Record buttons, Compute + Record dialogs, Transactions log), `/reservations/:id` lazy route. Made list rows clickable.
- Fixed pre-existing bug in `compute-reservation-payment` + `record-reservation-payment`: `auth.user_id` → `auth.user.id` (the org auth context exposes the PDMS user row via `user.id`, not a top-level field).
- Verified snapshot↔receive alignment: CRM `BuildReservationSnapshot` sends `client.{displayName,personId,email,phone,companyName}` and `reservation.paymentTerms.{mode,downPaymentAmount,downPaymentPercent,downPaymentMonths,monthlyPayment,termFrom,termTo,balloonAmount,balloonDate,balancePercent,lenderName,lenderRatio}`. PDMS `receive-reservation` consumes exactly those + items[]. Fields not stored on the reservation row (downPaymentAmount, termFrom/To, balloonDate) are deliberately derived during `compute-reservation-payment`, not snapshotted — keeps the schema lean.

**Execution progress:**
- [x] §7.1 CRM teardown ✅ done 2026-06-04. Removed `Models/ReservationPayment{Plan,ScheduleRow,Transaction}.cs`, both repo files, both service files, builder, DTOs file, 5 controller endpoints, DI registrations, AppDbContext DbSets + fluent config. Generated migration `20260604062506_DropReservationPaymentTables` (drops 3 tables in FK-safe order). Web frontend: deleted `pages/Reservations/components/payments/` folder (5 components), `types/reservationPayment.types.ts`, `services/reservationPaymentsService.ts`, `store/useReservationPaymentsStore.ts`. Unmounted PaymentsCard from `ReservationDetail.tsx`; unwired from `resetOrgStores.ts`. Backend builds 0 errors; web tsc clean.
- [x] §7.2 CRM push endpoint (backend) ✅ done 2026-06-04. Added `Reservation.PushedToPdmsAtUtc` + `RemotePdmsReservationId` columns (migration `AddReservationPdmsPushTracking`). New repo helper `IConnectionRepository.GetActivePdmsConnectionAsync` (lifted from inventory repo so both flows share). New client method `IRemoteConnectionClient.SendReservationAsync` posting to `PathFor("receive-reservation")` with `X-Connection-Key`. New service method `ReservationService.PushToPdmsAsync(orgId, userId, id, force)` with idempotent short-circuit, Approved-only gate, status-event audit row, and `BuildReservationSnapshot` private helper for the payload envelope. New endpoint `POST /api/reservations/{id:guid}/push-to-pdms?force=true`. Surfaced `pushedToPdmsAtUtc` + `remotePdmsReservationId` on `ReservationDetailResponse`.
- [x] §7.2b CRM push endpoint (web + mobile buttons) ✅ done 2026-06-04. Web: added `PushReservationResponse` + push fields to `reservation.types.ts`, `reservationsService.pushToPdms()` method, `handlePushToPdms` handler + Send-to-PDMS button on the right-aside actions (visible when Approved && !pushedToPdmsAtUtc), and a green confirmation chip once pushed. Mobile: parallel additions to `models/reservation.ts`, `reservations-api.ts`, `reservation-detail-screen.tsx` — uses an Alert.alert success on push and a `cloud-done` chip once handed off.
- [x] §7.3 PDMS migrations 0018/0019/0020 ✅ done 2026-06-04. Files: `supabase/migrations/0018_pdms_clients.sql` (clients table, unique on (org, source_crm_person_id) with partial constraint so locally-created rows don't collide), `0019_pdms_reservations.sql` (reservations with idempotency anchor on (source_crm_org_id, source_crm_reservation_id) + best-effort FKs to projects/units + snapshotted payment-terms header), `0020_pdms_reservation_payments.sql` (plan/schedule/transactions with CHECK constraints on payment_mode, type, stage, payment_method). All three apply via `supabase db push` or migration runner.
- [x] §7.4 PDMS receive-reservation function ✅ done 2026-06-04. `supabase/functions/receive-reservation/index.ts` — X-Connection-Key authed via `authenticateConnectionRequest()`. Upserts client (match by `(org, source_crm_person_id)` then update; otherwise insert) and reservation (match by `(source_crm_org_id, source_crm_reservation_id)` then update; otherwise insert). Logs `inbound:receive-reservation` to `connection_events`. Returns `{ ok, reservationId, clientId }`.
- [x] §7.5 PDMS payment_compute.ts port ✅ done 2026-06-04. `supabase/functions/_shared/payment_compute.ts` — exports `validate`, `compute`, `buildEquitySchedule`, `buildAmortization`. One-for-one port of the C# `ReservationScheduleBuilder` with `MidpointRounding.AwayFromZero` parity. Pure (no I/O). ISO-date utilities live at the bottom; `addMonths` uses UTC to avoid timezone drift.
- [x] §7.6 PDMS compute + record functions ✅ done 2026-06-04. `compute-reservation-payment/index.ts` — admin-JWT, loads reservation, equity-lock guard via count of Reservation/Equity txns, calls validate+compute+build*, deletes prior schedule rows, upserts plan, inserts equity+amort rows in one call. `record-reservation-payment/index.ts` — admin-JWT, anti-overpayment cap via `row.amount - sum(txns)`, stage/type alignment based on schedule row type, amortization-eligibility check on stage=Amortization. Both return `{ ok, code? }` on the 409 paths (`EquityLocked`, `EquityNotComplete`).
- [x] §7.7 PDMS Angular pages ✅ done 2026-06-04. Helper Edge Functions `list-reservations` + `list-clients` (both admin-JWT) for the list views. New `src/app/reservations/reservations.service.ts` exposing `reservations` + `clients` signals + auto-org-scoped fetches via the standard `X-Pdms-Auth` + `X-Pdms-Org` headers. New pages `src/app/pages/reservations/reservations.component.ts` (KPI strip + table with project/unit/client/agent/mode/totals) and `src/app/pages/clients/clients.component.ts` (table with name/contact/company/reservation-count). Routes wired in `src/app/app.routes.ts` — `/reservations` replaced the coming-soon placeholder, `/clients` added.
- [x] §7.8 End-to-end test — partial 2026-06-05. Steps (1)-(4) exercised: paired connection live, deal converted + submitted + approved, Send-to-PDMS button triggered. First attempt 404'd on missing function deploy; second attempt 500'd on missing schema. Both root causes fixed (see top-of-doc 2026-06-05 session). Steps (5)-(8) — viewing the row in PDMS `/reservations`, computing the plan, recording a transaction — still pending manual exercise but the functions + tables they need are now live.

**Supersedes:** `paymentreservationprocess.md` (CRM-side payment computation) — that work is being **partially reverted**: the payment-compute math moves to PDMS, the schedule + transaction tables move to PDMS, and CRM keeps only the lightweight payment-terms form fields it already had pre-Phase-12.

---

## 1. Why this change

The CRM is a sales tool — it tracks deals, conversions, and the formal F-SAM-004 reservation record. Once a reservation is **Approved**, the unit is sold and the buyer enters a multi-year payment relationship that has nothing to do with the sales rep anymore. PDMS is the property-management system that already owns inventory, units, projects, and is the natural home for the post-sale lifecycle.

User direction (2026-06-04, verbatim paraphrased):
> The computation of payment and reservation payment terms should be done on the PDMS. The reservation in the CRM is just to save the payment terms and reservation fee — the calculation should be done on the PDMS. … In the CRM after the reservation is approved, there should be a button to send reservation to PDMS which will create a reservation data in the PDMS. In PDMS create a reservation table — contents are only approved reservations from the CRM. Also create a client list — the customer/contact related to that reservation coming from the deal/contacts — so PDMS can track payment.

---

## 2. Final picture

```
                         ┌─────────────────────────────────────────────────┐
       CRM (.NET API)    │                                                 │
                         │   Deals → Reservations (Draft → Pending →       │
                         │   Approved → Cancelled). Stores PaymentTerms    │
                         │   header + ReservationFee receipt.              │
                         │   NO payment plan / schedule / transactions.    │
                         │                                                 │
                         │   After Approve: rep clicks                     │
                         │   [Send to PDMS] ──────────────────────┐        │
                         └────────────────────────────────────────┼────────┘
                                                                  │  X-Connection-Key
                                                                  │  HTTPS push
                                                                  ▼
                         ┌─────────────────────────────────────────────────┐
       PDMS              │                                                 │
   (Supabase Edge Fns +  │   Receives reservation snapshot.                │
       Angular)          │   Upserts: reservations row, clients row(s),    │
                         │   project/unit link, computed payment_plan +    │
                         │   payment_schedule + payment_transactions.      │
                         │                                                 │
                         │   Angular page /pages/reservations:             │
                         │   list + detail + record-payment UI.            │
                         │   Payment-tracking is PDMS-owned from here.     │
                         └─────────────────────────────────────────────────┘
```

---

## 3. CRM-side teardown (what gets removed)

The CRM Phase-12 payment work (built 2026-06-03) is being torn down. **Drop migration** rather than soft-deprecation — the tables only ever held the one row that the user already manually deleted (RSV-2026-0001), so there's no production data to preserve.

**Delete:**
- `Models/ReservationPaymentPlan.cs`
- `Models/ReservationPaymentScheduleRow.cs`
- `Models/ReservationPaymentTransaction.cs`
- `Repositories/IReservationPaymentRepository.cs`
- `Repositories/ReservationPaymentRepository.cs`
- `Services/Reservations/IReservationPaymentService.cs`
- `Services/Reservations/ReservationPaymentService.cs`
- `Services/Reservations/ReservationScheduleBuilder.cs`
- `DTOs/Reservations/ReservationPaymentDtos.cs`
- The 5 payment endpoints on `ReservationsController` (`/payments/compute-equity`, `/payments/compute`, `/payments/update-amortization`, `/payments/record`, `GET /payments`)
- DI registrations in `Program.cs` (IReservationPaymentRepository + IReservationPaymentService)
- `AppDbContext` DbSets + fluent config for the 3 payment entities
- Web frontend payments folder: `CRMMHIWEB/.../pages/Reservations/components/payments/` (PaymentsCard, FinancialBreakdownCard, PaymentScheduleTable, ComputePaymentDialog, RecordPaymentDialog) — and the `PaymentsCard` mount in `ReservationDetail.tsx`
- Web types: `src/types/reservationPayment.types.ts`
- Web service: `src/services/reservationPaymentsService.ts`
- Web store: `src/store/useReservationPaymentsStore.ts` (+ unwire from `resetOrgStores.ts`)

**New EF Core migration:** `DropReservationPaymentTables` — drops `ReservationPaymentTransactions`, `ReservationPaymentScheduleRows`, `ReservationPaymentPlans` in the right FK order. Auto-applies on next `dotnet run`.

**Kept on the CRM side (unchanged):**
- `Reservation` table + everything that's NOT payment-plan-related
- `ReservationPaymentTerms` table (the 1:1 with the form fields — DownPaymentAmount, DownPaymentPercent, DownPaymentMonths, MonthlyPayment, TermFrom/To, BalloonAmount, BalloonDate, BalancePercent, LenderName, LenderRatio). This is the **terms header** the rep fills in; PDMS uses it as input to its own computation.
- `Reservation.ReservationFee*` fields (Amount, Method, CheckNo, CheckDate, Branch, Purpose) — receipt of the fee is still recorded on the CRM reservation record itself
- `PaymentTermsCard.tsx` on the web — keeps the existing mode-selector + sub-form for SpotCash / Financing / BankFinancing / PagIbigFinancing

---

## 4. New CRM-side push endpoint + button

**Endpoint:** `POST /api/reservations/{id:guid}/push-to-pdms`
- Gated by `[Authorize] [RequireOrganization] [RequireRealtyOrg]`
- Requires `Status == Approved` (400 otherwise)
- Requires a valid `organization_connections` row to the PDMS org (404 "No PDMS connection paired" otherwise)
- Idempotent: if `PushedToPdmsAtUtc` is already set, returns 200 + the existing remote id (don't double-push). Caller can pass `?force=true` to override.
- Posts a `reservation.approved` snapshot to `{pdms-base}/functions/v1/receive-reservation` with `X-Connection-Key` header (the outbound key from the connection row).

**New CRM column:** `Reservation.PushedToPdmsAtUtc DateTime?` + optional `Reservation.RemotePdmsReservationId Guid?` — migration `AddReservationPdmsPushTracking`.

**Snapshot payload shape** (`kind: 'reservation.approved'`):
```jsonc
{
  "kind": "reservation.approved",
  "schemaVersion": 1,
  "source": { "crmOrgId": 8, "crmReservationId": "<guid>" },
  "reservation": {
    "number": "RSV-2026-0001",
    "status": "Approved",
    "reservationDate": "2026-...",
    "approvedAtUtc": "...",
    "agent": { "name": "...", "email": "...", "id": 12 },
    "totals": {
      "totalContractPrice": 0, "discountAmount": 0,
      "netTotal": 0, "grandTotal": 0,
      "reservationFeeAmount": 10000
    },
    "paymentTerms": {
      "mode": "BankFinancing",
      "downPaymentAmount": 0, "downPaymentPercent": 20, "downPaymentMonths": 12,
      "monthlyPayment": 0, "termFrom": "...", "termTo": "...",
      "balloonAmount": 0, "balloonDate": null,
      "balancePercent": 80,
      "lenderName": "...", "lenderRatio": "20/80"
    },
    "project": { "name": "ATO Homes", "location": "...", "remoteProjectId": null },
    "items": [
      { "itemName": "...", "unitNumber": "...", "unitTypeCode": "...",
        "remoteUnitId": "<pdms guid>", "quantity": 1, "price": 0, "lineTotal": 0 }
    ]
  },
  "client": {
    "displayName": "Maureen Perez",
    "personId": "<crm guid>",      // for re-pairing if PDMS already has them
    "email": "...", "mobile": "...", "landline": "...",
    "address": "..."
  }
}
```

**Web button:** in `ReservationDetail.tsx` right-aside actions, when `isApproved && !current.pushedToPdmsAtUtc`. Disabled state when already pushed (shows "Already in PDMS — pushed {date}").

**Mobile button:** same logic in `reservation-detail-screen.tsx`.

---

## 5. PDMS-side new work

### 5.1. Migrations

`PDMS/supabase/migrations/0018_pdms_reservations.sql`:
```sql
create table public.reservations (
  id uuid primary key default gen_random_uuid(),
  organization_id uuid not null references public.organizations(id) on delete restrict,
  reservation_number text not null,
  status text not null default 'Approved',         -- Approved | Cancelled
  reservation_date date not null,
  approved_at_utc timestamptz,
  client_id uuid references public.clients(id) on delete set null,
  project_id uuid references public.projects(id) on delete set null,
  unit_horizontal_id uuid references public.project_unit_horizontal(id) on delete set null,
  unit_vertical_id uuid references public.project_unit_vertical(id) on delete set null,
  agent_name text,
  agent_email text,
  total_contract_price numeric(18,2) not null default 0,
  discount_amount numeric(18,2) not null default 0,
  net_total numeric(18,2) not null default 0,
  grand_total numeric(18,2) not null default 0,
  reservation_fee_amount numeric(18,2) not null default 0,
  -- Snapshotted payment terms (header — drives the per-reservation compute)
  payment_mode text,
  down_payment_percent numeric(5,2),
  down_payment_months int,
  -- Source-of-truth pointers back to CRM (idempotency)
  source_crm_org_id int not null,
  source_crm_reservation_id uuid not null,
  unique (source_crm_org_id, source_crm_reservation_id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);
create index on public.reservations(organization_id, status);
create index on public.reservations(client_id);
```

`PDMS/supabase/migrations/0019_pdms_clients.sql`:
```sql
create table public.clients (
  id uuid primary key default gen_random_uuid(),
  organization_id uuid not null references public.organizations(id) on delete restrict,
  display_name text not null,
  email text,
  mobile text,
  landline text,
  address text,
  source_crm_org_id int,
  source_crm_person_id uuid,
  unique (organization_id, source_crm_person_id),   -- one client per CRM person per org
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);
create index on public.clients(organization_id, lower(coalesce(email, '')));
```

`PDMS/supabase/migrations/0020_pdms_reservation_payments.sql` — three tables, ported from the CRM versions but in snake_case and with uuid PKs:
```sql
create table public.reservation_payment_plans (
  id uuid primary key default gen_random_uuid(),
  reservation_id uuid not null unique references public.reservations(id) on delete cascade,
  payment_mode text not null,
  down_payment_percent numeric(5,2) not null,
  number_of_months int not null,
  payment_option text not null default 'Straight',
  monthly_payment_override numeric(18,2) not null default 0,
  less_reservation_fee boolean not null default false,
  is_bank_financing boolean not null default false,
  is_pag_ibig_financing boolean not null default false,
  total_contract_price numeric(18,2) not null,
  reservation_fee_amount numeric(18,2) not null,
  down_payment_amount numeric(18,2) not null,
  net_equity numeric(18,2) not null,
  monthly_equity numeric(18,2) not null,
  monthly_from_date date,
  monthly_to_date date,
  balloon_payment numeric(18,2) not null default 0,
  balloon_term int not null default 0,
  balloon_date date,
  balance_percent numeric(5,2) not null,
  balance_amount numeric(18,2) not null,
  financing_split text,
  computed_at_utc timestamptz not null default now(),
  updated_at_utc timestamptz not null default now()
);

create table public.reservation_payment_schedule_rows (
  id uuid primary key default gen_random_uuid(),
  reservation_id uuid not null references public.reservations(id) on delete cascade,
  type text not null,                              -- Equity | Balloon | Amortization
  term int not null,
  amount numeric(18,2) not null,
  due_date date not null,
  from_date date,
  to_date date,
  created_at_utc timestamptz not null default now()
);
create index on public.reservation_payment_schedule_rows(reservation_id, due_date, term);

create table public.reservation_payment_transactions (
  id uuid primary key default gen_random_uuid(),
  reservation_id uuid not null references public.reservations(id) on delete cascade,
  payment_schedule_row_id uuid references public.reservation_payment_schedule_rows(id) on delete set null,
  stage text not null,                              -- Reservation | Equity | Amortization
  type text not null,
  amount numeric(18,2) not null,
  payment_date date not null,
  payment_method text not null,
  reference_no text not null default '',
  remarks text,
  created_by_user_id uuid,
  created_at_utc timestamptz not null default now()
);
create index on public.reservation_payment_transactions(reservation_id, stage, payment_date);
```

### 5.2. Edge functions

**`PDMS/supabase/functions/receive-reservation/index.ts`** — inbound endpoint.
- Authenticates via `authenticateConnectionRequest()` (X-Connection-Key)
- Parses snapshot, upserts client by `(organization_id, source_crm_person_id)`, upserts reservation by `(source_crm_org_id, source_crm_reservation_id)`, optionally calls compute (see below)
- Logs to `connection_events`
- Returns `{ ok: true, reservationId, clientId }`

**`PDMS/supabase/functions/_shared/payment_compute.ts`** — port of `ReservationScheduleBuilder.cs` to TypeScript. Pure (no I/O). Exports:
- `validate(input)` → string | null
- `compute(input, nowUtc)` → `Plan`
- `buildEquitySchedule(plan)` → `Row[]`
- `buildAmortization(plan, equityRows)` → `Row[]`

**`PDMS/supabase/functions/compute-reservation-payment/index.ts`** — admin endpoint (JWT auth like `send-inventory`) for the PDMS staff to compute/recompute a reservation's plan + schedule. Same guards as the CRM version had: equity-lock (if any txn exists), DP ∈ {15, 20}, exactly one financing type.

**`PDMS/supabase/functions/record-reservation-payment/index.ts`** — admin endpoint that appends a `reservation_payment_transactions` row with the same anti-overpayment + stage/type checks the CRM had.

### 5.3. Angular

**`PDMS/src/app/pages/reservations/`** new folder:
- `reservations.component.ts` + html + scss — list view (table: number, project, unit, client, total, status)
- `reservation-detail.component.ts` — detail with PaymentBreakdown, PhaseTabs (Equity / Amortization), per-row Record button
- `reservations.service.ts` — calls `compute-reservation-payment`, `record-reservation-payment`, and direct supabase-js reads for the list/detail

**`PDMS/src/app/pages/clients/`** new folder:
- `clients.component.ts` — simple list of client rows, filtered by org. Each row click → reservations they own.

**Route registration** in `src/app/app.routes.ts` — replace the existing `reservations` placeholder (line ~33 today is `coming-soon`).

---

## 6. Decisions needed before execution

1. **CRM teardown — drop or deprecate?** Recommend: full drop migration (`DropReservationPaymentTables`) since the only row that ever existed has already been deleted manually. Alternative: keep the tables empty, don't drop — costs nothing but leaves dead schema.
2. **Auto-push on Approve, or manual button?** Recommend: **manual button**. The rep should confirm the reservation is ready (e.g., terms set, fee received) before handoff. Auto-push couples two systems too tightly and removes the human checkpoint.
3. **Should PDMS pull TCP / pricing math itself or trust the CRM snapshot?** Recommend: trust the snapshot (CRM is the source of truth for "what was sold for how much"). PDMS computes only the payment-plan derivations (down payment amount, equity rows, amortization).
4. **What happens to a Cancelled reservation that's already in PDMS?** Recommend: CRM pushes a `reservation.cancelled` event later (Phase 2 of this skill). For MVP, leave it alone — PDMS staff handle it manually.
5. **Schema scrubbing of dropped BuyerResidence + CoBuyers (Phase 14 work)?** Out of scope of this skill — leave that for a separate `DropBuyerResidenceAndCoBuyers` migration if/when wanted.

---

## 7. Execution order

After §6 sign-off:

1. **CRM teardown** — delete files, generate `DropReservationPaymentTables` migration, build clean (≈45 min)
2. **CRM push endpoint** — add `Reservation.PushedToPdmsAtUtc`/`RemotePdmsReservationId`, migration, service method, controller endpoint, web + mobile buttons (≈90 min)
3. **PDMS migrations 0018/0019/0020** — three SQL files, apply with supabase CLI (≈30 min)
4. **PDMS `receive-reservation` Edge Function** — upsert client + reservation, log event (≈45 min)
5. **PDMS `payment_compute.ts` port** — translate the C# pure functions to TypeScript (≈60 min)
6. **PDMS compute + record Edge Functions** — admin endpoints with same guards as the CRM versions had (≈60 min)
7. **PDMS Angular pages** — reservations list + detail + clients list (≈3 hr — biggest chunk)
8. **End-to-end test** — convert a deal in CRM, approve, push to PDMS, compute in PDMS, record a payment in PDMS, verify (≈30 min)

Total estimate: ~7–8 hours of focused work spread across two repos.

---

## 8. Files that will land

CRM:
- `Migrations/<timestamp>_DropReservationPaymentTables.cs`
- `Migrations/<timestamp>_AddReservationPdmsPushTracking.cs`
- `Models/Reservation.cs` (add 2 fields)
- `Services/Reservations/IReservationService.cs` + `ReservationService.cs` (add `PushToPdmsAsync`)
- `Services/Reservations/IReservationPdmsClient.cs` + impl (HTTP push)
- `Controllers/ReservationsController.cs` (1 new endpoint)
- `CRMMHIWEB/src/pages/Reservations/ReservationDetail.tsx` (add button)
- `MHIMOBILECRM/src/features/reservations/components/reservation-detail-screen.tsx` (add button)

PDMS:
- `supabase/migrations/0018_pdms_reservations.sql`
- `supabase/migrations/0019_pdms_clients.sql`
- `supabase/migrations/0020_pdms_reservation_payments.sql`
- `supabase/functions/receive-reservation/index.ts`
- `supabase/functions/compute-reservation-payment/index.ts`
- `supabase/functions/record-reservation-payment/index.ts`
- `supabase/functions/_shared/payment_compute.ts`
- `src/app/pages/reservations/{reservations,reservation-detail}.component.{ts,html,scss}`
- `src/app/pages/reservations/reservations.service.ts`
- `src/app/pages/clients/clients.component.{ts,html,scss}`
- `src/app/pages/clients/clients.service.ts`
- `src/app/app.routes.ts` (2 routes)
