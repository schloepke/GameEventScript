// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace GameEventScript.Tool;

// JSON-RPC 2.0 messages over two streams, each behind a header with its length in bytes.
internal sealed class LspConnection(Stream input, Stream output)
{
    // A longer message ends the server: nothing that an editor sends is that large.
    internal const int MaxLength = 64 * 1024 * 1024;

    private const int MaxHeader = 8 * 1024;

    // Names and texts in other scripts stay readable and short.
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly object _gate = new();

    // The bytes of the next message, or null at the end of the input. Throws InvalidDataException when no message can follow.
    internal byte[]? Read()
    {
        var length = -1;
        var total = 0;
        for (var first = true; ; first = false)
        {
            var line = ReadLine(ref total);
            if (line is null) return first ? null : throw new InvalidDataException("The input ends inside a header.");
            if (line.Length == 0) break;
            var colon = line.IndexOf(':');
            if (colon < 0) throw new InvalidDataException("A header line has no colon.");
            if (!line.AsSpan(0, colon).Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(line.AsSpan(colon + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out length)) throw new InvalidDataException("Content-Length is no length.");
        }
        if (length < 0) throw new InvalidDataException("A message has no Content-Length.");
        if (length > MaxLength) throw new InvalidDataException($"A message of {length} bytes is longer than {MaxLength}.");
        var message = new byte[length];
        input.ReadExactly(message);
        return message;
    }

    // A header line without its line break, or null at the end of the input before its first byte.
    private string? ReadLine(ref int total)
    {
        var line = new StringBuilder();
        while (true)
        {
            var next = input.ReadByte();
            if (next < 0) return line.Length == 0 ? null : throw new InvalidDataException("The input ends inside a header.");
            if (next == '\n') return line.ToString();
            if (++total > MaxHeader) throw new InvalidDataException("A header is too long.");
            if (next != '\r') line.Append((char)next);
        }
    }

    // Sends a message whose members `write` adds to `jsonrpc`.
    internal void Send(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, Options))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc"u8, "2.0"u8);
            write(writer);
            writer.WriteEndObject();
        }
        var header = Encoding.ASCII.GetBytes($"Content-Length: {buffer.WrittenCount.ToString(CultureInfo.InvariantCulture)}\r\n\r\n");
        lock (_gate)
        {
            output.Write(header);
            output.Write(buffer.WrittenSpan);
            output.Flush();
        }
    }

    // The text of a string, also of one with half a character, which an editor can send between two keystrokes.
    internal static string Text(JsonElement element)
    {
        try
        {
            return element.GetString()!;
        }
        catch (InvalidOperationException) when (element.ValueKind == JsonValueKind.String)
        {
            var raw = element.GetRawText();
            var text = new StringBuilder(raw.Length);
            for (var index = 1; index < raw.Length - 1; index++)
            {
                if (raw[index] != '\\')
                {
                    text.Append(raw[index]);
                    continue;
                }
                index++;
                if (raw[index] == 'u')
                {
                    text.Append((char)int.Parse(raw.AsSpan(index + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
                    index += 4;
                }
                else text.Append(raw[index] switch { 'b' => '\b', 'f' => '\f', 'n' => '\n', 'r' => '\r', 't' => '\t', var other => other });
            }
            return text.ToString();
        }
    }
}
