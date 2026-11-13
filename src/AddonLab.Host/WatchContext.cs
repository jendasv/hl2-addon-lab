using System.Diagnostics;
using System.Text;
using AddonLab.Core.Events;
using AddonLab.Core.Preservation;
using AddonLab.Core.Tasks;
using AddonLab.Core.Watch;

namespace AddonLab.Host;

/// <summary>Why the F7 watcher cannot start.</summary>
public enum WatchBlock
{
    None,
    AlreadyRunning,
    LegacyRunning,
}

/// <summary>
/// Hosting of the F7 watcher (PLAN §6.1): one watcher at a time (exclusively opened <c>out\app_watch.lock</c>, released by
/// the OS even when the process dies – GUI and <c>al watch</c>),
/// not while the legacy <c>povrch.py watch</c> runs (both would create the same tasks), legacy lines into
/// <c>out\povrch_watch.log</c> (spec watcher.md §3).
/// </summary>
public sealed class WatchContext(GameContext game, Preserve preserve, TimeProvider time, IEventBus events)
{
    public WatcherPaths Paths => new(
        Path.Combine(game.Paths.Game, "console.log"),
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(game.Paths.Tasks))!, "povrch_state.json"),
        Path.Combine(game.Paths.AddonlabRoot, "surfaces"));

    public string LegacyLog => Path.Combine(game.Paths.AddonlabRoot, "out", "povrch_watch.log");

    public string ClaimFile => Path.Combine(game.Paths.AddonlabRoot, "out", "app_watch.lock");

    public F7Watcher Create()
    {
        var maker = game.CreateTaskMaker(preserve, time, events);
        return new F7Watcher(Paths, ev => maker.Make(TaskRequest.FromSample(ev)), events);
    }

    /// <summary>Claims the single watcher slot; null + reason when it cannot run. Dispose to release.</summary>
    public IDisposable? TryClaim(out WatchBlock block)
    {
        if (LegacyRunning())
        {
            block = WatchBlock.LegacyRunning;
            return null;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(ClaimFile)!);
        try
        {
            // operational marker, removed on close (not content – like deploy.lock)
            var fs = new FileStream(ClaimFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            fs.Write(Encoding.ASCII.GetBytes(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            fs.Flush();
            block = WatchBlock.None;
            return fs;
        }
        catch (IOException)
        {
            block = WatchBlock.AlreadyRunning;
            return null;
        }
    }

    /// <summary>Status without claiming: legacy running, or the slot taken by another app process.</summary>
    public WatchBlock Status()
    {
        if (LegacyRunning())
        {
            return WatchBlock.LegacyRunning;
        }

        using var claim = TryClaim(out var block);
        return block;
    }

    /// <summary>Appends <c>POVRCH:</c> lines of watcher/task/deploy events to <c>out\povrch_watch.log</c> (UTF-8).</summary>
    public IDisposable WriteLegacyLog() => events.Subscribe<AppEvent>(e =>
    {
        if (LegacyEventText.Line(e) is { } line)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LegacyLog)!);
            File.AppendAllText(LegacyLog, line + "\r\n", new UTF8Encoding(false));
        }
    });

    /// <summary>A python process with <c>povrch.py</c> and <c>watch</c> on its command line (CIM query through PowerShell).</summary>
    public static bool LegacyRunning()
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in new[]
        {
            "-NoProfile", "-NonInteractive", "-Command",
            "Get-CimInstance Win32_Process -Filter \"Name like 'python%'\" | ForEach-Object { $_.CommandLine }",
        })
        {
            psi.ArgumentList.Add(a);
        }

        try
        {
            using var p = Process.Start(psi);
            if (p is null)
            {
                return false;
            }

            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(15000);
            return IsLegacyWatch(output);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    internal static bool IsLegacyWatch(string commandLines) => commandLines.Split('\n').Any(l =>
        l.Contains("povrch.py", StringComparison.OrdinalIgnoreCase)
        && l.Split([' ', '"', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries).Any(t => t.Equals("watch", StringComparison.OrdinalIgnoreCase)));
}
