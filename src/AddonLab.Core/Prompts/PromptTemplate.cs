using System.Text.Json.Nodes;
using AddonLab.Core.Analysis;
using AddonLab.Core.Py;

namespace AddonLab.Core.Prompts;

/// <summary>Result of <c>prompt_text</c>: prompt text (paragraphs separated by <c>\n</c>), negative prompt, aspect ratio.</summary>
public sealed record PromptDraft(string Text, string Negative, string Ratio);

/// <summary>
/// Port of <c>povrch.prompt_text</c> (spec prompts.md §2). The prompt is Czech data for the image generator, not UI
/// text (ADR-14). Tables come from the embedded <c>prompt_template.cs.json</c> generated from <c>povrch.py</c>.
/// </summary>
public sealed class PromptTemplate
{
    private const string ResourceName = "AddonLab.Core.Prompts.prompt_template.cs.json";

    private readonly List<(string Key, string Text)> _words;
    private readonly Dictionary<string, (string? Material, string Weathering, string Negative)> _categories;
    private readonly (string? Material, string Weathering, string Negative) _default;

    private PromptTemplate(JsonObject json)
    {
        _words = json["slova"]!.AsArray().Select(p => ((string)p![0]!, (string)p[1]!)).ToList();
        _categories = json["kat"]!.AsObject().ToDictionary(
            kv => kv.Key, kv => Triple(kv.Value!.AsArray()), StringComparer.Ordinal);
        _default = Triple(json["vychozi"]!.AsArray());
    }

    /// <summary>
    /// Generator note for 2:1 textures (variant A, verified 17 Nov on concretewall013f): generators (Gemini) do not
    /// offer 2:1, so ask for a 1:1 image with two 2:1 variants stacked; the user then picks one half in the region
    /// editor. Added by the UI in front of the shown / copied prompt – prompt.txt and the template stay unchanged.
    /// </summary>
    public const string TwoToOneSquareNote =
        "Obrázek ve formátu 1:1 (čtverec), rozdělený vodorovně na dvě stejně vysoké poloviny. Horní i dolní polovina je "
        + "každá samostatná, celá textura popsaná níže v poměru 2:1 na šířku – dvě varianty téže textury nad sebou. Mezi "
        + "polovinami není mezera, rámeček ani dělicí čára. Všechna procenta výšky v popisu platí pro jednu polovinu.";

    /// <summary>
    /// Generator note for textures with a fixed layout (not seamless in both directions: door, window, cornice, trim –
    /// user 18 Nov, plasterwall029e): the game maps the texture onto the geometry, so the image is an edit of the attached
    /// HL2 original with exactly the same shapes – no zoomed-out view, nothing added (a sky, a step) or moved.
    /// </summary>
    public const string KeepLayoutNote =
        "Rozvržení: přiložený obrázek je původní textura ze hry, kterou hra mapuje přesně na tvar stavby. Vytvoř její novou, "
        + "fotorealistickou verzi ve vysokém rozlišení s PŘESNĚ stejným rozvržením – stejný výřez a okraje obrázku, stejné "
        + "tvary, polohy, velikosti a proporce všech prvků (např. dveře, okna, zárubně, římsy, lišty, sokly, odlupy a velké "
        + "skvrny) na stejných místech. Nic nepřidávej (nebe, zem, práh, schod, další prvky), nic neubírej, nic neposouvej, "
        + "nezmenšuj ani nezvětšuj. Mění se jen kvalita: ostřejší, detailnější a věrohodnější materiály a struktura.";

    /// <summary>
    /// Generator note on the look of every texture (user 18 Nov, woodwall043a): the world of HL2 twenty years after the
    /// invasion – neglected, dirty, muted and darker; style, colours and contrast of the HL2 original win over
    /// "improving" it (a refined prompt listing several plank colours gave a colourful designer wall). Added by the UI
    /// in front of every prompt – prompt.txt and the template stay unchanged.
    /// </summary>
    public const string MoodNote =
        "Ráz: svět Half-Life 2 dvacet let po invazi – opuštěné město, o které se nikdo nestará. Povrch je starý, zanedbaný, "
        + "zašlý a špinavý (prach, vlhkost, saze, mapy po vodě – podle materiálu), barvy jsou tlumené, nesaturované a spíš "
        + "tmavší, celková nálada pochmurná. Drž styl, barevnost a kontrast původní HL2 textury: nová verze je jen "
        + "detailnější a věrohodnější, ne pestřejší, světlejší, čistší ani dekorativní – žádný designový „vintage“ vzhled, "
        + "žádné čerstvě natřené ani různobarevné prvky. Odstíny se mezi sebou liší jen jemně, v rozsahu originálu.";

    /// <summary>The built-in template.</summary>
    public static PromptTemplate Default { get; } = Load();

    /// <summary>The resource text (for the drift test against <c>povrch.py</c>).</summary>
    public static string ResourceText()
    {
        using var s = typeof(PromptTemplate).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("Missing resource " + ResourceName);
        using var r = new StreamReader(s, PyText.Utf8);
        return r.ReadToEnd();
    }

    public PromptDraft Build(MaterialAnalysis a, SurfaceRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(recipe);
        var (x0, y0, x1, y1) = a.Used;
        var pom = Recipe.Ratio(x1 - x0, y1 - y0);
        var name = a.Material.Split('/')[^1];
        var popis = _words.FirstOrDefault(w => name.Contains(w.Key, StringComparison.Ordinal)).Text;
        var (kmat, zvetr, neg) = recipe.Category is { } k && _categories.TryGetValue(k, out var c) ? c : _default;
        var parts = new[] { popis, kmat is not null && popis is not null ? $"({kmat})" : kmat }
            .Where(x => !string.IsNullOrEmpty(x));
        var obsah = string.Join(" ", parts);
        if (obsah.Length == 0)
        {
            obsah = "[DOPLNIT: co je na hl2.png]";
        }

        if (recipe.Floor && !obsah.Contains("podlaha", StringComparison.Ordinal))
        {
            obsah += ", vodorovná plocha (podlaha / chodník)";
        }

        var smer = a.Structure switch
        {
            "vodorovna" => "hlavní linie (prkna, spáry, lamely) vedou vodorovně",
            "svisla" => "hlavní linie (prkna, spáry, lamely) vedou svisle",
            _ => null,
        };
        var l = new List<string>
        {
            $"Fotorealistická textura, pohled {(recipe.Floor ? "kolmo shora" : "přesně zepředu")} (ortogonálně, bez perspektivy): {obsah}. "
                + $"Vyplňuje celý obrázek od okraje k okraji, poměr stran {pom}{(y1 - y0 > x1 - x0 ? " na výšku" : string.Empty)}.",
            $"Rozvržení přesně podle přiloženého originálu (hl2.png): stejný počet a poloha prvků{(smer is not null ? "; " + smer : string.Empty)}.",
        };
        if (recipe.Planks)
        {
            l.Add("Prkna stejně široká jako na originálu, rovnoběžná; některá prkna v rámci obrázku nastavená ze dvou "
                + "kusů (spoj na řadě hřebíků), aby nevznikal dojem nekonečných prken; spáry mezi prkny tmavé a zřetelné.");
        }

        if (a.Material.StartsWith("overlays/", StringComparison.Ordinal) || a.Material.StartsWith("decals/", StringComparison.Ordinal))
        {
            l.Add("Je to překryv položený přes jiný povrch, tvar a průhledné okraje se převezmou z originálu: "
                + "povrch vyplní CELÝ obrázek od okraje k okraji, bez pozadí, bez okolí, bez vybledlých okrajů a bez děr.");
        }
        else if (a.Seamless)
        {
            l.Add("Textura musí být bezešvá – navazovat na všech okrajích (opakuje se).");
        }
        else if (a.SeamlessAxis == "x")
        {
            l.Add("Levý a pravý okraj musí plynule navazovat (textura se opakuje vodorovně), horní a dolní okraj ne.");
        }
        else if (a.SeamlessAxis == "y")
        {
            l.Add("Horní a dolní okraj musí plynule navazovat (textura se opakuje svisle), levý a pravý okraj ne.");
        }

        l.Add($"Postapokalyptický svět, 20 let bez údržby: {zvetr}.");
        l.Add("Rovnoměrné rozptýlené světlo jako pod zataženou oblohou, bez vrženého stínu, bez odlesků, bez laku a lesku. "
            + "Vysoká kvalita a vysoké rozlišení – aspoň 2K (2048 px na kratší straně), ostré detaily i při zvětšení na 100 %, bez šumu a bez kompresních artefaktů.");
        var negs = $"{neg}, lesk, perspektiva, okolní scéna, rozmazání, nízké rozlišení, kompresní artefakty, text, vodoznak, osvětlení s ostrými stíny";
        return new PromptDraft(string.Join("\n", l), negs, pom);
    }

    private static PromptTemplate Load() => new(PyJson.Parse(ResourceText())!.AsObject());

    private static (string?, string, string) Triple(JsonArray a) => ((string?)a[0], (string)a[1]!, (string)a[2]!);
}
