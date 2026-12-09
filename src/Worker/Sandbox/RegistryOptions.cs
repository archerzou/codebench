namespace CodeBench.Worker.Sandbox;

/// <summary>Credentials for pulling private sandbox images (GHCR read token); empty = anonymous / locally loaded images.</summary>
public sealed class RegistryOptions
{
    public string Username { get; init; } = string.Empty;

    public string Password { get; init; } = string.Empty;

    public bool HasCredentials => !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(Password);
}
