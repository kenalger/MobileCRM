# General Trading inventory connection — DESIGN / PLAN (not built)

**Date started:** 2026-06-30
**Status:** 🟡 PLANNING ONLY. Nothing implemented. This doc captures the goal, the
reusable patterns it should ride on, the architectural fork, and the open
questions that must be answered before any code is written.

### ✅ Locked decisions (Ken, 2026-06-30)
1. **Connection type → Option A: direct Supabase REST read.** Store URL + key
   (encrypted), verify, fetch. No code changes on the trading project.
2. **Connect = pick a COMPANY (updated 2026-06-30).** The trading project
   (`ptoxtnfbztlavbtkwjdb`) holds **multiple companies**. The connect flow:
   connect to the project → admin **selects which company** → the CRM pulls
   **only that company's `inventory_items`** and lists them for the GENERAL org.
   So one CRM GENERAL org ↔ one trading-project company. (Refines the earlier
   "one specific org" decision: still one org, but the company is *chosen at
   setup* from the project's company list, not hardcoded.)
3. **Sync model → snapshot + "Sync now" + poller.** Cache into CRM tables;
   manual sync plus an optional 15-min background poller (mirror
   `MetaSyncBackgroundService`). Snapshot-replace, idempotent. Pull is filtered
   by the selected company id.
4. **Display → new "Trading Inventory" screen**, GENERAL-gated. Do not overload
   the REALTY/PDMS inventory screen.
5. **Deal item picker → item id only, NO branch (updated 2026-06-30).** For
   GENERAL deals the item line is picked from the synced inventory and stores
   **only the inventory item id** as the tracking tag. Branch is dropped.

### ⛔ Still blocking implementation
- **The trading project's API key** (anon is enough — RLS is off) **or its
  schema.** Without it I cannot read `inventory_items` / `accounting_branches`
  (the Supabase MCP here is bound to the CRM's own DB), and cannot finalize the
  quantity model (Open Question 4) or the snapshot table columns.

> Filename note: requested as `Generaltradingconncetion.md`; created as
> `generaltradingconnection.md` to match the lowercase Skills/ convention
> (`connectiontoacs.md`, `crossplatform.md`). Rename if you want the exact string.

---

## The goal (in Ken's words, 2026-06-30)

> "Create a connection that fetches data on **this project** specifically the
> inventory and stores it on the **inventory display**, and this is **only
> available on the GENERAL organization type** in the CRM. Just fetch the data
> of this table after verifying the connection: **`inventory_items`** … also
> **`accounting_branches`** because it has the quantity — it ledgers the quantity
> of that item through that."

**Source project:** `https://ptoxtnfbztlavbtkwjdb.supabase.co` (a separate
Supabase project — the "General Trading" system).

**Tables named:**
- `inventory_items` — the catalog of items (~168 rows, RLS *Disabled*).
- `accounting_branches` — quantity ledger per item (per Ken). **⚠️ only ~2 rows**
  reported — that reads more like a *branches/locations* table than a per-item
  quantity ledger. The real item×quantity relationship needs the actual schema
  to confirm (see Open Question 3).

---

## What already exists in the CRM that this should reuse

### 1. The PDMS inventory snapshot (the closest template) — `Services/Inventory/`
The CRM **already has an inventory module**, built for REALTY orgs against PDMS:
- `Models/InventoryProject.cs`, `Models/InventoryUnit.cs` — local snapshot rows,
  scoped by `OrganizationId` **and** `OrganizationConnectionId` (so revoking a
  connection drops its whole snapshot in one shot).
- `Controllers/InventoryController.cs` — `GET /api/inventory/status`,
  `/projects`, `/projects/{id}/units`, `POST /api/inventory/pull`.
- `Services/Inventory/InventoryService.cs` — gates the feature on
  `OrganizationType == REALTY` + an active PDMS connection; `/status` is the
  authoritative enable signal; read endpoints **degrade silently to empty
  lists** when disabled; `PullFromRemoteAsync` calls the remote `dump-inventory`,
  `ApplySnapshotAsync` **replaces the snapshot wholesale** (idempotent).

The General Trading feature is the **GENERAL-org analog** of this REALTY module:
same shape (status + list + sync), different source and different row schema
(items + quantities, not projects + units).

### 2. The org-type gate — `DTOs/Organizations/OrganizationTypeConstants.cs`
`OrganizationTypes.General = "GENERAL"`. Gate exactly like `InventoryService`
gates on `Realty`, but on `General`. (REALTY unlocks PDMS inventory;
MANUFACTURING unlocks Convert-to-Dispatch; GENERAL would unlock this.)

### 3. The cross-project connection bridge — `Services/Connections/`
`OrganizationConnection`, `ConnectionService`, `RemoteConnectionClient`,
`ConnectionCrypto` (DataProtection encrypt + SHA-256 hash), `ConnectionEvent`
audit log, `[ConnectionKeyAuth]`. This is the **verification-code pairing +
connection-key** transport used for PDMS and Movere. See `crossplatform.md`
(binding rules) and `connectiontoacs.md` (most recent worked example).

---

## ⚠️ The architectural fork — two very different "connections"

This is the **#1 decision** and everything else depends on it.

### Option A — Direct Supabase REST read (simplest; likely what's intended)
The General Trading project's tables have **RLS Disabled**, so its REST API
(PostgREST) is directly readable with the project's API key. The CRM would:
1. Store, per connection, the project **URL + an API key** (encrypted at rest via
   the existing `IConnectionCrypto`).
2. **Verify** the connection once: a test `GET {url}/rest/v1/inventory_items?select=id&limit=1`
   with the key → 200 = valid.
3. On a **sync** (manual button + optional poller), fetch `inventory_items` +
   the quantity data over HTTPS and **snapshot into new CRM tables** (mirroring
   the InventoryProject/InventoryUnit pattern), scoped by org.
4. Display read-only.

- **Pros:** The General Trading project needs **zero code changes** — just hand
  the CRM a key. Fast. Read-only by nature.
- **Cons:** The CRM holds the other project's key; trust is one-directional; not
  revocable from the other side; bypasses the pairing bridge. Acceptable because
  it's read-only and the tables are already public-to-key.

### Option B — Full pairing bridge (like PDMS / Movere)
Build `confirm`/`revoke`/`rotate`/`dump-inventory` endpoints (Edge Functions or
an API) **on the General Trading side** so it pairs with the CRM via
verification code + connection keys, then the CRM `pull`s inventory exactly like
the PDMS path.

- **Pros:** Consistent with existing architecture; secure key exchange;
  revocable + rotatable from both sides; matches `crossplatform.md`.
- **Cons:** Heavy — requires building the whole accept/confirm/dump bridge on the
  General Trading project. Overkill if all we need is a read-only inventory
  mirror and we already can read the tables with a key.

**Recommendation:** **Option A.** Ken described "fetch the data of this table
after verifying the connection," pointed at raw RLS-disabled tables, and wants a
read-only display. Option B's heavy bridge buys little for a one-way read-only
mirror. (If the General Trading project later needs to *push* to the CRM or be
revocable from its own side, revisit B.)

---

## Proposed shape (assuming Option A) — for discussion, NOT final

**New CRM tables (snapshot cache):**
- `TradingInventoryItem` — `OrganizationId`, `OrganizationConnectionId` (or a new
  lightweight `TradingConnectionId`), `RemoteItemId`, `Sku`/`Code`, `Name`,
  `Unit`, `Price`, … (columns TBD from real schema), `SyncedAtUtc`.
- `TradingInventoryStock` — per-branch quantity ledger: `RemoteItemId`,
  `BranchId`/`BranchName`, `Quantity`, `SyncedAtUtc`. (Shape depends entirely on
  how `accounting_branches` actually ledgers quantity — Open Question 3.)

**Connection storage:** either a new `RemoteSystems.GeneralTrading = "GENTRADE"`
row on the existing `OrganizationConnection` (reusing the encrypted key slot for
the Supabase key), **or** a small dedicated `TradingConnection` table
(`OrganizationId`, `SupabaseUrl`, `ApiKeyCiphertext`, `LastSyncedAtUtc`). Lean to
reusing `OrganizationConnection` for consistency + free revoke/audit.

**API (GET + POST only, house convention):**
- `GET  /api/trading-inventory/status` — `{ isEnabled, hasSnapshot, lastSyncedAtUtc, disabledReason }` (gate on GENERAL + active connection).
- `GET  /api/trading-inventory/items?page=&pageSize=&search=` — paged list with quantities.
- `POST /api/trading-inventory/connect` — admin: store URL + key, verify.
- `POST /api/trading-inventory/sync` — admin: fetch + replace snapshot (returns counts).
- `POST /api/trading-inventory/disconnect` — admin.

**Gating:** `OrganizationType == GENERAL`, same silent-empty-list degrade as
`InventoryService`. Admin writes `[RequireAdmin]`.

**Sync model:** manual **Sync now** + optional 15-min poller (mirror
`MetaSyncBackgroundService`). Snapshot-replace, idempotent. (Live pass-through
without caching is the alternative — Open Question 4.)

**Web + mobile:** a "Trading Inventory" screen gated on `organizationType === 'GENERAL'`.

---

## Deal item picker for GENERAL orgs (added 2026-06-30)

> Ken: "If the organization is GENERAL, when creating deals the item-add should
> **no longer be a free-text input** — the item comes **from the inventory
> items**, and we **save the item id and the branch id** so it has a tag
> identity for the next development to track."

**What changes.** Today a deal line item (`OpportunityItem`) is typed:
`ItemName` (free text) + `Quantity` + `Price`. For GENERAL orgs this becomes a
**picker** bound to the synced Trading Inventory: the user **selects an item
from the connected company's inventory list**, and the CRM stores the **remote
item id** on the line (no branch). This is the GENERAL analog of the REALTY
flow where deal items are picked from PDMS units, not typed.

**Why store the ids ("tag identity").** So a later phase can trace each deal
line back to the exact trading-inventory item/branch — e.g. deduct stock,
reconcile sales against the trading system, or report per-branch. v1 just
**records** the link; no stock deduction or enforcement is implied by this note.

**Likely schema touch.** Add **one** nullable column to `OpportunityItem`:
`InventoryItemId` (remote item id) — the tracking tag. **No branch id** (dropped
2026-06-30). Probably also a denormalized `Sku`/name so the deal still renders
if the mirror changes. Nullable so REALTY/MANUFACTURING and all existing rows
are unaffected — only GENERAL deals populate it. The picker replaces the
free-text field **only when** the org is GENERAL **and** a Trading Inventory
snapshot exists (see Open Question 8 for the no-connection fallback).

**Open questions specific to this** → see 8–12 below.

## OPEN QUESTIONS — must answer before building

1. **Connection type — Option A (direct REST read) or B (full pairing bridge)?**
   (Recommend A.)
2. **The key.** Do we have an API key for `ptoxtnfbztlavbtkwjdb`? **anon** key is
   enough (RLS is off) but is broad; a dedicated key is better. Where stored —
   encrypted per-org connection row (recommended). **I can't read the project's
   schema without it** (the Supabase MCP here is bound to the *CRM's* DB, not the
   trading project).
3. **Scope: one org or every GENERAL org?** Is this ONE company's inventory
   (one specific CRM org sees it) or should *any* GENERAL org be able to connect
   its own trading project? This decides whether the connection is a singleton or
   per-org-configurable.
4. **The quantity model — the real blocker.** `accounting_branches` has only ~2
   rows. Is quantity (a) a column on `inventory_items`, (b) a per-branch stock in
   a join table, or (c) literally ledgered in `accounting_branches`? **Need the
   actual columns of both tables.** Best: add the project / paste the schema.
5. **Sync vs live.** Snapshot-into-CRM and refresh (stale between syncs, fast
   reads) vs live pass-through on every view (always fresh, slower, depends on
   the trading project being up)? Inventory *quantities change*, which argues for
   either a frequent poller or live reads.
6. **Read-only?** Confirm the CRM never writes back to the trading project.
7. **Which display.** New "Trading Inventory" surface, or reuse/extend the
   existing (REALTY-gated, PDMS-shaped) Inventory screen? Data shapes differ, so
   likely a new surface.

### Deal-item-picker questions (8–10)
8. **No-connection fallback.** If a GENERAL org has no Trading Inventory snapshot
   (not connected / not synced yet), does the deal item field (a) fall back to
   free text, or (b) block deal creation until inventory is available?
9. **Quantity & price.** The user still types **quantity sold**, right? And does
   **price auto-fill from the inventory item** (locked, or editable)?
10. **Existing deals.** Confirm this only affects **new/edited GENERAL deals** —
    old free-text items stay as-is, no backfill.

### Connection / company-picker questions (13–15)
13. **Where does the company list come from?** Is `accounting_branches` (~2
    rows) actually the company/branch list the admin picks from, or is there a
    separate `companies`/`organizations` table in the trading project?
14. **How do `inventory_items` link to a company?** A `company_id` /
    `branch_id` FK column on `inventory_items`? Need the column name to filter
    the pull.
15. **The key.** Still need an API key for `ptoxtnfbztlavbtkwjdb` (anon is
    enough) **or** the schema, to confirm 13–14 and the item columns.

---

## Note surfaced while inspecting (not part of this feature)
The CRM's own Supabase DB has **RLS disabled on 30 tables** (incl. `Persons`,
`Opportunities`). This is **by design** per `CLAUDE.md` (tenant isolation lives
in the query layer, not RLS) and is safe **as long as the anon key is never
shipped to clients** — the API uses the service-role/direct Postgres connection.
Flagging per the Supabase advisory; no action proposed here.
