using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AddonLab.Core.Bsp;
using AddonLab.Core.Events;
using AddonLab.Core.Preservation;
using AddonLab.Core.Prompts;
using AddonLab.Core.Py;
using AddonLab.Core.Reserve;
using AddonLab.Core.Tasks;
using AddonLab.Core.Watch;
using AddonLab.Imaging.Png;
using Microsoft.Extensions.Time.Testing;

namespace AddonLab.Core.Tests.Parity;

/// <summary>
/// Corpus <c>ukoly\</c>: make_task over all F7 samples (log order), a repeat of the first sample and two manual tasks
/// (<c>make_corpus.cast_ukoly</c>). Every file must match: texts byte for byte (corpus root → &lt;KORPUS&gt;), PNGs by pixels.
/// </summary>
[Trait(Corpus.Category, Corpus.Parity)]
public sealed partial class TaskMakerParityTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "addonlab_make_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [GeneratedRegex(@"-> (.*)\\ukoly\\povrchy\\", RegexOptions.CultureInvariant)]
    private static partial Regex CorpusRootInEvents();

    [Fact]
    public void Make_task_sequence_matches_oracle()
    {
        var udalosti = Corpus.Json("ukoly/udalosti.json").AsArray();
        CorpusFingerprint.RequireFresh();
        var corpusRoot = udalosti.SelectMany(u => u!["vystup"]!.AsArray()).Select(l => CorpusRootInEvents().Match((string)l!))
            .First(m => m.Success).Groups[1].Value;
        var outRoot = Path.Combine(_root, "out");
        var paths = new TaskPaths(Path.Combine(outRoot, "ukoly", "povrchy"), @"C:\addonlab\surfaces", Corpus.PathOf("ukoly/_vstup_screenshots"));

        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 12, 11, 0, 0, TimeSpan.Zero));
        time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Central Europe Standard Time"));
        var bus = new EventBus();
        var lines = new List<string>();
        using var sub = bus.Subscribe<AppEvent>(e => lines.Add(LegacyEventText.Line(e) ?? e.Code));
        var (game, baseFs) = AnalysisParityTests.Fs.Value;
        var maker = new TaskMaker(paths, game, baseFs, new MapFiles(game, baseFs), new ReserveIndex(Path.Combine(Corpus.Lab, "out", "rezerva")),
            PromptTemplate.Default, new PreservingWriter(new Preserve(new PreserveOptions(_root, Path.Combine(_root, "custom_src")), time)), time, bus, oracle: true);

        // Inputs exactly like cast_ukoly: samples of all measure\*.log in name order, repeat of the first, manual tasks.
        var evs = new List<(string Log, F7Sample Ev)>();
        foreach (var c in Corpus.Json("log/prehled.json").AsArray().Where(c => ((string)c!["soubor"]!).EndsWith(".log", StringComparison.Ordinal))
                     .OrderBy(c => (string)c!["soubor"]!, StringComparer.Ordinal))
        {
            var name = (string)c!["soubor"]!;
            var text = Encoding.Latin1.GetString(Corpus.Input(Path.Combine(Corpus.Lab, "measure", name), (string)c["sha256"]!));
            evs.AddRange(ConsoleLogParser.SamplesFrom(PyText.SplitLines(text), 0).Select(e => (name, e)));
        }

        var requests = evs.Select(e => TaskRequest.FromSample(e.Ev))
            .Append(TaskRequest.FromSample(evs[0].Ev))
            .Append(TaskRequest.Manual("wood/woodshutters001a", "d2_coast_07"))
            .Append(TaskRequest.Manual("plaster/plasterwall029c", "d2_coast_07"))
            .ToList();
        requests.Should().HaveCount(udalosti.Count);

        // Missing screenshots: cast_ukoly created nejnovejsi_NN.jpg (mtime = frozen time - 10 s); make_task finds the
        // newest one itself (same mtime for all -> first in folder order).
        for (var i = 0; i < requests.Count; i++)
        {
            lines.Clear();
            var r = requests[i];
            maker.Make(r);
            var expected = udalosti[i]!["vystup"]!.AsArray().Select(l => Normalize((string)l!, corpusRoot)).ToList();
            lines.Select(l => Normalize(l, outRoot)).Should().Equal(expected, $"events of call {i} ({r.Material})");
        }

        CompareFolders(Corpus.PathOf("ukoly/povrchy"), paths.TasksRoot, corpusRoot, outRoot);
    }

    private static string Normalize(string s, string root) =>
        s.Replace(root.Replace(@"\", @"\\", StringComparison.Ordinal), "<KORPUS>", StringComparison.Ordinal)
            .Replace(root, "<KORPUS>", StringComparison.Ordinal);

    private static void CompareFolders(string expectedDir, string actualDir, string expectedRoot, string actualRoot)
    {
        static List<string> Files(string d) => Directory.GetFiles(d, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(d, f)).Order(StringComparer.Ordinal).ToList();

        Files(actualDir).Should().Equal(Files(expectedDir));
        foreach (var rel in Files(expectedDir))
        {
            var e = File.ReadAllBytes(Path.Combine(expectedDir, rel));
            var a = File.ReadAllBytes(Path.Combine(actualDir, rel));
            if (rel.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                var pe = PngCodec.Decode(e).Rgb;
                var pa = PngCodec.Decode(a).Rgb;
                (pa.Width, pa.Height, pa.RowsSha256()).Should().Be((pe.Width, pe.Height, pe.RowsSha256()), rel);
            }
            else if (rel.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                Normalize(Encoding.UTF8.GetString(a), actualRoot).Should().Be(Normalize(Encoding.UTF8.GetString(e), expectedRoot), rel);
            }
            else
            {
                a.Should().Equal(e, rel);
            }
        }
    }
}
