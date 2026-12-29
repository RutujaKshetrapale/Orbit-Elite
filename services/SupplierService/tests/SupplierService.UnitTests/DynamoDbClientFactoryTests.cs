using Amazon;
using Amazon.DynamoDBv2;
using Microsoft.Extensions.Options;
using Orbit.BuildingBlocks.DynamoDb;
using Xunit;

namespace SupplierService.UnitTests;

public sealed class DynamoDbClientFactoryTests
{
    [Fact]
    public void Create_ShouldConfigureHttpLocalClientWithValidFormatDummyCredentials_WhenServiceUrlIsHttp()
    {
        IOptions<DynamoDbOptions> options = Options.Create(new DynamoDbOptions
        {
            ServiceUrl = "http://localhost:8001",
            Region = "ap-south-1",
            TableName = "orbit-local-suppliers"
        });

        using IAmazonDynamoDB client = DynamoDbClientFactory.Create(options);
        AmazonDynamoDBConfig config = Assert.IsType<AmazonDynamoDBConfig>(client.Config);

        Assert.Equal("http://localhost:8001", config.ServiceURL);
        Assert.True(config.UseHttp);
        Assert.Equal("ap-south-1", config.AuthenticationRegion);
        Assert.InRange(DynamoDbClientFactory.LocalDummyAccessKeyId.Length, 16, 128);
        Assert.Matches("^[A-Za-z0-9]+$", DynamoDbClientFactory.LocalDummyAccessKeyId);
    }

    [Fact]
    public void Create_ShouldDisableUseHttp_WhenServiceUrlIsHttps()
    {
        IOptions<DynamoDbOptions> options = Options.Create(new DynamoDbOptions
        {
            ServiceUrl = "https://localhost:8443",
            Region = "ap-south-1",
            TableName = "orbit-local-suppliers"
        });

        using IAmazonDynamoDB client = DynamoDbClientFactory.Create(options);
        AmazonDynamoDBConfig config = Assert.IsType<AmazonDynamoDBConfig>(client.Config);

        Assert.Equal("https://localhost:8443", config.ServiceURL);
        Assert.False(config.UseHttp);
        Assert.Equal("ap-south-1", config.AuthenticationRegion);
    }

    [Fact]
    public void Create_ShouldUseRegionEndpointWithoutServiceUrl_WhenServiceUrlIsNotConfigured()
    {
        IOptions<DynamoDbOptions> options = Options.Create(new DynamoDbOptions
        {
            ServiceUrl = null,
            Region = "ap-south-1",
            TableName = "orbit-staging-suppliers"
        });

        using IAmazonDynamoDB client = DynamoDbClientFactory.Create(options);
        AmazonDynamoDBConfig config = Assert.IsType<AmazonDynamoDBConfig>(client.Config);

        Assert.Null(config.ServiceURL);
        Assert.Equal(RegionEndpoint.APSouth1, config.RegionEndpoint);
    }
}
