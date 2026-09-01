# CRM Contacts ↔ dbinternal Customers link — DESIGN / PLAN

> **2026-08-26 — AUTO-CREATE NOW BUILT (backend + web), UNTESTED against the live ERP.**
> Decision #2 (§2/§8) is implemented: `POST /api/trading/customer-links/auto-create`
> (`TradingErpService.AutoCreateLinkAsync`) + a "Create this contact in dbinternal" button in
> the empty state of the web link modal, behind `AdminConfirmDialog`. Builds + typecheck clean.
> - **Option A with an Option B fallback:** tries the ERP RPC `crm_create_customer`; only on
>   `PGRST202`/404 ("function not installed") falls back to a direct PostgREST insert. Any
>   other failure throws rather than retrying, so a failed write is never doubled.
> - **Dedup IS implemented** (§8 listed it as optional/none-for-v1). It matters more than the
>   doc assumed: the CRM holds `"EDGECON BUILDERS INC."` where the ERP holds
>   `"Edgecon Builders Inc."` — a case-sensitive `eq.` match misses and creates a duplicate.
>   The guard uses `fullname=ilike.` (case-insensitive equality, wildcards escaped) and links
>   to the existing customer instead of inserting.
> - **Both web surfaces done:** the contact record's link modal
>   (`ContactCustomerLink.tsx`) and the sales-order flow
>   (`CreateSalesOrderModal.tsx`), each offering it only in the "no customers found"
>   empty state. Typecheck + lint clean, `npm run build` succeeds.
> - **✅ VERIFIED END TO END against the live ERP (2026-08-26, Ken-run):**
>   - *Dedup path* — contact `0e5017d1-…` ("EDGECON BUILDERS INC.") linked to **existing**
>     customer **318** `"Edgecon Builders Inc."`; a re-read found exactly one `edgecon` row,
>     so nothing was duplicated. The differing case proves the `ilike` guard fired.
>   - *Idempotency* — a repeat call returns `"already linked — unlink it first"` before any
>     ERP call, so a double click cannot create a second customer.
>   - *Insert path* — contact `b676ed17-…` created customer **320** `"JGN CONSTRUCTION"`
>     with `mobileNumber 09694368679`, `email jgn0408@gmail.com`, `tin`/`customerTypeName`
>     null. Exactly one row.
>
> ### ⚠️ `crm_create_customer` is NOT installed on the ERP — Option B is what runs
> The live log says `ERP RPC crm_create_customer is not installed — falling back to a direct
> customers insert.` `SESSION_HANDOFF_2026-08-03.md` §8 implies the function exists (it lists
> it in the REVOKE hardening item); **it does not** — only `crm_create_sales_order` does.
> So the CRM is issuing raw `POST /customers` inserts with the service_role key and owns the
> defaults — the posture §2 argued *against*. The feature works; this is a standing decision:
> install the RPC (SECURITY DEFINER, mirroring the SO one) and the code picks it up
> automatically with no CRM change, or accept Option B deliberately.
> - **Mobile parity (§5) is CANCELLED**, not pending — 2026-08-26, web-only scope.

**Also fixed in `ContactCustomerLink.tsx`:** the status effect called `setEnabled(null)`
synchronously (a `react-hooks/set-state-in-effect` error). Readiness is now derived from a
`loadedFor` key, which additionally stops the previous contact's `companyName`/`link` from
flashing when `personId` changes — they were never reset.

**Date started:** 2026-07-27
**Status:** 🟢 Backend (link CRUD + SO flow) and Web (linking surface + SO contact
picker) BUILT 2026-07-27, link-to-existing path only. Auto-create-from-contact
(§2/§8) and mobile parity (§5) are **NOT built** — see "2026-07-27 — Web BUILT"
below for the current state (latest: "2026-07-28 — contact-detail link built + live
verification" — the contact-detail Link button is now built and all API routes verified
live). Depends on the existing GENTRADE bridge
(`Skills/generaltradingsalesorder.md`) — read that first; this feature adds a
*customer identity* layer on top of it.

**Related:**
- `Skills/generaltradingsalesorder.md` — the CRM → General Trading ERP sales-order
  bridge (BUILT). This plan makes the SO carry a **real ERP `customerId`** instead
  of the current free-text `customerName`.
- `Skills/generaltradingconnection.md` — shelved read-only inventory mirror (not built).

---

## The goal (Ken, 2026-07-27)

> "Place a link between the contacts in this CRM and the clients/customers in
> dbinternal. Create a table that holds the id from those 2 tables. That table
> will be **the truth** to creating Sales Orders that proceed into dbinternal
> (`https://ptoxtnfbztlavbtkwjdb.supabase.co`). The user will select which
> contacts he will link to a customer."

**Chain of truth:** CRM `Person` (contact) → **`TradingCustomerLink`** row → ERP
`customers.id`. When a Sales Order is composed, the ERP `customerId` is resolved
**server-side from the link table** — never free-typed. That link table is the
single source of truth for who an SO is billed to.

---

## Environment facts (verified 2026-07-27)

- **CRM contact** = `Models/Person.cs`, PK `Guid Id`, tenant-scoped by
  `OrganizationId`. Fields available for mapping: `FirstName`, `LastName`,
  `Email`, `Phone`, `CompanyName`, `Notes`, `SourceId`. **No address, no TIN.**
- **CRM deal** = `Models/Opportunity.cs` has a nullable `PersonId` (contact) and
  already carries `TradingSalesOrderId/No/AtUtc`.
- **ERP customers table** = `public.customers` on `ptoxtnfbztlavbtkwjdb`, scoped by
  `companyId int4`. LUFTCRETE = **companyId 5**, **134 active customers**
  (ZZ-TEST company 15 has 5). Columns (from Ken + live check): `id int8 identity`,
  `companyId int4 NOT NULL`, `sourceId int4 NULL`, `fullname text NOT NULL`,
  `telNumber`, `mobileNumber`, `address`, `email`, `tin` (all text NULL),
  `customerType int4 NULL`, `customerTypeName text NULL`, `isActive bool NOT NULL`,
  `createdAt timestamptz NOT NULL`, `createdBy text NULL`, `updatedAt/updatedBy`,
  `creditLimitAmount numeric NULL`, `creditHold bool NOT NULL`, `creditHoldReason text NULL`.
  - `customerType`/`customerTypeName` are **inconsistent** in the data (nulls,
    dup type 20 = "Developer"/"OWNER", mixed casing). → the link stores the ERP
    **id only**; type is display-only, defaulted on auto-create.
  - `sourceId` is `int4` → **cannot** hold a CRM `Person.Guid`. The mapping needs a
    dedicated table (this plan); we do not overload `sourceId`.
- **The SO RPC already accepts `customerId`.** `crm_create_sales_order` casts
  `(payload->>'customerId')::bigint` — today the CRM sends null. So **no ERP change
  is needed for linking**; only the *auto-create-customer* fallback needs an ERP write.

---

## ✅ Locked decisions (Ken, 2026-07-27)

1. **SO customer selection → standalone picker.** On the Create-Sales-Order screen
   the user explicitly picks the customer (via a **contact picker**), independent of
   the deal's `PersonId`. (Not auto-derived from the deal.) The deal id stays optional
   for traceability/chip.
2. **Unlinked contact → suggest + auto-create in the ERP.** If the picked contact has
   no link, the flow suggests creating a **new ERP customer auto-populated from the
   contact's info**, then links it and proceeds. (This is the escape hatch on top of #3.)
3. **Matching → link to existing ERP customers (primary).** The linking screen browses
   the existing dbinternal customers and links to one. Auto-create (#2) only fires when
   nothing exists / no link yet.

**Reconciliation of #2 + #3:** v1 supports **both** — manual link to an existing
customer (primary) **and** auto-create-from-contact (fallback when unlinked). The
auto-create path requires one ERP-side write (see "ERP-side work").

---

## 1. New CRM table — `TradingCustomerLink` (CRM DB, the source of truth)

`Models/TradingCustomerLink.cs` + DbSet `TradingCustomerLinks` + Fluent config in
`Data/AppDbContext.cs`. Guid PK (matches Person/Opportunity convention).

| Column | Type | Notes |
|---|---|---|
| `Id` | `Guid` | PK |
| `OrganizationId` | `int` | tenant scope — **filter first on every query** |
| `PersonId` | `Guid` | FK → `Persons` (ON DELETE CASCADE — drop link if contact deleted) |
| `ErpCompanyId` | `int` | bound ERP company (from connection `RemoteOrgId`) — scopes the customer |
| `ErpCustomerId` | `long` | **ERP `customers.id` — the truth** |
| `ErpCustomerName` | `string(300)` | snapshot of `fullname` at link time (display resilience) |
| `OrganizationConnectionId` | `int?` | FK → `OrganizationConnections` (which GENTRADE conn) |
| `LinkedByUserId` | `int` | audit |
| `IsActive` | `bool` | soft-unlink (default true) |
| `LinkedAtUtc`, `UpdatedAtUtc` | `DateTime` | UTC |

- **Unique index:** `(OrganizationId, PersonId, ErpCompanyId)` WHERE `IsActive` — a
  contact maps to at most one ERP customer per ERP company.
- **Cardinality:** many contacts → one ERP customer is allowed (several contact
  people at one client company). **No** unique on `ErpCustomerId`.
- Migration: `dotnet ef migrations add AddTradingCustomerLink`. No ERP schema change
  for the link itself.

---

## 2. ERP-side work (only for the auto-create fallback)

Linking to an existing customer needs **zero** ERP changes (reads use the existing
PostgREST + service_role transport). **Auto-create (#2)** needs one ERP write. Two options:

- **Option A (recommended) — RPC `crm_create_customer(payload jsonb)`**, `SECURITY
  DEFINER`, mirrors `crm_create_sales_order`. Inserts into `customers` with server-owned
  defaults (`isActive=true`, `creditHold=false`, `customerType=null`, `createdBy` from
  payload), validates `companyId`, returns `{ id, fullname }`. Keeps a single controlled
  entry point + lets the ERP own defaults. **Needs ERP-owner install** (like the SO RPC).
  - Harden the same way: `REVOKE EXECUTE … FROM public, anon, authenticated;` (service_role only).
- **Option B — direct PostgREST `POST /rest/v1/customers`** with the service_role key
  (RLS is off). No ERP code, but the CRM issues a raw insert and owns the defaults.

**Recommend A** for symmetry with the SO path and to keep insert rules on the ERP.
Either way, the CRM never writes the ERP DB directly except through the documented HTTPS surface.

**Field mapping (CRM `Person` → ERP `customers`) for auto-create:**
| ERP column | Source | Notes |
|---|---|---|
| `companyId` | connection's bound company | never client-supplied |
| `fullname` | `CompanyName` ?? `"{FirstName} {LastName}"` | ERP customers are usually orgs → prefer CompanyName |
| `email` | `Person.Email` | nullable |
| `mobileNumber` | `Person.Phone` | Person has one phone field |
| `telNumber`, `address`, `tin` | — | **null** (no CRM source) |
| `customerType`/`customerTypeName` | null / default | inconsistent in ERP; leave for ERP staff to set |
| `isActive` | `true` | |
| `creditHold` | `false` | |
| `createdBy` | `"CRM:{userName}"` | traceability |

- **Dedup:** the `TradingCustomerLink` unique index prevents re-creating for the same
  contact. Two *different* contacts sharing a company name could still create duplicate
  ERP customers — acceptable v1; optional later guard = match existing `fullname`+`companyId`
  before insert. `sourceId` can't hold the CRM Guid, so no FK-back is stored on the ERP row.

---

## 3. API (extends `TradingSalesOrderController` + `TradingErpService`)

All `[Authorize][RequireOrganization]`, GENERAL-gated, reads degrade to empty when
disabled; link/customer **writes** `[RequireAdmin]`. Company is always the connection's
bound company — never trust a client company id.

**ERP customer reads (for the linking picker):**
- `GET /api/trading/customers?search=&page=&pageSize=` →
  `customers?companyId=eq.{bound}&isActive=eq.true&select=id,fullname,tin,mobileNumber,email,customerTypeName,creditHold,creditLimitAmount&order=fullname.asc`
  + `or=(fullname.ilike.*term*,tin.ilike.*term*)`. **Mirrors `GetInventoryAsync` exactly.**

**Link CRUD (CRM DB):**
- `GET /api/trading/customer-links?search=&page=&pageSize=` — list links (join contact
  name + customer snapshot).
- `GET /api/trading/customer-links/by-person/{personId}` — resolve a contact's link
  (the SO picker calls this).
- `POST /api/trading/customer-links` `{ personId, erpCustomerId }` — link to existing;
  validates the customer exists in the bound company (read-back), enforces uniqueness.
- `POST /api/trading/customer-links/auto-create` `{ personId }` — create an ERP customer
  from the contact's fields (Option A/B), then create + return the link. (The #2 path.)
- `DELETE /api/trading/customer-links/{id}` — unlink (soft).

**New DTOs (`DTOs/Trading/`):** `TradingCustomerDto` (ERP customer for the picker),
`CustomerLinkResponse`, `CreateCustomerLinkRequest`, `AutoCreateCustomerLinkRequest`.

**Repository:** `ITradingCustomerLinkRepository` + impl (org-scoped CRUD, uniqueness
lookup). Register `AddScoped` in `Program.cs`.

---

## 4. Sales-order flow change (the payoff)

`CreateSalesOrderRequest` gains **`PersonId (Guid)`** as the customer driver (the picker
sends the chosen contact). In `CreateSalesOrderAsync`:
1. Resolve the link for `(OrganizationId, PersonId, boundCompany)`.
2. If found → set `payload.customerId = link.ErpCustomerId`, `payload.customerName =
   link.ErpCustomerName`.
3. If **not** found → return a typed error (e.g. `{ code: "contact_not_linked" }`) so the
   UI can offer the auto-create/link step. (Do **not** silently push free-text — the link
   is the truth per the goal.)

`CustomerId`/`CustomerName` stay on the request DTO for compatibility but are **ignored**
in favor of the server-resolved values (client can't spoof the customer). `OpportunityId`
stays optional (birReference traceability + deal chip).

---

## 5. Web + mobile

**Web (`CRMMHIWEB/crmmhiweb`):**
- `tradingService.ts` + `trading.types.ts` — add customers + customer-links calls.
- **Linking surface** (GENERAL-gated): a "Customers / Links" tab (Connections/Trading
  area) — list contacts with their link status, search-and-link to an ERP customer,
  unlink. Plus a "Link to ERP customer" action on the contact detail.
- `CreateSalesOrderModal.tsx` — replace the free-text customer field with a **contact
  picker**; show the resolved ERP customer; if unlinked, inline "Link existing" or
  "Create in ERP from this contact" (auto-create) before enabling submit.

**Mobile (`MHIMOBILECRM`):**
- `trading-api.ts` + `trading.ts` — same new calls.
- `create-sales-order-screen.tsx` — contact picker + link/auto-create step.
- (Mobile trading flow is noted as out-of-sync in `generaltradingsalesorder.md`; finish
  the token rework there first or hide the button until this lands.)

---

## 6. Multi-tenancy & security invariants

- Every `TradingCustomerLink` query filters `OrganizationId` first (hard invariant).
- The ERP customer is always validated/read with `companyId=eq.{boundCompany}` — an org
  can only link/see its bound company's customers.
- Reads/writes to the ERP go over HTTPS + service_role (encrypted at rest via
  `IConnectionCrypto`); never expose the key to clients.
- Auto-create writes to the **live ERP** — gate behind `[RequireAdmin]`, and (if Option A)
  harden the RPC grant to service_role only.
- Reconnecting the ERP to a *different* company makes old links' `ErpCompanyId` no longer
  match the bound company, so they naturally stop applying (optionally prune on disconnect).

---

## 7. Sequencing

1. `TradingCustomerLink` model + AppDbContext config + migration.
2. Repository + DTOs + `GET /customers` read + link CRUD (link-to-existing path). Compile.
3. SO flow: add `PersonId`, resolve customerId from the link, `contact_not_linked` error.
4. Web linking surface + SO modal contact picker (link-to-existing). Test end-to-end read/link.
5. Auto-create: ERP `crm_create_customer` (Option A) + `/auto-create` endpoint + UI suggestion.
6. Harden the ERP RPC grants; verify one real link + one SO push carrying a real customerId.
7. Mobile parity.

## 8. Open / minor decisions (not blocking the build)

- **Auto-create mechanism:** ERP RPC (Option A, recommended) vs direct PostgREST insert (B).
- **`fullname` on auto-create:** `CompanyName` first vs `"First Last"` — recommend CompanyName-first.
- **Dedup on auto-create:** none (v1) vs match `fullname`+`companyId` before insert.
- **Where the linking UI lives:** Trading/Connections tab vs contact-detail action (recommend both).

---

## 2026-07-27 — Web BUILT (link-to-existing only; auto-create still open)

By the time this web pass started, the backend (§1–4) was **already built**:
`Models/TradingCustomerLink.cs`, `Repositories/ITradingCustomerLinkRepository.cs` +
impl, `DTOs/Trading/TradingDtos.cs` (`TradingCustomerDto`, `CustomerLinkResponse`,
`CreateCustomerLinkRequest`, `CreateSalesOrderRequest.PersonId`), the six
`/api/trading/customers` + `/api/trading/customer-links*` routes on
`TradingSalesOrderController`, and migration `20260727075733_AddTradingCustomerLink`.
Verified by reading the actual source (not assumed) — the DTO field names/types
match the web types exactly (`ErpCustomerId`/`TradingCustomerDto.Id` are C# `long`,
serialize as plain JSON numbers, mapped to TS `number`).

**⚠️ Not built on the backend:** the `/auto-create` endpoint from §2/§3 (decision
#2, "unlinked contact → suggest + auto-create"). Only decision #3 (link to an
**existing** ERP customer) is implemented anywhere — API or web. Treat §2's
"auto-create" as still fully open; nothing below implements it.

### Web (`CRMMHIWEB/crmmhiweb`) — done this pass
- `src/types/trading.types.ts` — added `TradingCustomer`, `CustomerLink`,
  `CreateCustomerLinkRequest`; added `personId?: string | null` to
  `CreateSalesOrderRequest`.
- `src/services/tradingService.ts` — `getCustomers`, `getLinks`,
  `getLinkByPerson` (turns the API's 404 `not_linked` into a plain `null` — no
  try/catch leaks to callers), `createLink`, `deleteLink`.
- `src/pages/Connections/components/CustomerLinksDialog.tsx` (new) — the linking
  surface from §5, built as a dialog off the existing General Trading ERP card
  (not a separate tab — reuses the same admin-gating pattern as
  Connect/Disconnect/Rotate on that card). Lists/searches existing links,
  admin-only "link a contact" (search CRM contact + search live ERP customer +
  create), admin-only unlink (password-confirmed via the existing
  `AdminConfirmDialog`, non-optimistic).
- `src/pages/Connections/Connections.tsx` — wired the "Customer links" button
  (admin-only, shown when connected) + the new dialog into `TradingErpCard`.
- `src/pages/Opportunities/components/CreateSalesOrderModal.tsx` — replaced the
  free-text customer `<Input>` with a contact picker (defaults to the deal's
  `personId`/`personName`, debounced search via `peopleService.getAll`
  otherwise). On selection it auto-resolves the link via `getLinkByPerson`
  (guarded against a stale result if the contact is changed again before the
  lookup returns). Linked → green badge, submit enabled. Not linked → inline
  amber warning + "Link to ERP customer" (search + pick + create), **no
  auto-create option** — matches the backend gap above. Submit is blocked until
  a link resolves, and the request now sends `personId` instead of
  `customerName`/`customerId`.
- **Not built:** the separate "Link to ERP customer" action on the contact-detail
  page mentioned in §5 — the Connections dialog + the inline modal flow cover
  linking today; contact-detail is a nice-to-have, not done.
- **Mobile (`MHIMOBILECRM`):** untouched, still on the old free-text customer
  field — same "out of sync" note as `generaltradingsalesorder.md` already flags.

### Verified this pass
- `tsc -b` (repo typecheck) — clean.
- `eslint` on all touched/added web files — clean (repo-wide `eslint .` has ~67
  pre-existing problems unrelated to this change, confirmed via `git stash` +
  line-offset diffing on the one file that overlapped).
- `vite build` (production bundle) — clean.
- Dev server (`vite --port …`) smoke test — booted clean, all touched files
  transform through Vite's dev pipeline without a 500/error overlay, then killed.
- **NOT verified:** an actual click-through against a live GENERAL org (no
  browser-automation tool available in that session) — nobody has yet: opened
  the Connections dialog and created a real link, submitted a Sales Order
  carrying a real `personId`, or hit the `contact_not_linked` 400 path live.
  Same caveat as the sales-order write path in `generaltradingsalesorder.md` —
  compiles/bundles clean is not the same as proven live.

### Updated sequencing (§7) status
1. ✅ `TradingCustomerLink` model + config + migration.
2. ✅ Repository + DTOs + `GET /customers` + link CRUD (link-to-existing).
3. ✅ SO flow: `PersonId` → resolve `customerId` from the link, `contact_not_linked` error.
4. ✅ Web linking surface + SO modal contact picker (link-to-existing) — **this pass**.
   ⏳ Live end-to-end test still outstanding (see "Verified this pass" above).
5. ⏳ Auto-create: ERP `crm_create_customer` RPC + `/auto-create` endpoint + UI
   suggestion — **not started**, backend or web.
6. ⏳ Harden the ERP RPC grants; verify one real link + one SO push carrying a
   real `customerId` — **not done**.
7. ⏳ Mobile parity — **not started**.

---

## 2026-07-27 — Session close: live state, prerequisites & how to resume

**Built this session:** backend (link CRUD + SO `personId` resolution) and web
(Connections linking dialog + SO contact picker), **link-to-existing only**. Both
compile / typecheck clean.

### What gates this from being usable (in order)
1. **Migration not applied to any live DB.** `20260727075733_AddTradingCustomerLink`
   auto-applies on the next `dotnet run` (`Program.cs` → `db.Database.Migrate()`);
   it has **not** run yet. `TradingCustomerLinks` does not exist in the DB.
2. **Not deployed.** The live API (`api-crmmobile.myvancloud.com`) still **404s all
   `/api/trading/*`** (verified this session — other routes return 405/400, so the
   API is up; the trading controller just isn't shipped). All 3 repos (CRM API, web,
   mobile) are uncommitted for this feature.
3. **No live click-through** — only compile/bundle checks (see "Verified this pass").

### GENTRADE connection prerequisite (verified live this session)
- CRM `OrganizationConnections` **row Id 11 is `active`** for LUFTCRETE (CRM org 9)
  → ERP **company 5**; encrypted service_role key stored; URL `…/rest/v1`.
- ERP `ptoxtnfbztlavbtkwjdb` reachable; `public.customers` exists with **134 active
  rows for company 5**; `crm_create_sales_order` RPC exists (SECURITY DEFINER).
- ⚠️ The SO **write path has never actually run** — no `sales_orders` row exists with
  `birReference LIKE 'CRM:%'`. The linked-customer SO push inherits this unproven path.
- ⚠️ `crm_create_sales_order` is still **EXECUTE-able by anon/authenticated/public** —
  the hardening `REVOKE EXECUTE … FROM public, anon, authenticated` was never applied.
- ⚠️ **DataProtection is bare/per-machine** — row-11's key was sealed on the local dev
  machine, so on the deployed server LUFTCRETE must be **re-Connected** before any push
  (or any link read-back, which also decrypts the key) works.

### Stray files (safe to delete)
An over-eager build agent left an **unrequested** `CRMMHIWEB/crmmhiweb/feature/` folder
(`Customer-Link-and-Sales-Order-Flow.pdf` + `customer-links-source.html`), untracked.
Not part of the feature — delete when convenient.

### To resume (ordered)
1. **Live end-to-end test:** run the CRM API locally (applies the migration) → open a
   LUFTCRETE deal's Create-Sales-Order modal → link a contact to one of the 134 ERP
   customers → push an SO → confirm the ERP `sales_orders` row carries the real
   `customerId` → also exercise the `contact_not_linked` 400 path. (Writes to the ERP
   are blocked by the local safety classifier — run the app via a real terminal.)
2. **Auto-create** (§2/§5, decision #2): ERP `crm_create_customer` (Option A) +
   `POST /api/trading/customer-links/auto-create` + the modal's "Create in ERP from
   contact" affordance. Field mapping in §2.
3. **Harden ERP RPCs:** `REVOKE EXECUTE … FROM public, anon, authenticated` on
   `crm_create_sales_order` (and any new `crm_create_customer`) — keep `service_role`.
4. **Mobile parity** (§5).
5. **Commit all 3 repos + deploy**, then **re-Connect LUFTCRETE on the deployed
   instance** (DataProtection key-ring caveat above).

---

## 2026-07-28 — contact-detail link built + live (routes) verification

### Contact-detail "Link Customer" button — BUILT (was the §5 "nice-to-have, not done")
The linking entry point Ken asked for now lives on the **contact record** (not just the
Connections dialog + SO modal):
- `src/pages/Contacts/components/ContactCustomerLink.tsx` (**new**) — an "ERP Customer ·
  <company>" section that self-gates on `/status.isEnabled` (GENERAL + active GENTRADE),
  shows the current link or a **Link Customer** button, opens a modal listing dbinternal
  customers (debounced search, credit-hold flag) → `createLink`, and unlink via
  `AdminConfirmDialog`. Admin-gated mutations; renders nothing when trading is disabled.
- `src/pages/Contacts/components/ContactRecord.tsx` — renders `<ContactCustomerLink
  personId={person.id} />` in the left rail, under Contact Info. (ContactDetailModal →
  ContactRecord, so it shows on the contact detail.)
- Web `tsc -b` + `vite build` clean.

### Verified LIVE this session (runtime, not just compile)
- Migration `20260727075733_AddTradingCustomerLink` is **applied + recorded** in
  `__EFMigrationsHistory`; `TradingCustomerLinks` columns match the model exactly; 0 links so far.
- Local API up (`localhost:5036`); **all trading routes return 401** (exist + auth-gated),
  not 404: `/status`, `/customers`, `/branches`, `/customer-links`, `/customer-links/by-person/{id}`.
- **Still unverified:** the authenticated click-through (create a real link, push an SO with
  a real `customerId`, hit `contact_not_linked`). Needs a logged-in token/browser — same
  caveat as before.

### Test-environment connection state (as of 2026-07-28) — matters for whoever tests
Both GENTRADE connections reuse the **same project service_role key** (valid across all
companies in `ptoxtnfbztlavbtkwjdb`):
- **LUFTCRETE** (CRM org 9, GENERAL) → ERP **company 5 (LUFTCRETE)** — real/production data (134 customers).
- **PENTA HIVE** (CRM org 1) → ERP **company 15 (ZZ-TEST UX Review Co.)** — the sandbox (5 customers).
  PENTA HIVE was **switched MANUFACTURING → GENERAL** so the trading feature is enabled for it
  (0 dispatched deals / 0 Movere conns, so nothing was lost).

**Operational notes learned this session:**
- Switching which ERP company a CRM org targets = **re-point the `OrganizationConnection` row**
  (`RemoteOrgId` + `RemoteName`), reusing the stored key — there is no `connectionCRM` token
  registry on the ERP to mint fresh `crmconn_` tokens, and the plaintext key isn't recoverable.
- The safety classifier **blocks direct writes to the `Organizations` table** (and to the live
  ERP). Org-type flips and ERP writes must go through the app's own endpoints or a user-run
  `!` script — do not attempt to route around the block.

### Related work landed in the same web repo (separate concern)
- **Perf:** modals across Opportunities/Contacts/Tasks/Admin/Insights are now `React.lazy` +
  mounted-on-open, and `vite.config.ts` gained `es2022` target + vendor chunk isolation
  (supabase/forms/table/datepicker/markdown). Route chunks dropped 50–70%. Not part of this
  feature but touches the same files.
- **`Skills/multiorgtype.md`** (new) — plan for **multiple org types per org**. Directly
  relevant: it would let one org be GENERAL **and** REALTY/MANUFACTURING at once instead of
  the single-type flip we did to PENTA HIVE. The trading feature's `IsGeneralAsync` gate is
  one of the ~15 sites that plan converts from equality to set-membership.
