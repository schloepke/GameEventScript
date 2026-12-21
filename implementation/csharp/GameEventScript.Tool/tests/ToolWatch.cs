// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GameEventScript.Tests.Native.Tool;

// A running `ges build --watch` or `ges launch --watch` of the CLI process: collects its output lines, waits until it printed a
// line and stops it with SIGINT. POSIX only.
internal sealed class ToolWatch : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private readonly Process _process;
    private readonly List<string> _output = [];
    private readonly List<string> _error = [];
    private readonly object _gate = new();

    internal ToolWatch(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = directory,
            CreateNoWindow = true
        };
        start.Environment.Remove("NO_COLOR");
        start.ArgumentList.Add(ToolProcess.AssemblyPath());
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        _process = new Process { StartInfo = start };
        _process.OutputDataReceived += (_, line) => Add(_output, line.Data);
        _process.ErrorDataReceived += (_, line) => Add(_error, line.Data);
        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    internal string Output => Text(_output);

    internal string Error => Text(_error);

    // How often stdout and stderr together printed the line.
    internal int Count(string line)
    {
        lock (_gate) return _output.Count(item => item == line) + _error.Count(item => item == line);
    }

    // Waits until stdout and stderr together printed the line count times.
    internal void WaitFor(string line, int count = 1)
    {
        var deadline = DateTime.UtcNow + Timeout;
        lock (_gate)
            while (_output.Count(item => item == line) + _error.Count(item => item == line) < count)
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero || _process.HasExited)
                    Assert.Fail($"The watch did not print '{line}' {count} times.\n--- stdout\n{Text(_output)}\n--- stderr\n{Text(_error)}");
                Monitor.Wait(_gate, remaining < TimeSpan.FromMilliseconds(100) ? remaining : TimeSpan.FromMilliseconds(100));
            }
    }

    // Sends SIGINT and waits for the exit code once the output has ended.
    internal int Interrupt()
    {
        Assert.AreEqual(0, kill(_process.Id, 2));
        if (!_process.WaitForExit(Timeout)) Assert.Fail("The watch did not end after SIGINT.");
        _process.WaitForExit();
        return _process.ExitCode;
    }

    // Whether a process runs, as a pid file of the project names it; a missing file names none.
    internal static bool Runs(string pidFile)
        => File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile).Trim(), out var pid) && kill(pid, 0) == 0;

    public void Dispose()
    {
        if (!_process.HasExited) _process.Kill(entireProcessTree: true);
        _process.Dispose();
    }

    private void Add(List<string> lines, string? line)
    {
        if (line is null) return;
        lock (_gate)
        {
            lines.Add(line);
            Monitor.PulseAll(_gate);
        }
    }

    private string Text(List<string> lines)
    {
        lock (_gate) return string.Concat(lines.Select(line => line + "\n"));
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int kill(int pid, int signal);
}
