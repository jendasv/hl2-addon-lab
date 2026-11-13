using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AddonLab.Core.Preservation;
using AddonLab.Core.Py;

namespace AddonLab.Core.Deploy;

/// <summary>Content of <c>deploy.lock</c> (spec deploy.md §3): holder, pid + its start time, since, material, token.</summary>
public sealed record DeployLockInfo(string? Holder, long? Pid, string? PidStart, string? Since, string? Material, string? Token)
{
    internal static DeployLockInfo From(JsonObject o) => new(
        (string?)o["kdo"], o["pid"] is JsonValue p && p.TryGetValue<long>(out var pid) ? pid : null, (string?)o["pid_start"],
        (string?)o["od"], (string?)o["material"], (string?)o["token"]);

    /// <summary>The oracle's refusal line (tools\deploy_lock.py <c>message</c>).</summary>
    public string Message => $"NASAZENI BEZI: {Holder} od {Since} ({Material ?? "-"})";
}

/// <summary>Another live process holds the deploy lock.</summary>
public sealed class DeployLockedException(DeployLockInfo holder) : Exception(holder?.Message)
{
    public DeployLockInfo Holder { get; } = holder ?? throw new ArgumentNullException(nameof(holder));
}

/// <summary>
/// Deploy lock <c>C:\addonlab\out\deploy.lock</c> (ADR-13, spec deploy.md §3), the same file and rules as the shared
/// <c>tools\deploy_lock.py</c> used by <c>vpk_build.py</c> and the legacy watcher: atomic create, holder alive =
/// process exists with the same start time (PID reuse), stale lock → Preserve and take over, the token goes to the
/// pipeline steps in <see cref="EnvToken"/>.
/// </summary>
public sealed class DeployLock(string path, Preserve preserve, TimeProvider time, Func<long, string?>? startOf = null)
{
    public const string EnvToken = "ADDONLAB_DEPLOY_TOKEN";

    private readonly Func<long, string?> _startOf = startOf ?? ProcessStart;

    public string Path { get; } = path;

    /// <summary>Process start time like Python <c>isoformat(timespec="milliseconds")</c> with the local offset; null = not running.</summary>
    public static string? ProcessStart(long pid)
    {
        try
        {
            using var p = Process.GetProcessById(checked((int)pid));
            if (p.HasExited)
            {
                return null;
            }

            return Format(new DateTimeOffset(p.StartTime));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or OverflowException)
        {
            return null;
        }
    }

    internal static string Format(DateTimeOffset t) => t.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);

    /// <summary>Lock content; null = no lock; an unreadable (half-written) file is read twice, then treated as dead.</summary>
    public DeployLockInfo? Read()
    {
        for (var i = 0; ; i++)
        {
            try
            {
                return PyJson.Parse(File.ReadAllText(Path, Encoding.UTF8)) is JsonObject o ? DeployLockInfo.From(o) : Dead;
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException)
            {
                if (i > 0)
                {
                    return Dead;
                }

                Thread.Sleep(200);
            }
        }
    }

    private static readonly DeployLockInfo Dead = new(null, null, null, null, null, null);

    public bool IsAlive(DeployLockInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (info.Pid is not { } pid || _startOf(pid) is not { } now)
        {
            return false;
        }

        return DateTimeOffset.TryParse(now, CultureInfo.InvariantCulture, DateTimeStyles.None, out var a)
            && DateTimeOffset.TryParse(info.PidStart, CultureInfo.InvariantCulture, DateTimeStyles.None, out var b)
            && a == b;
    }

    /// <summary>
    /// Takes the lock for <paramref name="holder"/> (<c>app</c>, <c>cli</c>…); a stale lock is preserved and taken over
    /// (reported through <paramref name="onStale"/>). Throws <see cref="DeployLockedException"/> when a live process holds it.
    /// </summary>
    public DeployLockHandle Acquire(string holder, string? material, Action<DeployLockInfo, string?>? onStale = null)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (Read() is { } info)
            {
                if (IsAlive(info))
                {
                    throw new DeployLockedException(info);
                }

                onStale?.Invoke(info, preserve.MoveAway(Path));
            }

            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            var self = Environment.ProcessId;
            var me = new JsonObject
            {
                ["kdo"] = holder,
                ["pid"] = self,
                ["pid_start"] = _startOf(self),
                ["od"] = time.GetLocalNow().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                ["material"] = material,
                ["token"] = token,
            };
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            try
            {
                using (var fs = new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                {
                    fs.Write(new UTF8Encoding(false).GetBytes(PyJson.Dumps(me, indent: 1, ensureAscii: false)));
                }

                return new DeployLockHandle(this, token);
            }
            catch (IOException) when (File.Exists(Path))
            {
                // somebody was faster – judge the new lock again
            }
        }

        throw new DeployLockedException(Read() ?? Dead);
    }

    /// <summary>Removes the lock only when it still carries <paramref name="token"/> (an operational file, not content).</summary>
    internal void Release(string token)
    {
        if (Read() is { } info && string.Equals(info.Token, token, StringComparison.Ordinal))
        {
            File.Delete(Path);
        }
    }

    /// <summary><c>al deploy unlock</c>: preserves a lock whose holder is dead; a live holder → false.</summary>
    public bool Unlock(out DeployLockInfo? info, out string? preservedTo)
    {
        info = Read();
        preservedTo = null;
        if (info is null)
        {
            return true;
        }

        if (IsAlive(info))
        {
            return false;
        }

        preservedTo = preserve.MoveAway(Path);
        return true;
    }
}

/// <summary>The held lock; disposing releases it (also on error – <c>finally</c>).</summary>
public sealed class DeployLockHandle : IDisposable
{
    private readonly DeployLock _owner;
    private bool _released;

    internal DeployLockHandle(DeployLock owner, string token) => (_owner, Token) = (owner, token);

    public string Token { get; }

    public void Dispose()
    {
        if (!_released)
        {
            _released = true;
            _owner.Release(Token);
        }
    }
}
