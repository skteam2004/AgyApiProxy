using AgyApiProxy.Options;
using AgyApiProxy.Services;
using Microsoft.Extensions.Options;

namespace AgyApiProxy.Endpoints;

public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/health", async (
            IAgyCliRunner runner,
            IOptions<AgyProxyOptions> options,
            CancellationToken ct) =>
        {
            var cliOk = await runner.CheckHealthAsync(ct);
            return Results.Ok(new
            {
                status = cliOk ? "healthy" : "degraded",
                cliAvailable = cliOk,
                defaultModel = options.Value.DefaultModel,
                activeRequests = runner.ActiveRequests,
                maxConcurrentRequests = options.Value.MaxConcurrentRequests,
                authEnabled = options.Value.ApiKeys.Count > 0
            });
        })
        .WithTags("System")
        .WithName("HealthCheck")
        .WithSummary("Health check");
    }
}
