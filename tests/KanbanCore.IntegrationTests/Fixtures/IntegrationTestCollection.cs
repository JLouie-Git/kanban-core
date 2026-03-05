namespace KanbanCore.IntegrationTests.Fixtures
{
    [CollectionDefinition(Name)]
    public sealed class IntegrationTestCollection : ICollectionFixture<PostgresContainerFixture>
    {
        public const string Name = "IntegrationTestCollection";
    }
}