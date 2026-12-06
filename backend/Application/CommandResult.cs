namespace WorkflowApp.Application;

/// <summary>Why a command did not succeed. The API maps each kind to a status and problem code (contracts/errors.md).</summary>
public enum ProblemKind
{
    NotFound,
    ValidationFailed,
    InvalidIdempotencyKey,
    VersionConflict,
    IdempotencyMismatch,
    RequestInProgress,
    InvalidTransition,
    AssigneeNotMember,
    InvalidCursor,
}

/// <param name="Errors">Field errors, for <see cref="ProblemKind.ValidationFailed"/> and the 422 kinds.</param>
/// <param name="Detail">Kind-specific data: the current resource for a version conflict, the original ID for a mismatch.</param>
public sealed record CommandProblem(ProblemKind Kind, IReadOnlyDictionary<string, string[]>? Errors = null, object? Detail = null);

/// <summary>A command's outcome: a value (possibly an idempotent replay) or a problem.</summary>
public sealed record CommandResult<T>(T? Value, CommandProblem? Problem, bool Replayed = false)
{
    public static CommandResult<T> Ok(T value, bool replayed = false) => new(value, null, replayed);

    public static CommandResult<T> Fail(ProblemKind kind, IReadOnlyDictionary<string, string[]>? errors = null, object? detail = null) =>
        new(default, new CommandProblem(kind, errors, detail));
}

/// <summary>Collects field errors in the order fields are checked.</summary>
public sealed class FieldErrors
{
    private readonly Dictionary<string, string[]> _errors = [];

    public bool Any => _errors.Count > 0;

    public IReadOnlyDictionary<string, string[]> All => _errors;

    public FieldErrors Add(string field, params string[] messages)
    {
        if (messages.Length > 0)
        {
            _errors[field] = messages;
        }
        return this;
    }
}
