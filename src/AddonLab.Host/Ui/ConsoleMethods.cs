using System.Diagnostics;
using System.Text.Json.Serialization;
using AddonLab.Ai.Agents;
using AddonLab.Core.Preservation;
using AddonLab.Host.Settings;
using AddonLab.Host.Terminal;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Host.Ui;

/// <summary>Host → UI: text from the agent console (VT sequences).</summary>
public sealed record ConsoleOutput([property: JsonPropertyName("data")] string Data);

/// <summary>Host → UI: the agent process ended.</summary>
public sealed record ConsoleExit([property: JsonPropertyName("code")] int Code);

/// <summary>
/// The bottom agent console of the window (F7f, ADR-17): the agent CLI in a pseudo console, started in the prepared
/// workspace <c>out\app_agent</c> exactly like <c>al agent</c>. One console per window; closing the window ends it.
/// </summary>
public sealed class AgentConsole(UiHost host, Func<ProcessStartInfo> start) : IDisposable
{
    public const string OutputMessage = "console.output";
    public const string ExitMessage = "console.exit";

    private readonly Lock _gate = new();
    private PseudoConsole? _pty;

    public bool Running
    {
        get
        {
            lock (_gate)
            {
                return _pty is not null;
            }
        }
    }

    /// <summary>Starts the agent unless it runs; returns whether a new process started.</summary>
    public bool Start(short cols, short rows)
    {
        lock (_gate)
        {
            if (_pty is not null)
            {
                _pty.Resize(cols, rows);
                return false;
            }

            var pty = PseudoConsole.Start(start(), cols, rows);
            pty.Output += data => host.Post(OutputMessage, new ConsoleOutput(data));
            pty.Exited += code =>
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_pty, pty))
                    {
                        _pty = null;
                    }
                }

                pty.Dispose();
                host.Post(ExitMessage, new ConsoleExit(code));
            };
            _pty = pty;
            return true;
        }
    }

    public void Input(string data)
    {
        lock (_gate)
        {
            _pty?.Write(data);
        }
    }

    public void Resize(short cols, short rows)
    {
        lock (_gate)
        {
            _pty?.Resize(cols, rows);
        }
    }

    /// <summary>Ends the agent (closing the pseudo console terminates it).</summary>
    public void Stop()
    {
        PseudoConsole? pty;
        lock (_gate)
        {
            (pty, _pty) = (_pty, null);
        }

        pty?.Dispose();
    }

    public void Dispose() => Stop();
}

public static class ConsoleMethods
{
    /// <summary>
    /// <c>al.exe</c> for the agent's instructions: next to the app (publish), else the CLI build output of this
    /// repository (development), else <c>al</c> on PATH.
    /// </summary>
    public static string FindAl(string baseDirectory)
    {
        var here = Path.Combine(baseDirectory, "al.exe");
        if (File.Exists(here))
        {
            return here;
        }

        for (var dir = new DirectoryInfo(baseDirectory); dir is not null; dir = dir.Parent)
        {
            foreach (var cfg in new[] { "Release", "Debug" })
            {
                var p = Path.Combine(dir.FullName, "src", "AddonLab.Cli", "bin", cfg, "net10.0-windows", "al.exe");
                if (File.Exists(p))
                {
                    return p;
                }
            }
        }

        return "al";
    }

    /// <summary>Registers <c>console.start|input|resize|stop</c>; the returned console is disposed with the window.</summary>
    public static AgentConsole Register(UiHost host, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(services);
        var ai = services.GetRequiredService<AiContext>();
        var store = services.GetRequiredService<SettingsStore>();
        var preserve = services.GetRequiredService<Preserve>();

        ProcessStartInfo Start()
        {
            try
            {
                var provider = ai.Agent;
                var info = ai.Workspace(FindAl(AppContext.BaseDirectory), store.Load().Language);
                AgentWorkspace.Ensure(info, provider, new PreservingWriter(preserve));
                return provider.Interactive(info.Directory, [info.Tasks, info.Surfaces]);
            }
            catch (AgentCliException ex)
            {
                throw new RpcException("agent", ex.Message);
            }
        }

        var console = new AgentConsole(host, Start);
        static short Size(System.Text.Json.JsonElement? p, string name, short fallback) =>
            p is { ValueKind: System.Text.Json.JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.TryGetInt16(out var n) && n > 0 ? n : fallback;

        host.Register("console.start", (p, _) =>
        {
            try
            {
                return Task.FromResult<object?>(new { started = console.Start(Size(p, "cols", 120), Size(p, "rows", 30)) });
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                throw new RpcException("agent", ex.Message);
            }
        });
        host.Register("console.input", (p, _) =>
        {
            console.Input(UiHost.Str(p, "data"));
            return Task.FromResult<object?>(null);
        });
        host.Register("console.resize", (p, _) =>
        {
            console.Resize(Size(p, "cols", 120), Size(p, "rows", 30));
            return Task.FromResult<object?>(null);
        });
        host.Register("console.stop", (_, _) =>
        {
            console.Stop();
            return Task.FromResult<object?>(null);
        });
        host.Register("console.status", (_, _) => Task.FromResult<object?>(new { running = console.Running }));
        return console;
    }
}
