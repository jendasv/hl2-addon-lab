using System.Text.Json.Nodes;
using AddonLab.Core.Py;

namespace AddonLab.Core.Tests.Py;

public sealed class PyJsonTests
{
    private static readonly JsonNode Vectors =
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "pyformat_vectors.json")))!;

    private static JsonNode Json => Vectors["json"]!;

    [Fact]
    public void Strings_escape_like_python()
    {
        foreach (var v in Json["strings"]!.AsArray())
        {
            var s = (string)v!["s"]!;
            PyJson.Dumps(JsonValue.Create(s), ensureAscii: true).Should().Be((string)v["ascii"]!, s);
            PyJson.Dumps(JsonValue.Create(s), ensureAscii: false).Should().Be((string)v["utf8"]!, s);
        }
    }

    [Fact]
    public void Parsed_document_round_trips_like_python()
    {
        // The sample is re-parsed from python's own text, so int/float tokens are the oracle's.
        var parsed = PyJson.Parse((string)Json["dumps_indent1"]!);

        PyJson.Dumps(parsed).Should().Be((string)Json["dumps_default"]!);
        PyJson.Dumps(parsed, indent: 1).Should().Be((string)Json["dumps_indent1"]!);
    }

    [Fact]
    public void Created_values_keep_int_and_float()
    {
        var obj = new JsonObject
        {
            ["i"] = 1,
            ["l"] = 2L,
            ["f"] = 1.0,
            ["z"] = -0.0,
            ["e"] = 1e-5,
            ["n"] = null,
            ["a"] = new JsonArray(),
            ["o"] = new JsonObject(),
        };

        PyJson.Dumps(obj).Should().Be("""{"i": 1, "l": 2, "f": 1.0, "z": -0.0, "e": 1e-05, "n": null, "a": [], "o": {}}""");
    }

    [Fact]
    public void Utf8_with_indent()
    {
        var obj = new JsonObject { ["č"] = "ř" };
        PyJson.Dumps(obj, indent: 1, ensureAscii: false).Should().Be((string)Json["dumps_indent1_utf8"]!);
    }

    [Fact]
    public void Splitlines_matches_python()
    {
        var split = Vectors["splitlines"]!;
        PyText.SplitLines((string)split["text"]!).Should().Equal(split["lines"]!.AsArray().Select(n => (string)n!));
    }
}
