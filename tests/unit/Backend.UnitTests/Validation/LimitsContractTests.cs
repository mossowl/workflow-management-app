using System.Text.Json;
using WorkflowApp.Application.Validation;

namespace WorkflowApp.Backend.UnitTests.Validation;

/// <summary>The backend validators and contracts/limits.json, which the frontend imports, must agree (KTD10).</summary>
public sealed class LimitsContractTests
{
    private static readonly JsonElement Contract =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contracts", "limits.json"))).RootElement;

    [Fact]
    public void Validator_limits_equal_the_contract()
    {
        Assert.Equal(Limits.TitleMin, Int(Contract, "ticket", "title", "minLength"));
        Assert.Equal(Limits.TitleMax, Int(Contract, "ticket", "title", "maxLength"));
        Assert.Equal(Limits.DescriptionMax, Int(Contract, "ticket", "description", "maxLength"));
        Assert.Equal(Limits.CommentMin, Int(Contract, "comment", "body", "minLength"));
        Assert.Equal(Limits.CommentMax, Int(Contract, "comment", "body", "maxLength"));
        Assert.Equal(Limits.IdempotencyKeyMin, Int(Contract, "idempotencyKey", "minLength"));
        Assert.Equal(Limits.IdempotencyKeyMax, Int(Contract, "idempotencyKey", "maxLength"));
        Assert.Equal(Limits.IdempotencyKeyPattern, Contract.GetProperty("idempotencyKey").GetProperty("pattern").GetString());
        Assert.Equal(Limits.PageSizeMax, Int(Contract, "pageSize", "tickets", "max"));
        Assert.Equal(Limits.TicketPageSizeDefault, Int(Contract, "pageSize", "tickets", "default"));
        Assert.Equal(Limits.TimelinePageSizeDefault, Int(Contract, "pageSize", "timeline", "default"));
    }

    [Theory]
    [InlineData("", "Enter a title.")]
    [InlineData("   \t ", "Enter a title.")]
    public void Blank_titles_are_rejected_after_trimming(string title, string message)
    {
        Assert.Equal([message], Limits.ValidateTitle(title.Trim()));
    }

    [Fact]
    public void Titles_count_characters_after_trimming()
    {
        Assert.Empty(Limits.ValidateTitle(("  " + new string('a', 200) + "  ").Trim()));
        Assert.Equal(["Use at most 200 characters."], Limits.ValidateTitle(new string('a', 201)));
    }

    [Fact]
    public void Descriptions_may_be_empty_but_not_longer_than_10000()
    {
        Assert.Empty(Limits.ValidateDescription(""));
        Assert.Empty(Limits.ValidateDescription(new string('d', 10_000)));
        Assert.Equal(["Use at most 10000 characters."], Limits.ValidateDescription(new string('d', 10_001)));
    }

    [Fact]
    public void Comments_are_1_to_5000_characters_and_never_whitespace_only()
    {
        Assert.Equal(["Enter a comment."], Limits.ValidateComment("  \n ".Trim()));
        Assert.Empty(Limits.ValidateComment(new string('c', 5_000)));
        Assert.Equal(["Use at most 5000 characters."], Limits.ValidateComment(new string('c', 5_001)));
    }

    [Theory]
    [InlineData("key-1234", true)]
    [InlineData("0f9a8c6e-1d2b-4c3d-9e8f-123456789abc", true)]
    [InlineData("short", false)]
    [InlineData("has space 123", false)]
    [InlineData("bad!chars", false)]
    public void Idempotency_keys_are_8_to_128_url_safe_characters(string key, bool valid)
    {
        Assert.Equal(valid, Limits.IsValidIdempotencyKey(key));
        Assert.False(Limits.IsValidIdempotencyKey(new string('k', 129)));
    }

    private static int Int(JsonElement root, params string[] path) =>
        path.Aggregate(root, (element, name) => element.GetProperty(name)).GetInt32();
}
