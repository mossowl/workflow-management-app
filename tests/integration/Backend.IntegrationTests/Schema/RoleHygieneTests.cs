using Microsoft.EntityFrameworkCore;
using Npgsql;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using WorkflowApp.Persistence;

namespace WorkflowApp.Backend.IntegrationTests.Schema;

/// <summary>
/// PostgreSQL privilege hygiene (docs/decisions/0005-postgresql-role-hygiene.md): the app role cannot create
/// temporary objects, carries its own lock and statement timeouts, and any SECURITY DEFINER function pins its
/// search_path to pg_catalog, pg_temp (fully qualified names inside).
/// </summary>
public sealed class RoleHygieneTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task The_app_role_has_no_temporary_privilege_on_the_migrated_database()
    {
        Assert.False(await database.ScalarAsync<bool>("SELECT has_database_privilege('wma_app', current_database(), 'TEMPORARY')"));

        var exception = await Assert.ThrowsAsync<PostgresException>(() => database.ExecuteAsync("CREATE TEMP TABLE sneaky (id int)"));
        Assert.Equal("42501", exception.SqlState); // insufficient_privilege
    }

    [Fact]
    public async Task The_app_role_carries_the_same_lock_and_statement_timeouts_as_the_apps_connections()
    {
        // Role-level, for any connection as wma_app (psql, a tool), not only the app's own connection options.
        var settings = await database.RowsAsync("""
            SELECT unnest(s.setconfig) FROM pg_db_role_setting s JOIN pg_roles r ON r.oid = s.setrole
            WHERE r.rolname = 'wma_app' AND s.setdatabase = 0
            """, r => r.GetString(0));

        Assert.Contains($"lock_timeout={PersistenceSetup.DefaultLockTimeout}", settings);
        Assert.Contains($"statement_timeout={PersistenceSetup.DefaultStatementTimeout}", settings);
    }

    [Fact]
    public async Task Every_security_definer_function_outside_the_system_schemas_pins_search_path_to_pg_catalog_and_pg_temp()
    {
        var unpinned = await database.RowsAsync("""
            SELECT n.nspname || '.' || p.proname FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE p.prosecdef AND n.nspname NOT IN ('pg_catalog', 'information_schema')
              AND NOT ('search_path=pg_catalog, pg_temp' = ANY (coalesce(p.proconfig, '{}')))
            """, r => r.GetString(0));

        Assert.Empty(unpinned);
    }

    [Fact]
    public async Task The_search_path_check_rejects_an_unpinned_security_definer_function()
    {
        // Negative control for the test above, in a scratch schema dropped afterwards.
        await using var migrator = database.CreateMigratorContext();
        await migrator.Database.ExecuteSqlRawAsync("""
            CREATE SCHEMA hygiene_control;
            CREATE FUNCTION hygiene_control.unpinned() RETURNS int LANGUAGE sql SECURITY DEFINER AS 'SELECT 1';
            CREATE FUNCTION hygiene_control.pinned() RETURNS int LANGUAGE sql SECURITY DEFINER
              SET search_path = pg_catalog, pg_temp AS 'SELECT 1';
            CREATE FUNCTION hygiene_control.own_schema_on_path() RETURNS int LANGUAGE sql SECURITY DEFINER
              SET search_path = pg_catalog, hygiene_control, pg_temp AS 'SELECT 1';
            """, TestContext.Current.CancellationToken);
        try
        {
            var unpinned = await database.RowsAsync("""
                SELECT p.proname FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
                WHERE p.prosecdef AND n.nspname = 'hygiene_control'
                  AND NOT ('search_path=pg_catalog, pg_temp' = ANY (coalesce(p.proconfig, '{}')))
                ORDER BY 1
                """, r => r.GetString(0));
            // A schema on the path, even the function's own, is refused: a caller able to create in it could shadow
            // pg_catalog's functions or operators by best-match resolution.
            Assert.Equal(["own_schema_on_path", "unpinned"], unpinned);
        }
        finally
        {
            await migrator.Database.ExecuteSqlRawAsync("DROP SCHEMA hygiene_control CASCADE", TestContext.Current.CancellationToken);
        }
    }
}
