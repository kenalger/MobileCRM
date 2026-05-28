You are a senior .NET backend architect working on a LIVE production CRM system.

⚠️ CRITICAL RULES:

* DO NOT break existing functionality
* DO NOT modify existing core logic unnecessarily
* DO NOT rename existing entities/tables
* ADD this as a NON-BREAKING feature
* KEEP backward compatibility
* APPLY minimal, incremental changes only

---

## 🎯 OBJECTIVE

Implement a **History Tracking System** for:

1. Deals (Opportunities)
2. Activities
3. Sales Stage changes

This history feature will be displayed as:

👉 **"Movement of Sales Representative"**

Then integrate this into:

* Insights (analytics)
* Weekly Email Report (Vant Statistical Report)

Also extend the weekly report with:

1. **Inactive Deals — Top 3 per Sales Representative**
2. **Oldest Deals — Top 3 with Movement Tracking (variance color)**

---

## ✅ STEP 1: CREATE HISTORY ENTITY

```csharp
public class OpportunityHistory
{
    public Guid Id { get; set; }

    public Guid OpportunityId { get; set; }
    public int OrganizationId { get; set; }

    public string Type { get; set; } = string.Empty;
    // "DealCreated", "DealUpdated", "StageChanged", "ActivityAdded"

    public string? OldValue { get; set; }
    public string? NewValue { get; set; }

    public int? ChangedByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Opportunity Opportunity { get; set; } = null!;
}
```

---

## ✅ STEP 2: DBCONTEXT CONFIG

```csharp
modelBuilder.Entity<OpportunityHistory>()
    .HasOne(h => h.Opportunity)
    .WithMany()
    .HasForeignKey(h => h.OpportunityId)
    .OnDelete(DeleteBehavior.Cascade);
```

---

## ✅ STEP 3: TRACK EVENTS (NON-BREAKING)

Deal Created:

```csharp
AddHistory("DealCreated", null, opportunity.Name);
```

Deal Updated:

```csharp
AddHistory("DealUpdated", oldValue, newValue);
```

Sales Stage Changed:

```csharp
AddHistory("StageChanged", oldStageId.ToString(), newStageId.ToString());
```

Activity Added:

```csharp
AddHistory("ActivityAdded", null, activity.Type);
```

---

## ✅ STEP 4: HELPER METHOD

```csharp
private void AddHistory(string type, string? oldValue, string? newValue)
{
    _context.OpportunityHistories.Add(new OpportunityHistory
    {
        OpportunityId = opportunity.Id,
        OrganizationId = opportunity.OrganizationId,
        Type = type,
        OldValue = oldValue,
        NewValue = newValue,
        ChangedByUserId = currentUserId,
        CreatedAtUtc = DateTime.UtcNow
    });
}
```

---

## ✅ STEP 5: DISPLAY NAMING

👉 Always display as:

**"Movement of Sales Representative"**

DO NOT expose internal table name.

---

## ✅ STEP 6: INSIGHTS INTEGRATION

Extend existing insights:

* Movement of Sales Representative = total history count
* Stage Movements = count(Type == "StageChanged")
* Activities Logged = count(Type == "ActivityAdded")

---

## ✅ STEP 7: WEEKLY REPORT — BASE METRICS

```csharp
var history = _context.OpportunityHistories
    .Where(h => h.OrganizationId == orgId &&
                h.CreatedAtUtc >= start &&
                h.CreatedAtUtc <= end);

var movementCount = history.Count();
var stageChanges = history.Count(h => h.Type == "StageChanged");
```

---

## ✅ STEP 8: INACTIVE DEALS — TOP 3 PER SALES REP

Definition:

* Status != "Won"
* Status != "Lost"
* No recent movement (no history in range)

```csharp
var inactiveDeals = _context.Opportunities
    .Where(o => o.Status != "Won" && o.Status != "Lost")
    .Where(o => !_context.OpportunityHistories
        .Any(h => h.OpportunityId == o.Id &&
                  h.CreatedAtUtc >= start &&
                  h.CreatedAtUtc <= end))
    .GroupBy(o => o.OwnerUserId)
    .Select(g => new
    {
        OwnerId = g.Key,
        Deals = g.OrderByDescending(o => o.Amount).Take(3)
    });
```

---

## ✅ STEP 9: LAST MOVEMENT PER DEAL

```csharp
var lastMovement = _context.OpportunityHistories
    .Where(h => h.OpportunityId == o.Id)
    .OrderByDescending(h => h.CreatedAtUtc)
    .Select(h => h.CreatedAtUtc)
    .FirstOrDefault();
```

If null → display "—"

---

## ✅ STEP 10: OLDEST DEALS — TOP 3

```csharp
var oldestDeals = _context.Opportunities
    .Where(o => o.Status != "Won" && o.Status != "Lost")
    .OrderBy(o => o.CreatedAtUtc)
    .Take(3);
```

---

## ✅ STEP 11: MOVEMENT VARIANCE

```csharp
var lastMovementDate = lastMovement ?? o.CreatedAtUtc;
var daysSinceMovement = (DateTime.UtcNow - lastMovementDate).Days;
```

---

## ✅ STEP 12: EMAIL COLOR RULES

* > 7 days → RED (bad)
* ≤ 7 days → GREEN (good)

```html
<span style="color:#F7782A; font-weight:bold;">9 days</span>
<span style="color:#5BBB6A; font-weight:bold;">3 days</span>
```

---

## ✅ STEP 13: EMAIL UI ADDITION

### Add Sections:

---

### 🔹 Movement Metrics

[Movement Count]
Movement of Sales Representative

[Stage Changes]
Stage Movements

---

### 🔹 Inactive Deals — Top 3 per Sales Representative

Format:

Rep Name

Deal | Value | Created | Last Activity

---

### 🔹 Oldest Deals — Needs Attention

Deal | Created | Latest Movement | Variance

Example:

Deal A | Apr 22 | May 01 | 🔴 9 days
Deal B | Apr 25 | May 03 | 🟢 2 days

---

## ✅ STEP 14: SAFE DEPLOYMENT

1. Deploy new table
2. Start logging immediately
3. No data migration needed
4. Reports populate over time

---

## 🚫 DO NOT:

* Rename Opportunity
* Break APIs
* Remove existing logic
* Overhaul UI

---

## ✅ OUTPUT REQUIRED:

1. OpportunityHistory entity
2. DbContext config
3. Tracking logic
4. Insights update
5. Weekly report queries
6. Email HTML additions

---

Focus on SAFE, NON-BREAKING, PRODUCTION-READY implementation.

---

## STATUS

* [x] STEP 1 — `OpportunityHistory` entity — **completed**
* [x] STEP 2 — DbContext config + EF migration `AddOpportunityHistory` — **completed**
* [x] STEP 3 — Track DealCreated / DealUpdated / StageChanged from `OpportunityService` — **completed**
* [x] STEP 4 — `AddHistory` helper centralized inside the service — **completed**
* [x] STEP 5 — UI label "Movement of Sales Representative" used everywhere — **completed**
* [x] STEP 6 — Insights extended (`MovementOfSalesRepresentative`, `StageMovements`, `ActivitiesLogged`) — **completed**
* [x] STEP 7 — Weekly report base metrics (`MovementCount`, `StageChanges`) — **completed**
* [x] STEP 8 — Inactive Deals filter switched to history-based "no movement in window" — **completed**
* [x] STEP 9 — Last movement per deal computed from `OpportunityHistory` — **completed**
* [x] STEP 10 — Oldest Open Deals — top 3 — **completed**
* [x] STEP 11 — Movement variance (`DaysSinceMovement`) — **completed**
* [x] STEP 12 — Email color rules (red > 7 days, green ≤ 7 days) — **completed**
* [x] STEP 13 — Email UI sections (Movement Metrics row, Oldest Deals "Needs Attention") — **completed**
* [x] STEP 14 — Safe deployment: append-only entity, migration only adds a new table, no data migration — **completed**
* [x] Web + mobile frontends render Movement metrics and Oldest Deals — **completed**
* [x] Web + mobile **Insights** screens render Movement of Sales Representative, Stage Movements, Activities Logged — **completed**

ActivityAdded events are also tracked from `ActivityService` so every logged activity contributes to "Movement of Sales Representative".

---

### Follow-up: merge Oldest Deals into Inactive Deals + exclude admin owners

* Removed the standalone `OldestDealReport` DTO and the separate "Oldest Deals — Needs Attention" section.
* `InactiveDealReport` now carries `LastMovementDate` and `DaysSinceMovement`, so movement variance is rendered inline in the existing Inactive Deals tables.
* `BuildInactiveDealsReport` filters by `salesRepIds` (admins / co-admins are excluded from per-rep reports), and orders by `DaysSinceMovement` desc → `Value` desc, top 3 per rep.
* Email Section 03 was removed; the Inactive Deals tables now include `Latest Movement` + `Variance` (red &gt; 7 days, green &le; 7 days).
* Web and mobile dropped the "Oldest Deals" tab and folded the variance badge into the existing inactive deals views.
