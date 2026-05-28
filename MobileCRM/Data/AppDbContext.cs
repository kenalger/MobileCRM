using Microsoft.EntityFrameworkCore;
using MobileCRM.Models;

namespace MobileCRM.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Person> Persons => Set<Person>();
    public DbSet<Opportunity> Opportunities => Set<Opportunity>();
    public DbSet<OpportunityItem> OpportunityItems => Set<OpportunityItem>();
    public DbSet<OrganizationMember> OrganizationMembers => Set<OrganizationMember>();
    public DbSet<Source> Sources => Set<Source>();
    public DbSet<SalesStage> SalesStages => Set<SalesStage>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<ActivityType> ActivityTypes => Set<ActivityType>();
    public DbSet<Task_Itinerary> TaskItineraries => Set<Task_Itinerary>();
    public DbSet<Itinerary> Itineraries => Set<Itinerary>();
    public DbSet<TaskRelationItinerary> TaskRelationItineraries => Set<TaskRelationItinerary>();
    public DbSet<ProspectReassignmentHistory> ProspectReassignmentHistories => Set<ProspectReassignmentHistory>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<DevicePushToken> DevicePushTokens => Set<DevicePushToken>();
    public DbSet<ActivityKpi> ActivityKpis => Set<ActivityKpi>();
    public DbSet<OpportunityHistory> OpportunityHistories => Set<OpportunityHistory>();
    public DbSet<AccountEnableRequest> AccountEnableRequests => Set<AccountEnableRequest>();
    public DbSet<UserTermsAcceptance> UserTermsAcceptances => Set<UserTermsAcceptance>();
    public DbSet<ActivityAttachment> ActivityAttachments => Set<ActivityAttachment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ── Organization ──
        modelBuilder.Entity<Organization>(entity =>
        {
            entity.HasIndex(o => o.InviteCode).IsUnique();
            entity.Property(o => o.InviteCode).HasMaxLength(8);
            entity.Property(o => o.BusinessType).HasMaxLength(20).HasDefaultValue("Trading");
            // OrganizationType is nullable on purpose — existing production
            // orgs need the admin to intentionally pick GENERAL/REALTY via
            // the setup popup. No default is applied.
            entity.Property(o => o.OrganizationType).HasMaxLength(20);
        });

        // ── User ──
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasIndex(u => u.Email).IsUnique();
            // Indexed lookup for the disabled-account filter that runs on
            // every team listing / sales-rep query.
            entity.HasIndex(u => u.IsDisabled);
            // Filtered unique index — only enforced for rows that have been
            // linked to a Paylalo auth.users row. Null is the "not yet linked"
            // state and many of those can exist at once.
            entity.HasIndex(u => u.AuthSub)
                .IsUnique()
                .HasFilter("\"AuthSub\" IS NOT NULL");
        });

        // ── AccountEnableRequest ──
        // One row per re-enable attempt. The service marks all prior rows for
        // a user as IsUsed=true before inserting a new one (only the latest
        // unused, non-expired row is valid).
        modelBuilder.Entity<AccountEnableRequest>(entity =>
        {
            entity.HasIndex(r => new { r.UserId, r.IsUsed });

            entity.HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── OrganizationMember ──
        modelBuilder.Entity<OrganizationMember>(entity =>
        {
            entity.HasIndex(m => new { m.UserId, m.OrganizationId }).IsUnique();

            entity.Property(m => m.Role).HasMaxLength(20);

            entity.HasOne(m => m.User)
                .WithMany(u => u.OrganizationMemberships)
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(m => m.Organization)
                .WithMany(o => o.Members)
                .HasForeignKey(m => m.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── Person ──
        modelBuilder.Entity<Person>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.HasIndex(p => new { p.OrganizationId, p.CreatedAtUtc });
            entity.HasIndex(p => new { p.OrganizationId, p.Email });

            entity.Property(p => p.Status).HasMaxLength(20);

            entity.HasOne(p => p.Organization).WithMany()
                .HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Restrict);

            // OwnerUserId is nullable — unowned contacts (released to the org)
            // have a null FK. SetNull-on-delete keeps surviving rows valid if
            // the owning user is ever hard-deleted.
            entity.HasOne(p => p.OwnerUser).WithMany()
                .HasForeignKey(p => p.OwnerUserId).OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(p => p.Source).WithMany()
                .HasForeignKey(p => p.SourceId).OnDelete(DeleteBehavior.SetNull);
        });

        // ── Opportunity ──
        modelBuilder.Entity<Opportunity>(entity =>
        {
        
            entity.HasKey(d => d.Id);
            entity.HasIndex(d => new { d.OrganizationId, d.Status, d.CreatedAtUtc });
            // Powers the "Released" tab — released deals are queried with
            // (OrgId == X && IsReleased == true) so this composite index keeps
            // that fast even as the deals table grows.
            entity.HasIndex(d => new { d.OrganizationId, d.IsReleased });
            entity.Property(d => d.Status).HasMaxLength(10);
            entity.Property(d => d.Amount).HasPrecision(18, 2);

            entity.HasOne(d => d.Organization).WithMany()
                .HasForeignKey(d => d.OrganizationId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.OwnerUser).WithMany()
                .HasForeignKey(d => d.OwnerUserId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.SalesStageNav).WithMany()
                .HasForeignKey(d => d.SalesStageId).OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(d => d.Person).WithMany()
                .HasForeignKey(d => d.PersonId).OnDelete(DeleteBehavior.SetNull);
        });

        // ── OpportunityHistory ──
        // Append-only "Movement of Sales Representative" audit trail.
        modelBuilder.Entity<OpportunityHistory>(entity =>
        {
            entity.HasKey(h => h.Id);
            entity.HasIndex(h => new { h.OrganizationId, h.CreatedAtUtc });
            entity.HasIndex(h => new { h.OpportunityId, h.CreatedAtUtc });
            entity.HasIndex(h => h.Type);

            entity.Property(h => h.Type).HasMaxLength(40);
            entity.Property(h => h.OldValue).HasMaxLength(500);
            entity.Property(h => h.NewValue).HasMaxLength(500);

            entity.HasOne(h => h.Opportunity)
                .WithMany()
                .HasForeignKey(h => h.OpportunityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── OpportunityItem ──
        modelBuilder.Entity<OpportunityItem>(entity =>
        {
            entity.HasKey(i => i.Id);
            entity.HasIndex(i => i.OpportunityId);

            entity.Property(i => i.ItemName).HasMaxLength(200);
            entity.Property(i => i.Quantity).HasPrecision(18, 2);
            entity.Property(i => i.Price).HasPrecision(18, 2);

            entity.HasOne(i => i.Opportunity)
                .WithMany(o => o.OpportunityItems)
                .HasForeignKey(i => i.OpportunityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── Source ──
        modelBuilder.Entity<Source>(entity =>
        {
            entity.HasKey(s => s.Id);
            entity.HasIndex(s => new { s.OrganizationId, s.Name }).IsUnique();

            entity.HasOne(s => s.Organization).WithMany()
                .HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        });

        // ── SalesStage ──
        modelBuilder.Entity<SalesStage>(entity =>
        {
            entity.HasKey(s => s.Id);
            entity.HasIndex(s => new { s.OrganizationId, s.Name }).IsUnique();

            entity.HasOne(s => s.Organization).WithMany()
                .HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        });

        // ── Activity ──
        modelBuilder.Entity<Activity>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.HasIndex(a => new { a.OpportunityId, a.Timestamp });
            entity.HasIndex(a => a.ActivityTypeId);

            entity.Property(a => a.OpportunityId).HasColumnName("DealId");

            entity.HasOne(a => a.Opportunity).WithMany()
                .HasForeignKey(a => a.OpportunityId).OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(a => a.SalesPerson).WithMany()
                .HasForeignKey(a => a.SalesPersonId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(a => a.ActivityType).WithMany()
                .HasForeignKey(a => a.ActivityTypeId).OnDelete(DeleteBehavior.SetNull);
        });

        // ── ActivityAttachment ──
        // Cascades from Activity so deleting an activity removes its files'
        // metadata too. (The actual blobs in Supabase Storage are pruned by a
        // separate cleanup job.)
        modelBuilder.Entity<ActivityAttachment>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.HasIndex(a => new { a.ActivityId, a.UploadedAt });

            entity.HasOne(a => a.Activity)
                .WithMany(a => a.Attachments)
                .HasForeignKey(a => a.ActivityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── ActivityType ──
        // Organization-scoped, soft-deletable catalog of activity types.
        modelBuilder.Entity<ActivityType>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.HasIndex(a => new { a.OrganizationId, a.Name }).IsUnique();
            entity.HasIndex(a => new { a.OrganizationId, a.IsActive });
            // Filtered unique index on (OrganizationId, Code) — only enforced
            // for rows that actually carry a Code (system defaults). Lets
            // user-created rows skip the slug entirely.
            entity.HasIndex(a => new { a.OrganizationId, a.Code })
                .IsUnique()
                .HasFilter("\"Code\" IS NOT NULL");

            entity.HasOne(a => a.Organization).WithMany()
                .HasForeignKey(a => a.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        });

        // ── Itinerary ──
        modelBuilder.Entity<Itinerary>(entity =>
        {
            entity.HasKey(i => i.Id);
            entity.HasIndex(i => new { i.OrganizationId, i.OwnerUserId, i.Status });

            entity.Property(i => i.Title).HasMaxLength(200);
            entity.Property(i => i.Description).HasMaxLength(500);
            entity.Property(i => i.Status).HasMaxLength(20);
        });

        // ── Task_Itinerary ──
        modelBuilder.Entity<Task_Itinerary>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.HasIndex(t => new { t.OrganizationId, t.OwnerUserId, t.Status });
            entity.HasIndex(t => new { t.CreatedByUserId, t.Status });

            entity.Property(t => t.Description).HasMaxLength(500);
            entity.Property(t => t.Status).HasMaxLength(20);
            entity.Property(t => t.Priority).HasMaxLength(20);
        });

        // ── TaskRelationItinerary ──
        modelBuilder.Entity<TaskRelationItinerary>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.HasIndex(r => r.ItineraryId);
            entity.HasIndex(r => r.TaskId);

            entity.HasOne<Itinerary>()
                .WithMany()
                .HasForeignKey(r => r.ItineraryId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne<Task_Itinerary>()
                .WithMany()
                .HasForeignKey(r => r.TaskId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── DevicePushToken ──
        modelBuilder.Entity<DevicePushToken>(entity =>
        {
            entity.HasKey(d => d.Id);
            entity.HasIndex(d => new { d.UserId, d.Token }).IsUnique();

            entity.Property(d => d.Token).HasMaxLength(200);
            entity.Property(d => d.Platform).HasMaxLength(20);

            entity.HasOne(d => d.User).WithMany()
                .HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(d => d.Organization).WithMany()
                .HasForeignKey(d => d.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        });

        // ── Notification ──
        modelBuilder.Entity<Notification>(entity =>
        {
            entity.HasKey(n => n.Id);
            entity.HasIndex(n => new { n.UserId, n.OrganizationId, n.IsRead });
            entity.HasIndex(n => new { n.UserId, n.OrganizationId, n.ProspectId, n.Type, n.NotificationDateUtc })
                .IsUnique();

            entity.Property(n => n.Type).HasMaxLength(30);
            entity.Property(n => n.Message).HasMaxLength(500);

            entity.HasOne(n => n.User).WithMany()
                .HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(n => n.Organization).WithMany()
                .HasForeignKey(n => n.OrganizationId).OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(n => n.Prospect).WithMany()
                .HasForeignKey(n => n.ProspectId).OnDelete(DeleteBehavior.Cascade);
        });

        // ── ActivityKpi ──
        modelBuilder.Entity<ActivityKpi>(entity =>
        {
            entity.HasKey(k => k.Id);
            entity.HasIndex(k => new { k.OrganizationId, k.SalesUserId, k.IsDisabled });
            entity.HasIndex(k => new { k.OrganizationId, k.SalesUserId, k.ActivityTypeName });
            entity.HasIndex(k => k.ActivityTypeId);

            entity.Property(k => k.ActivityTypeName).HasMaxLength(20);

            entity.HasOne(k => k.SalesUser).WithMany()
                .HasForeignKey(k => k.SalesUserId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(k => k.AssignedByUser).WithMany()
                .HasForeignKey(k => k.AssignedByUserId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(k => k.Organization).WithMany()
                .HasForeignKey(k => k.OrganizationId).OnDelete(DeleteBehavior.Cascade);

            // ActivityKpi → ActivityType. SetNull on delete keeps the row alive
            // (we never hard-delete activity types, but defensive is correct).
            entity.HasOne(k => k.ActivityType).WithMany()
                .HasForeignKey(k => k.ActivityTypeId).OnDelete(DeleteBehavior.SetNull);
        });

        // ── UserTermsAcceptance ──
        // Append-only log of T&C acceptances per user/version. Latest row per
        // user determines whether they need to re-accept the current version.
        modelBuilder.Entity<UserTermsAcceptance>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.HasIndex(t => new { t.UserId, t.AcceptedVersion }).IsUnique();
            entity.HasIndex(t => new { t.UserId, t.AcceptedDate });

            entity.HasOne(t => t.User)
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── ProspectReassignmentHistory ──
        modelBuilder.Entity<ProspectReassignmentHistory>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.HasIndex(r => new { r.OpportunityId, r.ReassignedAtUtc });

            entity.HasOne(r => r.Opportunity).WithMany()
                .HasForeignKey(r => r.OpportunityId).OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.FromUser).WithMany()
                .HasForeignKey(r => r.FromUserId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.ToUser).WithMany()
                .HasForeignKey(r => r.ToUserId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.ReassignedByUser).WithMany()
                .HasForeignKey(r => r.ReassignedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
