namespace Orbit.BuildingBlocks.DynamoDb;

public sealed class DynamoDbOptions
{
    public const string SectionName = "DynamoDb";

    public string? ServiceUrl { get; set; }
    public string Region { get; set; } = "ap-south-1";
    public string TableName { get; set; } = string.Empty;
    public bool AutoCreateTable { get; set; } = true;
}
