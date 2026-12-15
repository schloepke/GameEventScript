// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GameEventScript.Tool;

// The state of incremental builds (specs/Build.md#incremental-builds): the key of each step's last successful run, kept
// as canonical JSON in .ges-build/state.json beside the build file. A state this version cannot read counts as empty.
internal sealed class BuildState
{
    internal const string FolderName = ".ges-build";

    private const int Version = 1;

    private readonly string _folder;
    private readonly string _display;
    private readonly SortedDictionary<string, string> _keys = new(StringComparer.Ordinal);
    private bool _warned;

    private BuildState(string folder, string display)
    {
        _folder = folder;
        _display = display;
    }

    // The CLI as its keys name it: a new version builds every step again.
    internal static string Tool { get; } = "dotnet ges " + typeof(BuildState).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    // Reads the state of a build file's directory, which must be in canonical form; the entries of steps the file does not
    // declare are dropped.
    internal static BuildState Read(string directory, string current, IEnumerable<string> steps)
    {
        var folder = Path.Combine(directory, FolderName);
        var state = new BuildState(folder, BuildGlob.Relative(current, Path.Combine(folder, "state.json")));
        var declared = new HashSet<string>(steps, StringComparer.Ordinal);
        try
        {
            var path = Path.Combine(folder, "state.json");
            if (!File.Exists(path)) return state;
            var bytes = File.ReadAllBytes(path);
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("steps", out var entries) || entries.ValueKind != JsonValueKind.Object) return state;
            foreach (var entry in entries.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.String || !IsDigest(entry.Value.GetString()!)) return state;
                state._keys[entry.Name] = entry.Value.GetString()!;
            }
            if (!bytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(state.Json())))
            {
                state._keys.Clear();
                return state;
            }
            foreach (var name in state._keys.Keys.Where(name => !declared.Contains(name)).ToList()) state._keys.Remove(name);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            // An unreadable state builds every step.
        }
        return state;
    }

    private static bool IsDigest(string text) => text.Length == 64 && text.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    // Whether a step's last successful run had this key.
    internal bool IsCurrent(string step, string? key) => key is not null && _keys.TryGetValue(step, out var recorded) && recorded == key;

    // Records a step's key, or forgets the step without one, and writes the state when it changed.
    internal void Record(string step, string? key)
    {
        if (key is null ? !_keys.Remove(step) : _keys.TryGetValue(step, out var recorded) && recorded == key) return;
        if (key is not null) _keys[step] = key;
        try
        {
            Directory.CreateDirectory(_folder);
            var ignore = Path.Combine(_folder, ".gitignore");
            if (!File.Exists(ignore)) ToolFileOutput.Write(ignore, "*\n"u8.ToArray());
            ToolFileOutput.Write(Path.Combine(_folder, "state.json"), Encoding.UTF8.GetBytes(Json()));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (_warned) return;
            _warned = true;
            BuildCommand.Context.Write(Console.Error, $"warning cli.io: {_display} cannot be written; the steps it misses run again.");
        }
    }

    // The canonical JSON: keys in ordinal order, no spaces, a final line break.
    private string Json()
    {
        var json = new StringBuilder("{\"steps\":{");
        var first = true;
        foreach (var (name, key) in _keys)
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
    // its target, a missing file as missing, and a directory as every entry below it in ordinal order but the state's folder,
    // never following links.
    internal static void AddFile(List<string> parts, string label, string relative, string path)
    {
        var info = new FileInfo(path);
        if (info.LinkTarget is { } target)
        {
            parts.AddRange([label, relative, "link", target]);
            return;
        }
        if (Directory.Exists(path))
        {
            var entries = Directory.EnumerateFileSystemEntries(path).Select(entry => Path.GetFileName(entry)).Where(entry => entry != FolderName).ToList();
            entries.Sort(StringComparer.Ordinal);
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
