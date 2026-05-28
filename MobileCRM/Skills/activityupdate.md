You are a senior .NET backend architect and Angular frontend engineer working on a LIVE production CRM system.

⚠️ CRITICAL RULES

* DO NOT break existing functionality
* DO NOT remove legacy support
* DO NOT rename existing tables/entities unnecessarily
* KEEP backward compatibility
* APPLY minimal, scalable, production-safe changes
* Existing activity records must continue working
* Existing APIs should remain compatible unless explicitly required

---

# 🎯 OBJECTIVE

Enhance the existing Activity system to support:

1. Activity image uploads
2. Supabase Blob/Storage integration
3. Better activity type handling
4. Optional Subject field
5. Proper default activity type update behavior
6. Cleaner scalable architecture

---

# EXISTING ENTITY

```csharp
public class Activity
{
    public int Id { get; set; }

    public int SalesPersonId { get; set; }

    public Guid OpportunityId { get; set; }

    [Required, MaxLength(20)]
    public string Type { get; set; } = string.Empty; // Call, Message, Meeting (legacy — kept for backward compat)

    // New maintainable activity type reference. Nullable while legacy Type column is still in use.
    public int? ActivityTypeId { get; set; }

    [Required, MaxLength(200)]
    public string Subject { get; set; } = string.Empty;

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    [MaxLength(200)]
    public string? Location { get; set; }

    // Navigation
    public Opportunity Opportunity { get; set; } = null!;
    public User SalesPerson { get; set; } = null!;
    public ActivityType? ActivityType { get; set; }
}
```

---

# ✅ FEATURE REQUIREMENTS

## 1. Activity Image Upload Support

Users must be able to upload multiple images when creating an activity.

Requirements:

* Store images in Supabase Storage (Blob Storage)
* Save uploaded image metadata in database
* Images must be linked to Activity
* Allow multiple images per activity
* Support future expansion for videos/files
* Must work for both mobile and web

Create proper scalable entities such as:

```csharp
ActivityAttachment
```

Suggested fields:

* Id
* ActivityId
* FileName
* FileUrl
* FileType
* FileSize
* UploadedAt
* UploadedBy

Requirements:

* Use proper foreign keys
* Use cascade-safe behavior
* Do not store binary in SQL database
* Store only URLs/metadata in SQL
* Generate clean upload folder structure

Example:

```plaintext
activities/{activityId}/filename.jpg
```

---

# 2. Subject Should Be Optional

Currently:

```csharp
[Required]
public string Subject
```

NEW REQUIREMENT:

* Subject should become optional
* User selects Activity Type first
* Activity can be saved without Subject
* Frontend validation must be updated
* Backend DTO validation must be updated

Examples:

✅ User uploads photo + selects “Meeting”
✅ User creates “Call”
✅ User logs “Site Visit” with only image

WITHOUT requiring Subject.

---

# 3. Fix Activity Type Default Setup Logic

CURRENT PROBLEM:

Editing default activity types creates DUPLICATE records instead of UPDATING existing records.

Example broken behavior:

OLD:

* Message
* Call
* Meeting

User edits:

* “Message” → “Message/Call/FFup”

SYSTEM CURRENTLY:
❌ Creates NEW record
❌ Leaves old default active/inactive
❌ Causes duplicate defaults
❌ Pollutes data

---

# ✅ REQUIRED FIX

When editing an existing default ActivityType:

* UPDATE existing record
* DO NOT create new record
* Preserve existing IDs
* Preserve activity relationships
* Preserve references from Activities
* Existing activities must continue working

---

# 4. Improve Activity Type Architecture

Current default setup:

```plaintext
Message
Communication
Default
Inactive

Message/Call/FFup
Communication
Default

Call
Communication
Default
Inactive

Meeting/ Site Visit
Engagement
Default

Meeting
Engagement
Default
Inactive

Quotation
Engagement
Default
```

This structure is messy and creates duplicates.

---

# REQUIRED IMPROVEMENTS

Create proper rules:

## Default Seed Logic

* Seed defaults ONLY if they do not exist
* Use stable unique keys/slugs
* Do not reseed duplicates
* Editing names should update existing rows

Example:

```plaintext
message
call
meeting
quotation
site-visit
```

Use:

```csharp
Code
Slug
SystemName
```

instead of relying only on display Name.

---

# 5. Backward Compatibility

Legacy field:

```csharp
public string Type
```

must remain temporarily.

But new logic should primarily use:

```csharp
ActivityTypeId
```

Requirements:

* Existing activities continue working
* Existing reports do not break
* Existing APIs continue functioning
* Legacy Type field may auto-sync from ActivityType.Name

---

# 6. Frontend Requirements (Angular)

Improve Create Activity UI:

## Activity Creation Flow

1. Select Activity Type
2. Optional Subject
3. Upload Images
4. Add Location
5. Save Activity

Requirements:

* Mobile friendly
* Drag/drop upload
* Image preview
* Upload progress
* Multiple image support
* Clean UX
* Prevent duplicate submissions

---

# 7. API Requirements

Create scalable endpoints:

## Upload Attachment

```http
POST /activities/{id}/attachments
```

## Create Activity

```http
POST /activities
```

## Get Activity With Attachments

```http
GET /activities/{id}
```

Include:

* attachments
* activity type
* salesperson
* timestamps

---

# 8. Database Migration Requirements

Create proper EF Core migrations:

* ActivityAttachment table
* Nullable Subject
* Proper indexes
* Foreign keys
* Soft-delete safe behavior

DO NOT:

* Break existing data
* Remove old Type column
* Delete old activity records

---

# 9. Expected Deliverables

Provide:

✅ Updated entities
✅ DTOs
✅ EF Core configurations
✅ Migration code
✅ Supabase upload service
✅ Controller updates
✅ Angular UI changes
✅ Upload flow
✅ Validation fixes
✅ Seed logic fixes
✅ Activity type update fixes
✅ Best practices for scalability

---

# IMPORTANT

This is a LIVE production CRM.

Your implementation must be:

* scalable
* maintainable
* backward compatible
* production safe
* migration safe
* future-proof

DO NOT create breaking changes.
