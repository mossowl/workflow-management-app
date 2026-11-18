using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using WorkflowApp.Persistence;

namespace WorkflowApp.Api.Diagnostics;

/// <summary>
/// Counts the SQL commands each request sends and returns the count as <c>X-Query-Count</c> (KTD19). Registered only
/// when <c>Diagnostics:QueryCount</c> is true, which perf runs set; commands outside a request (the worker) are not
/// counted.
/// </summary>
public sealed class QueryCountInterceptor(IHttpContextAccessor http) : DbCommandInterceptor
{
    /// <summary>The per-request count, kept in <see cref="HttpContext.Items"/>.</summary>
    internal sealed class Counter
    {
        public int Value;
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Count();
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Count();
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Count();
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Count();
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Count();
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Count();
        return ValueTask.FromResult(result);
    }

    private void Count()
    {
        if (http.HttpContext?.Items[typeof(Counter)] is Counter counter)
        {
            Interlocked.Increment(ref counter.Value);
        }
    }
}

/// <summary>Wires <see cref="QueryCountInterceptor"/> when <c>Diagnostics:QueryCount</c> is true.</summary>
public static class QueryCountSetup
{
    public const string ConfigurationKey = "Diagnostics:QueryCount";
    public const string HeaderName = "X-Query-Count";

    public static IServiceCollection AddQueryCounting(this IServiceCollection services, IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>(ConfigurationKey))
        {
            return services;
        }
        services.AddHttpContextAccessor();
        services.AddSingleton<QueryCountInterceptor>();
        services.ConfigureDbContext<AppDbContext>((provider, options) => options.AddInterceptors(provider.GetRequiredService<QueryCountInterceptor>()));
        return services;
    }

    /// <summary>Starts a count for each request and writes it as the header when the response starts.</summary>
    public static void UseQueryCounting(this WebApplication app)
    {
        if (!app.Configuration.GetValue<bool>(ConfigurationKey))
        {
            return;
        }
        app.Use((context, next) =>
        {
            var counter = new QueryCountInterceptor.Counter();
            context.Items[typeof(QueryCountInterceptor.Counter)] = counter;
            context.Response.OnStarting(() =>
            {
                context.Response.Headers[HeaderName] = Volatile.Read(ref counter.Value).ToString(CultureInfo.InvariantCulture);
                return Task.CompletedTask;
            });
            return next(context);
        });
    }
}
