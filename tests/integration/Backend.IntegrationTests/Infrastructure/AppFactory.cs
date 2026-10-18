using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using WorkflowApp.Persistence;

namespace WorkflowApp.Backend.IntegrationTests.Infrastructure;

/// <summary>Hosts the real application pipeline against a <see cref="TestDatabase"/>.</summary>
public sealed class AppFactory(
    string connectionString,
    IReadOnlyDictionary<string, string?>? settings = null,
    Action<IWebHostBuilder>? configure = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting($"ConnectionStrings:{PersistenceSetup.ConnectionStringName}", connectionString);
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }
        configure?.Invoke(builder);
    }
}
