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

    public static IAmazonDynamoDB Create(IOptions<DynamoDbOptions> optionsAccessor)
    {
        DynamoDbOptions options = optionsAccessor.Value;
        string region = string.IsNullOrWhiteSpace(options.Region) ? "ap-south-1" : options.Region.Trim();

        if (!string.IsNullOrWhiteSpace(options.ServiceUrl))
        {
            string serviceUrl = options.ServiceUrl.Trim();
            AmazonDynamoDBConfig localConfig = new()
            {
                ServiceURL = serviceUrl,
                UseHttp = serviceUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase),
                AuthenticationRegion = region
            };

            // DynamoDB Local requires valid-format dummy credentials only; no real AWS credentials are used.
            return new AmazonDynamoDBClient(
                new BasicAWSCredentials(LocalDummyAccessKeyId, LocalDummySecretAccessKey),
                localConfig);
        }

        AmazonDynamoDBConfig awsConfig = new()
        {
            RegionEndpoint = RegionEndpoint.GetBySystemName(region)
        };

        return new AmazonDynamoDBClient(awsConfig);
    }
}
