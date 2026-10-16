using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Entities;
using WorkflowApp.Persistence.Seed;

namespace WorkflowApp.Api;

/// <summary>Services shared by the web host and the operator CLI commands.</summary>
public static class ServiceSetup
{
    public static IServiceCollection AddWorkflowCore(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(PersistenceSetup.ConnectionStringName)
            ?? throw new InvalidOperationException($"ConnectionStrings:{PersistenceSetup.ConnectionStringName} is not configured.");

        services.AddWorkflowPersistence(connectionString);
        services.AddIdentityCore<AppUser>().AddEntityFrameworkStores<AppDbContext>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<DemoSeed>();
        return services;
    }
}
