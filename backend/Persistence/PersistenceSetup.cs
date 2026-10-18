using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace WorkflowApp.Persistence;

public static class PersistenceSetup
{
    public const string ConnectionStringName = "Workflow";

    /// <summary>One Npgsql data source shared by EF Core and raw health checks.</summary>
    public static IServiceCollection AddWorkflowPersistence(this IServiceCollection services, string connectionString)
    {
        services.AddNpgsqlDataSource(connectionString);
        services.AddDbContext<AppDbContext>((provider, options) => options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>()));
        return services;
    }
}
