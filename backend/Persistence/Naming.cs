using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace WorkflowApp.Persistence;

/// <summary>snake_case for every column and enum value, so SQL, tests, and runbooks read naturally.</summary>
internal static partial class Naming
{
    public static string SnakeCase(string name) => UpperAfterLowerOrDigit().Replace(name, "_$1").ToLowerInvariant();

    /// <summary>A <c>CHECK (column IN (...))</c> body listing every value of <typeparamref name="TEnum"/>.</summary>
    public static string EnumCheck<TEnum>(string column) where TEnum : struct, Enum =>
        $"{column} IN ({string.Join(", ", SnakeCaseEnumConverter<TEnum>.StoredValues.Select(value => $"'{value}'"))})";

    [GeneratedRegex("(?<=[a-z0-9])([A-Z])")]
    private static partial Regex UpperAfterLowerOrDigit();
}

/// <summary>The string the database stores for an enum value, for raw SQL that must match the converter.</summary>
public static class StoredEnum
{
    public static string Name<TEnum>(TEnum value) where TEnum : struct, Enum => SnakeCaseEnumConverter<TEnum>.Stored(value);

    /// <summary>Parses a stored (wire) name such as <c>in_progress</c>.</summary>
    public static bool TryParse<TEnum>(string? name, out TEnum value) where TEnum : struct, Enum =>
        SnakeCaseEnumConverter<TEnum>.TryParse(name, out value);
}

/// <summary>Stores an enum as its snake_case name, e.g. <c>TicketStatus.InProgress</c> as <c>in_progress</c>.</summary>
internal sealed class SnakeCaseEnumConverter<TEnum>() : ValueConverter<TEnum, string>(
    value => ToStore[value],
    stored => FromStore[stored])
    where TEnum : struct, Enum
{
    private static readonly Dictionary<TEnum, string> ToStore =
        Enum.GetValues<TEnum>().ToDictionary(value => value, value => Naming.SnakeCase(value.ToString()));

    /// <summary>Every stored value, in declaration order.</summary>
    public static IEnumerable<string> StoredValues => ToStore.Values;

    public static string Stored(TEnum value) => ToStore[value];

    public static bool TryParse(string? stored, out TEnum value) => FromStore.TryGetValue(stored ?? "", out value);

    private static readonly Dictionary<string, TEnum> FromStore = ToStore.ToDictionary(pair => pair.Value, pair => pair.Key);
}
