using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AddonLab.Core.Events;
using AddonLab.Host.Contract;
using AddonLab.Host.Ui;
using FluentAssertions;

namespace AddonLab.Host.Tests;

public sealed class UiHostTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("al_ui_").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static HostMessage Rpc(long id, string method, object? parameters = null) =>
        HostMessage.Create(MessageTypes.Rpc, new { id, method, @params = parameters });

    private static JsonNode Last(List<string> posted, string type)
    {
        var m = posted.Select(p => JsonNode.Parse(p)!).Last(n => (string?)n["type"] == type);
        return m["payload"]!;
    }

    private sealed record Ping(string Text);

    private sealed record Bang : AppEvent;

    [Fact]
    public async Task Rpc_answers_with_the_same_id_errors_have_codes_and_events_are_forwarded()
    {
        var posted = new List<string>();
        var bus = new EventBus();
        using var host = new UiHost(posted.Add, bus, () => "en");
        host.Register("echo", (p, _) => Task.FromResult<object?>(new Ping(UiHost.Str(p, "text"))));
        host.Register("boom", (_, _) => throw new InvalidOperationException("x"));
        host.Register("missing", (_, _) => throw new RpcException(RpcErrors.NotFound, "wood/a"));

        await host.HandleAsync(Rpc(7, "echo", new { text = "hi" }));
        var r = Last(posted, MessageTypes.RpcResult);
        ((long)r["id"]!, (bool)r["ok"]!, (string?)r["result"]!["text"]).Should().Be((7, true, "hi"));

        await host.HandleAsync(Rpc(8, "nope"));
        ((long)Last(posted, MessageTypes.RpcResult)["id"]!, (string?)Last(posted, MessageTypes.RpcResult)["error"]!["code"]).Should().Be((8, RpcErrors.UnknownMethod));
        await host.HandleAsync(Rpc(9, "echo"));
        ((string?)Last(posted, MessageTypes.RpcResult)["error"]!["code"]).Should().Be(RpcErrors.BadRequest);
        await host.HandleAsync(Rpc(10, "boom"));
        ((string?)Last(posted, MessageTypes.RpcResult)["error"]!["code"]).Should().Be(RpcErrors.Failed);
        await host.HandleAsync(Rpc(11, "missing"));
        ((string?)Last(posted, MessageTypes.RpcResult)["error"]!["message"]).Should().Be("wood/a");

        bus.Publish(new Bang());
        ((string?)Last(posted, MessageTypes.Event)["code"]).Should().Be("Bang");

        // parameters for UI listeners + localized text
        bus.Publish(new AddonLab.Core.Install.SurfaceImageRemoved("concrete/floor", "floor_01.png", @"C:\addonlab\removed\x\floor_01.png"));
        var e = Last(posted, MessageTypes.Event);
        ((string?)e["code"], (string?)e["data"]!["material"], (string?)e["data"]!["image"]).Should().Be(("SurfaceImageRemoved", "concrete/floor", "floor_01.png"));
        ((string?)e["text"]).Should().Be(@"Image floor_01.png (concrete/floor) moved to C:\addonlab\removed\x\floor_01.png");
    }

    [Fact]
    public void Task_queries_list_layers_with_state_thumbs_and_detail_with_prompt_images_and_next_name()
    {
        var tasks = Path.Combine(_root, "povrchy");
        var surfaces = Path.Combine(_root, "surfaces");
        var dir = Path.Combine(tasks, "nature_cliff");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(surfaces);
        File.WriteAllText(Path.Combine(dir, "ukol_cliff.json"),
            """{"material": "nature/cliff", "mapa": "d2_coast_11", "role": "povrch", "pos": [4549.15, 6922.6, 507.99], "ang": [7.6, -130.7, 0.0], "soubor": "cliff", "stav": "ceka na obrazek", "volby": ["--prolnutx=96"]}""");
        File.WriteAllBytes(Path.Combine(dir, "hl2_cliff.png"), [1]);
        File.WriteAllBytes(Path.Combine(dir, "novy_cliff.png"), [1]);
        File.WriteAllBytes(Path.Combine(surfaces, "cliff_01.png"), [1]);
        File.WriteAllBytes(Path.Combine(surfaces, "cliff_x.png"), [1]);
        var rule = new string('=', 70);
        File.WriteAllText(Path.Combine(dir, "prompt.txt"), string.Join("\r\n",
            "Vzorek", "", rule, "VRSTVA 1: nature/cliff – povrch", rule, "", "PROMPT", "", "skala", "", "Negativně: nic", "", "Ulož jako: x", ""), new UTF8Encoding(true));
        var q = new TaskQueries(tasks, surfaces, () => []);

        var f = q.List("cs").Should().ContainSingle().Subject;
        f.Folder.Should().Be("nature_cliff");
        var l = f.Layers.Should().ContainSingle().Subject;
        (l.Material, l.State.Kind, l.Map).Should().Be(("nature/cliff", "WaitingForImage", "d2_coast_11"));
        l.Thumb.Should().StartWith("https://tasks.addonlab.local/nature_cliff/novy_cliff.png?v=");

        var d = q.Detail("nature_cliff", "nature/cliff", "cs")!;
        d.Setpos.Should().Be("setpos 4549 6923 508; setang 8 -131 0");
        d.Images.Keys.Should().BeEquivalentTo("hl2", "new");
        d.Prompt.Should().StartWith("PROMPT").And.Contain("skala").And.Contain("Negativně: nic");
        d.Options.Should().Equal("--prolnutx=96");
        d.Surfaces.Select(s => s.Name).Should().Equal("cliff_01.png");
        d.NextImage.Should().Be("cliff_02.png");
        q.Detail("..", "nature/cliff", "cs").Should().BeNull();
        q.Detail("nature_cliff", "nature/other", "cs").Should().BeNull();
    }

    [Fact]
    public void Installed_surfaces_show_images_Poly_Haven_and_addons_with_deployed_archive_and_not_deployed()
    {
        var tasks = Path.Combine(_root, "povrchy");
        var surfaces = Path.Combine(_root, "surfaces");
        var custom = Path.Combine(_root, "custom_src");
        var dir = Path.Combine(tasks, "wood_floor");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(surfaces);
        File.WriteAllText(Path.Combine(dir, "ukol_floor.json"), """
            {"material": "wood/floor", "role": "povrch", "soubor": "floor", "rozbor": {"basetex": "wood/floor"},
             "stav": "NASAZENO 13. 11. 21:27 (Poly Haven planks; lisi se 0)", "obrazek": "floor_02.png",
             "polyhaven": {"asset": "planks", "otoceni": 90, "prostredi": "uvnitr", "lesk": 0.03, "datum": "2026-11-13 21:27"},
             "nasazeni": [
              {"druh": "addon", "addon": "hd_ab_rezerva", "soubory": [], "datum": "2026-11-01 10:00"},
              {"druh": "polyhaven", "asset": "old_wood", "datum": "2026-11-05 10:00"},
              {"druh": "obrazek", "obrazek": "floor_02.png", "datum": "2026-11-10 10:00"},
              {"druh": "polyhaven", "asset": "planks", "otoceni": 90, "prostredi": "uvnitr", "lesk": 0.03, "datum": "2026-11-13 21:27"}]}
            """);
        foreach (var f in new[] { "floor_01.png", "floor_02.png" })
        {
            File.WriteAllBytes(Path.Combine(surfaces, f), [1]);
        }

        File.WriteAllBytes(Path.Combine(dir, "novy_floor.png"), [1]);
        var pbr = Path.Combine(custom, "pbr_surfaces", "materials", "wood", "floor.vmt");
        Directory.CreateDirectory(Path.GetDirectoryName(pbr)!);
        File.WriteAllText(pbr, "\"LightmappedGeneric\"\n{\n \"$basetexture\" \"pbr_surfaces/wood_floor\"\n}");
        var q = new TaskQueries(tasks, surfaces, () => [], null, new AddonLab.Core.Install.SurfaceSources(custom));

        var d = q.Detail("wood_floor", "wood/floor", "cs")!;

        d.Installed!.Select(s => $"{s.State}:{s.Kind}:{s.Name}").Should().Equal(
            "deployed:polyhaven:planks", "archive:image:floor_02.png", "archive:polyhaven:old_wood", "archive:addon:hd_ab_rezerva",
            "notDeployed:image:floor_01.png");
        var ph = d.Installed![0];
        (ph.Rotate, ph.Env, ph.Tint, ph.Date).Should().Be((true, "uvnitr", 0.03, "2026-11-13 21:27"));
        ph.Url.Should().StartWith("https://tasks.addonlab.local/wood_floor/novy_floor.png?v=", "the deployed look");
        d.Installed![2].Url.Should().Be(TaskQueries.PolyHavenThumb("old_wood"));
        d.Installed![3].Available.Should().BeFalse("no files and no backups are known");
        d.PolyHaven.Should().Be("planks");

        // an addon wins now (installed by hand): it is deployed, Poly Haven becomes archive
        File.Delete(pbr);
        var vtf = Path.Combine(custom, "hd_ab_rezerva", "materials", "wood", "floor.vtf");
        Directory.CreateDirectory(Path.GetDirectoryName(vtf)!);
        File.WriteAllBytes(vtf, [1]);
        d = q.Detail("wood_floor", "wood/floor", "cs")!;
        d.Installed!.Select(s => $"{s.State}:{s.Kind}:{s.Name}").First().Should().Be("deployed:addon:hd_ab_rezerva");
        d.Installed!.Single(s => s.Name == "planks").State.Should().Be("archive");
        d.PolyHaven.Should().BeNull("the preview label only names Poly Haven while it is in the game");
    }

    [Fact]
    public void Pasted_png_is_saved_under_the_next_free_number_and_non_png_is_refused()
    {
        var surfaces = Path.Combine(_root, "surfaces");
        Directory.CreateDirectory(surfaces);
        File.WriteAllBytes(Path.Combine(surfaces, "cliff_01.png"), [1]);
        var q = new TaskQueries(Path.Combine(_root, "povrchy"), surfaces, () => []);
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 4, 0, 0, 0, 2, 0, 8, 6, 0, 0, 0];

        var a = ImageSaver.Save(q, "cliff", png);
        var b = ImageSaver.Save(q, "cliff", png);
        (a.Name, a.Width, a.Height, b.Name).Should().Be(("cliff_02.png", 1024, 512, "cliff_03.png"));
        File.ReadAllBytes(a.Path).Should().Equal(png);
        File.ReadAllBytes(Path.Combine(surfaces, "cliff_01.png")).Should().Equal([1]);

        var bad = () => ImageSaver.Save(q, "cliff", [0xFF, 0xD8, 0xFF, 0xE0]);
        bad.Should().Throw<RpcException>().Which.Code.Should().Be("notImage");
        var noStem = () => ImageSaver.Save(q, "", png);
        noStem.Should().Throw<RpcException>().Which.Code.Should().Be("noStem");
        Directory.GetFiles(surfaces).Select(Path.GetFileName).Should().BeEquivalentTo("cliff_01.png", "cliff_02.png", "cliff_03.png");
    }

    [Fact]
    public void Removing_an_image_accepts_only_the_layers_own_file_and_moves_it_to_removed()
    {
        var surfaces = Path.Combine(_root, "surfaces");
        Directory.CreateDirectory(surfaces);
        foreach (var f in new[] { "cliff_01.png", "cliffs_01.png", "cliff_01.jpg" })
        {
            File.WriteAllBytes(Path.Combine(surfaces, f), [1]);
        }

        var q = new TaskQueries(Path.Combine(_root, "povrchy"), surfaces, () => []);
        q.SurfacePath("cliff", "CLIFF_01.png").Should().Be(Path.Combine(surfaces, "cliff_01.png"));
        q.SurfacePath("cliff", "cliffs_01.png").Should().BeNull();
        q.SurfacePath("cliff", "cliff_01.jpg").Should().BeNull();
        q.SurfacePath("cliff", @"..\cliff_01.png").Should().BeNull();

        var preserve = new AddonLab.Core.Preservation.Preserve(
            new AddonLab.Core.Preservation.PreserveOptions(_root, Path.Combine(_root, "custom_src")), TimeProvider.System);
        var backup = preserve.MoveAway(q.SurfacePath("cliff", "cliff_01.png")!);
        File.Exists(Path.Combine(surfaces, "cliff_01.png")).Should().BeFalse();
        File.ReadAllBytes(backup!).Should().Equal([1]);
        backup.Should().StartWith(Path.Combine(_root, "removed"));
    }

    private static byte[] Png(int w, int h, Func<int, int, byte> value)
    {
        var rgb = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                rgb[(((y * w) + x) * 3) + 0] = value(x, y);
                rgb[(((y * w) + x) * 3) + 1] = (byte)y;
                rgb[(((y * w) + x) * 3) + 2] = (byte)x;
            }
        }

        return AddonLab.Imaging.Png.PngCodec.EncodeRgb(new AddonLab.Imaging.RgbImage(w, h, rgb));
    }

    [Fact]
    public void Two_to_one_layer_gets_the_ratio_the_generator_note_and_its_pasted_sources_separately()
    {
        var tasks = Path.Combine(_root, "povrchy");
        var surfaces = Path.Combine(_root, "surfaces");
        var dir = Path.Combine(tasks, "concrete_wall");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(surfaces);
        File.WriteAllText(Path.Combine(dir, "ukol_wall.json"), """{"material": "concrete/wall", "soubor": "wall", "stav": "ceka na obrazek"}""");
        var rule = new string('=', 70);
        File.WriteAllText(Path.Combine(dir, "prompt.txt"), string.Join("\r\n",
            "Vzorek", "", rule, "VRSTVA 1: concrete/wall – povrch", rule, "", "PROMPT", "", "zed", "", "Ulož jako: x", "",
            "HL2 textura 512x512, využito 0,0–512,256, není bezešvá, struktura vodorovna", ""), new UTF8Encoding(true));
        File.WriteAllBytes(Path.Combine(surfaces, "wall_01.png"), [1]);
        File.WriteAllBytes(Path.Combine(surfaces, "wall_zdroj_01.png"), [1]);
        var q = new TaskQueries(tasks, surfaces, () => []);

        var d = q.Detail("concrete_wall", "concrete/wall", "cs")!;
        // the used part (512x256) decides, not the whole texture
        d.Ratio.Should().Be("2:1");
        // 2:1 note; "není bezešvá" = fixed layout → keep the original's shapes (no zoomed-out view); the mood note last
        d.GeneratorNote.Should().StartWith(AddonLab.Core.Prompts.PromptTemplate.TwoToOneSquareNote + "\n\n" + AddonLab.Core.Prompts.PromptTemplate.KeepLayoutNote)
            .And.Contain("Platí pro každou polovinu zvlášť").And.NotContain("oddálený záběr").And.EndWith(AddonLab.Core.Prompts.PromptTemplate.MoodNote);
        d.Surfaces.Select(s => s.Name).Should().Equal("wall_01.png");
        d.Sources!.Select(s => s.Name).Should().Equal("wall_zdroj_01.png");
        (d.NextImage, q.NextSource("wall")).Should().Be(("wall_02.png", "wall_zdroj_02.png"));
        q.SurfacePath("wall", "wall_zdroj_01.png").Should().NotBeNull();
        q.SourcePath("wall", "wall_01.png").Should().BeNull();
        TaskQueries.Ratio(Path.Combine(dir, "ukol_wall.json")).Should().Be("2:1");

        // a texture seamless in both directions gets the scale note, with the maps' statistics the measured size
        var promptPath = Path.Combine(dir, "prompt.txt");
        File.WriteAllText(promptPath, File.ReadAllText(promptPath).Replace("není bezešvá", "bezešvá", StringComparison.Ordinal), new UTF8Encoding(true));
        File.WriteAllText(Path.Combine(_root, "near_area.json"), """{"concrete/wall": [1.0, 1, 128.0, 512]}""");
        var scaled = new TaskQueries(tasks, surfaces, () => [], Path.Combine(_root, "near_area.json")).Detail("concrete_wall", "concrete/wall", "cs")!;
        scaled.GeneratorNote.Should().Contain("plochu povrchu asi 3,25 × 3,25 m").And.EndWith(AddonLab.Core.Prompts.PromptTemplate.MoodNote).And.Contain("oddálený záběr").And.Contain("Žádný výrazný jednotlivý motiv");

        // without the layer line: the size of hl2_<stem>.png
        TaskQueries.LayerRatio(null, Path.Combine(dir, "missing.png")).Should().BeNull();
        File.WriteAllBytes(Path.Combine(dir, "hl2_x.png"), Png(64, 64, (_, _) => 0));
        TaskQueries.LayerRatio("no line", Path.Combine(dir, "hl2_x.png")).Should().Be("1:1");
    }

    [Fact]
    public void Pasted_image_of_a_two_to_one_layer_is_a_source_unless_it_is_already_two_to_one()
    {
        var surfaces = Path.Combine(_root, "surfaces");
        var q = new TaskQueries(Path.Combine(_root, "povrchy"), surfaces, () => []);

        var square = ImageSaver.Save(q, "wall", Png(64, 64, (_, _) => 0), "2:1");
        var wide = ImageSaver.Save(q, "wall", Png(64, 32, (_, _) => 0), "2:1");
        var other = ImageSaver.Save(q, "wall", Png(64, 64, (_, _) => 0), "1:1");
        (square.Name, square.Source).Should().Be(("wall_zdroj_01.png", true));
        (wide.Name, wide.Source).Should().Be(("wall_01.png", false));
        (other.Name, other.Source).Should().Be(("wall_02.png", false));
        ImageSaver.IsRegionSource("2:1", 2000, 1010).Should().BeFalse();
        ImageSaver.IsRegionSource("2:1", 1024, 1024).Should().BeTrue();
    }

    [Fact]
    public void Region_crop_cuts_exact_pixels_into_the_next_image_and_refuses_frames_that_are_not_two_to_one()
    {
        var surfaces = Path.Combine(_root, "surfaces");
        Directory.CreateDirectory(surfaces);
        var q = new TaskQueries(Path.Combine(_root, "povrchy"), surfaces, () => []);
        var src = Path.Combine(surfaces, "wall_zdroj_01.png");
        // a bright line in rows 30–31 between two variants
        File.WriteAllBytes(src, Png(64, 64, (_, y) => y is 30 or 31 ? (byte)250 : (byte)100));

        var rows = RegionCrop.Rows(src);
        (rows.Width, rows.Height).Should().Be((64, 64));
        rows.Rows[0].Should().BeLessThan(rows.Rows[30]);

        var saved = RegionCrop.Crop(q, "wall", src, 4, 33, 60, 30);
        (saved.Name, saved.Width, saved.Height, saved.Source).Should().Be(("wall_01.png", 60, 30, false));
        var crop = AddonLab.Imaging.Png.PngCodec.Decode(File.ReadAllBytes(saved.Path)).Rgb;
        // pixel (0,0) of the crop = source (4,33): G = y, B = x
        (crop.Rgb[1], crop.Rgb[2]).Should().Be(((byte)33, (byte)4));

        var notRatio = () => RegionCrop.Crop(q, "wall", src, 0, 0, 40, 30);
        notRatio.Should().Throw<RpcException>().Which.Code.Should().Be(RpcErrors.BadRequest);
        var outside = () => RegionCrop.Crop(q, "wall", src, 10, 40, 60, 30);
        outside.Should().Throw<RpcException>();
    }
}
