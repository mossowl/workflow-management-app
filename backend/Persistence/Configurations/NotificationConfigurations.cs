using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Persistence.Configurations;

internal sealed class NotificationWorkConfiguration : IEntityTypeConfiguration<NotificationWork>
{
    public void Configure(EntityTypeBuilder<NotificationWork> work)
    {
        work.ToTable("notification_work",
            table => table.HasCheckConstraint("ck_notification_work_state", Naming.EnumCheck<NotificationWorkState>("state")));
        work.HasIndex(w => new { w.EventId, w.RecipientId }).IsUnique();
        // The worker's claim (KTD12): due pending rows in order, and expired claims. Done rows are never purged, so
        // both are partial to stay small. The claim query spells the states as literals so the planner can use them.
        work.HasIndex(w => new { w.NextAttemptAt, w.Id }).HasFilter("state = 'pending'").HasDatabaseName("IX_notification_work_due");
        work.HasIndex(w => w.ClaimedUntil).HasFilter("state = 'claimed'").HasDatabaseName("IX_notification_work_claimed_until");
        work.HasOne<ActivityEvent>().WithMany()
            .HasForeignKey(w => new { w.OrgId, w.EventId })
            .HasPrincipalKey(a => new { a.OrgId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        work.HasOne<AppUser>().WithMany().HasForeignKey(w => w.RecipientId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> notification)
    {
        notification.ToTable("notifications");
        notification.HasAlternateKey(n => new { n.OrgId, n.Id });
        // At most one notification per event and recipient, however often work is repeated (R22).
        notification.HasIndex(n => new { n.EventId, n.RecipientId }).IsUnique();
        // A reader's list, newest first (KTD11), and their unread count.
        notification.HasIndex(n => new { n.OrgId, n.RecipientId, n.CreatedAt, n.Id }).IsDescending(false, false, true, true);
        notification.HasIndex(n => new { n.OrgId, n.RecipientId }).HasFilter("read_at IS NULL").HasDatabaseName("IX_notifications_unread");
        notification.HasOne<ActivityEvent>().WithMany()
            .HasForeignKey(n => new { n.OrgId, n.EventId })
            .HasPrincipalKey(a => new { a.OrgId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        notification.HasOne<Ticket>().WithMany()
            .HasForeignKey(n => new { n.OrgId, n.TicketId })
            .HasPrincipalKey(t => new { t.OrgId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        notification.HasOne<AppUser>().WithMany().HasForeignKey(n => n.RecipientId).OnDelete(DeleteBehavior.Restrict);
    }
}
