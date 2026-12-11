namespace UfcX.Api.Tests;

/// <summary>
/// One PostgreSQL container and one API host shared by all integration test classes.
/// Classes in the same collection run one after another, so they never fight over
/// the environment variables the fixture sets.
/// </summary>
[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "api";
}
