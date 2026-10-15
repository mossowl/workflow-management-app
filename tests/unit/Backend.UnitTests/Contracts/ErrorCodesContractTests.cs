using System.Text.RegularExpressions;
using WorkflowApp.Api.Diagnostics;

namespace WorkflowApp.Backend.UnitTests.Contracts;

public sealed partial class ErrorCodesContractTests
{
    [Fact]
    public void Every_default_status_code_is_documented_in_the_error_contract()
    {
        var documented = DocumentedCodes();

        Assert.All(ErrorCodes.ByStatus, pair => Assert.Contains(pair.Value, documented));
    }

    [Theory]
    [InlineData(404, "not_found")]
    [InlineData(500, "internal_error")]
    [InlineData(503, "retryable")]
    public void Status_maps_to_the_documented_code(int status, string code)
    {
        Assert.Equal(code, ErrorCodes.ForStatus(status));
    }

    private static HashSet<string> DocumentedCodes()
    {
        var markdown = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contracts", "errors.md"));
        return [.. CodeCell().Matches(markdown).Select(m => m.Groups[1].Value)];
    }

    // The code column of the contract table: "| `code_name` |".
    [GeneratedRegex(@"^\|\s*`([a-z_]+)`\s*\|", RegexOptions.Multiline)]
    private static partial Regex CodeCell();
}
