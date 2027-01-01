// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime;

namespace GameEventScript.Syntax;

// What the binder notes of one source for the check of what it exchanges with its host: every message and handler literal, every send and every
// extension call, wherever it stands. Noting while binding misses no form of the language, which a walk over the semantic tree could.
internal sealed class GesExchangeNotes
{
    // A message the source sends, as a literal or as a signature that a test proves.
    internal readonly record struct Sent(string Name, IReadOnlyList<string> Labels, GesScriptNode Node);

    // The names a declaration binds once to a message that stands elsewhere, each with its literal if there is one, and those it sends with
    // the places of the sends.
    private readonly Dictionary<string, GesMessageLiteralExpressionNode?> _known = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<GesScriptNode>> _sentNames = new(StringComparer.Ordinal);

    // The sends of the current declaration whose message no name and no literal tells.
    private readonly List<GesScriptNode> _unfollowed = [];

    // For each `if` around the current statement in whose first body it stands, the signatures its condition proves for a name, one of which
    // that name has there. The tests of a name go when it is sent, because each is noted once.
    private readonly Stack<Dictionary<string, List<GesSignatureCheckExpressionNode>>?> _guards = new();

    internal HashSet<string> Literals { get; } = new(StringComparer.Ordinal);

    internal HashSet<string> LiteralNames { get; } = new(StringComparer.Ordinal);

    internal List<Sent> Sends { get; } = [];

    // The sends whose message nobody can tell from the source, each with the name it sends, if it is one.
    internal List<(string? Name, GesScriptNode Node)> Unfollowed { get; } = [];

    internal List<(string Namespace, string Function, IReadOnlyList<string> Labels, GesScriptNode Node)> Calls { get; } = [];

    // Whether a message may arise whose signature stands nowhere in the source, so that no handler can be called unreachable.
    internal bool HidesMessages { get; private set; }

    internal void HideMessages() => HidesMessages = true;

    internal void Literal(string name, GesArgumentListNode arguments) => Literal(name, Labels(arguments));

    internal void Literal(string name, IReadOnlyList<GesParameterNode> parameters) => Literal(name, GesSyntaxTreeNodeLists.ToSignatureLabels(parameters));

    private void Literal(string name, IReadOnlyList<string> labels)
    {
        Literals.Add(GesMessageSignature.JoinSignatureId(name, labels));
        LiteralNames.Add(name);
    }

    // The functions, predicates, records and change request handlers of the source with their calls.
    internal List<GesRoutine> Routines { get; } = [];

    // What the current declaration calls and where it first draws a random value.
    private readonly List<string> _calls = [];
    private GesSourceLocation? _draw;

    // A call of a declaration of the program, named as GesRoutine says.
    internal void Call(string target) => _calls.Add(target);

    // A construction of the type or a cast to it, which calls the constructor of a record.
    internal void Type(string typeName) => _calls.Add(GesRoutine.TypeTarget(typeName));

    internal void Draw(GesScriptNode node)
    {
        if (node.SourceRange is { } place && (_draw is null || (place.Line, place.Column) is var (line, column) && (line < _draw.Line || line == _draw.Line && column < _draw.Column))) _draw = place;
    }

    // What a routine with a syntax error calls and draws may belong to another one.
    internal void EndRoutine(bool isBroken, GesRoutineKind kind, string name, string target, GesScriptNode node)
    {
        var routine = new GesRoutine(kind, name, target, node.SourceRange!) { Draw = isBroken ? null : _draw };
        if (!isBroken) routine.Calls.AddRange(_calls);
        Routines.Add(routine);
    }

    internal void Call(string extensionName, string functionName, GesArgumentListNode? arguments, GesScriptNode node)
        => Calls.Add((extensionName, functionName, arguments is null ? [GesMessageSignature.UnlabeledParameterName] : Labels(arguments), node));

    // A send of a name is judged by the tests around it or else with its declaration; any other expression may give a message that stands
    // nowhere.
    internal void Send(GesExpressionNode operand)
    {
        if (operand is GesMessageLiteralExpressionNode message) Send(message);
        else if (operand is not GesIdentifierExpressionNode identifier) SendUnknown(operand);
        else if (!IsGuarded(identifier.Name))
        {
            if (!_sentNames.TryGetValue(identifier.Name, out var places)) _sentNames.Add(identifier.Name, places = []);
            places.Add(identifier);
        }
    }

    private void SendUnknown(GesScriptNode place)
    {
        HidesMessages = true;
        _unfollowed.Add(place);
    }

    private void Send(GesMessageLiteralExpressionNode message) => Sends.Add(new Sent(message.Message, Labels(message.ArgumentList), message));

    // Whether a condition around the send proves signatures for the name. They are what is sent then, those of the innermost one, and count
    // like literals.
    private bool IsGuarded(string name)
    {
        foreach (var guard in _guards)
        {
            if (guard is null || !guard.TryGetValue(name, out var tests)) continue;
            foreach (var test in tests)
            {
                Sends.Add(new Sent(test.Message, test.Labels, test with { SourceRange = test.Place }));
                Literal(test.Message, test.Labels);
            }

            tests.Clear();
            return true;
        }

        return false;
    }

    // Opens the first body of an `if`, whose conditions all hold there.
    internal void EnterGuard(IReadOnlyList<GesIfConditionNode> conditions)
    {
        Dictionary<string, List<GesSignatureCheckExpressionNode>>? proved = null;
        foreach (var condition in conditions)
            if (condition.Binding is null) proved = OfBoth(proved, Proved(condition.Expression));
        _guards.Push(proved);
    }

    internal void LeaveGuard() => _guards.Pop();

    // The signatures of which a name has one when the condition holds, null when it proves nothing.
    private static Dictionary<string, List<GesSignatureCheckExpressionNode>>? Proved(GesExpressionNode condition) => condition switch
    {
        GesSignatureCheckExpressionNode { Value: GesIdentifierExpressionNode identifier } test => new(StringComparer.Ordinal) { [identifier.Name] = [test] },
        GesBinaryExpressionNode { Operator: GesBinaryOperator.And } both => OfBoth(Proved(both.Left), Proved(both.Right)),
        GesBinaryExpressionNode { Operator: GesBinaryOperator.Or } either => OfEither(Proved(either.Left), Proved(either.Right)),
        _ => null
    };

    // Where both sides hold, each proves what it names, the first one where both name the same. The smaller side moves, so that a long
    // condition stays cheap.
    private static Dictionary<string, List<GesSignatureCheckExpressionNode>>? OfBoth(Dictionary<string, List<GesSignatureCheckExpressionNode>>? left, Dictionary<string, List<GesSignatureCheckExpressionNode>>? right)
    {
        if (left is null || right is null) return left ?? right;
        if (left.Count < right.Count)
        {
            foreach (var (name, tests) in left) right[name] = tests;
            return right;
        }

        foreach (var (name, tests) in right) left.TryAdd(name, tests);
        return left;
    }

    // Where one side holds, only a name that both name has one of the signatures of either.
    private static Dictionary<string, List<GesSignatureCheckExpressionNode>>? OfEither(Dictionary<string, List<GesSignatureCheckExpressionNode>>? left, Dictionary<string, List<GesSignatureCheckExpressionNode>>? right)
    {
        if (left is null || right is null) return null;
        var (smaller, larger) = left.Count < right.Count ? (left, right) : (right, left);
        var result = new Dictionary<string, List<GesSignatureCheckExpressionNode>>(StringComparer.Ordinal);
        foreach (var (name, tests) in smaller)
        {
            if (!larger.TryGetValue(name, out var others)) continue;
            var (few, many) = tests.Count < others.Count ? (tests, others) : (others, tests);
            many.AddRange(few);
            result.Add(name, many);
        }

        return result.Count == 0 ? null : result;
    }

    internal void AssemblyLine(GesAssemblyLine line)
    {
        var (opcode, operands) = (line.Name, line.Operands);
        if (opcode == "ParseLiteral") HidesMessages = true;
        if (opcode == "CastCustom")
            foreach (var operand in operands)
                if (operand is GesTextLiteralExpressionNode type) Type(type.Value);
        if (!opcode.StartsWith("Emit", StringComparison.Ordinal) && !opcode.StartsWith("Publish", StringComparison.Ordinal)) return;
        foreach (var operand in operands)
        {
            if (operand is not GesMessageLiteralExpressionNode message) continue;
            Send(message);
            return;
        }

        SendUnknown(line);
    }

    // A name bound by `let` to a message literal or, without one, by `on Name as name`, whose messages are known otherwise.
    internal void Known(string name, GesMessageLiteralExpressionNode? literal = null) => _known[name] = literal;

    // A sent name gives a known message when that is the only binding of the name in the whole declaration. Its literal is what is sent then,
    // once. In a declaration with a syntax error a name may be bound, or a send may stand, elsewhere than it seems.
    internal void EndDeclaration(GesSyntaxTree tree, GesSyntaxNode declaration, bool isBroken)
    {
        if (_sentNames.Count > 0)
        {
            var bound = new HashSet<string>(StringComparer.Ordinal);
            var rebound = new HashSet<string>(StringComparer.Ordinal);
            for (var index = declaration.FirstToken; index < declaration.EndToken; index++)
                if (Binds(tree.Roles[index]) && _sentNames.ContainsKey(tree.Tokens[index].Text) && !bound.Add(tree.Tokens[index].Text)) rebound.Add(tree.Tokens[index].Text);
            foreach (var (name, places) in _sentNames)
            {
                if (_known.TryGetValue(name, out var literal) && !rebound.Contains(name))
                {
                    if (literal is not null) Send(literal);
                    continue;
                }

                HidesMessages = true;
                // A name without a binding is an error of its own.
                if (isBroken || !bound.Contains(name)) continue;
                foreach (var place in places) Unfollowed.Add((name, place));
            }
        }

        if (!isBroken)
            foreach (var place in _unfollowed) Unfollowed.Add((null, place));
        _unfollowed.Clear();
        _sentNames.Clear();
        _known.Clear();
        _calls.Clear();
        _draw = null;
    }

    private static bool Binds(GesSyntaxRole role)
        => role is GesSyntaxRole.LetBinding or GesSyntaxRole.ConditionBinding or GesSyntaxRole.LoopBinding or GesSyntaxRole.SelectorBinding or GesSyntaxRole.WeightBinding or GesSyntaxRole.FoldAccumulator
            or GesSyntaxRole.GeneratedBinding or GesSyntaxRole.WatchBinding or GesSyntaxRole.FailureBinding or GesSyntaxRole.AssemblyDeclaration or GesSyntaxRole.Parameter or GesSyntaxRole.UnlabeledParameter;

    private static string[] Labels(GesArgumentListNode arguments)
    {
        var labels = new string[arguments.Count];
        for (var index = 0; index < labels.Length; index++) labels[index] = arguments.Arguments[index].Name;
        return labels;
    }
}

// The message checks (specs/Language.md#message-checks), handlers no message reaches, sends nothing takes and sends nobody can follow, and
// the error of an extension call no imported declaration has (specs/Language.md#undeclared-extensions).
internal sealed class GesImportCheck
{
    // Something a finding may suggest. Without labels it takes a message of its name with any.
    private readonly record struct Candidate(string Name, IReadOnlyList<string>? Labels, string Text);

    private readonly GesImportResolver _imports;
    private readonly Candidates _reaching;
    private readonly Candidates _takers;

    private GesImportCheck(GesImportResolver imports)
    {
        _imports = imports;
        _reaching = new Candidates(imports, "imported inbound", " This program does not send it; if the host does, a schema declares it and an inbound import brings it.");
        _takers = new Candidates(imports, "imported outbound", " This program does not handle it; if the host takes it, a schema declares it and an outbound import brings it.");
    }

    internal static void Judge(GesImportResolver imports, GesMessageStrictness strictness, IReadOnlyList<GesParsedScript> modules, IReadOnlyList<GesExchangeNotes> notes, GesFindings findings)
    {
        if (strictness == GesMessageStrictness.Off) return;
        var isStrict = strictness == GesMessageStrictness.Error;
        var severity = isStrict ? GesDiagnosticSeverity.Error : GesDiagnosticSeverity.Warning;
        var check = new GesImportCheck(imports);
        var handlers = isStrict || !HidesMessages(notes) ? check.HandlerJudge(notes) : null;
        var sends = check.SendJudge(modules);
        for (var index = 0; index < modules.Count; index++)
        {
            var module = modules[index];
            if (handlers is not null)
                foreach (var handler in module.Handlers)
                    if (handlers(handler) is var (labels, signature))
                        findings.Add(severity, module, $"No message reaches the handler {Text(handler.Message, labels)}.", signature, GesDiagnosticSymbolKind.Handler, GesDiagnosticCodes.ValidateUnreachableHandler, handler, GesMissing.Sender, handler.Message,
                            () => check._reaching.Suggestion(handler.Message, labels, imports.OpenMessage(handler.Message, true), handler.Message));
            foreach (var send in notes[index].Sends)
                if (sends(send) is { } signature)
                    findings.Add(severity, module, $"Nothing takes the message {Text(send.Name, send.Labels)}.", signature, GesDiagnosticSymbolKind.Message, GesDiagnosticCodes.ValidateUndeliverableSend, send.Node, GesMissing.Receiver, send.Name,
                        () => check._takers.Suggestion(send.Name, send.Labels, imports.OpenMessage(send.Name, false), send.Name));
            if (!isStrict) continue;
            foreach (var (name, node) in notes[index].Unfollowed)
                findings.Add(GesDiagnosticSeverity.Warning, module, UnfollowedText, name ?? string.Empty, name is null ? GesDiagnosticSymbolKind.Message : GesDiagnosticSymbolKind.Variable, GesDiagnosticCodes.ValidateUnfollowedSend, node);
        }
    }

    private const string UnfollowedText = "The compiler cannot tell which message this sends, so nothing checks that it is taken. " +
        "Send a message literal, a name bound once to one, or a name inside an 'if' that tests it, such as 'if message is Ping()'.";

    private static bool HidesMessages(IReadOnlyList<GesExchangeNotes> notes)
    {
        foreach (var note in notes)
            if (note.HidesMessages) return true;
        return false;
    }

    // Finds the labels, if they count, and the signature of a handler that nothing reaches.
    private Func<GesEventHandlerNode, (IReadOnlyList<string>? Labels, string Signature)?> HandlerJudge(IReadOnlyList<GesExchangeNotes> notes)
    {
        var inbound = new List<GesImportedMessage>(_imports.Messages(true));
        foreach (var message in inbound) _reaching.Add(message.Signature.Name, message.Signature.Parameters);
        var inboundByName = ByName(inbound);
        var literals = All(notes, static note => note.Literals);
        var literalNames = All(notes, static note => note.LiteralNames);
        return handler =>
        {
            var labels = handler.DispatchKind == GesEventHandlerDispatchKind.ExactSignature ? handler.SignatureLabels : null;
            if (handler.DispatchKind == GesEventHandlerDispatchKind.ChangeRequest || GesSystemEndpoints.IsSystemEndpointName(handler.Message)) return null;
            var signature = labels is null ? handler.Message : GesMessageSignature.JoinSignatureId(handler.Message, labels);
            if (labels is null ? literalNames.Contains(handler.Message) : literals.Contains(signature)) return null;
            if (!inboundByName.TryGetValue(handler.Message, out var messages)) return (labels, signature);
            foreach (var message in messages)
                if (labels is null || (message.IsPartial ? HasEach(message.Signature.Parameters, labels) : message.Signature.SignatureId == signature)) return null;
            return (labels, signature);
        };
    }

    // The texts of all sources, so that a program of many is not searched source by source.
    private static HashSet<string> All(IReadOnlyList<GesExchangeNotes> notes, Func<GesExchangeNotes, HashSet<string>> texts)
    {
        if (notes.Count == 1) return texts(notes[0]);
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach (var note in notes) all.UnionWith(texts(note));
        return all;
    }

    private static Dictionary<string, List<GesImportedMessage>> ByName(List<GesImportedMessage> messages)
    {
        var byName = new Dictionary<string, List<GesImportedMessage>>(StringComparer.Ordinal);
        foreach (var message in messages)
        {
            if (!byName.TryGetValue(message.Signature.Name, out var same)) byName.Add(message.Signature.Name, same = []);
            same.Add(message);
        }

        return byName;
    }

    // Finds the signature of a send that nothing takes.
    private Func<GesExchangeNotes.Sent, string?> SendJudge(IReadOnlyList<GesParsedScript> modules)
    {
        var outbound = new List<GesImportedMessage>(_imports.Messages(false));
        var receivers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var message in outbound)
        {
            _takers.Add(message.Signature.Name, message.IsByName ? null : message.Signature.Parameters);
            if (message.IsByName) receivers.Add(message.Signature.Name);
        }

        foreach (var module in modules)
            foreach (var handler in module.Handlers)
            {
                if (handler.DispatchKind == GesEventHandlerDispatchKind.ChangeRequest || GesSystemEndpoints.IsSystemEndpointName(handler.Message)) continue;
                var labels = handler.DispatchKind == GesEventHandlerDispatchKind.ExactSignature ? handler.SignatureLabels : null;
                if (receivers.Add(labels is null ? handler.Message : GesMessageSignature.JoinSignatureId(handler.Message, labels))) _takers.Add(handler.Message, labels);
            }

        var outboundByName = ByName(outbound);
        return send =>
        {
            var signature = GesMessageSignature.JoinSignatureId(send.Name, send.Labels);
            if (receivers.Contains(send.Name) || receivers.Contains(signature)) return null;
            if (!outboundByName.TryGetValue(send.Name, out var messages)) return signature;
            foreach (var message in messages)
                if (GesSchemaLabels.Completes(message.Schema, send.Labels)) return null;
            return signature;
        };
    }

    // Reports the extension calls of the sources that no imported declaration has.
    internal sealed class CallJudge
    {
        private readonly GesImportResolver _imports;
        private readonly HashSet<string> _declared = new(StringComparer.Ordinal);
        private readonly Candidates _candidates;

        internal CallJudge(GesImportResolver imports)
        {
            _imports = imports;
            _candidates = new Candidates(imports, "imported", " A schema declares it, and an import brings it.");
            foreach (var reference in imports.Extensions())
            {
                if (!_declared.Add(reference.SignatureId)) continue;
                var path = reference.ExtensionName + "." + reference.FunctionName;
                _candidates.Add(path, reference.ArgumentLabels, ":");
            }
        }

        internal void Report(GesParsedScript module, GesExchangeNotes notes, GesFindings findings)
        {
            foreach (var (extensionName, functionName, labels, node) in notes.Calls)
            {
                var path = extensionName + "." + functionName;
                var signature = GesMessageSignature.JoinSignatureId(path, labels);
                if (_declared.Contains(signature) || !CanBeDeclared(path, labels)) continue;
                findings.Add(module, $"No declaration has the extension :{Text(path, labels)}.", signature, GesDiagnosticSymbolKind.Function, GesDiagnosticCodes.ValidateUndeclaredExtension, node, GesMissing.Extension, path,
                    () => _candidates.Suggestion(path, labels, _imports.OpenExtension(extensionName, functionName), ":" + path, "." + functionName));
            }
        }

        // A name or label no declaration can have, or a repeated label, is an error of its own.
        private static bool CanBeDeclared(string path, IReadOnlyList<string> labels)
        {
            if (!GesText.IsExtensionNamespace(path)) return false;
            for (var index = 0; index < labels.Count; index++)
            {
                if (labels[index] == GesMessageSignature.UnlabeledParameterName) continue;
                if (!GesText.IsCallableName(labels[index])) return false;
                for (var other = 0; other < index; other++)
                    if (labels[other] == labels[index]) return false;
            }

            return true;
        }
    }

    private static bool HasEach(IReadOnlyList<string> labels, IReadOnlyList<string> wanted)
    {
        foreach (var label in wanted)
        {
            var found = false;
            for (var index = 0; index < labels.Count && !found; index++) found = labels[index] == label;
            if (!found) return false;
        }

        return true;
    }

    private static string Text(string name, IReadOnlyList<string>? labels) => labels is null ? name : $"{name}({string.Join(", ", labels)})";

    // What the findings of one kind may suggest, with the words for what only its import lacks and the sentence for the way out.
    private sealed class Candidates(GesImportResolver imports, string missing, string wayOut)
    {
        private readonly List<Candidate> _all = [];
        private readonly HashSet<string> _known = new(StringComparer.Ordinal);
        private readonly List<string> _names = [];

        internal void Add(string name, IReadOnlyList<string>? labels, string prefix = "")
        {
            _all.Add(new Candidate(name, labels, prefix + Text(name, labels)));
            if (_known.Add(name)) _names.Add(name);
        }

        // The second sentence of a finding. A known declaration of the name comes first; then one that only its import lacks, whose
        // module is `open`; then one whose path ends alike, for extensions; then the closest name; and then the way out.
        internal string Suggestion(string name, IReadOnlyList<string>? labels, string? open, string openText, string? ending = null)
        {
            var isKnown = _known.Contains(name);
            if (!isKnown && open is not null) return NotImported(open, openText, missing);
            string? closest = null;
            if (_all.Count > 0 && imports.MaySearch())
            {
                if (isKnown) closest = Best(labels, _all, candidate => candidate.Name == name);
                else if (ending is not null) closest = Best(labels, _all, candidate => candidate.Name.EndsWith(ending, StringComparison.Ordinal));
                if (closest is null && GesNameDistance.Closest(name, _names) is { } other) closest = Best(labels, _all, candidate => candidate.Name == other);
            }

            return closest is null ? wayOut : $" The closest is {closest}.";
        }
    }

    // The sentence for what only its import lacks, whose module is `open`.
    internal static string NotImported(string open, string openText, string missing) => $" {(open.Length == 0 ? "The schemas declare" : open + " declares")} {openText}, but it is not {missing}.";

    // The first of the candidates whose labels need the fewest changes.
    private static string? Best(IReadOnlyList<string>? labels, List<Candidate> candidates, Predicate<Candidate> isMeant)
    {
        string? best = null;
        var fewest = int.MaxValue;
        foreach (var candidate in candidates)
        {
            if (!isMeant(candidate)) continue;
            var changes = labels is null || candidate.Labels is null ? 0 : Changes(labels, candidate.Labels);
            if (changes >= fewest) continue;
            fewest = changes;
            best = candidate.Text;
        }

        return best;
    }

    // The fewest single insertions, removals and replacements that turn one list of labels into the other.
    private static int Changes(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        var row = new int[right.Count + 1];
        for (var index = 0; index < row.Length; index++) row[index] = index;
        for (var i = 1; i <= left.Count; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j < row.Length; j++)
            {
                var replaced = diagonal + (left[i - 1] == right[j - 1] ? 0 : 1);
                diagonal = row[j];
                row[j] = Math.Min(replaced, Math.Min(row[j - 1], row[j]) + 1);
            }
        }

        return row[^1];
    }
}
