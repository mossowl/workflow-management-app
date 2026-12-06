namespace WorkflowApp.Application;

public static class Clock
{
    /// <summary>
    /// Now, truncated to the microsecond precision PostgreSQL stores, so a value held in memory equals the one read
    /// back (cursors are built from stored timestamps).
    /// </summary>
    public static DateTimeOffset UtcNowMicros(this TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        return now.AddTicks(-(now.UtcTicks % TimeSpan.TicksPerMicrosecond));
    }
}
