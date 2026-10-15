using Microsoft.Extensions.DependencyInjection;

namespace WorkflowApp.Persistence;

public static class PersistenceSetup
{
    public const string ConnectionStringName = "Workflow";

    public static IServiceCollection AddWorkflowPersistence(this IServiceCollection services, string connectionString)
    {
        services.AddNpgsqlDataSource(connectionString);
        return services;
    }
}
