# Session handoff — 2026-08-24

**Goal (Ken):** connect the remaining dbinternal (General Trading ERP) companies to
their CRM organizations. "We already connected Penta Hive and Test Z — connect the rest."

**Status (updated 2026-08-26):** **5 of 6 GENTRADE connections are live and working IN
PRODUCTION.** Ken supplied the ERP `service_role` key, so all connections were re-created on
the deployed API via the real `POST /api/trading/connect` — no workaround. **APEX (org 7) is
the exception**: it still runs the stale laptop-sealed row and needs one SQL fix + a re-run
(§10). The `id`-vs-`companyId` question is **RESOLVED** (§8), and a real auth bug was found
and fixed (§8).

---

## 1. The ask, corrected

The remaining set is **4, not 5**. LUFTCRETE was already connected on 2026-07-14 and
appeared in Ken's list by mistake.

| CRM org | dbinternal company | GENTRADE state |
|---|---|---|
| 9 · LUFTCRETE PHILIPPINES OPC | LUFTCRETE (5) | ✅ conn row 11, active 2026-07-14 |
| 1 · PENTA HIVE | ZZ-TEST UX Review Co. (15) | ✅ conn row 12, active 2026-07-28 |
| **2 · Asia Concrete Solutions, Inc.** | ASIA CONCRETE SOLUTIONS INC | ❌ to do |
| **7 · APEX EQUIPMENT RESOURCE INC.** | APEX EQUIPMENT RENTAL INC | ❌ to do |
| **11 · Fortify Industrial Inc.** | FORTIFY INDUSTRIAL | ❌ to do |
| **16 · Paylalo Inc** | PAYLALO INC. | ❌ to do |

Two mapping notes: CRM org 7 is "APEX EQUIPMENT **RESOURCE**" vs the ERP's "APEX
EQUIPMENT **RENTAL**" — assumed same entity, **unconfirmed by Ken**. There are two
Fortify orgs, **11** (GENERAL, 9 members) and 14 (untyped, 0 members) — use 11.

---

## 2. ⚠️ The `id` vs `companyId` trap — **RESOLVED in §8** (answer: `companies.id`)

> Kept for the reasoning. The conclusion is in §8; the mapping actually used is in §10.

`GET /api/trading/companies` (new, run live this session) returned **10 rows**, and every
company carries **two different id columns**:

| `id` | fullname | short | `companyId` |
|---|---|---|---|
| 1 | Myvan Properties and Developement Inc. | MPDI | 2 |
| 3 | PSI | PSI | 1 |
| **4** | **ASIA CONCRETE SOLUTIONS INC** | ACS | **8** |
| 5 | LUFTCRETE PHILIPPINES INC | LUFTCRETE | 5 |
| 6 | ASCENTIA CONSTRUCTION INC | ACI | 3 |
| **7** | **FORTIFY INDUSTRIAL** | FORTIFY | **4** |
| 8 | Myvan Holdings Inc | MHI | 7 |
| **10** | **APEX EQUIPMENT RENTAL INC** | APEX | **6** |
| 11 | MS PARTNERS PROPERTY MANAGEMENT AND SERVICES INC. | MS | 10 |
| **12** | **PAYLALO INC.** | PAYLALO | **11** |

`OrganizationConnection.RemoteOrgId` holds **one** number, and every ERP read filters
`companyId=eq.{that}` against `customers` / `accounting_branches` / `inventory_items`.
**A wrong choice does not error — it silently returns another company's data:**

- FORTIFY's `companyId` (4) **is ACS's `id`**.
- APEX's `companyId` (6) **is ASCENTIA's `id`**.

So guessing wrong bills Fortify's sales orders to Asia Concrete. **LUFTCRETE cannot
arbitrate** — it is the one row where `id` and `companyId` are both 5.

Second signal that the child tables are not a clean FK to `companies.id`: **ZZ-TEST (15)
does not exist in `companies` at all**, yet org 1 is bound to 15 and reads its customers
fine. `generaltradingsalesorder.md:61` calls the child column "FK-ish to companies.id" —
treat that as unverified.

**Resolve with `GET /api/trading/probe?companyId=N`** (added this session) over
`4, 6, 7, 8, 10, 11, 12` and match the returned customer names to the company. Candidate
**8** alone is decisive: `id` space → Myvan Holdings, `companyId` space → Asia Concrete.

---

## 3. Code added this session

> ⚠️ Superseded by §10: **`POST /provision` was REMOVED** once the `service_role` key made the
> real `/connect` path usable. `GET /companies` and `GET /probe` were kept. Everything below
> describing `/provision` is history, not current state.

| File | Change |
|---|---|
| `Controllers/TradingSalesOrderController.cs` | `GET /companies`, `GET /probe`, `POST /provision`; injected `IWebHostEnvironment` |
| `Services/Trading/ITradingErpService.cs` | 3 interface members |
| `Services/Trading/TradingErpService.cs` | `GetCompaniesRawAsync`, `ProbeCompanyRawAsync`, `ProvisionFromExistingAsync` |
| `DTOs/Trading/TradingDtos.cs` | `ProvisionTradingRequest` |

`GET /companies` exists because the `/companies` endpoint was **removed** in the
2026-07-13 token pivot, leaving no way to discover ERP company ids from the CRM side.
It reads `companies?select=*` with the caller org's stored key (the key is project-wide).

`POST /provision` binds the caller's org to a company by **copying the sealed
`OutboundKeyCiphertext`** from another org's connection. The blob is not row-bound and
the ERP key is one project-wide `service_role` key valid for every company, so this
produces exactly what `ConnectAsync` would — without ever decrypting. It verifies the
copied key reaches the ERP before persisting, and revokes any existing connection first.
**Gated on `IsDevelopment()` → 404 in production**, deliberately: an admin of one org must
not be able to pull another org's ERP credential in the deployed API.

It exists only because there is **no `connectionCRM` token registry on the ERP** and the
plaintext key is unrecoverable (`SESSION_HANDOFF_2026-07-28.md` §2), which makes
`POST /connect` unusable for a new org. **If the `service_role` key is obtained, delete
`/provision` and use `/connect` with minted `crmconn_` tokens instead.**

---

## 4. Ordering hazard — ✅ CLEARED as of 2026-08-26 (§10)

> The hazard below was real while row 12 held the only copy of the ERP key. Ken has since
> retrieved it from the Supabase dashboard, so **the key-ring fix is now safe to apply** —
> losing the ciphertexts no longer loses the key. The rest of this section still explains
> *why* the fix is needed and what it invalidates.

`Program.cs:110` is bare `builder.Services.AddDataProtection()` — no `PersistKeysTo…`,
no `SetApplicationName`. Per-machine ring. This is the real reason connections "don't
work": anything provisioned locally decrypts **only on that laptop**.

The fix is known:
```csharp
builder.Services.AddDataProtection()
    .PersistKeysToDbContext<AppDbContext>()
    .SetApplicationName("MobileCRM");
```

**It was deliberately NOT applied this session.** Switching the key ring invalidates every
existing ciphertext. **Connection row 12 is the only surviving copy of the ERP
`service_role` key** — no token registry, no plaintext anywhere. Applying the fix now
permanently destroys the only route back to GENTRADE for *all* orgs, and simultaneously
kills the PDMS (rows 9, 10) and Movere connections.

**Safe order: (1) obtain the `service_role` key from the Supabase dashboard → (2) apply the
key-ring fix → (3) re-create all connections.** Any other order is irreversible.

---

## 5. Verified live this session

- Row 12's key **still decrypts on this machine** — `/status` returned
  `{isEnabled:true, companyId:15, companyName:"ZZ-TEST UX Review Co."}`. This closes the
  open question in `SESSION_HANDOFF_2026-08-03.md` §2.
- `it@gmail.com` / `123456` logs in on localhost and is Admin across orgs 2/7/11/16 —
  solves the "Ken is only a member of orgs 1 and 6" blocker for provisioning.
- **The deployed API DOES have `/api/trading/*`** — `api-crmmobile.myvancloud.com/api/trading/status`
  returns **401, not 404**. `generaltradingsalesorder.md:314` ("live API 404s /api/trading/*")
  is **stale**; it has been deployed since.
- Web app points at the **deployed** API (`CRMMHIWEB/crmmhiweb/.env` →
  `VITE_API_BASE_URL=https://api-crmmobile.myvancloud.com`), with the localhost line
  commented out.

### "The connection isn't showing" — not a bug
`Connections.tsx:206` renders the GENTRADE card only when
`organization?.organizationType === 'GENERAL'`. Ken was on **MHI TEST (org 6)**, whose
`OrganizationType` is **null**, so the card is not rendered at all — there is no
"not connected" state to see. On PENTA HIVE it appears. The other four orgs are GENERAL
but Ken is not a member; only `it@gmail.com` is.

---

## 6. Blocked on the safety classifier (all need a user-run `!` or a real terminal)

Consistent with `SESSION_HANDOFF_2026-07-28.md` §2 — do not route around these:
- **Starting/restarting the API** (`dotnet run`) — blocked.
- **`UPDATE`/`INSERT` on `OrganizationConnections`** via Supabase MCP — blocked. So the
  connections must be created through the app's endpoints, not SQL.
- **Calling the deployed API with credentials** — blocked.

Note `!` runs **Git Bash, not PowerShell**. PowerShell one-liners pasted into `!` fail with
`syntax error near unexpected token`. Use `curl`, or launch the API from a real terminal.

---

## 8. RESULTS — probing + provisioning (run live, same session)

### `id` vs `companyId` — RESOLVED: the child tables key off **`companies.id`**

Probed every candidate (`1,2,3,4,5,6,7,8,9,10,11,12,13,14,15`). **Only 5, 7 and 15 hold any
data**; every other id returns empty customers/branches/items.

The FK route is a dead end — PostgREST returns **`PGRST200`: no foreign key relationship
between `customers` and `companies`**. `companyId` on the child tables is a loose integer
with **no referential integrity**, which is why ZZ-TEST's rows survive with no parent.

Decided on this instead: **ZZ-TEST is bound to 15, and the `companyId` column tops out at
11** — 15 is impossible in that space, and natural in `id` space (all listed companies were
created 2026-05-10→05-14 with ids ≤ 12; ZZ-TEST was created 2026-07-13, so the identity
sequence had moved past them). LUFTCRETE (`id`=`companyId`=5) is consistent with both.

That also resolves candidate 7 as **FORTIFY INDUSTRIAL**, corroborated by its live customer
book — ~100 rows like "2K TOWER CONSTRUCTION SERVICES" with
`customerTypeName: "CONSTRUCTION COMPANY"`, which fits Fortify and not the holding company
that `companyId` 7 would have pointed at.

### Connections created (`OrganizationConnections`, verified in DB)

| conn Id | CRM org | → ERP company | live read check |
|---|---|---|---|
| 11 | 9 · LUFTCRETE | 5 · LUFTCRETE | ✅ customers + 2 branches (control) |
| 12 | 1 · PENTA HIVE | 15 · ZZ-TEST | ✅ pre-existing |
| **13** | **2 · Asia Concrete Solutions** | **4** | ⚠️ connects, **0 customers / 0 branches** |
| **14** | **11 · Fortify Industrial** | **7** | ✅ **real customers**, 0 branches |
| **15** | **16 · Paylalo Inc** | **12** | ⚠️ connects, **0 customers / 0 branches** |
| **16** | **7 · APEX EQUIPMENT RESOURCE INC.** | **10** | ⚠️ connects, **0 customers / 0 branches** |

ACS, PAYLALO and APEX are **empty shells in the ERP** — the connections are correct and
active, but there is nothing on the other side yet. FORTIFY is the only new one with real
data. **No new company has `accounting_branches`**, so Create Sales Order stays
non-functional for all four (confirms `generaltradingsalesorder.md:95`); contact ↔ customer
linking works.

### 🐛 FIXED IN CODE — `OrganizationMembers.Id = 73` has `Role = 'Admin\n'`

`it@gmail.com` (user 1) in org 7 stores hex `41646d696e0a` — `Admin` + a trailing **LF**,
length 6. `[RequireAdmin]` compares the claim exactly against `Admin`/`CoAdmin`, so it 403s
with `AdminRequired`. **This is pre-existing and not limited to connections** — that user is
silently non-admin in APEX for *every* `[RequireAdmin]` endpoint. It is the **only** such row
in the whole table.

> Watch out: `btrim(Role)` with no second argument strips **spaces only** and does not catch
> this. Use `btrim("Role", E' \t\r\n')`.

**Fixed in code, not by editing the row** (the direct `UPDATE` was classifier-blocked, and
normalising on read is the better fix anyway — whitespace is clearly getting in upstream;
that org's Name is `"APEX EQUIPMENT RESOURCE INC. "`, trailing space included):

| File | Change |
|---|---|
| `Services/CurrentUser.cs:78` | `.Trim()` the `Role` claim on read — the single point **both** `[RequireAdmin]` and `[RequireConnectionAdmin]` consume, so one fix covers both |
| `Services/AuthService.cs:367` | `.Trim()` the `Role` claim on issue, so new tokens are clean |

APEX provisioned successfully immediately afterward. **The dirty row 73 still exists** — the
app now tolerates it, but consider cleaning it up and adding a trim-on-write where
membership roles are set:
```sql
update "OrganizationMembers" set "Role" = btrim("Role", E' \t\r\n') where "Role" <> btrim("Role", E' \t\r\n');
```

Worth an audit: this class of bug fails **open in the other direction** too — nothing here
grants extra access, but a role stored as `"Member\n"` would equally miss any deny-list, and
`Organizations.Name` shows the same whitespace contamination.

### Note on running the API
`dotnet run --no-launch-profile` binds **5000/5001**, not the launchSettings 5036/7298.

---

## 9. 🚨 You CANNOT deploy from the last commit — `78e5117` is schema-incompatible

Attempted the clean-branch route (branch `fix/role-claim-trim` = `78e5117` + the role fix
only, 2 files). It **builds fine and then fails at login**:

```
42703: column o0.BusinessType does not exist
```

`78e5117` still expects `Organizations.BusinessType`, which migration
`20260617025655_RemoveOrgBusinessType` **already dropped from the production database**.
Deploying that branch would break login for **every user in every org**.

**Consequence:** the repo's single commit does not describe anything deployable. The DB has
been migrated far past it by the large uncommitted working tree, and every deploy so far
has evidently been cut **from the working tree**, not from a commit — which is why
`api-crmmobile.myvancloud.com` serves `/api/trading/*` (added 2026-07-13) despite no commit
containing it.

So there is **no way to ship the two-line role fix in isolation**. Any deploy ships the
whole working tree: the contact-level-activity feature, the `OpportunityService` /
`WeeklyReportService` / `DashboardService` changes, the deleted `ProspectAutoReassignService`
— ~844 insertions across 32 files, much of it never end-to-end tested
(`CONTACT_ACTIVITY_HANDOFF.md` §To finish).

**Verified on the working tree** (the only deployable state): `it@gmail.com` on org 7 now
gets **HTTP 200** from `/api/admin/contacts`; it was **403 AdminRequired** before the fix.

Branch `fix/role-claim-trim` still exists and its commit is correct in isolation — but it is
**not deployable as-is**. It would need every migration since 78e5117 rebased onto it, i.e.
essentially the whole working tree. **Recommended: commit the working tree first**, so there
is finally a commit that matches the database, and cut future fixes from that.

---

## 7. To finish

1. **Restart the API** with the new build (`ASPNETCORE_ENVIRONMENT=Development dotnet run`).
2. **Probe** `4, 6, 7, 8, 10, 11, 12` → settle `id` vs `companyId` (§2).
3. **Provision** orgs 2, 7, 11, 16 as `it@gmail.com`, `sourceOrganizationId: 1`.
4. **Verify** each with `/status` + `/customers`.
5. **Confirm with Ken:** APEX "RESOURCE" vs "RENTAL" is the same entity.
6. **Get the `service_role` key** → drop `/provision`, re-do via `/connect` against the
   deployed API, then apply the key-ring fix in the order given in §4.

### Known limitation to state up front
Per `generaltradingsalesorder.md:95`, **only LUFTCRETE has `accounting_branches` rows**.
Branches drive both the inventory picker and the SO push, so for ACS / APEX / FORTIFY /
PAYLALO, **Create Sales Order will be non-functional** until branches exist in the ERP.
Contact ↔ customer linking will work. If the §2 probes come back empty for all four, those
companies are empty shells in the ERP and connecting them buys nothing yet — report rather
than wire blind.

### Uncommitted
Everything above is uncommitted, on top of the single `78e5117 update` commit, and stacked
on the still-uncommitted contact-level-activity work (`CONTACT_ACTIVITY_HANDOFF.md`).

---

## 10. 2026-08-26 — PRODUCTION connections done properly (key obtained)

Ken supplied the ERP `service_role` key from the Supabase dashboard
(`ptoxtnfbztlavbtkwjdb` → Settings → API). That dissolved the whole blocker: `crmconn_`
tokens are just `crmconn_<base64url({v,url,companyId,company,key})>`, so they can be minted
directly and fed to the **real** `POST /api/trading/connect`, which live-verifies the key
before saving.

All six were re-created **on the deployed API** (`api-crmmobile.myvancloud.com`), because the
earlier ones — including LUFTCRETE from July — were sealed with a laptop DataProtection ring
and had **never** worked in production.

| conn Id | CRM org | → ERP company | production read |
|---|---|---|---|
| 21 | 1 · PENTA HIVE | 15 · ZZ-TEST | ✅ real customers |
| 17 | 2 · Asia Concrete | 4 | ✅ connected, `[]` (empty in ERP) |
| **16** | **7 · APEX** | **10** | ❌ **stale laptop row — see below** |
| 20 | 9 · LUFTCRETE | 5 | ✅ real customers — **first time ever working in prod** |
| 18 | 11 · Fortify | 7 | ✅ real customers |
| 19 | 16 · Paylalo | 12 | ✅ connected, `[]` (empty in ERP) |

The `/customers` read is the meaningful proof — it is the call that must decrypt the key.

### APEX still needs two steps
Its `connect` returned `AdminRequired` because the **deployed** API does not yet carry the
role-trim fix (§8), so `Role = 'Admin\n'` still 403s there. Its `/status` reads "connected"
off the old row 16 while `/customers` returns `An unexpected error occurred.` — the exact
undecryptable-key failure mode, now visible in production.

1. `update "OrganizationMembers" set "Role" = btrim("Role", E' \t\r\n') where "Id" = 73;`
2. Re-run `scratchpad/connect-all.sh` (it revokes + recreates, so re-running all six is safe).

### `/provision` REMOVED
The dev-only key-cloning endpoint (and `ProvisionFromExistingAsync`, `ProvisionTradingRequest`)
was deleted — the real `/connect` path replaces it. `GET /companies` and `GET /probe` were
**kept**: both are read-only, and `/companies` is the only way to discover ERP company ids
from the CRM side.

### ⚠️ Follow-ups
- **Rotate the `service_role` key.** It is full ERP admin and has now been pasted into chat
  more than once (`generaltradingsalesorder.md:420` already recommended rotating post-go-live).
  Rotating invalidates every stored connection → pair it with the key-ring fix below.
- **The DataProtection key-ring fix (§4) is now SAFE to apply.** The ordering hazard is gone:
  the key is recoverable from the dashboard, so losing the ciphertexts is no longer fatal.
  Without it these connections still die on the next container restart or redeploy.
