namespace Worker.IntegrationTests.Sandbox;

/// <summary>Hostile cases run one at a time and never alongside other sandbox tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HostileSubmissionsCollection
{
    public const string Name = "Hostile submissions";
}
