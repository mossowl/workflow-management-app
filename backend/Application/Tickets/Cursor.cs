using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WorkflowApp.Application.Tickets;

/// <summary>
/// Opaque keyset cursors (KTD11): base64url JSON <c>{v:1, t, id, f}</c>, where <c>t</c> is the row's created_at in
/// integer microseconds since the Unix epoch (never .NET ticks) and <c>f</c> hashes the filters the cursor was issued
/// for, so it cannot be replayed against a different filter.
/// </summary>
public static class Cursor
{
    private const int Version = 1;

    public readonly record struct Position(DateTimeOffset CreatedAt, Guid Id);

    private sealed record Payload(int V, long T, Guid Id, string F);

    public static string Encode(DateTimeOffset createdAt, Guid id, string filterHash) =>
        Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(
            new Payload(Version, (createdAt.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / TimeSpan.TicksPerMicrosecond, id, filterHash),
            JsonSerializerOptions.Web));

    public static bool TryDecode(string? value, string filterHash, out Position position)
    {
        position = default;
        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(Base64Url.DecodeFromChars(value), JsonSerializerOptions.Web);
            if (payload is not { V: Version } || payload.F != filterHash)
            {
                return false;
            }
            position = new Position(DateTimeOffset.UnixEpoch.AddTicks(payload.T * TimeSpan.TicksPerMicrosecond), payload.Id);
            return true;
        }
        catch (Exception exception) when (exception is FormatException or JsonException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>A short hash of the filter values, in order; null and empty are the same "no filter".</summary>
    public static string FilterHash(params string?[] filters)
    {
        var joined = string.Join('\u001f', filters.Select(f => f ?? ""));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(joined)))[..16];
    }
}
