using WorkflowApp.Persistence.Seed;

namespace WorkflowApp.Api.Cli;

/// <summary><c>seed</c>: applies the idempotent demo bootstrap to the configured database.</summary>
public static class SeedCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddWorkflowCore(builder.Configuration);
        using var host = builder.Build();

        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DemoSeed>().RunAsync();
        Console.WriteLine("Seed complete.");
        return 0;
    }
}
