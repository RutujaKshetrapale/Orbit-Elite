using Amazon.DynamoDBv2;
using AuditService.Api.Contracts;
using AuditService.Api.Grpc;
using AuditService.Application.Abstractions;
using AuditService.Application.Commands;
using AuditService.Application.Queries;
using AuditService.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Orbit.BuildingBlocks;
using Orbit.BuildingBlocks.Correlation;
using Orbit.BuildingBlocks.DynamoDb;

var builder = WebApplication.CreateBuilder(args);

builder.AddOrbitServiceDefaults("AuditService");

builder.Services.AddOptions<DynamoDbOptions>()
    .Bind(builder.Configuration.GetSection(DynamoDbOptions.SectionName))
    .Validate(o => !string.IsNullOrWhiteSpace(o.TableName), "DynamoDb:TableName must be configured.")
    .ValidateOnStart();

builder.Services.AddSingleton<IAmazonDynamoDB>(sp =>
    DynamoDbClientFactory.Create(sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<DynamoDbOptions>>()));

builder.Services.AddHealthChecks()
    .AddCheck<DynamoDbHealthCheck>("dynamodb", tags: ["ready"]);

builder.Services.AddScoped<IAuditRepository, DynamoDbAuditRepository>();
builder.Services.AddValidatorsFromAssemblyContaining<RecordAuditEventValidator>();
builder.Services.AddScoped<RecordAuditEventHandler>();
builder.Services.AddScoped<GetAuditEventsHandler>();
builder.Services.AddHostedService<AuditTableInitializer>();

var app = builder.Build();

app.UseOrbitServiceDefaults("AuditService");
app.MapGrpcService<AuditGrpcService>();

RouteGroupBuilder api = app.MapGroup("/api/v1");

api.MapPost("/audit-events", async (
    [FromBody] RecordAuditEventHttpRequest request,
    RecordAuditEventHandler handler,
    ICorrelationIdAccessor correlationIdAccessor,
    CancellationToken cancellationToken) =>
{
    AuditAppendResult result = await handler.HandleAsync(
        new RecordAuditEventCommand(
            request.EventId,
            correlationIdAccessor.CorrelationId,
            request.ActorType,
            request.ActorId,
            request.ActorRole,
            request.SourceService,
            request.Action,
            request.ResourceType,
            request.ResourceId,
            request.PreviousState,
            request.NewState,
            request.PayloadJson,
            TimestampUtc: null),
        cancellationToken);

    AuditEventDto dto = AuditEventDto.FromDomain(result.Event);
    return result.AlreadyExisted
        ? Results.Ok(dto)
        : Results.Created($"/api/v1/audit-events?resource_type={dto.ResourceType}&resource_id={dto.ResourceId}", dto);
})
.WithName("RecordAuditEvent")
.WithTags("Audit");

api.MapGet("/audit-events", async (
    [FromQuery(Name = "resource_type")] string? resourceType,
    [FromQuery(Name = "resource_id")] string? resourceId,
    [FromQuery(Name = "date")] string? date,
    [FromQuery(Name = "limit")] int? limit,
    [FromQuery(Name = "cursor")] string? cursor,
    GetAuditEventsHandler handler,
    CancellationToken cancellationToken) =>
{
    PagedAuditResult result = await handler.GetAsync(
        resourceType,
        resourceId,
        date,
        limit ?? 25,
        cursor,
        cancellationToken);

    return Results.Ok(new PagedAuditResponse(
        result.Items.Select(AuditEventDto.FromDomain).ToList(),
        result.NextCursor,
        result.Limit));
})
.WithName("ListAuditEvents")
.WithTags("Audit");

api.MapGet("/cases/{case_id}/audit-events", async (
    [FromRoute(Name = "case_id")] string caseId,
    [FromQuery(Name = "limit")] int? limit,
    [FromQuery(Name = "cursor")] string? cursor,
    GetAuditEventsHandler handler,
    CancellationToken cancellationToken) =>
{
    PagedAuditResult result = await handler.GetByCaseAsync(
        caseId,
        limit ?? 25,
        cursor,
        cancellationToken);

    return Results.Ok(new PagedAuditResponse(
        result.Items.Select(AuditEventDto.FromDomain).ToList(),
        result.NextCursor,
        result.Limit));
})
.WithName("ListCaseAuditEvents")
.WithTags("Audit");

app.Run();

public partial class Program;
