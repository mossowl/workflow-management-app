using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkflowApp.Persistence.Migrations
{
    /// <summary>
    /// PostgreSQL privilege hygiene (docs/decisions/0005-postgresql-role-hygiene.md): no role can create temporary
    /// objects through PUBLIC in this database. A migration rather than db/init, because the database owner (the
    /// migrator) can do it, it reaches every existing database, and database ACLs are not copied from template1, so
    /// each new database (each test database too) needs it. The app role's own lock and statement timeouts need a
    /// superuser and live in db/init/01-roles.sh. First migration after NotificationIndexes.
    /// Reversible: yes; <see cref="Down"/> restores PUBLIC's default TEMPORARY privilege.
    /// </summary>
    public partial class PostgresRoleHygiene : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                  EXECUTE format('REVOKE TEMPORARY ON DATABASE %I FROM PUBLIC', current_database());
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                  EXECUTE format('GRANT TEMPORARY ON DATABASE %I TO PUBLIC', current_database());
                END $$;
                """);
        }
    }
}
