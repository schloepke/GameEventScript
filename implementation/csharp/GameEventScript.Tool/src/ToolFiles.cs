// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace GameEventScript.Tool;

// Where the checks of the commands read files: on disk, relative to a directory (the current one without it). The language
// server puts the unsaved texts of its editor in front.
internal class ToolFiles(string? directory = null)
{
    internal static readonly ToolFiles Disk = new();

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    // The absolute path of a path as the checks write it.
    internal string Full(string path) => directory is null ? Path.GetFullPath(path) : Path.GetFullPath(path, directory);

    internal virtual bool Exists(string path) => File.Exists(Full(path));

    // The strict UTF-8 text of a file; throws as File.ReadAllBytes does, and DecoderFallbackException for other bytes.
    internal virtual string Read(string path) => StrictUtf8.GetString(File.ReadAllBytes(Full(path)));

    // The files that a pattern of a build file matches below the directory `root` (BuildGlob.Expand).
    internal virtual List<string> Expand(string root, string pattern) => BuildGlob.Expand(root, pattern);
}
