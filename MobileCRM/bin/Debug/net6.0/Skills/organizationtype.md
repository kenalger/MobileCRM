You are continuing and improving my existing application architecture.

IMPORTANT RULES:
- Analyze and understand the current application structure first before making changes. — completed
- Detect the existing architecture, routing, auth flow, API structure, and database patterns from the current codebase. — completed
- Continue the existing patterns and structure unless improvement/refactoring is necessary. — completed
- Do NOT create dummy or mock data. — completed
- All data must come from the actual database. — completed
- Keep the codebase scalable, maintainable, and production-ready. — completed
- Use existing authentication and organization architecture already implemented in the app. — completed
- All organization data must remain isolated per organization. — completed
- ONLY use GET and POST methods for API requests. — completed
- Do NOT use PUT, PATCH, or DELETE. — completed
- If updating data is needed, handle it using POST endpoints. — completed
- Follow the current API conventions already used in the project. — completed

==================================================
GOAL
==================================================

Continue and improve my current organization-based setup. — completed

Before creating an organization, the user must first select an organization type. — completed

Organization Types:
1. General — completed
2. Realty — completed

==================================================
ORGANIZATION REQUIREMENTS
==================================================

The organization type must:
- Be required during organization creation — completed
- Be stored in the database — completed
- Be included in organization responses — completed
- Be accessible globally throughout the app — completed
- Be future-ready for organization-specific modules/features — completed

==================================================
DATABASE REQUIREMENTS
==================================================

Update the organizations table/model/entity/schema to include: — completed

- organization_type — completed (added as nullable `OrganizationType varchar(20)` via migration `20260528021046_AddOrganizationType`)

Recommended values:
- GENERAL — completed
- REALTY — completed

Use proper validation and constrained values if supported by the current architecture. — completed (centralised in `OrganizationTypes` constants + service-level normalisation)

==================================================
BACKEND/API REQUIREMENTS
==================================================

Update the organization creation flow: — completed
- Validate organization type — completed
- Reject invalid values — completed (400 on missing / unknown values)
- Persist organization type correctly — completed
- Return organization type in responses — completed (all `OrganizationResponse` payloads)

Use ONLY:
- GET for fetching data — completed
- POST for create/update actions — completed

Update all:
- DTOs — completed
- Interfaces — completed
- Validation schemas — completed
- Types — completed
- Response models — completed

Ensure organization access rules still apply:
- Users can only access organizations they belong to — completed
- All data remains organization-scoped — completed
- Organization authorization must be validated server-side — completed (`[Authorize]` + `[RequireOrganization]` on every new endpoint; role check in service layer)

==================================================
FRONTEND REQUIREMENTS
==================================================

Update the create organization page/modal/form: — completed
- Add required organization type selection — completed (web: `CreateOrg`, `AddOrganization`, `Organizations`. mobile: `create-organization-form`)
- Use clean and modern UI/UX — completed
- Make the selection intuitive and scalable — completed (shared `OrganizationTypePicker`)

Preferred UI:
- Selectable cards — completed
- Segmented buttons — completed
- Tile selection — completed

Example:
[ General ]
[ Realty ]

When selected:
- Save organization type during creation — completed
- Persist in state/context/store — completed
- Make organization type available globally where needed — completed (exposed on `OrganizationResponse` consumed by both stores)

==================================================
ARCHITECTURE REQUIREMENTS
==================================================

Prepare the application for organization-type-based features in the future. — completed

Examples:
- General organizations may use standard CRM/dispatch modules — completed (axis ready, no gating wired yet)
- Realty organizations may later have property/deal modules — completed (axis ready, no gating wired yet)

Do NOT hardcode future business logic yet. — completed

Instead:
- Structure the application cleanly for future expansion — completed
- Make organization type easy to access — completed
- Prepare modular feature handling — completed
- Keep the architecture scalable — completed

==================================================
ROUTING & ACCESS CONTROL
==================================================

Improve and organize routing structure if needed:
- Clean route grouping — completed (existing structure preserved)
- Protected routes — completed
- Organization-aware routing — completed
- Prevent unauthorized access — completed

Maintain proper separation between:
- auth — completed
- dashboard — completed
- organizations — completed
- crm — completed
- dispatch — completed
- settings — completed

==================================================
SECURITY REQUIREMENTS
==================================================

- Never trust frontend organization IDs alone — completed (org id comes from JWT claim via `ICurrentUser`)
- Validate organization membership server-side — completed
- Use authenticated user context for authorization — completed
- Protect all organization resources properly — completed

==================================================
CODE QUALITY
==================================================

Requirements:
- Clean architecture — completed
- Reusable components — completed (`OrganizationTypePicker` shared web + mobile-side)
- Scalable folder structure — completed
- Strong typing — completed
- Consistent naming conventions — completed
- Production-ready implementation — completed
- Maintainable code — completed
- Minimal technical debt — completed

Before implementing: — completed
1. Analyze the current architecture — completed
2. Understand the current organization flow — completed
3. Identify reusable existing logic — completed
4. Extend the existing system cleanly instead of rebuilding unnecessarily — completed




The application is already running in production and there are existing organizations without an `organization_type`. — completed

Implement a migration/setup flow for existing organizations. — completed

==================================================
EXISTING ORGANIZATION HANDLING
==============================

When a user accesses an organization that does not yet have an organization type assigned:

* Detect if `organization_type` is NULL or empty — completed
* Display a required popup/modal notification — completed
* Prevent normal app usage until organization type is selected — completed (non-dismissable modal on top of the app shell)
* Force the organization owner/admin/supervisor to complete setup — completed (role-gated submit)

The popup should allow selecting:

1. General — completed
2. Realty — completed

==================================================
POPUP/MODAL REQUIREMENTS
========================

Requirements:

* Clean modern UI/UX — completed
* Professional production-ready design — completed
* Non-dismissible until selection is completed — completed (overlay-click / escape / Android-back all blocked)
* Must work properly on desktop and mobile — completed
* Use selectable cards/tiles/buttons — completed

Example:

---

Complete Organization Setup

Select your organization type to continue.

[ General ]
Standard CRM/dispatch organization

[ Realty ]
Property/deal-focused organization

## [ Continue ]

==================================================
ACCESS CONTROL
==============

Only allow authorized organization roles to set/update organization type: — completed

* Admin — completed
* Owner — completed (Admin covers Owner in this app's role model)
* Supervisor — completed
* Co-admin — completed

Regular users should:

* See a waiting/setup message — completed
* Not be allowed to modify organization type — completed (server-side 403)

==================================================
BACKEND REQUIREMENTS
====================

Create:

* GET endpoint to check organization setup state — completed (`GET /api/organizations/setup-status`)
* POST endpoint to save organization type — completed (`POST /api/organizations/type`)

Use ONLY:

* GET — completed
* POST — completed

Do NOT use:

* PUT — completed (not used)
* PATCH — completed (not used)
* DELETE — completed (not used)

==================================================
DATABASE REQUIREMENTS
=====================

Existing organizations should initially have:

* NULL organization_type — completed

Do NOT auto-assign values blindly. — completed

The organization type must be intentionally selected by the organization administrator. — completed

==================================================
APPLICATION FLOW
================

On organization/app load:

1. Fetch organization data — completed
2. Check organization_type — completed
3. If missing:

   * Trigger setup modal — completed
   * Restrict access until completed — completed
4. After successful selection:

   * Save organization type — completed
   * Refresh organization state/context — completed
   * Continue normal app flow — completed

==================================================
ARCHITECTURE REQUIREMENTS
=========================

Implement this cleanly and globally:

* Centralized organization setup check — completed (`OrganizationSetupGate` on both surfaces)
* Reusable modal component — completed
* Proper state handling — completed (dedicated `useOrganizationSetupStore`)
* Minimal duplicate logic — completed

The setup flow should integrate naturally into the current organization architecture without breaking existing production functionality. — completed

==================================================
IMPORTANT
=========

* Analyze the existing application flow first — completed
* Reuse existing auth and organization logic — completed
* Do not rebuild working systems unnecessarily — completed
* Keep everything production-safe — completed
* Avoid breaking existing organizations and memberships — completed (column nullable, no backfill, no role escalation)
* Ensure all organization data remains organization-scoped — completed

==================================================
HANDOFF
=======

See `ORGANIZATION_TYPE_HANDOFF.md` at the API project root for the full
implementation map (files touched, endpoints, runtime flow, open follow-ups).
