using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkflowApp.Persistence.Migrations
{
    /// <summary>
    /// The migrator role's default privileges grant the DML-only app role writes on every table it creates,
    /// including EF's migrations history. Revoke them, so only the migrator records applied migrations.
    /// Skipped where the <c>wma_app</c> role does not exist (for example a developer's own database).
    /// Reversible: yes; <see cref="Down"/> restores the grant.
    /// </summary>
    public partial class RevokeAppWritesOnMigrationsHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'wma_app') THEN
                        REVOKE INSERT, UPDATE, DELETE, TRUNCATE ON "__EFMigrationsHistory" FROM wma_app;
                    END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'wma_app') THEN
                        GRANT INSERT, UPDATE, DELETE ON "__EFMigrationsHistory" TO wma_app;
                    END IF;
                END $$;
                """);
        }
    }
}
