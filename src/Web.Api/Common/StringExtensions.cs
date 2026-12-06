namespace Web.Api.Common;

public static class StringExtensions
{
    /// <summary>
    /// Cuts <paramref name="value"/> to at most <paramref name="maxLength"/> UTF-16 code units without splitting a
    /// surrogate pair: if the cut would keep a high surrogate and drop its low half, it moves back one unit, so the
    /// result is never malformed UTF-16 (Postgres text, JSON and the UI all choke on a lone surrogate).
    /// </summary>
    public static string Truncate(this string value, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);

        if (value.Length <= maxLength)
        {
            return value;
        }

        int cut = maxLength > 0 && char.IsHighSurrogate(value[maxLength - 1]) ? maxLength - 1 : maxLength;
        return value[..cut];
    }
}
