// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// The state of incremental builds (specs/Build.md#incremental-builds): the key of each step's last successful run, kept
// as canonical JSON in .ges-build/state.json beside the build file. A state this version cannot read counts as empty.
internal sealed class BuildState
{
    internal const string FolderName = ".ges-build";

    // The lock file beside the state that serializes the records of builds running at the same time.
    internal const string LockName = "state.lock";

    private const int Version = 1;

    private readonly string _folder;
    private readonly string _display;
    private readonly HashSet<string> _declared;
    private SortedDictionary<string, string> _keys = new(GesText.ScalarComparer);
    private bool _warned;

    private BuildState(string folder, string display, IEnumerable<string> steps)
    {
        _folder = folder;
        _display = display;
        _declared = new HashSet<string>(steps, StringComparer.Ordinal);
    }

    private static Lazy<string?> _tool = new(Identify);

    // The CLI as its keys name it: its version and the SHA-256 of its program files, computed once when a key first needs it,
    // so that a new version and a rebuilt CLI with the same version build every step again. Null, so that every step runs,
    // when the files cannot be read.
    internal static string? Tool => _tool.Value;

    // Replaces the CLI as its keys name it for tests; null stands for a CLI that cannot read its own files.
    internal static void UseTool(string? tool) => _tool = new Lazy<string?>(tool);

    // Restores the computed identity after UseTool.
    internal static void ResetTool() => _tool = new Lazy<string?>(Identify);

    // The version and a digest over the name and content hash of each GameEventScript assembly beside the tool, or of the
    // executable of a native (NativeAOT) tool that has none.
    private static string? Identify()
    {
        try
        {
            var files = Directory.GetFiles(AppContext.BaseDirectory, "GameEventScript.*.dll").ToList();
            if (files.Count == 0 && Environment.ProcessPath is { } executable) files.Add(executable);
            if (files.Count == 0) return null;
            files.Sort(GesText.ScalarComparer);
            var parts = new List<string>();
            foreach (var file in files)
            {
                using var stream = File.OpenRead(file);
                parts.AddRange([Path.GetFileName(file), Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant()]);
            }
            return "dotnet ges " + typeof(BuildState).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion + " " + Digest(parts);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A CLI that cannot read its own files builds every step.
            return null;
        }
    }

    // Reads the state of a build file's directory, which must be in canonical form; the entries of steps the file does not
    // declare are dropped.
    internal static BuildState Read(string directory, string current, IEnumerable<string> steps)
    {
        var folder = Path.Combine(directory, FolderName);
        var state = new BuildState(folder, BuildGlob.Relative(current, Path.Combine(folder, "state.json")), steps);
        if (Load(folder) is { } keys)
            foreach (var (name, key) in keys)
                if (state._declared.Contains(name)) state._keys[name] = key;
        return state;
    }

    // The keys of a state file in canonical form, or null when it is missing, cannot be read or is in another form.
    private static SortedDictionary<string, string>? Load(string folder)
    {
        var keys = new SortedDictionary<string, string>(GesText.ScalarComparer);
        try
        {
            var path = Path.Combine(folder, "state.json");
            if (!File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("steps", out var entries) || entries.ValueKind != JsonValueKind.Object) return null;
            foreach (var entry in entries.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.String || !IsDigest(entry.Value.GetString()!)) return null;
                keys[entry.Name] = entry.Value.GetString()!;
            }
            return bytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(Json(keys))) ? keys : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            // An unreadable state builds every step.
            return null;
        }
    }

    private static bool IsDigest(string text) => text.Length == 64 && text.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    // Whether a step's last successful run had this key.
    internal bool IsCurrent(string step, string? key) => key is not null && _keys.TryGetValue(step, out var recorded) && recorded == key;

    // Records a step's key, or forgets the step without one, and writes the state when it changed. Under the exclusive lock of
    // state.lock the state on disk is read again, the step's entry changed and the state replaced, so that builds of one build
    // file running at the same time keep each other's steps: the last writer wins per step.
    internal void Record(string step, string? key)
    {
        if (key is null ? !_keys.ContainsKey(step) : _keys.TryGetValue(step, out var recorded) && recorded == key) return;
        try
        {
            Directory.CreateDirectory(_folder);
            using var gate = Lock(Path.Combine(_folder, LockName));
            if (Load(_folder) is { } stored)
            {
                _keys = new SortedDictionary<string, string>(GesText.ScalarComparer);
                foreach (var (name, value) in stored)
                    if (_declared.Contains(name)) _keys[name] = value;
            }
            if (key is null) _keys.Remove(step);
            else _keys[step] = key;
            var ignore = Path.Combine(_folder, ".gitignore");
            if (!File.Exists(ignore)) ToolFileOutput.Write(ignore, "*\n"u8.ToArray());
            ToolFileOutput.Write(Path.Combine(_folder, "state.json"), Encoding.UTF8.GetBytes(Json(_keys)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (key is null) _keys.Remove(step);
            else _keys[step] = key;
            if (_warned) return;
            _warned = true;
            BuildCommand.Context.Write(Console.Error, $"warning cli.io: {_display} cannot be written; the steps it misses run again.");
        }
    }

    // Opens the lock file exclusively, which .NET maps to flock(LOCK_EX) on macOS and Linux, as the Swift CLI locks it, and to
    // a share lock on Windows. Another build holds it only while it merges and replaces the state, so the wait is bounded: after
    // 30 seconds the IOException reports the state as not written.
    private static FileStream Lock(string path)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (System.Diagnostics.Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(30))
            {
                Thread.Sleep(2);
            }
        }
    }

    // The canonical JSON: keys in scalar order, no spaces, a final line break.
    private static string Json(SortedDictionary<string, string> keys)
    {
        var json = new StringBuilder("{\"steps\":{");
        var first = true;
        foreach (var (name, key) in keys)
        {
            if (!first) json.Append(',');
            first = false;
            json.Append('"').Append(Escape(name)).Append("\":\"").Append(key).Append('"');
        }
        return json.Append("},\"version\":").Append(Version).Append("}\n").ToString();
    }

    private static string Escape(string text)
    {
        var escaped = new StringBuilder();
        foreach (var c in text)
        {
            if (c is '"' or '\\') escaped.Append('\\').Append(c);
            else if (c < ' ') escaped.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
            else escaped.Append(c);
        }
        return escaped.ToString();
    }

    // A step's key: SHA-256 over its parts, each written as its UTF-8 length, `:`, the text and a line break.
    internal static string Digest(List<string> parts)
    {
        var text = new StringBuilder();
        foreach (var part in parts) text.Append(Encoding.UTF8.GetByteCount(part)).Append(':').Append(part).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }

    // Adds a file to a key as its path (relative to the build file), its content hash and its permissions, a symbolic link as
    // its target, a missing file as missing, and a directory as every entry below it in scalar order but the state's folder,
    // never following links inside it. With follow, a symbolic link at the path itself counts as the file it points to, with
    // that file's content and permissions, and as missing when it points to nothing: an input the step reads through the link.
    internal static void AddFile(List<string> parts, string label, string relative, string path, bool follow = false)
    {
        var info = new FileInfo(path);
        if (info.LinkTarget is { } target)
        {
            if (!follow)
            {
                parts.AddRange([label, relative, "link", target]);
                return;
            }
            if (info.ResolveLinkTarget(returnFinalTarget: true) is not { Exists: true } resolved)
            {
                parts.AddRange([label, relative, "missing"]);
                return;
            }
            path = resolved.FullName;
            info = new FileInfo(path);
        }
        if (Directory.Exists(path))
        {
            var entries = Directory.EnumerateFileSystemEntries(path).Select(entry => Path.GetFileName(entry)).Where(entry => entry != FolderName).ToList();
            entries.Sort(GesText.ScalarComparer);
            foreach (var entry in entries) AddFile(parts, label, relative + "/" + entry, Path.Combine(path, entry));
            return;
        }
        if (!info.Exists)
        {
            parts.AddRange([label, relative, "missing"]);
            return;
        }
        using var stream = File.OpenRead(path);
        var mode = OperatingSystem.IsWindows() ? "-" : Convert.ToString((int)File.GetUnixFileMode(path), 8);
        parts.AddRange([label, relative, Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(), mode]);
    }
}
