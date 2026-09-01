# Settings Redesign Handoff

**Date started:** 2026-05-25
**Last updated:** 2026-06-02 (status note only — no settings code changed this session)
**Status:** Phase 1 shipped — IA refactor (web + mobile). Phases 2-4 backlog below.

> **2026-06-02 cross-ref:** No Settings code touched this session. Unrelated work on Contacts owner-display, Insights modal data-leak fixes, and the new deal Reassign action is documented in `MEMBER_PERFORMANCE_HANDOFF.md`.

> **2026-06-10 update:** The prospect auto-reassign/auto-release background services were **removed entirely** (Ken's call — no automatic ownership changes on deals or contacts). The Phase 2 backlog below originally planned an `AutoReassignDays` org setting and per-org wiring of `ProspectAutoReassignService` — those items are now obsolete and struck from the plan. One small Settings.tsx text change landed: the Workspace ComingSoonCard no longer mentions an auto-release threshold. Details in `MEMBER_PERFORMANCE_HANDOFF.md`.

---

## TL;DR

CRM VANT had two divergent Settings surfaces — a flat-scroll page on web and a flat-menu screen on mobile, with no notification prefs, no profile editing, no privacy controls, and admin tools scattered across separate routes. We redesigned both around the same 8-section IA so future work plugs into a stable shell on both surfaces.

- **Web** (`CRMMHIWEB`) — single Settings page now uses a **sidebar + section pane** layout (lg+; stacks on mobile).
- **Mobile** (`MHIMOBILECRM`) — Settings tab is a **grouped list with detail screens** under `app/settings/<section>.tsx`.
- **No backend changes in Phase 1.** Existing content was moved into the new slots; new sections render `Coming soon` placeholders that label which phase will fill them.
- **8 sections, same order on both surfaces:** Profile · Account · Organizations · Notifications · Appearance · Workspace (admin only) · Privacy & Data · About.

---

## The 8-section IA

Same on web and mobile. Future sub-features always plug into one of these — do not add top-level sections without updating both surfaces and this doc.

| # | Section          | Audience  | Phase 1 state                                              |
|---|------------------|-----------|------------------------------------------------------------|
| 1 | Profile          | everyone  | Read-only profile card + account info. Editing → Phase 2  |
| 2 | Account          | everyone  | Change password (existing). Sessions/devices → Phase 4    |
| 3 | Organizations    | everyone  | Switch / join / leave (existing). No changes             |
| 4 | Notifications    | everyone  | `Coming soon` placeholder. Toggles → Phase 3              |
| 5 | Appearance       | everyone  | Web: existing ThemeSwitcher. Mobile: placeholder → Phase 2 |
| 6 | Workspace        | Admin / CoAdmin / Supervisor | Links to existing org-admin routes. Org-profile + policies → Phase 2 |
| 7 | Privacy & Data   | everyone  | Web: placeholder. Mobile: Terms link + placeholders → Phase 4 |
| 8 | About            | everyone  | Contact devs, location help (web), version                |

Role gating (`Workspace`) is checked on both surfaces with the same predicate:

```ts
const isAdmin = role === 'Admin' || role === 'CoAdmin' || role === 'Supervisor'
```

---

## Web — files touched

```
CRMMHIWEB/crmmhiweb/
  src/pages/Settings/Settings.tsx       Full rewrite. Sidebar + section pane.
                                        Internal components: ProfileSection,
                                        AccountSection, OrganizationsSection,
                                        NotificationsSection, AppearanceSection,
                                        WorkspaceSection, PrivacySection,
                                        AboutSection + shared primitives
                                        (SectionHeader, SettingRow, ActionRow,
                                        ComingSoonCard).
```

No routes added (still `/settings`). `Workspace` items link to the existing routes from `src/router/routes.ts` (`SOURCES`, `SALES_STAGES`, `ACTIVITY_TYPES`, `MEMBERS`, `KPI_REPORTS_TEAM`, `WEEKLY_REPORTS`).

**Sidebar visual treatment:** active item gets `bg-primary/10`, `text-primary`, `border-l-2 border-primary`. Sticky on `lg:` screens (`lg:sticky lg:top-4`). Single-column fallback below `lg`.

---

## Mobile — files touched

```
MHIMOBILECRM/
  app/(tabs)/settings.tsx               Rewrite. Profile card + 8 grouped rows
                                        + Sign Out. Each row pushes
                                        /settings/<section>.

  app/settings/profile.tsx              Hero card + read-only account info.
  app/settings/account.tsx              Change Password, Terms; sessions placeholder.
  app/settings/organizations.tsx        Wraps SwitchOrganizationSection.
  app/settings/notifications.tsx        Placeholders.
  app/settings/appearance.tsx           Placeholders (mobile has no theme yet).
  app/settings/workspace.tsx            Admin-gated. Sources/Stages/Activity Types/
                                        Members/Invite/KPI/Weekly Reports.
  app/settings/privacy.tsx              Terms link + export/delete placeholders.
  app/settings/about.tsx                Contact devs (mailto:), version.

  src/features/settings/components/
    settings-primitives.tsx             NEW. SettingsSection, SettingsRow,
                                        ReadOnlyRow, ComingSoonCard + theme
                                        constants (PRIMARY, GREEN_BORDER,
                                        GRAY_TEXT, DARK_TEXT).
```

**Routing note.** Detail screens use `<Stack.Screen options={{ title: 'X' }} />` inline. The global `AppHeader` in `app/_layout.tsx` reads `options.title`, so no `_layout.tsx` change was needed.

**Path coexistence.** `(tabs)/settings.tsx` resolves to `/settings`; `settings/<name>.tsx` resolves to `/settings/<name>`. Expo Router treats the latter as a separate stack — detail screens render outside the tab bar with the back arrow.

**Removed from the tab:** the old inline `menuItems` array (Sources/Stages/Activity Types/Members/Invite/KPI/Weekly Reports) moved into `app/settings/workspace.tsx`. The Invite modal (`ShareInviteModal`) moved with them.

---

## Conventions decided in Phase 1

These apply to all future Settings work — read them before starting Phase 2+.

1. **Save model.** Section-level save buttons (sticky footer when the section is dirty). No per-field auto-save. Make optimistic UI explicit; revert on error with a toast.
2. **Coming Soon.** Use the `ComingSoonCard` (web `Settings.tsx`, mobile `settings-primitives.tsx`). Always include the phase number in the description so users understand the roadmap.
3. **Role-gated rows** never silently disappear. If a row is admin-only and the user is not an admin, hide the row but keep the section structure consistent so the screenshot stays familiar.
4. **Destructive actions** live in a separate `Danger Zone` card at the bottom of their section, red-tinted but not loud.
5. **VANT visual language**: teal `#1f8eaa` (primary), `#157a94` (deep), 12px card radius, `1.5px` border on hero cards, `1px` on regular cards. Mobile primitives export these as constants — import them, don't re-declare.
6. **Section order matches between surfaces.** If you reorder on one, reorder on both.
7. **No top-level section additions** without updating this doc and the IA table above.

---

## Phases 2-4 backlog

Each phase is independently shippable. Backend changes call out the data model and the API surface; UI changes call out which Phase 1 placeholders get replaced.

### Phase 2 — Profile editing + Organization settings

**Goal.** Replace the Profile and Workspace "Coming soon" cards with real editing.

**Backend (.NET API).**
- Add columns to `Users`: `AvatarUrl (text null)`, `JobTitle (text null)`, `Phone (text null)`.
- New entity `OrganizationSettings` (one row per org):
  ```
  OrganizationId (PK, FK Organizations)
  WeeklyReportDow          int     default 1   // Monday
  WeeklyReportHourUtc      int     default 13  // 9am Manila
  BusinessHoursStartUtc    int?    null
  BusinessHoursEndUtc      int?    null
  Currency                 text    default 'PHP'
  TimeZone                 text    default 'Asia/Manila'
  LogoUrl                  text    null
  Industry                 text    null
  UpdatedAtUtc             timestamp
  ```
- Endpoints:
  - `PUT /api/account/profile`  (name, jobTitle, phone)
  - `POST /api/account/avatar`  (multipart → Supabase Storage; returns AvatarUrl)
  - `GET/PUT /api/organizations/settings`  (org-admin only; uses [[OrganizationSettings]])
- Wire `WeeklyReportBackgroundService` to read from `OrganizationSettings` per-org instead of global `appsettings.json` keys. (~~`ProspectAutoReassignService`~~ — removed 2026-06-10, no auto-reassign anymore.)
- Migration name suggestion: `AddUserProfileFieldsAndOrgSettings`.

**Supabase Storage.** Provision a bucket for avatars (e.g. `avatars/`) with public read + auth-only write. Confirm with Ken whether to reuse an existing bucket or create new.

**Web UI.**
- Replace `ProfileSection`'s "Coming soon" card with an editable form (avatar upload, name, jobTitle, phone). Sticky save footer when dirty.
- Replace `WorkspaceSection`'s policies "Coming soon" with an "Organization Profile" subsection (name/logo/currency/timezone/industry) and a "Policies" subsection (weekly-report schedule, business hours — auto-reassign threshold dropped, feature removed 2026-06-10).

**Mobile UI.**
- `app/settings/profile.tsx`: add an "Edit" button that pushes a new `app/settings/profile-edit.tsx`. Same fields as web.
- `app/settings/appearance.tsx`: port the web `ThemeSwitcher` (needs a theme store first — there is none on mobile today; reserve a `useThemeStore` hook).
- `app/settings/workspace.tsx`: add the same two subsections as web.

**Risk.** Medium. New migration, new Supabase bucket. Per-org settings change behavior of the weekly-report background service — feature-flag the read-path during rollout.

---

### Phase 3 — Notification preferences

**Goal.** Replace the Notifications "Coming soon" with real per-category toggles wired into the existing notification fan-out.

**Backend.**
- New entity `NotificationPreference`:
  ```
  Id (PK)
  UserId          FK Users
  Category        enum  (AssignedToMe, MentionedInNote, DealStatusChange,
                          StaleDealReminder, KpiNudge, WeeklyReportDigest,
                          MarketingProduct)
  Push            bool  default category-specific
  Email           bool  default category-specific
  CreatedAtUtc / UpdatedAtUtc
  ```
  Unique index on `(UserId, Category)`. Default values inserted on user create + on first read.
- Endpoints:
  - `GET /api/account/notification-preferences`
  - `PUT /api/account/notification-preferences`  (bulk write)
- Quiet hours: store on `Users.QuietHoursStartUtc` / `QuietHoursEndUtc` (nullable ints).
- Gating: every notification dispatcher reads prefs before sending:
  - `FcmController` / `FirebaseEmailService` — gate per category
  - `WeeklyReportBackgroundService` — already iterates members; gate on `WeeklyReportDigest`
  - Stale-deal background path (if added) — gate on `StaleDealReminder`

**UI.** Push column / Email column / per-category rows on both surfaces. Quiet hours as a single time-range picker.

**Risk.** Medium. Touches the notification fan-out path; needs a smoke test that prefs actually suppress dispatch.

---

### Phase 4 — Privacy & Account, Sessions

**Goal.** Replace Privacy "Coming soon" with data export + account deletion. Replace Account "sessions" placeholder once Paylalo Auth cutover lands.

**Backend.**
- `POST /api/account/export` → enqueues a background job. Job builds CSV/JSON for the requesting user's scoped data (contacts, deals, activities, tasks). Uploads to Supabase Storage, emails the user a signed URL. Job stored in a `DataExports` table with status.
- `DELETE /api/account` → soft-delete on `Users` (set `IsDisabled=true` + `DeletedAtUtc=now`). Hard delete by background job 30 days later if the user has not signed in again. Owner edge case: if the user is the sole `Admin` of an org with other members, block deletion until ownership transferred.
- Sessions: depends on [[project_auth_migration]] landing. Read from Supabase `auth.sessions` table once the migration is the source of truth.

**UI.**
- Web `PrivacySection`: replace both placeholders with "Request export" button (shows pending state) + "Delete account" (two-step confirm with password + typed confirmation).
- Mobile `app/settings/privacy.tsx`: same.
- Web `AccountSection` + Mobile `app/settings/account.tsx`: replace the sessions placeholder with a per-device list (current session pinned at top, others revocable, "Sign out everywhere" button).

**Risk.** Highest. Async export job needs infra. Soft-delete needs careful audit of cascade behavior. Sessions UI is blocked on the Paylalo cutover.

---

## Open questions for Ken

1. **Avatar storage bucket** — reuse an existing Supabase Storage bucket, or provision a new one for `avatars/`?
2. **Currency per-org** — keep `₱` hard-coded for Phase 2, or wire the per-org `Currency` field through every `formatCurrency` callsite on both surfaces? (The latter is bigger; we counted ~25 call sites across web + mobile.)
3. **Sessions UI** — reserve the slot in Phase 4 with the Paylalo dependency, or push to a Phase 5 after the migration is fully cut over?
4. **Mobile theme system** — there is no `useThemeStore` on mobile today; Phase 2 introduces one. Confirm the palette set should match the web `ThemeSwitcher` options 1:1.

---

## Verification (Phase 1)

This is a UI-only refactor. Manual smoke needed on both surfaces:

**Web** (run from `CRMMHIWEB/crmmhiweb/`):
- `npm run dev`, sign in, navigate to `/settings`
- Click each sidebar item — section pane updates, no console errors
- Member account: Workspace section should not appear
- Admin/CoAdmin account: Workspace section appears with 6 working route links
- Resize below `lg`: sidebar stacks above the section pane
- Leave Organization dialog still works (regression check)

**Mobile** (run from `MHIMOBILECRM/`):
- `npx expo start`, sign in, open Settings tab
- Tap profile card → `/settings/profile` opens with back arrow + read-only data
- Tap each section row → corresponding screen opens
- Member account: Workspace row hidden
- Admin/CoAdmin: Workspace row visible, all sub-rows route to existing screens (Sources, Sales Stages, Activity Types, Members, Invite modal, KPI Reports Team, Weekly Reports)
- Sign Out button still works
- Verify the new screens render under the global `AppHeader` with their titles (`Profile`, `Account`, etc.)

**Type check** (both surfaces): no new errors expected — primitives are typed, all new files use existing model types.

---

## Memory note for future sessions

When picking up Phase 2+, save a `feedback` memory if Ken redirects any of the conventions above (save model, placeholder treatment, role gating, danger zone style). Those are the load-bearing decisions for the rest of the rollout.
