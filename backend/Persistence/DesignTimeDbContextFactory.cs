using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace WorkflowApp.Persistence;

/// <summary>
/// Lets <c>dotnet ef</c> build the model without starting the web host or the worker. Generating migrations and
/// checking for pending model changes need no database; the migrations bundle takes its connection at run time.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable($"ConnectionStrings__{PersistenceSetup.ConnectionStringName}")
            ?? "Host=localhost;Database=workflow_design_time";
        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options);
    }
}
