using System.Security.Cryptography;
using System.Text.Json.Nodes;
using AddonLab.Core.Py;

namespace AddonLab.Core.Tests.Parity;

/// <summary>
/// Access to the parity corpus <c>app\parity\korpus\</c> (spec parity.md). Missing corpus or input → the test is skipped.
/// </summary>
internal static class Corpus
{
    public const string Category = "Category";
    public const string Parity = "Parity";

    /// <summary><c>C:\addonlab\app</c> – found by walking up to <c>AddonLab.slnx</c>.</summary>
    public static string AppRoot { get; } = FindAppRoot();

    public static string Root => Path.Combine(AppRoot, "parity", "korpus");

    /// <summary>Shared folders the oracle read (<c>C:\addonlab</c>).</summary>
    public static string Lab => Path.GetDirectoryName(AppRoot)!;

    public static string PathOf(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Corpus file path; skips the test when the corpus is not generated.</summary>
    public static string Require(string relative)
    {
        var path = PathOf(relative);
        Assert.SkipUnless(File.Exists(path), $"Corpus file missing ({path}) – run legacy\\korpus\\make_corpus.py.");
        return path;
    }

    public static JsonNode Json(string relative) => PyJson.Parse(File.ReadAllText(Require(relative)))!;

    /// <summary>An input the oracle read (e.g. <c>measure\x.log</c>); skips when it is gone or changed.</summary>
    public static byte[] Input(string path, string? expectedSha256 = null)
    {
        Assert.SkipUnless(File.Exists(path), $"Corpus input missing: {path}");
        var data = File.ReadAllBytes(path);
        if (expectedSha256 is not null)
        {
            Assert.SkipUnless(Sha256(data) == expectedSha256, $"Corpus input changed since generation: {path} – regenerate the corpus.");
        }

        return data;
    }

    public static string Sha256(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    /// <summary>Compares two JSON values through Python's serialization (int/float, -0.0, key order all matter).</summary>
    public static void ShouldMatchPython(this JsonNode? actual, JsonNode? expected, string because = "")
    {
        PyJson.Dumps(actual, indent: 1, ensureAscii: false)
            .Should().Be(PyJson.Dumps(expected, indent: 1, ensureAscii: false), because);
    }

    private static string FindAppRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AddonLab.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("AddonLab.slnx not found above the test binaries.");
    }
}
