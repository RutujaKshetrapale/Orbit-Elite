using Amazon.DynamoDBv2;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Orbit.BuildingBlocks;
using Orbit.BuildingBlocks.Contracts.Audit.V1;
using Orbit.BuildingBlocks.Correlation;
using Orbit.BuildingBlocks.DynamoDb;
using SupplierService.Api.Contracts;
using SupplierService.Application.Abstractions;
using SupplierService.Application.Commands;
using SupplierService.Application.Queries;
using SupplierService.Domain.Entities;
using SupplierService.Infrastructure.BackgroundServices;
using SupplierService.Infrastructure.Grpc;
using SupplierService.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.AddOrbitServiceDefaults("SupplierService");

builder.Services.AddOptions<DynamoDbOptions>()
    .Bind(builder.Configuration.GetSection(DynamoDbOptions.SectionName))
    .Validate(o => !string.IsNullOrWhiteSpace(o.TableName), "DynamoDb:TableName must be configured.")
    .ValidateOnStart();

builder.Services.AddOptions<AuditServiceOptions>()
    .Bind(builder.Configuration.GetSection(AuditServiceOptions.SectionName))
    .Validate(o => Uri.TryCreate(o.GrpcEndpoint, UriKind.Absolute, out _), "AuditService:GrpcEndpoint must be a valid URI.")
    .ValidateOnStart();

builder.Services.AddOptions<AuditOutboxOptions>()
    .Bind(builder.Configuration.GetSection(AuditOutboxOptions.SectionName))
    .Validate(o => o.MaxRetryAttempts is >= 1 and <= 50, "AuditOutbox:MaxRetryAttempts must be between 1 and 50.")
    .Validate(o => o.PollIntervalSeconds >= 1 && o.BaseBackoffSeconds >= 1 && o.MaxBackoffSeconds >= o.BaseBackoffSeconds, "AuditOutbox backoff settings are invalid.")
    .Validate(o => o.LeaseDurationSeconds >= 5 && o.BatchSize is >= 1 and <= 100, "AuditOutbox lease/batch settings are invalid.")
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddSingleton<IAmazonDynamoDB>(sp =>
    DynamoDbClientFactory.Create(sp.GetRequiredService<IOptions<DynamoDbOptions>>()));

builder.Services.AddHealthChecks()
    .AddCheck<DynamoDbHealthCheck>("dynamodb", tags: ["ready"]);

builder.Services.AddGrpcClient<AuditGrpc.AuditGrpcClient>((sp, options) =>
{
    AuditServiceOptions auditOptions = sp.GetRequiredService<IOptions<AuditServiceOptions>>().Value;
    options.Address = new Uri(auditOptions.GrpcEndpoint);
})
.AddInterceptor<CorrelationIdClientInterceptor>()
.AddStandardResilienceHandler(options =>
{
    options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(2);
    options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(5);
    options.Retry.MaxRetryAttempts = 2;
});

builder.Services.AddScoped<ISupplierRepository, DynamoDbSupplierRepository>();
builder.Services.AddScoped<IAuditClient, GrpcAuditClient>();
builder.Services.AddValidatorsFromAssemblyContaining<CreateSupplierValidator>();
builder.Services.AddScoped<CreateSupplierHandler>();
builder.Services.AddScoped<GetSupplierHandler>();
builder.Services.AddHostedService<SupplierTableInitializer>();
builder.Services.AddHostedService<AuditOutboxRelayService>();

var app = builder.Build();

app.UseOrbitServiceDefaults("SupplierService");

RouteGroupBuilder api = app.MapGroup("/api/v1");

api.MapPost("/suppliers", async (
    [FromBody] CreateSupplierHttpRequest request,
    [FromHeader(Name = CorrelationIdHeaders.IdempotencyKeyHeader)] string? idempotencyKey,
    [FromHeader(Name = "X-Actor-Id")] string? actorId,
    CreateSupplierHandler handler,
    HttpResponse httpResponse,
    CancellationToken cancellationToken) =>
{
    CreateSupplierOutcome outcome = await handler.HandleAsync(
        new CreateSupplierCommand(
            request.LegalName,
            request.CountryCode,
            request.TaxId,
            request.RegistrationNumber,
            request.RiskTier,
            idempotencyKey,
            actorId ?? "local-analyst"),
        cancellationToken);

    httpResponse.Headers[CorrelationIdHeaders.AuditStatusHeader] = outcome.AuditStatus;
    SupplierDto dto = SupplierDto.FromDomain(outcome.Supplier);

    return outcome.Created
        ? Results.Created($"/api/v1/suppliers/{dto.SupplierId}", dto)
        : Results.Ok(dto);
})
.WithName("CreateSupplier")
.WithTags("Suppliers");

api.MapGet("/suppliers", async (
    [FromQuery(Name = "status")] string? status,
    [FromQuery(Name = "limit")] int? limit,
    [FromQuery(Name = "cursor")] string? cursor,
    GetSupplierHandler handler,
    CancellationToken cancellationToken) =>
{
    PagedSuppliersResult result = await handler.ListAsync(
        status,
        limit ?? 25,
        cursor,
        cancellationToken);

    return Results.Ok(new PagedSuppliersResponse(
        result.Items.Select(SupplierDto.FromDomain).ToList(),
        result.NextCursor,
        result.Limit));
})
.WithName("ListSuppliers")
.WithTags("Suppliers");

api.MapGet("/suppliers/{supplier_id}", async (
    [FromRoute(Name = "supplier_id")] string supplierId,
    GetSupplierHandler handler,
    CancellationToken cancellationToken) =>
{
    Supplier supplier = await handler.GetByIdAsync(supplierId, cancellationToken);
    return Results.Ok(SupplierDto.FromDomain(supplier));
})
.WithName("GetSupplierById")
.WithTags("Suppliers");

app.Run();

public partial class Program;
