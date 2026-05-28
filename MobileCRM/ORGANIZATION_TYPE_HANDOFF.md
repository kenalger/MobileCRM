# Organization Type Handoff

**Date started:** 2026-05-28
**Last updated:** 2026-05-28
**Status:** Shipped across API + Web + Mobile. Migration runs automatically at API startup. Organizations panel now displays OrganizationType + BusinessType chips.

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
