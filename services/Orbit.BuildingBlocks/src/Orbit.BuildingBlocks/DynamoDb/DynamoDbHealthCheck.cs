using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Orbit.BuildingBlocks.DynamoDb;

public sealed class DynamoDbHealthCheck(
    IAmazonDynamoDB dynamoDb,
    IOptions<DynamoDbOptions> optionsAccessor) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        string tableName = optionsAccessor.Value.TableName;
        if (string.IsNullOrWhiteSpace(tableName))
        {
            return HealthCheckResult.Unhealthy("DynamoDB table name is not configured.");
        }

        try
        {
            DescribeTableResponse response = await dynamoDb.DescribeTableAsync(
                new DescribeTableRequest { TableName = tableName },
                cancellationToken);

            return response.Table?.TableStatus == TableStatus.ACTIVE
                ? HealthCheckResult.Healthy("DynamoDB table is active.")
                : HealthCheckResult.Unhealthy("DynamoDB table is not active.");
        }
        catch (Exception)
        {
            return HealthCheckResult.Unhealthy("DynamoDB dependency check failed.");
        }
    }
}
