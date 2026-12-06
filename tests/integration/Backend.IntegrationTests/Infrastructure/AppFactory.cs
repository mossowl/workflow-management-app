using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using WorkflowApp.Api.Endpoints;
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
        // The notification worker runs only in tests that drive it explicitly (KTD16).
        builder.UseSetting("Notifications:WorkerEnabled", "false");
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }
        configure?.Invoke(builder);
    }

    public static AppFactory WithResetEndpoint(string connectionString) =>
        new(connectionString, new Dictionary<string, string?> { [TestResetEndpoint.EnabledKey] = "true" });

    /// <summary>Restores the demo seed through the test reset endpoint (factory must enable it).</summary>
    public async Task ResetAsync()
    {
        var response = await CreateClient().PostAsync("/api/test/reset", null);
        Assert.Equal(System.Net.HttpStatusCode.NoContent, response.StatusCode);
    }
}
