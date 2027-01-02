// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Editing;

namespace GameEventScript.Tool;

// A text open in the editor.
internal sealed class LspDocument(string uri, string? path, string language, string text, int? version)
{
    private GesTextLines? _lines;

    internal string Uri { get; } = uri;

    // Its absolute path, null for a text without a file.
    internal string? Path { get; } = path;

    internal string Language { get; } = language;

    internal string Text { get; private set; } = text;

    internal int? Version { get; private set; } = version;

    internal GesTextLines Lines => _lines ??= new GesTextLines(Text);

    internal void Change(string text, int? version)
    {
        Text = text;
        Version = version;
        _lines = null;
    }
}

// What a check read, so that its result counts as long as every text is the same object.
internal sealed class LspReads
{
    private readonly List<(string Path, object? Text)> _texts = [];

    internal void Add(string path, object? text) => _texts.Add((path, text));

    internal IEnumerable<string> Files => _texts.Select(read => read.Path);

    internal bool Contains(LspTexts texts, string id) => _texts.Exists(read => LspPaths.Comparer.Equals(texts.Paths.Id(read.Path), id));

    internal bool AreCurrent(LspTexts texts) => _texts.TrueForAll(read => ReferenceEquals(texts.Find(read.Path), read.Text));
}

// The texts of all files as the server sees them: those open in the editor before those on disk, which are kept by time and length.
internal sealed class LspTexts
{
    private readonly record struct Kept(DateTime Time, long Length, object? Text);

    private readonly Dictionary<string, Kept> _kept = new(LspPaths.Comparer);
    private readonly Dictionary<(string Root, string Pattern), List<string>> _matches = [];

    // The open documents by URI, and the one of each file that the editor changed last.
    private readonly Dictionary<string, LspDocument> _documents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LspDocument> _open = new(LspPaths.Comparer);

    internal LspPaths Paths { get; } = new();

    internal IReadOnlyCollection<LspDocument> Documents => _documents.Values;

    // Counts how often files may have come or gone.
    internal int Generation { get; private set; }

    // Notes what is read while it is set.
    internal LspReads? Reads { get; set; }

    internal LspDocument? Document(string uri) => _documents.GetValueOrDefault(uri);

    // The open document of a file.
    internal LspDocument? Opened(string id) => _open.GetValueOrDefault(id);

    internal void Open(LspDocument document)
    {
        _documents[document.Uri] = document;
        if (document.Path is not null) _open[Paths.Id(document.Path)] = document;
        FilesChanged();
    }

    internal void Change(LspDocument document, string text, int? version)
    {
        document.Change(text, version);
        if (document.Path is not null) _open[Paths.Id(document.Path)] = document;
    }

    internal void Close(LspDocument document)
    {
        _documents.Remove(document.Uri);
        FilesChanged();
    }

    // Files may have come, gone or become links: every list of files is made again.
    internal void FilesChanged()
    {
        Generation++;
        _matches.Clear();
        Paths.Clear();
        var order = _open.Values.ToList();
        _open.Clear();
        foreach (var document in _documents.Values.Where(document => document.Path is not null).OrderBy(document => order.IndexOf(document))) _open[Paths.Id(document.Path!)] = document;
    }

    // The text of a file as the same object while it does not change: a String, the exception that reading it throws, or null for a
    // file that does not exist.
    internal object? Find(string path)
    {
        var id = Paths.Id(path);
        if (_open.TryGetValue(id, out var document)) return document.Text;
        var info = new FileInfo(id);
        if (!info.Exists)
        {
            _kept.Remove(id);
            return null;
        }
        if (_kept.TryGetValue(id, out var kept) && kept.Time == info.LastWriteTimeUtc && kept.Length == info.Length && kept.Text is not IOException) return kept.Text;
        object text;
        try
        {
            text = ToolFiles.Disk.Read(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            text = exception;
        }
        // A text that only its time has changed of stays the same object, so that nothing is checked again.
        if (text is string read && kept.Text is string before && read == before) text = before;
        _kept[id] = new Kept(info.LastWriteTimeUtc, info.Length, text);
        return text;
    }

    internal List<string> Expand(string root, string pattern)
    {
        if (!_matches.TryGetValue((root, pattern), out var matches))
        {
            matches = BuildGlob.Expand(root, pattern);
            // A file of the editor that is not on disk yet.
            foreach (var document in _open.Values)
            {
                var relative = BuildGlob.Relative(root, document.Path!);
                if (!matches.Contains(relative) && !File.Exists(document.Path) && BuildGlob.Matches(pattern, relative)) matches.Add(relative);
            }
            _matches[(root, pattern)] = matches;
        }
        return [.. matches];
    }
}

// Reads the texts of the server relative to a build file's directory.
internal sealed class LspFiles(string directory, LspTexts texts) : ToolFiles(directory)
{
    internal override bool Exists(string path)
    {
        var full = Full(path);
        var text = texts.Find(full);
        texts.Reads?.Add(full, text);
        return text is not null;
    }

    internal override string Read(string path)
    {
        var full = Full(path);
        var found = texts.Find(full);
        texts.Reads?.Add(full, found);
        return found switch
        {
            string text when IsUnicode(text) => text,
            string => throw new DecoderFallbackException("Expected valid UTF-8."),
            DecoderFallbackException exception => throw new DecoderFallbackException(exception.Message),
            UnauthorizedAccessException exception => throw new UnauthorizedAccessException(exception.Message),
            IOException exception => throw new IOException(exception.Message),
            // Reading it throws what the commands report.
            _ => ToolFiles.Disk.Read(full)
        };
    }

    internal override List<string> Expand(string root, string pattern) => texts.Expand(root, pattern);

    // An editor can hold half of a character, which no file can.
    internal static bool IsUnicode(string text)
    {
        for (var index = text.AsSpan().IndexOfAnyInRange('\ud800', '\udfff'); index >= 0 && index < text.Length; index++)
        {
            if (!char.IsSurrogate(text[index])) continue;
            if (!char.IsHighSurrogate(text[index]) || index + 1 == text.Length || !char.IsLowSurrogate(text[index + 1])) return false;
            index++;
        }
        return true;
    }
}
