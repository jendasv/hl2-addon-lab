using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AddonLab.Core.GameFs;

namespace AddonLab.Core.Tests.Parity;

/// <summary>
/// Port of <c>make_corpus.otisk_vstupu()</c>: fingerprint of custom_src (path|size|mtime) and the game VPKs.
/// Parity tests that read the game skip when it differs from <c>korpus.json</c> (stale corpus).
/// </summary>
internal static class CorpusFingerprint
{
    private static readonly Lazy<string?> StaleReason = new(ComputeStaleReason);

    /// <summary>Skips the calling test when the game or custom_src changed since the corpus was generated.</summary>
    public static void RequireFresh() =>
        Assert.SkipWhen(StaleReason.Value is not null, StaleReason.Value ?? string.Empty);

    public static (int Files, string CustomSha, string GameSha) Compute(GameLayout layout)
    {
        var h = new StringBuilder();
        var n = 0;
        var lab = layout.AddonlabRoot;
        void Walk(string dir)
        {
            foreach (var f in Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal))
            {
                var p = Path.Combine(dir, f!);
                var info = new FileInfo(p);
                var rel = Path.GetRelativePath(lab, p).Replace('\\', '/').ToLowerInvariant();
                h.Append(CultureInfo.InvariantCulture, $"{rel}|{info.Length}|{UnixSeconds(info)}\n");
                n++;
            }

            foreach (var d in Directory.GetDirectories(dir).OrderBy(x => Path.GetFileName(x), StringComparer.Ordinal))
            {
                Walk(d);
            }
        }

        var custom = Path.Combine(lab, "custom_src");
        if (Directory.Exists(custom))
        {
            Walk(custom);
        }

        var g = new StringBuilder();
        foreach (var (label, kind, path) in layout.BaseSpec())
        {
            if (kind == SourceKind.Vpk && File.Exists(path))
            {
                var info = new FileInfo(path);
                g.Append(CultureInfo.InvariantCulture, $"{label}|{info.Length}|{UnixSeconds(info)}\n");
            }
        }

        return (n, Sha(h), Sha(g));
    }

    private static long UnixSeconds(FileInfo f) =>
        (long)Math.Truncate((f.LastWriteTimeUtc - DateTime.UnixEpoch).TotalSeconds);

    private static string Sha(StringBuilder sb) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));

    private static string? ComputeStaleReason()
    {
        var path = Corpus.PathOf("korpus.json");
        if (!File.Exists(path))
        {
            return "Corpus missing – run legacy\\korpus\\make_corpus.py.";
        }

        var v = Corpus.Json("korpus.json")["vstupy"]!;
        var (files, customSha, gameSha) = Compute(GameLayout.Default);
        if (files != (int)v["custom_src_souboru"]! || customSha != (string)v["custom_src_sha256"]!)
        {
            return "Corpus stale: custom_src changed since generation – regenerate the corpus.";
        }

        return gameSha != (string)v["hra_vpk_sha256"]! ? "Corpus stale: game VPKs changed – regenerate the corpus." : null;
    }
}
