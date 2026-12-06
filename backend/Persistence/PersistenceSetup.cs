using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace WorkflowApp.Persistence;

public static class PersistenceSetup
{
    public const string ConnectionStringName = "Workflow";
    public const string DefaultLockTimeout = "10s";
    public const string DefaultStatementTimeout = "30s";

    /// <summary>One Npgsql data source shared by EF Core and raw health checks.</summary>
    public static IServiceCollection AddWorkflowPersistence(this IServiceCollection services, string connectionString)
    {
        // GSS encryption is never used here (docs/decisions/0002-gss-encryption-disabled.md), and probing for it
        // logs a libgssapi load error on the runtime image, which does not ship Kerberos libraries.
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { GssEncryptionMode = GssEncryptionMode.Disable };
        // Bounded waits by default: a lock held for 10 s or a statement running 30 s fails (and is retried once as
        // transient) instead of holding a request and a pooled connection indefinitely.
        builder.Options = $"{builder.Options} -c lock_timeout={DefaultLockTimeout} -c statement_timeout={DefaultStatementTimeout}".Trim();
        services.AddNpgsqlDataSource(builder.ConnectionString);
        services.AddDbContext<AppDbContext>((provider, options) => options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>()));
        return services;
    }
}
