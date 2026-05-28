You are a senior C# backend engineer and sales operations analyst.

Your task is to generate weekly CRM reports using PURE C# logic (no AI services).

IMPORTANT:

* Do NOT use Gemini or any external AI APIs
* Use only C# (LINQ, services, classes)
* Output must be deterministic and data-driven

---

## REQUIREMENTS

Generate ONLY 2 reports — both delivered in **ONE single email** (no separate emails).

---

### REPORT 1: Team Performance Breakdown

For each sales user, render a header (full name, uppercase or title case as stored) followed by the **bullet block below**. Do NOT include a verdict, scoring label, or status anywhere in the output.

```
{Full Name}

•   Activity Scorecard: Calls: {n} ({callsSharePercent}%), Messages: {n} ({messagesSharePercent}%), Meetings: {n} ({meetingsSharePercent}%). KPI attainment: {overallKpiAttainmentPercent}%.
•   Revenue Impact: Won: ₱{wonRevenue} ({wonSharePercent}%), Lost: ₱{lostRevenue} ({lostSharePercent}%), Pipeline: ₱{openPipeline} ({pipelineSharePercent}%).
•   Productivity: New Contacts: {n}, New Prospects: {n}, Tasks Completed: {n}.
```

#### Percentage definitions

* `callsSharePercent` = this user's Calls ÷ total team Calls × 100
* `messagesSharePercent` = this user's Messages ÷ total team Messages × 100
* `meetingsSharePercent` = this user's Meetings ÷ total team Meetings × 100
* `overallKpiAttainmentPercent` = (sum of this user's actuals) ÷ (sum of this user's KPI targets) × 100, where targets and actuals come from `ActivityKpis` filtered to this user. If no KPIs are assigned, this is `0.0%`.
* `wonSharePercent` = this user's Won revenue ÷ total team Won revenue × 100
* `lostSharePercent` = this user's Lost revenue ÷ total team Lost revenue × 100
* `pipelineSharePercent` = this user's Open Pipeline ÷ total team Open Pipeline × 100

If any denominator is `0`, the percentage is `0.0%`. Round all percentages to one decimal place.

❗ Do NOT include any verdict, scoring label, or status.

---

### REPORT 2: Inactive Deals Report — Top 3 per Sales Representative

Filter open deals (NOT Won, NOT Lost) where:

* `ActivityCount == 0` OR `LastActivityDate == null`

Then **group by sales representative** and keep ONLY the **top 3 inactive deals per rep**, ordered by `Value` descending. Reps with no inactive deals are omitted.

Exclude:

* All closed deals (Won / Lost)

Include fields:

* Deal Name
* Owner (sales rep full name)
* Value
* Created Date
* Last Activity Date

---

## FUNCTION REQUIREMENTS

Create these methods:

```csharp
public Task<WeeklyReportsResponse?> GenerateWeeklyReportsAsync(int organizationId)
```

```csharp
private List<TeamPerformanceReport> BuildTeamPerformanceReport(...)
```

```csharp
private List<InactiveDealReport> BuildInactiveDealsReport(...)
```

```csharp
public Task SendWeeklyReportsAsync()                  // all orgs
public Task<string> SendWeeklyReportsAsync(int orgId) // single org
```

---

## FILTER LOGIC (CRITICAL)

```csharp
// Inactive deals — open deals with no activity, top 3 per sales rep
var inactiveDeals = deals
    .Where(d =>
        d.Status != "Won" &&
        d.Status != "Lost" &&
        (d.ActivityCount == 0 || d.LastActivityDate == null)
    )
    .GroupBy(d => d.OwnerUserId)
    .SelectMany(g => g.OrderByDescending(d => d.Value).Take(3))
    .ToList();
```

---

## EMAIL OUTPUT (ONE EMAIL ONLY)

Send a **single combined email** to admins / co-admins containing both reports back-to-back:

1. Team Performance Breakdown
2. Inactive Deals Report — Top 3 per Sales Representative

Do NOT send two separate emails. Do NOT generate any other reports.

---

## CONSTRAINTS

* No Gemini
* No OpenAI
* No external APIs
* Pure backend logic only
* Use LINQ for all computations

---

## OUTPUT EXPECTATION

Return:

* Full C# implementation
* Models (DTOs)
* Service class
* Clean, production-ready structure

Make the code easy to plug into ASP.NET.

---

## STATUS

* [x] REPORT 1 — Team Performance Breakdown — **completed**
* [x] REPORT 2 — Inactive Deals Report (top 3 per sales rep) — **completed**
* [x] Single combined email — **completed**
* [x] Frontend (web + mobile) — **completed**
* [x] PART 2 — Vant Statistical Report email UI — **completed**
* [x] PART 3 — Unified one-container email layout — **completed**
* [x] PART 4 — Week-over-Week comparison + separate Monthly send button — **completed**
* [x] PART 5 — KPI attainment compared per-rep, highlighted bold/contrast; Won removed from Revenue Impact display — **completed**
* [x] PART 6 — Auto-schedule both reports every Monday 08:00 SGT (00:00 UTC) — **completed**

---

### PART 6 — Scheduled delivery

`WeeklyReportBackgroundService` fires every Monday at the configured UTC hour:

* **Weekly report** — sent **every Monday**. Window: the previous completed Mon–Sat work week (Sunday excluded). Includes WoW comparison against the Mon–Sat week before that.
* **Monthly report** — sent **only on the 1st Monday of the month**. Window: the **full previous calendar month** (1st → last day). On any other Monday, the monthly send is skipped.

The 1st-Monday rule is `DateTime.UtcNow.DayOfWeek == Monday && Day <= 7`.

Default schedule (in `appsettings.json`):
```
"WeeklyReport": {
  "Enabled": true,
  "DayOfWeek": "Monday",
  "HourUtc": 0          // 00:00 UTC == 08:00 Singapore time (UTC+8)
}
```

Manual `POST /api/reports/monthly/send` always sends the previous-month report regardless of which day it is invoked on.

---

### PART 4 — Implementation notes

**Weekly report (default)**
- Window: previous completed Mon–Sat work week (Sunday excluded). When run on Monday morning, this is last week's Mon–Sat (e.g., a Mon 2026-05-18 run covers Mon 2026-05-11 → Sat 2026-05-16).
- `WeekStart` = Monday 00:00 UTC (inclusive). `WeekEnd` = Saturday (inclusive, for display). Queries internally use a Sunday-exclusive upper bound.
- Each summary tile (Pipeline / Won Revenue / Activities / New Contacts) shows the prior-week value and a colored ▲ / ▼ delta.
- Adds a dedicated "Week-over-Week" comparison table (Last Week | This Week | Change) below the tiles.

**Monthly report (new)**
- Window: 1st of the current calendar month → today.
- Endpoints: `GET /api/reports/monthly/preview`, `POST /api/reports/monthly/send`.
- No comparison block (it's an accumulating month-to-date snapshot).
- Triggered by a separate "Email Monthly" button on web and mobile, alongside the weekly send button.

**Service interface (final)**
- `Task<WeeklyReportsResponse?> GenerateWeeklyReportsAsync(int orgId)`
- `Task<WeeklyReportsResponse?> GenerateMonthlyReportsAsync(int orgId)`
- `Task<string> SendWeeklyReportsAsync(int orgId)`
- `Task<string> SendMonthlyReportsAsync(int orgId)`
- `Task SendWeeklyReportsAsync()` (background hosted service, all orgs)


### PART 2

You are a senior full-stack developer.

⚠️ CONTEXT:

* This is for a LIVE CRM system
* The feature is already implemented (data is ready)
* You are ONLY formatting the output for EMAIL
* DO NOT change backend logic or data structures
* DO NOT redesign the system

---

## 🎯 OBJECTIVE

Format a **Weekly Report Email UI** named:

👉 **"Vant Statistical Report"**

This will be sent via email, so it must be:

* Clean
* Professional
* Tableless or minimal-table
* Compatible with email clients (Gmail, Outlook)

---

## 📊 CONTENT STRUCTURE

Weekly Statistical Report
Fortify Industrial Inc.
April 27 — May 04, 2026

₱18,760
Pipeline

₱28,000
Won Revenue

0
Activities

10
New Contact

---

## ✅ EMAIL UI REQUIREMENTS

* Use INLINE CSS ONLY (important for email compatibility)
* Use a centered container
* Max width: 600px
* Light background (#f5f7fa)
* White card container
* Soft shadows / borders
* Rounded corners

---

## ✅ DESIGN STYLE

* Modern SaaS style (clean like Stripe / Notion)
* Font: Arial, sans-serif
* Clear hierarchy:

  * Title (bold, bigger)
  * Company name (medium)
  * Date range (muted)

---

## ✅ METRICS DISPLAY

Display metrics as **4 equal blocks (grid-like)**:

Each block:

* Big bold number (primary color)
* Label below (muted)

Example:

₱18,760
Pipeline

---

## ✅ COLOR USAGE (STRICT)

Use:

Palette:
- #1F8EAA
- #FBC324
- #F7782A
- #5BBB6A
---

## ✅ OUTPUT FORMAT

Return ONLY:

👉 HTML EMAIL TEMPLATE (READY TO SEND)

* Fully inline CSS
* No external styles
* No scripts
* No explanations

---

## ✅ SAMPLE DATA (USE THIS FOR MOCKUP)

* Organization: Fortify Industrial Inc.
* Date: April 27 — May 04, 2026
* Pipeline: 18760
* Won Revenue: 28000
* Activities: 0
* New Contacts: 10

---

## 🚫 DO NOT:

* Use external CSS
* Use complex layouts (flex may break, use safe structure)
* Add unnecessary sections
* Overdesign

---

## ✅ OUTPUT MUST BE:

* Clean
* Centered
* Professional
* Email-client safe
* Visually similar to a SaaS analytics summary

---

Focus on pixel-clean EMAIL UI, not web UI.



### PART 3


You are a senior frontend + C# email template engineer.

Fix my report generation.

---

## PROBLEM

My app (VANT) generates a **Weekly Statistical Report email**, but it is currently broken:

* The report is split into multiple sections
* The "Statistical Report" and "Weekly Sales Report" appear as separate blocks
* It looks like two different reports instead of one
* The layout is not continuous

This is WRONG.

---

## REQUIREMENT

Fix it so that:

* The entire report is rendered as **ONE single unified report**
* Everything is generated and sent in **ONE email only**
* No duplicate headers
* No separated containers that look like different reports
* The design must feel like **one continuous dashboard-style report**

---

## STRUCTURE (FINAL)

The email should follow this structure:

1. Header

* VANT Statistical Report
* Organization Name (e.g. LUFTCRETE PHILIPPINES OPC)
* Date Range

2. Top Summary Cards (INLINE, SAME SECTION)

* Pipeline
* Won Revenue
* Activities
* New Contacts

3. Team Performance Breakdown
   ONLY include:

* Activity Scorecard (Calls, Messages, Meetings with KPI %)
* Revenue Impact (Won, Lost, Pipeline, % share)
* Productivity (New Contacts, New Prospects, Tasks Completed)

4. Inactive Deals Report
   ONLY include:

* Deals with NO activity OR no LastActivityDate
* Exclude Won/Lost deals

---

## TECH REQUIREMENTS

* Generate using C# backend (string builder or HTML template)
* Must produce **ONE HTML body**
* Do NOT split into multiple templates or emails
* Ensure a single container wrapper (one main `<div>`)
* Use consistent styling across all sections
* No repeated titles like "Weekly Report" again

---

## OUTPUT

Return:

* Fixed HTML email template
* Updated C# method that generates ONE full report body
* Ensure everything renders in one flow

---

## STRICT RULES

* No Gemini
* No AI APIs
* No multiple emails
* No separate report blocks

Everything must be generated and sent as **ONE report, ONE email, ONE layout**
