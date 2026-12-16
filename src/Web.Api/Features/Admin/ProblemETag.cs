using System.Globalization;
using Web.Api.Database;
using Web.Api.Database.Configurations;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// The admin editor's optimistic-concurrency token (DM-07): a strong ETag over the problem's Postgres <c>xmin</c>.
/// <c>GetProblemForEdit</c>, <c>CreateProblem</c> and <c>UpdateProblem</c> return it (header + body); <c>UpdateProblem</c>
/// requires it back as <c>If-Match</c> and answers 409 <c>Problems.VersionMismatch</c> when the row moved on.
/// </summary>
internal static class ProblemETag
{
    public static string Format(uint rowVersion) => $"\"{rowVersion.ToString(CultureInfo.InvariantCulture)}\"";

    /// <summary><c>"123"</c> (or a bare <c>123</c>). A weak tag (<c>W/"…"</c>) or anything else is no match: a write needs a strong one.</summary>
    public static bool TryParse(string? ifMatch, out uint rowVersion)
    {
        rowVersion = 0;
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return false;
        }

        string value = ifMatch.Trim();
        if (value.StartsWith("W/", StringComparison.Ordinal))
        {
            return false;
        }

        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            value = value[1..^1];
        }

        return uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out rowVersion);
    }

    /// <summary>The row version of a tracked problem: as loaded, or as read back by the last <c>SaveChangesAsync</c>.</summary>
    public static uint Of(ApplicationDbContext db, Problem problem) =>
        db.Entry(problem).Property<uint>(ProblemConfiguration.RowVersion).CurrentValue;
}
