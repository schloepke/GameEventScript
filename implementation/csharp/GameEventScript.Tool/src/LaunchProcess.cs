// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// A running process of `ges launch` (specs/Build.md#launches): started without a shell, with standard input from the null
// device and each line of its output written with its name before it on the stream it was written to. On macOS and Linux it
// starts through posix_spawn in a process group of its own with the default dispositions of the signals the CLI handles, so
// that a signal to the group reaches everything it started and the terminal's Ctrl-C reaches only the CLI, which forwards
// it. On Windows it shares the console, which gives every process Ctrl-C, and stops with its process tree.
internal sealed class LaunchProcess
{
    internal const int Interrupt = 2;
    internal const int Terminate = 15;
    internal const int Kill = 9;

    // How often the group of an ended process is checked until it is empty.
    private static readonly TimeSpan GroupPoll = TimeSpan.FromMilliseconds(50);

    private readonly int _pid;
    private readonly Process? _process;
    private readonly Thread[] _pumps;
    private readonly ManualResetEventSlim _ended = new();
    private readonly object _gate = new();
    private bool _finished;

    private LaunchProcess(string name, int pid, Process? process, Thread[] pumps)
    {
        Name = name;
        _pid = pid;
        _process = process;
        _pumps = pumps;
    }

    internal string Name { get; }

    internal bool Ended => _ended.IsSet;

    // Whether the process has ended and its group was seen empty: its id may then belong to another process group, so it is
    // never signalled again.
    internal bool Finished
    {
        get
        {
            lock (_gate) return _finished;
        }
    }

    // The exit code, or 0 when a signal ended the process.
    internal int ExitCode { get; private set; }

    // The signal that ended the process, or 0 when it exited.
    internal int Signal { get; private set; }

    // Starts a program, whose path is resolved, with its arguments in a working directory with environment entries over the
    // inherited ones; ended runs on another thread once the process has ended. Throws Win32Exception when it does not start.
    internal static LaunchProcess Start(string name, string path, string program, IReadOnlyList<string> arguments, string directory,
        IReadOnlyList<(string Name, string Value)> environment, Action<LaunchProcess> ended)
    {
        var prefix = name + " | ";
        LaunchProcess launched;
        if (OperatingSystem.IsWindows())
        {
            var info = new ProcessStartInfo(path)
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in arguments) info.ArgumentList.Add(argument);
            foreach (var (variable, value) in environment) info.Environment[variable] = value;
            var process = new Process { StartInfo = info };
            process.Start();
            process.StandardInput.Close();
            launched = new LaunchProcess(name, process.Id, process,
            [
                Background(() => BuildCommand.Context.Pump(process.StandardOutput.BaseStream, Console.Out, prefix)),
                Background(() => BuildCommand.Context.Pump(process.StandardError.BaseStream, Console.Error, prefix))
            ]);
        }
        else
        {
            var output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            var error = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            int pid;
            try
            {
                pid = Spawn(path, [program, .. arguments], directory, environment, output.ClientSafePipeHandle, error.ClientSafePipeHandle);
            }
            catch
            {
                output.Dispose();
                error.Dispose();
                throw;
            }
            output.DisposeLocalCopyOfClientHandle();
            error.DisposeLocalCopyOfClientHandle();
            launched = new LaunchProcess(name, pid, null,
            [
                Background(() => Pump(output, Console.Out, prefix)),
                Background(() => Pump(error, Console.Error, prefix))
            ]);
        }
        foreach (var pump in launched._pumps) pump.Start();
        Background(() =>
        {
            launched.Wait();
            launched._ended.Set();
            launched.Probe();
            ended(launched);
            // Watches the group of an ended process until it is empty, from when on its id is no longer signalled.
            while (!launched.Probe()) Thread.Sleep(GroupPoll);
        }).Start();
        return launched;

        static void Pump(AnonymousPipeServerStream stream, TextWriter writer, string prefix)
        {
            using (stream) BuildCommand.Context.Pump(stream, writer, prefix);
        }
    }

    // A background thread, which never keeps the CLI from exiting.
    private static Thread Background(ThreadStart start) => new(start) { IsBackground = true };

    private void Wait()
    {
        if (_process is not null)
        {
            _process.WaitForExit();
            ExitCode = _process.ExitCode;
            return;
        }
        int result;
        int status;
        do result = Native.waitpid(_pid, out status, 0);
        while (result < 0 && Marshal.GetLastPInvokeError() == 4);
        if (result < 0) return;
        if ((status & 0x7f) == 0) ExitCode = (status >> 8) & 0xff;
        else Signal = status & 0x7f;
    }

    // Whether the process has finished: it has ended and, on macOS and Linux, no process of its group runs any more. Before it
    // has, a process of its group still runs or the process is not yet reaped, so no other process group can have its id.
    private bool Probe()
    {
        lock (_gate)
        {
            if (!_finished && Ended && (_process is not null || !GroupRuns(_pid))) _finished = true;
            return _finished;
        }
    }

    // Whether a process of the group still runs. On Linux ended processes that nobody has reaped do not count: in a container
    // whose first process reaps none they would keep the group forever.
    private static bool GroupRuns(int group)
    {
        if (Native.kill(-group, 0) != 0) return false;
        if (!OperatingSystem.IsLinux()) return true;
        var seen = false;
        try
        {
            foreach (var directory in Directory.EnumerateDirectories("/proc"))
            {
                if (!char.IsAsciiDigit(Path.GetFileName(directory)[0])) continue;
                string text;
                try
                {
                    text = File.ReadAllText(Path.Combine(directory, "stat"));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // The process is gone or hidden.
                    continue;
                }

                // After the name in parentheses: state, parent, group, and the number of threads as the 18th field. A process
                // whose first thread has ended while others run shows state Z too, but counts more than one thread.
                var fields = text[(text.LastIndexOf(')') + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 18) continue;
                seen = true;
                if (fields[2] == group.ToString(CultureInfo.InvariantCulture) && (fields[0] is not ("Z" or "X") || fields[17] is not ("0" or "1"))) return true;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }

        return !seen;
    }

    // Sends a signal to the process group, unless the process has finished. Windows has no signals: Kill stops the process
    // tree, the others do nothing, since Ctrl-C reaches every process of the console by itself.
    internal void Send(int signal)
    {
        if (_process is null)
        {
            lock (_gate)
                if (!_finished) Native.kill(-_pid, signal);
            return;
        }
        if (signal != Kill) return;
        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // The process has ended already.
        }
    }

    // Whether the process or, on macOS and Linux, a process of its group still runs; never once the process has finished.
    internal bool Running => _process is null ? !Probe() : !Ended;

    // Waits until the process's output has ended, at most until the deadline; whether it has.
    internal bool WaitForOutput(DateTime deadline)
    {
        foreach (var pump in _pumps)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining < TimeSpan.Zero || !pump.Join(remaining)) return false;
        }
        return true;
    }

    // posix_spawn with the file actions and attributes of the launch: /dev/null as standard input, the pipes as standard
    // output and error, the working directory, a process group of its own, default signal dispositions and no blocked signal.
    private static int Spawn(string path, IReadOnlyList<string> argv, string directory, IReadOnlyList<(string Name, string Value)> overrides,
        SafeHandle output, SafeHandle error)
    {
        // Large enough for posix_spawn_file_actions_t and posix_spawnattr_t of glibc (80 and 336 bytes), macOS keeps a pointer.
        const int StructureSize = 1024;
        // Large enough for sigset_t of glibc (128 bytes) and macOS (4 bytes).
        const int SignalSetSize = 256;
        var actions = Allocate(StructureSize);
        var attributes = Allocate(StructureSize);
        var defaults = Allocate(SignalSetSize);
        var empty = Allocate(SignalSetSize);
        var strings = new List<IntPtr>();
        var haveActions = false;
        var haveAttributes = false;
        try
        {
            Check(Native.posix_spawn_file_actions_init(actions));
            haveActions = true;
            var outputDescriptor = (int)output.DangerousGetHandle();
            var errorDescriptor = (int)error.DangerousGetHandle();
            Check(Native.posix_spawn_file_actions_addopen(actions, 0, Text("/dev/null"), 0, 0));
            Check(Native.posix_spawn_file_actions_adddup2(actions, outputDescriptor, 1));
            Check(Native.posix_spawn_file_actions_adddup2(actions, errorDescriptor, 2));
            Check(Native.posix_spawn_file_actions_addclose(actions, outputDescriptor));
            Check(Native.posix_spawn_file_actions_addclose(actions, errorDescriptor));
            Check(Native.posix_spawn_file_actions_addchdir_np(actions, Text(directory)));
            Check(Native.posix_spawnattr_init(attributes));
            haveAttributes = true;
            Native.sigemptyset(defaults);
            foreach (var signal in new[] { Interrupt, 3, 13, Terminate }) Native.sigaddset(defaults, signal);
            Native.sigemptyset(empty);
            Check(Native.posix_spawnattr_setpgroup(attributes, 0));
            Check(Native.posix_spawnattr_setsigdefault(attributes, defaults));
            Check(Native.posix_spawnattr_setsigmask(attributes, empty));
            // POSIX_SPAWN_SETPGROUP | POSIX_SPAWN_SETSIGDEF | POSIX_SPAWN_SETSIGMASK, equal on macOS and Linux.
            Check(Native.posix_spawnattr_setflags(attributes, 0x02 | 0x04 | 0x08));
            var arguments = argv.Select(Text).Append(IntPtr.Zero).ToArray();
            var variables = new SortedDictionary<string, string>(GesText.ScalarComparer);
            foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables()) variables[(string)entry.Key] = (string?)entry.Value ?? "";
            foreach (var (name, value) in overrides) variables[name] = value;
            var environment = variables.Select(entry => Text(entry.Key + "=" + entry.Value)).Append(IntPtr.Zero).ToArray();
            Check(Native.posix_spawn(out var pid, Text(path), actions, attributes, arguments, environment));
            return pid;
        }
        finally
        {
            if (haveActions) Native.posix_spawn_file_actions_destroy(actions);
            if (haveAttributes) Native.posix_spawnattr_destroy(attributes);
            foreach (var pointer in strings) Marshal.FreeCoTaskMem(pointer);
            foreach (var pointer in new[] { actions, attributes, defaults, empty }) Marshal.FreeHGlobal(pointer);
        }

        IntPtr Text(string value)
        {
            var pointer = Marshal.StringToCoTaskMemUTF8(value);
            strings.Add(pointer);
            return pointer;
        }

        static IntPtr Allocate(int size)
        {
            var pointer = Marshal.AllocHGlobal(size);
            Marshal.Copy(new byte[size], 0, pointer, size);
            return pointer;
        }

        static void Check(int result)
        {
            if (result != 0) throw new Win32Exception(result);
        }
    }

    // The C library functions of the launch; none is variadic, so their calls pass every argument as declared on arm64 too.
    private static class Native
    {
        private const string Library = "libc";

        [DllImport(Library)]
        internal static extern int posix_spawn_file_actions_init(IntPtr actions);

        [DllImport(Library)]
        internal static extern int posix_spawn_file_actions_destroy(IntPtr actions);

        [DllImport(Library)]
        internal static extern int posix_spawn_file_actions_addopen(IntPtr actions, int descriptor, IntPtr path, int flags, int mode);

        [DllImport(Library)]
        internal static extern int posix_spawn_file_actions_adddup2(IntPtr actions, int descriptor, int target);

        [DllImport(Library)]
        internal static extern int posix_spawn_file_actions_addclose(IntPtr actions, int descriptor);

        [DllImport(Library)]
        internal static extern int posix_spawn_file_actions_addchdir_np(IntPtr actions, IntPtr path);

        [DllImport(Library)]
        internal static extern int posix_spawnattr_init(IntPtr attributes);

        [DllImport(Library)]
        internal static extern int posix_spawnattr_destroy(IntPtr attributes);

        [DllImport(Library)]
        internal static extern int posix_spawnattr_setpgroup(IntPtr attributes, int group);

        [DllImport(Library)]
        internal static extern int posix_spawnattr_setsigdefault(IntPtr attributes, IntPtr signals);

        [DllImport(Library)]
        internal static extern int posix_spawnattr_setsigmask(IntPtr attributes, IntPtr signals);

        [DllImport(Library)]
        internal static extern int posix_spawnattr_setflags(IntPtr attributes, short flags);

        [DllImport(Library)]
        internal static extern int sigemptyset(IntPtr signals);

        [DllImport(Library)]
        internal static extern int sigaddset(IntPtr signals, int signal);

        [DllImport(Library)]
        internal static extern int posix_spawn(out int pid, IntPtr path, IntPtr actions, IntPtr attributes, IntPtr[] arguments, IntPtr[] environment);

        [DllImport(Library, SetLastError = true)]
        internal static extern int waitpid(int pid, out int status, int options);

        [DllImport(Library, SetLastError = true)]
        internal static extern int kill(int pid, int signal);
    }
}
