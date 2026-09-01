# CRM → General Trading ERP: push a Sales Order — DESIGN / PLAN

**Date started:** 2026-07-13
**Status:** 🟢 FULLY BUILT + read-path verified live (2026-07-13). ERP function
installed; CRM API, deal linkage, web UI (incl. admin connect UI), and mobile UI
all done and typecheck/compile clean. `service_role` key obtained; **read path
verified live** against the ERP. **Remaining before go-live:** (1) verify the write
path (RPC push — blocked by the local safety sandbox, not yet run), (2) commit all
3 repos, (3) deploy API + web (+ mobile) — the live API still 404s `/api/trading/*`,
(4) an admin must Connect a GENERAL org with the key. **NOT production-ready yet — see
"Production-readiness review (2026-07-13)" for the 5 blockers** (web `.env`, DataProtection
key ring, unverified write path, anon-callable RPC, not committed/deployed). Decisions locked
with Ken (below).
> **2026-08-24 update — read `SESSION_HANDOFF_2026-08-24.md` before touching connections.**
> Three corrections to this doc: (a) the live API **no longer 404s** `/api/trading/*` — it
> returns 401, so item (3) above is stale and it has been deployed; (b) the ERP `companies`
> table has **two** id columns (`id` **and** `companyId`) that disagree for every company
> except LUFTCRETE, and picking the wrong one silently reads another company's data — see
> that handoff §2 before setting any `RemoteOrgId`; (c) **do not apply the DataProtection
> key-ring fix yet** — connection row 12 is the only surviving copy of the ERP
> `service_role` key, and switching the ring destroys it irrecoverably (§4 there).

**Related:** `Skills/generaltradingconnection.md` (the SHELVED read-only inventory-mirror
plan — we are **not** building that). This is a separate, write-direction feature:
the CRM **creates a Sales Order** in the General Trading ERP.

---

## The goal (Ken, 2026-07-13)

> "The CRM will send a sales order into this project (`ptoxtnfbztlavbtkwjdb`). A
> sales order consists of items from inventory. Always keep in mind each branch
> has its own inventory. Create a bridge to this project from the CRM."

So: a CRM user composes a sales order (pick company + branch → pick items from
that branch's inventory → qty) and the CRM pushes it into the ERP as a **Draft**
sales order.

---

## The target project — what it actually is

`https://ptoxtnfbztlavbtkwjdb.supabase.co` — a **full multi-company accounting/ERP**
(Supabase, region **ap-south-1**), 162 real tables (GL, AP/AR, supply chain, bin
cards, credit terms, etc.). **Not** a small inventory DB. Treat it as a live
system of record — do not write to it casually.

### Connectivity facts (learned 2026-07-13)
- The dedicated DB pooler `db.<ref>.supabase.co:6543` is **IPv6-only** — unreachable
  from IPv4-only hosts (`ENETUNREACH`). Do **not** design the production bridge on
  a direct DB connection.
- The **REST/PostgREST endpoint** (`https://<ref>.supabase.co/rest/v1/...`) **is
  IPv4-reachable**. RLS is disabled on the data tables. → **The bridge is HTTPS →
  PostgREST**, authenticated with a `service_role` key. This also honors the
  project's own security rule ("HTTPS only, no direct DB-to-DB").
- Shared-pooler path (only for admin/introspection, not the app): host
  `aws-1-ap-south-1.pooler.supabase.com`, port 6543/5432, user
  `postgres.ptoxtnfbztlavbtkwjdb`, SSL. (After a DB-password reset, Supavisor
  takes ~30–60 s to re-sync credentials.)

### Sales-order data model (verified)
Three tables: **`sales_orders`** (header) → **`sales_order_lines`** (items) →
`sales_order_activity` (written automatically by an `AFTER INSERT/UPDATE` trigger
`sales_order_activity_log` — **we never write it**).

`sales_orders` columns that matter:
| column | notes |
|---|---|
| `id` bigint | **GENERATED ALWAYS AS IDENTITY** — never send it |
| `companyId` int NOT NULL | FK-ish to `companies.id` |
| `soNo` text (nullable) | human doc no. `SO-YYYY-NNNN`; **app-generated**, no DB default/trigger |
| `customerId` bigint / `customerName` text | link to `customers` OR free text |
| `orderDate` / `deliveryDate` date | |
| `branchId` int / `branchName` text | branch the order is for (denormalized name) |
| `status` text NOT NULL DEF `'Draft'` | **CHECK**: Draft/Approved/Partial/Delivered/Closed/Cancelled/Rejected |
| `netTotal`,`vatTotal`,`grandTotal` numeric NOT NULL | see totals math |
| `preparedBy`,`createdBy` text | free-text names |
| `salesPersonId` int → **`users.id`** (ERP users) | CRM users aren't ERP users → leave null, use `salesPersonName` |
| `remarks`, `salesAddress`, `birReference` text | `birReference` is a candidate idempotency slot (see below) |

`sales_order_lines` columns that matter: `companyId` NOT NULL, `soId` NOT NULL FK,
`inventoryItemId` bigint (nullable), `itemCode`, `itemName`, `uom`, `qty`,
`unitPrice`, `lineTotal`, plus `vatAmount`/`deliveredQty`/`allocatedQty` (NOT NULL,
default 0). `id` is IDENTITY.

### Totals math (verified against all 5 live orders)
```
lineTotal  = qty * unitPrice
netTotal   = Σ lineTotal
vatTotal   = 0 in every existing order (VAT-exempt / handled elsewhere) → default 0 for v1
grandTotal = netTotal + vatTotal
```

### Branch = its own inventory (verified)
- Item catalog: `inventory_items` (id, companyId, itemCode, itemName, umDisplayName,
  `sellingPrice`, isActive). ~168 rows.
- **Per-branch price:** `inventory_branch_prices` (branchId, inventoryItemId,
  sellingPrice). **Sparse — only 4 rows.** → price resolution must fall back.
- **On-hand qty:** `accounting_inventory_bin_card` (companyId, inventoryItemId,
  locationId(warehouse), qtyIn, qtyOut). Warehouses roll up to branches via
  `accounting_branch_warehouses.branchId → accounting_branches.id`. On-hand for a
  branch = Σ(qtyIn − qtyOut) over that branch's warehouses. (Optional for v1.)
- Companies (`companies`, 11 active) and branches (`accounting_branches`). **Today
  only LUFTCRETE (companyId 5) has branches (1 CEBU-HEAD OFFICE, 2 MANILA-SATELLITE)
  and all existing sales orders.** The picker must read these live, not hardcode.

---

## ✅ Locked decisions (Ken, 2026-07-13)

1. **Write path → ERP RPC function.** The ERP exposes a Postgres function
   `crm_create_sales_order(payload jsonb)`; the CRM calls it via
   `POST /rest/v1/rpc/crm_create_sales_order` with the `service_role` key. The ERP
   owns SO numbering, totals, credit-hold checks, and any stock side-effects. The
   CRM never issues raw INSERTs and never touches the DB pooler.
2. **Scope → pick company + branch per order.** No fixed mapping. On each order the
   admin picks the ERP company, then a branch of that company. Company/branch lists
   are read live from the ERP.
3. **Trigger → manual "Create Sales Order" button on any deal stage.** Not gated on
   Won. Admin-triggered from the deal detail screen (GENERAL org).
4. **Line items → live picker from the branch's ERP inventory.** When composing the
   order the CRM reads `inventory_items` (+ branch price + optional on-hand) for the
   chosen company/branch; the user picks items and qty. Read-only, scoped feed — NOT
   a local mirror.

---

## Architecture

```
CRM (ASP.NET 6)                              General Trading ERP (Supabase, ap-south-1)
────────────────                             ──────────────────────────────────────────
[Create Sales Order] button on deal detail
        │
   TradingErpService (new)
   • GET companies / branches (picker)  ───►  GET  /rest/v1/companies, /accounting_branches
   • GET inventory items + prices       ───►  GET  /rest/v1/inventory_items, /inventory_branch_prices
        │  (all HTTPS + apikey/Authorization: service_role)
   • build sales-order payload (jsonb)
   • push                               ───►  POST /rest/v1/rpc/crm_create_sales_order
        │                                        └─ ERP fn: assign soNo, compute totals,
        ◄── { id, soNo, grandTotal } ──────         insert header+lines (status='Draft'),
                                                     trigger auto-logs activity
   • store remote soId/soNo on the deal (idempotency)
```

**Why RPC over PostgREST multi-insert:** header + lines must be one transaction.
PostgREST can't span two tables atomically; a function can. It also keeps
SO-numbering and credit rules on the ERP where they belong.

---

## Connection storage (reuse the existing bridge, no handshake)

The pairing handshake (`crossplatform.md`) does **not** apply — the ERP is a raw
Supabase project that won't run the CRM's confirm/rotate endpoints. This is the
"Option A / we hold their key" model.

**Recommendation:** reuse `OrganizationConnection` with `RemoteSystem = "GENTRADE"`:
- `RemoteFunctionsUrl` = `https://ptoxtnfbztlavbtkwjdb.supabase.co/rest/v1`
- `OutboundKeyCiphertext` = the ERP **service_role key**, encrypted via the existing
  `IConnectionCrypto` (DataProtection).
- `Status` = `active` immediately on connect (skip the verification handshake).
- Gives free revoke/audit (`ConnectionEvent`) + the existing admin Connections UI.
- Add `GENTRADE` to `DTOs/Connections/ConnectionDtos.cs` `RemoteSystems`
  (`IsKnown`/`Normalize`). Do **not** store companyId here (picked per order).

(Alternative: a dedicated `TradingErpConnection` table. Reuse is lighter and gets
the audit/revoke surface for free.)

---

## The ERP-side function (must be created on `ptoxtnfbztlavbtkwjdb`)

This is the **only change on the ERP side**: one `SECURITY DEFINER` function, no
schema change. Draft spec (owner of the ERP should review credit-hold / VAT rules):

```sql
create or replace function public.crm_create_sales_order(payload jsonb)
returns jsonb language plpgsql security definer as $$
declare
  v_company int := (payload->>'companyId')::int;
  v_branch  int := (payload->>'branchId')::int;
  v_branch_name text;
  v_so_id bigint;
  v_so_no text;
  v_net numeric := 0;
begin
  select name into v_branch_name from accounting_branches
   where id = v_branch and "companyId" = v_company and "isActive";
  if v_branch_name is null then
    raise exception 'invalid branch % for company %', v_branch, v_company;
  end if;

  -- next soNo per company: SO-YYYY-NNNN
  select 'SO-'||to_char(now(),'YYYY')||'-'||
         lpad((coalesce(max(split_part("soNo",'-',3)::int),0)+1)::text,4,'0')
    into v_so_no
    from sales_orders where "companyId" = v_company;

  select coalesce(sum((l->>'qty')::numeric * (l->>'unitPrice')::numeric),0)
    into v_net from jsonb_array_elements(payload->'lines') l;

  insert into sales_orders
    ("companyId","soNo","customerId","customerName","orderDate","deliveryDate",
     "branchId","branchName",status,remarks,"netTotal","vatTotal","grandTotal",
     "preparedBy","createdBy","salesAddress","birReference")
  values
    (v_company, v_so_no, (payload->>'customerId')::bigint, payload->>'customerName',
     coalesce((payload->>'orderDate')::date, current_date),
     (payload->>'deliveryDate')::date, v_branch, v_branch_name, 'Draft',
     payload->>'remarks', v_net, 0, v_net,
     payload->>'preparedBy', payload->>'preparedBy', payload->>'salesAddress',
     payload->>'sourceRef')                    -- e.g. 'CRM:<orgId>:<dealId>' for idempotency
  returning id into v_so_id;

  insert into sales_order_lines
    ("companyId","soId","inventoryItemId","itemCode","itemName",uom,qty,"unitPrice","lineTotal","vatAmount")
  select v_company, v_so_id, (l->>'inventoryItemId')::bigint, l->>'itemCode',
         l->>'itemName', l->>'uom', (l->>'qty')::numeric, (l->>'unitPrice')::numeric,
         (l->>'qty')::numeric*(l->>'unitPrice')::numeric, 0
  from jsonb_array_elements(payload->'lines') l;

  return jsonb_build_object('id', v_so_id, 'soNo', v_so_no, 'grandTotal', v_net);
end $$;
```
Grant execute to the service role (default). Idempotency: `birReference` stashes
`CRM:<orgId>:<dealId>`; a follow-up can make the fn upsert / short-circuit if a row
with that `birReference` already exists (needs the ERP owner's call — no dedicated
column exists yet).

---

## CRM-side work (this repo)

### ✅ Phase 1 — API layer (BUILT 2026-07-13, compiles clean)
1. ✅ `DTOs/Connections/ConnectionDtos.cs` — added `RemoteSystems.GenTrade = "GENTRADE"`
   (+ `IsKnown`/`Normalize`).
2. ✅ `DTOs/Trading/TradingDtos.cs` — status/connect/company/branch/item + create-order DTOs.
3. ✅ `Repositories/IConnectionRepository.cs` + `ConnectionRepository.cs` —
   `GetActiveTradingConnectionAsync`.
4. ✅ `Services/Trading/ITradingErpService.cs` + `TradingErpService.cs` — PostgREST client
   (`apikey` + `Bearer`), verify-on-connect, `GetCompaniesAsync`/`GetBranchesAsync`/
   `GetInventoryAsync` (branch-price → item price → 0 fallback), `CreateSalesOrderAsync`
   (builds jsonb, `POST /rpc/crm_create_sales_order`, returns `{id, soNo, grandTotal, status}`).
   Reads the encrypted service_role key from the `GENTRADE` `OrganizationConnection`;
   GENERAL-gated (reads degrade to empty, writes throw).
5. ✅ `Controllers/TradingSalesOrderController.cs` — `[Authorize][RequireOrganization]`,
   `[RequireAdmin]` on connect/disconnect/sales-orders:
   - `GET  /api/trading/status`
   - `POST /api/trading/connect` / `POST /api/trading/disconnect`
   - `GET  /api/trading/companies`
   - `GET  /api/trading/companies/{companyId}/branches`
   - `GET  /api/trading/inventory?companyId=&branchId=&search=&page=&pageSize=`
   - `POST /api/trading/sales-orders`
6. ✅ `Program.cs` — named `HttpClient "TradingErp"` (30 s) + `AddScoped ITradingErpService`.

Connection storage reuses `OrganizationConnection` (`RemoteSystem=GENTRADE`,
`Status=active` on connect, service_role key in `OutboundKeyCiphertext` via
`IConnectionCrypto`; `RemoteFunctionsUrl` = `…/rest/v1`). No new migration.

### ✅ Phase 2 — deal linkage (BUILT 2026-07-13, compiles clean)
- `Models/Opportunity.cs` — added nullable `TradingSalesOrderId` (long), `TradingSalesOrderNo`
  (string, 40), `TradingSalesOrderAtUtc` (DateTime). Records the MOST RECENT push
  (multiple SOs per deal allowed — no idempotency guard).
- `DTOs/Opportunities/OpportunityResponse.cs` + `OpportunityService.MapToResponse` — surfaced the three fields.
- `Services/Trading/TradingErpService.cs` — after a successful push, best-effort stamps the
  deal (injected `IOpportunityRepository`); a stamping failure is logged, never fails the push
  (the ERP order already exists).
- Migration `20260713062606_AddOpportunityTradingSalesOrder` — three nullable cols on
  `Opportunities`, nothing else. Auto-applies at startup via `db.Database.Migrate()`.

### Phase 3 — web + mobile
**✅ Web (BUILT 2026-07-13, tsc clean)** — `CRMMHIWEB/crmmhiweb`:
- `src/types/trading.types.ts`, `src/services/tradingService.ts` (status/connect/disconnect/
  companies/branches/inventory/createSalesOrder).
- `src/types/opportunity.types.ts` — added `tradingSalesOrderId/No/AtUtc`.
- `src/pages/Opportunities/components/CreateSalesOrderModal.tsx` — company → branch →
  searchable branch-inventory picker → editable qty/price cart → submit.
- `OpportunityDetailModal.tsx` — gated on GENERAL + `tradingService.getStatus().isEnabled`;
  "Create Sales Order" button + "SO-YYYY-NNNN ✓" chip; opens the modal, stamps the deal locally.
- ✅ Admin **connect** UI — `pages/Connections/Connections.tsx` now shows a GENERAL-only
  "General Trading ERP" card: status (Connected + host / Not connected), a Connect dialog
  (project URL + service_role key, verified before save), reconnect, and a password-gated
  Disconnect (reuses `AdminConfirmDialog`). tsc clean.

**✅ Mobile (BUILT 2026-07-13, tsc clean on touched files)** — `MHIMOBILECRM`
(Expo Router, plain-fetch `ApiClient`, Zustand):
- `src/models/trading.ts`, `src/services/trading-api.ts` (getStatus/companies/branches/
  inventory/createSalesOrder via shared `apiClient`).
- `src/models/opportunity.ts` — added `tradingSalesOrderId/No/AtUtc`.
- `src/features/opportunities/components/create-sales-order-screen.tsx` — company → branch →
  debounced inventory search → tap-to-add cart (editable qty/price, running ₱ total) →
  customer/remarks → submit.
- `app/opportunity/[opportunityId]/sales-order/create.tsx` — Expo Router route (+ registered
  in `app/_layout.tsx`).
- `opportunity-detail-screen.tsx` — gated SALES ORDER section (button + `SO-… ✓` chip),
  trading-status probe (mirrors the REALTY reservation probe).
- `use-opportunities-store.ts` — `applyTradingSalesOrder(id, so)` stamps the deal locally.
- Pre-existing tsc errors in `settings.tsx`/`person-form.tsx`/`reservation-detail-screen.tsx`
  are unrelated (verified against baseline).

### Verification — live connectivity test (2026-07-13)
Tested directly against the ERP over HTTPS/PostgREST with the `service_role` key
(the exact transport `TradingErpService` uses), since the deployed CRM doesn't have
`/api/trading/*` yet.
- ✅ **Key auth** (apikey + Bearer) → 200.
- ✅ **Read path**: `companies` (11), LUFTCRETE (companyId 5) branches
  [1 CEBU-HEAD OFFICE, 2 MANILA-SATELLITE], `inventory_items`, `inventory_branch_prices`
  all return. NB most `inventory_items.sellingPrice` are **null** → the branch-price →
  item-price → 0 fallback is load-bearing.
- ⏳ **Write path (RPC push)**: NOT yet verified — the local safety sandbox blocks
  data-writing calls to the live ERP. Test script ready
  (`scratchpad/erp_write.js`): pushes one Draft SO to ZZ-TEST company 15 / branch 3,
  reads it back, deletes it. Run via `!`-prefix in-session or grant permission.
- ℹ️ The ERP RPC function's insert has therefore **never actually run** — installing it
  verified it *exists*; the write test (above) is what proves it *works*.

### ⏳ Not done — critical path to go-live
1. **Verify write path** (run the RPC push test).
2. **Commit** — all 3 repos are uncommitted: CRM API (`MobileCRM`), web
   (`CRMMHIWEB/crmmhiweb`), mobile (`MHIMOBILECRM`), plus this doc.
3. **Deploy** — live API `api-crmmobile.myvancloud.com` 404s `/api/trading/*`; the
   Phase-2 migration (3 nullable Opportunity cols) isn't applied there yet. Web/mobile
   builds also undeployed.
4. **Connect a GENERAL org** — no org has the key stored yet; admin does this once via
   Connections → General Trading ERP → Connect (web UI built). Penta Hive is
   **MANUFACTURING** (feature gated off); LUFTCRETE (CRM org id 9) is GENERAL and is the
   ERP tenant with real inventory — the natural first org.

### Test account / env notes (2026-07-13)
- Deployed API: `https://api-crmmobile.myvancloud.com`; web `.env` VITE_API_BASE_URL points there.
- Test login `it@gmail.com` = Admin across many orgs. Org types: Penta Hive(1)=MANUFACTURING,
  PSI(3)/ACS(2)/Fortify(11)/LUFTCRETE(9)/Paylalo(16)/APEX(7)=GENERAL, MPDI(8)=REALTY.
- ⚠️ **CRM org id ≠ ERP companyId.** CRM LUFTCRETE = org 9; ERP LUFTCRETE = companyId 5.
  The order flow picks the ERP company from the live `/companies` list — they are not the
  same id space, do not hardcode a mapping.
- The ERP `service_role` key is a secret (JWT `role=service_role`). Do NOT commit it; it
  lives only in the encrypted `GENTRADE` connection row once an admin connects.

**Gating:** `OrganizationType == GENERAL` + active `GENTRADE` connection; degrade to
empty/disabled like `InventoryService` does for REALTY. Admin-only writes.

**Price resolution (CRM builds the line unitPrice default):** branch price
(`inventory_branch_prices`) → item `sellingPrice` → user-entered. Editable in the picker.

---

## RESOLVED (Ken, 2026-07-13)

1. ✅ **Who creates the ERP function** → Claude installed `crm_create_sales_order`
   on the live ERP (SECURITY DEFINER, execute granted to `service_role` only),
   with explicit go-ahead. Verified present; **not yet smoke-tested with a live insert.**
2. ✅ **Credit-hold** → Draft is always allowed; no `creditHold` check in the function.
   Approval/enforcement happens later in the ERP.
3. ✅ **Customer** → **free text**. Push `customerName` from the CRM deal;
   `customerId` null. No ERP customer lookup in v1.
4. ✅ **VAT** → v1 pushes `vatTotal = 0` (matches all existing orders). Tax-code
   handling deferred.
5. ✅ **Re-push** → **allow multiple SOs per deal** (no upsert guard). `sourceRef`
   (`CRM:<orgId>:<dealId>`) is still stored in `birReference` for traceability only.

## STILL OPEN

6. **On-hand stock display.** Show branch on-hand in the picker (needs a summed read
   over bin card / a small ERP view), or v1 = catalog + price only? (Lean: v1 =
   catalog + price only.)
7. ✅ **service_role key** — obtained 2026-07-13; read path verified live. Stored only
   in the encrypted `GENTRADE` connection row once an admin connects; never committed.
8. ⏳ **Live write/insert test** — attempted against ZZ-TEST company 15 / branch 3 with
   cleanup, but the local safety sandbox blocked the write. Still the one unverified link
   (see Verification section). Mobile connect UI also still not built (web done).

## 2026-07-13 — PIVOT to per-company connection tokens (connectionCRM)

Supersedes the "paste base URL + service_role key" connect model and the "pick company
per order" decision. New model (Ken):

- **ERP registry table `public."connectionCRM"`** — one row per company:
  `(id, companyId → companies.id, companyName, token, isActive, createdAt, revokedAt)`,
  **RLS enabled (deny-all)** so tokens aren't readable with the anon key. Created via
  `scratchpad/erp_connectioncrm.js` (or the SQL emitted by `gen_tokens.js`).
- **Token format** — `crmconn_<base64url(json)>`, json = `{ v:1, url, companyId, company, key }`.
  It is **self-contained**: embeds the ERP URL + bound companyId + the service_role key
  (so the token is as sensitive as the key — Model A tradeoff, accepted).
- **One company per connection** — the CRM connection is bound to the company in the token.
  Order flow no longer picks a company (fixed); admin picks **branch + items** only. This
  reverses the earlier "pick company per order."
- **CRM changes (built, compiles/tsc clean):**
  - API: `ConnectTradingRequest` now `{ connectionToken }`; `TradingErpService.DecodeToken`
    parses it; connection stores companyId in `RemoteOrgId`, company name in `RemoteName`.
    `GetStatus` returns `companyId`/`companyName`. `GetBranches`/`GetInventory`/
    `CreateSalesOrder` derive the company from the connection (never trust client company).
    Removed `/companies` endpoint + `GetCompaniesAsync`. `/branches` no longer takes companyId.
  - Web: connect dialog = single `crmconn_…` textarea; create modal drops the company picker
    (shows the bound company from `/status`), branch+items only.
  - ⏳ Mobile: NOT yet reworked to the token model (still on the old company-picker flow).
- The **crmconn tokens embed the service_role key**; treat each token as a secret. The
  connectionCRM table is RLS-locked so only service_role can read them.

## Production-readiness review (2026-07-13)

Reviewed API + web (mobile excluded — see below). Ranked; unchecked = not done.

### 🔴 Blockers
1. **Web `.env` points at `http://localhost:5036`** (deployed URL commented out). Must
   revert to `https://api-crmmobile.myvancloud.com` before building/deploying web, or every
   user hits localhost. Left as-is only so current local testing works.
2. **DataProtection is bare `AddDataProtection()`** (Program.cs:102) — per-machine,
   non-persisted keys. Consequences: (a) the LUFTCRETE connection created via the LOCAL API
   has its `OutboundKeyCiphertext` sealed with the dev machine's key ring → **won't decrypt on
   the deployed server → must reconnect on the deployed instance**; (b) containerized/multi-
   instance prod without a shared, persisted key ring breaks ALL connections (PDMS/Movere too)
   on restart/scale. Fix: `PersistKeysTo…` + `SetApplicationName` (e.g. EF-backed key store).
3. **Write path never verified** — connect + reads proven live, but NO sales order has been
   successfully pushed yet (sandbox blocked the RPC test; UI test stopped at branch pick).
   Prove one end-to-end push before calling it production-ready.
4. **ERP RPC callable by anon.** Postgres grants EXECUTE to PUBLIC by default, so
   `crm_create_sales_order` is invokable with the ERP's public anon key. Harden on the ERP:
   `REVOKE EXECUTE ON FUNCTION public.crm_create_sales_order(jsonb) FROM public, anon, authenticated;`
   (service_role — what the CRM uses — keeps access.)
5. **Not committed / not deployed.** Live API 404s `/api/trading/*`; Phase-2 migration not applied there.

### 🟠 High — secret hygiene
- Handoff doc password leak **FIXED** (redacted). That same password is the CRM's **and**
  ERP's DB password and is in committed `appsettings.json` (pre-existing, CLAUDE.md-flagged).
  Move appsettings secrets to env/secret store and **rotate** — it's been widely shared.
- **`crmconn_` tokens embed the full service_role key** (Model A) — each token = full ERP admin,
  and tokens were shown in chat. Treat as secrets; **rotate the service_role key after go-live**
  (invalidates the shown tokens → regenerate connectionCRM rows).
- If `connectionCRM` was created, confirm **RLS enabled** (it stores key-bearing tokens).

### 🟡 Medium / cleanup
- **Mobile is out of sync / broken** (per Ken, deprioritized): still calls the removed
  `/companies` + companyId endpoints → its create flow errors. Finish the token rework or hide
  the mobile button before shipping mobile.
- Removed dead `TradingCompanyDto` (2026-07-13). API builds clean.

### ✅ Solid
- API + web compile/tsc clean; company scoping enforced server-side (client can't target another
  company); reads degrade to empty; connect verifies live before saving; key encrypted at rest;
  exception→HTTP mapping per house convention; migration additive.

### Go-live order
1. Complete one real push (#3) → 2. `REVOKE` (#4) → 3. commit API + web → 4. revert web `.env`
(#1) + decide DataProtection persistence (#2) → 5. deploy API + web → 6. **reconnect LUFTCRETE on
the deployed instance** (#2) → 7. rotate service_role key + regenerate tokens.

## Security / ops notes
- Bridge is HTTPS-only to the ERP REST endpoint; `service_role` key encrypted at rest
  (`IConnectionCrypto`), server-side only. Never expose it to web/mobile clients.
- The DB password used for schema introspection is **not** part of the production
  design — do not embed it in code/commits. (It is also the CRM's own DB password —
  treat as a high-value secret; rotate if it ever leaked.)
- Every read/write is company+branch scoped; validate branch∈company in the function.
