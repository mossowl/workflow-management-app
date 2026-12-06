using Microsoft.AspNetCore.Http;

namespace WorkflowApp.Persistence.Sessions;

/// <summary>The <c>Session</c> configuration section (R5, KTD4).</summary>
public sealed class SessionSettings
{
    public const string SectionName = "Session";

    /// <summary>A session unused for this long is rejected.</summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>A session older than this is rejected however active it is.</summary>
    public TimeSpan AbsoluteLifetime { get; set; } = TimeSpan.FromHours(8);

    /// <summary><c>Always</c> in deployment; <c>SameAsRequest</c> on the plain-HTTP compose network and in development.</summary>
    public CookieSecurePolicy CookieSecurePolicy { get; set; } = CookieSecurePolicy.Always;
}
