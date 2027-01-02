// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Tool;

internal static class ToolFileOutput
{
    internal static void Write(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".ges-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(bytes);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    // Replaces a file as a whole or not at all and keeps its permissions; of a symbolic link it replaces the file it points to.
    internal static void Replace(string path, byte[] bytes)
    {
        var target = new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path;
        var temporaryPath = Path.Combine(Path.GetDirectoryName(target)!, $".ges-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(bytes);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporaryPath, File.GetUnixFileMode(target));
            File.Move(temporaryPath, target, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
