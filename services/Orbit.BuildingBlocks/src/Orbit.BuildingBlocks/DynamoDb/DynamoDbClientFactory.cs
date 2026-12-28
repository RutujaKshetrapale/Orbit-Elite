using Amazon;
using Amazon.DynamoDBv2;
using Amazon.Runtime;
using Microsoft.Extensions.Options;

namespace Orbit.BuildingBlocks.DynamoDb;

public static class DynamoDbClientFactory
{
    public static IAmazonDynamoDB Create(IOptions<DynamoDbOptions> optionsAccessor)
    {
        DynamoDbOptions options = optionsAccessor.Value;

        if (!string.IsNullOrWhiteSpace(options.ServiceUrl))
        {
            AmazonDynamoDBConfig localConfig = new()
            {
                ServiceURL = options.ServiceUrl,
                UseHttp = options.ServiceUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase),
                AuthenticationRegion = options.Region
            };

            // DynamoDB Local requires placeholder credentials only; no real AWS credentials are used.
            return new AmazonDynamoDBClient(new BasicAWSCredentials("orbit-local", "orbit-local-secret"), localConfig);
        }

        AmazonDynamoDBConfig awsConfig = new()
        {
            RegionEndpoint = RegionEndpoint.GetBySystemName(options.Region)
        };

        return new AmazonDynamoDBClient(awsConfig);
    }
}
