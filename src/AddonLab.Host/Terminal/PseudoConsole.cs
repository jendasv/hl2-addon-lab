using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AddonLab.Host.Terminal;

/// <summary>
/// A child process attached to a Windows pseudo console (ConPTY, Windows 10 1809+), ADR-17: the GUI's agent console.
/// Output is VT text (UTF-8) for xterm.js; input is what the user types (also VT). <see cref="Output"/> fires on a
/// background thread with decoded text chunks; <see cref="Exited"/> once with the exit code.
/// </summary>
public sealed class PseudoConsole : IDisposable
{
    private readonly IntPtr _console;
    private readonly SafeFileHandle _process;
    private readonly FileStream _input;
    private readonly FileStream _output;
    private readonly RegisteredWaitHandle _exitWait;
    private readonly ManualResetEvent _exitEvent;
    private int _disposed;
    private int _consoleClosed;
    private int _exitCode = int.MinValue;

    private PseudoConsole(IntPtr console, SafeFileHandle process, int pid, FileStream input, FileStream output)
    {
        (_console, _process, Pid, _input, _output) = (console, process, pid, input, output);
        _exitEvent = new ManualResetEvent(false) { SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), ownsHandle: false) };
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitEvent, (_, _) => OnExit(), null, Timeout.Infinite, executeOnlyOnce: true);
    }

    /// <summary>Text from the console (VT sequences included), in order; on a background thread.</summary>
    public event Action<string>? Output;

    /// <summary>The process ended (exit code); raised after the last <see cref="Output"/>, not after <see cref="Dispose"/>.</summary>
    public event Action<int>? Exited;

    public int Pid { get; }

    /// <summary>Starts <paramref name="start"/> (file name, argument list, working directory, environment) in a new pseudo console.</summary>
    public static PseudoConsole Start(ProcessStartInfo start, short cols, short rows)
    {
        ArgumentNullException.ThrowIfNull(start);
        if (!Native.CreatePipe(out var inRead, out var inWrite, IntPtr.Zero, 0) || !Native.CreatePipe(out var outRead, out var outWrite, IntPtr.Zero, 0))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreatePipe");
        }

        var hr = Native.CreatePseudoConsole(new Native.Coord(cols, rows), inRead, outWrite, 0, out var console);
        // the console holds its own references; our copies of its ends must be closed or reads never end
        inRead.Dispose();
        outWrite.Dispose();
        if (hr != 0)
        {
            inWrite.Dispose();
            outRead.Dispose();
            throw new Win32Exception(hr, "CreatePseudoConsole");
        }

        try
        {
            var (process, pid) = Spawn(start, console);
            var pc = new PseudoConsole(console, process, pid, new FileStream(inWrite, FileAccess.Write, 1), new FileStream(outRead, FileAccess.Read, 1));
            pc.StartReading();
            return pc;
        }
        catch
        {
            Native.ClosePseudoConsole(console);
            inWrite.Dispose();
            outRead.Dispose();
            throw;
        }
    }

    /// <summary>Windows command line from a file name and an argument list (CommandLineToArgvW rules).</summary>
    public static string CommandLine(string fileName, IEnumerable<string> args)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(args);
        return string.Join(' ', new[] { fileName }.Concat(args).Select(Quote));
    }

    private static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny([' ', '\t', '"']) < 0)
        {
            return a;
        }

        var sb = new StringBuilder("\"");
        var slashes = 0;
        foreach (var c in a)
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }

            sb.Append('\\', c == '"' ? (slashes * 2) + 1 : slashes);
            slashes = 0;
            sb.Append(c);
        }

        return sb.Append('\\', slashes * 2).Append('"').ToString();
    }

    public void Write(string text)
    {
        if (Volatile.Read(ref _disposed) != 0 || string.IsNullOrEmpty(text))
        {
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(text);
        try
        {
            _input.Write(bytes);
            _input.Flush();
        }
        catch (IOException)
        {
            // the process ended meanwhile
        }
    }

    public void Resize(short cols, short rows)
    {
        if (Volatile.Read(ref _disposed) == 0 && cols > 0 && rows > 0)
        {
            _ = Native.ResizePseudoConsole(_console, new Native.Coord(cols, rows));
        }
    }

    /// <summary>Closes the console (the agent ends with it) and releases everything.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _exitWait.Unregister(null);
        CloseConsole();
        _input.Dispose();
        _output.Dispose();
        _exitEvent.Dispose();
        _process.Dispose();
    }

    private static (SafeFileHandle Process, int Pid) Spawn(ProcessStartInfo start, IntPtr console)
    {
        var size = IntPtr.Zero;
        _ = Native.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
        var list = Marshal.AllocHGlobal(size);
        try
        {
            if (!Native.InitializeProcThreadAttributeList(list, 1, 0, ref size)
                || !Native.UpdateProcThreadAttribute(list, 0, Native.ProcThreadAttributePseudoConsole, console, IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "ProcThreadAttribute");
            }

            var si = new Native.StartupInfoEx { AttributeList = list };
            si.StartupInfo.Cb = Marshal.SizeOf<Native.StartupInfoEx>();
            // empty std handles: otherwise a child of a process with redirected std handles (tests, al.exe) writes
            // there instead of into the pseudo console
            si.StartupInfo.Flags = Native.StartfUseStdHandles;
            var env = new StringBuilder();
            foreach (var (k, v) in start.Environment.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase))
            {
                env.Append(k).Append('=').Append(v).Append('\0');
            }

            env.Append('\0');
            var cmd = (CommandLine(start.FileName, start.ArgumentList) + "\0").ToCharArray(); // writable buffer, as CreateProcessW requires
            var block = Marshal.StringToHGlobalUni(env.ToString());
            try
            {
                if (!Native.CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, false,
                        Native.ExtendedStartupInfoPresent | Native.CreateUnicodeEnvironment, block,
                        string.IsNullOrEmpty(start.WorkingDirectory) ? null : start.WorkingDirectory, ref si, out var pi))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcess " + start.FileName);
                }

                Native.CloseHandle(pi.Thread);
                return (new SafeFileHandle(pi.Process, ownsHandle: true), pi.ProcessId);
            }
            finally
            {
                Marshal.FreeHGlobal(block);
            }
        }
        finally
        {
            Native.DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
        }
    }

    private void StartReading()
    {
        var thread = new Thread(() =>
        {
            var decoder = Encoding.UTF8.GetDecoder(); // keeps a multi-byte character split between reads
            var bytes = new byte[8192];
            var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
            try
            {
                int n;
                while ((n = _output.Read(bytes, 0, bytes.Length)) > 0)
                {
                    var c = decoder.GetChars(bytes, 0, n, chars, 0);
                    if (c > 0)
                    {
                        Output?.Invoke(new string(chars, 0, c));
                    }
                }
            }
            catch (IOException)
            {
                // pipe closed
            }
            catch (ObjectDisposedException)
            {
            }

            // EOF comes only after the console is closed (OnExit) -> all output was delivered before the exit
            var code = Volatile.Read(ref _exitCode);
            if (code != int.MinValue && Volatile.Read(ref _disposed) == 0)
            {
                Exited?.Invoke(code);
            }
        })
        { IsBackground = true, Name = "pty-read" };
        thread.Start();
    }

    private void OnExit()
    {
        Volatile.Write(ref _exitCode, Native.GetExitCodeProcess(_process, out var c) ? c : -1);
        // the console keeps the output pipe open after the process ends: let the last output arrive, then close it
        // so the reader gets EOF and raises Exited
        _ = Task.Delay(250).ContinueWith(_ => CloseConsole(), TaskScheduler.Default);
    }

    private void CloseConsole()
    {
        if (Interlocked.Exchange(ref _consoleClosed, 1) == 0)
        {
            Native.ClosePseudoConsole(_console);
        }
    }

    private static class Native
    {
        public const int ExtendedStartupInfoPresent = 0x00080000;
        public const int CreateUnicodeEnvironment = 0x00000400;
        public const int StartfUseStdHandles = 0x00000100;
        public static readonly IntPtr ProcThreadAttributePseudoConsole = 0x00020016;

        [StructLayout(LayoutKind.Sequential)]
        public readonly struct Coord(short x, short y)
        {
            public readonly short X = x;
            public readonly short Y = y;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct StartupInfo
        {
            public int Cb;
            public IntPtr Reserved;
            public IntPtr Desktop;
            public IntPtr Title;
            public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
            public short ShowWindow, Reserved2;
            public IntPtr Reserved2Ptr, StdInput, StdOutput, StdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct StartupInfoEx
        {
            public StartupInfo StartupInfo;
            public IntPtr AttributeList;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ProcessInformation
        {
            public IntPtr Process;
            public IntPtr Thread;
            public int ProcessId;
            public int ThreadId;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr attributes, int size);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int CreatePseudoConsole(Coord size, SafeFileHandle input, SafeFileHandle output, uint flags, out IntPtr console);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int ResizePseudoConsole(IntPtr console, Coord size);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern void ClosePseudoConsole(IntPtr console);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr returnSize);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern void DeleteProcThreadAttributeList(IntPtr list);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern bool CreateProcessW(string? application, [In, Out] char[] commandLine, IntPtr processAttributes, IntPtr threadAttributes,
            bool inheritHandles, int creationFlags, IntPtr environment, string? currentDirectory, ref StartupInfoEx startupInfo, out ProcessInformation info);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern bool GetExitCodeProcess(SafeFileHandle process, out int exitCode);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern bool CloseHandle(IntPtr handle);
    }
}
