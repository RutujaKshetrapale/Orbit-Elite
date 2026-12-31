using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Orbit.BuildingBlocks.Correlation;
using Orbit.BuildingBlocks.Errors;
using Orbit.BuildingBlocks.Health;
using Serilog;
using Serilog.Formatting.Compact;

namespace Orbit.BuildingBlocks;

public static class ServiceDefaultsExtensions
{
    public const string LocalCorsPolicyName = "OrbitLocalCors";

    public static WebApplicationBuilder AddOrbitServiceDefaults(
        this WebApplicationBuilder builder,
        string serviceName)
    {
        builder.Host.UseSerilog((context, services, configuration) =>
        {
            configuration
                .ReadFrom.Configuration(context.Configuration)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("ServiceName", serviceName)
                .Enrich.WithProperty("Environment", context.HostingEnvironment.EnvironmentName)
                .WriteTo.Console(new CompactJsonFormatter());
        });

        builder.Services.AddSingleton<ICorrelationIdAccessor, CorrelationIdAccessor>();
        builder.Services.AddSingleton<CorrelationIdClientInterceptor>();
        builder.Services.AddSingleton<CorrelationIdServerInterceptor>();

        builder.Services.AddExceptionHandler<OrbitExceptionHandler>();
        builder.Services.AddProblemDetails();

        builder.Services.AddOpenApi();

        string[] allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
            ?? ["http://localhost:5173", "http://127.0.0.1:5173", "http://localhost:3000"];

        builder.Services.AddCors(options =>
        {
            options.AddPolicy(LocalCorsPolicyName, policy =>
            {
                policy.WithOrigins(allowedOrigins)
                    .WithMethods("GET", "POST", "OPTIONS")
                    .WithHeaders(
                        "Content-Type",
                        "Authorization",
                        CorrelationIdHeaders.HeaderName,
                        CorrelationIdHeaders.IdempotencyKeyHeader,
                        "X-Actor-Id")
                    .WithExposedHeaders(
                        CorrelationIdHeaders.HeaderName,
                        CorrelationIdHeaders.AuditStatusHeader);
            });
        });

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation())
            .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation());

        builder.Services.AddHealthChecks();
        builder.Services.AddGrpc(options =>
        {
            options.Interceptors.Add<CorrelationIdServerInterceptor>();
        });
        builder.Services.AddGrpcHealthChecks();

        return builder;
    }

    public static WebApplication UseOrbitServiceDefaults(
        this WebApplication app,
        string serviceName)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseExceptionHandler();
        app.UseCors(LocalCorsPolicyName);

        if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Local"))
        {
            app.MapOpenApi();
        }

        app.MapOrbitHealthEndpoints(serviceName, app.Environment);
        app.MapGrpcHealthChecksService();

        return app;
    }
}
