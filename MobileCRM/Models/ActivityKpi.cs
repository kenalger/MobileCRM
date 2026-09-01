using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MobileCRM.Models
{
    public class ActivityKpi
    {
        public int Id { get; set; }

        // Legacy string column (kept for backward compat; DB column name is "ActivityType").
        // New rows always also set ActivityTypeId so that renaming an ActivityType
        // propagates to KPI displays without having to mass-update legacy rows.
        // Length matches ActivityType.Name (100) so any org-defined type name
        // can be copied here without overflowing the column.
        [Required, MaxLength(100)]
        [Column("ActivityType")]
        public string ActivityTypeName { get; set; } = string.Empty;

        // FK to the organization-defined ActivityType. Nullable for historical rows
        // until backfilled.
        public int? ActivityTypeId { get; set; }

        public int TargetActivityCount { get; set; }

        // Sales user that has been assigned this KPI target
        public int SalesUserId { get; set; }

        public int OrganizationId { get; set; }

        // Admin/CoAdmin who created this KPI assignment
        public int AssignedByUserId { get; set; }

        public bool IsDisabled { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        // Navigation
        public User? SalesUser { get; set; }
        public User? AssignedByUser { get; set; }
        public Organization? Organization { get; set; }
        public ActivityType? ActivityType { get; set; }
    }
}
