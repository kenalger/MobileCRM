# Inventory Sync Handoff (PDMS ⇆ CRM realty deals)

**Date:** 2026-06-02
**Status:** Code complete on all four surfaces (CRM API, PDMS Edge Functions, CRM Web, CRM Mobile). End-to-end verified via the **pull** direction in dev. Push direction works but requires CRM to be publicly reachable from Supabase's cloud (production-only — see Gotcha #1).

Builds on the [Cross-Project Connection Handoff](./CROSS_PROJECT_CONNECTION_HANDOFF.md). The connection bridge is the transport; this handoff covers the first concrete data flow built on top of it.

> **One-time bug found and fixed during build-out:** PDMS's `confirm-connection` Edge Function stored the wrong key as `inbound_key_hash`, breaking *any* CRM→PDMS server-to-server call (push direction never hit this because CRM was always the inbound side). See § "Key-hash bug in confirm-connection (FIXED)". Existing pairings created before 2026-06-02 need to be revoked + re-paired before pull works.

---

## TL;DR

Real-estate (REALTY) organizations on CRM can now select projects + units from their paired PDMS workspace when creating/editing deals, instead of typing them as free text:

- **Project Name** is a combo (typeahead dropdown + free-text fallback) listing PDMS projects.
- **Items** become a unit dropdown once a project is picked. Horizontal projects show lots; vertical projects show units. **Mixed never.**
- Picking a unit auto-fills line-item price + quantity, and the deal **Amount** auto-sums to Σ(qty × price) across all picked rows.
- If the user types a custom Project Name, the form reverts to free-text Items as before.

Two sync directions are wired:

| Direction | When to use | Initiator | Auth | Function |
|---|---|---|---|---|
| **Push** | Production (CRM has a public URL) | PDMS | `X-Connection-Key` | `send-inventory` (manual button) + `schedulePushForOrg` (auto, on every PDMS inventory mutation) |
| **Pull** | Dev (CRM on a private network) and production fallback | CRM | `X-Connection-Key` | `dump-inventory` (manual button on CRM Connections) |

The CRM stores a per-connection snapshot in `InventoryProjects` / `InventoryUnits`. Both directions write the same shape into the same tables via the same `InventoryService.ApplySnapshotAsync` — so the UI and read endpoints don't care which sync direction populated the snapshot.

---

## Gate (when the feature actually shows up)

The deal form shows the pickers when **all three** are true:

1. `Organization.OrganizationType` == `REALTY` (the module flag — *not* `BusinessType`).
2. An `OrganizationConnection` row exists with `Status = active` and `RemoteSystem = PDMS`.
3. (Frontend display only) — the picker now surfaces *before* the first snapshot arrives. Empty-state copy guides the admin to push/pull.

**Why two different "REALTY" fields?** See [ORGANIZATION_TYPE_HANDOFF.md](./MobileCRM/ORGANIZATION_TYPE_HANDOFF.md). `BusinessType` (Realty/Trading) controls the per-deal item-count rule. `OrganizationType` (GENERAL/REALTY) is the new module-gating axis. A `BusinessType=Trading` org with `OrganizationType=REALTY` (PENTA HIVE in the original test) still gets the inventory feature — they just allow multiple line items per deal, each one a separately picked unit.

`InventoryService.GetStatusAsync` is the server-side gate. The frontend hits `GET /api/inventory/status` and reads `isEnabled` to decide whether to render the pickers.

---

## Data model (CRM side)

EF migration `20260602061354_AddInventorySnapshot`. Two tables, both scoped by `OrganizationConnectionId`:

### `InventoryProjects`
```text
Id                          uuid (PK)
OrganizationId              int       (denormalized so we can scope by org without joining via connection)
OrganizationConnectionId    int FK    (cascade-delete; revoke the connection → snapshot vanishes)
RemoteProjectId             varchar(64) — PDMS uuid as text
Name                        varchar(200)
ProjectType                 varchar(20)  — 'Horizontal' | 'Vertical'
IsActive                    bool
SyncedAtUtc                 timestamptz
```
Unique index `(OrganizationConnectionId, RemoteProjectId)` so re-applying a snapshot is idempotent per pairing.

### `InventoryUnits`
```text
Id                          uuid (PK)
OrganizationId              int
OrganizationConnectionId    int FK
InventoryProjectId          uuid FK (cascade)
RemoteUnitId                varchar(64)
UnitType                    varchar(20) — 'horizontal' | 'vertical' (denormalized, mirrors the parent project's type)
UnitNumber                  varchar(100) — lot_number for horizontal, unit_number for vertical
UnitTypeCodeName            varchar(50)  — display only (e.g. 'EXP-626')
UnitStatus                  varchar(20)  — 'Available' | 'Reserved' | 'Sold' | 'Held'
ListPrice                   numeric(18,2)
FloorAreaSqm                numeric(18,2)
LotAreaSqm                  numeric(18,2) nullable (only horizontal)
IsActive                    bool
SyncedAtUtc                 timestamptz
```
Unique index `(OrganizationConnectionId, RemoteUnitId)`.

### Snapshot apply semantics

`InventoryService.ApplySnapshotAsync` (the single write path) **deletes all existing rows for the connection and inserts fresh ones** in one transaction. PDMS is the source of truth — no diff, no merge, no soft-deletes. If a future push/pull arrives with an orphan unit (referencing a project not in the payload), it's dropped and a warning is logged (not thrown).

---

## CRM endpoints

All under `/api/inventory`, `[Authorize] + [RequireOrganization]`.

| Method | Path | Returns | Used by |
|--------|------|---------|---------|
| GET    | `/api/inventory/status` | `{ isEnabled, hasSnapshot, lastSyncedAtUtc, disabledReason }` | Deal form gates the picker on this. |
| GET    | `/api/inventory/projects?includeInactive=false` | `InventoryProjectResponse[]` | Project autocomplete dropdown. |
| GET    | `/api/inventory/projects/{projectId:guid}/units?includeInactive=false` | `InventoryUnitResponse[]` | Unit dropdown when a project is picked. |
| POST   | `/api/inventory/pull` | `{ ok, projects, units }` | The "Pull inventory" button on the Connections page. Calls PDMS `dump-inventory`, applies snapshot. |

Inbound push lives on the existing connection-bridge endpoint:

| Method | Path | Auth | Notes |
|--------|------|------|-------|
| POST   | `/api/connections/ingest` | `X-Connection-Key` | The controller now dispatches on `payload.kind`. `inventory.snapshot` → `InventoryService.ApplySnapshotAsync`. Unknown kinds still log + 200 (forward-compat). |

---

## PDMS Edge Functions

| Function | Direction | Auth | Description |
|----------|-----------|------|-------------|
| `send-inventory` | PDMS → CRM (push) | `X-Pdms-Auth` + `X-Pdms-Org` (Owner/Admin) | Builds the snapshot via `_shared/crm_push.buildSnapshot`, looks up the active CRM pairing, POSTs to `{remote}/ingest`. |
| `dump-inventory` | CRM → PDMS (pull) | `X-Connection-Key` | Same snapshot builder. Returns the snapshot inline in the response body. Marked `verify_jwt = false` in `supabase/config.toml`. |
| 8 mutation functions | Auto-trigger after write | (their existing admin auth) | `create-project`, `update-project`, `create-horizontal-unit`, `update-horizontal-unit`, `create-vertical-unit`, `update-vertical-unit`, `update-unit-type`. After a successful DB write, each calls `schedulePushForOrg(db, organizationId, env.pdmsConnectionSecret)` — fire-and-forget. |

Shared module: `supabase/functions/_shared/crm_push.ts`. Exports `buildSnapshot`, `pushForOrg`, `schedulePushForOrg`. The latter swallows errors after logging — we never want a failed snapshot push to roll back a successful inventory edit.

---

## Wire shape (snapshot payload)

The same shape goes both ways: push body, pull response body (wrapped under `{ ok, snapshot }`).

```jsonc
{
  "kind": "inventory.snapshot",
  "snapshotAtUtc": "2026-06-02T17:05:31.000Z",
  "projects": [
    {
      "remoteProjectId": "8c41…",
      "name": "La belleza",
      "projectType": "Horizontal",
      "isActive": true
    }
  ],
  "units": [
    {
      "remoteUnitId": "f218…",
      "remoteProjectId": "8c41…",
      "unitType": "horizontal",
      "unitNumber": "P01",
      "unitTypeCodeName": "EXP-626",
      "unitStatus": "Available",
      "listPrice": 4800000,
      "floorAreaSqm": 96,
      "lotAreaSqm": 120,
      "isActive": true
    }
  ]
}
```

DTOs: `MobileCRM/DTOs/Inventory/InventoryDtos.cs` (`InventorySnapshotPayload`, `InventorySnapshotProject`, `InventorySnapshotUnit`).

---

## Frontend

### CRM Web (`CRMMHIWEB/crmmhiweb`)

- `src/types/inventory.types.ts` — types.
- `src/services/inventoryService.ts` — `status`, `listProjects`, `listUnits`, `pull`.
- `src/store/useInventoryStore.ts` — zustand store, registered in `resetOrgStores`.
- `src/pages/Opportunities/components/DealInventoryPickers.tsx` — three primitives shared by every deal-form surface:
  - `useInventoryEnabled(isRealtyOrg)` — hook. Returns `{ enabled, hasSnapshot, lastSyncedAtUtc, projects }`. Lazy-fetches status + projects.
  - `ProjectNameField` — drop-in replacement for the Project Name `<Input>`. Combo with a chevron toggle, typeahead filter, and an empty-state hint that points admins at the PDMS Sync button.
  - `UnitSelect` — shadcn `<Select>` of units. Derives the currently-selected unit from the row's own form value (`field.value`) — see Gotcha #4.
- `src/pages/Opportunities/components/NewOpportunityModal.tsx` + `EditOpportunityModal.tsx` + `src/pages/Opportunities/OpportunityForm.tsx` — all three deal-creation surfaces wire the pickers and the Σ(qty × price) amount-watch.
- `src/pages/Connections/Connections.tsx` — adds a refresh-arrow icon button ("Pull inventory") on each active PDMS connection card. Toast on success/failure with the server's structured reason.

### CRM Mobile (`MHIMOBILECRM`)

- `src/models/inventory.ts`, `src/services/inventory-api.ts`, `src/stores/use-inventory-store.ts` (registered in `reset-org-stores`).
- `src/features/opportunities/components/opportunity-form.tsx` — Project Name becomes a tap-to-open combobox; Items rows each get their own tap-to-open unit picker when a project is selected. Amount auto-syncs via a `useEffect` watching the `items` array.
- `src/features/connections/components/connections-screen.tsx` — adds a `cloud-download` icon on each active PDMS connection card. Same wire-up as web.

### PDMS Angular (`PDMS/src/app`)

- `src/app/connections/connection.types.ts` — adds `SendInventoryResult`.
- `src/app/connections/connections.service.ts` — adds `sendInventory()`. The `post()` helper now console.errors structured failure bodies AND surfaces them to the caller (rather than discarding non-2xx as success-shaped JSON — see Gotcha #5).
- `src/app/pages/connections/connections.component.ts` — rotation-arrows icon on active rows. The handler `console.info`s on start, `console.error`s on structured failure with reason + hint mapping (e.g. `remote_failed`, `decrypt_failed`).
- Same component's "How it works" tutorial modal now includes an **"Inventory sync (CRM ⇆ PDMS realty)"** section: Automatic vs Manual cards, "What gets sent" reference, "On the CRM side" reference. The Day-to-day actions grid lists the new Sync icon.

---

## Behavior notes

### Amount auto-sum

When the deal form is in "inventory mode" (`selectedProject != null`):

- Picking a unit on row N sets `items[N].itemName` + `items[N].price` + `items[N].quantity = 1`.
- A `form.watch` subscription on `items.*` recomputes `amount = Σ(items[i].quantity × items[i].price)` and writes it back to the `amount` field. (The watch is scoped to changes whose `name` starts with `items` so the amount-write doesn't re-trigger itself.)
- Manually editing a row's quantity/price also re-runs the sum.
- Removing a row drops its contribution.
- Switching to free-text mode (typing a custom project name) detaches the sum — Amount stays at its last computed value and the user can edit it manually.

### Realty vs Trading interaction with inventory mode

| BusinessType | OrganizationType | Inventory picker shows? | Single-item rule applies? |
|---|---|---|---|
| Realty | REALTY | Yes | Yes (form hides Add item; one unit per deal) |
| Trading | REALTY | **Yes** (the PENTA HIVE case) | No (Add item allowed; each row gets its own unit picker) |
| Realty | GENERAL | No | Yes |
| Trading | GENERAL | No | No |

### Free-text fallback

Typing a custom project name in the combo (instead of picking one) clears any selected project + all rows' `itemName` and reverts the Items field to plain text inputs. This preserves the original Trading-mode behavior for non-real-estate deals on a REALTY-typed org. It's also the path admins use when the inventory hasn't synced yet.

### "Data may be stale" indicator

The Project dropdown shows a yellow header with `Synced {timestamp} · data may be stale` when the snapshot exists, OR a neutral header `No snapshot from PDMS yet. Type a custom name, or push from PDMS → Connections → Sync inventory.` when nothing has synced yet. There's also a cyan "Inventory mode" info banner above the Project field on every form to teach first-time reps.

---

## Deployment checklist

### CRM API

1. EF migration `20260602061354_AddInventorySnapshot` runs automatically via `db.Database.Migrate()` at startup. No manual step.
2. New endpoints under `/api/inventory/*` — no auth changes; existing JWT scheme covers them.
3. **Production**: `MOBILECRM_PUBLIC_URL` env var must point at a publicly-reachable hostname (`https://crm.example.com`) so PDMS push can reach CRM. Without this, only pull works.

### PDMS Edge Functions

Deployed to `fhovwwwsxsgeeabfsyxs` on 2026-06-02:

```powershell
cd C:\Users\Ken\Documents\MyvanHoldingsIncAPI\PDMS
supabase functions deploy `
  send-inventory dump-inventory `
  create-project update-project `
  create-horizontal-unit update-horizontal-unit `
  create-vertical-unit update-vertical-unit `
  update-unit-type `
  confirm-connection `
  --project-ref fhovwwwsxsgeeabfsyxs
# For dump-inventory specifically, --no-verify-jwt is needed (or rely on config.toml):
supabase functions deploy dump-inventory --no-verify-jwt --project-ref fhovwwwsxsgeeabfsyxs
```

`supabase/config.toml` was updated with a `[functions.dump-inventory] verify_jwt = false` block (server-to-server entry, X-Connection-Key auth).

**`PDMS_CONNECTION_SECRET`** is still required (same secret used by the existing connection bridge — not new).

### After deploy

For any existing pairing created **before 2026-06-02**: revoke + re-pair (because the confirm-connection key-hash bug poisoned the row). New pairings work out of the box.

---

## Key-hash bug in confirm-connection (FIXED 2026-06-02)

PDMS's `confirm-connection` Edge Function was storing `inbound_key_hash = SHA256(body.outboundKey)` — but `body.outboundKey` is `K_A` (the key the originator uses to call the acceptor, not the one the acceptor uses to call us). The correct value is `SHA256(keyForRemote)` = `SHA256(K_O)`.

Symptom: every CRM→PDMS server-to-server call failed with `401 invalid_connection_key`. The bug was invisible until the pull direction was wired — push direction goes the other way (PDMS calls CRM) and CRM's `AcceptAsync` was correct, so push hadn't tripped it.

**The same shape of bug existed in CRM's `ConnectionService.ConfirmAsync`** (`InboundKeyHash` and `OutboundKeyCiphertext` were swapped). Doesn't fire in current product mode (CRM is acceptor-only) but fixed for symmetry/future-proofing.

Fix shipped in this session:
- `PDMS/supabase/functions/confirm-connection/index.ts`: `inbound_key_hash` and `inbound_key_last_four` now use `keyForRemote` instead of `body.outboundKey`.
- `MobileCRM/Services/Connections/ConnectionService.cs::ConfirmAsync`: swapped the two assignments so `InboundKeyHash = SHA256(keyForRemote)` and `OutboundKeyCiphertext = Protect(request.OutboundKey)`.

**Existing pairings** created before the fix have permanently-wrong `inbound_key_hash` on the originator side. Recovery: revoke + re-pair.

---

## Gotchas / lessons

### 1. `localhost` URLs from Supabase's cloud

PDMS's push direction calls back into CRM at the URL stored in `remote_functions_url`. In dev, that's `https://localhost:7298/api/connections` because CRM's `MOBILECRM_PUBLIC_URL` defaults to localhost. **Supabase's cloud can never reach a localhost address on your laptop.** Push fails with `tcp connect error: Connection refused (os error 111)` — looks like a 502 to the browser.

Three options:
- **Pull instead of push** (the path this handoff built). Works in dev with zero infrastructure.
- **Tunnel** (cloudflared / ngrok / devtunnel) — set `MOBILECRM_PUBLIC_URL` to the tunnel URL, then UPDATE the PDMS row's `remote_functions_url` (or re-pair). See [CROSS_PROJECT_CONNECTION_HANDOFF.md § Local dev setup — Option B](./CROSS_PROJECT_CONNECTION_HANDOFF.md).
- **Production**: deploy CRM to a real hostname.

### 2. Push fails silently in the activity log

`schedulePushForOrg` is fire-and-forget on the Deno worker. Failures end up in `connection_events` as `inventory_sync_failed` with the remote error in the message. They don't block the inventory mutation that triggered them — by design.

### 3. Frontend gate flipped fields

Initial implementation gated the picker on `BusinessType == 'Realty'`. That's the per-deal item-count rule, not the module flag. Fixed to gate on `OrganizationType == 'REALTY'`. PENTA HIVE (Trading business / REALTY org) is the test case for this — multi-item deals where each item is a separately picked PDMS unit.

### 4. Web `UnitSelect` lifted state too high

First version of `UnitSelect` took `selectedUnitId` as a prop, and the parent only tracked `selectedUnit` for row 0 (hardcoded `null` for rows 1+). Shadcn `<Select>` is fully controlled by `value`, so rows 2+ stayed stuck on the placeholder even after picks updated the underlying form data — "I can't add multiple items."

Fix: `UnitSelect` now takes the row's `currentLabel` (string, read from `field.value`) and reverse-looks-up the matching unit by `unitDisplayLabel`. Each row is self-contained, no parent state needed.

### 5. PDMS Angular service swallowed failure bodies

`connections.service.ts::post()` originally returned the parsed JSON regardless of HTTP status. Edge Functions returning `{ ok: false, reason: 'remote_failed', ... }` slipped past the component's `isAuthError(res)` check (which looks for `error: '...'`), and the success-path alert ran with `undefined project(s)`.

Fixed: the helper now `console.error`s structured failure bodies; the component handles `{ ok: false }` explicitly with reason→hint mapping (`remote_failed`, `decrypt_failed`, `no_active_crm_connection`, etc.).

### 6. Auto-mode classifier blocks tunnel setup

`supabase functions deploy ...` and binary downloads (cloudflared, localtunnel) get flagged as production-affecting / exposure-creating. To run them, either approve interactively or add Bash permission rules. The classifier rightly does NOT auto-allow exposing a local service to the public internet.

### 7. Existing-pairing migration

Pairings made before 2026-06-02 carry the buggy `inbound_key_hash` on the originator side and **cannot** be repaired in-place without knowing the plaintext `K_O` (which only the acceptor has, encrypted). Documented option: build a one-shot CRM diagnostic endpoint that returns `SHA256(decrypted_outbound)` so the user can UPDATE PDMS's row directly. Easier path: revoke + re-pair. Both result in the same end state.

---

## Open follow-ups

- [ ] **Auto-pull in CRM admin shell.** Today an admin clicks "Pull inventory" manually. Could background-sync every N minutes if the connection has any project rows already (`hasSnapshot=true`). Low priority — manual pull is fine while volume is low.
- [ ] **Bidirectional sync indicator.** The "Synced {timestamp}" banner doesn't distinguish push-received vs pull-received. Both run through `ApplySnapshotAsync`. Could add a `last_sync_direction` column if it matters for diagnostics.
- [ ] **Reverse-link to PDMS unit on the saved deal.** Currently `Opportunity.Item` stores the display label `"P01 · EXP-626"`. The unit's `RemoteUnitId` (PDMS uuid) is lost on submit. If we ever want CRM to show "this deal sold lot X" with a deep link back to PDMS, we'd need a new `OpportunityItem.RemoteUnitId` column.
- [ ] **PDMS Inventory page indicator.** Today the only place that surfaces sync status on PDMS is the Connections page. Adding a "CRM sync: synced 3m ago" chip to the Inventory Projects header would close the loop for the typical PDMS admin who lives there day-to-day. Estimated ~30 lines.
- [ ] **Unit-status filter in the dropdown.** Picker currently shows every active unit including `Sold` / `Reserved`. Some teams want to hide non-`Available` from the dropdown. Easy add as a checkbox in the picker header.
- [ ] **Edit modal: detect existing deals using inventory.** On Edit, the picker only kicks in when the user re-picks a project. If the deal was created with a unit, we could try to match `Opportunity.Item` against the snapshot's display labels to auto-select the project + unit. Skipped because matching by display string is fragile; would need to also persist `RemoteProjectId/RemoteUnitId` on the saved deal first (see above).
