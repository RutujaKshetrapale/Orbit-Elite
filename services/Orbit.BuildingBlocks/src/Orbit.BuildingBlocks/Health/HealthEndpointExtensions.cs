using System.Net.Mime;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Orbit.BuildingBlocks.Health;

public static class HealthEndpointExtensions
{
    public static IEndpointRouteBuilder MapOrbitHealthEndpoints(
        this IEndpointRouteBuilder endpoints,
        string serviceName,
        IHostEnvironment environment,
        string version = "1.0.0")
    {
        endpoints.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = async (context, _) =>
            {
                context.Response.ContentType = MediaTypeNames.Application.Json;
                await context.Response.WriteAsync(JsonSerializer.Serialize(new
                {
                    status = "healthy",
                    service = serviceName,
                    timestamp = DateTimeOffset.UtcNow
                }));
            }
        }).AllowAnonymous();

        endpoints.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready"),
            ResponseWriter = async (context, report) =>
            {
                context.Response.ContentType = MediaTypeNames.Application.Json;
                var payload = new
                {
                    status = report.Status == HealthStatus.Healthy ? "ready" : "not_ready",
                    service = serviceName,
                    checks = report.Entries.ToDictionary(
                        entry => entry.Key,
                        entry => entry.Value.Status.ToString().ToLowerInvariant()),
                    timestamp = DateTimeOffset.UtcNow
                };
                await context.Response.WriteAsync(JsonSerializer.Serialize(payload));
            }
        }).AllowAnonymous();

        endpoints.MapGet("/api/v1/health", async (HealthCheckService healthCheckService, CancellationToken cancellationToken) =>
        {
            HealthReport report = await healthCheckService.CheckHealthAsync(
                check => check.Tags.Contains("ready"),
                cancellationToken);

            bool isHealthy = report.Status == HealthStatus.Healthy;
            var payload = new
            {
                status = isHealthy ? "ok" : "degraded",
                service = serviceName,
                environment = environment.EnvironmentName,
                version
            };

            return isHealthy
                ? Results.Ok(payload)
                : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
        })
        .AllowAnonymous()
        .WithName("GetHealth")
        .WithTags("System");

        return endpoints;
    }
}
