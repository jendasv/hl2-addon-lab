using System.Buffers.Binary;
using System.Text;
using AddonLab.Core.Deploy;
using AddonLab.Core.Events;
using AddonLab.Core.GameFs;
using AddonLab.Core.Install;
using AddonLab.Core.PolyHaven;
using AddonLab.Core.Preservation;
using AddonLab.Core.Reserve;
using AddonLab.Core.Tasks;
using AddonLab.Imaging;
using Microsoft.Extensions.Time.Testing;

namespace AddonLab.Core.Tests.Reserve;

/// <summary>Dialog "Install from addon": workshop index, rating like rezerva.py, completeness, install into hd_ws_&lt;id&gt;.</summary>
public sealed class AddonCandidatesTests : IDisposable
{
    private const string Mat = "wood/woodfloor007a";
    private const string Vmt = "\"LightmappedGeneric\"\n{\n \"$basetexture\" \"wood/woodfloor007a\"\n}";

    private readonly string _root = Directory.CreateTempSubdirectory("al_candidates_").FullName;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.FromHours(1)));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Workshop => Path.Combine(_root, "workshop");

    private string Custom => Path.Combine(_root, "custom_src");

    private static void Put(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
    }

    private void PutAddon(string id, string rel, byte[] content) => Put(Path.Combine(Workshop, id, rel.Replace('/', Path.DirectorySeparatorChar)), content);

    private void PutCustom(string addon, string rel, byte[] content) => Put(Path.Combine(Custom, addon, rel.Replace('/', Path.DirectorySeparatorChar)), content);

    /// <summary>A VTF 7.2 RGB888 with the given mips (largest first).</summary>
    private static byte[] Vtf(params RgbImage[] mips)
    {
        var header = new byte[80];
        "VTF\0"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 7);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), 80);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(16), (ushort)mips[0].Width);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(18), (ushort)mips[0].Height);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(24), 1);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(52), 2);
        header[56] = (byte)mips.Length;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(57), -1);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(63), 1);
        return [.. header, .. mips.Reverse().SelectMany(m => m.Rgb)];
    }

    private static RgbImage Noise(int size, int seed)
    {
        var rgb = new byte[size * size * 3];
        new Random(seed).NextBytes(rgb);
        return new RgbImage(size, size, rgb);
    }

    /// <summary>Nearest-neighbour 2× (a blurry "HD" texture: no new detail).</summary>
    private static RgbImage Double(RgbImage s)
    {
        var w = s.Width * 2;
        var rgb = new byte[w * w * 3];
        for (var y = 0; y < w; y++)
        {
            for (var x = 0; x < w; x++)
            {
                s.Rgb.AsSpan(((y / 2 * s.Width) + (x / 2)) * 3, 3).CopyTo(rgb.AsSpan(((y * w) + x) * 3));
            }
        }

        return new RgbImage(w, w, rgb);
    }

    private string Task()
    {
        var dir = Path.Combine(_root, "povrchy", "wood_woodfloor007a");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "ukol_woodfloor007a.json");
        File.WriteAllText(path, "{\n \"material\": \"wood/woodfloor007a\",\n \"role\": \"povrch\",\n \"rozbor\": {\"basetex\": \"wood/woodfloor007a\"},\n \"soubor\": \"woodfloor007a\",\n \"stav\": \"ceka na obrazek\"\n}");
        return path;
    }

    /// <summary>HL2 = 64 px noise; 444 = sharp 128 px with the same 64 px mip (better), 111 = the HL2 doubled (blurry),
    /// 222 = a VMT whose bump map exists nowhere (incomplete), 333 = another material.</summary>
    private (AddonCandidates Candidates, SurfaceSources Sources) Setup()
    {
        var hl2 = Noise(64, 1);
        Put(Path.Combine(_root, "hl2", "materials", "wood", "woodfloor007a.vtf"), Vtf(hl2));
        PutAddon("444", "materials/wood/woodfloor007a.vmt", Encoding.ASCII.GetBytes(Vmt));
        PutAddon("444", "materials/wood/woodfloor007a.vtf", Vtf(Noise(128, 2), hl2));
        PutAddon("444", "better_floors.txt", []);
        PutAddon("111", "materials/wood/woodfloor007a.vtf", Vtf(Double(hl2), hl2));
        PutAddon("222", "materials/wood/woodfloor007a.vmt",
            Encoding.ASCII.GetBytes("\"LightmappedGeneric\"\n{\n \"$basetexture\" \"wood/woodfloor007a\"\n \"$bumpmap\" \"wood/nowhere_normal\" // comment\n \"$envmap\" \"env_cubemap\"\n}"));
        PutAddon("222", "materials/wood/woodfloor007a.vtf", Vtf(Noise(128, 3), hl2));
        PutAddon("333", "materials/metal/other.vmt", Encoding.ASCII.GetBytes(Vmt));
        var baseFs = new GameFileSystem([new Source("hl2", SourceKind.Dir, Path.Combine(_root, "hl2"))]);
        var sources = new SurfaceSources(Custom);
        var preserve = new Preserve(new PreserveOptions(_root, Custom), _time);
        return (new AddonCandidates(new WorkshopIndex(Workshop), new ReserveIndex(Path.Combine(_root, "rezerva")), sources, () => baseFs,
            new PreservingWriter(preserve)), sources);
    }

    [Fact]
    public void Corr_sharp_and_verdict_follow_rezerva_py()
    {
        var a = Noise(8, 5);
        AddonCandidates.Corr(a, a).Should().BeApproximately(1.0, 1e-12);
        AddonCandidates.Corr(a, new RgbImage(8, 8, a.Rgb.Select(b => (byte)(255 - b)).ToArray())).Should().BeApproximately(-1.0, 1e-12);
        AddonCandidates.Corr(new RgbImage(1, 1, [7, 7, 7]), a).Should().Be(1.0, "a flat image has no variance");
        AddonCandidates.Sharp(Double(a)).Should().Be(0, "pixel pairs of a nearest-neighbour doubling are equal");

        AddonCandidates.Verdict(0.84, 2, 1024, 512, 512).Should().Be(AddonCandidates.OtherContent);
        AddonCandidates.Verdict(0.9, 1.2, 1024, 512, 512).Should().Be(AddonCandidates.Blurry);
        AddonCandidates.Verdict(0.9, 2, 1024, 512, 1024).Should().Be(AddonCandidates.NoGain);
        AddonCandidates.Verdict(0.9, 2, 1024, 512, 512).Should().Be(AddonCandidates.Better);
    }

    [Fact]
    public void Vmt_textures_skip_comments_cubemaps_and_unused_keys()
    {
        const string text = "\"VertexLitGeneric\"\n{\n $basetexture models/X\\Y // \"$detail\" \"a/b\"\n \"$bumpmap\" \"models/x/y_n.vtf\"\n \"$envmap\" \"env_cubemap\"\n \"$parallaxmap\" \"models/x/h\"\n \"$color\" \"[1 1 1]\"\n}";
        AddonCandidates.VmtTextures(text, usedOnly: false).Should().Equal("materials/models/x/y.vtf", "materials/models/x/y_n.vtf", "materials/models/x/h.vtf");
        AddonCandidates.VmtTextures(text, usedOnly: true).Should().Equal("materials/models/x/y.vtf", "materials/models/x/y_n.vtf");
        AddonCandidates.OwnedBy("hd_ws_123", "123").Should().BeTrue();
        AddonCandidates.OwnedBy("hd_kanaly_tex_123", "123").Should().BeTrue();
        AddonCandidates.OwnedBy("hd_kanaly_tex_1234", "123").Should().BeFalse();
    }

    [Fact]
    public void Candidates_are_rated_sorted_and_checked_for_completeness()
    {
        var (c, _) = Setup();
        var task = Task();

        c.Count(TaskFile.Load(task)).Should().Be(3);
        var list = c.List(task);
        list.Select(x => x.Id).Should().Equal("444", "111", "222");

        var best = list[0];
        best.Title.Should().Be("better_floors");
        (best.W, best.H, best.Hl2W, best.CurW).Should().Be((128, 128, 64, 64));
        best.Corr.Should().Be(1.0);
        best.Verdict.Should().Be(AddonCandidates.Better);
        best.Complete.Should().BeTrue();
        best.Deployed.Should().BeFalse();
        File.Exists(best.Preview).Should().BeTrue();
        Path.GetFileName(best.Preview).Should().Be("kand_444_woodfloor007a.png");

        list[1].Verdict.Should().Be(AddonCandidates.Blurry, "doubling the HL2 texture adds no detail");
        list[1].Complete.Should().BeTrue("a texture without a VMT uses the game's VMT");

        list[2].Complete.Should().BeFalse();
        list[2].Missing.Should().Equal("materials/wood/nowhere_normal.vtf");

        Path.GetFileName(c.Preview(task, "444", AddonCandidates.CompareSize)).Should().Be("kand_444_woodfloor007a_2k.png");
        c.Preview(task, "999", AddonCandidates.CompareSize).Should().BeNull();

        // nothing in custom_src: "deployed now" = the HL2 original
        var current = c.CurrentPreview(task)!;
        Path.GetFileName(current).Should().Be("nasazeno_woodfloor007a_2k.png");
        AddonLab.Imaging.Png.PngCodec.Decode(File.ReadAllBytes(current)).Rgb!.Width.Should().Be(64);
    }

    [Fact]
    public async Task Install_copies_into_hd_ws_and_wins_over_our_texture_and_phase4_copies()
    {
        var (c, sources) = Setup();
        var task = Task();
        PutCustom("hd_aa_vlastni_povrchy", "materials/wood/woodfloor007a.vtf", Vtf(Noise(64, 9)));
        PutCustom("0_tex", "materials/wood/woodfloor007a.vtf", Vtf(Noise(64, 8)));

        var calls = new List<string>();
        var bus = new EventBus();
        var events = new List<AppEvent>();
        using var _ = bus.Subscribe<AppEvent>(events.Add);
        var log = Path.Combine(_root, "game", "console.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.WriteAllText(log, "log");
        var pipe = new PythonPipeline(new PipelineOptions("python", _root, log, TimeSpan.FromMinutes(1)), (_, s, a, _) =>
        {
            calls.Add(string.Join(" ", new[] { s }.Concat(a)));
            var stdout = s == "vpk_build.py" ? "kontrola: hra vidi 1 souboru, custom_src+zaklad 1, lisi se 0\n" : "ok\n";
            return System.Threading.Tasks.Task.FromResult(new StepResult(s, a, 0, stdout, "", TimeSpan.Zero));
        });
        var preserve = new Preserve(new PreserveOptions(_root, Custom), _time);
        var deploy = new DeployService(new DeployLock(Path.Combine(_root, "out", "deploy.lock"), preserve, _time), pipe, new FakeGame(), bus, _time);
        var ph = new PolyHavenInstall(new PolyHavenPaths(_root, Custom), deploy, preserve, bus, _time, _ => false);
        var sw = new SurfaceSwitch(sources, ph, deploy, preserve, bus, _time);

        // an incomplete addon is refused before anything runs
        var refused = await sw.InstallFromWorkshopAsync(task, c, "222", TestContext.Current.CancellationToken);
        refused.Status.Should().Be(InstallStatus.ProcessingFailed);
        refused.Summary.Should().Contain("nowhere_normal");
        calls.Should().BeEmpty();

        var r = await sw.InstallFromWorkshopAsync(task, c, "444", TestContext.Current.CancellationToken);
        r.Status.Should().Be(InstallStatus.Deployed, r.Summary);
        calls.Should().Equal("check_all.py pred", "mask_audit.py", "scale_fix_update.py", "check_all.py po", "vpk_build.py nasad --ok");

        File.Exists(Path.Combine(Custom, "hd_ws_444", "materials", "wood", "woodfloor007a.vmt")).Should().BeTrue();
        File.ReadAllBytes(Path.Combine(Custom, "hd_ws_444", "materials", "wood", "woodfloor007a.vtf")).Should()
            .Equal(File.ReadAllBytes(Path.Combine(Workshop, "444", "materials", "wood", "woodfloor007a.vtf")));
        File.Exists(Path.Combine(Custom, "0_tex", "materials", "wood", "woodfloor007a.vtf")).Should().BeFalse("a phase 4 copy would win");
        File.Exists(Path.Combine(Custom, "hd_aa_vlastni_povrchy", "materials", "wood", "woodfloor007a.vtf")).Should().BeFalse("our texture would win");
        Directory.EnumerateFiles(Path.Combine(_root, "removed"), "woodfloor007a.vtf", SearchOption.AllDirectories).Should().HaveCount(2, "nothing is deleted");

        var t = TaskFile.Load(task);
        sources.Current(t).Should().Be(new DeployedSource(InstalledKind.Addon, "hd_ws_444", "hd_ws_444"));
        t.StateText.Should().StartWith("NASAZENO 26. 11. 10:00 (addon hd_ws_444;");
        var rec = DeployHistory.Find(t, InstalledKind.Addon, "hd_ws_444")!;
        DeployHistory.Files(rec).Should().HaveCount(2);
        events.OfType<AddonInstalled>().Should().ContainSingle().Which.WorkshopId.Should().Be("444");

        var after = c.List(task);
        after.Single(x => x.Id == "444").Deployed.Should().BeTrue();
        after.Single(x => x.Id == "444").Folder.Should().Be("hd_ws_444");
        after.Single(x => x.Id == "111").Deployed.Should().BeFalse();
        AddonLab.Imaging.Png.PngCodec.Decode(File.ReadAllBytes(c.CurrentPreview(task)!)).Rgb!.Width.Should().Be(128, "the addon's texture is deployed now");
    }

    private sealed class FakeGame : IGameProcess
    {
        public bool IsRunning() => false;
    }
}
