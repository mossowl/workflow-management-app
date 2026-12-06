using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Persistence.Configurations;

// Children reference their parents through (org_id, parent_id), so the database rejects any relationship
// that crosses organizations (R8, KTD7).

internal sealed class TicketConfiguration : IEntityTypeConfiguration<Ticket>
{
    public void Configure(EntityTypeBuilder<Ticket> ticket)
    {
        ticket.ToTable("tickets", table => table.HasCheckConstraint("ck_tickets_status", Naming.EnumCheck<TicketStatus>("status")));
        ticket.HasAlternateKey(t => new { t.OrgId, t.Id });
        ticket.Property(t => t.Version).IsConcurrencyToken();
        // List indexes (KTD11): newest first per organization, optionally narrowed by status or assignee.
        ticket.HasIndex(t => new { t.OrgId, t.CreatedAt, t.Id }).IsDescending(false, true, true);
        ticket.HasIndex(t => new { t.OrgId, t.Status, t.CreatedAt, t.Id }).IsDescending(false, false, true, true);
        ticket.HasIndex(t => new { t.OrgId, t.AssigneeId, t.CreatedAt, t.Id }).IsDescending(false, false, true, true);
        ticket.HasOne<Organization>().WithMany().HasForeignKey(t => t.OrgId).OnDelete(DeleteBehavior.Restrict);
        ticket.HasOne<AppUser>().WithMany().HasForeignKey(t => t.CreatedById).OnDelete(DeleteBehavior.Restrict);
        // The assignee must hold a membership in the ticket's own organization.
        ticket.HasOne<Membership>().WithMany()
            .HasForeignKey(t => new { t.OrgId, t.AssigneeId })
            .HasPrincipalKey(m => new { m.OrgId, m.UserId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CommentConfiguration : IEntityTypeConfiguration<Comment>
{
    public void Configure(EntityTypeBuilder<Comment> comment)
    {
        comment.ToTable("comments");
        comment.HasAlternateKey(c => new { c.OrgId, c.Id });
        comment.HasOne<Ticket>().WithMany()
            .HasForeignKey(c => new { c.OrgId, c.TicketId })
            .HasPrincipalKey(t => new { t.OrgId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        // Authors reference users, not memberships, so history survives a member's removal.
        comment.HasOne<AppUser>().WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ActivityEventConfiguration : IEntityTypeConfiguration<ActivityEvent>
{
    public void Configure(EntityTypeBuilder<ActivityEvent> activity)
    {
        activity.ToTable("activity_events");
        activity.HasAlternateKey(a => new { a.OrgId, a.Id });
        activity.Property(a => a.Kind).HasMaxLength(50);
        activity.Property(a => a.Payload).HasColumnType("jsonb");
        activity.HasOne<Ticket>().WithMany()
            .HasForeignKey(a => new { a.OrgId, a.TicketId })
            .HasPrincipalKey(t => new { t.OrgId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        activity.HasOne<AppUser>().WithMany().HasForeignKey(a => a.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}
