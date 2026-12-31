using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orbit.BuildingBlocks.DynamoDb;
using Orbit.BuildingBlocks.Errors;
using SupplierService.Application.Abstractions;
using SupplierService.Application.Commands;
using SupplierService.Domain.Entities;

namespace SupplierService.Infrastructure.Persistence;

public sealed class DynamoDbSupplierRepository(
    IAmazonDynamoDB dynamoDb,
    IOptions<DynamoDbOptions> optionsAccessor,
    ILogger<DynamoDbSupplierRepository> logger) : ISupplierRepository
{
    private const string StatusIndex = "ByStatusAndUpdated";
    private const string OutboxPk = "OUTBOX#AUDIT";
    private const string DeadLetterPk = "OUTBOX#AUDIT#DLQ";
    private const int MaxOutboxQueryPages = 20;
    private const int MaxTransactionConflictAttempts = 4;
    private const int MaxErrorLength = 512;
    private string TableName => optionsAccessor.Value.TableName;

    public async Task<CreateSupplierPersistenceResult> CreateAsync(
        Supplier supplier,
        AuditOutboxItem outboxItem,
        string? idempotencyKey,
        string? requestHash,
        CancellationToken cancellationToken)
    {
        Dictionary<string, AttributeValue> supplierItem = MapFromDomain(supplier);
        Dictionary<string, AttributeValue> outboxAttrs = MapOutboxFromDomain(OutboxPk, outboxItem);

        List<TransactWriteItem> transactItems =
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
                    Item = outboxAttrs,
                    ConditionExpression = "attribute_not_exists(PK) AND attribute_not_exists(SK)"
                }
            }
        ];

        string? normalizedKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        string resolvedHash = string.IsNullOrWhiteSpace(requestHash)
            ? CreateSupplierRequestHasher.ComputeHash(supplier)
            : requestHash.Trim();

        if (normalizedKey is not null)
        {
            string idempPk = BuildIdempotencyPk(normalizedKey);
            long ttlEpoch = DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds();

            transactItems.Add(new TransactWriteItem
            {
                Put = new Put
                {
                    TableName = TableName,
                    Item = new Dictionary<string, AttributeValue>
                    {
                        ["PK"] = new AttributeValue { S = idempPk },
                        ["SK"] = new AttributeValue { S = "META" },
                        ["supplier_id"] = new AttributeValue { S = supplier.SupplierId },
                        ["audit_event_id"] = new AttributeValue { S = outboxItem.EventId },
                        ["request_hash"] = new AttributeValue { S = resolvedHash },
                        ["ttl_epoch"] = new AttributeValue { N = ttlEpoch.ToString(CultureInfo.InvariantCulture) }
                    },
                    ConditionExpression = "attribute_not_exists(PK)"
                }
            });
        }

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await dynamoDb.TransactWriteItemsAsync(new TransactWriteItemsRequest
                {
                    TransactItems = transactItems
                }, cancellationToken);

                return new CreateSupplierPersistenceResult(
                    supplier,
                    CreatedFromIdempotency: false,
                    AuditEventId: outboxItem.EventId);
            }
            catch (TransactionCanceledException ex) when (normalizedKey is not null)
            {
                CreateSupplierPersistenceResult? existing = await TryGetIdempotentSupplierAsync(
                    normalizedKey,
                    resolvedHash,
                    cancellationToken);

                if (existing is not null)
                {
                    return existing;
                }

                if (attempt < MaxTransactionConflictAttempts && HasTransactionConflict(ex))
                {
                    await Task.Delay(GetConflictRetryDelay(attempt), cancellationToken);
                    continue;
                }

                logger.LogWarning(ex, "Supplier creation transaction cancelled for Supplier {SupplierId}", supplier.SupplierId);
                throw new OrbitConflictException("SUPPLIER_CREATE_CONFLICT", "Supplier creation conflicted with an existing record.", null);
            }
            catch (TransactionCanceledException ex)
            {
                logger.LogWarning(ex, "Supplier creation transaction cancelled for Supplier {SupplierId}", supplier.SupplierId);
                throw new OrbitConflictException("SUPPLIER_CREATE_CONFLICT", "Supplier creation conflicted with an existing record.", null);
            }
            catch (Exception ex) when (ex is not OrbitException and not OperationCanceledException)
            {
                logger.LogError(ex, "DynamoDB error creating Supplier {SupplierId} and outbox item {EventId}", supplier.SupplierId, outboxItem.EventId);
                throw new OrbitDependencyUnavailableException("PERSISTENCE_UNAVAILABLE", "Unable to persist supplier and audit outbox record.", ex);
            }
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

        return response.Item is not null && response.Item.Count > 0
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

        List<Supplier> items = (response.Items ?? []).Select(MapToDomain).ToList();
        return new PagedSuppliersResult(items, EncodeCursor(response.LastEvaluatedKey), limit);
    }

    public async Task<IReadOnlyList<AuditOutboxItem>> GetPendingAuditOutboxAsync(
        int maxItems,
        DateTimeOffset asOfUtc,
        CancellationToken cancellationToken)
    {
        int targetCount = Math.Max(1, maxItems);
        string nowIso = FormatUtcIso(asOfUtc);
        List<AuditOutboxItem> collected = [];
        Dictionary<string, AttributeValue>? exclusiveStartKey = null;

        for (int page = 0; page < MaxOutboxQueryPages && collected.Count < targetCount; page++)
        {
            QueryResponse response = await dynamoDb.QueryAsync(new QueryRequest
            {
                TableName = TableName,
                KeyConditionExpression = "PK = :pk",
                FilterExpression = "(attribute_not_exists(next_attempt_at_utc) OR next_attempt_at_utc <= :now) AND (attribute_not_exists(lease_until_utc) OR lease_until_utc <= :now)",
                ExpressionAttributeValues = new Dictionary<string, AttributeValue>
                {
                    [":pk"] = new AttributeValue { S = OutboxPk },
                    [":now"] = new AttributeValue { S = nowIso }
                },
                Limit = Math.Max(targetCount * 2, 25),
                ScanIndexForward = true,
                ExclusiveStartKey = exclusiveStartKey
            }, cancellationToken);

            foreach (Dictionary<string, AttributeValue> raw in response.Items ?? [])
            {
                collected.Add(MapOutboxToDomain(raw));
                if (collected.Count >= targetCount)
                {
                    break;
                }
            }

            if (response.LastEvaluatedKey is null || response.LastEvaluatedKey.Count == 0)
            {
                break;
            }

            exclusiveStartKey = response.LastEvaluatedKey;
        }

        return collected;
    }

    public async Task<AuditOutboxItem?> TryClaimAuditOutboxAsync(
        AuditOutboxItem item,
        string workerId,
        DateTimeOffset leaseUntilUtc,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        int nextVersion = item.Version + 1;
        DateTimeOffset normalizedLeaseUntil = leaseUntilUtc.ToUniversalTime();

        try
        {
            await dynamoDb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = TableName,
                Key = BuildOutboxKey(OutboxPk, item.OutboxSk),
                UpdateExpression = "SET #status = :inFlight, lease_owner = :worker, lease_until_utc = :leaseUntil, #version = :nextVersion",
                ConditionExpression = "attribute_exists(PK) AND (attribute_not_exists(#version) OR #version = :expectedVersion) AND (attribute_not_exists(lease_until_utc) OR lease_until_utc <= :now)",
                ExpressionAttributeNames = new Dictionary<string, string>
                {
                    ["#status"] = "status",
                    ["#version"] = "version"
                },
                ExpressionAttributeValues = new Dictionary<string, AttributeValue>
                {
                    [":inFlight"] = new AttributeValue { S = AuditOutboxStatus.IN_FLIGHT.ToString() },
                    [":worker"] = new AttributeValue { S = workerId },
                    [":leaseUntil"] = new AttributeValue { S = FormatUtcIso(normalizedLeaseUntil) },
                    [":nextVersion"] = new AttributeValue { N = nextVersion.ToString(CultureInfo.InvariantCulture) },
                    [":expectedVersion"] = new AttributeValue { N = item.Version.ToString(CultureInfo.InvariantCulture) },
                    [":now"] = new AttributeValue { S = FormatUtcIso(nowUtc) }
                }
            }, cancellationToken);

            return item with
            {
                Status = AuditOutboxStatus.IN_FLIGHT,
                Version = nextVersion,
                LeaseOwner = workerId,
                LeaseUntilUtc = normalizedLeaseUntil
            };
        }
        catch (ConditionalCheckFailedException)
        {
            logger.LogDebug(
                "Outbox item {EventId} ({OutboxSk}) could not be claimed by worker {WorkerId}; already claimed or completed",
                item.EventId,
                item.OutboxSk,
                workerId);
            return null;
        }
    }

    public async Task DeleteAuditOutboxAsync(
        AuditOutboxItem item,
        CancellationToken cancellationToken)
    {
        DeleteItemRequest request = new()
        {
            TableName = TableName,
            Key = BuildOutboxKey(OutboxPk, item.OutboxSk)
        };

        if (!string.IsNullOrWhiteSpace(item.LeaseOwner))
        {
            request.ConditionExpression = "attribute_exists(PK) AND #version = :expectedVersion AND lease_owner = :worker";
            request.ExpressionAttributeNames = new Dictionary<string, string> { ["#version"] = "version" };
            request.ExpressionAttributeValues = new Dictionary<string, AttributeValue>
            {
                [":expectedVersion"] = new AttributeValue { N = item.Version.ToString(CultureInfo.InvariantCulture) },
                [":worker"] = new AttributeValue { S = item.LeaseOwner }
            };
        }
        else
        {
            request.ConditionExpression = "attribute_exists(PK) AND (attribute_not_exists(#version) OR #version = :expectedVersion)";
            request.ExpressionAttributeNames = new Dictionary<string, string> { ["#version"] = "version" };
            request.ExpressionAttributeValues = new Dictionary<string, AttributeValue>
            {
                [":expectedVersion"] = new AttributeValue { N = item.Version.ToString(CultureInfo.InvariantCulture) }
            };
        }

        try
        {
            await dynamoDb.DeleteItemAsync(request, cancellationToken);
        }
        catch (ConditionalCheckFailedException)
        {
            logger.LogDebug(
                "Outbox item {EventId} ({OutboxSk}) was already deleted or modified before delete completed",
                item.EventId,
                item.OutboxSk);
        }
    }

    public async Task RescheduleAuditOutboxAsync(
        AuditOutboxItem item,
        int newRetryCount,
        DateTimeOffset nextAttemptAtUtc,
        DateTimeOffset lastAttemptAtUtc,
        string lastError,
        CancellationToken cancellationToken)
    {
        int nextVersion = item.Version + 1;
        string truncatedError = TruncateError(lastError);

        UpdateItemRequest request = new()
        {
            TableName = TableName,
            Key = BuildOutboxKey(OutboxPk, item.OutboxSk),
            UpdateExpression = "SET #status = :pending, retry_count = :retryCount, next_attempt_at_utc = :nextAttempt, last_attempt_at_utc = :lastAttempt, last_error = :lastError, failure_kind = :failureKind, #version = :nextVersion REMOVE lease_owner, lease_until_utc",
            ExpressionAttributeNames = new Dictionary<string, string>
            {
                ["#status"] = "status",
                ["#version"] = "version"
            },
            ExpressionAttributeValues = new Dictionary<string, AttributeValue>
            {
                [":pending"] = new AttributeValue { S = AuditOutboxStatus.PENDING.ToString() },
                [":retryCount"] = new AttributeValue { N = newRetryCount.ToString(CultureInfo.InvariantCulture) },
                [":nextAttempt"] = new AttributeValue { S = FormatUtcIso(nextAttemptAtUtc) },
                [":lastAttempt"] = new AttributeValue { S = FormatUtcIso(lastAttemptAtUtc) },
                [":lastError"] = new AttributeValue { S = truncatedError },
                [":failureKind"] = new AttributeValue { S = AuditOutboxFailureKind.TRANSIENT.ToString() },
                [":nextVersion"] = new AttributeValue { N = nextVersion.ToString(CultureInfo.InvariantCulture) },
                [":expectedVersion"] = new AttributeValue { N = item.Version.ToString(CultureInfo.InvariantCulture) }
            }
        };

        if (!string.IsNullOrWhiteSpace(item.LeaseOwner))
        {
            request.ConditionExpression = "attribute_exists(PK) AND #version = :expectedVersion AND lease_owner = :worker";
            request.ExpressionAttributeValues[":worker"] = new AttributeValue { S = item.LeaseOwner };
        }
        else
        {
            request.ConditionExpression = "attribute_exists(PK) AND (attribute_not_exists(#version) OR #version = :expectedVersion)";
        }

        try
        {
            await dynamoDb.UpdateItemAsync(request, cancellationToken);
        }
        catch (ConditionalCheckFailedException)
        {
            logger.LogWarning(
                "Skipped rescheduling outbox item {EventId} ({OutboxSk}) because lease/version changed concurrently",
                item.EventId,
                item.OutboxSk);
        }
    }

    public async Task MoveToDeadLetterAsync(
        AuditOutboxItem item,
        int finalRetryCount,
        AuditOutboxFailureKind failureKind,
        DateTimeOffset failedAtUtc,
        string lastError,
        CancellationToken cancellationToken)
    {
        DateTimeOffset normalizedFailedAt = failedAtUtc.ToUniversalTime();
        string truncatedError = TruncateError(lastError);

        AuditOutboxItem dlqItem = item with
        {
            RetryCount = finalRetryCount,
            Status = AuditOutboxStatus.DEAD_LETTER,
            Version = item.Version + 1,
            LastAttemptAtUtc = normalizedFailedAt,
            DeadLetteredAtUtc = normalizedFailedAt,
            LastError = truncatedError,
            LeaseOwner = null,
            LeaseUntilUtc = null,
            FailureKind = failureKind
        };

        Delete deleteActive = new()
        {
            TableName = TableName,
            Key = BuildOutboxKey(OutboxPk, item.OutboxSk),
            ExpressionAttributeNames = new Dictionary<string, string>
            {
                ["#version"] = "version"
            },
            ExpressionAttributeValues = new Dictionary<string, AttributeValue>
            {
                [":expectedVersion"] = new AttributeValue { N = item.Version.ToString(CultureInfo.InvariantCulture) }
            }
        };

        if (!string.IsNullOrWhiteSpace(item.LeaseOwner))
        {
            deleteActive.ConditionExpression = "attribute_exists(PK) AND #version = :expectedVersion AND lease_owner = :worker";
            deleteActive.ExpressionAttributeValues[":worker"] = new AttributeValue { S = item.LeaseOwner };
        }
        else
        {
            deleteActive.ConditionExpression = "attribute_exists(PK) AND (attribute_not_exists(#version) OR #version = :expectedVersion)";
        }

        try
        {
            await dynamoDb.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems =
                [
                    new TransactWriteItem
                    {
                        Put = new Put
                        {
                            TableName = TableName,
                            Item = MapOutboxFromDomain(DeadLetterPk, dlqItem)
                        }
                    },
                    new TransactWriteItem
                    {
                        Delete = deleteActive
                    }
                ]
            }, cancellationToken);
        }
        catch (TransactionCanceledException)
        {
            logger.LogWarning(
                "Skipped dead-letter transition for outbox item {EventId} ({OutboxSk}) because lease/version changed concurrently",
                item.EventId,
                item.OutboxSk);
        }
    }

    public async Task<IReadOnlyList<AuditOutboxItem>> GetDeadLetterAuditOutboxAsync(
        int maxItems,
        CancellationToken cancellationToken)
    {
        QueryResponse response = await dynamoDb.QueryAsync(new QueryRequest
        {
            TableName = TableName,
            KeyConditionExpression = "PK = :pk",
            ExpressionAttributeValues = new Dictionary<string, AttributeValue>
            {
                [":pk"] = new AttributeValue { S = DeadLetterPk }
            },
            Limit = Math.Clamp(maxItems, 1, 100),
            ScanIndexForward = false
        }, cancellationToken);

        return (response.Items ?? []).Select(MapOutboxToDomain).ToList();
    }

    private async Task<CreateSupplierPersistenceResult?> TryGetIdempotentSupplierAsync(
        string idempotencyKey,
        string expectedRequestHash,
        CancellationToken cancellationToken)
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

        if (idemp.Item is null
            || !idemp.Item.TryGetValue("supplier_id", out AttributeValue? supId)
            || string.IsNullOrWhiteSpace(supId.S))
        {
            return null;
        }

        string? storedHash = idemp.Item.TryGetValue("request_hash", out AttributeValue? hashAttr)
            ? hashAttr.S
            : null;

        if (string.IsNullOrWhiteSpace(storedHash) || !HashesEqual(storedHash, expectedRequestHash))
        {
            throw new OrbitConflictException(
                "IDEMPOTENCY_KEY_CONFLICT",
                "The Idempotency-Key has already been used with a different supplier payload.",
                [new ErrorDetail("Idempotency-Key", "Key already exists with a different request payload.")]);
        }

        Supplier? existing = await GetByIdAsync(supId.S, cancellationToken);
        if (existing is null)
        {
            return null;
        }

        string? auditEventId = idemp.Item.TryGetValue("audit_event_id", out AttributeValue? evtId)
            ? evtId.S
            : null;

        return new CreateSupplierPersistenceResult(
            existing,
            CreatedFromIdempotency: true,
            AuditEventId: auditEventId);
    }

    private static bool HashesEqual(string left, string right)
    {
        byte[] leftBytes = Encoding.UTF8.GetBytes(left);
        byte[] rightBytes = Encoding.UTF8.GetBytes(right);
        return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    private static bool HasTransactionConflict(TransactionCanceledException ex)
        => ex.CancellationReasons is not null
            && ex.CancellationReasons.Any(reason =>
                string.Equals(reason.Code, "TransactionConflict", StringComparison.Ordinal));

    private static TimeSpan GetConflictRetryDelay(int attempt)
    {
        int baseMs = attempt switch
        {
            1 => 15,
            2 => 35,
            _ => 75
        };

        int jitterMs = RandomNumberGenerator.GetInt32(0, 15);
        return TimeSpan.FromMilliseconds(baseMs + jitterMs);
    }

    private static Dictionary<string, AttributeValue> BuildOutboxKey(string pk, string outboxSk) => new()
    {
        ["PK"] = new AttributeValue { S = pk },
        ["SK"] = new AttributeValue { S = outboxSk }
    };

    private static string BuildSupplierPk(string supplierId) => $"SUP#{supplierId}";
    private static string BuildIdempotencyPk(string idempotencyKey) => $"IDEMP#SUPPLIER#{idempotencyKey}";

    private static string FormatUtcIso(DateTimeOffset timestamp)
        => timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static string TruncateError(string error)
    {
        string trimmed = string.IsNullOrWhiteSpace(error) ? "Unknown error" : error.Trim();
        return trimmed.Length <= MaxErrorLength ? trimmed : trimmed[..MaxErrorLength];
    }

    private static Dictionary<string, AttributeValue> MapOutboxFromDomain(string pk, AuditOutboxItem item)
    {
        DateTimeOffset nextAttempt = (item.NextAttemptAtUtc ?? item.CreatedAtUtc).ToUniversalTime();

        Dictionary<string, AttributeValue> attrs = new()
        {
            ["PK"] = new AttributeValue { S = pk },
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
            ["created_at_utc"] = new AttributeValue { S = FormatUtcIso(item.CreatedAtUtc) },
            ["retry_count"] = new AttributeValue { N = item.RetryCount.ToString(CultureInfo.InvariantCulture) },
            ["status"] = new AttributeValue { S = item.Status.ToString() },
            ["version"] = new AttributeValue { N = item.Version.ToString(CultureInfo.InvariantCulture) },
            ["next_attempt_at_utc"] = new AttributeValue { S = FormatUtcIso(nextAttempt) },
            ["failure_kind"] = new AttributeValue { S = item.FailureKind.ToString() }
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

        if (item.LastAttemptAtUtc is not null)
        {
            attrs["last_attempt_at_utc"] = new AttributeValue { S = FormatUtcIso(item.LastAttemptAtUtc.Value) };
        }

        if (item.DeadLetteredAtUtc is not null)
        {
            attrs["dead_lettered_at_utc"] = new AttributeValue { S = FormatUtcIso(item.DeadLetteredAtUtc.Value) };
        }

        if (!string.IsNullOrWhiteSpace(item.LastError))
        {
            attrs["last_error"] = new AttributeValue { S = TruncateError(item.LastError) };
        }

        if (!string.IsNullOrWhiteSpace(item.LeaseOwner))
        {
            attrs["lease_owner"] = new AttributeValue { S = item.LeaseOwner };
        }

        if (item.LeaseUntilUtc is not null)
        {
            attrs["lease_until_utc"] = new AttributeValue { S = FormatUtcIso(item.LeaseUntilUtc.Value) };
        }

        return attrs;
    }

    private static AuditOutboxItem MapOutboxToDomain(Dictionary<string, AttributeValue> item)
    {
        DateTimeOffset createdAtUtc = DateTimeOffset.Parse(
            item["created_at_utc"].S,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind);

        AuditOutboxStatus status = item.TryGetValue("status", out AttributeValue? statusAttr)
            && Enum.TryParse(statusAttr.S, ignoreCase: true, out AuditOutboxStatus parsedStatus)
            ? parsedStatus
            : AuditOutboxStatus.PENDING;

        int version = item.TryGetValue("version", out AttributeValue? versionAttr)
            ? int.Parse(versionAttr.N, CultureInfo.InvariantCulture)
            : 1;

        DateTimeOffset? nextAttemptAtUtc = item.TryGetValue("next_attempt_at_utc", out AttributeValue? nextAttr)
            ? DateTimeOffset.Parse(nextAttr.S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            : createdAtUtc;

        DateTimeOffset? lastAttemptAtUtc = item.TryGetValue("last_attempt_at_utc", out AttributeValue? lastAttr)
            ? DateTimeOffset.Parse(lastAttr.S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            : null;

        DateTimeOffset? deadLetteredAtUtc = item.TryGetValue("dead_lettered_at_utc", out AttributeValue? dlqAttr)
            ? DateTimeOffset.Parse(dlqAttr.S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            : null;

        DateTimeOffset? leaseUntilUtc = item.TryGetValue("lease_until_utc", out AttributeValue? leaseUntilAttr)
            ? DateTimeOffset.Parse(leaseUntilAttr.S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            : null;

        AuditOutboxFailureKind failureKind = item.TryGetValue("failure_kind", out AttributeValue? fkAttr)
            && Enum.TryParse(fkAttr.S, ignoreCase: true, out AuditOutboxFailureKind parsedFk)
            ? parsedFk
            : AuditOutboxFailureKind.NONE;

        return new AuditOutboxItem(
            OutboxSk: item["SK"].S,
            EventId: item["event_id"].S,
            CorrelationId: item["correlation_id"].S,
            ActorType: item["actor_type"].S,
            ActorId: item["actor_id"].S,
            ActorRole: item.TryGetValue("actor_role", out AttributeValue? role) ? role.S : null,
            SourceService: item["source_service"].S,
            Action: item["action"].S,
            ResourceType: item["resource_type"].S,
            ResourceId: item["resource_id"].S,
            PreviousState: item.TryGetValue("previous_state", out AttributeValue? prev) ? prev.S : null,
            NewState: item.TryGetValue("new_state", out AttributeValue? next) ? next.S : null,
            PayloadJson: item["payload_json"].S,
            CreatedAtUtc: createdAtUtc,
            RetryCount: int.Parse(item["retry_count"].N, CultureInfo.InvariantCulture),
            Status: status,
            Version: version,
            NextAttemptAtUtc: nextAttemptAtUtc,
            LastAttemptAtUtc: lastAttemptAtUtc,
            DeadLetteredAtUtc: deadLetteredAtUtc,
            LastError: item.TryGetValue("last_error", out AttributeValue? errAttr) ? errAttr.S : null,
            LeaseOwner: item.TryGetValue("lease_owner", out AttributeValue? leaseOwnerAttr) ? leaseOwnerAttr.S : null,
            LeaseUntilUtc: leaseUntilUtc,
            FailureKind: failureKind);
    }

    private static Dictionary<string, AttributeValue> MapFromDomain(Supplier supplier)
    {
        Dictionary<string, AttributeValue> item = new()
        {
            ["PK"] = new AttributeValue { S = BuildSupplierPk(supplier.SupplierId) },
            ["SK"] = new AttributeValue { S = "META" },
            ["GSI1PK"] = new AttributeValue { S = "TYPE#SUPPLIER" },
            ["GSI1SK"] = new AttributeValue { S = $"{supplier.OnboardingStatus}#{FormatUtcIso(supplier.CreatedAt)}#{supplier.SupplierId}" },
            ["supplier_id"] = new AttributeValue { S = supplier.SupplierId },
            ["legal_name"] = new AttributeValue { S = supplier.LegalName },
            ["country_code"] = new AttributeValue { S = supplier.CountryCode },
            ["risk_tier"] = new AttributeValue { S = supplier.RiskTier.ToString() },
            ["onboarding_status"] = new AttributeValue { S = supplier.OnboardingStatus.ToString() },
            ["version"] = new AttributeValue { N = supplier.Version.ToString(CultureInfo.InvariantCulture) },
            ["created_at"] = new AttributeValue { S = FormatUtcIso(supplier.CreatedAt) },
            ["updated_at"] = new AttributeValue { S = FormatUtcIso(supplier.UpdatedAt) }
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
