using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkflowApp.Persistence.Migrations
{
    /// <summary>
    /// Notification indexes (M4): a reader's list (org_id, recipient_id, created_at DESC, id DESC) and a partial index
    /// for the unread count; partial indexes on notification_work for the worker's claim of due pending rows and of
    /// expired claims, which stay small because done rows are kept. First migration after TicketListIndexes.
    /// Reversible: yes.
    /// </summary>
    public partial class NotificationIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_notifications_org_id_recipient_id_created_at_id",
                table: "notifications",
                columns: new[] { "org_id", "recipient_id", "created_at", "id" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_notifications_unread",
                table: "notifications",
                columns: new[] { "org_id", "recipient_id" },
                filter: "read_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_notification_work_claimed_until",
                table: "notification_work",
                column: "claimed_until",
                filter: "state = 'claimed'");

            migrationBuilder.CreateIndex(
                name: "IX_notification_work_due",
                table: "notification_work",
                columns: new[] { "next_attempt_at", "id" },
                filter: "state = 'pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_notifications_org_id_recipient_id_created_at_id",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "IX_notifications_unread",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "IX_notification_work_claimed_until",
                table: "notification_work");

            migrationBuilder.DropIndex(
                name: "IX_notification_work_due",
                table: "notification_work");
        }
    }
}
