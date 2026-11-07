using System.Text.RegularExpressions;

namespace WorkflowApp.Application.Validation;

/// <summary>
/// Field limits (R32), counted after trimming: callers pass trimmed values, which are also what gets stored. A unit test asserts these equal contracts/limits.json, which the
/// frontend imports, so both sides enforce the same rules (R17).
/// </summary>
public static partial class Limits
{
    public const int TitleMin = 1;
    public const int TitleMax = 200;
    public const int DescriptionMax = 10_000;
    public const int CommentMin = 1;
    public const int CommentMax = 5_000;
    public const int IdempotencyKeyMin = 8;
    public const int IdempotencyKeyMax = 128;
    public const string IdempotencyKeyPattern = "^[A-Za-z0-9_-]+$";
    public const int PageSizeMax = 100;
    public const int TicketPageSizeDefault = 25;
    public const int TimelinePageSizeDefault = 50;

    public static string[] ValidateTitle(string trimmedTitle) => Length(trimmedTitle, TitleMin, TitleMax, "Enter a title.");

    public static string[] ValidateDescription(string trimmedDescription) => Length(trimmedDescription, 0, DescriptionMax, "");

    public static string[] ValidateComment(string trimmedBody) => Length(trimmedBody, CommentMin, CommentMax, "Enter a comment.");

    public static bool IsValidIdempotencyKey(string? key) =>
        key is { Length: >= IdempotencyKeyMin and <= IdempotencyKeyMax } && KeyPattern().IsMatch(key);

    private static string[] Length(string value, int min, int max, string emptyMessage) =>
        value.Length < min ? [emptyMessage]
        : value.Length > max ? [$"Use at most {max} characters."]
        : [];

    [GeneratedRegex(IdempotencyKeyPattern)]
    private static partial Regex KeyPattern();
}
