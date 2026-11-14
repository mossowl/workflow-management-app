namespace WorkflowApp.Api.Cli;

/// <summary>
/// Operator subcommands of the app binary (KTD13), run with <c>docker compose exec app</c> or <c>run</c>.
/// Anything that is not a known command name starts the web host.
/// </summary>
public static class CliEntry
{
    private static readonly Dictionary<string, Func<string[], Task<int>>> Commands = new()
    {
        ["healthcheck"] = HealthcheckCommand.RunAsync,
        ["seed"] = SeedCommand.RunAsync,
        ["notifications"] = NotificationCommands.RunAsync,
    };

    public static bool IsCommand(string[] args) => args.Length > 0 && Commands.ContainsKey(args[0]);

    public static Task<int> RunAsync(string[] args) => Commands[args[0]](args[1..]);
}
