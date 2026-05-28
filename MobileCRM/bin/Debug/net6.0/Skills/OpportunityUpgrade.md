You are a senior .NET backend architect working on a LIVE production system.

⚠️ CRITICAL RULES:

* DO NOT rename "Opportunity"
* DO NOT change table names
* DO NOT break existing functionality
* KEEP backward compatibility
* APPLY minimal, safe, incremental changes only

---

## 🎯 OBJECTIVE

Implement BUSINESS-TYPE-AWARE logic for Opportunities:

* REALTY → ONLY 1 ITEM allowed
* TRADING → MULTIPLE ITEMS allowed

The system is already running, so this must be implemented safely.

---

## ✅ CURRENT STATE

Opportunity currently has:

```csharp
public string Item { get; set; }
```

This only supports SINGLE item.

---

## ✅ STEP 1: ADD SUPPORT FOR MULTIPLE ITEMS (NON-BREAKING)

DO NOT remove the existing `Item` field.

Add:

```csharp
public ICollection<OpportunityItem> OpportunityItems { get; set; } = new List<OpportunityItem>();
```

---

## ✅ STEP 2: CREATE NEW ENTITY

```csharp
public class OpportunityItem
{
    public Guid Id { get; set; }
    public Guid OpportunityId { get; set; }

    [Required]
    public string ItemName { get; set; } = string.Empty;

    public decimal Quantity { get; set; }
    public decimal Price { get; set; }

    public Opportunity Opportunity { get; set; } = null!;
}
```

---

## ✅ STEP 3: DBCONTEXT CONFIG

```csharp
modelBuilder.Entity<OpportunityItem>()
    .HasOne(i => i.Opportunity)
    .WithMany(o => o.OpportunityItems)
    .HasForeignKey(i => i.OpportunityId)
    .OnDelete(DeleteBehavior.Cascade);
```

---

## ✅ STEP 4: BACKWARD COMPATIBILITY

* KEEP `Item` column

* When reading data:

  * If OpportunityItems is empty AND Item has value
    → treat it as SINGLE item

* When saving:

  * Always prioritize OpportunityItems
  * If only 1 item → optionally sync back to `Item`

---

## ✅ STEP 5: BUSINESS TYPE LOGIC

Assume Organization has:

```csharp
public string BusinessType { get; set; } // "Realty" or "Trading"
```

---

## ✅ STEP 6: ENFORCE RULES IN SERVICE LAYER

```csharp
if (organization.BusinessType == "Realty")
{
    if (opportunity.OpportunityItems.Count > 1)
        throw new Exception("Realty opportunities can only have one item.");

    if (opportunity.OpportunityItems.Count == 0 && string.IsNullOrEmpty(opportunity.Item))
        throw new Exception("Realty opportunity must have one item.");
}

if (organization.BusinessType == "Trading")
{
    if (opportunity.OpportunityItems.Count == 0 && string.IsNullOrEmpty(opportunity.Item))
        throw new Exception("Trading opportunity must have at least one item.");
}
```

---

## ✅ STEP 7: DTO UPDATE

```csharp
public class OpportunityDTO
{
    public Guid Id { get; set; }
    public string Name { get; set; }
    public decimal Amount { get; set; }

    public List<OpportunityItemDTO> Items { get; set; }
}
```

---

## ✅ STEP 8: FRONTEND (MINIMAL CHANGE)

* If Realty:

  * Show SINGLE item input only
  * Disable add/remove

* If Trading:

  * Allow multiple items (dynamic list)

---

## ✅ STEP 9: SAFE DEPLOYMENT PLAN

1. Deploy backend with new OpportunityItems
2. Keep using old Item for existing data
3. Gradually update frontend to use OpportunityItems
4. Later (optional): migrate Item → OpportunityItems fully

---

## 🚫 DO NOT:

* Remove existing Item field
* Break existing APIs
* Force immediate migration
* Put logic only in frontend

---

## ✅ OUTPUT REQUIRED:

1. Updated Opportunity entity
2. OpportunityItem entity
3. DbContext config
4. Service-layer validation
5. DTO update
6. Minimal frontend instructions

---

Focus on SAFE, NON-BREAKING, PRODUCTION-READY implementation.
