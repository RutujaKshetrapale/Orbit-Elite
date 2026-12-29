using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orbit.BuildingBlocks.DynamoDb;

namespace SupplierService.Infrastructure.Persistence;

public sealed class SupplierTableInitializer(
    IAmazonDynamoDB dynamoDb,
    IOptions<DynamoDbOptions> optionsAccessor,
    ILogger<SupplierTableInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        DynamoDbOptions options = optionsAccessor.Value;
        if (!options.AutoCreateTable || string.IsNullOrWhiteSpace(options.TableName))
        {
            return;
        }

        try
        {
            ListTablesResponse existing = await dynamoDb.ListTablesAsync(cancellationToken);
            if (existing.TableNames is not null && existing.TableNames.Contains(options.TableName, StringComparer.Ordinal))
            {
                logger.LogInformation("DynamoDB table {TableName} already exists", options.TableName);
                return;
            }

            await dynamoDb.CreateTableAsync(new CreateTableRequest
            {
                TableName = options.TableName,
                BillingMode = BillingMode.PAY_PER_REQUEST,
                AttributeDefinitions =
                [
                    new AttributeDefinition("PK", ScalarAttributeType.S),
                    new AttributeDefinition("SK", ScalarAttributeType.S),
                    new AttributeDefinition("GSI1PK", ScalarAttributeType.S),
                    new AttributeDefinition("GSI1SK", ScalarAttributeType.S)
                ],
                KeySchema =
                [
                    new KeySchemaElement("PK", KeyType.HASH),
                    new KeySchemaElement("SK", KeyType.RANGE)
                ],
                GlobalSecondaryIndexes =
                [
                    new GlobalSecondaryIndex
                    {
                        IndexName = "ByStatusAndUpdated",
                        KeySchema =
                        [
                            new KeySchemaElement("GSI1PK", KeyType.HASH),
                            new KeySchemaElement("GSI1SK", KeyType.RANGE)
                        ],
                        Projection = new Projection { ProjectionType = ProjectionType.ALL }
                    }
                ]
            }, cancellationToken);

            logger.LogInformation("Created DynamoDB Local table {TableName}", options.TableName);
        }
        catch (ResourceInUseException)
        {
            logger.LogInformation("DynamoDB table {TableName} is already being created", options.TableName);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Unable to bootstrap DynamoDB table {TableName} on startup; readiness probe will reflect dependency state", options.TableName);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
