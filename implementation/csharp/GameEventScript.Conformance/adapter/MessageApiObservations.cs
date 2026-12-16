// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

internal static class MessageApiObservations
{
    internal static void Validate(JsonElement input)
    {
        var allowed = new[] { "signature", "message", "compareSignature", "compareMessage", "compareHandler", "createArguments", "json", "roundTripJson", "includeNormalized", "derive" };
        if (input.ValueKind != JsonValueKind.Object || input.EnumerateObject().Any(p => !allowed.Contains(p.Name))) throw new ArgumentException("Invalid message API fields.");
        if (input.TryGetProperty("json", out var json)) RequireText(json);
        if (input.TryGetProperty("roundTripJson", out var roundTrip)) _ = roundTrip.GetBoolean();
        if (input.TryGetProperty("includeNormalized", out var normalized)) _ = normalized.GetBoolean();
        ValidateSignature(input.GetProperty("signature"));
        ValidateMessage(input.GetProperty("message"));
        foreach (var key in new[] { "compareSignature", "compareHandler" })
            if (input.TryGetProperty(key, out var signature)) ValidateSignature(signature);
        if (input.TryGetProperty("compareMessage", out var message))
        {
            ValidateMessage(message);
            if (message.GetProperty("args").ValueKind != JsonValueKind.Array) throw new ArgumentException("Comparison requires ordered arguments.");
        }
        if (input.TryGetProperty("createArguments", out var args))
            foreach (var value in args.EnumerateArray()) _ = ValueApiObservations.Construct(value);
        if (input.TryGetProperty("derive", out var derive)) ValidateDerivation(derive);
    }

    private static void ValidateDerivation(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object || input.EnumerateObject().Any(p => p.Name is not ("tags" or "leading" or "arguments"))) throw new ArgumentException("Invalid derivation fields.");
        if (input.TryGetProperty("tags", out var tags)) foreach (var tag in tags.EnumerateArray()) RequireText(tag);
        var leading = input.TryGetProperty("leading", out var argument);
        var arguments = input.TryGetProperty("arguments", out var values);
        if (leading && arguments) throw new ArgumentException("A derivation adds a leading argument or binds arguments.");
        if (!leading && !arguments && !input.TryGetProperty("tags", out _)) throw new ArgumentException("A derivation of tags alone requires tags.");
        if (leading)
        {
            RuntimeValues.Fields(argument, "name", "value");
            RequireText(argument.GetProperty("name"));
            _ = ValueApiObservations.Construct(argument.GetProperty("value"));
        }
        if (arguments) foreach (var value in values.EnumerateArray()) _ = ValueApiObservations.Construct(value);
    }

    // Creates the checked tags first, then derives: a leading argument, values bound to the signature, or the tags merged in.
    private static void Derive(JsonElement input, GesMessageSignature signature, GameEventScriptMessage message, JsonElement? compare, Dictionary<string, object?> result)
    {
        GesMessageTags? tags = null;
        if (input.TryGetProperty("tags", out var names))
        {
            try { tags = GesMessageTags.Create(names.EnumerateArray().Select(t => t.GetString()!).ToArray()); }
            catch (ArgumentException)
            {
                result["derivedError"] = "invalidTag";
                return;
            }
        }

        GameEventScriptMessage? derived;
        if (input.TryGetProperty("leading", out var leading))
        {
            var label = leading.GetProperty("name").GetString();
            // Classify through the public normalizer, never through exception text: an invalid label or a duplicate one.
            try { _ = GesMessageSignature.NormalizeParameterName(label); }
            catch (ArgumentException)
            {
                result["derivedError"] = "invalidArgument";
                return;
            }
            try { derived = message.WithLeadingArgument(label, ValueApiObservations.Construct(leading.GetProperty("value")), tags); }
            catch (ArgumentException)
            {
                result["derivedError"] = "duplicateArgumentName";
                return;
            }
        }
        else if (input.TryGetProperty("arguments", out var values))
        {
            derived = signature.CreateMessage(values.EnumerateArray().Select(v => ValueApiObservations.Construct(v)).ToArray(), tags);
        }
        else
        {
            derived = message.WithTags(tags!);
        }

        if (derived is null)
        {
            result["derivedError"] = "noMessage";
            return;
        }

        result["derivedSignatureId"] = derived.SignatureId;
        result["derivedTags"] = derived.Tags.ToArray();
        if (compare is { } other)
        {
            var ordinary = Message(other);
            result["derivedEquals"] = derived.Equals(ordinary);
            result["derivedHashEquals"] = derived.GetHashCode() == ordinary.GetHashCode();
            result["derivedJsonEquals"] = derived.ToJson() == ordinary.ToJson();
        }
    }

    private static void ValidateSignature(JsonElement input)
    {
        RuntimeValues.Fields(input, "name", "parameters");
        RequireText(input.GetProperty("name"));
        foreach (var name in input.GetProperty("parameters").EnumerateArray()) RequireText(name);
    }

    private static void RequireText(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.String) throw new ArgumentException("Text required.");
    }

    private static void ValidateMessage(JsonElement input)
    {
        RuntimeValues.Fields(input, "name", "args", "tags");
        RequireText(input.GetProperty("name"));
        foreach (var tag in input.GetProperty("tags").EnumerateArray()) RequireText(tag);
        var args = input.GetProperty("args");
        if (args.ValueKind == JsonValueKind.Object)
        {
            foreach (var item in args.EnumerateObject()) _ = ValueApiObservations.Construct(item.Value);
            return;
        }
        foreach (var arg in args.EnumerateArray())
        {
            RuntimeValues.Fields(arg, "name", "value");
            RequireText(arg.GetProperty("name"));
            _ = ValueApiObservations.Construct(arg.GetProperty("value"));
        }
    }

    private static GesMessageSignature Signature(JsonElement input) => GesMessageSignature.Create(input.GetProperty("name").GetString()!, input.GetProperty("parameters").EnumerateArray().Select(p => p.GetString()!).ToArray());

    private static GameEventScriptMessage Message(JsonElement input) => GameEventScriptMessage.Create(
        input.GetProperty("name").GetString()!,
        input.GetProperty("args").EnumerateArray()
            .Select(a => new GesMessageArgument(a.GetProperty("name").GetString()!, ValueApiObservations.Construct(a.GetProperty("value"))))
            .ToArray(),
        input.GetProperty("tags").EnumerateArray().Select(t => t.GetString()!).ToArray()
    );

    internal static object Run(JsonElement input)
    {
        try { return RunCore(input); }
        catch (GesMessageFormatException exception) { return Error(exception.Code); }
    }

    private static object RunCore(JsonElement input)
    {
        if (input.GetProperty("message").GetProperty("args").ValueKind == JsonValueKind.Object) return Error("invalidArgumentsShape");
        GesMessageSignature signature;
        GameEventScriptMessage message;
        try { signature = Signature(input.GetProperty("signature")); }
        catch (ArgumentException) { return Error("invalidMessage"); }
        try { message = input.TryGetProperty("json", out var json) ? GameEventScriptMessage.FromJson(json.GetString()!) : Message(input.GetProperty("message")); }
        catch (ArgumentException)
        {
            // Ask the public normalizer for labels; never classify English exception text.
            try
            {
                var names = input.GetProperty("message").GetProperty("args").EnumerateArray().Select(a => GesMessageSignature.NormalizeParameterName(a.GetProperty("name").GetString())).Where(n => n != "_").ToArray();
                if (names.Distinct(StringComparer.Ordinal).Count() != names.Length) return Error("duplicateArgumentName");
            }
            catch (ArgumentException) { return Error("invalidArgument"); }
            return Error("invalidMessage");
        }
        if (input.TryGetProperty("roundTripJson", out var roundTrip) && roundTrip.GetBoolean()) message = GameEventScriptMessage.FromJson(message.ToJson());
        var jsonMode = input.TryGetProperty("json", out _) || input.TryGetProperty("roundTripJson", out _);
        var result = new Dictionary<string, object?>
        {
            ["name"] = message.Name,
            ["signatureId"] = signature.SignatureId,
            ["messageSignatureId"] = message.SignatureId,
            ["matches"] = signature.Matches(message),
            ["argumentCount"] = message.Arguments.Count
        };
        result[jsonMode ? "json" : "normalized"] = jsonMode ? message.ToJson() : RuntimeValues.EncodeMessage(message);
        if (input.TryGetProperty("includeNormalized", out var normalized) && normalized.GetBoolean()) result["normalized"] = RuntimeValues.EncodeMessage(message);
        if (input.TryGetProperty("compareSignature", out var signatureInput))
        {
            var other = Signature(signatureInput);
            result["signatureEquals"] = signature.Equals(other);
            result["signatureHashEquals"] = signature.GetHashCode() == other.GetHashCode();
        }
        if (input.TryGetProperty("compareMessage", out var messageInput))
        {
            var other = Message(messageInput);
            result["messageEquals"] = message.Equals(other);
            result["messageHashEquals"] = message.GetHashCode() == other.GetHashCode();
        }
        if (input.TryGetProperty("compareHandler", out var handlerInput))
        {
            var left = GesValue.GesHandler(signature);
            var right = GesValue.GesHandler(Signature(handlerInput));
            result["handlerEquals"] = left.Equals(right);
            result["handlerHashEquals"] = left.GetHashCode() == right.GetHashCode();
        }
        if (input.TryGetProperty("createArguments", out var args)) result["createdMessageSignatureId"] = signature.CreateMessage(args.EnumerateArray().Select(v => ValueApiObservations.Construct(v)).ToArray())?.SignatureId ?? "<null>";
        if (input.TryGetProperty("derive", out var derive)) Derive(derive, signature, message, input.TryGetProperty("compareMessage", out var compare) ? compare : null, result);
        return new { status = "ok", message = result };
    }

    private static object Error(string code) => new { status = "ok", message = new { error = code } };
}
