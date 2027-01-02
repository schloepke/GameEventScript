// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using GameEventScript.Editing;

namespace GameEventScript.Tool;

// The language server (specs/LanguageServer.md): one thread reads messages, the one that calls Run does everything else in their
// order. It reads files, writes none and starts nothing.
internal sealed partial class LspServer
{
    // How long the server waits for further changes before it checks: a document of a large store takes longer to check.
    private int _scriptDelay = 100;
    private int _documentDelay = 250;

    private const int ParseError = -32700;
    private const int InvalidRequest = -32600;
    private const int MethodNotFound = -32601;
    private const int InvalidParams = -32602;
    private const int InternalError = -32603;
    private const int NotInitialized = -32002;
    private const int RequestCancelled = -32800;

    // What the other threads hand over: a message, build files found in the workspace, or the end of the input.
    private abstract record Event
    {
        internal sealed record Message(byte[] Bytes) : Event;

        internal sealed record Found(int Search, List<string> BuildFiles) : Event;

        internal sealed record End(string? Error) : Event;
    }

    private readonly BlockingCollection<Event> _events = [];
    private readonly ConcurrentDictionary<string, bool> _cancelled = new(StringComparer.Ordinal);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<string, string> _published = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _states = new(StringComparer.Ordinal);

    // The `ges/settled` requests that wait until nothing is left to check.
    private readonly List<string> _settling = [];

    private readonly LspTexts _texts;
    private readonly LspWorkspace _workspace;
    private bool _isInitialized;
    private bool _isShutDown;
    private bool _hasRelatedInformation;
    private bool _canRegisterWatches;
    private bool _knowsStatus;
    private int? _exitCode;
    private volatile int _search;

    // When to check next, or null while nothing has changed.
    private long? _due;

    private readonly LspConnection _connection;
    private readonly string _version;

    internal LspServer(Stream input, Stream output, string version)
    {
        _connection = new LspConnection(input, output);
        _version = version;
        _texts = new LspTexts();
        _workspace = new LspWorkspace(_texts);
    }

    // Serves until the client ends it and returns the exit code: 0 after `shutdown`, otherwise 1.
    internal int Run()
    {
        new Thread(Read) { IsBackground = true, Name = "ges lsp input" }.Start();
        while (_exitCode is null)
        {
            var wait = _due is not { } due ? Timeout.Infinite : (int)Math.Max(0, due - _clock.ElapsedMilliseconds);
            if (_events.TryTake(out var next, wait)) Handle(next);
            else Check();
        }
        return _exitCode.Value;
    }

    private void Read()
    {
        string? error = null;
        try
        {
            while (_connection.Read() is { } message)
            {
                NoteCancellation(message);
                _events.Add(new Event.Message(message));
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ObjectDisposedException)
        {
            error = exception.Message;
        }
        _events.Add(new Event.End(error));
    }

    // A cancelled request that still waits behind others is answered without doing it.
    private void NoteCancellation(byte[] message)
    {
        if (message.AsSpan().IndexOf("$/cancelRequest"u8) < 0) return;
        try
        {
            using var json = JsonDocument.Parse(message);
            if (Method(json.RootElement) == "$/cancelRequest" && Member(Member(json.RootElement, "params"), "id") is { } id) _cancelled[id.GetRawText()] = true;
        }
        catch (JsonException)
        {
            // The worker answers it.
        }
    }

    private void Handle(Event next)
    {
        switch (next)
        {
            case Event.End { Error: var error }:
                if (error is not null) Console.Error.WriteLine($"error lsp.input: {error}");
                _exitCode ??= _isShutDown && error is null ? 0 : 1;
                break;
            case Event.Found found:
                if (found.Search != _search) break;
                foreach (var file in found.BuildFiles) _workspace.Known.Add(file);
                _workspace.IsSearching = false;
                CheckIn(0);
                break;
            case Event.Message { Bytes: var bytes }:
                Handle(bytes);
                break;
        }
    }

    private void Handle(byte[] bytes)
    {
        string? id = null;
        try
        {
            using var json = JsonDocument.Parse(bytes);
            var message = json.RootElement;
            if (message.ValueKind != JsonValueKind.Object)
            {
                Fail("null", InvalidRequest, "A message is an object.");
                return;
            }
            id = Member(message, "id")?.GetRawText();
            if (Method(message) is not { } method)
            {
                // Without a method it answers a request of the server, none of whose answers it needs.
                if (id is null || Member(message, "result") is null && Member(message, "error") is null) Fail(id ?? "null", InvalidRequest, "The message has no method.");
                return;
            }
            var parameters = Member(message, "params");
            if (id is null) Notify(method, parameters);
            else if (_cancelled.TryRemove(id, out _)) Fail(id, RequestCancelled, "The request was cancelled.");
            else Request(id, method, parameters);
        }
        catch (JsonException exception)
        {
            Fail("null", ParseError, exception.Message);
        }
        catch (LspParameterException exception)
        {
            if (id is not null) Fail(id, InvalidParams, exception.Message);
            else Console.Error.WriteLine($"error lsp.parameters: {exception.Message}");
        }
        catch (Exception exception) when (exception is not IOException)
        {
            Recover(exception);
            if (id is not null) Fail(id, InternalError, "The server failed; its standard error has the details.");
        }
    }

    private void Request(string id, string method, JsonElement? parameters)
    {
        if (method == "initialize")
        {
            if (_isInitialized)
            {
                Fail(id, InvalidRequest, "The server is initialized already.");
                return;
            }
            Initialize(parameters);
            Answer(id, WriteCapabilities);
            return;
        }
        if (!_isInitialized) Fail(id, NotInitialized, "The first request is initialize.");
        else if (_isShutDown) Fail(id, InvalidRequest, "The server is shut down.");
        else if (method == "shutdown")
        {
            _isShutDown = true;
            _due = null;
            foreach (var waiting in _settling) Fail(waiting, RequestCancelled, "The server is shut down.");
            _settling.Clear();
            Answer(id, static writer => writer.WriteNull("result"u8));
        }
        else if (method == "ges/settled")
        {
            _settling.Add(id);
            Settle();
        }
        else if (!Help(id, method, parameters) && !Edit(id, method, parameters)) Fail(id, MethodNotFound, $"The server does not know the method '{method}'.");
    }

    private void Notify(string method, JsonElement? parameters)
    {
        if (method == "exit")
        {
            _exitCode = _isShutDown ? 0 : 1;
            return;
        }
        if (!_isInitialized || _isShutDown) return;
        switch (method)
        {
            case "initialized":
                if (_canRegisterWatches) RegisterWatches();
                Search();
                break;
            case "$/cancelRequest":
                if (Member(parameters, "id")?.GetRawText() is not { } cancelled) break;
                _cancelled.TryRemove(cancelled, out _);
                if (_settling.Remove(cancelled)) Fail(cancelled, RequestCancelled, "The request was cancelled.");
                break;
            case "textDocument/didOpen":
            {
                var item = Required(parameters, "textDocument");
                var uri = RequiredText(item, "uri");
                var path = LspPaths.FromUri(uri);
                if (Language(path ?? uri, Member(item, "languageId") is { ValueKind: JsonValueKind.String } language ? LspConnection.Text(language) : "") is not { } known) break;
                _texts.Open(new LspDocument(uri, path, known, RequiredText(item, "text"), Version(item)));
                CheckIn(0);
                break;
            }
            case "textDocument/didChange":
            {
                var item = Required(parameters, "textDocument");
                if (_texts.Document(RequiredText(item, "uri")) is not { } document) break;
                var text = document.Text;
                var lines = document.Lines;
                foreach (var change in Required(parameters, "contentChanges").EnumerateArray())
                {
                    var inserted = RequiredText(change, "text");
                    if (Member(change, "range") is not { } range) text = inserted;
                    else
                    {
                        lines = ReferenceEquals(lines.Text, text) ? lines : new GesTextLines(text);
                        var (start, end) = (Offset(lines, Required(range, "start")), Offset(lines, Required(range, "end")));
                        if (end < start) throw new LspParameterException("A range ends before it starts.");
                        text = string.Concat(text.AsSpan(0, start), inserted, text.AsSpan(end));
                    }
                }
                _texts.Change(document, text, Version(item));
                // The editor has moved the marks with the text, so they are sent again even if their places are the same.
                if (_published.ContainsKey(document.Uri)) _published[document.Uri] = "changed";
                CheckIn(document.Language == "gesd" ? _documentDelay : _scriptDelay);
                break;
            }
            case "textDocument/didClose":
                if (_texts.Document(RequiredText(Required(parameters, "textDocument"), "uri")) is { } closed) _texts.Close(closed);
                CheckIn(0);
                break;
            case "textDocument/didSave":
                _texts.FilesChanged();
                CheckIn(0);
                break;
            case "workspace/didChangeWatchedFiles":
                foreach (var change in Required(parameters, "changes").EnumerateArray())
                {
                    if (LspPaths.FromUri(RequiredText(change, "uri")) is not { } path || !LspPaths.Comparer.Equals(Path.GetFileName(path), "build.gesd")) continue;
                    if (Required(change, "type").TryGetInt32(out var type) && type == 3) _workspace.Known.Remove(path);
                    else _workspace.Known.Add(path);
                }
                _texts.FilesChanged();
                CheckIn(_scriptDelay);
                break;
            case "workspace/didChangeWorkspaceFolders":
            {
                var change = Required(parameters, "event");
                foreach (var folder in Folders(Member(change, "removed"))) _workspace.Folders.RemoveAll(known => LspPaths.Comparer.Equals(known, folder));
                AddFolders(Folders(Member(change, "added")));
                _workspace.Known.Clear();
                Search();
                break;
            }
        }
    }

    private void Initialize(JsonElement? parameters)
    {
        _isInitialized = true;
        var capabilities = Member(parameters, "capabilities");
        _hasRelatedInformation = IsTrue(Member(Member(Member(capabilities, "textDocument"), "publishDiagnostics"), "relatedInformation"));
        _canRegisterWatches = IsTrue(Member(Member(Member(capabilities, "workspace"), "didChangeWatchedFiles"), "dynamicRegistration"));
        _knowsStatus = IsTrue(Member(Member(capabilities, "experimental"), "gesStatus"));
        InitializeHelp(capabilities);
        if (Member(Member(parameters, "initializationOptions"), "delay") is { ValueKind: JsonValueKind.Number } delay && delay.TryGetInt32(out var milliseconds)) _scriptDelay = _documentDelay = Math.Clamp(milliseconds, 0, 10_000);
        var folders = Folders(Member(parameters, "workspaceFolders"));
        if (folders.Count == 0 && Member(parameters, "rootUri") is { ValueKind: JsonValueKind.String } root && LspPaths.FromUri(LspConnection.Text(root)) is { } path) folders.Add(path);
        AddFolders(folders);
        _workspace.IsSearching = true;
        if (Member(parameters, "processId") is { ValueKind: JsonValueKind.Number } parent && parent.TryGetInt32(out var id)) LspParent.Watch(id);
    }

    private void WriteCapabilities(Utf8JsonWriter writer)
    {
        writer.WriteStartObject("result"u8);
        writer.WriteStartObject("capabilities"u8);
        writer.WriteString("positionEncoding"u8, "utf-16"u8);
        writer.WriteStartObject("textDocumentSync"u8);
        writer.WriteBoolean("openClose"u8, true);
        writer.WriteNumber("change"u8, 2);
        writer.WriteBoolean("save"u8, true);
        writer.WriteEndObject();
        writer.WriteStartObject("completionProvider"u8);
        writer.WriteStartArray("triggerCharacters"u8);
        foreach (var sign in ".:@#$") writer.WriteStringValue(sign.ToString());
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteBoolean("hoverProvider"u8, true);
        writer.WriteBoolean("definitionProvider"u8, true);
        writer.WriteBoolean("referencesProvider"u8, true);
        writer.WriteBoolean("documentFormattingProvider"u8, true);
        writer.WriteBoolean("documentRangeFormattingProvider"u8, true);
        writer.WriteStartObject("codeActionProvider"u8);
        writer.WriteStartArray("codeActionKinds"u8);
        writer.WriteStringValue("quickfix"u8);
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteStartObject("workspace"u8);
        writer.WriteStartObject("workspaceFolders"u8);
        writer.WriteBoolean("supported"u8, true);
        writer.WriteBoolean("changeNotifications"u8, true);
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteStartObject("experimental"u8);
        writer.WriteStartArray("gesFeatures"u8);
        writer.WriteStringValue("findings"u8);
        writer.WriteStringValue("status"u8);
        writer.WriteStringValue("completion"u8);
        writer.WriteStringValue("hover"u8);
        writer.WriteStringValue("definition"u8);
        writer.WriteStringValue("references"u8);
        writer.WriteStringValue("source"u8);
        writer.WriteStringValue("formatting"u8);
        writer.WriteStringValue("header"u8);
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteStartObject("serverInfo"u8);
        writer.WriteString("name"u8, "dotnet ges"u8);
        writer.WriteString("version"u8, _version);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    // Asks the client for changes on disk of every file that a check can read.
    private void RegisterWatches()
        => _connection.Send(static writer =>
        {
            writer.WriteString("id"u8, "ges-watch"u8);
            writer.WriteString("method"u8, "client/registerCapability"u8);
            writer.WriteStartObject("params"u8);
            writer.WriteStartArray("registrations"u8);
            writer.WriteStartObject();
            writer.WriteString("id"u8, "ges-files"u8);
            writer.WriteString("method"u8, "workspace/didChangeWatchedFiles"u8);
            writer.WriteStartObject("registerOptions"u8);
            writer.WriteStartArray("watchers"u8);
            writer.WriteStartObject();
            writer.WriteString("globPattern"u8, "**/*.{ges,gess,gesd}"u8);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        });

    // Looks for build files below the folders of the workspace on a thread of its own.
    private void Search()
    {
        var search = ++_search;
        var folders = _workspace.Folders.ToList();
        _workspace.IsSearching = true;
        new Thread(() =>
        {
            var found = new List<string>();
            var pending = new Stack<string>(folders);
            while (pending.Count > 0 && search == _search)
            {
                var folder = pending.Pop();
                try
                {
                    foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                    {
                        if (entry.LinkTarget is not null) continue;
                        if (entry is FileInfo)
                        {
                            if (LspPaths.Comparer.Equals(entry.Name, "build.gesd")) found.Add(Path.Join(folder, entry.Name));
                        }
                        else if (!entry.Name.StartsWith('.') && entry.Name is not ("node_modules" or "bin" or "obj")) pending.Push(Path.Join(folder, entry.Name));
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    // A folder that cannot be read has no build file for the server.
                }
            }
            _events.Add(new Event.Found(search, found));
        })
        { IsBackground = true, Name = "ges lsp search" }.Start();
    }

    // Checks after a wait, which each further change begins again; a longer wait that runs already is kept.
    private void CheckIn(int delay)
    {
        var due = _clock.ElapsedMilliseconds + delay;
        _due = delay == 0 ? Math.Min(_due ?? due, due) : Math.Max(_due ?? due, due);
    }

    private void Check()
    {
        LspResult result;
        try
        {
            // A message that arrives meanwhile may make the result old; what is checked already is kept.
            result = _workspace.Check(() => _events.Count > 0);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception) when (exception is not IOException)
        {
            _due = null;
            Recover(exception);
            Settle();
            return;
        }
        _due = null;
        Publish(result);
        Settle();
    }

    // Writes the stack of an error of the server itself and forgets everything kept, so that the next change starts afresh.
    private void Recover(Exception exception)
    {
        Console.Error.WriteLine($"error lsp.internal: {exception}");
        _workspace.Forget();
    }

    // Sends the findings of each file and the state of each document that differ from what was sent before.
    private void Publish(LspResult result)
    {
        var current = new Dictionary<string, (int? Version, List<LspDiagnostic> Findings)>(StringComparer.Ordinal);
        foreach (var (id, (path, findings)) in result.Files)
        {
            var isOpen = false;
            foreach (var document in _texts.Documents)
            {
                if (document.Path is null || !LspPaths.Comparer.Equals(_texts.Paths.Id(document.Path), id)) continue;
                current[document.Uri] = (document.Version, findings);
                isOpen = true;
            }
            if (!isOpen) current[LspPaths.ToUri(path)] = (null, findings);
        }
        foreach (var (uri, findings) in result.Untitled) current[uri] = (_texts.Document(uri)?.Version, findings);

        foreach (var uri in _published.Keys.Where(uri => !current.ContainsKey(uri)).ToList())
        {
            SendFindings(uri, null, []);
            _published.Remove(uri);
        }
        foreach (var (uri, (version, findings)) in current)
        {
            var print = string.Join('\n', findings);
            if (_published.TryGetValue(uri, out var before) ? before == print : findings.Count == 0) continue;
            SendFindings(uri, version, findings);
            if (findings.Count == 0) _published.Remove(uri);
            else _published[uri] = print;
        }

        if (!_knowsStatus) return;
        foreach (var uri in _states.Keys.Where(uri => !result.Status.ContainsKey(uri)).ToList()) _states.Remove(uri);
        foreach (var (uri, status) in result.Status)
        {
            var print = $"{status.State}\n{status.Message}";
            if (_states.TryGetValue(uri, out var before) && before == print) continue;
            _states[uri] = print;
            _connection.Send(writer =>
            {
                writer.WriteString("method"u8, "ges/status"u8);
                writer.WriteStartObject("params"u8);
                writer.WriteString("uri"u8, uri);
                writer.WriteString("state"u8, status.State);
                writer.WriteString("message"u8, status.Message);
                writer.WriteStartArray("buildFiles"u8);
                foreach (var file in status.BuildFiles) writer.WriteStringValue(LspPaths.ToUri(file));
                writer.WriteEndArray();
                writer.WriteStartArray("checks"u8);
                foreach (var check in status.Checks) writer.WriteStringValue(check);
                writer.WriteEndArray();
                writer.WriteEndObject();
            });
        }
    }

    private void SendFindings(string uri, int? version, List<LspDiagnostic> findings)
        => _connection.Send(writer =>
        {
            writer.WriteString("method"u8, "textDocument/publishDiagnostics"u8);
            writer.WriteStartObject("params"u8);
            writer.WriteString("uri"u8, uri);
            if (version is { } number) writer.WriteNumber("version"u8, number);
            writer.WriteStartArray("diagnostics"u8);
            foreach (var finding in findings)
            {
                writer.WriteStartObject();
                WriteRange(writer, finding.Line, finding.Character, finding.EndLine, finding.EndCharacter);
                writer.WriteNumber("severity"u8, finding.Severity);
                if (finding.Code.Length > 0) writer.WriteString("code"u8, finding.Code);
                writer.WriteString("source"u8, "ges"u8);
                writer.WriteString("message"u8, finding.Message);
                if (_hasRelatedInformation && finding.Related is { } related)
                {
                    writer.WriteStartArray("relatedInformation"u8);
                    writer.WriteStartObject();
                    writer.WriteStartObject("location"u8);
                    writer.WriteString("uri"u8, _texts.Opened(_texts.Paths.Id(related.Path))?.Uri ?? LspPaths.ToUri(related.Path));
                    WriteRange(writer, related.Line, related.Character, related.EndLine, related.EndCharacter);
                    writer.WriteEndObject();
                    writer.WriteString("message"u8, related.Message);
                    writer.WriteEndObject();
                    writer.WriteEndArray();
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        });

    private static void WriteRange(Utf8JsonWriter writer, int line, int character, int endLine, int endCharacter)
    {
        writer.WriteStartObject("range"u8);
        WritePosition("start"u8, line, character);
        WritePosition("end"u8, endLine, endCharacter);
        writer.WriteEndObject();

        void WritePosition(ReadOnlySpan<byte> name, int atLine, int atCharacter)
        {
            writer.WriteStartObject(name);
            writer.WriteNumber("line"u8, atLine);
            writer.WriteNumber("character"u8, atCharacter);
            writer.WriteEndObject();
        }
    }

    // Answers the `ges/settled` requests once every change is checked and sent.
    private void Settle()
    {
        if (_due is not null || _workspace.IsSearching) return;
        foreach (var id in _settling) Answer(id, static writer => writer.WriteNull("result"u8));
        _settling.Clear();
    }

    // An id is the JSON text of the request, a number or a string.
    private void Answer(string id, Action<Utf8JsonWriter> write)
        => _connection.Send(writer =>
        {
            writer.WritePropertyName("id"u8);
            writer.WriteRawValue(id);
            write(writer);
        });

    private void Fail(string id, int code, string message)
        => Answer(id, writer =>
        {
            writer.WriteStartObject("error"u8);
            writer.WriteNumber("code"u8, code);
            writer.WriteString("message"u8, message);
            writer.WriteEndObject();
        });

    private static int Offset(GesTextLines lines, JsonElement position)
        => Required(position, "line").TryGetInt32(out var line) && Required(position, "character").TryGetInt32(out var character) ? lines.Offset(line, character) : throw new LspParameterException("A position has no numbers.");

    private static int? Version(JsonElement document) => Member(document, "version") is { ValueKind: JsonValueKind.Number } version && version.TryGetInt32(out var number) ? number : null;

    // The language of a file by its name, or of a text without a file by what the client calls it; null for what the server does not check.
    private static string? Language(string path, string language)
        => Path.GetExtension(path).ToLowerInvariant() switch { ".ges" => "ges", ".gess" => "gess", ".gesd" => "gesd", _ => language is "ges" or "gess" or "gesd" ? language : null };

    private static List<string> Folders(JsonElement? folders)
    {
        var paths = new List<string>();
        if (folders is not { ValueKind: JsonValueKind.Array } list) return paths;
        foreach (var folder in list.EnumerateArray())
            if (LspPaths.FromUri(RequiredText(folder, "uri")) is { } path) paths.Add(path);
        return paths.ConvertAll(Path.TrimEndingDirectorySeparator);
    }

    private void AddFolders(List<string> folders)
    {
        foreach (var folder in folders)
            if (!_workspace.Folders.Contains(Path.TrimEndingDirectorySeparator(folder), LspPaths.Comparer)) _workspace.Folders.Add(Path.TrimEndingDirectorySeparator(folder));
    }

    private static JsonElement? Member(JsonElement? element, string name)
        => element is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(name, out var member) ? member : null;

    private static JsonElement Required(JsonElement? element, string name) => Member(element, name) ?? throw new LspParameterException($"The parameters have no '{name}'.");

    private static string RequiredText(JsonElement? element, string name)
        => Required(element, name) is { ValueKind: JsonValueKind.String } text ? LspConnection.Text(text) : throw new LspParameterException($"'{name}' is no string.");

    private static string? Method(JsonElement message) => Member(message, "method") is { ValueKind: JsonValueKind.String } method ? LspConnection.Text(method) : null;

    private static bool IsTrue(JsonElement? element) => element is { ValueKind: JsonValueKind.True };
}

// Parameters that are not what the protocol says.
internal sealed class LspParameterException(string message) : Exception(message);
