// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameEventScript.Editing;
using GameEventScript.Tool;

namespace GameEventScript.Tests.Native.Tool;

/// <summary>Verifies the parts of the language server that a process on one system cannot show; scripts/test-lsp.py checks the server itself.</summary>
[TestClass]
public sealed class GameEventScriptLanguageServerTests
{
    /// <summary>File URIs of editors become paths, and paths the URIs that editors use, on Windows and elsewhere.</summary>
    [TestMethod]
    [DataRow("file:///home/ada/a%20b/%C3%B6%23.ges", false, "/home/ada/a b/ö#.ges")]
    [DataRow("file://localhost/home/a.ges", false, "/home/a.ges")]
    [DataRow("FILE:///home/a.ges?query#part", false, "/home/a.ges")]
    [DataRow("file://server/share/a.ges", false, null)]
    [DataRow("untitled:Untitled-1", false, null)]
    [DataRow("file:", false, null)]
    [DataRow("file:///a%00b", false, null)]
    [DataRow("file:///c%3A/Games/a%20b.ges", true, @"C:\Games\a b.ges")]
    [DataRow("file:///C:/Games/a.ges", true, @"C:\Games\a.ges")]
    [DataRow("file:///c:", true, @"C:\")]
    [DataRow("file://server/share/a.ges", true, @"\\server\share\a.ges")]
    [DataRow("file:///home/a.ges", true, null)]
    public void UrisBecomePaths(string uri, bool windows, string? path) => Assert.AreEqual(path, LspPaths.FromUri(uri, windows));

    /// <summary>A path comes back from its URI.</summary>
    [TestMethod]
    [DataRow("/home/ada/a b/ö#%&.ges", false, "file:///home/ada/a%20b/%C3%B6%23%25%26.ges")]
    [DataRow(@"C:\Games\a b.ges", true, "file:///c%3A/Games/a%20b.ges")]
    [DataRow(@"\\server\share\a.ges", true, "file://server/share/a.ges")]
    public void PathsBecomeUris(string path, bool windows, string uri)
    {
        Assert.AreEqual(uri, LspPaths.ToUri(path, windows));
        Assert.AreEqual(path, LspPaths.FromUri(uri, windows));
    }

    /// <summary>Places of findings count scalars without a byte order mark, places of the protocol UTF-16 units with it.</summary>
    [TestMethod]
    public void PlacesCountScalarsAndUnits()
    {
        var lines = new GesTextLines("\uFEFFa😀b\r\nc\rd\n");
        Assert.AreEqual((0, 1), lines.Place(lines.OffsetOf(1, 1)));
        Assert.AreEqual((0, 4), lines.Place(lines.OffsetOf(1, 3)));
        Assert.AreEqual((0, 5), lines.Place(lines.OffsetOf(1, 99)));
        Assert.AreEqual((1, 0), lines.Place(lines.OffsetOf(2, 1)));
        Assert.AreEqual((2, 1), lines.Place(lines.OffsetOf(3, 2)));
        Assert.AreEqual((3, 0), lines.Place(lines.OffsetOf(4, 1)));
        Assert.AreEqual((3, 0), lines.Place(lines.OffsetOf(9, 9)));
        Assert.AreEqual(5, lines.Offset(0, 99));
        Assert.AreEqual(7, lines.Offset(1, 0));
        Assert.AreEqual(lines.Text.Length, lines.Offset(9, 0));
        Assert.AreEqual(0, lines.Offset(-1, 5));
        Assert.AreEqual(7, lines.Offset(1, -5));
    }

    /// <summary>A message is read whatever pieces its bytes arrive in, and half a character in a text survives.</summary>
    [TestMethod]
    public void MessagesArriveInPieces()
    {
        const string body = """{"text":"ö\ud83d"}""";
        var bytes = Encoding.UTF8.GetBytes($"content-length:  {Encoding.UTF8.GetByteCount(body)}\r\nContent-Type: application/vscode-jsonrpc; charset=utf-8\r\n\r\n{body}");
        using var input = new SlowStream([.. bytes, .. bytes]);
        var connection = new LspConnection(input, Stream.Null);
        for (var count = 0; count < 2; count++)
        {
            using var message = JsonDocument.Parse(connection.Read()!);
            Assert.AreEqual("ö\ud83d", LspConnection.Text(message.RootElement.GetProperty("text")));
        }
        Assert.IsNull(connection.Read());
    }

    /// <summary>The server starts no process, opens no connection and writes no file; only the client's programs and `ges build` do.</summary>
    [TestMethod]
    public void TheServerOnlyReads()
    {
        var folder = Path.Combine(TestRepositoryPaths.Root, "implementation", "csharp", "GameEventScript.Tool", "src", "Lsp");
        var files = Directory.GetFiles(folder, "*.cs");
        Assert.IsGreaterThan(5, files.Length);
        foreach (var file in files)
        {
            var source = Regex.Replace(File.ReadAllText(file), "//.*", "");
            var match = Regex.Match(source, @"\b(Process|ProcessStartInfo|LaunchProcess|BuildProcess|posix_spawn|fork|Socket|TcpClient|HttpClient|WebRequest|Assembly\.Load\w*)\b|System\.Net|\bFile\.(Write|Append|Create|Delete|Move|Copy|Replace|Open)|\bDirectory\.(Create|Delete|Move)|\bFileMode\b|\bStreamWriter\b");
            Assert.IsFalse(match.Success, $"{Path.GetFileName(file)} uses {match.Value}.");
        }
    }

    // Gives one byte at a time.
    private sealed class SlowStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 1));

        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, 1)]);
    }
}
