// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace GameEventScript.Tool;

// Files as the protocol names them, by URI, and as the server compares them: by the path with every link resolved, without case on
// systems whose file systems ignore it.
internal sealed class LspPaths
{
    internal static readonly StringComparer Comparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly StringComparison Comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    // How many links a path may lead through, as on most systems.
    private const int MaxLinks = 40;

    private readonly Dictionary<string, string> _resolved = new(StringComparer.Ordinal);

    // Forgets the links, which may have changed.
    internal void Clear() => _resolved.Clear();

    // The absolute path of a file URI, or null for another scheme or a malformed one.
    internal static string? FromUri(string uri, bool windows)
    {
        if (!uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = uri[7..];
        var end = rest.IndexOfAny(['?', '#']);
        if (end >= 0) rest = rest[..end];
        var slash = rest.IndexOf('/');
        if (slash < 0) return null;
        var host = Uri.UnescapeDataString(rest[..slash]);
        var path = Uri.UnescapeDataString(rest[slash..]);
        if (path.Contains('\0')) return null;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) host = "";
        if (!windows) return host.Length == 0 ? path : null;
        if (host.Length > 0) return @"\\" + host + path.Replace('/', '\\');
        // `/c:/folder`, whose drive letter some clients write small.
        return path.Length >= 3 && char.IsAsciiLetter(path[1]) && path[2] == ':' ? char.ToUpperInvariant(path[1]) + ":" + (path.Length == 3 ? "\\" : path[3..].Replace('/', '\\')) : null;
    }

    internal static string? FromUri(string uri)
    {
        var path = FromUri(uri, OperatingSystem.IsWindows());
        return path is null ? null : Path.GetFullPath(path);
    }

    // The URI of an absolute path, in the spelling that editors use: a small drive letter and every reserved character encoded.
    internal static string ToUri(string path, bool windows)
    {
        var builder = new StringBuilder("file://");
        if (windows)
        {
            path = path.Replace('\\', '/');
            if (path.StartsWith("//", StringComparison.Ordinal)) path = path[2..];
            else path = "/" + char.ToLowerInvariant(path[0]) + path[1..];
        }
        var first = true;
        foreach (var segment in path.Split('/'))
        {
            if (!first) builder.Append('/');
            builder.Append(Uri.EscapeDataString(segment));
            first = false;
        }
        return builder.ToString();
    }

    internal static string ToUri(string path) => ToUri(path, OperatingSystem.IsWindows());

    // The path with every link on the way resolved as far as it exists, by which two paths are compared.
    internal string Id(string path)
    {
        if (_resolved.TryGetValue(path, out var known)) return known;
        return _resolved[path] = Resolve(path, MaxLinks);
    }

    private string Resolve(string path, int links)
    {
        var parent = Path.GetDirectoryName(path);
        if (parent is null) return path;
        if (!_resolved.TryGetValue(parent, out var folder)) _resolved[parent] = folder = Resolve(parent, links);
        var full = Path.Join(folder, Path.GetFileName(path));
        try
        {
            if (links > 0 && new FileInfo(full).LinkTarget is { } target) return Resolve(Path.GetFullPath(target, folder), links - 1);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // What cannot be asked counts as no link.
        }
        return full;
    }

    // Whether a path lies below a folder; both absolute.
    internal static bool IsBelow(string path, string folder)
        => path.StartsWith(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar, Comparison);
}
