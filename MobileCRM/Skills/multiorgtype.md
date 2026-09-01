# Multiple Org Types per Organization — DESIGN / PLAN (not built)

**Date started:** 2026-07-28
**Status:** 🟡 PLANNING ONLY. Nothing implemented. This doc plans the migration from
**one** `OrganizationType` per org to a **set** of types per org, so a single
organization can unlock more than one feature module at once (e.g. GENERAL **and**
REALTY). Invoke as `/multiorgtype`.

**Related:**
- `DTOs/Organizations/OrganizationTypeConstants.cs` — the current single-axis constants.
- `Skills/connectiontoacs.md` §9 — the 2026-06-17 consolidation that folded the old
  `BusinessType` into a single `OrganizationType`. This plan re-opens that axis into a set.
- `Skills/generaltradingsalesorder.md`, `Skills/contactcustomerlink.md` — GENERAL-gated features.

---

## The goal (Ken, 2026-07-28)

> "Redo the flow — plan out how to execute **multiple org types for each
> organization**."

Today an org is exactly one of `GENERAL | REALTY | MANUFACTURING`, and that single
value gates every feature module. The goal is to let an org hold **several** types
simultaneously, so the feature modules become independent toggles an org can mix
(a builder-supplier could be REALTY **and** GENERAL; a factory that also sells
retail could be MANUFACTURING **and** GENERAL, etc.).

---

## Current state (verified 2026-07-28)

**One value, one axis.** `Models/Organization.cs` → `string? OrganizationType`
(nullable, `MaxLength(20)`, configured in `AppDbContext.cs`). Values live in
`OrganizationTypes` (`General/Realty/Manufacturing`, `Normalize`/`IsValid`). It is
read **from the DB** on every gated request — it is **not** in the JWT (the token
carries only OrganizationId/Role/Email/Name). Set via `POST /api/organizations/type`
(`OrganizationService.SetOrganizationTypeAsync`, elevated-role only, no "already-set"
lock). Setup gate: `GET /api/organizations/setup-status` → `IsSetupComplete =
!string.IsNullOrWhiteSpace(OrganizationType)` drives a blocking "pick your type"
popup in web/mobile.

**Everything that gates on it today (the impact surface):**
| Where | How it reads the single type | Module it unlocks |
|---|---|---|
| `Filters/RequireRealtyOrgAttribute.cs` | `Normalize(org.OrganizationType) != Realty → 403` | PDMS reservations/inventory |
| `Filters/RequireManufacturingOrgAttribute.cs` | `!= Manufacturing → 403` | Movere Convert-to-Dispatch |
| `Services/Trading/TradingErpService.cs` `IsGeneralAsync` | `== General` | GENTRADE sales orders + contact↔customer links |
| `Services/Inventory/InventoryService.cs` | gates on `Realty` | PDMS inventory reads |
| `Controllers/ReservationsController.cs` / reservation service | `[RequireRealtyOrg]` | reservations |
| `Services/OpportunityService.cs` `EnforceItemRules(orgType, …)` | `Realty → exactly 1 item; else ≥1` | per-deal item rule |
| `Controllers/OpportunitiesController.cs` `convert-to-dispatch` | `[RequireManufacturingOrg]` | dispatch push |
| DTOs: `OrganizationResponse`, `UserOrganizationResponse`, `OrganizationSetupStatusResponse`, `CreateOrganizationRequest`, `SetOrganizationTypeRequest` | carry/accept the single string | — |
| **Web** (`crmmhiweb`) | `organizationType === 'GENERAL' | 'REALTY' | 'MANUFACTURING'` — sidebar, Connections cards, deal forms, `CreateSalesOrderModal`, `ContactCustomerLink`, reservation + convert-to-dispatch buttons | — |
| **Mobile** (`MHIMOBILECRM`) | same equality checks in the deal-detail / reservation / SO screens | — |

**The key consequence:** feature gates are **equality** checks (`== REALTY`). Multi-type
means they must become **membership** checks (`types.Contains(REALTY)`).

---

## The core change

`OrganizationType : string?`  →  a **set** of types per org. Two viable shapes:

### Option A (recommended) — array column `OrganizationTypes text[]` on `Organizations`
- Npgsql maps `List<string>` ↔ `text[]` natively. One column, no join, no new entity/repo.
- Gating in a filter/service that already loads the org becomes `org.OrganizationTypes.Contains(Realty)`; in raw SQL, `'REALTY' = ANY("OrganizationTypes")`.
- **Pros:** fewest touch points; gating stays a property check; trivial to read/serialize.
- **Cons:** no per-type metadata; array membership is slightly less "EF-idiomatic".

### Option B — normalized join table `OrganizationModules` (OrganizationId, Type)
- New entity + `AddScoped` repo; unique index `(OrganizationId, Type)`.
- Gating via `EXISTS`/`.Any()`. Extensible (per-type settings, activated-at, who enabled it).
- **Pros:** clean relational model, auditable, future per-module config.
- **Cons:** more moving parts (entity, repo, joins/includes on every gate).

**Recommendation: Option A** for v1 — it keeps the ~15 gate sites a one-line change
(equality → `.Contains`) and needs no new repository. Revisit B if per-module
settings/audit become a requirement.

**Keep back-compat:** retain the existing `OrganizationType` (singular) as a
**derived "primary" type** synced from the set (e.g. first element, or an explicit
`PrimaryType`) so un-migrated clients keep working during rollout. Surface **both**
on `OrganizationResponse`: add `organizationTypes: string[]`, keep `organizationType`
= primary. Deprecate the singular once web + mobile read the array.

**JWT: no change.** Type is read from the DB, not the token — so multi-type takes
effect immediately with **no re-login / token re-issue**. (Call this out; it's a
meaningful simplification vs. Role/OrgId which *are* in the token.)

---

## ⚠️ The hard part — item rules for a multi-type org

`EnforceItemRules` today keys on the single type: **REALTY → exactly 1 item; else ≥1.**
If an org is **REALTY + GENERAL**, a deal is ambiguous — a property (1 item) or a
general multi-item deal? The org-global rule breaks. Resolution options:

- **(A) Per-deal type context (correct, more work).** Add an optional
  `DealType`/`ModuleContext` to `Opportunity` (nullable; one of the org's types).
  Item rules + which push buttons show (reservation / dispatch / sales-order) key off
  the **deal's** type, not the org's. New deals in a multi-type org pick a kind;
  single-type orgs default it silently. Cleanest and unambiguous.
- **(B) Most-permissive wins (simplest interim).** If the org has **any** non-REALTY
  type, allow ≥1 items (drop the single-item constraint). Loses REALTY's
  "exactly one unit" guarantee for mixed orgs.
- **(C) REALTY-strict only when REALTY is the sole type.** Mixed orgs → ≥1.

**Recommendation:** ship **(C)** with v1 (minimal), plan **(A)** as the follow-up once
per-deal module context is worth the schema+UI. **This is the #1 open decision.**

---

## Backend work (Option A)

1. **`Models/Organization.cs`** — add `List<string> OrganizationTypes { get; set; } = new();`
   Keep `OrganizationType` (now the derived primary).
2. **`Data/AppDbContext.cs`** — map the array column; optional GIN index if we ever
   filter by it in SQL (gating usually happens in-memory after loading the org).
3. **Migration** `AddOrganizationTypesArray` — add `text[]` column; **backfill**
   `OrganizationTypes = ARRAY[OrganizationType]` for every row where the singular is set.
   Auto-applies at startup via `db.Database.Migrate()`.
4. **`OrganizationTypes` constants** — add set helpers: `Contains(list, type)`,
   `NormalizeMany(IEnumerable<string>)`, `IsValidSet`.
5. **Filters** — `RequireRealtyOrgAttribute` / `RequireManufacturingOrgAttribute`:
   change equality → membership (`org.OrganizationTypes.Contains(Realty)`), keep the
   same 403 codes. Add a shared `RequireOrgTypeAttribute(type)` to dedupe.
6. **Services** — `TradingErpService.IsGeneralAsync`, `InventoryService` REALTY gate,
   reservation service, `OpportunityService.EnforceItemRules` (per the item-rule
   decision above), `ConvertToDispatchAsync` gate → all membership checks.
7. **Endpoints** — evolve `POST /api/organizations/type`:
   - `POST /api/organizations/types` `{ organizationTypes: string[] }` — set the whole set (elevated-role), **or**
   - `POST /api/organizations/types/add` + `/remove` `{ type }` — toggle one at a time (nicer UX, better audit).
   Keep the old singular endpoint as an alias that sets a one-element set (back-compat).
8. **DTOs** — `OrganizationResponse` (+`organizationTypes`), `UserOrganizationResponse`,
   `OrganizationSetupStatusResponse` (`IsSetupComplete = types.Count > 0`),
   `SetOrganizationTypesRequest`.
9. **`OrganizationService`** — `SetOrganizationTypesAsync` (normalize + validate the set,
   dedupe, keep `OrganizationType` primary in sync); update setup-status.

## Frontend work

- **Web (`crmmhiweb`)** — audit every `organizationType === '…'` (sidebar, Connections
  cards, deal forms, `CreateSalesOrderModal`, `ContactCustomerLink`, reservation +
  convert-to-dispatch buttons) → change to `organizationTypes.includes('…')`. Setup
  popup becomes a **multi-select**. Add types to the org store + `OrganizationResponse` type.
- **Mobile (`MHIMOBILECRM`)** — same equality→membership audit on the deal-detail /
  reservation / SO screens; multi-select in the org-type setup.
- If item-rule Option A is chosen: add the per-deal "kind" picker to the deal forms
  (web + mobile) for multi-type orgs.

---

## Migration / rollout (safe, incremental)

1. Add the array column + backfill (additive; old singular still authoritative). Deploy API.
2. Flip filters/services to read the array (falls back to `[OrganizationType]` when the
   array is empty — belt-and-suspenders during rollout).
3. Ship the multi-select setup + `organizationTypes` on the response.
4. Point web + mobile gates at the array.
5. Decide + implement the item-rule model (C now, A later).
6. Deprecate the singular `OrganizationType` once no client reads it.

---

## Open questions (resolve before building)

1. **Item rules for mixed orgs — (A) per-deal type, (B) most-permissive, or (C) REALTY-strict-only-if-sole?** (Recommend C→A.)
2. **Data model — array column (A) or join table (B)?** (Recommend A.)
3. **Set-whole-set vs add/remove endpoints?** (Recommend add/remove for audit + UX.)
4. **Any disallowed combinations?** (Assume all combos allowed; confirm.)
5. **Keep the singular `OrganizationType` field forever (as primary) or hard-cut once clients migrate?**
6. **Does any reporting/analytics group by the single type?** (If so, migrate those to "has type".)
7. **Setup UX:** is at least one type still required (blocking popup), or can an org have none?
