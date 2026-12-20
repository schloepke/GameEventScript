// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

// The change requests of a case as JSON (specs/Conformance/MarkdownFormat.md#ordered-steps).
internal static class GameEventScriptConformanceChangeRequests
{
    // `leaseType` names the leases the request's `session` belongs to, for a request a host with leases decides.
    internal static GesChangeRequest Request(JsonElement target, GesHandleType? leaseType = null)
    {
        if (target.ValueKind != JsonValueKind.Object || target.EnumerateObject().Any(p => p.Name is not ("author" or "transaction" or "key" or "overwrite" or "operations" or "session")))
            throw new ArgumentException("Invalid change request.");
        var operations = target.GetProperty("operations").EnumerateArray().Select(Operation).ToArray();
        var overwrite = target.TryGetProperty("overwrite", out var flag) && flag.GetBoolean();
        var key = target.TryGetProperty("key", out var keyText)
            ? GesValue.ParseLiteralStrict(keyText.GetString()!) ?? throw new ArgumentException("The change key is no data literal.")
            : default;
        var request = new GesChangeRequest(target.GetProperty("author").GetInt32(), target.GetProperty("transaction").GetInt64(), operations, overwrite, key);
        return leaseType is not null && target.TryGetProperty("session", out var session) ? request.WithLeaseSession(leaseType, session.GetInt64()) : request;
    }

    private static GesChangeOperation Operation(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Any(p => p.Name is not ("verb" or "type" or "entry" or "field" or "index" or "value" or "base")))
            throw new ArgumentException("Invalid change operation.");
        var verb = Enum.Parse<GesChangeVerb>(item.GetProperty("verb").GetString()!, ignoreCase: true);
        var entry = item.TryGetProperty("entry", out var handle) ? GesHandle.Parse(handle.GetString()!) : null;
        var field = item.TryGetProperty("field", out var name) ? name.GetString() : null;
        var index = item.TryGetProperty("index", out var position) ? position.GetInt32() : 0;
        var operand = item.TryGetProperty("value", out var text)
            ? GesValue.ParseLiteralStrict(text.GetString()!) ?? throw new ArgumentException("The change operand is no data literal.")
            : default;
        var @base = item.TryGetProperty("base", out var raw) ? ParseBase(raw.GetString()!) : null;
        return new GesChangeOperation(verb, item.GetProperty("type").GetString()!, entry, field, index, operand, @base);
    }

    // A base in its text form: `absent`, `bytes:` with lowercase hex or `hash:` with 16 lowercase hex digits.
    internal static GesChangeBase ParseBase(string text)
    {
        if (text == "absent") return GesChangeBase.Absent;
        if (text.StartsWith("bytes:", StringComparison.Ordinal)) return GesChangeBase.FromBytes(Convert.FromHexString(text["bytes:".Length..]));
        if (text.StartsWith("hash:", StringComparison.Ordinal) && text.Length == "hash:".Length + 16)
            return GesChangeBase.FromHash(ulong.Parse(text["hash:".Length..], System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture));
        throw new ArgumentException("Invalid change base.");
    }

    internal static string BaseText(GesChangeBase @base) => @base.Kind switch
    {
        GesChangeBaseKind.Absent => "absent",
        GesChangeBaseKind.Bytes => "bytes:" + Convert.ToHexString(@base.Bytes).ToLowerInvariant(),
        _ => "hash:" + @base.Hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture),
    };
}
