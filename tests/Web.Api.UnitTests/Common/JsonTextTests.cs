using System.Text.Json;
using Web.Api.Common;

namespace Web.Api.UnitTests.Common;

/// <summary>jsonb text → <see cref="JsonElement"/> for responses; the element must outlive the parsed document.</summary>
public sealed class JsonTextTests
{
    [Fact]
    public void Parse_Should_ReturnAnElementThatOutlivesTheDocument_When_JsonIsValid()
    {
        JsonElement element = JsonText.Parse("""{"budgetBytes":1024,"args":[1,2]}""");

        element.GetProperty("budgetBytes").GetInt32().ShouldBe(1024);
        element.GetProperty("args").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public void ParseOrNull_Should_ReturnNull_When_ColumnIsNull()
    {
        JsonText.ParseOrNull(null).ShouldBeNull();
        JsonText.ParseOrNull("6")!.Value.GetInt32().ShouldBe(6);
    }

    [Fact]
    public void Parse_Should_Throw_When_JsonIsMalformed()
    {
        Should.Throw<JsonException>(() => JsonText.Parse("{not json"));
    }
}
