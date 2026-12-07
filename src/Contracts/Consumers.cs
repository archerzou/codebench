namespace CodeBench.Contracts;

/// <summary>Durable consumer names (NM-09: kebab-case). One per stream; its members compete for messages.</summary>
public static class Consumers
{
    /// <summary>Workers on <see cref="Streams.Jobs"/>.</summary>
    public const string Graders = "graders";

    /// <summary>API instances on <see cref="Streams.Results"/>.</summary>
    public const string ApiResults = "api-results";
}
