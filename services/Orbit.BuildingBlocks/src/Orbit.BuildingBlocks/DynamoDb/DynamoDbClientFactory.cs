using Amazon;
using Amazon.DynamoDBv2;
using Amazon.Runtime;
using Microsoft.Extensions.Options;

namespace Orbit.BuildingBlocks.DynamoDb;

public static class DynamoDbClientFactory
{
    // DynamoDB Local validates AWS SigV4 Access Key ID format (16-128 alphanumeric chars, no hyphens).
    public const string LocalDummyAccessKeyId = "AKIAORBITLOCAL000001";
    public const string LocalDummySecretAccessKey = "orbitLocalDummySecretKey0000000000000001";

    public static AmazonDynamoDBConfig CreateClientConfig(DynamoDbOptions options)
    {
        string region = string.IsNullOrWhiteSpace(options.Region) ? "ap-south-1" : options.Region.Trim();

        if (!string.IsNullOrWhiteSpace(options.ServiceUrl))
        {
            string serviceUrl = options.ServiceUrl.Trim();
            return new AmazonDynamoDBConfig
            {
                ServiceURL = serviceUrl,
                UseHttp = serviceUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase),
                AuthenticationRegion = region
            };
        }

        return new AmazonDynamoDBConfig
        {
            RegionEndpoint = RegionEndpoint.GetBySystemName(region)
        };
    }

    public static IAmazonDynamoDB Create(IOptions<DynamoDbOptions> optionsAccessor)
    {
        DynamoDbOptions options = optionsAccessor.Value;
        AmazonDynamoDBConfig config = CreateClientConfig(options);

        if (!string.IsNullOrWhiteSpace(options.ServiceUrl))
        {
            // DynamoDB Local requires valid-format dummy credentials only; no real AWS credentials are used.
            return new AmazonDynamoDBClient(
                new BasicAWSCredentials(LocalDummyAccessKeyId, LocalDummySecretAccessKey),
                config);
        }

        return new AmazonDynamoDBClient(config);
    }
}
