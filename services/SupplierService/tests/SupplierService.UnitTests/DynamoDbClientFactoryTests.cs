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

        Assert.NotNull(config.ServiceURL);
        Assert.Equal(new Uri("http://localhost:8001").AbsoluteUri, new Uri(config.ServiceURL).AbsoluteUri);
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

        Assert.NotNull(config.ServiceURL);
        Assert.Equal(new Uri("https://localhost:8443").AbsoluteUri, new Uri(config.ServiceURL).AbsoluteUri);
        Assert.False(config.UseHttp);
        Assert.Equal("ap-south-1", config.AuthenticationRegion);
    }

    [Fact]
    public void CreateClientConfig_ShouldUseRegionEndpointWithoutServiceUrl_WhenServiceUrlIsNotConfigured()
    {
        DynamoDbOptions options = new()
        {
            ServiceUrl = null,
            Region = "ap-south-1",
            TableName = "orbit-staging-suppliers"
        };

        AmazonDynamoDBConfig config = DynamoDbClientFactory.CreateClientConfig(options);

        Assert.Null(config.ServiceURL);
        Assert.Equal(RegionEndpoint.APSouth1, config.RegionEndpoint);
    }
}
