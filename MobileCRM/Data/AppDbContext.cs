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
    public DbSet<OrganizationConnection> OrganizationConnections => Set<OrganizationConnection>();
    public DbSet<ConnectionEvent> ConnectionEvents => Set<ConnectionEvent>();
    public DbSet<InventoryProject> InventoryProjects => Set<InventoryProject>();
    public DbSet<InventoryUnit> InventoryUnits => Set<InventoryUnit>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<ReservationPaymentTerms> ReservationPaymentTerms => Set<ReservationPaymentTerms>();
    public DbSet<ReservationStatusEvent> ReservationStatusEvents => Set<ReservationStatusEvent>();
    public DbSet<ReservationItem> ReservationItems => Set<ReservationItem>();
    public DbSet<MetaPageConnection> MetaPageConnections => Set<MetaPageConnection>();
    public DbSet<MetaConversation> MetaConversations => Set<MetaConversation>();
    public DbSet<MetaMessage> MetaMessages => Set<MetaMessage>();
    public DbSet<TradingCustomerLink> TradingCustomerLinks => Set<TradingCustomerLink>();
    public DbSet<SuperAdminAuditLog> SuperAdminAuditLogs => Set<SuperAdminAuditLog>();
    public DbSet<BackgroundJobHeartbeat> BackgroundJobHeartbeats => Set<BackgroundJobHeartbeat>();
    public DbSet<PlatformMaintenance> PlatformMaintenances => Set<PlatformMaintenance>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ── Organization ──
        modelBuilder.Entity<Organization>(entity =>
        {
            entity.HasIndex(o => o.InviteCode).IsUnique();
            entity.Property(o => o.InviteCode).HasMaxLength(8);
            // OrganizationType is nullable on purpose — existing production
            // orgs need the admin to intentionally pick GENERAL/REALTY/MANUFACTURING
            // via the setup popup. No default is applied.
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

            entity.Property(u => u.DisabledBySuperAdmin).HasDefaultValue(false);
            entity.Property(u => u.SuspensionReason).HasMaxLength(500);

            // No FK on DisabledByUserId — a self-referencing FK on Users
            // complicates cascade behavior for no benefit here. It is an
            // audit stamp, not a relationship.

            entity.Property(u => u.IsSuperAdmin).HasDefaultValue(false);
            entity.Property(u => u.LastLoginIp).HasMaxLength(64);
            // Backs the "dormant" / "never logged in" filters in the Super
            // Admin user table, which sort the whole table by this column.
            entity.HasIndex(u => u.LastSeenAtUtc);
            // Filtered index — a handful of rows out of the whole table.
            entity.HasIndex(u => u.IsSuperAdmin)
                .HasFilter("\"IsSuperAdmin\" = true");
        });

        // ── SuperAdminAuditLog ──
        // Append-only. No FK to Users on either actor or target: the log must
        // survive independently of the rows it references, and a cascade here
        // would let a user deletion erase its own audit trail.
        modelBuilder.Entity<SuperAdminAuditLog>(entity =>
        {
            // Plain b-tree — the audit feed always reads newest-first, and
            // Postgres scans a b-tree backwards just as efficiently. (An
            // explicit DESC index would need EF Core 7's IsDescending(); this
            // project is pinned to net6.)
            entity.HasIndex(l => l.CreatedAtUtc);
            entity.HasIndex(l => l.TargetUserId);
            entity.Property(l => l.Action).HasMaxLength(40);
            entity.Property(l => l.ActorEmail).HasMaxLength(256);
            entity.Property(l => l.TargetEmail).HasMaxLength(256);
            entity.Property(l => l.TargetOrganizationName).HasMaxLength(200);
            entity.Property(l => l.Reason).HasMaxLength(500);
            entity.Property(l => l.IpAddress).HasMaxLength(64);
        });

        // ── BackgroundJobHeartbeat ──
        // One row per worker, upserted each run. JobName is the natural key.
        modelBuilder.Entity<BackgroundJobHeartbeat>(entity =>
        {
            entity.HasIndex(h => h.JobName).IsUnique();
            entity.Property(h => h.JobName).HasMaxLength(64);
            entity.Property(h => h.LastStatus).HasMaxLength(20);
            entity.Property(h => h.LastError).HasMaxLength(2000);
        });

        // ── PlatformMaintenance ──
        // Single row (Id = 1), created on demand by the service.
        modelBuilder.Entity<PlatformMaintenance>(entity =>
        {
            entity.Property(m => m.Message).HasMaxLength(500);
            entity.Property(m => m.EnabledByEmail).HasMaxLength(256);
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
            // Returning-customer dedupe for Meta-sourced contacts (lookup by PSID).
            entity.HasIndex(p => new { p.OrganizationId, p.FacebookId });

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

            // Powers the Trading sales-order status sync, which scans for deals
            // that have been pushed to the ERP but not yet notified. Filtered so
            // the index only carries the handful of pushed deals rather than the
            // whole table. See TRADING_SO_STATUS_HANDOFF.md.
            entity.HasIndex(d => new { d.OrganizationId, d.TradingSalesOrderId })
                .HasFilter("\"TradingSalesOrderId\" IS NOT NULL");
            entity.Property(d => d.TradingSoApprovedStatus).HasMaxLength(20);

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

            // Tenant-scoped aggregates (activity summary, weekly report) now
            // filter on Activity.OrganizationId directly instead of joining
            // through Opportunity — an activity may have no deal.
            entity.HasIndex(a => new { a.OrganizationId, a.Timestamp });
            // KPI attainment: org + rep + window.
            entity.HasIndex(a => new { a.OrganizationId, a.SalesPersonId, a.Timestamp });
            // Contact timeline + the deal-view union of the contact's history.
            entity.HasIndex(a => new { a.PersonId, a.Timestamp });

            entity.Property(a => a.OpportunityId).HasColumnName("DealId");

            // An activity must hang off something. Both columns are nullable
            // (a contact activity has no deal; a deal may have no contact) but
            // "neither" is meaningless and would be invisible to every read.
            entity.HasCheckConstraint(
                "CK_Activities_DealOrPerson",
                "\"DealId\" IS NOT NULL OR \"PersonId\" IS NOT NULL");

            entity.HasOne(a => a.Organization).WithMany()
                .HasForeignKey(a => a.OrganizationId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(a => a.Opportunity).WithMany()
                .HasForeignKey(a => a.OpportunityId).OnDelete(DeleteBehavior.Cascade);

            // Mirrors Opportunity.PersonId — deleting a contact must not destroy
            // the activity history logged against it. Note the interaction with
            // CK_Activities_DealOrPerson: nulling PersonId on a CONTACT-ONLY
            // activity would leave the row hanging off nothing, so the check
            // constraint blocks that delete. Intentional — there is no contact
            // delete endpoint today, and losing pre-deal history silently would
            // be worse than a failed delete.
            entity.HasOne(a => a.Person).WithMany()
                .HasForeignKey(a => a.PersonId).OnDelete(DeleteBehavior.SetNull);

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

            entity.Property(k => k.ActivityTypeName).HasMaxLength(100);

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

        // ── OrganizationConnection ──
        // One row per local-org ↔ remote-org pairing. The composite uniqueness
        // index prevents an admin from creating two simultaneous pairings
        // pointing at the same remote org from the same direction. (Once the
        // first one is revoked, the next create is allowed.)
        modelBuilder.Entity<OrganizationConnection>(entity =>
        {
            entity.HasKey(c => c.Id);
            entity.HasIndex(c => new { c.OrganizationId, c.Status });
            entity.HasIndex(c => new { c.OrganizationId, c.RemoteSystem, c.RemoteOrgId, c.Direction })
                .IsUnique()
                .HasFilter("\"RemoteOrgId\" IS NOT NULL AND \"Status\" <> 'revoked'");
            entity.HasIndex(c => c.VerificationCodeHash)
                .HasFilter("\"VerificationCodeHash\" IS NOT NULL");

            entity.HasOne(c => c.Organization).WithMany()
                .HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        });

        // ── ConnectionEvent ──
        modelBuilder.Entity<ConnectionEvent>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.OrganizationConnectionId, e.CreatedAtUtc });
            entity.HasIndex(e => new { e.OrganizationConnectionId, e.EventType });

            entity.HasOne(e => e.Connection).WithMany()
                .HasForeignKey(e => e.OrganizationConnectionId).OnDelete(DeleteBehavior.Cascade);
        });

        // ── InventoryProject (PDMS-sourced snapshot) ──
        // Scoped by connection so a full re-sync can wipe + rewrite cleanly
        // without disturbing other pairings (today there's only one, but the
        // schema is ready for multiple remote sources).
        modelBuilder.Entity<InventoryProject>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.HasIndex(p => new { p.OrganizationConnectionId, p.RemoteProjectId }).IsUnique();
            entity.HasIndex(p => new { p.OrganizationId, p.IsActive });

            entity.HasOne(p => p.Connection).WithMany()
                .HasForeignKey(p => p.OrganizationConnectionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── InventoryUnit ──
        modelBuilder.Entity<InventoryUnit>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.HasIndex(u => new { u.OrganizationConnectionId, u.RemoteUnitId }).IsUnique();
            entity.HasIndex(u => new { u.InventoryProjectId, u.IsActive });
            entity.HasIndex(u => new { u.OrganizationId, u.UnitType });

            entity.Property(u => u.ListPrice).HasPrecision(18, 2);
            entity.Property(u => u.FloorAreaSqm).HasPrecision(18, 2);
            entity.Property(u => u.LotAreaSqm).HasPrecision(18, 2);

            entity.HasOne(u => u.Connection).WithMany()
                .HasForeignKey(u => u.OrganizationConnectionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(u => u.Project).WithMany()
                .HasForeignKey(u => u.InventoryProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── Reservation (Realty deal → reservation conversion) ──
        // Gated to REALTY orgs at the API layer; no DB-level filter on org type.
        // Scoping is by OrganizationId on every query as usual.
        modelBuilder.Entity<Reservation>(entity =>
        {
            entity.HasKey(r => r.Id);

            // One non-cancelled reservation per deal — allows re-conversion
            // after a cancel without leaving orphans. Cancelled rows survive
            // outside the filter for audit.
            entity.HasIndex(r => r.OpportunityId)
                .IsUnique()
                .HasFilter("\"Status\" <> 'Cancelled'");

            // Server-generated business id, unique per org.
            entity.HasIndex(r => new { r.OrganizationId, r.ReservationNumber }).IsUnique();

            // List-page filter/sort.
            entity.HasIndex(r => new { r.OrganizationId, r.Status, r.CreatedAtUtc });

            // Customer-history lookup.
            entity.HasIndex(r => r.PersonId);

            entity.Property(r => r.TotalContractPrice).HasPrecision(18, 2);
            entity.Property(r => r.DiscountAmount).HasPrecision(18, 2);
            entity.Property(r => r.NetTotal).HasPrecision(18, 2);
            entity.Property(r => r.TransferFeeRate).HasPrecision(5, 4);
            entity.Property(r => r.TransferFees).HasPrecision(18, 2);
            entity.Property(r => r.GrandTotal).HasPrecision(18, 2);
            entity.Property(r => r.ReservationFeeAmount).HasPrecision(18, 2);

            entity.HasOne(r => r.Organization).WithMany()
                .HasForeignKey(r => r.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);

            // Restrict deletion of the parent deal — reservations are a
            // legal/financial record and shouldn't disappear with the deal.
            entity.HasOne(r => r.Opportunity).WithMany()
                .HasForeignKey(r => r.OpportunityId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.Person).WithMany()
                .HasForeignKey(r => r.PersonId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.AgentUser).WithMany()
                .HasForeignKey(r => r.AgentUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.ApprovedByUser).WithMany()
                .HasForeignKey(r => r.ApprovedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.CancelledByUser).WithMany()
                .HasForeignKey(r => r.CancelledByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ReservationPaymentTerms>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.HasIndex(p => p.ReservationId).IsUnique();

            entity.Property(p => p.RemainingBalance).HasPrecision(18, 2);
            entity.Property(p => p.DownPaymentAmount).HasPrecision(18, 2);
            entity.Property(p => p.DownPaymentPercent).HasPrecision(5, 2);
            entity.Property(p => p.MonthlyPayment).HasPrecision(18, 2);
            entity.Property(p => p.BalloonAmount).HasPrecision(18, 2);
            entity.Property(p => p.BalancePercent).HasPrecision(5, 2);
            entity.Property(p => p.PromoNote).HasMaxLength(200);
            entity.Property(p => p.LenderName).HasMaxLength(100);
            entity.Property(p => p.LenderRatio).HasMaxLength(10);

            entity.HasOne(p => p.Reservation).WithOne(r => r.PaymentTerms)
                .HasForeignKey<ReservationPaymentTerms>(p => p.ReservationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ReservationStatusEvent>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.ReservationId, e.CreatedAtUtc });

            entity.HasOne(e => e.Reservation).WithMany(r => r.StatusEvents)
                .HasForeignKey(e => e.ReservationId)
                .OnDelete(DeleteBehavior.Cascade);

            // Restrict — never delete a user who owns audit history.
            entity.HasOne(e => e.ActorUser).WithMany()
                .HasForeignKey(e => e.ActorUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ReservationItem>(entity =>
        {
            entity.HasKey(i => i.Id);
            entity.HasIndex(i => new { i.ReservationId, i.SortOrder });

            entity.Property(i => i.Quantity).HasPrecision(18, 2);
            entity.Property(i => i.Price).HasPrecision(18, 2);
            entity.Property(i => i.LineTotal).HasPrecision(18, 2);
            entity.Property(i => i.FloorAreaSqm).HasPrecision(18, 2);

            entity.HasOne(i => i.Reservation).WithMany(r => r.Items)
                .HasForeignKey(i => i.ReservationId)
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

        // ── MetaPageConnection (per-org Facebook Page binding) ──
        // One Page ↔ one CRM org. PageId unique across orgs (one org per page);
        // OrganizationId unique (one page per org — the Settings screen is
        // single). See Skills/meta.md §1/§2.
        modelBuilder.Entity<MetaPageConnection>(entity =>
        {
            entity.HasKey(c => c.Id);
            entity.HasIndex(c => c.PageId).IsUnique();
            entity.HasIndex(c => c.OrganizationId).IsUnique();

            // Backfills existing rows to deploy time so the recent-chats-only
            // cutoff takes effect immediately for the already-connected Page.
            // New rows set LeadCutoffUtc in code (connect/reconnect = now).
            entity.Property(c => c.LeadCutoffUtc).HasDefaultValueSql("now()");

            entity.HasOne(c => c.Organization).WithMany()
                .HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        });

        // ── MetaConversation (one Messenger thread = one PSID) ──
        modelBuilder.Entity<MetaConversation>(entity =>
        {
            entity.HasKey(c => c.Id);
            // One thread per (page-connection, sender).
            entity.HasIndex(c => new { c.MetaPageConnectionId, c.SenderPsid }).IsUnique();
            entity.HasIndex(c => new { c.OrganizationId, c.LastMessageAtUtc });

            entity.HasOne(c => c.Organization).WithMany()
                .HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(c => c.Connection).WithMany()
                .HasForeignKey(c => c.MetaPageConnectionId).OnDelete(DeleteBehavior.Cascade);

            // Keep the thread if the linked contact/deal is removed.
            entity.HasOne(c => c.Person).WithMany()
                .HasForeignKey(c => c.PersonId).OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(c => c.Opportunity).WithMany()
                .HasForeignKey(c => c.OpportunityId).OnDelete(DeleteBehavior.SetNull);
        });

        // ── MetaMessage (full-fidelity message; mid unique for idempotency) ──
        modelBuilder.Entity<MetaMessage>(entity =>
        {
            entity.HasKey(m => m.Id);
            entity.HasIndex(m => new { m.ConversationId, m.SentAtUtc });
            entity.HasIndex(m => m.MetaMessageId)
                .IsUnique()
                .HasFilter("\"MetaMessageId\" IS NOT NULL");
            entity.Property(m => m.Direction).HasMaxLength(10);

            entity.HasOne(m => m.Conversation).WithMany()
                .HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });

        // ── TradingCustomerLink (CRM contact ↔ General Trading ERP customer) ──
        // The source of truth for the ERP customerId a Sales Order is billed to.
        // Scoped by OrganizationId (tenant) and ErpCompanyId (the connection's bound
        // company). See Skills/contactcustomerlink.md.
        modelBuilder.Entity<TradingCustomerLink>(entity =>
        {
            entity.HasKey(l => l.Id);

            // One active link per (org, contact, ERP company). Many contacts MAY
            // point at the same ERP customer, so no uniqueness on ErpCustomerId.
            entity.HasIndex(l => new { l.OrganizationId, l.PersonId, l.ErpCompanyId })
                .IsUnique()
                .HasFilter("\"IsActive\" = true");

            // List / by-company lookups.
            entity.HasIndex(l => new { l.OrganizationId, l.ErpCompanyId, l.IsActive });
            entity.HasIndex(l => new { l.OrganizationId, l.ErpCustomerId });

            entity.Property(l => l.ErpCustomerName).HasMaxLength(300);

            // Drop the link if the contact is deleted.
            entity.HasOne(l => l.Person).WithMany()
                .HasForeignKey(l => l.PersonId).OnDelete(DeleteBehavior.Cascade);

            // Tenant-scope FK (no nav) — cascade with the org like other org-scoped tables.
            entity.HasOne<Organization>().WithMany()
                .HasForeignKey(l => l.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
