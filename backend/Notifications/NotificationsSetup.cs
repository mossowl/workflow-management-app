using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace WorkflowApp.Notifications;

public static class NotificationsSetup
{
    /// <summary>The worker's services; the hosted worker itself runs only where <c>Notifications:WorkerEnabled</c> is true.</summary>
    public static IServiceCollection AddWorkflowNotifications(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<NotificationOptions>(configuration.GetSection(NotificationOptions.SectionName));
        services.AddScoped<WorkClaimer>();
        services.AddScoped<WorkProcessor>();
        services.AddSingleton<NotificationPump>();
        services.AddSingleton<IdempotencyPurge>();
        services.AddHostedService(provider => provider.GetRequiredService<IdempotencyPurge>());
        if (configuration.GetValue($"{NotificationOptions.SectionName}:{nameof(NotificationOptions.WorkerEnabled)}", true))
        {
            services.AddHostedService<NotificationWorker>();
        }
        return services;
    }
}
