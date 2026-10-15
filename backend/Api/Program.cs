using WorkflowApp.Api;
using WorkflowApp.Api.Cli;

if (CliEntry.IsCommand(args))
{
    return await CliEntry.RunAsync(args);
}

await WebApp.Build(args).RunAsync();
return 0;
