using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using WorkflowApp.Api.Auth;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;

namespace WorkflowApp.Backend.IntegrationTests.Auth;

/// <summary>
/// Every state-changing /api endpoint must validate the anti-forgery header (KTD5). New endpoints fail this test
/// unless they are mapped inside a group that requires it.
/// </summary>
public sealed class AntiforgeryCoverageTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static readonly string[] UnsafeMethods = ["POST", "PUT", "PATCH", "DELETE"];

    // Test-only, never mapped in Production, and called without a session.
    private static readonly string[] Exempt = ["/api/test/reset"];

    [Fact]
    public async Task Every_unsafe_api_endpoint_requires_the_antiforgery_header()
    {
        await using var factory = AppFactory.WithResetEndpoint(database.AppConnectionString);
        _ = factory.Server; // build the host so endpoints are registered

        var unsafeEndpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => ("/" + e.RoutePattern.RawText?.TrimStart('/')).StartsWith("/api", StringComparison.Ordinal))
            // An endpoint without method metadata accepts every method, so it counts as unsafe.
            .Where(e => e.Metadata.GetMetadata<IHttpMethodMetadata>() is not { } methods || methods.HttpMethods.Any(UnsafeMethods.Contains))
            .ToList();

        Assert.NotEmpty(unsafeEndpoints);
        Assert.Contains(unsafeEndpoints, e => Exempt.Contains(Route(e)));
        Assert.All(
            unsafeEndpoints.Where(e => !Exempt.Contains(Route(e))),
            e => Assert.True(e.Metadata.GetMetadata<AntiforgeryFilter.RequiresHeader>() is not null, $"{Route(e)} lacks the anti-forgery filter"));
    }

    private static string Route(RouteEndpoint endpoint) => "/" + endpoint.RoutePattern.RawText!.TrimStart('/');
}
