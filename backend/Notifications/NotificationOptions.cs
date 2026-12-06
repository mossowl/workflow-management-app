namespace WorkflowApp.Notifications;

/// <summary>The <c>Notifications</c> configuration section (KTD12).</summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>The <see cref="FaultInjection"/> value that simulates a crash between the notification and completion.</summary>
    public const string CrashAfterNotification = "crash-after-notification";

    /// <summary>Whether this process runs the background worker. Tests drive <see cref="NotificationPump"/> directly instead.</summary>
    public bool WorkerEnabled { get; set; } = true;

    public int BatchSize { get; set; } = 20;

    public TimeSpan ClaimDuration { get; set; } = TimeSpan.FromSeconds(60);

    public int MaxAttempts { get; set; } = 5;

    public TimeSpan IdleDelay { get; set; } = TimeSpan.FromSeconds(2);

    public TimeSpan MaxBackoff { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Test-only: <see cref="CrashAfterNotification"/>, or null.</summary>
    public string? FaultInjection { get; set; }
}
