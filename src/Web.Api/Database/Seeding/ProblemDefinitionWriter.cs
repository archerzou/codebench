using System.Globalization;
using System.Text.Json;
using Web.Api.Features.Problems;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Web.Api.Database.Seeding;

/// <summary>
/// A problem and its tests → <c>problem.yaml</c> text in the seed format (3A.5 <c>ExportProblemYaml</c>), the inverse of
/// <see cref="ProblemDefinitionReader"/>: reading the output back gives the same content and tests. To make that hold
/// whatever an author typed:
/// <list type="bullet">
/// <item>every text value is quoted (a title <c>123</c> or <c>true</c> must not come back as a number or bool), multi-line
/// text is a literal block where the emitter allows it (it falls back to a quoted scalar when it doesn't);</item>
/// <item>args / expected / plan rules / metrics are JSON, written as YAML flow (JSON is YAML): strings quoted, numbers,
/// booleans and null plain — exactly the types <see cref="YamlToJsonConverter"/> gives back;</item>
/// <item>enums use the seed spelling (camelCase); optional keys are left out when empty, as in the hand-written files.</item>
/// </list>
/// </summary>
internal static class ProblemDefinitionWriter
{
    public static string Write(Problem problem, IReadOnlyList<TestCase> tests)
    {
        ArgumentNullException.ThrowIfNull(problem);
        ArgumentNullException.ThrowIfNull(tests);

        var root = new YamlMappingNode
        {
            { "slug", Quoted(problem.Slug) },
            { "title", Quoted(problem.Title) },
            { "track", Name(problem.Track) },
            { "difficulty", Name(problem.Difficulty) },
            { "grader", Name(problem.GraderKind) },
            { "free", Plain(problem.IsFree ? "true" : "false") },
            { "sortOrder", Number(problem.SortOrder) },
            { "tags", new YamlSequenceNode(problem.Tags.Select(Quoted)) { Style = SequenceStyle.Flow } },
            { "signature", Quoted(problem.Signature) },
            { "statement", Text(problem.StatementMarkdown) },
            { "starter", Text(problem.StarterCode) }
        };

        // An empty reference (refactoring) is left out: the reader then uses the starter, which is what "" means.
        AddIfPresent(root, "reference", problem.ReferenceSolution, Text);
        root.Add("limits", new YamlMappingNode
        {
            { "timeoutSeconds", Number(problem.Limits.TimeoutSeconds) },
            { "memoryMb", Number(problem.Limits.MemoryMb) }
        }.WithStyle(MappingStyle.Flow));
        AddIfPresent(root, "schema", problem.Schema, Text);
        AddIfPresent(root, "seedSql", problem.SeedSql, Text);
        AddIfPresent(root, "model", problem.Model, Text);
        AddIfPresent(root, "planRules", problem.PlanRulesJson, JsonText);
        AddIfPresent(root, "metrics", problem.MetricsJson, JsonText);
        root.Add("tests", new YamlSequenceNode(tests.OrderBy(t => t.Order).Select(Test)));

        var stream = new YamlStream(new YamlDocument(root));
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        stream.Save(writer, assignAnchors: false);

        // YamlStream ends the document with an explicit "..." marker; a seed file doesn't have one.
        string yaml = writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
        return yaml.EndsWith("...\n", StringComparison.Ordinal) ? yaml[..^"...\n".Length] : yaml;
    }

    private static YamlMappingNode Test(TestCase test)
    {
        var node = new YamlMappingNode { { "name", Quoted(test.Name) } };
        if (test.IsHidden)
        {
            node.Add("hidden", Plain("true"));
        }

        node.Add("args", JsonText(test.ArgsJson));
        AddIfPresent(node, "expected", test.ExpectedJson, JsonText);
        AddIfPresent(node, "expectedException", test.ExpectedException, Quoted);
        if (test.Compare != CompareMode.Exact)
        {
            node.Add("compare", Name(test.Compare));
        }

        if (test.TimeBudgetMs is { } time)
        {
            node.Add("timeBudgetMs", Number(time));
        }

        if (test.AllocBudgetBytes is { } bytes)
        {
            node.Add("allocBudgetBytes", Number(bytes));
        }

        return node;
    }

    private static void AddIfPresent(YamlMappingNode node, string key, string? value, Func<string, YamlNode> toNode)
    {
        if (!string.IsNullOrEmpty(value))
        {
            node.Add(key, toNode(value));
        }
    }

    private static YamlScalarNode Plain(string value) => new(value) { Style = ScalarStyle.Plain };

    private static YamlScalarNode Quoted(string value) => new(value) { Style = ScalarStyle.DoubleQuoted };

    private static YamlScalarNode Text(string value) =>
        new(value) { Style = value.Contains('\n', StringComparison.Ordinal) ? ScalarStyle.Literal : ScalarStyle.DoubleQuoted };

    private static YamlScalarNode Number(long value) => Plain(value.ToString(CultureInfo.InvariantCulture));

    /// <summary>The seed spelling of an enum member: <c>Algorithms</c> → <c>algorithms</c>, <c>UnorderedNested</c> → <c>unorderedNested</c>.</summary>
    private static YamlScalarNode Name<TEnum>(TEnum value)
        where TEnum : struct, Enum => Plain(JsonNamingPolicy.CamelCase.ConvertName(value.ToString()));

    private static YamlNode JsonText(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Json(document.RootElement);
    }

    private static YamlNode Json(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => new YamlMappingNode(element.EnumerateObject()
            .Select(p => new KeyValuePair<YamlNode, YamlNode>(Quoted(p.Name), Json(p.Value)))).WithStyle(MappingStyle.Flow),
        JsonValueKind.Array => new YamlSequenceNode(element.EnumerateArray().Select(Json)) { Style = SequenceStyle.Flow },
        JsonValueKind.String => Quoted(element.GetString()!),
        JsonValueKind.Number => Plain(element.GetRawText()),
        JsonValueKind.True => Plain("true"),
        JsonValueKind.False => Plain("false"),
        _ => Plain("null")
    };

    private static YamlMappingNode WithStyle(this YamlMappingNode node, MappingStyle style)
    {
        node.Style = style;
        return node;
    }
}
