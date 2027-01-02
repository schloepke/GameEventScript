// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// The paths and file patterns of a build file (specs/Build.md#paths-and-file-lists): `/`-separated paths relative to the
// build file's directory, normalized lexically, and patterns whose segments may hold `*` and `?`, and whose whole segment
// `**` matches any number of directories. Matching compares names ordinally and case-sensitively; the walk never follows
// symbolic links and returns the matches in scalar order of their paths.
internal static class BuildGlob
{
    // A file a pattern matched: its path relative to the build file's directory and the pattern's literal directory, below
    // which compile keeps its path.
    internal readonly record struct Match(string Path, string Base);

    // The segments of a path without empty and `.` segments; `..` removes a preceding segment and stays at the start. An
    // absolute path, which a variable such as {root} gives, starts with the empty segment of its root `/`, which `..` keeps.
    internal static List<string> Segments(string path)
    {
        var segments = new List<string>();
        if (path.StartsWith('/')) segments.Add("");
        foreach (var segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment == ".") continue;
            if (segment == ".." && segments.Count > 0 && segments[^1] is not (".." or "")) segments.RemoveAt(segments.Count - 1);
            else if (segment != ".." || segments is not [""]) segments.Add(segment);
        }
        return segments;
    }

    // A path in its normal form: its segments joined by `/`, `.` for none and `/` for the root.
    internal static string Normalize(string path)
    {
        var segments = Segments(path);
        return segments switch
        {
            [] => ".",
            [""] => "/",
            _ => string.Join('/', segments)
        };
    }

    internal static bool HasWildcard(string text) => text.IndexOfAny(['*', '?']) >= 0;

    // The directory of a pattern before its first segment with a wildcard, in normal form.
    internal static string LiteralBase(string pattern)
    {
        var segments = Segments(pattern);
        var count = segments.FindIndex(HasWildcard);
        if (count < 0) count = segments.Count - 1;
        return count <= 0 ? "." : count == 1 && segments[0].Length == 0 ? "/" : string.Join('/', segments.GetRange(0, count));
    }

    // Whether a normalized path matches a pattern.
    internal static bool Matches(string pattern, string path) => MatchSegments(Segments(pattern), 0, Segments(path), 0, prefix: false);

    // The same for the segments of both.
    internal static bool Matches(List<string> pattern, List<string> path) => MatchSegments(pattern, 0, path, 0, prefix: false);

    // Whether some path below the folder, a normalized path, can match the pattern.
    internal static bool MatchesBelow(string pattern, string folder) => MatchSegments(Segments(pattern), 0, Segments(folder), 0, prefix: true);

    // Whether a path lies inside a folder or is the folder itself; both normalized.
    internal static bool IsWithin(string path, string folder) => folder == "." || path == folder || path.StartsWith(folder + "/", StringComparison.Ordinal);

    // Matches pattern segments against path segments; with prefix, the path is a folder that must be consumed while the pattern
    // still has a segment for the names inside it.
    private static bool MatchSegments(List<string> pattern, int patternIndex, List<string> path, int pathIndex, bool prefix)
    {
        while (true)
        {
            if (patternIndex == pattern.Count) return !prefix && pathIndex == path.Count;
            if (pattern[patternIndex] == "**")
            {
                for (var skip = pathIndex; skip <= path.Count; skip++)
                    if (MatchSegments(pattern, patternIndex + 1, path, skip, prefix)) return true;
                return prefix;
            }
            if (pathIndex == path.Count) return prefix;
            if (!MatchName(pattern[patternIndex], 0, path[pathIndex], 0)) return false;
            patternIndex++;
            pathIndex++;
        }
    }

    // Matches one name against one pattern segment of `*` (any run of characters) and `?` (one character), by UTF-16 units
    // outside surrogate pairs, which `?` takes whole.
    private static bool MatchName(string pattern, int patternIndex, string name, int nameIndex)
    {
        while (patternIndex < pattern.Length)
        {
            var c = pattern[patternIndex];
            if (c == '*')
            {
                for (var skip = nameIndex; skip <= name.Length; skip++)
                    if (MatchName(pattern, patternIndex + 1, name, skip)) return true;
                return false;
            }
            if (nameIndex == name.Length) return false;
            if (c == '?')
            {
                nameIndex += char.IsHighSurrogate(name[nameIndex]) && nameIndex + 1 < name.Length && char.IsLowSurrogate(name[nameIndex + 1]) ? 2 : 1;
                patternIndex++;
                continue;
            }
            if (c != name[nameIndex]) return false;
            patternIndex++;
            nameIndex++;
        }
        return nameIndex == name.Length;
    }

    // The files a pattern matches below the root, as normalized paths in scalar order; a pattern without wildcards names
    // one file, which must exist (a symbolic link must point to one). Directories and symbolic links that a wildcard would
    // reach are skipped.
    internal static List<string> Expand(string root, string pattern)
    {
        var segments = Segments(pattern);
        var found = new List<string>();
        if (segments.Count == 0) return found;
        var first = segments.FindIndex(HasWildcard);
        if (first < 0)
        {
            if (IsFile(Join(root, string.Join('/', segments)))) found.Add(string.Join('/', segments));
            return found;
        }
        var prefix = first == 1 && segments[0].Length == 0 ? "/" : string.Join('/', segments.GetRange(0, first));
        var rest = segments.GetRange(first, segments.Count - first);
        var directory = prefix.Length == 0 ? root : Join(root, prefix);
        if (!Directory.Exists(directory) || IsLink(directory)) return found;
        Walk(directory, prefix, rest, new List<string>(), found, rest.Contains("**") ? int.MaxValue : rest.Count);
        found.Sort(GesText.ScalarComparer);
        return found;
    }

    private static void Walk(string directory, string prefix, List<string> pattern, List<string> relative, List<string> found, int depth)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            var name = Path.GetFileName(entry);
            if (IsLink(entry)) continue;
            relative.Add(name);
            if (Directory.Exists(entry))
            {
                if (relative.Count < depth && MatchSegments(pattern, 0, relative, 0, prefix: true)) Walk(entry, prefix, pattern, relative, found, depth);
            }
            else if (MatchSegments(pattern, 0, relative, 0, prefix: false))
            {
                var path = string.Join('/', relative);
                found.Add(prefix.Length == 0 ? path : prefix.EndsWith('/') ? prefix + path : prefix + "/" + path);
            }
            relative.RemoveAt(relative.Count - 1);
        }
    }

    internal static bool IsLink(string path) => new FileInfo(path).LinkTarget is not null;

    // Whether a path names a file, following a symbolic link: File.Exists also holds for a link that points to nothing.
    internal static bool IsFile(string path)
    {
        var info = new FileInfo(path);
        if (info.LinkTarget is null) return info.Exists;
        try
        {
            return info.ResolveLinkTarget(returnFinalTarget: true) is FileInfo { Exists: true };
        }
        catch (IOException)
        {
            // A cycle of links names no file.
            return false;
        }
    }

    // An absolute path joined from a root and a normalized relative path.
    internal static string Join(string root, string relative) => relative == "." ? root : Path.GetFullPath(Path.Combine(root, relative));

    // The path of an absolute target relative to an absolute directory, with `/` separators: `.` for the directory itself,
    // the absolute target when the two share no root.
    internal static string Relative(string directory, string target)
    {
        var from = AbsoluteSegments(directory);
        var to = AbsoluteSegments(target);
        if (from.Count == 0 || to.Count == 0 || from[0] != to[0]) return target.Replace('\\', '/');
        var common = 0;
        while (common < from.Count && common < to.Count && from[common] == to[common]) common++;
        var parts = new List<string>();
        for (var index = common; index < from.Count; index++) parts.Add("..");
        parts.AddRange(to.GetRange(common, to.Count - common));
        return parts.Count == 0 ? "." : string.Join('/', parts);
    }

    // The segments of an absolute path, its root first: "" for `/`, the drive such as `C:` on Windows.
    private static List<string> AbsoluteSegments(string path)
    {
        var normalized = Path.GetFullPath(path).Replace('\\', '/');
        var segments = new List<string>();
        var parts = normalized.Split('/');
        segments.Add(parts[0]);
        for (var index = 1; index < parts.Length; index++)
            if (parts[index].Length > 0) segments.Add(parts[index]);
        return segments;
    }
}
