using Microsoft.Extensions.DependencyInjection;
using WorkflowApp.Application.Comments;
using WorkflowApp.Application.Memberships;
using WorkflowApp.Application.Notifications;
using WorkflowApp.Application.Tickets;

namespace WorkflowApp.Application;

public static class ApplicationSetup
{
    /// <summary>Handlers are plain classes, one instance per request (KTD3).</summary>
    public static IServiceCollection AddWorkflowApplication(this IServiceCollection services) => services
        .AddScoped<RemoveMember>()
        .AddScoped<CreateTicket>()
        .AddScoped<UpdateTicket>()
        .AddScoped<ListTickets>()
        .AddScoped<GetTicketDetail>()
        .AddScoped<AddComment>()
        .AddScoped<NotificationQueries>();
}
