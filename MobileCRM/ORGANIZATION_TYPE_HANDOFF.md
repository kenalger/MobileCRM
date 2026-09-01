# Organization Type Handoff

**Date started:** 2026-05-28
**Last updated:** 2026-06-17 (BusinessType consolidated into OrganizationType — see top section)
**Status:** Shipped across API + Web + Mobile. Migration runs automatically at API startup.

> ## ⚠️ 2026-06-17 — `BusinessType` REMOVED; consolidated into `OrganizationType`
>
> There is now **one** org classification axis: **`OrganizationType` = `GENERAL` | `REALTY` | `MANUFACTURING`** (nullable until set). The old separate **`BusinessType` (`Realty`/`Trading`) column was dropped entirely.** Everything below this banner that talks about two axes / `BusinessType` is **historical** — read the "Consolidation" section immediately below for the current design. The two earlier 2026-06-17 notes (Manufacturing-on-BusinessType, change-BusinessType-in-Settings) were **superseded** by this consolidation the same day.

> **2026-06-02 cross-ref:** `BusinessType` (Realty/Trading) still gates the single-item-vs-many rule inside `OpportunityService.EnforceBusinessTypeRules`. The new deal `POST /reassign` route and the modal data-leak fixes do **not** touch the type-gating path — they're owner / attribution concerns. See `MEMBER_PERFORMANCE_HANDOFF.md`.

> **2026-06-17 — `Manufacturing` added to the `BusinessType` axis (API only).** *(SUPERSEDED — see consolidation banner above. BusinessType no longer exists.)*

---

## 2026-06-17 — Consolidation: one axis (`OrganizationType`), `BusinessType` removed

**Why:** the CRM had two overlapping type fields — `OrganizationType` (`GENERAL`/`REALTY`, feature-module gating, locked) and `BusinessType` (`Realty`/`Trading`, per-opportunity item rule). They both had a "Realty" value and were picked separately at org creation — redundant and confusing. An audit (API + web + mobile) confirmed `BusinessType` only ever drove the **single-vs-multi-item opportunity** behavior, which `OrganizationType === REALTY` can express directly. So we folded them into one axis.

**Final model:** `Organization.OrganizationType` ∈ { `GENERAL`, `REALTY`, `MANUFACTURING` } (nullable until the admin sets it). `BusinessType` is gone.
- **GENERAL** → standard CRM; opportunities can have multiple items.
- **REALTY** → property-focused; opportunities have exactly one item; unlocks PDMS reservations/inventory.
- **MANUFACTURING** → opportunities can have multiple items; unlocks the Convert-to-Dispatch push to Movere.

**API (`MobileCRM`):**
- `DTOs/Organizations/OrganizationTypeConstants.cs` — added `Manufacturing = "MANUFACTURING"` to `OrganizationTypes` (+ IsValid/Normalize).
- `OpportunityService.EnforceBusinessTypeRules` → renamed **`EnforceItemRules`**, now derives from `OrganizationType`: `REALTY` → exactly 1 item; `GENERAL`/`MANUFACTURING`/unset → ≥1. Call sites pass `organization.OrganizationType`.
- `Filters/RequireManufacturingOrgAttribute.cs` — now gates on `OrganizationType == MANUFACTURING` (sibling of `RequireRealtyOrg`). Convert-to-Dispatch endpoint unchanged otherwise.
- `OrganizationService.SetOrganizationTypeAsync` — **unlocked**: admins (Admin/CoAdmin/Supervisor) can now *change* the type, not just set it once. Validates GENERAL/REALTY/MANUFACTURING.
- **Removed:** `Organization.BusinessType` property + EF config; `DTOs/Organizations/BusinessTypeConstants.cs`; `DTOs/Organizations/SetBusinessTypeRequest.cs`; `SetBusinessTypeAsync` (service + interface); `POST /api/organizations/business-type` endpoint; `businessType` from `OrganizationResponse`/`UserOrganizationResponse`/`CreateOrganizationRequest`.
- **Migration `20260617025655_RemoveOrgBusinessType`** — drops the column. **Up** first backfills `OrganizationType='REALTY'` where it was null AND `BusinessType='Realty'` (preserves single-item behavior for legacy realty orgs). **Down** re-adds the column and derives it back from `OrganizationType`. Auto-applies at startup.
- Build clean.

**Settings "change type" feature** (admin-only, both clients) now edits **`OrganizationType`** via `POST /api/organizations/type` (which is now changeable). The Convert-to-Dispatch button gates on `organizationType === 'MANUFACTURING'`.

**Web (`CRMMHIWEB/crmmhiweb`)** — `tsc -b` clean (EXIT 0):
- `OrganizationType` union → adds `MANUFACTURING`; `BusinessType` type + `SetBusinessTypeRequest` + all `businessType` fields removed (types, service, store `createOrganization` signature).
- Create forms (`CreateOrg`, `AddOrganization`, `Organizations`) — businessType picker removed; org-type picker offers all three; removed the "Trading/Realty mode" chip.
- Opportunity forms (`OpportunityForm`, `NewOpportunityModal`, `EditOpportunityModal`) — `isRealty` now `organizationType === 'REALTY'`.
- `Settings.tsx` `OrganizationProfileCard` — edits `organizationType` via `setOrganizationType`; options GENERAL/REALTY/MANUFACTURING.
- `OrganizationTypePicker` + `OrganizationTypeBadge` — added MANUFACTURING.

**Mobile (`MHIMOBILECRM`)** — no new tsc errors (4 pre-existing unrelated errors remain):
- `models/organization.ts` + `organizations-api.ts` — same removals; `OrganizationType` adds MANUFACTURING; `setBusinessType` gone.
- `create-organization-form.tsx` — businessType picker removed; org-type picker (`organization-type-picker.tsx`, shared with the setup gate) offers MANUFACTURING.
- `opportunity-form.tsx` — `isRealty`/`isRealtyOrg` from `organizationType === 'REALTY'`.
- `switch-organization-section.tsx` — removed the "Realty/Trading mode" chip.
- `app/settings/workspace.tsx` — ORGANIZATION section edits `organizationType` via `setOrganizationType`.

**Gate note:** `POST /api/organizations/type` change is gated by `IsElevatedRole` (Admin/CoAdmin/Supervisor) in the service. Tighten to strictly `Admin` if desired.

### Follow-ups (same day, post-consolidation)

- **Web realty-nav stale-store fix.** Changing the org type in Settings (`OrganizationProfileCard`, `Settings.tsx`) refreshed only the auth store (`getMine`), not `useOrganizationStore.organization` — which is what `AppSidebar.tsx:64` reads for `isRealtyOrg`. Result: switching an org to REALTY didn't reveal the Reservations (realty) nav until a full reload. Fixed: `handleSave` now also `useOrganizationStore.setState({ organization: res.data })` so realty-gated UI (Reservations nav, inventory pickers) reacts immediately. (Mobile already called `fetchCurrent()`, so it was unaffected.) `tsc -b` clean.

- **⚠️ Operational: restart the API after deploying these changes.** Switching an org to `MANUFACTURING` (or changing a previously-set type at all) **400s against a stale API process** — the pre-consolidation build had the org type *locked once set* and only knew `GENERAL`/`REALTY`. The source is correct (unlocked `SetOrganizationTypeAsync`, `OrganizationTypes.Normalize` accepts `MANUFACTURING`); a running instance just needs a **restart** so it loads the new code and auto-applies the `RemoveOrgBusinessType` migration at startup. Symptom of a stale process: "Organization type has already been set and cannot be changed" or "must be either 'GENERAL' or 'REALTY'".

---

## (historical) 2026-06-17 — Manufacturing business type (API implemented; web/mobile pending) — SUPERSEDED

## 2026-06-17 — Manufacturing business type (API implemented; web/mobile pending)

Added `Manufacturing` as a valid `Organization.BusinessType`. **No DB migration needed** — the column is already free-text `varchar(20)` default `Trading`, and `"Manufacturing"` (13 chars) fits. Default is unchanged.

**Changed (CRM API):**
- **`DTOs/Organizations/BusinessTypeConstants.cs`** *(new)* — `BusinessTypes` class with `Realty` / `Trading` / `Manufacturing` constants + `Default` (= `Trading`), `IsValid`, `Normalize`. Mirrors `OrganizationTypeConstants.cs`, but values are **PascalCase** (matching the original `BusinessType` column convention), not uppercase. Centralises what were previously scattered magic strings.
- **`Services/OrganizationService.cs` (`CreateOrganizationAsync`)** — replaced the hardcoded `Realty ? "Realty" : "Trading"` ternary (which silently coerced every non-Realty value to Trading, swallowing `Manufacturing`) with `BusinessTypes.Normalize(request.BusinessType) ?? BusinessTypes.Default`. Manufacturing now persists correctly on create.
- **`Services/OpportunityService.cs` (`EnforceBusinessTypeRules`)** — added a `Manufacturing` branch (uses `BusinessTypes` constants now instead of literals). Item rule: **same as Trading** — multiple items allowed, at least one required. (Manufacturing deals carry product/line items.)
- **`Models/Organization.cs`** — updated the `BusinessType` XML doc to document all three values + point at `BusinessTypes`.

**Build:** `dotnet build` clean (0 errors).

**Axis reminder:** `BusinessType` (Realty/Trading/Manufacturing) = per-opportunity item rule + the deal-flow axis the manufacturing-only "Convert to Dispatch" feature gates on. `OrganizationType` (GENERAL/REALTY) = top-level module gating. Still orthogonal — this change does not touch `OrganizationType`.

**Not done yet (out of scope of this API change):**
- Web (`CRMMHIWEB/crmmhiweb`) + mobile (`MHIMOBILECRM`) business-type pickers / chips don't offer or render `Manufacturing` yet (the "Trading mode / Realty mode" chip needs a `Manufacturing` case).
- The `[RequireManufacturingOrg]` filter + the `POST /api/opportunities/{id}/convert-to-dispatch` push to Movere are **not** built — that's the next phase, planned in `Skills/connectiontoacs.md`.

---

## (historical) 2026-06-17 — Change BusinessType from Settings (admin-only) — SUPERSEDED

> Superseded by the Consolidation section above the same day: this "change BusinessType" feature became "change **OrganizationType**" when the two axes merged. The endpoint is now `POST /api/organizations/type`, not `/business-type`.

Admins can now change an organization's `BusinessType` (Realty / Trading / Manufacturing) from the Settings → Workspace area. Unlike `OrganizationType` (locked once set), **`BusinessType` is freely changeable** — it only affects the per-opportunity item rule going forward and the manufacturing-only Convert-to-Dispatch feature; it does not rewrite existing deals.

**API:**
- `POST /api/organizations/business-type` on `OrganizationsController`, gated `[Authorize][RequireOrganization][RequireAdmin]` (Admin/CoAdmin/Supervisor — the codebase's standard admin tier). Body `{ businessType: "Realty"|"Trading"|"Manufacturing" }`. Returns the updated `OrganizationResponse`.
- `IOrganizationService.SetBusinessTypeAsync` + impl in `OrganizationService` — defense-in-depth role check (`IsElevatedRole`), `BusinessTypes.Normalize` validation, no lock. New `DTOs/Organizations/SetBusinessTypeRequest.cs`.
- Build clean.

**Web (`CRMMHIWEB/crmmhiweb`):**
- `BusinessType` union gained `'Manufacturing'`; new `SetBusinessTypeRequest`; `organizationService.setBusinessType`.
- `Settings → Workspace` (already admin-gated) gained an **Organization Profile** card (`OrganizationProfileCard` in `Settings.tsx`): displays Name / Organization Type / Members, plus a Business Type `Select` + Save. On save it refreshes the org switcher cache (`getMine` → auth store) so the value is consistent app-wide. `tsc -b` clean.

**Mobile (`MHIMOBILECRM`):**
- `BusinessType` union gained `'Manufacturing'`; new `SetBusinessTypeRequest`; `organizationsApi.setBusinessType`.
- `app/settings/workspace.tsx` (admin-only) gained an **ORGANIZATION** section (Name + Business Type rows) and a business-type picker modal; on select it calls the API then `fetchCurrent()` to refresh the store. `tsc` clean for this file (the 8 remaining repo errors — `settings.tsx`, `side-menu.tsx`, `person-form.tsx`, `reservation-detail-screen.tsx` — are pre-existing and unrelated).

**Gate note:** the endpoint uses `[RequireAdmin]` = Admin/CoAdmin/Supervisor (the documented admin tier). If "only Admin" should mean strictly the single `Admin` role, tighten the service check + filter.

---

## TL;DR

Organizations now carry a top-level `OrganizationType` (`GENERAL` or `REALTY`) used to gate future module/feature surfaces. The value is:

- **Required at creation time** — every new org enters the system with an intentional value.
- **Nullable for legacy production orgs** — existing rows are not auto-assigned. A blocking modal forces an Admin / CoAdmin / Supervisor through type selection the next time they sign in.
- **Locked once set** — the API rejects attempts to overwrite a non-null type. A future "change type" flow can relax this; doing it silently would let an admin flip module gating on a live org.

The change keeps the existing `Organization.BusinessType` column (`Realty`/`Trading`) untouched. `BusinessType` controls per-opportunity item count; `OrganizationType` is the new feature-gating axis that downstream module work hangs off.

---

## Allowed values

```text
GENERAL  → standard CRM / dispatch organization
REALTY   → property / deal-focused organization
```

Persisted uppercase. The API accepts case-insensitive input on the wire and normalises via `OrganizationTypes.Normalize`.

---

## Backend

- `Models/Organization.cs` — added `string? OrganizationType` (nullable, MaxLength 20).
- `Data/AppDbContext.cs` — Fluent config: `HasMaxLength(20)`, no default value (intentional null on legacy rows).
- `Migrations/20260528021046_AddOrganizationType.cs` — adds `OrganizationType` column to `Organizations`. Picked up automatically by `db.Database.Migrate()` in `Program.cs` on startup.
- `DTOs/Organizations/OrganizationTypeConstants.cs` — `OrganizationTypes.General`, `OrganizationTypes.Realty`, `IsValid`, `Normalize`. Centralised so the service / controllers / any future module-gating code share the same constants.
- `DTOs/Organizations/CreateOrganizationRequest.cs` — `OrganizationType` is `[Required]`. Service rejects missing / invalid values with `InvalidOperationException` → 400.
- `DTOs/Organizations/OrganizationResponse.cs` — exposes `OrganizationType` (nullable) on every org read path (`/current`, `/mine`, `/onboarding`).
- `DTOs/Organizations/SetOrganizationTypeRequest.cs` — new payload for `POST /api/organizations/type`.
- `DTOs/Organizations/OrganizationSetupStatusResponse.cs` — lightweight payload for `GET /api/organizations/setup-status`. Returns `isSetupComplete`, current `organizationType`, the caller's `role`, and `canSetOrganizationType` (true for Admin / CoAdmin / Supervisor).
- `Services/OrganizationService.cs`
  - `CreateOrganizationAsync` — validates + persists the new field.
  - `GetCurrentOrganizationAsync` / `GetOnboardingStatusAsync` — surface the value.
  - `GetSetupStatusAsync(userId, orgId)` — read for the gate.
  - `SetOrganizationTypeAsync(userId, orgId, request)` — admin-gated write. Idempotent on the same value, rejects flips with `InvalidOperationException`.
- `Controllers/OrganizationsController.cs` — added `GET /api/organizations/setup-status` and `POST /api/organizations/type`, both under `[Authorize]` + `[RequireOrganization]`. The set endpoint enforces elevated role server-side; never trust the frontend.

### Endpoints (only GET / POST per project convention)

| Method | Path                                | Roles                | Notes                                                  |
|--------|-------------------------------------|----------------------|--------------------------------------------------------|
| GET    | `/api/organizations/setup-status`   | any org member       | Returns `{ isSetupComplete, organizationType, role, canSetOrganizationType }` |
| POST   | `/api/organizations/type`           | Admin / CoAdmin / Supervisor | Body `{ organizationType: 'GENERAL'\|'REALTY' }`. Returns full `OrganizationResponse` |
| POST   | `/api/organizations` *(updated)*    | any authed user      | Now requires `organizationType` in the body            |
| GET    | `/api/organizations/mine` *(updated)* | any authed user    | `UserOrganizationResponse` now also carries `organizationType` + `businessType`, so the panel can render type chips without an extra round trip per org |

---

## Frontend — Web (`CRMMHIWEB/crmmhiweb`)

- `src/types/organization.types.ts` — added `OrganizationType`, `OrganizationSetupStatusResponse`, `SetOrganizationTypeRequest`; `CreateOrganizationRequest` now requires `organizationType`; `OrganizationResponse` exposes `organizationType` (nullable).
- `src/services/organizationService.ts` — added `getSetupStatus`, `setOrganizationType`.
- `src/components/organization/OrganizationTypePicker.tsx` — selectable-card picker shared by the create-org form and the setup modal. Uses the existing shadcn theme tokens.
- `src/components/organization/OrganizationSetupGate.tsx` — blocking modal built on Radix Dialog primitives (no close button, `onInteractOutside` / `onEscapeKeyDown` / `onPointerDownOutside` all preventDefault). Renders the picker for elevated roles and a "waiting for your administrator" message for everyone else.
- `src/store/useOrganizationSetupStore.ts` — zustand store: `fetchStatus`, `submitType`, `reset`. Soft-fails on a load error so the gate stays hidden until a successful check (avoids a brief modal flash on flaky networks).
- `src/store/resetOrgStores.ts` — added the new store so it clears on org switch.
- `src/layouts/AppLayout/AppLayout.tsx` — mounts `<OrganizationSetupGate />` next to the existing Toaster. Only renders inside the protected app shell.
- `src/pages/CreateOrg/CreateOrg.tsx`, `src/pages/AddOrganization/AddOrganization.tsx`, `src/pages/Organizations/Organizations.tsx` — added the picker to every create-org surface, updated the zod schemas, and pass `organizationType` to the service call.
- `src/components/organization/OrganizationTypeBadge.tsx` — read-only chip used to display the org type. The Organizations page surfaces it on the active hero card (alongside a "Trading mode" / "Realty mode" chip for `BusinessType`) and on every switch card so users can scan org identity at a glance. The chip falls back to an amber "Not set" pill on legacy orgs whose admin hasn't completed the setup popup yet.

`tsc -b --noEmit` is clean after these changes.

---

## Frontend — Mobile (`MHIMOBILECRM`)

- `src/models/organization.ts` — same shape as web (`OrganizationType`, `OrganizationSetupStatusResponse`, `SetOrganizationTypeRequest`, updated `CreateOrganizationRequest` / `OrganizationResponse`).
- `src/services/organizations-api.ts` — added `getSetupStatus`, `setOrganizationType`.
- `src/stores/use-organization-setup-store.ts` — zustand store mirroring the web one.
- `src/stores/reset-org-stores.ts` — added the new store to the reset list.
- `src/features/onboarding/components/organization-type-picker.tsx` — shared selectable-card picker.
- `src/features/onboarding/components/create-organization-form.tsx` — wraps the picker into the existing create-org flow; the submit button is disabled until a type is selected.
- `src/features/onboarding/components/organization-setup-gate.tsx` — full-screen `<Modal>` with backdrop, non-dismissable (`onRequestClose` no-ops to block Android back).
- `app/_layout.tsx` — mounts `<OrganizationSetupGate />` next to the existing `<TermsGate />`.
- `src/components/settings/switch-organization-section.tsx` — Settings → Organizations rows now show the type. The active row gets a richer chip cluster (type icon + label + "Trading mode" / "Realty mode" pill); non-active rows get a compact inline type pill. Legacy "type not set" rows render in amber as a soft prompt for the admin to complete setup.

The three pre-existing TypeScript errors in `app/(tabs)/settings.tsx`, `src/components/layout/side-menu.tsx`, and `src/features/people/components/person-form.tsx` are unrelated to this work and were already present on `main`.

---

## How the flow lands at runtime

1. User signs in → existing auth flow.
2. Mobile root layout (`app/_layout.tsx`) / web `AppLayout` mounts `OrganizationSetupGate` once the user has an `organizationId`.
3. Gate calls `GET /api/organizations/setup-status`.
4. If `isSetupComplete === true`, the gate renders nothing.
5. If `false` and `canSetOrganizationType === true`, an Admin / CoAdmin / Supervisor sees the picker, submits, and the gate dismisses itself (modal disappears, normal app shell remains).
6. If `false` and `canSetOrganizationType === false`, a regular user sees the "waiting for your administrator" message; the modal stays put. They can't do anything until the admin completes setup. The check re-runs on next sign-in / app reload.

---

## Architectural notes

- **Module gating, not yet wired.** Downstream features that need to behave differently per org type can read `organization.organizationType` from any of the existing org-read endpoints. Do **not** branch business logic on the value yet — the plan is to wait until at least one concrete realty feature lands before deciding on the gating mechanism (feature flag vs. server-side capability list vs. client-side switch).
- **Why a separate column from `BusinessType`?** They're orthogonal: `BusinessType` is a per-opportunity item-count knob; `OrganizationType` is the top-level module/feature axis. Conflating them would have forced every new feature gate through the existing item-count code path.
- **Why locked once set?** Flipping the value on a live org could silently swap which modules a team sees mid-session. A future "change organization type" flow with a confirmation modal + audit log entry is the right shape if/when this is needed.
- **Why a setup gate instead of forcing a 403?** A 403 from the modules endpoint would push regular users into a dead-end error state. The gate keeps the failure mode controllable and routes the action to the right role on the right surface.

---

## Open items / next steps

- [ ] Decide how downstream modules consume `organizationType` (capability list vs. raw enum branching). No production code branches on it yet.
- [ ] Optional: add an analytics event on `POST /api/organizations/type` so we can see how many legacy orgs go through the gate after rollout.
- [ ] Optional: a "change organization type" admin action (requires a richer permission story; do not ship without product sign-off).
- [ ] **Manufacturing business type (2026-06-17):** surface `Manufacturing` in the web + mobile business-type pickers and the "Trading mode / Realty mode" chips. API accepts it now; the clients don't offer it yet.
- [x] **Manufacturing → dispatch (CRM API, 2026-06-17):** built `[RequireManufacturingOrg]` filter + `POST /api/opportunities/{id}/convert-to-dispatch?force=` (Won-only, contact-required, idempotent) + `OpportunityService.ConvertToDispatchAsync` + `RemoteConnectionClient.SendDispatchAsync` (`MOVERE` routing) + `GetActiveMovereConnectionAsync` + `Opportunity.ConvertedToDispatchAtUtc`/`RemoteDispatchId` (migration `20260617021015_AddOpportunityDispatchTracking`). Build clean. Details in `Skills/connectiontoacs.md`.
- [ ] **Manufacturing → dispatch (remaining):** the Movere `/api/connections/receive-dispatch` route + dispatch table (Movere repo), and the web/mobile `[Convert to Dispatch]` button. Until those exist the push has no live receiver.
