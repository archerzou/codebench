namespace CodeBench.Sandbox.Runner.Harness;

/// <summary>
/// Surrogate-safe shortening for messages built from user values — the runner's counterpart of the API's
/// <c>StringExtensions.Truncate</c> (DM-10), which isn't referenced here (AR-04); this one marks the cut with "…".
/// </summary>
internal static class StringExtensions
{
    public static string Shorten(this string text, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= maxLength)
        {
            return text;
        }

        int cut = maxLength - 1;
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return string.Concat(text.AsSpan(0, cut), "…");
    }
}
