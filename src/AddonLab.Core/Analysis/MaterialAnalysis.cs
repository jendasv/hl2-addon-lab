using System.Text.Json.Nodes;

namespace AddonLab.Core.Analysis;

/// <summary>Typed view of the <c>analyze</c> dict (<c>rozbor</c>). <see cref="Json"/> is the original object.</summary>
public sealed class MaterialAnalysis(JsonObject json)
{
    public JsonObject Json { get; } = json ?? throw new ArgumentNullException(nameof(json));

    public string Material => (string)Json["material"]!;

    public string? Error => Str("chyba");

    public string? Shader => Str("shader");

    public string? BaseTexture => Str("basetex");

    public string? BaseTexture2 => Str("basetex2");

    public string? Bump => Str("bump");

    public string? SurfaceProp => Str("surfaceprop");

    /// <summary>Label of the source the game loads the base texture from (<c>hra</c>).</summary>
    public string? GameSource => Str("hra");

    public (int W, int H)? GameSize => Pair("hra_rozmer");

    public double GameScale => Json["hra_meritko"] is JsonValue v ? v.GetValue<double>() : 1.0;

    public (int W, int H)? Hl2Size => Pair("hl2_rozmer");

    /// <summary>Used area <c>x0, y0, x1, y1</c>.</summary>
    public (int X0, int Y0, int X1, int Y1) Used
    {
        get
        {
            var a = Json["vyuzito"]!.AsArray();
            return ((int)a[0]!, (int)a[1]!, (int)a[2]!, (int)a[3]!);
        }
    }

    public bool Seamless => Json["bezesva"] is JsonValue v && v.GetValue<bool>();

    /// <summary>"x" (left/right tiles) or "y" (top/bottom) when seamless in one direction only; otherwise null.</summary>
    public string? SeamlessAxis => Str("bezesva_smer");

    public string? Structure => Str("struktura");

    public bool Alpha => Json["alfa"] is JsonValue v && v.GetValue<bool>();

    /// <summary>The oracle's blend test: shader WorldVertexTransition with a second base texture.</summary>
    public bool IsBlend =>
        string.Equals(Shader?.ToLowerInvariant(), "worldvertextransition", StringComparison.Ordinal) && !string.IsNullOrEmpty(BaseTexture2);

    private string? Str(string k) => Json[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private (int, int)? Pair(string k) => Json[k] is JsonArray a ? ((int)a[0]!, (int)a[1]!) : null;
}
