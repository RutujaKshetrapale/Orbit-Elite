using System.Globalization;
using System.Text;
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using AuditService.Application.Abstractions;
using AuditService.Domain.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orbit.BuildingBlocks.DynamoDb;
using Orbit.BuildingBlocks.Errors;

namespace AuditService.Infrastructure.Persistence;

public sealed class DynamoDbAuditRepository(
    IAmazonDynamoDB dynamoDb,
    IOptions<DynamoDbOptions> optionsAccessor,
    ILogger<DynamoDbAuditRepository> logger) : IAuditRepository
{
    private const string DateBucketIndex = "ByDateBucket";
    private string TableName => optionsAccessor.Value.TableName;

    public async Task<AuditAppendResult> AppendAsync(AuditEvent auditEvent, CancellationToken cancellationToken)
    {
        string pk = BuildPartitionKey(auditEvent.ResourceType, auditEvent.ResourceId);
        string sk = $"AUDIT#{auditEvent.TimestampUtc:O}#{auditEvent.EventId}";
        string dateBucket = auditEvent.TimestampUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        Dictionary<string, AttributeValue> item = new()
        {
            ["PK"] = new AttributeValue { S = pk },
            ["SK"] = new AttributeValue { S = sk },
            ["GSI1PK"] = new AttributeValue { S = $"DATE#{dateBucket}" },
            ["GSI1SK"] = new AttributeValue { S = $"{auditEvent.TimestampUtc:O}#{auditEvent.EventId}" },
            ["event_id"] = new AttributeValue { S = auditEvent.EventId },
            ["correlation_id"] = new AttributeValue { S = auditEvent.CorrelationId },
            ["actor_type"] = new AttributeValue { S = auditEvent.ActorType.ToString() },
            ["actor_id"] = new AttributeValue { S = auditEvent.ActorId },
            ["source_service"] = new AttributeValue { S = auditEvent.SourceService },
            ["action"] = new AttributeValue { S = auditEvent.Action },
            ["resource_type"] = new AttributeValue { S = auditEvent.ResourceType },
            ["resource_id"] = new AttributeValue { S = auditEvent.ResourceId },
            ["payload_hash"] = new AttributeValue { S = auditEvent.PayloadHash },
            ["timestamp_utc"] = new AttributeValue { S = auditEvent.TimestampUtc.ToString("O", CultureInfo.InvariantCulture) }
        };

        if (!string.IsNullOrWhiteSpace(auditEvent.ActorRole))
        {
            item["actor_role"] = new AttributeValue { S = auditEvent.ActorRole };
        }

        if (!string.IsNullOrWhiteSpace(auditEvent.PreviousState))
        {
            item["previous_state"] = new AttributeValue { S = auditEvent.PreviousState };
        }

        if (!string.IsNullOrWhiteSpace(auditEvent.NewState))
        {
            item["new_state"] = new AttributeValue { S = auditEvent.NewState };
        }

        try
        {
            await dynamoDb.PutItemAsync(new PutItemRequest
            {
                TableName = TableName,
                Item = item,
                ConditionExpression = "attribute_not_exists(PK) AND attribute_not_exists(SK)"
            }, cancellationToken);

            logger.LogInformation(
                "Recorded append-only AuditEvent {EventId} action {Action} for {ResourceType}/{ResourceId}",
                auditEvent.EventId,
                auditEvent.Action,
                auditEvent.ResourceType,
                auditEvent.ResourceId);

            return new AuditAppendResult(auditEvent, AlreadyExisted: false);
        }
        catch (ConditionalCheckFailedException)
        {
            logger.LogInformation(
                "AuditEvent {EventId} already existed for {ResourceType}/{ResourceId}; treating append as idempotent",
                auditEvent.EventId,
                auditEvent.ResourceType,
                auditEvent.ResourceId);

            return new AuditAppendResult(auditEvent, AlreadyExisted: true);
        }
    }

    public async Task<PagedAuditResult> QueryByResourceAsync(
        string resourceType,
        string resourceId,
        int limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        QueryRequest request = new()
        {
            TableName = TableName,
            KeyConditionExpression = "PK = :pk AND begins_with(SK, :skPrefix)",
            ExpressionAttributeValues = new Dictionary<string, AttributeValue>
            {
                [":pk"] = new AttributeValue { S = BuildPartitionKey(resourceType, resourceId) },
                [":skPrefix"] = new AttributeValue { S = "AUDIT#" }
            },
            ScanIndexForward = false,
            Limit = limit,
            ExclusiveStartKey = DecodeCursor(cursor)
        };

        QueryResponse response = await dynamoDb.QueryAsync(request, cancellationToken);
        List<AuditEvent> items = (response.Items ?? []).Select(MapToDomain).ToList();
        return new PagedAuditResult(items, EncodeCursor(response.LastEvaluatedKey), limit);
    }

    public async Task<PagedAuditResult> QueryByDateBucketAsync(
        string dateBucketUtc,
        int limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        QueryRequest request = new()
        {
            TableName = TableName,
            IndexName = DateBucketIndex,
            KeyConditionExpression = "GSI1PK = :pk",
            ExpressionAttributeValues = new Dictionary<string, AttributeValue>
            {
                [":pk"] = new AttributeValue { S = $"DATE#{dateBucketUtc}" }
            },
            ScanIndexForward = false,
            Limit = limit,
            ExclusiveStartKey = DecodeCursor(cursor)
        };

        QueryResponse response = await dynamoDb.QueryAsync(request, cancellationToken);
        List<AuditEvent> items = (response.Items ?? []).Select(MapToDomain).ToList();
        return new PagedAuditResult(items, EncodeCursor(response.LastEvaluatedKey), limit);
    }

    private static string BuildPartitionKey(string resourceType, string resourceId)
        => $"{resourceType.Trim().ToUpperInvariant()}#{resourceId.Trim()}";

    private static AuditEvent MapToDomain(Dictionary<string, AttributeValue> item)
    {
        AuditActorType actorType = Enum.Parse<AuditActorType>(item["actor_type"].S, ignoreCase: true);
        DateTimeOffset timestampUtc = DateTimeOffset.Parse(item["timestamp_utc"].S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

        return AuditEvent.Rehydrate(
            item["event_id"].S,
            item["correlation_id"].S,
            actorType,
            item["actor_id"].S,
            item.TryGetValue("actor_role", out AttributeValue? role) ? role.S : null,
            item["source_service"].S,
            item["action"].S,
            item["resource_type"].S,
            item["resource_id"].S,
            item.TryGetValue("previous_state", out AttributeValue? prev) ? prev.S : null,
            item.TryGetValue("new_state", out AttributeValue? next) ? next.S : null,
            item["payload_hash"].S,
            timestampUtc);
    }

    private static string? EncodeCursor(Dictionary<string, AttributeValue>? lastKey)
    {
        if (lastKey is null || lastKey.Count == 0)
        {
            return null;
        }

        Dictionary<string, string> plain = lastKey.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.S);
        string json = JsonSerializer.Serialize(plain);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static Dictionary<string, AttributeValue>? DecodeCursor(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return null;
        }

        try
        {
            string padded = cursor.Replace('-', '+').Replace('_', '/');
            int mod = padded.Length % 4;
            if (mod > 0)
            {
                padded = padded.PadRight(padded.Length + (4 - mod), '=');
            }

            string json = Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            Dictionary<string, string>? dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (dict is null || dict.Count == 0)
            {
                throw new OrbitBadRequestException("INVALID_CURSOR", "The pagination cursor is invalid.");
            }

            return dict.ToDictionary(
                kvp => kvp.Key,
                kvp => new AttributeValue { S = kvp.Value });
        }
        catch (OrbitException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new OrbitBadRequestException("INVALID_CURSOR", "The pagination cursor is malformed.");
        }
    }
}
