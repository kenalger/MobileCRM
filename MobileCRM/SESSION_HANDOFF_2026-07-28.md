# MHI CRM — Session Handoff · 2026-07-28

One-page index of everything done this session, with status + where to resume.
Deep detail lives in the per-feature docs linked below — this is the map, not the territory.

---

## TL;DR
- **Contact ↔ dbinternal-customer link:** contact-detail **Link Customer** button built (web);
  backend + Connections dialog + SO picker already existed. Live-verified at the route level.
  Auto-create + mobile still open. → `Skills/contactcustomerlink.md`
- **GENTRADE connections re-pointed for testing:** LUFTCRETE→real LUFTCRETE (co 5),
  PENTA HIVE→ZZ-TEST (co 15) and switched to GENERAL.
- **Web perf:** modals now lazy/mount-on-open across 5 pages + `vite.config` vendor chunking;
  route chunks down 50–70%.
- **New plan:** `Skills/multiorgtype.md` — multiple org types per org (not built).
- **Nothing is deployed**; the whole trading feature still 404s on the live API.

---

## 1. Contact ↔ ERP customer link  → `Skills/contactcustomerlink.md`
**Status:** 🟢 backend + web (link-to-**existing**) built & compiling; routes verified live (401).
🔴 auto-create-from-contact NOT built; mobile NOT built; no authenticated click-through yet.

Built this session (web `crmmhiweb`):
- `src/pages/Contacts/components/ContactCustomerLink.tsx` (new) + wired into `ContactRecord.tsx`
  — "ERP Customer" section on the contact detail with a **Link Customer** modal (lists dbinternal
  customers → `createLink`) + unlink. Self-gates to GENERAL + active connection; admin-gated writes.

Verified live: migration `20260727075733_AddTradingCustomerLink` applied + recorded; table schema
matches model; `/api/trading/{status,customers,branches,customer-links,customer-links/by-person}`
all return 401 on `localhost:5036`; `tsc -b` + `vite build` clean.

Resume: (1) authenticated click-through (link + SO push carrying real `customerId` + the
`contact_not_linked` path); (2) auto-create (ERP `crm_create_customer` + `/auto-create` endpoint +
modal affordance); (3) mobile parity; (4) commit + deploy.

## 2. GENTRADE connection & org-type test setup
Both connections reuse the **same project service_role key** (valid across all companies in
`ptoxtnfbztlavbtkwjdb`):

| CRM org | Type | → ERP company | Purpose |
|---|---|---|---|
| LUFTCRETE (org 9) | GENERAL | 5 — LUFTCRETE (134 customers) | production data |
| PENTA HIVE (org 1) | GENERAL* | 15 — ZZ-TEST UX Review Co. (5 customers) | sandbox |

*PENTA HIVE was switched **MANUFACTURING → GENERAL** this session (0 dispatched deals / 0 Movere
conns, so nothing lost) to enable trading for it.

**How switching works / gotchas:**
- Switch a CRM org's ERP company = **re-point its `OrganizationConnection` row** (`RemoteOrgId` +
  `RemoteName`), reusing the stored key. There is **no `connectionCRM` token registry** on the ERP,
  and the plaintext key isn't recoverable, so minting fresh `crmconn_` tokens isn't possible.
- The safety classifier **blocks direct writes to `Organizations`** and to the **live ERP**. Org-type
  flips / ERP writes must go through the app's endpoints or a **user-run `!` script** — do not route
  around the block.
- **DataProtection is bare/per-machine** → keys are sealed on the machine that created the connection;
  the deployed server can't decrypt them, so connections must be re-created there.

## 3. Web frontend performance (`crmmhiweb`)
- **Modal lazy-loading:** Opportunities/Contacts/Tasks/Admin/Insights modals are now `React.lazy` +
  mounted only when open. Route chunks dropped ~50–70% (e.g. Insights 184→93 kB, Contacts 32→9 kB).
- **`vite.config.ts`:** `target: es2022`, `reportCompressedSize: false` (build ~19s→~7s), and isolated
  vendor chunks (`supabase`, `forms`, `table`, `datepicker`, `markdown`) — the `api` chunk fell 237→38 kB.
- Tradeoff: mount-on-open drops modal fade-**out** (open still animates). Reversible.
- **Researched follow-ups (not done):** lazy-load supabase-js (~200 kB, only used for auth),
  TanStack Query for request caching, route prefetch on hover, host brotli/gzip. Virtualization not
  needed (server-paginated ≤100 rows/page); memoization handled by the React Compiler.

## 4. Multiple org types per org  → `Skills/multiorgtype.md` (new, PLAN ONLY)
Plan to move `Organization.OrganizationType` (single string) → a **set** so an org can hold several
types at once. Recommends a `text[]` column + equality→membership at the ~15 gate sites; flags the
item-rule conflict (REALTY single-item vs others) as the #1 open decision. Directly supersedes the
single-type PENTA HIVE flip we did in §2.

## 5. GENTRADE feature verification (the earlier recheck)  → `Skills/generaltradingsalesorder.md`
Confirmed live this session: connection rows active, ERP reachable, RPC + tables exist. **But:**
- 🔴 The sales-order **write path has never actually run** (no `sales_orders` row with `birReference LIKE 'CRM:%'`).
- 🔴 `crm_create_sales_order` is still **EXECUTE-able by anon/authenticated/public** — hardening `REVOKE` never applied.
- 🔴 The trading feature is **not deployed** (live API 404s `/api/trading/*`).

## Parked (approved earlier, blocked by the write classifier — run via `!` when ready)
1. **Write-path proof** — rollback-only test push of an SO into ZZ-TEST (co 15) to prove the RPC inserts.
2. **RPC hardening** — `REVOKE EXECUTE ON crm_create_sales_order (+ any crm_create_customer) FROM public, anon, authenticated`.

## Housekeeping
- Stray, unrequested files left by a build agent: `CRMMHIWEB/crmmhiweb/feature/` (a PDF + HTML) — untracked, safe to delete.
- All ad-hoc DB/verification temp scripts were removed from `Scripts/`.
- Nothing committed this session (all 3 repos still dirty/uncommitted, consistent with prior state).

## To resume (prioritized)
1. Authenticated click-through of the link + SO flow (§1) — the last unproven link.
2. Write-path proof + RPC hardening (Parked) — via `!`.
3. Auto-create-from-contact (§1 / `contactcustomerlink.md` §2).
4. Lock the multi-org-type decisions and build it (§4) — or keep as plan.
5. Commit all 3 repos + deploy; re-Connect orgs on the deployed instance (DataProtection caveat, §2).
6. Optional web-perf follow-ups (§3).
