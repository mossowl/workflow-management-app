using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkflowApp.Persistence.Migrations
{
    /// <summary>
    /// Indexes for the periodic purge of expired sessions (decided by team lead (autonomous), M2 simplify).
    /// Reversible: yes; <see cref="Down"/> drops both indexes.
    /// </summary>
    public partial class UserSessionExpiryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_user_sessions_issued_at",
                table: "user_sessions",
                column: "issued_at");

            migrationBuilder.CreateIndex(
                name: "IX_user_sessions_last_seen_at",
                table: "user_sessions",
                column: "last_seen_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_user_sessions_issued_at",
                table: "user_sessions");

            migrationBuilder.DropIndex(
                name: "IX_user_sessions_last_seen_at",
                table: "user_sessions");
        }
    }
}
