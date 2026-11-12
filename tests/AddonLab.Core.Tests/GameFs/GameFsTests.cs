using System.Buffers.Binary;
using System.Text;
using AddonLab.Core.GameFs;
using AddonLab.Core.Tests.Parity;

namespace AddonLab.Core.Tests.GameFs;

public sealed class GameFsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "addonlab_gamefs_" + Guid.NewGuid().ToString("N"));

    public GameFsTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData(@"\Materials\\Wood//X.VTF ", "materials/wood/x.vtf")]
    [InlineData("///a////b", "a/b")]
    [InlineData("", "")]
    public void Norm_matches_srclib(string input, string expected) => GamePath.Norm(input).Should().Be(expected);

    [Fact]
    public void Decode_text_handles_boms_and_falls_back_to_latin1()
    {
        GamePath.DecodeText([0xEF, 0xBB, 0xBF, 0xC4, 0x8D]).Should().Be("č");
        GamePath.DecodeText(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("ab")).ToArray()).Should().Be("ab");
        GamePath.DecodeText(Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes("ab")).ToArray()).Should().Be("ab");
        GamePath.DecodeText([0x61, 0xE8]).Should().Be("aè"); // invalid UTF-8 -> latin-1
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Vpk_reads_preload_dir_and_archive_data(int version)
    {
        var path = Path.Combine(_dir, "pak_dir.vpk");
        WriteVpk(path, version);

        var vpk = new Vpk(path);

        vpk.Names.Should().BeEquivalentTo("materials/a.vmt", "materials/b.vtf", "root.txt", "maps/m.bsp");
        Encoding.ASCII.GetString(vpk.Read("Materials/A.VMT")).Should().Be("PRE");
        Encoding.ASCII.GetString(vpk.Read("materials/b.vtf")).Should().Be("pDIRDATA");
        Encoding.ASCII.GetString(vpk.ReadHead("materials/b.vtf", 3)).Should().Be("pDI");
        Encoding.ASCII.GetString(vpk.Read("root.txt")).Should().Be("R");
        Encoding.ASCII.GetString(vpk.Read("maps/m.bsp")).Should().Be("ARCHIVED");
        vpk.Size("materials/b.vtf").Should().Be(8);
    }

    [Fact]
    public void First_source_wins()
    {
        var a = Path.Combine(_dir, "a");
        var b = Path.Combine(_dir, "b");
        Directory.CreateDirectory(Path.Combine(a, "materials"));
        Directory.CreateDirectory(Path.Combine(b, "materials"));
        File.WriteAllText(Path.Combine(a, "materials", "x.vmt"), "A");
        File.WriteAllText(Path.Combine(b, "materials", "X.vmt"), "B");
        File.WriteAllText(Path.Combine(b, "materials", "y.vmt"), "Y");

        var fs = new GameFileSystem([new Source("a", SourceKind.Dir, a), new Source("b", SourceKind.Dir, b)]);

        fs.Winner("materials/x.vmt")!.Label.Should().Be("a");
        fs.Providers("MATERIALS\\X.VMT").Select(s => s.Label).Should().Equal("a", "b");
        Encoding.ASCII.GetString(fs.Winner("materials/y.vmt")!.Read("materials/y.vmt")).Should().Be("Y");
        fs.Winner("nope").Should().BeNull();
    }

    [Fact]
    public void Custom_addons_sort_case_insensitively_and_stably()
    {
        var layout = new GameLayout(Path.Combine(_dir, "steamapps"), _dir);
        foreach (var n in new[] { "zz_merged", "0_fixes", "HD_ai", "hd_aa" })
        {
            Directory.CreateDirectory(Path.Combine(layout.GameCustom, n));
        }

        layout.CustomAddons().Should().Equal("0_fixes", "hd_aa", "HD_ai", "zz_merged");
    }

    [Fact]
    [Trait(Corpus.Category, Corpus.Parity)]
    public void Real_game_map_winner_matches_corpus()
    {
        CorpusFingerprint.RequireFresh();
        var layout = GameLayout.Default;
        var baseSources = layout.BaseSources();
        var game = layout.GameFs(baseSources);
        var bases = layout.BaseFs(baseSources);

        foreach (var map in new[] { "d2_coast_07", "d1_trainstation_01", "d1_canals_01", "d3_c17_01" })
        {
            var expected = Corpus.Json($"bsp/{map}_rays.json");
            var rel = $"maps/{map}.bsp";
            var src = game.Winner(rel) ?? bases.Winner(rel);
            src.Should().NotBeNull(map);
            Corpus.Sha256(src!.Read(rel)).Should().Be((string)expected["bsp_sha256"]!, map);
        }
    }

    /// <summary>VPK with: preload-only entry, data in the dir file (0x7FFF), root file (" " dir), archive 000.</summary>
    private static void WriteVpk(string path, int version)
    {
        var tree = new MemoryStream();
        var dirData = new MemoryStream();
        var archive = new MemoryStream();

        void Str(string s)
        {
            tree.Write(Encoding.Latin1.GetBytes(s));
            tree.WriteByte(0);
        }

        void EntryBytes(byte[] preload, int arc, int off, int len)
        {
            var e = new byte[18];
            BinaryPrimitives.WriteUInt16LittleEndian(e.AsSpan(4), (ushort)preload.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(e.AsSpan(6), (ushort)arc);
            BinaryPrimitives.WriteUInt32LittleEndian(e.AsSpan(8), (uint)off);
            BinaryPrimitives.WriteUInt32LittleEndian(e.AsSpan(12), (uint)len);
            BinaryPrimitives.WriteUInt16LittleEndian(e.AsSpan(16), 0xFFFF);
            tree.Write(e);
            tree.Write(preload);
        }

        Str("vmt");
        Str("materials");
        Str("a");
        EntryBytes("PRE"u8.ToArray(), 0x7FFF, 0, 0);
        Str(string.Empty);
        Str(string.Empty);
        Str("vtf");
        Str("materials");
        Str("b");
        var dirOff = (int)dirData.Length;
        dirData.Write("DIRDATA"u8);
        EntryBytes("p"u8.ToArray(), 0x7FFF, dirOff, 7);
        Str(string.Empty);
        Str(string.Empty);
        Str("txt");
        Str(" ");
        Str("root");
        EntryBytes("R"u8.ToArray(), 0x7FFF, 0, 0);
        Str(string.Empty);
        Str(string.Empty);
        Str("bsp");
        Str("maps");
        Str("m");
        archive.Write("xxARCHIVED"u8);
        EntryBytes([], 0, 2, 8);
        Str(string.Empty);
        Str(string.Empty);
        Str(string.Empty);

        var header = new byte[version == 1 ? 12 : 28];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x55AA1234);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint)version);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), (uint)tree.Length);
        File.WriteAllBytes(path, [.. header, .. tree.ToArray(), .. dirData.ToArray()]);
        File.WriteAllBytes(path.Replace("_dir.vpk", "_000.vpk", StringComparison.Ordinal), archive.ToArray());
    }
}
