using System.Text;
using WorkflowApp.Application.Tickets;

namespace WorkflowApp.Backend.UnitTests.Tickets;

public sealed class CursorTests
{
    private static readonly DateTimeOffset At = new DateTimeOffset(2026, 10, 12, 9, 30, 15, TimeSpan.Zero).AddTicks(1_234_560);
    private static readonly Guid Id = Guid.Parse("0199a000-0000-7000-8000-00000000abcd");

    [Fact]
    public void A_cursor_round_trips_with_microsecond_precision()
    {
        var hash = Cursor.FilterHash("open", "me");

        var encoded = Cursor.Encode(At, Id, hash);

        Assert.True(Cursor.TryDecode(encoded, hash, out var position));
        Assert.Equal(At, position.CreatedAt);
        Assert.Equal(Id, position.Id);
        Assert.DoesNotContain('=', encoded);
        Assert.DoesNotContain('+', encoded);
        Assert.DoesNotContain('/', encoded);
    }

    [Fact]
    public void A_cursor_for_different_filters_is_rejected()
    {
        var encoded = Cursor.Encode(At, Id, Cursor.FilterHash("open", null));

        Assert.False(Cursor.TryDecode(encoded, Cursor.FilterHash("resolved", null), out _));
    }

    [Theory]
    [InlineData("not-base64!")]
    [InlineData("")]
    [InlineData("eyJ2IjoyfQ")] // {"v":2}
    public void A_malformed_or_tampered_cursor_is_rejected(string cursor)
    {
        Assert.False(Cursor.TryDecode(cursor, Cursor.FilterHash(null, null), out _));
    }

    [Fact]
    public void A_tampered_cursor_is_rejected()
    {
        var hash = Cursor.FilterHash(null, null);
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(Pad(Cursor.Encode(At, Id, hash))));
        var tampered = Convert.ToBase64String(Encoding.UTF8.GetBytes(json.Replace("\"id\":\"", "\"id\":\"x"))).TrimEnd('=');

        Assert.False(Cursor.TryDecode(tampered, hash, out _));
    }

    [Fact]
    public void Filter_hashes_differ_by_filter_and_position_of_values()
    {
        Assert.NotEqual(Cursor.FilterHash("open", null), Cursor.FilterHash(null, "open"));
        Assert.Equal(Cursor.FilterHash("open", "me"), Cursor.FilterHash("open", "me"));
    }

    private static string Pad(string base64Url) =>
        base64Url.Replace('-', '+').Replace('_', '/').PadRight(base64Url.Length + (4 - base64Url.Length % 4) % 4, '=');
}
