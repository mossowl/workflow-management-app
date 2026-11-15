using Microsoft.EntityFrameworkCore;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Api.Cli;

/// <summary>
/// <c>notifications list [--state S] [--org O]</c> and <c>notifications replay --id ID | --all-failed [--org O]</c>
/// (KTD13, R24). Replay is the only way failed work runs again: it moves failed rows to pending with attempts reset
/// and <c>last_error</c> kept. See docs/runbooks/notifications.md.
/// </summary>
public static class NotificationCommands
{
    // The app's 30 s statement bound (PersistenceSetup) is for requests; operator commands may touch many rows.
    private const string OperatorStatementTimeout = "SET LOCAL statement_timeout = '10min'";

    private static readonly Dictionary<string, string[]> KnownOptions = new()
    {
        ["list"] = ["state", "org"],
        ["replay"] = ["id", "all-failed", "org"],
    };

    // Options that take no value, so a stray argument after one is refused rather than read as its value.
    private static readonly string[] Flags = ["all-failed"];

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || !KnownOptions.TryGetValue(args[0], out var known))
        {
            return Usage();
        }
        // An option this command does not know (or a stray argument) is refused before anything runs: ignoring it
        // could widen a replay.
        if (ParseOptions(args[1..], out var configuration) is not { } options || options.Keys.Any(name => !known.Contains(name)))
        {
            return Usage();
        }
        var builder = Host.CreateApplicationBuilder(configuration);
        builder.Services.AddWorkflowCore(builder.Configuration);
        using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync(OperatorStatementTimeout);

        var exit = args[0] switch
        {
            "list" => await ListAsync(db, options),
            _ => await ReplayAsync(db, options),
        };
        await transaction.CommitAsync();
        return exit;
    }

    private static async Task<int> ListAsync(AppDbContext db, IReadOnlyDictionary<string, string?> options)
    {
        var query = db.NotificationWork.AsNoTracking();
        if (options.TryGetValue("state", out var stateName))
        {
            if (!StoredEnum.TryParse<NotificationWorkState>(stateName, out var state))
            {
                return Usage();
            }
            query = query.Where(w => w.State == state);
        }
        if (!TryOrgFilter(options, out var orgId))
        {
            return Usage();
        }
        if (orgId is { } org)
        {
            query = query.Where(w => w.OrgId == org);
        }

        Console.WriteLine("id\tstate\tattempts\tnext_attempt_at\tcreated_at\torg_id\tevent_id\trecipient_id\tlast_error");
        var count = 0;
        await foreach (var w in query.OrderBy(w => w.CreatedAt).ThenBy(w => w.Id).AsAsyncEnumerable())
        {
            Console.WriteLine($"{w.Id}\t{StoredEnum.Name(w.State)}\t{w.Attempts}\t{w.NextAttemptAt:O}\t{w.CreatedAt:O}\t{w.OrgId}\t{w.EventId}\t{w.RecipientId}\t{w.LastError}");
            count++;
        }
        var oldestPending = await query.Where(w => w.State == NotificationWorkState.Pending).MinAsync(w => (DateTimeOffset?)w.CreatedAt);
        Console.WriteLine($"{count} rows; oldest pending: {(oldestPending is { } at ? $"{(DateTimeOffset.UtcNow - at).TotalSeconds:F0} s ago" : "none")}");
        return 0;
    }

    private static async Task<int> ReplayAsync(AppDbContext db, IReadOnlyDictionary<string, string?> options)
    {
        var failed = db.NotificationWork.Where(w => w.State == NotificationWorkState.Failed);
        // A mistyped ID or organization must not widen a replay to every failed row.
        if (options.TryGetValue("id", out var idText))
        {
            if (!Guid.TryParse(idText, out var id))
            {
                return Usage();
            }
            failed = failed.Where(w => w.Id == id);
        }
        else if (!options.ContainsKey("all-failed"))
        {
            return Usage();
        }
        if (!TryOrgFilter(options, out var orgId))
        {
            return Usage();
        }
        if (orgId is { } org)
        {
            failed = failed.Where(w => w.OrgId == org);
        }

        var replayed = await failed.ExecuteUpdateAsync(set => set
            .SetProperty(w => w.State, NotificationWorkState.Pending)
            .SetProperty(w => w.Attempts, 0)
            .SetProperty(w => w.NextAttemptAt, DateTimeOffset.UtcNow)
            .SetProperty(w => w.ClaimToken, (Guid?)null)
            .SetProperty(w => w.ClaimedUntil, (DateTimeOffset?)null)
            .SetProperty(w => w.UpdatedAt, DateTimeOffset.UtcNow));
        Console.WriteLine($"Replayed {replayed}");
        // Replaying one specific row that is not failed is an operator mistake worth a non-zero exit.
        return replayed == 0 && options.ContainsKey("id") ? 1 : 0;
    }

    /// <summary>False when <c>--org</c> is given but is not an organization ID.</summary>
    private static bool TryOrgFilter(IReadOnlyDictionary<string, string?> options, out Guid? orgId)
    {
        orgId = null;
        if (!options.TryGetValue("org", out var text))
        {
            return true;
        }
        if (!Guid.TryParse(text, out var parsed))
        {
            return false;
        }
        orgId = parsed;
        return true;
    }

    /// <summary>
    /// Splits options (<c>--name value</c>, <c>--name=value</c>, bare <c>--flag</c>) from configuration overrides, which
    /// go to the host builder. Only <c>--Section:Key=value</c>, with a colon in the name, is configuration. Null when an
    /// argument is not an option at all, an option is repeated, or a flag is given a value.
    /// </summary>
    private static Dictionary<string, string?>? ParseOptions(string[] args, out string[] configuration)
    {
        var options = new Dictionary<string, string?>();
        var config = new List<string>();
        configuration = [];
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                return null;
            }
            var equals = args[i].IndexOf('=', StringComparison.Ordinal);
            var name = equals < 0 ? args[i][2..] : args[i][2..equals];
            if (name.Contains(':', StringComparison.Ordinal))
            {
                config.Add(args[i]);
            }
            else if (options.ContainsKey(name) || (equals >= 0 && Flags.Contains(name)))
            {
                // A repeated option or a flag given a value is ambiguous; refuse rather than pick one.
                return null;
            }
            else if (equals >= 0)
            {
                options[name] = args[i][(equals + 1)..];
            }
            else
            {
                var hasValue = !Flags.Contains(name) && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal);
                options[name] = hasValue ? args[++i] : null;
            }
        }
        configuration = [.. config];
        return options;
    }

    private static int Usage()
    {
        Console.Error.WriteLine("usage: notifications list [--state pending|claimed|done|skipped|failed] [--org ORG_ID]");
        Console.Error.WriteLine("       notifications replay --id WORK_ID | --all-failed [--org ORG_ID]");
        return 2;
    }
}
