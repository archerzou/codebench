using System.Text.Json;

namespace Web.Api.Common;

/// <summary>
/// jsonb columns are mapped as <c>string</c> (DM-03); responses expose them as <see cref="JsonElement"/> so the JSON is
/// embedded as-is, not as an escaped string. The element is cloned, so it outlives the parsed document.
/// </summary>
public static class JsonText
{
    public static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    public static JsonElement? ParseOrNull(string? json) => json is null ? null : Parse(json);
}
