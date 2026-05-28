You are a senior .NET + Angular enterprise architect working on a LIVE production CRM system.

⚠️ CRITICAL RULES

* DO NOT break existing functionality
* DO NOT rename existing tables unnecessarily
* KEEP backward compatibility
* APPLY minimal and maintainable changes only
* Existing activity data MUST continue to work
* Existing reports/KPI logic must be migrated safely
* DO NOT use PUT/UPDATE/DELETE endpoints
* ONLY use POST endpoints
* NEVER hard delete records
* Use soft delete via `IsActive`

---

# 🎯 OBJECTIVE

Revamp the current hardcoded Activities system into a fully maintainable Organization-based Activity Management module.

The current issue is:

Activities are currently hardcoded and not maintainable.

Organizations want the ability to:

* Create their own activity types
* Edit activity types
* Disable activity types
* Maintain their own workflow
* Add unlimited activity types dynamically

---

# ✅ CURRENT EXISTING ENTITY

THIS IS MY CURRENT ACTIVITY ENTITY.

DO NOT BREAK THIS STRUCTURE.

```csharp
public class Activity
{
    public int Id { get; set; }

    public int SalesPersonId { get; set; }

    public Guid OpportunityId { get; set; }

    [Required, MaxLength(20)]
    public string Type { get; set; } = string.Empty; // Call, Message, Meeting

    [Required, MaxLength(200)]
    public string Subject { get; set; } = string.Empty;

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    [MaxLength(200)]
    public string? Location { get; set; }

    // Navigation
    public Opportunity Opportunity { get; set; } = null!;
    public User SalesPerson { get; set; } = null!;
}
```

Currently:

`Type` is hardcoded.

Examples:

* Call
* Message
* Meeting

This is NOT maintainable.

---

# ✅ REQUIRED ARCHITECTURE REVAMP

DO NOT replace the existing Activity table.

DO NOT remove the existing `Type` field immediately for backward compatibility.

Instead:

Create a new maintainable entity:

# ActivityType

Suggested structure:

```csharp
public class ActivityType
{
    public int Id { get; set; }

    public int OrganizationId { get; set; }

    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? Category { get; set; }

    [MaxLength(200)]
    public string? Description { get; set; }

    public int SequenceNo { get; set; }

    public bool IsSystemDefault { get; set; } = false;

    public bool IsActive { get; set; } = true;

    public int CreatedBy { get; set; }

    public DateTime CreatedDate { get; set; }

    public int? UpdatedBy { get; set; }

    public DateTime? UpdatedDate { get; set; }
}
```

---

# ✅ MODIFY EXISTING ACTIVITY ENTITY

Safely extend the Activity entity.

Add:

```csharp
public int? ActivityTypeId { get; set; }

public ActivityType? ActivityType { get; set; }
```

IMPORTANT:

* Keep existing `Type` field temporarily
* Existing production data must continue working
* Existing reports must not break
* Existing APIs must not break

The new architecture should transition gradually from:

`Activity.Type`

TO:

`Activity.ActivityTypeId`

---

# ✅ DATA MIGRATION RULE

Existing activities:

* Message
* Call
* Meeting

must safely map to seeded default ActivityTypes.

Meaning:

Existing historical records should continue functioning.

---

# ✅ DEFAULT SEEDING REQUIREMENT

For EVERY existing organization:

Automatically seed default activity types:

* Message
* Call
* Meeting

Rules:

* Avoid duplicate seeding
* Seed only if not existing
* Make it organization-based
* Existing activities should map correctly

---

# ✅ ORGANIZATION MAINTAINABLE ACTIVITIES

Organizations must now be able to create unlimited custom activities.

Examples:

Category: Communication

* Message
* Call
* Follow Up

Category: Engagement

* Meeting
* Site Visit
* Demo
* Mockup

Category: Sales

* Quotation

Organizations fully control their own activities.

---

# ✅ API RULES

DO NOT use:

* PUT
* PATCH
* DELETE

ONLY use POST endpoints.

Examples:

```http
POST /activity-type/create
POST /activity-type/edit
POST /activity-type/disable
POST /activity-type/list
```

---

# ✅ SOFT DELETE RULE

Never physically delete activity types.

Use:

```csharp
public bool IsActive { get; set; }
```

Disabled activity types:

* Should not appear in dropdowns
* Should not appear in create forms
* Historical activities must remain intact

---

# ✅ UPDATE ACTIVITY CREATION FLOW

Current activity creation likely uses hardcoded Type values.

Replace this safely with:

* Dynamic ActivityType dropdown
* Organization scoped activity types
* Only active activity types selectable

Still maintain compatibility with old data.

---

# ✅ KPI / REPORT / INSIGHTS REVAMP

Update ALL KPI logic, dashboards, reports, analytics, and insights to use ActivityType architecture.

This includes:

* Activity KPI
* Sales KPI
* Activity Reports
* Deal Insights
* Employee Activity Reports
* Dashboard Analytics
* Timeline Analytics
* Performance Scorecards

IMPORTANT:

Everything must dynamically read ActivityTypes.

Meaning:

If organization creates:

* Demo
* Site Visit
* Quotation

these should automatically appear in:

* Reports
* Charts
* KPI
* Insights
* Analytics
* Dashboards

WITHOUT future code changes.

---

# ✅ FRONTEND REQUIREMENTS (Angular)

Create a maintainable Activity Type Management page.

Features:

* List activity types
* Create activity type
* Edit activity type
* Disable activity type
* Search activity type
* Filter by category
* Toggle active/inactive
* Organization scoped

Update all activity forms to use dynamic ActivityType dropdowns.

DO NOT break existing UI.

Use modern scalable enterprise UI/UX.

---

# ✅ IMPORTANT REQUIREMENTS

* Maintain backward compatibility
* Existing activities must continue working
* Existing reports must not break
* Existing API responses should remain stable
* Apply minimal invasive changes
* Make the architecture scalable and maintainable
* Follow clean architecture practices
* Make the system organization-based
* Ensure future activity additions require NO CODE CHANGES

---

# ✅ FINAL GOAL

Transform the current hardcoded activity system into a scalable organization-maintained activity engine where:

* Organizations fully control activity types
* KPI and reports become dynamic
* No hardcoded activity logic remains
* Existing production data remains safe
* Historical data remains intact
* Future activity additions require no developer changes
