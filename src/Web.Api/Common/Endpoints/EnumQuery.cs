namespace Web.Api.Common.Endpoints;

/// <summary>
/// Enum query parameters (<c>?track=algorithms</c>). Endpoints bind them as strings: the built-in enum binding is
/// case-sensitive, so it would reject the very camelCase values this API returns.
/// </summary>
public static class EnumQuery
{
    /// <summary>
    /// Absent → no filter; a named member (any case) → that value; anything else → invalid: numbers, and lists
    /// (<c>Enum.TryParse</c> would OR <c>"draft,published"</c> into a single, possibly defined, value).
    /// </summary>
    public static bool TryParse<TEnum>(string? value, out TEnum? result)
        where TEnum : struct, Enum
    {
        result = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (value.Any(c => char.IsAsciiDigit(c) || c == ',') ||
            !Enum.TryParse(value.Trim(), ignoreCase: true, out TEnum parsed) || !Enum.IsDefined(parsed))
        {
            return false;
        }

        result = parsed;
        return true;
    }
}
