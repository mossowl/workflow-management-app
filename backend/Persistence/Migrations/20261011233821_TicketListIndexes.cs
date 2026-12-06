using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkflowApp.Persistence.Migrations
{
    /// <summary>
    /// Keyset list indexes (KTD11, U9): (org_id, created_at DESC, id DESC), plus status- and assignee-narrowed
    /// variants. The assignee variant replaces the plain (org_id, assignee_id) index, which also serves the
    /// assignee foreign key as its prefix. First migration after M2Baseline.
    /// Reversible: yes; <see cref="Down"/> restores the previous index.
    /// </summary>
    public partial class TicketListIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_tickets_org_id_assignee_id",
                table: "tickets");

            migrationBuilder.CreateIndex(
                name: "IX_tickets_org_id_assignee_id_created_at_id",
                table: "tickets",
                columns: new[] { "org_id", "assignee_id", "created_at", "id" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_tickets_org_id_created_at_id",
                table: "tickets",
                columns: new[] { "org_id", "created_at", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_tickets_org_id_status_created_at_id",
                table: "tickets",
                columns: new[] { "org_id", "status", "created_at", "id" },
                descending: new[] { false, false, true, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_tickets_org_id_assignee_id_created_at_id",
                table: "tickets");

            migrationBuilder.DropIndex(
                name: "IX_tickets_org_id_created_at_id",
                table: "tickets");

            migrationBuilder.DropIndex(
                name: "IX_tickets_org_id_status_created_at_id",
                table: "tickets");

            migrationBuilder.CreateIndex(
                name: "IX_tickets_org_id_assignee_id",
                table: "tickets",
                columns: new[] { "org_id", "assignee_id" });
        }
    }
}
