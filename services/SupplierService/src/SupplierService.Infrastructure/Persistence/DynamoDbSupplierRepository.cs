using System.Globalization;
using System.Text;
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orbit.BuildingBlocks.DynamoDb;
using Orbit.BuildingBlocks.Errors;
using SupplierService.Application.Abstractions;
using SupplierService.Domain.Entities;

namespace SupplierService.Infrastructure.Persistence;

public sealed class DynamoDbSupplierRepository(
    IAmazonDynamoDB dynamoDb,
    IOptions<DynamoDbOptions> optionsAccessor,
    ILogger<DynamoDbSupplierRepository> logger) : ISupplierRepository
{
    private const string StatusIndex = "ByStatusAndUpdated";
    private const string OutboxPk = "OUTBOX#AUDIT";
    private string TableName => optionsAccessor.Value.TableName;

    public async Task<CreateSupplierPersistenceResult> CreateAsync(
        Supplier supplier,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        Dictionary<string, AttributeValue> supplierItem = MapFromDomain(supplier);

        try
        {
            if (string.IsNullOrWhiteSpace(idempotencyKey))
            {
                await dynamoDb.PutItemAsync(new PutItemRequest
                {
                    TableName = TableName,
                    Item = supplierItem,
                    ConditionExpression = "attribute_not_exists(PK)"
                }, cancellationToken);

                return new CreateSupplierPersistenceResult(supplier, CreatedFromIdempotency: false);
            }

            string idempPk = BuildIdempotencyPk(idempotencyKey);
            long ttlEpoch = DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds();

            await dynamoDb.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems =
                [
                    new TransactWriteItem
                    {
                        Put = new Put
                        {
                            TableName = TableName,
                            Item = supplierItem,
                            ConditionExpression = "attribute_not_exists(PK)"
                        }
                    },
                    new TransactWriteItem
                    {
                        Put = new Put
                        {
                            TableName = TableName,
                            Item = new Dictionary<string, AttributeValue>
                            {
                                ["PK"] = new AttributeValue { S = idempPk },
                                ["SK"] = new AttributeValue { S = "META" },
                                ["supplier_id"] = new AttributeValue { S = supplier.SupplierId },
                                ["ttl_epoch"] = new AttributeValue { N = ttlEpoch.ToString(CultureInfo.InvariantCulture) }
                            },
                            ConditionExpression = "attribute_not_exists(PK)"
                        }
                    }
                ]
            }, cancellationToken);

            return new CreateSupplierPersistenceResult(supplier, CreatedFromIdempotency: false);
        }
        catch (TransactionCanceledException) when (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            Supplier? existing = await TryGetIdempotentSupplierAsync(idempotencyKey, cancellationToken);
            if (existing is not null)
            {
                return new CreateSupplierPersistenceResult(existing, CreatedFromIdempotency: true);
            }

            throw new OrbitConflictException("SUPPLIER_CREATE_CONFLICT", "Supplier creation conflicted with an existing record.", null);
        }
        catch (Exception ex) when (ex is not OrbitException)
        {
            logger.LogError(ex, "DynamoDB error creating Supplier {SupplierId}", supplier.SupplierId);
            throw new OrbitDependencyUnavailableException("PERSISTENCE_UNAVAILABLE", "Unable to persist supplier record.", ex);
        }
    }

    public async Task<Supplier?> GetByIdAsync(string supplierId, CancellationToken cancellationToken)
    {
        GetItemResponse response = await dynamoDb.GetItemAsync(new GetItemRequest
        {
            TableName = TableName,
            Key = new Dictionary<string, AttributeValue>
            {
                ["PK"] = new AttributeValue { S = BuildSupplierPk(supplierId) },
                ["SK"] = new AttributeValue { S = "META" }
            },
            ConsistentRead = true
        }, cancellationToken);

        return response.IsItemSet && response.Item.Count > 0
            ? MapToDomain(response.Item)
            : null;
    }

    public async Task<PagedSuppliersResult> ListAsync(
        string? status,
        int limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        Dictionary<string, AttributeValue> values = new()
        {
            [":gsi1pk"] = new AttributeValue { S = "TYPE#SUPPLIER" }
        };

        string keyCondition = "GSI1PK = :gsi1pk";
        if (!string.IsNullOrWhiteSpace(status))
        {
            keyCondition = "GSI1PK = :gsi1pk AND begins_with(GSI1SK, :statusPrefix)";
            values[":statusPrefix"] = new AttributeValue { S = $"{status}#" };
        }

        QueryResponse response = await dynamoDb.QueryAsync(new QueryRequest
        {
            TableName = TableName,
            IndexName = StatusIndex,
            KeyConditionExpression = keyCondition,
            ExpressionAttributeValues = values,
            ScanIndexForward = false,
            Limit = limit,
            ExclusiveStartKey = DecodeCursor(cursor)
        }, cancellationToken);

        List<Supplier> items = response.Items.Select(MapToDomain).ToList();
        return new PagedSuppliersResult(items, EncodeCursor(response.LastEvaluatedKey), limit);
    }

    public async Task EnqueueAuditOutboxAsync(AuditOutboxItem item, CancellationToken cancellationToken)
    {
        Dictionary<string, AttributeValue> attrs = new()
        {
            ["PK"] = new AttributeValue { S = OutboxPk },
            ["SK"] = new AttributeValue { S = item.OutboxSk },
            ["event_id"] = new AttributeValue { S = item.EventId },
            ["correlation_id"] = new AttributeValue { S = item.CorrelationId },
            ["actor_type"] = new AttributeValue { S = item.ActorType },
            ["actor_id"] = new AttributeValue { S = item.ActorId },
            ["source_service"] = new AttributeValue { S = item.SourceService },
            ["action"] = new AttributeValue { S = item.Action },
            ["resource_type"] = new AttributeValue { S = item.ResourceType },
            ["resource_id"] = new AttributeValue { S = item.ResourceId },
            ["payload_json"] = new AttributeValue { S = item.PayloadJson },
            ["created_at_utc"] = new AttributeValue { S = item.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture) },
            ["retry_count"] = new AttributeValue { N = item.RetryCount.ToString(CultureInfo.InvariantCulture) }
        };

        if (!string.IsNullOrWhiteSpace(item.ActorRole))
        {
            attrs["actor_role"] = new AttributeValue { S = item.ActorRole };
        }

        if (!string.IsNullOrWhiteSpace(item.PreviousState))
        {
            attrs["previous_state"] = new AttributeValue { S = item.PreviousState };
        }

        if (!string.IsNullOrWhiteSpace(item.NewState))
        {
            attrs["new_state"] = new AttributeValue { S = item.NewState };
        }

        await dynamoDb.PutItemAsync(new PutItemRequest
        {
            TableName = TableName,
            Item = attrs
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<AuditOutboxItem>> GetPendingAuditOutboxAsync(
        int maxItems,
        CancellationToken cancellationToken)
    {
        QueryResponse response = await dynamoDb.QueryAsync(new QueryRequest
        {
            TableName = TableName,
            KeyConditionExpression = "PK = :pk",
            ExpressionAttributeValues = new Dictionary<string, AttributeValue>
            {
                [":pk"] = new AttributeValue { S = OutboxPk }
            },
            Limit = maxItems,
            ScanIndexForward = true
        }, cancellationToken);

        return response.Items.Select(item => new AuditOutboxItem(
            item["SK"].S,
            item["event_id"].S,
            item["correlation_id"].S,
            item["actor_type"].S,
            item["actor_id"].S,
            item.TryGetValue("actor_role", out AttributeValue? role) ? role.S : null,
            item["source_service"].S,
            item["action"].S,
            item["resource_type"].S,
            item["resource_id"].S,
            item.TryGetValue("previous_state", out AttributeValue? prev) ? prev.S : null,
            item.TryGetValue("new_state", out AttributeValue? next) ? next.S : null,
            item["payload_json"].S,
            DateTimeOffset.Parse(item["created_at_utc"].S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            int.Parse(item["retry_count"].N, CultureInfo.InvariantCulture))).ToList();
    }

    public async Task DeleteAuditOutboxAsync(string outboxSk, CancellationToken cancellationToken)
    {
        await dynamoDb.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = TableName,
            Key = new Dictionary<string, AttributeValue>
            {
                ["PK"] = new AttributeValue { S = OutboxPk },
                ["SK"] = new AttributeValue { S = outboxSk }
            }
        }, cancellationToken);
    }

    private async Task<Supplier?> TryGetIdempotentSupplierAsync(string idempotencyKey, CancellationToken cancellationToken)
    {
        GetItemResponse idemp = await dynamoDb.GetItemAsync(new GetItemRequest
        {
            TableName = TableName,
            Key = new Dictionary<string, AttributeValue>
            {
                ["PK"] = new AttributeValue { S = BuildIdempotencyPk(idempotencyKey) },
                ["SK"] = new AttributeValue { S = "META" }
            },
            ConsistentRead = true
        }, cancellationToken);

        if (!idemp.IsItemSet || !idemp.Item.TryGetValue("supplier_id", out AttributeValue? supId))
        {
            return null;
        }

        return await GetByIdAsync(supId.S, cancellationToken);
    }

    private static string BuildSupplierPk(string supplierId) => $"SUP#{supplierId}";
    private static string BuildIdempotencyPk(string idempotencyKey) => $"IDEMP#SUPPLIER#{idempotencyKey}";

    private static Dictionary<string, AttributeValue> MapFromDomain(Supplier supplier)
    {
        Dictionary<string, AttributeValue> item = new()
        {
            ["PK"] = new AttributeValue { S = BuildSupplierPk(supplier.SupplierId) },
            ["SK"] = new AttributeValue { S = "META" },
            ["GSI1PK"] = new AttributeValue { S = "TYPE#SUPPLIER" },
            ["GSI1SK"] = new AttributeValue { S = $"{supplier.OnboardingStatus}#{supplier.CreatedAt:O}#{supplier.SupplierId}" },
            ["supplier_id"] = new AttributeValue { S = supplier.SupplierId },
            ["legal_name"] = new AttributeValue { S = supplier.LegalName },
            ["country_code"] = new AttributeValue { S = supplier.CountryCode },
            ["risk_tier"] = new AttributeValue { S = supplier.RiskTier.ToString() },
            ["onboarding_status"] = new AttributeValue { S = supplier.OnboardingStatus.ToString() },
            ["version"] = new AttributeValue { N = supplier.Version.ToString(CultureInfo.InvariantCulture) },
            ["created_at"] = new AttributeValue { S = supplier.CreatedAt.ToString("O", CultureInfo.InvariantCulture) },
            ["updated_at"] = new AttributeValue { S = supplier.UpdatedAt.ToString("O", CultureInfo.InvariantCulture) }
        };

        if (!string.IsNullOrWhiteSpace(supplier.TaxId))
        {
            item["tax_id"] = new AttributeValue { S = supplier.TaxId };
        }

        if (!string.IsNullOrWhiteSpace(supplier.RegistrationNumber))
        {
            item["registration_number"] = new AttributeValue { S = supplier.RegistrationNumber };
        }

        return item;
    }

    private static Supplier MapToDomain(Dictionary<string, AttributeValue> item)
    {
        return Supplier.Rehydrate(
            item["supplier_id"].S,
            item["legal_name"].S,
            item["country_code"].S,
            item.TryGetValue("tax_id", out AttributeValue? taxId) ? taxId.S : null,
            item.TryGetValue("registration_number", out AttributeValue? regNo) ? regNo.S : null,
            Enum.Parse<RiskTier>(item["risk_tier"].S, ignoreCase: true),
            Enum.Parse<SupplierStatus>(item["onboarding_status"].S, ignoreCase: true),
            int.Parse(item["version"].N, CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(item["created_at"].S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            DateTimeOffset.Parse(item["updated_at"].S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
    }

    private static string? EncodeCursor(Dictionary<string, AttributeValue>? lastKey)
    {
        if (lastKey is null || lastKey.Count == 0)
        {
            return null;
        }

        Dictionary<string, string> plain = lastKey.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.S);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(plain)))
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

            return dict.ToDictionary(kvp => kvp.Key, kvp => new AttributeValue { S = kvp.Value });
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
