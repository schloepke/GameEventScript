// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Compiler;

// What the binder notes of one source for the check of what it exchanges with its host: every message and handler literal, every send and every
// extension call, wherever it stands. Noting while binding misses no form of the language, which a walk over the semantic tree could.
internal sealed class GesExchangeNotes
{
    // The names a declaration binds once to a message that stands elsewhere, and those it sends.
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private readonly HashSet<string> _sentNames = new(StringComparer.Ordinal);

    internal HashSet<string> Literals { get; } = new(StringComparer.Ordinal);

    internal HashSet<string> LiteralNames { get; } = new(StringComparer.Ordinal);

    internal List<GesMessageLiteralExpressionNode> Sends { get; } = [];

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

    internal void Call(string extensionName, string functionName, GesArgumentListNode? arguments, GesScriptNode node)
        => Calls.Add((extensionName, functionName, arguments is null ? [GesMessageSignature.UnlabeledParameterName] : Labels(arguments), node));

    // A send of a name is judged with its declaration; any other expression may give a message that stands nowhere.
    internal void Send(GesExpressionNode operand)
    {
        if (operand is GesMessageLiteralExpressionNode message) Sends.Add(message);
        else if (operand is GesIdentifierExpressionNode identifier) _sentNames.Add(identifier.Name);
        else HidesMessages = true;
    }

    internal void AssemblyLine(string opcode, IReadOnlyList<GesExpressionNode> operands)
    {
        if (opcode == "ParseLiteral") HidesMessages = true;
        if (!opcode.StartsWith("Emit", StringComparison.Ordinal) && !opcode.StartsWith("Publish", StringComparison.Ordinal)) return;
        foreach (var operand in operands)
        {
            if (operand is not GesMessageLiteralExpressionNode message) continue;
            Sends.Add(message);
            return;
        }

        HidesMessages = true;
    }

    // A name bound by `let` to a message literal or by `on Name as name`, whose messages are known otherwise.
    internal void Known(string name) => _known.Add(name);

    // A sent name gives a known message when that is the only binding of the name in the whole declaration.
    internal void EndDeclaration(GesSyntaxTree tree, GesSyntaxNode declaration)
    {
        if (_sentNames.Count > 0 && !HidesMessages) HidesMessages = !_sentNames.IsSubsetOf(_known) || BindsOneTwice(tree, declaration);
        _sentNames.Clear();
        _known.Clear();
    }

    private bool BindsOneTwice(GesSyntaxTree tree, GesSyntaxNode declaration)
    {
        var bound = new HashSet<string>(StringComparer.Ordinal);
        for (var index = declaration.FirstToken; index < declaration.EndToken; index++)
            if (Binds(tree.Roles[index]) && _sentNames.Contains(tree.Tokens[index].Text) && !bound.Add(tree.Tokens[index].Text)) return true;
        return false;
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

// The two warnings of imports (specs/Language.md#import-warnings), handlers no message reaches and sends nothing takes, and the error of
// an extension call no imported declaration has (specs/Language.md#undeclared-extensions). A warning is judged only when something of its
// kind is imported, in a program without validation errors; the error always, with the other rules of its source.
internal sealed class GesImportCheck
{
    // Something a warning may suggest. Without labels it takes a message of its name with any.
    private readonly record struct Candidate(string Name, IReadOnlyList<string>? Labels, string Text);

    private readonly record struct Finding(GesScriptNode Node, string Code, GesDiagnosticSymbolKind Kind, string Symbol, string Message, int Order);

    private readonly GesImportResolver _imports;
    private readonly List<Finding> _findings = [];

    private GesImportCheck(GesImportResolver imports) => _imports = imports;

    internal static void Warn(GesImportResolver imports, IReadOnlyList<GesMessageSignature> received, IReadOnlyList<string> taken,
        IReadOnlyList<GesParsedScript> modules, IReadOnlyList<GesExchangeNotes> notes, GesValidationErrors errors)
    {
        var check = new GesImportCheck(imports);
        var handlers = imports.HasInbound ? check.HandlerJudge(received, notes) : null;
        var sends = imports.HasOutbound ? check.SendJudge(taken, modules) : null;
        if (handlers is null && sends is null) return;
        for (var index = 0; index < modules.Count; index++)
        {
            check._findings.Clear();
            if (handlers is not null)
                foreach (var handler in modules[index].Handlers) handlers(handler);
            if (sends is not null)
                foreach (var send in notes[index].Sends) sends(send);
            check._findings.Sort(ByPosition);
            foreach (var finding in check._findings) errors.AddWarning(modules[index], finding.Message, finding.Symbol, finding.Kind, finding.Code, finding.Node);
        }
    }

    // Null when a message may arise that stands nowhere in the sources.
    private Action<GesEventHandlerNode>? HandlerJudge(IReadOnlyList<GesMessageSignature> received, IReadOnlyList<GesExchangeNotes> notes)
    {
        foreach (var note in notes)
            if (note.HidesMessages) return null;
        var inbound = new List<GesImportedMessage>(_imports.Messages(true));
        var candidates = new List<Candidate>();
        foreach (var message in inbound) candidates.Add(new Candidate(message.Signature.Name, message.Signature.Parameters, Text(message.Signature.Name, message.Signature.Parameters)));
        foreach (var signature in received) candidates.Add(new Candidate(signature.Name, signature.Parameters, Text(signature.Name, signature.Parameters)));
        return handler =>
        {
            var labels = handler.DispatchKind == GesEventHandlerDispatchKind.ExactSignature ? handler.SignatureLabels : null;
            if (handler.DispatchKind == GesEventHandlerDispatchKind.ChangeRequest || GameEventScript.Runtime.GesSystemEndpoints.IsSystemEndpointName(handler.Message)) return;
            var signature = labels is null ? handler.Message : GesMessageSignature.JoinSignatureId(handler.Message, labels);
            foreach (var note in notes)
                if (labels is null ? note.LiteralNames.Contains(handler.Message) : note.Literals.Contains(signature)) return;
            foreach (var known in received)
                if (labels is null ? known.Name == handler.Message : known.SignatureId == signature) return;
            foreach (var message in inbound)
                if (message.Signature.Name == handler.Message && (labels is null || (message.IsPartial ? HasEach(message.Signature.Parameters, labels) : message.Signature.SignatureId == signature))) return;
            var text = $"No message reaches the handler {Text(handler.Message, labels)}." +
                       Suggestion(handler.Message, labels, candidates, _imports.OpenMessage(handler.Message, true), handler.Message, "imported inbound");
            Find(handler, GesDiagnosticCodes.ValidateUnreachableHandler, GesDiagnosticSymbolKind.Handler, signature, text);
        };
    }

    private Action<GesMessageLiteralExpressionNode> SendJudge(IReadOnlyList<string> taken, IReadOnlyList<GesParsedScript> modules)
    {
        var outbound = new List<GesImportedMessage>(_imports.Messages(false));
        var candidates = new List<Candidate>();
        foreach (var message in outbound) candidates.Add(new Candidate(message.Signature.Name, message.Signature.Parameters, Text(message.Signature.Name, message.Signature.Parameters)));
        foreach (var name in taken) candidates.Add(new Candidate(name, null, name));
        var receivers = new HashSet<string>(taken, StringComparer.Ordinal);
        foreach (var module in modules)
            foreach (var handler in module.Handlers)
            {
                if (handler.DispatchKind == GesEventHandlerDispatchKind.ChangeRequest || GameEventScript.Runtime.GesSystemEndpoints.IsSystemEndpointName(handler.Message)) continue;
                var labels = handler.DispatchKind == GesEventHandlerDispatchKind.ExactSignature ? handler.SignatureLabels : null;
                if (receivers.Add(labels is null ? handler.Message : GesMessageSignature.JoinSignatureId(handler.Message, labels))) candidates.Add(new Candidate(handler.Message, labels, Text(handler.Message, labels)));
            }

        return send =>
        {
            var labels = new string[send.Arguments.Count];
            for (var index = 0; index < labels.Length; index++) labels[index] = send.Arguments[index].Name;
            var signature = GesMessageSignature.JoinSignatureId(send.Message, labels);
            if (receivers.Contains(send.Message) || receivers.Contains(signature)) return;
            foreach (var message in outbound)
                if (message.Signature.Name == send.Message && GesSchemaValues.CompletesLabels(message.Schema, labels)) return;
            var text = $"Nothing takes the message {Text(send.Message, labels)}." + Suggestion(send.Message, labels, candidates, _imports.OpenMessage(send.Message, false), send.Message, "imported outbound");
            Find(send, GesDiagnosticCodes.ValidateUndeliverableSend, GesDiagnosticSymbolKind.Message, signature, text);
        };
    }

    // Reports the extension calls of the sources that no imported declaration has, by position.
    internal sealed class CallJudge
    {
        private readonly GesImportResolver _imports;
        private readonly HashSet<string> _declared = new(StringComparer.Ordinal);
        private readonly List<Candidate> _candidates = [];

        internal CallJudge(GesImportResolver imports)
        {
            _imports = imports;
            foreach (var reference in imports.Extensions())
            {
                if (!_declared.Add(reference.SignatureId)) continue;
                var path = reference.ExtensionName + "." + reference.FunctionName;
                _candidates.Add(new Candidate(path, reference.ArgumentLabels, ":" + Text(path, reference.ArgumentLabels)));
            }
        }

        internal void Report(GesParsedScript module, GesExchangeNotes notes, GesValidationErrors errors)
        {
            var findings = new List<Finding>();
            foreach (var (extensionName, functionName, labels, node) in notes.Calls)
            {
                var path = extensionName + "." + functionName;
                var signature = GesMessageSignature.JoinSignatureId(path, labels);
                if (_declared.Contains(signature) || !CanBeDeclared(path, labels)) continue;
                var suggestion = Suggestion(path, labels, _candidates, _imports.OpenExtension(extensionName, functionName), ":" + path, "imported", "." + functionName);
                if (suggestion.Length == 0) suggestion = " A schema declares it, and an import brings it.";
                findings.Add(new Finding(node, GesDiagnosticCodes.ValidateUndeclaredExtension, GesDiagnosticSymbolKind.Function, signature, $"No declaration has the extension :{Text(path, labels)}." + suggestion, findings.Count));
            }

            findings.Sort(ByPosition);
            foreach (var finding in findings) errors.Add(module, finding.Message, finding.Symbol, finding.Kind, finding.Code, finding.Node);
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

    private void Find(GesScriptNode node, string code, GesDiagnosticSymbolKind kind, string symbol, string message) => _findings.Add(new Finding(node, code, kind, symbol, message, _findings.Count));

    // By start, then by end, then as found.
    private static int ByPosition(Finding left, Finding right)
    {
        var (a, b) = (left.Node.SourceRange, right.Node.SourceRange);
        var order = Nullable.Compare(a?.Line, b?.Line);
        if (order == 0) order = Nullable.Compare(a?.Column, b?.Column);
        if (order == 0) order = Nullable.Compare(a?.EndLine, b?.EndLine);
        if (order == 0) order = Nullable.Compare(a?.EndColumn, b?.EndColumn);
        return order == 0 ? left.Order.CompareTo(right.Order) : order;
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

    // The second sentence of a finding, or none. A known declaration of the name comes first; then one that only its import lacks,
    // whose module is `open`; then one whose path ends alike, for extensions; then the closest name.
    private static string Suggestion(string name, IReadOnlyList<string>? labels, List<Candidate> candidates, string? open, string openText, string missing, string? ending = null)
    {
        var closest = Best(labels, candidates, candidate => candidate.Name == name);
        if (closest is null && open is not null) return NotImported(open, openText, missing);
        if (closest is null && ending is not null) closest = Best(labels, candidates, candidate => candidate.Name.EndsWith(ending, StringComparison.Ordinal));
        if (closest is null)
        {
            var names = new List<string>(candidates.Count);
            foreach (var candidate in candidates) names.Add(candidate.Name);
            if (GesNameDistance.Closest(name, names) is { } other) closest = Best(labels, candidates, candidate => candidate.Name == other);
        }

        return closest is null ? string.Empty : $" The closest is {closest}.";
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
