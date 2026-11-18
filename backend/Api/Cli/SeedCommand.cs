using System.Globalization;
using WorkflowApp.Persistence.Seed;

namespace WorkflowApp.Api.Cli;

/// <summary>
/// <c>seed</c>: applies the idempotent demo bootstrap to the configured database. <c>seed --perf n</c> also adds the
/// fixed-seed performance dataset of n tickets (KTD19).
/// </summary>
public static class SeedCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        int? perfTickets = null;
        var perf = Array.IndexOf(args, "--perf");
        if (perf >= 0)
        {
            if (perf + 1 >= args.Length || !int.TryParse(args[perf + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1)
            {
                Console.Error.WriteLine("usage: seed [--perf TICKETS]");
                return 2;
            }
            perfTickets = n;
            args = [.. args[..perf], .. args[(perf + 2)..]];
        }

        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddWorkflowCore(builder.Configuration);
        builder.Services.AddScoped<PerfSeed>();
        using var host = builder.Build();

        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DemoSeed>().RunAsync();
        Console.WriteLine("Seed complete.");
        if (perfTickets is { } tickets)
        {
            var total = await scope.ServiceProvider.GetRequiredService<PerfSeed>().RunAsync(tickets);
            Console.WriteLine($"Perf seed complete: {total} tickets.");
        }
        return 0;
    }
}
