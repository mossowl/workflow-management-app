using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkflowApp.Persistence.Migrations
{
    /// <summary>
    /// Marks the last schema of M2 (KTD14). It changes nothing; the prior-schema test (U16) migrates to this
    /// point, inserts tickets and comments, then migrates to head. Every M3 migration must come after it.
    /// Reversible: yes (no-op).
    /// </summary>
    public partial class M2Baseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
