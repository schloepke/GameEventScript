// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Compiler;

// Collects what a validation finds and gives it in its one order (specs/Diagnostics.md#order-of-the-findings), without what another
// error may explain.
internal sealed class GesFindings
{
    // One finding. The rank is the position of its text among those of the host, or none for a finding in a source. The ending of its
    // text is made in the final order, because only the first ones look for what is closest.
    private readonly record struct Finding(GesDiagnostic Diagnostic, int Rank, int Order, GesMissing Missing, string? Name, Func<string>? Ending);

    internal const int NoRank = int.MaxValue;

    private const string Nameless = "UnknownModule";

    private readonly List<Finding> _all = [];

    // What the errors found so far may hide.
    internal GesHiddenNames Hidden { get; } = new();

    // Reports an error of a source at a node, or at the whole source. `missing` says what it did not find, by default its symbol.
    internal void Add(GesParsedScript module, string message, string symbol, GesDiagnosticSymbolKind symbolKind, string code, GesScriptNode? node, GesMissing missing = GesMissing.None, string? name = null, Func<string>? ending = null)
        => Add(Diagnostic(module, message, symbol, symbolKind, code, node), NoRank, missing, name ?? symbol, ending);

    internal void AddWarning(GesParsedScript module, string message, string symbol, GesDiagnosticSymbolKind symbolKind, string code, GesScriptNode? node)
        => Add(GesDiagnosticSeverity.Warning, module, message, symbol, symbolKind, code, node);

    internal void Add(GesDiagnosticSeverity severity, GesParsedScript module, string message, string symbol, GesDiagnosticSymbolKind symbolKind, string code, GesScriptNode? node, GesMissing missing = GesMissing.None, string? name = null, Func<string>? ending = null)
        => Add(Diagnostic(module, message, symbol, symbolKind, code, node) with { Severity = severity }, NoRank, missing, name ?? symbol, ending);

    internal void Add(GesDiagnostic diagnostic, int rank = NoRank, GesMissing missing = GesMissing.None, string? name = null, Func<string>? ending = null)
    {
        // A source without a module is named as its location documents it.
        if (diagnostic.SourceLocation is { ModuleName: "" } location) diagnostic = diagnostic with { SourceLocation = location with { ModuleName = Nameless }, ProgramName = Nameless };
        _all.Add(new Finding(diagnostic, rank, _all.Count, missing, name, ending));
    }

    private static GesDiagnostic Diagnostic(GesParsedScript module, string message, string symbol, GesDiagnosticSymbolKind symbolKind, string code, GesScriptNode? node)
    {
        var location = node?.SourceRange ?? module.SourceRange ?? new GesSourceLocation(module.SourceName, ModuleName: module.ModuleName);
        return new GesDiagnostic(GesDiagnosticPhase.Validate, code, message, string.IsNullOrEmpty(symbol) ? null : symbol, symbolKind, location, module.ModuleName);
    }

    // The findings that no other error may explain, in order.
    internal GesDiagnostic[] Finish()
    {
        _all.RemoveAll(finding => finding.Missing != GesMissing.None && Hidden.Hides(finding.Missing, finding.Name!));
        _all.Sort(Compare);
        var result = new GesDiagnostic[_all.Count];
        for (var index = 0; index < result.Length; index++)
        {
            var (diagnostic, ending) = (_all[index].Diagnostic, _all[index].Ending);
            result[index] = ending is null ? diagnostic : diagnostic with { Message = diagnostic.Message + ending() };
        }

        return result;
    }

    // The texts of the host come first, in the order of its lists, and what one of them names in a schema follows it; then source by source.
    private static int Compare(Finding left, Finding right)
    {
        var order = left.Rank.CompareTo(right.Rank);
        if (order != 0) return order;
        var (a, b) = (left.Diagnostic.SourceLocation, right.Diagnostic.SourceLocation);
        order = left.Rank == NoRank ? Nullable.Compare(a?.SourceId, b?.SourceId) : ComparePlaces(a, b);
        if (order == 0) order = Nullable.Compare(a?.Line, b?.Line);
        if (order == 0) order = Nullable.Compare(a?.Column, b?.Column);
        if (order == 0) order = left.Diagnostic.Severity.CompareTo(right.Diagnostic.Severity);
        if (order == 0) order = left.Diagnostic.Phase.CompareTo(right.Diagnostic.Phase);
        if (order == 0) order = GesText.CompareScalarOrdinal(left.Diagnostic.Code, right.Diagnostic.Code);
        if (order == 0) order = GesText.CompareScalarOrdinal(left.Diagnostic.Symbol ?? string.Empty, right.Diagnostic.Symbol ?? string.Empty);
        return order != 0 ? order : left.Order.CompareTo(right.Order);
    }

    private static int ComparePlaces(GesSourceLocation? left, GesSourceLocation? right)
    {
        var (isSchema, isOtherSchema) = (IsSchema(left), IsSchema(right));
        if (isSchema != isOtherSchema) return isSchema.CompareTo(isOtherSchema);
        return isSchema ? GesText.CompareScalarOrdinal(left!.SourceName ?? string.Empty, right!.SourceName ?? string.Empty) : 0;
    }

    private static bool IsSchema(GesSourceLocation? place) => place?.SourceName is not (null or GesImportResolver.OpenSource or GesImportResolver.ImportsSource);
}
