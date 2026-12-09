namespace CodeBench.Sandbox.Runner.Harness;

/// <summary>Surrogate-safe shortening for messages built from user values (DM-10; the API's helper isn't referenced here).</summary>
internal static class Text
{
    public static string Shorten(string text, int maxLength)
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
