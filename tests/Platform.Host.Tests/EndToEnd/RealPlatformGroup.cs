namespace Platform.Host.Tests.EndToEnd;

/// <summary>The end-to-end classes share one <see cref="RealPlatform"/>, so one Keycloak starts for all of them.</summary>
[CollectionDefinition(Name)]
public sealed class RealPlatformGroup : ICollectionFixture<RealPlatform>
{
    public const string Name = "Real platform";
}
