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
    [InlineData(405, "method_not_allowed")]
    [InlineData(413, "payload_too_large")]
    [InlineData(415, "unsupported_media_type")]
    [InlineData(429, "too_many_requests")]
    [InlineData(409, "bad_request")]
    [InlineData(418, "bad_request")]
    [InlineData(502, "internal_error")]
    public void Status_maps_to_the_documented_code(int status, string code)
    {
        Assert.Equal(code, ErrorCodes.ForStatus(status));
    }

    [Fact]
    public void Every_named_code_constant_is_documented()
    {
        var documented = DocumentedCodes();
        var constants = typeof(ErrorCodes).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!);

        Assert.All(constants, code => Assert.Contains(code, documented));
    }

    [Fact]
    public void Generic_fallback_codes_are_documented()
    {
        var documented = DocumentedCodes();

        Assert.Contains(ErrorCodes.ForStatus(418), documented);
        Assert.Contains(ErrorCodes.ForStatus(599), documented);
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
