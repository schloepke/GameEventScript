// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// The watch of `ges build --watch` and `ges launch --watch` (specs/Build.md#watching): polls the input files of the selected
// steps and the build file every 250 ms, comparing size, modification time and permissions and, when size or time differ,
// the content hash, and reports a change once 200 ms passed without another. An input named as a symbolic link is watched as
// the file it finally points to, as its key counts it. The entries are expanded again when a directory of a watched file
// changed and at least every 2 s, so that a poll mostly reads only file attributes. Polling behaves alike on every system
// and needs no file-system events.
internal sealed class BuildWatch
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);
    internal static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(200);
    internal static readonly TimeSpan Rescan = TimeSpan.FromSeconds(2);

    // What waiting yields besides a change: SIGINT or SIGTERM to the CLI, or the event of a launched process.
    internal const int InterruptEvent = -2;
    internal const int TerminateEvent = -15;

    // The key of the build file and build.local.gesd among the watched steps.
    private const int BuildFileKey = -1;

    // A settled change: the changed files relative to the build file in scalar order, the steps that read one of them, and
    // whether the build file or build.local.gesd changed.
    internal sealed record Change(SortedSet<string> Files, HashSet<int> Steps, bool BuildFile);

    private readonly record struct Entry(long Length, long Time, int Mode, string? Hash);

    // A missing file, or one that cannot be read.
    private static readonly Entry Missing = new(-1, 0, -1, null);

    private readonly string _directory;
    private readonly Func<Dictionary<int, SortedSet<string>>> _scan;
    private Dictionary<string, Entry> _files = new(StringComparer.Ordinal);
    private Dictionary<int, SortedSet<string>> _inputs = [];
    // The modification times of the directories that hold a watched file, up to the build file's, at the last expansion.
    private Dictionary<string, long> _directories = new(StringComparer.Ordinal);
    private DateTime _scanned;
    private bool _started;
    private Change? _pending;
    private DateTime _last;

    // Starts watching: the files as they are now are the baseline.
    private BuildWatch(string directory, Func<Dictionary<int, SortedSet<string>>> scan)
    {
        _directory = directory;
        _scan = scan;
        Poll();
    }

    // Watches the inputs of the selected steps and the build file with its build.local.gesd.
    internal static BuildWatch For(BuildCommand.Context context, BuildFile file, string buildFile, List<int> selection)
        => new(file.Directory, () =>
        {
            var inputs = context.WatchedInputs(selection);
            inputs[BuildFileKey] = new SortedSet<string>(GesText.ScalarComparer) { Path.GetFileName(buildFile), BuildLocal.FileName };
            return inputs;
        });

    // Waits until a change has settled, or until an event arrives first, which it returns with null; a change seen meanwhile
    // stays pending for the next wait.
    internal Change? Wait(BlockingCollection<int> events, out int @event)
    {
        while (true)
        {
            var timeout = _pending is null ? Interval : Settle - (DateTime.UtcNow - _last);
            if (events.TryTake(out @event, timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout)) return null;
            if (Poll() is { } change)
            {
                _pending = _pending is null ? change : new Change(
                    new SortedSet<string>(_pending.Files.Concat(change.Files), GesText.ScalarComparer),
                    [.. _pending.Steps, .. change.Steps],
                    _pending.BuildFile || change.BuildFile);
                _last = DateTime.UtcNow;
                continue;
            }
            if (_pending is not null && DateTime.UtcNow - _last >= Settle)
            {
                var settled = _pending;
                _pending = null;
                return settled;
            }
        }
    }

    // Compares the watched files with the last poll and makes them the baseline; the change, or null when there is none. The
    // entries are expanded again at the start, when a directory of a watched file changed and when the last expansion is
    // Rescan old; otherwise the files of the last one are compared.
    private Change? Poll()
    {
        var inputs = _inputs;
        if (!_started || DateTime.UtcNow - _scanned >= Rescan || DirectoriesChanged())
        {
            // The times are taken before the expansion, so that a file added meanwhile is found now or by the next poll.
            var directories = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var path in _inputs.Values.SelectMany(paths => paths)) AddDirectories(directories, path);
            _scanned = DateTime.UtcNow;
            inputs = _scan();
            foreach (var path in inputs.Values.SelectMany(paths => paths)) AddDirectories(directories, path);
            _directories = directories;
        }
        var files = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var changed = new SortedSet<string>(GesText.ScalarComparer);
        foreach (var path in inputs.Values.SelectMany(paths => paths))
        {
            if (files.ContainsKey(path)) continue;
            var known = _files.TryGetValue(path, out var old);
            var entry = Read(path, known ? old : null);
            files[path] = entry;
            if (!known || old.Hash != entry.Hash || old.Mode != entry.Mode) changed.Add(path);
        }
        // A file that leaves the entries changed, unless it was already missing at the last poll: a link whose target was removed
        // outside the watched directories is missing at once and leaves the entries with the next expansion.
        foreach (var (path, entry) in _files)
            if (!files.ContainsKey(path) && entry.Hash is not null) changed.Add(path);
        var previous = _inputs;
        var baseline = !_started;
        _started = true;
        _files = files;
        _inputs = inputs;
        if (baseline || changed.Count == 0) return null;
        var steps = new HashSet<int>();
        var buildFile = false;
        foreach (var (key, paths) in inputs.Concat(previous))
        {
            if (!paths.Overlaps(changed)) continue;
            if (key == BuildFileKey) buildFile = true;
            else steps.Add(key);
        }
        return new Change(changed, steps, buildFile);
    }

    // Adds the directories of a watched file, up to the build file's, with their modification times.
    private void AddDirectories(Dictionary<string, long> directories, string path)
    {
        var slash = path.LastIndexOf('/');
        while (true)
        {
            var directory = slash < 0 ? "." : path[..slash];
            if (directories.ContainsKey(directory)) return;
            directories[directory] = DirectoryTime(directory);
            if (slash < 0) return;
            slash = directory.LastIndexOf('/');
        }
    }

    // Whether a directory of a watched file changed since the last expansion: a file was added, removed or renamed in it.
    private bool DirectoriesChanged()
    {
        foreach (var (directory, time) in _directories)
            if (DirectoryTime(directory) != time) return true;
        return false;
    }

    // A directory's modification time, or -1 when it does not exist or cannot be read.
    private long DirectoryTime(string directory)
    {
        try
        {
            var info = new DirectoryInfo(directory == "." ? _directory : Path.Combine(_directory, directory));
            return info.Exists ? info.LastWriteTimeUtc.Ticks : -1;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return -1;
        }
    }

    // A file's size, modification time, permissions and content hash, the hash taken again only when size or time differ from
    // before; a missing file has no hash. A symbolic link counts as the file it finally points to, as BuildState.AddFile counts
    // an input with follow, and as missing when it points to nothing: wildcards never reach a link, so every watched link is
    // an input that the step reads through it.
    private Entry Read(string path, Entry? old)
    {
        try
        {
            var info = new FileInfo(Path.Combine(_directory, path));
            if (info.LinkTarget is not null)
            {
                if (info.ResolveLinkTarget(returnFinalTarget: true) is not FileInfo { Exists: true } resolved) return Missing;
                info = resolved;
            }
            if (!info.Exists) return Missing;
            var (length, time) = (info.Length, info.LastWriteTimeUtc.Ticks);
            var mode = OperatingSystem.IsWindows() ? 0 : (int)File.GetUnixFileMode(info.FullName);
            if (old is { } previous && previous.Length == length && previous.Time == time) return previous with { Mode = mode };
            using var stream = info.OpenRead();
            return new Entry(length, time, mode, Convert.ToHexString(SHA256.HashData(stream)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A file that cannot be read, and a cycle of links, count as missing until they can be read.
            return Missing;
        }
    }

    // The steps to build again: those a change concerns and those that depend on them, in build order.
    internal static List<int> Affected(BuildFile file, List<int> selection, HashSet<int> steps)
    {
        var affected = new HashSet<int>(steps);
        var grown = true;
        while (grown)
        {
            grown = false;
            foreach (var index in selection)
                if (!affected.Contains(index) && file.Steps[index].Dependencies.Exists(edge => affected.Contains(edge.Step))) grown = affected.Add(index) || grown;
        }
        return selection.FindAll(affected.Contains);
    }

    // `watch: <file> changed, rebuilding.` with the first changed file as the CLI shows it and the number of the others.
    internal static string Rebuilding(BuildCommand.Context context, SortedSet<string> files)
    {
        var first = context.Show(files.Min!);
        var others = files.Count - 1;
        return $"watch: {first}{(others > 0 ? " and " + BuildCommand.Context.Count(others, "more file") : "")} changed, rebuilding.";
    }

    internal static string Waiting => "watch: waiting for changes.";

    internal static string Reloading(string display) => $"watch: {display} changed, reloading.";

    internal static string Invalid(string display) => $"watch: {display} has errors; the previous version stays in use.";

    // `ges build --watch`: builds, then builds the steps that a change concerns until SIGINT, which ends with 130 at once.
    // A failed build keeps watching; a changed build file is read again, and while it has errors the previous one stays.
    internal static int Build(BuildCommand.Loaded loaded, string buildFile, Func<BuildCommand.Loaded?> reload)
    {
        var events = new BlockingCollection<int>();
        var current = loaded;
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal =>
        {
            signal.Cancel = true;
            Volatile.Read(ref current).Context.Cancel();
            events.Add(InterruptEvent);
        });
        current.Context.Watching = true;
        var watch = For(current.Context, current.File, buildFile, current.Selection);
        // The steps of a failed build, which build again with the next change.
        var retry = Run(current.Context, current.Selection, current.Title);
        while (!current.Context.Cancelled)
        {
            BuildCommand.Context.Write(Console.Out, Waiting);
            var change = watch.Wait(events, out _);
            if (change is null) break;
            if (change.BuildFile)
            {
                BuildCommand.Context.Write(Console.Out, Reloading(current.Display));
                var next = reload();
                if (next is null)
                {
                    BuildCommand.Context.Write(Console.Error, Invalid(current.Display));
                    continue;
                }
                next.Context.Watching = true;
                Volatile.Write(ref current, next);
                watch = For(next.Context, next.File, buildFile, next.Selection);
                retry = Run(next.Context, next.Selection, next.Title);
                continue;
            }
            BuildCommand.Context.Write(Console.Out, Rebuilding(current.Context, change.Files));
            retry = Run(current.Context, Affected(current.File, current.Selection, [.. change.Steps, .. retry]), current.Title);
        }
        return 130;
    }

    // Builds the steps; those of a failed build, which build again with the next change, or none.
    internal static HashSet<int> Run(BuildCommand.Context context, List<int> steps, string title)
        => steps.Count == 0 || context.Build(steps, title) == 0 ? [] : [.. steps];
}
