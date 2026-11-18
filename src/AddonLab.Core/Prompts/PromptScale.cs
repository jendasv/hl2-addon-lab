using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AddonLab.Core.Prompts;

/// <summary>World size of one repetition of the texture in the game (<see cref="Estimated"/> = not found in the maps).</summary>
public sealed record TileSize(double WidthM, double HeightM, bool Estimated);

/// <summary>
/// Scale of a generated image (user 18 Nov, concretefloor027a): generators draw a close-up of a "texture", the game then
/// spreads it over the whole tile and the detail looks blown up. The prompt therefore states the real area of one tile
/// (from <c>out\near_area.json</c>: units per texture width, 1 unit = 2.54 cm, same as Poly Haven) and asks for a view
/// from a distance.
/// </summary>
public static partial class PromptScale
{
    /// <summary>surf.py's default when the material is not in the maps' statistics.</summary>
    public const double DefaultUnits = 128;

    /// <summary>Texture size and used part from the layer line <c>HL2 textura WxH, využito x0,y0–x1,y1</c>.</summary>
    public static (int W, int H, int X0, int Y0, int X1, int Y1)? LayerTexture(string? layerText)
    {
        if (layerText is null || TextureRe().Match(layerText) is not { Success: true } m)
        {
            return null;
        }

        int G(int i) => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
        return (G(1), G(2), G(3), G(4), G(5), G(6));
    }

    /// <summary>Tile of <paramref name="material"/> with a texture of <paramref name="texW"/>×<paramref name="texH"/>.</summary>
    public static TileSize Tile(string? nearAreaPath, string material, int texW, int texH)
    {
        var units = DefaultUnits;
        var estimated = true;
        if (nearAreaPath is not null && File.Exists(nearAreaPath)
            && JsonNode.Parse(File.ReadAllText(nearAreaPath))?[material] is JsonArray a
            && a.Count > 2 && a[2] is JsonValue v && v.TryGetValue(out double u) && u > 0)
        {
            units = u;
            estimated = false;
        }

        var w = units * 0.0254;
        return new TileSize(w, texW > 0 ? w * texH / texW : w, estimated);
    }

    /// <summary><c>3,25 × 1,63 m</c> (Czech decimal comma – the prompt is Czech data).</summary>
    public static string SizeText(TileSize tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        static string F(double v) => v.ToString("0.##", CultureInfo.GetCultureInfo("cs-CZ"));
        return $"{F(tile.WidthM)} × {F(tile.HeightM)} m";
    }

    /// <summary>
    /// Whether the layer line says the texture tiles in both directions (<c>…, bezešvá, …</c>). Otherwise (only L/R, only
    /// T/B, not at all) the texture has a fixed layout mapped onto the geometry – door, window, cornice, trim – and its
    /// shapes must stay exactly as in the original (user 18 Nov, plasterwall029e); the zoomed-out view does not apply.
    /// </summary>
    public static bool FullySeamless(string? layerText) => layerText is not null && SeamlessRe().IsMatch(layerText);

    /// <summary>
    /// Fixed layout: not seamless in both directions, OR the prompt describes an element of a building that sits at one
    /// place (window, door, frame, cornice, plinth, sill, lintel, gate, shutter). The analysis can call such a texture
    /// seamless (plasterwall029c: window centred, cornice and plinth continue L/R – 18 Nov).
    /// </summary>
    public static bool FixedLayout(string? layerText, string? prompt) =>
        (layerText is not null && !FullySeamless(layerText)) || (prompt is not null && LayoutWordsRe().IsMatch(prompt));

    /// <summary>Whether a prompt already states an area in metres (e.g. „asi 2,4 × 2,4 m“).</summary>
    public static bool MentionsArea(string? prompt) => prompt is not null && AreaRe().IsMatch(prompt);

    /// <summary>
    /// Generator note on the scale and tiling (Czech prompt data; user 18 Nov): the image is one tile repeated in a grid →
    /// a zoomed-out view with a lot of material, tiny numerous details, a monolithic look without a recognizable motif.
    /// Goes in front of every prompt and wins over an older area stated in the text. <paramref name="perHalf"/> = the
    /// 2:1 note asks for two variants.
    /// </summary>
    public static string Note(TileSize tile, bool perHalf)
    {
        ArgumentNullException.ThrowIfNull(tile);
        var size = SizeText(tile);
        // no "tile", "grid", "mosaic" or counts of patches – Gemini drew a checkerboard of rectangles from them (18 Nov)
        return (perHalf
                ? $"Měřítko: každá polovina zachycuje plochu povrchu asi {size}"
                : $"Měřítko: obrázek zachycuje plochu povrchu asi {size}")
            + " – oddálený záběr kolmo na povrch jako z výšky 4–5 metrů, ne detailní záběr zblízka; v obrázku je hodně"
            + " materiálu. Drobné prvky (zrnka, kamínky, póry, vlákna, škrábance, drobné skvrnky) jsou velmi malé a je jich"
            + " velké množství, rozptýlené náhodně po celé ploše. Plocha je jeden souvislý, přirozeně opotřebený celek: odlišná"
            + " místa (např. hladší a hrubší) do sebe přecházejí plynule a nepravidelně, s rozmazanými organickými okraji"
            + " a nízkým kontrastem – bez rovných hran, obdélníků, pruhů, šachovnice a bez jakéhokoli pravidelného"
            + " rozmístění. Žádný výrazný jednotlivý motiv, který by se při opakování textury dal poznat – žádná velká díra,"
            + " výrazná dlouhá prasklina, velká tmavá skvrna, louže ani nápadný osamělý kámen. Pravidelné prvky (spáry,"
            + " cihly, prkna, desky, nýty) jsou jen tam, kde je popis výslovně uvádí. Pokud text níže uvádí jinou velikost"
            + " plochy nebo větší prvky, platí tato věta.";
    }

    /// <summary>Text for the refine instructions: size, whether it is measured, and the rule.</summary>
    public static string ForRefiner(TileSize tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        return $"{SizeText(tile)}{(tile.Estimated ? " (odhad – materiál není ve statistice map)" : " (změřeno z map)")}";
    }

    /// <summary>Scale text for the refiner: a fixed-layout texture keeps the original's layout instead of a zoomed-out view.</summary>
    public static string ForRefiner(TileSize tile, bool fullySeamless) => fullySeamless
        ? ForRefiner(tile)
        : ForRefiner(tile) + " – POZOR: textura není bezešvá ve všech směrech, má PEVNÉ ROZVRŽENÍ (dveře, okno, římsa, lem…);"
            + " pravidlo o oddáleném záběru NEPLATÍ, drž přesně tvary, polohy a proporce originálu";

    [GeneratedRegex(@"HL2 textura (\d+)x(\d+), využito (\d+),(\d+)–(\d+),(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex TextureRe();

    [GeneratedRegex(@"HL2 textura \d+x\d+, využito [^\r\n]*?, bezešvá,", RegexOptions.CultureInvariant)]
    private static partial Regex SeamlessRe();

    [GeneratedRegex(@"\b(okn[oaěeu]|oken|okenic|dveř|zárub|říms|sokl|parapet|překlad|vrat[ae]?\b)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex LayoutWordsRe();

    [GeneratedRegex(@"\d+(?:[,.]\d+)?\s*[×x]\s*\d+(?:[,.]\d+)?\s*m\b", RegexOptions.CultureInvariant)]
    private static partial Regex AreaRe();
}
