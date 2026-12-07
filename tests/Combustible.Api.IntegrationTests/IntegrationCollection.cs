namespace Combustible.Api.IntegrationTests;

[CollectionDefinition(Name)]
public class IntegrationCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "integration";
}