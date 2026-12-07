using System.Text.Json;

namespace Web.Api.Common;

/// <summary>
/// jsonb columns are mapped as <c>string</c> (DM-03); responses expose them as <see cref="JsonElement"/> so the JSON is
/// embedded as-is, not as an escaped string. <see cref="JsonElement.Parse(string, JsonDocumentOptions)"/> owns its
/// memory, so the element outlives the call.
/// </summary>
public static class JsonText
{
    public static JsonElement Parse(string json) => JsonElement.Parse(json);

    public static JsonElement? ParseOrNull(string? json) => json is null ? null : Parse(json);
}
