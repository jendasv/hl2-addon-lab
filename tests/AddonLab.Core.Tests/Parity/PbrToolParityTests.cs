using System.Diagnostics;
using AddonLab.Imaging.Pbr;

namespace AddonLab.Core.Tests.Parity;

/// <summary>
/// The taken-over pbrtool against the original <c>C:\addonlab\tools\pbrtool\pbrtool.exe</c> (.NET Framework 4):
/// same command line and inputs → byte-identical output files, same exit code and printed text (spec imaging.md §8).
/// Inputs come from the corpus <c>own\</c> (intermediate PNGs of the oracle run).
/// </summary>
[Trait(Corpus.Category, Corpus.Parity)]
public sealed class PbrToolParityTests : IDisposable
{
    private static readonly string Exe = Path.Combine(Corpus.Lab, "tools", "pbrtool", "pbrtool.exe");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "addonlab_pbr_" + Guid.NewGuid().ToString("N"));

    public PbrToolParityTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static string Work(string caseName, string file) =>
        Corpus.Require($"own/{caseName}/root/work/own_{caseName[(caseName.IndexOf("__", StringComparison.Ordinal) + 2)..]}/{file}");

    /// <summary>Command templates: {in:case/file} = corpus work file, {src:case/rel} = case input, {out:name} = output file (compared).</summary>
    public static TheoryData<string, string> Commands() => new()
    {
        { "own_liny_blendx", "own {in:concrete__concretewall047c/up2.png} {out:o.png} 1024 1024 mean=120,118,110 liny=56,978 blendx=64" },
        { "own_grid", "own {in:concrete__concretefloor032a/up2.png} {out:o.png} 1024 1024 mean=100,100,100 grid=324,676/356,686" },
        { "own_gridx_meanrect", "own {in:metal__metalwall003a/up2.png} {out:o.png} 1024 1024 mean=90,95,100 meanrect=0,100,500,900 gridx=70,240,410,590,756,924 liny=60,978" },
        { "own_stretch_remapy_band", "own {src:metal__metaltruss020a/work/steel_beam_03_x3.png} {out:o.png} 512 512 stretch=1 remapy=0,16,98,385,392,480,503,512:0,32,120,384,392,484,496,512 bandmean=0-32:106,81,67;32-120:80,85,69;120-392:115,113,86;392-484:106,103,82;484-512:110,110,93" },
        { "own_crop_pad", "own {in:concrete__concretestair007a/up2.png} {out:o.png} 1024 224 mean=161,153,136 padbottom=288 blendx=48 crop=0,632,3344,1438 stretch=1" },
        { "own_padright", "own {in:wood__woodshutters001a/up2.png} {out:o.png} 688 1024 mean=80,70,60 padright=336 stretch=1" },
        { "self", "self {in:concrete__concretewall047c/color.png} {out:n.png} {out:r.png}" },
        { "self_hladka", "self {in:nature__gravelfloor004a/color.png} {out:n.png} {out:r.png} blur=4 sila=0.5" },
        { "planks", "planks {in:wood__woodfloor008a/color.png} {out:p.png}" },
        { "bake", "bake {in:brick__brickwall017a/color.png} {in:brick__brickwall017a/normal.png} - {out:b.png} 0.25" },
        { "setalpha", "setalpha {in:concrete__concretewall047c/normal.png} {out:a.png} 137" },
        { "vtf_dxt1_color", "vtf {in:brick__brickwall017a/color_baked.png} {out:c.vtf} dxt1 color" },
        { "vtf_dxt5_normal", "vtf {in:wood__woodfloor008a/normal_planks.png} {out:n.vtf} dxt5 normal" },
        { "vtf_dxt1_normal_maxw", "vtf {in:concrete__concretewall047c/normal.png} {out:n.vtf} dxt1 normal 512" },
        { "unknown", "nonsense" },
    };

    [Theory]
    [MemberData(nameof(Commands))]
    public void Command_matches_original_exe(string name, string template)
    {
        _ = name;
        Assert.SkipUnless(File.Exists(Exe), $"Original pbrtool.exe missing: {Exe}");
        var outputs = new List<string>();
        string[] Args(string side) => [.. template.Split(' ').Select(t =>
        {
            if (t.StartsWith("{in:", StringComparison.Ordinal))
            {
                var spec = t[4..^1];
                var slash = spec.IndexOf('/', StringComparison.Ordinal);
                return Work(spec[..slash], spec[(slash + 1)..]);
            }

            if (t.StartsWith("{src:", StringComparison.Ordinal))
            {
                var spec = t[5..^1];
                var slash = spec.IndexOf('/', StringComparison.Ordinal);
                return Corpus.Require($"own/{spec[..slash]}/root/{spec[(slash + 1)..]}");
            }

            if (t.StartsWith("{out:", StringComparison.Ordinal))
            {
                var file = t[5..^1];
                if (side == "app")
                {
                    outputs.Add(file);
                }

                Directory.CreateDirectory(Path.Combine(_dir, side));
                return Path.Combine(_dir, side, file);
            }

            return t;
        })];

        var exeArgs = Args("exe");
        var appArgs = Args("app");
        var (exeCode, exeOut) = RunExe(exeArgs);
        var app = PbrTool.Run(appArgs);

        app.ExitCode.Should().Be(exeCode, app.Error);
        app.Output.Should().Be(exeOut, "printed text (cs-CZ formatting)");
        foreach (var file in outputs)
        {
            var e = Path.Combine(_dir, "exe", file);
            var a = Path.Combine(_dir, "app", file);
            File.Exists(a).Should().Be(File.Exists(e), file);
            if (File.Exists(e))
            {
                Corpus.Sha256(File.ReadAllBytes(a)).Should().Be(Corpus.Sha256(File.ReadAllBytes(e)), $"{file} must be byte-identical");
            }
        }
    }

    [Fact]
    public void Output_is_cs_CZ_regardless_of_thread_culture()
    {
        var input = Work("concrete__concretewall047c", "up2.png");
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            var outputs = new List<string>();
            foreach (var c in new[] { "en-US", "de-AT", "cs-CZ" })
            {
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(c);
                outputs.Add(PbrTool.Run("own", input, Path.Combine(_dir, c + ".png"), "256", "256", "mean=120,118,110").Output);
                System.Globalization.CultureInfo.CurrentCulture.Name.Should().Be(c, "the caller's culture is restored");
            }

            outputs.Distinct(StringComparer.Ordinal).Should().ContainSingle();
            outputs[0].Should().Contain("barva x 0,");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    private static (int Code, string Output) RunExe(string[] args)
    {
        var psi = new ProcessStartInfo(Exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        p.WaitForExit();
        _ = stderr.Result;
        return (p.ExitCode, stdout.Result.Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}
