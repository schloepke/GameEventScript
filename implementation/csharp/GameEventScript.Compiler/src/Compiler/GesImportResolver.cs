// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesDiagnosticCodes;
using Direction = GameEventScript.Syntax.GesImportDirection;
using ItemKind = GameEventScript.Syntax.GesImportItemKind;

namespace GameEventScript.Compiler;

// How the host delivers an imported message, or that it takes one with any arguments, as its import writes it.
internal sealed record GesImportForm(bool IsPartial, IReadOnlyList<string> Leading, bool IsByName)
{
    internal static readonly GesImportForm None = new(false, [], false);

    internal bool IsWritten => IsPartial || Leading.Count > 0 || IsByName;

    // Whether both can hold for one message. One import `by name` and one without do: the message is taken by name then.
    internal bool Matches(GesImportForm other)
    {
        if (IsPartial != other.IsPartial || Leading.Count != other.Leading.Count) return false;
        for (var index = 0; index < Leading.Count; index++)
            if (!string.Equals(Leading[index], other.Leading[index], StringComparison.Ordinal)) return false;
        return true;
    }
}

// What a list of imports brings, or what is open to scripts. Everything stands under its declaration, so the names of an import
// play no part here. A type keeps the place of the first import that brought it.
internal sealed class GesImportReach
{
    internal Dictionary<GesSchema, GesSourceLocation> Schemas { get; } = [];

    internal Dictionary<GesResolvedExternal, GesSourceLocation> Externals { get; } = [];

    internal HashSet<GesHandleType> Handles { get; } = [];

    internal HashSet<GesExtensionDeclaration> Extensions { get; } = [];

    internal Dictionary<GesSchema, GesImportForm> Inbound { get; } = [];

    internal Dictionary<GesSchema, GesImportForm> Outbound { get; } = [];

    internal Dictionary<GesSchema, GesImportForm> Messages(bool inbound) => inbound ? Inbound : Outbound;
}

// Resolves the imports of a compilation against its one schema set and, for a name the set does not have, the modules of GES
// (specs/Language.md#imports): first what the host opens, then its standard imports, then those of the sources. The result are tables
// for the validator; only handle types, the fields of schema types and the names of external types reach lowering.
internal sealed class GesImportResolver
{
    // A text of a host list with its position in the list, from one.
    internal readonly record struct HostImport(GesImportSyntax Syntax, int Line);

    // How often a compilation looks for the closest name, in report order: each time compares a name with all others, so without a limit the
    // work would grow with the square of a source full of unknown names.
    private const int MaximumSearches = 100;

    internal const string ImportsSource = "imports";
    internal const string OpenSource = "open";

    private enum Side : byte
    {
        Open,
        Standard,
        Script
    }

    private readonly GesSchemaSet? _set;
    // A second set, whose messages a tool exchanges with every script, or null.
    private readonly GesSchemaSet? _hostSet;
    private readonly GesFindings _findings;
    // Whether the host gives a list of what is open, which replaces what the sets of imports say, and whether any list decides: a set
    // among the standard imports closes whatever it does not open.
    private readonly bool _isOpenFinal;
    private bool _hasOpenList;
    private readonly (bool Open, bool Standard) _unread;
    private int _searches;

    // The side and place of the import being resolved.
    private Side _side;
    private string _sourceName = string.Empty;
    private string _moduleName = string.Empty;
    private uint? _sourceId;
    private int _line;
    // The position of the host's text in both lists; an import of a source has none.
    private int _rank = GesFindings.NoRank;
    private readonly int _openCount;

    // The import being resolved and the item of it, or none for a word that belongs to the whole import.
    private GesImportSyntax? _import;
    private GesImportItem? _item;

    // The rank of the host's text behind the place of an imported type.
    private readonly Dictionary<GesSourceLocation, int> _ranks = [];

    // The named sets of imports taken so far, by what they were taken for, and the errors reported in them, since a set may be reached
    // several times.
    private readonly HashSet<(GesImportSet Set, bool IsOpen)> _taken = [];
    private readonly HashSet<(string Code, GesSourceLocation Place)> _reported = [];

    private GesImportResolver(GesSchemaSet? set, GesSchemaSet? hostSet, int? openCount, GesFindings findings, (bool Open, bool Standard) unread)
    {
        _unread = unread;
        _openCount = openCount ?? 0;
        _set = set;
        _hostSet = hostSet;
        _isOpenFinal = _hasOpenList = openCount is not null;
        _findings = findings;
    }

    internal GesImportReach Imported { get; } = new();

    // What the host or a set of imports opens; meaningless without either, when everything is open.
    internal GesImportReach Opened { get; } = new();

    // Whether everything the set and GES declare is open to scripts.
    internal bool OpensEverything => !_hasOpenList;

    // Whether one more finding may look for the closest name.
    internal bool MaySearch() => _searches < MaximumSearches && ++_searches > 0;

    // `openCount` is the number of texts in the list of what is open, null without that list. `unread` says which lists of the host have a
    // text with a syntax error, which is not among their imports.
    internal static GesImportResolver Resolve(GesSchemaSet? set, GesSchemaSet? hostSet, int? openCount, IReadOnlyList<HostImport> open, IReadOnlyList<HostImport> standard,
        IReadOnlyList<(string SourceName, string ModuleName, IReadOnlyList<GesImportSyntax> Imports)> sources, GesFindings findings, (bool Open, bool Standard) unread)
    {
        var resolver = new GesImportResolver(set, hostSet, openCount, findings, unread);
        foreach (var import in open) resolver.ResolveHost(Side.Open, OpenSource, import, resolver.Opened);
        foreach (var import in standard) resolver.ResolveHost(Side.Standard, ImportsSource, import, resolver.Imported);
        resolver._side = Side.Script;
        resolver._line = 0;
        resolver._rank = GesFindings.NoRank;
        for (var index = 0; index < sources.Count; index++)
        {
            resolver._sourceName = sources[index].SourceName;
            resolver._moduleName = sources[index].ModuleName;
            resolver._sourceId = (uint)index;
            foreach (var import in sources[index].Imports) resolver.Resolve(import, resolver.Imported);
        }

        return resolver;
    }

    // The imported handle types in the order of the set, each followed by its roots, whatever the order of the imports, so that the same
    // types give the same bytes.
    internal IReadOnlyDictionary<string, GesHandleType> HandleTypes()
    {
        var result = new Dictionary<string, GesHandleType>(StringComparer.Ordinal);
        if (Imported.Handles.Count == 0) return result;
        foreach (var type in _set!.HandleTypes)
            for (var current = type; current is not null; current = current.Root)
                if (Imported.Handles.Contains(current)) result.TryAdd(current.Name, current);
        return result;
    }

    // The imported schemas in the order of the set.
    internal IReadOnlyList<GesSchema> Schemas()
    {
        if (Imported.Schemas.Count == 0) return [];
        var result = new List<GesSchema>(Imported.Schemas.Count);
        foreach (var schema in _set!.Schemas)
            if (Imported.Schemas.ContainsKey(schema)) result.Add(schema);
        return result;
    }

    // The place of the first import that brought the imported schema of this name.
    internal GesSourceLocation PlaceOf(string typeName) => Imported.Schemas[_set!.ImportableType(typeName).Schema!];

    // The sets an import looks in, the project's before the modules of GES. Those are read only when a caller goes on to them.
    private IEnumerable<GesSchemaSet> Sets()
    {
        foreach (var set in MessageSets()) yield return set;
        yield return GesSchemaLibrary.Set;
    }

    // The sets that declare messages. The modules of the compiler have none.
    private IEnumerable<GesSchemaSet> MessageSets()
    {
        if (_set is not null) yield return _set;
        if (_hostSet is not null) yield return _hostSet;
    }

    // The first message of this name, from a module if one is given.
    private GesSchema? FindMessage(string name, string? from = null)
    {
        foreach (var set in MessageSets())
            if (set.FindMessage(name) is { } message && IsFrom(message.Module, from)) return message;
        return null;
    }

    // The imported external types in the order of the set, then those of GES, each with the place of the import that brought it.
    internal IEnumerable<(GesResolvedExternal Type, bool IsShipped, GesSourceLocation Place)> Externals()
    {
        var left = Imported.Externals.Count;
        if (left == 0) yield break;
        foreach (var set in Sets())
            foreach (var external in set.Externals)
            {
                if (!Imported.Externals.TryGetValue(external, out var place)) continue;
                yield return (external, set != _set, place);
                if (--left == 0) yield break;
            }
    }

    // What is imported of a kind, in the order of the set.
    internal IEnumerable<GesImportedMessage> Messages(bool inbound)
    {
        var messages = Imported.Messages(inbound);
        if (messages.Count == 0) yield break;
        foreach (var set in MessageSets())
            foreach (var schema in set.Schemas)
                if (messages.TryGetValue(schema, out var form)) yield return new GesImportedMessage(schema, form.IsPartial, form.Leading, form.IsByName);
    }

    internal IEnumerable<GesExtensionReference> Extensions()
    {
        foreach (var extension in ImportedExtensions()) yield return extension.Reference;
    }

    private IEnumerable<GesExtensionDeclaration> ImportedExtensions()
    {
        var left = Imported.Extensions.Count;
        if (left == 0) yield break;
        foreach (var set in Sets())
            foreach (var extension in set.Extensions)
            {
                if (!Imported.Extensions.Contains(extension)) continue;
                yield return extension;
                if (--left == 0) yield break;
            }
    }

    // The module of a message of exactly this name that a script may import in a direction, empty for one of a source without a
    // module, or null. A set that stands for its messages is none.
    internal string? OpenMessage(string name, bool inbound)
    {
        foreach (var set in MessageSets())
            if (set.FindMessage(name) is { } message && (message.Kind != GesSchemaKind.Messages || message.Fields.Count > 0) && IsVisible(message, inbound ? Direction.Inbound : Direction.Outbound)) return message.Module;
        return null;
    }

    // The same for the extension functions of a namespace.
    internal string? OpenExtension(string extensionName, string functionName)
    {
        foreach (var set in Sets())
            foreach (var extension in set.Extensions)
                if (extension.Name == functionName && extension.Namespace == extensionName && IsVisible(extension)) return extension.Module;
        return null;
    }

    // The same for a type of this name, for a constructor call only an external type.
    internal string? OpenType(string name, bool isConstructor)
    {
        foreach (var set in Sets())
            if (set.FindExternal(name) is { } external ? IsVisible(external) : !isConstructor && set.ImportableType(name).Schema is { } schema && IsVisible(schema)) return set.TypeModule(name);
        return null;
    }

    internal GesImports Describe()
    {
        var handles = new List<GesHandleType>(Imported.Handles.Count);
        if (Imported.Handles.Count > 0)
            foreach (var type in _set!.HandleTypes)
                if (Imported.Handles.Contains(type)) handles.Add(type);
        var externals = new List<GesExternalDeclaration>(Imported.Externals.Count);
        foreach (var (external, _, _) in Externals()) externals.Add(external.Public);
        return new GesImports(Schemas(), externals, handles, [.. ImportedExtensions()], [.. Messages(true)], [.. Messages(false)]);
    }

    // What one item brings.
    private sealed class Brought
    {
        internal HashSet<GesSchema> Schemas { get; } = [];

        internal HashSet<GesResolvedExternal> Externals { get; } = [];

        internal List<GesHandleType> Handles { get; } = [];

        internal List<GesExtensionDeclaration> Extensions { get; } = [];

        internal List<GesSchema> Messages { get; } = [];

        internal bool IsEmpty => Schemas.Count == 0 && Externals.Count == 0 && Handles.Count == 0 && Extensions.Count == 0 && Messages.Count == 0;

        internal void Add(GesHandleType type)
        {
            for (var current = type; current is not null; current = current.Root)
            {
                if (Handles.Contains(current)) continue;
                Handles.Add(current);
                AddTypes(current, Schemas);
            }
        }

        // Adds an external type with every external type and schema that its fields and constructors reach. A schema reaches no external type.
        internal void Add(GesResolvedExternal external)
        {
            var pending = new Stack<GesResolvedExternal>();
            var schemas = new Stack<GesResolvedDeclaration>();
            pending.Push(external);
            while (pending.Count > 0)
            {
                var type = pending.Pop();
                if (!Externals.Add(type)) continue;
                Reach(type.Fields, schemas, pending);
                foreach (var arguments in type.Constructors) Reach(arguments, schemas, pending);
            }

            AddReached(schemas, Schemas);
        }

        // A message set stands for its members, and one with parameters for the envelope message that carries them.
        internal void AddMessage(GesSchema schema)
        {
            if (schema.Kind == GesSchemaKind.Messages && schema.Fields.Count == 0)
                foreach (var member in schema.Members) AddMessage(member);
            else if (!Messages.Contains(schema)) Messages.Add(schema);
        }
    }

    private static void AddTypes(GesHandleType type, HashSet<GesSchema> schemas)
    {
        if (type.IsInternal || type.Resolved.State is not { } state) return;
        AddReached(state.Public, schemas);
        foreach (var projection in type.Projections) AddReached(projection, schemas);
    }

    // Adds a schema with every schema its fields reach, the details of failures included.
    private static void AddReached(GesSchema schema, HashSet<GesSchema> schemas)
    {
        var pending = new Stack<GesResolvedDeclaration>();
        pending.Push(schema.Declaration);
        AddReached(pending, schemas);
    }

    private static void AddReached(Stack<GesResolvedDeclaration> pending, HashSet<GesSchema> schemas)
    {
        while (pending.Count > 0)
        {
            var declaration = pending.Pop();
            if (declaration.Kind != GesSchemaKind.Schema || declaration.Abstract || !schemas.Add(declaration.Public)) continue;
            Reach(declaration.Fields, pending, null);
        }
    }

    private static void Reach(GesResolvedField[] fields, Stack<GesResolvedDeclaration> pending, Stack<GesResolvedExternal>? externals)
    {
        foreach (var field in fields)
            foreach (var alternative in field.Alternatives) Reach(alternative, pending, externals);
    }

    private static void Reach(GesResolvedType type, Stack<GesResolvedDeclaration> pending, Stack<GesResolvedExternal>? externals)
    {
        if (type is { Kind: GesSchemaTypeKind.Reference or GesSchemaTypeKind.Failure, Reference: { } reference }) pending.Push(reference);
        else if (type.External is { } external) externals!.Push(external);
        foreach (var alternative in type.Element ?? []) Reach(alternative, pending, externals);
    }

    private void ResolveHost(Side side, string sourceName, HostImport import, GesImportReach target)
    {
        _side = side;
        _sourceName = sourceName;
        _moduleName = string.Empty;
        _sourceId = null;
        _line = import.Line;
        _rank = RankOf(side == Side.Open, import.Line, _openCount);
        Resolve(import.Syntax, target);
    }

    // The position of a text of the host among those of both lists, the one of what is open first.
    internal static int RankOf(bool isOpen, int line, int openCount) => isOpen ? line : openCount + line;

    // The rank of the text of the host that brought the type at this place, or none for an import of a source.
    internal int RankOf(GesSourceLocation place) => _ranks.TryGetValue(place, out var rank) ? rank : GesFindings.NoRank;

    private void Resolve(GesImportSyntax import, GesImportReach target)
    {
        _import = import;
        _item = null;
        if (import.Direction != Direction.Inbound && (import.Partial ?? import.LeadingWord) is { } word)
        {
            Fail(ValidateInvalidImport, word, GesDiagnosticSymbolKind.GlobalDefinition, $"'{word.Text}' says how the host delivers a message and stands only in an inbound import.");
            return;
        }

        if (import.Direction != Direction.Outbound && import.ByName is { } byName)
        {
            Fail(ValidateInvalidImport, byName, GesDiagnosticSymbolKind.GlobalDefinition, "'by name' says that the host takes a message with any arguments and stands only in an outbound import.");
            return;
        }

        var form = GesImportForm.None;
        if (import.Partial is not null || import.Leading is not null || import.ByName is not null)
        {
            var labels = new List<string>();
            foreach (var label in import.Leading ?? [])
            {
                if (labels.Contains(label.Text))
                {
                    Fail(ValidateInvalidImport, label, GesDiagnosticSymbolKind.Variable, $"The argument '{label.Text}' leads the message twice.");
                    return;
                }

                labels.Add(label.Text);
            }

            form = new GesImportForm(import.Partial is not null, labels, import.ByName is not null);
        }

        if (_set is not null && import.Origin is { } origin && SetOf(origin.Text) is null)
        {
            Fail(ValidateUnknownImport, origin, GesDiagnosticSymbolKind.GlobalDefinition, $"The schemas have no module {origin.Text}.", () => Closest(origin.Text, ItemKind.Module, import.Direction, null));
            return;
        }

        foreach (var item in import.Items)
        {
            (_import, _item) = (import, item);
            ResolveItem(import, item, form, target);
        }
    }

    private void ResolveItem(GesImportSyntax import, GesImportItem item, GesImportForm form, GesImportReach target)
    {
        if (item.Kind == ItemKind.Message && ImportSet(item.Name) is { } importSet)
        {
            ResolveSet(import, item, importSet, target);
            return;
        }

        if (item.Kind == ItemKind.Message && import.Direction == Direction.None)
        {
            Fail(ValidateInvalidImport, item, $"A message is imported with its direction: 'inbound {item.Name}' or 'outbound {item.Name}'.", () => ClosestSet(item.Name));
            return;
        }

        if (item.Kind != ItemKind.Message && import.Direction != Direction.None)
        {
            Fail(ValidateInvalidImport, item, $"A direction stands only before message names, not before '{item.Place.Text}'.");
            return;
        }

        var from = import.Origin?.Text;
        var brought = new Brought();
        string? otherKind = null;
        switch (item.Kind)
        {
            case ItemKind.Module:
                if (SetOf(item.Name) is not { } owner) break;
                foreach (var schema in owner.Schemas)
                    if (schema.Module == item.Name && schema.Kind == GesSchemaKind.Schema && !schema.IsAbstract) AddReached(schema, brought.Schemas);
                foreach (var external in owner.Externals)
                    if (external.Scope.Module == item.Name) brought.Add(external);
                foreach (var type in owner.HandleTypes)
                    if (type.Module == item.Name) brought.Add(type);
                foreach (var extension in owner.Extensions)
                    if (extension.Module == item.Name) brought.Extensions.Add(extension);
                if (!brought.IsEmpty) break;
                if (IsClosed(VisibleNames(ItemKind.Module, import.Direction, null).Contains(item.Name)))
                {
                    FailNotOpen(import, item);
                    return;
                }

                Fail(ValidateInvalidImport, item, HasMessages(owner, item.Name)
                    ? $"The module {item.Name} has only messages, which an import names with their direction: 'inbound ...' or 'outbound ...'."
                    : $"The module {item.Name} declares nothing that an import brings.");
                return;
            case ItemKind.Message:
                if (FindMessage(item.Name, from) is { } message) brought.AddMessage(message);
                break;
            case ItemKind.Type:
                foreach (var set in Sets())
                {
                    if (!IsFrom(set.TypeModule(item.Name), from)) continue;
                    if (set.FindExternal(item.Name) is { } external) brought.Add(external);
                    else if (set.ImportableType(item.Name) is var (found, other) && found is not null) AddReached(found, brought.Schemas);
                    else otherKind = other;
                    break;
                }

                break;
            case ItemKind.Handle:
                if (_set?.FindHandle(item.Name)?.Public is { } handle && IsFrom(handle.Module, from)) brought.Add(handle);
                break;
            default:
                foreach (var set in Sets())
                {
                    foreach (var extension in set.Extensions)
                        if (extension.Namespace == item.Name && IsFrom(extension.Module, from)) brought.Extensions.Add(extension);
                    if (brought.Extensions.Count > 0) break;
                }

                break;
        }

        if (brought.IsEmpty && otherKind is null)
        {
            FailUnknown(import, item);
            return;
        }

        if (IsClosed(otherKind is null && IsVisible(brought, import.Direction)))
        {
            FailNotOpen(import, item);
            return;
        }

        if (otherKind is not null)
        {
            Fail(ValidateInvalidImport, item, $"'{item.Place.Text}' is {otherKind}, which no import brings.");
            return;
        }

        var inbound = import.Direction == Direction.Inbound;
        var messages = new List<(GesSchema Schema, GesImportForm Form)>(brought.Messages.Count);
        foreach (var message in brought.Messages)
        {
            var labels = GesImportedMessage.Labels(message);
            foreach (var label in form.Leading)
            {
                if (!labels.Contains(label)) continue;
                Fail(ValidateInvalidImport, item, $"The message {message.Name} declares the argument '{label}' itself, so it cannot lead it.");
                return;
            }

            var effective = form;
            if (_side == Side.Script && _hasOpenList && Opened.Messages(inbound).TryGetValue(message, out var opened) && opened.IsWritten)
            {
                if (form.IsWritten && !form.Matches(opened))
                {
                    Fail(ValidateConflictingImport, item, $"The host opens the message {message.Name} as '{GesImportedMessage.Text(inbound, message.Name, opened.IsPartial, opened.Leading, opened.IsByName)}'.");
                    return;
                }

                effective = opened;
            }

            if (target.Messages(inbound).TryGetValue(message, out var known) && !known.Matches(effective))
            {
                Fail(ValidateConflictingImport, item, $"The message {message.Name} is imported as '{GesImportedMessage.Text(inbound, message.Name, known.IsPartial, known.Leading, known.IsByName)}' already.");
                return;
            }

            messages.Add((message, effective));
        }

        var place = Location(item.Place);
        if (_rank != GesFindings.NoRank && brought.Schemas.Count + brought.Externals.Count > 0) _ranks.TryAdd(place, _rank);
        foreach (var schema in brought.Schemas) target.Schemas.TryAdd(schema, place);
        foreach (var external in brought.Externals) target.Externals.TryAdd(external, place);
        foreach (var type in brought.Handles) target.Handles.Add(type);
        foreach (var extension in brought.Extensions) target.Extensions.Add(extension);
        foreach (var (schema, effective) in messages)
            if (!target.Messages(inbound).TryAdd(schema, effective) && effective.IsByName) target.Messages(inbound)[schema] = effective;
    }

    // The set of imports of this name, or null; for a script's import only one that the host has named, or any when nothing is closed.
    private GesImportSet? ImportSet(string name)
    {
        foreach (var set in Sets())
            if (set.FindImportSet(name) is { } found) return SeesEverything || _taken.Contains((found, false)) || _taken.Contains((found, true)) ? found : null;
        return null;
    }

    // For a name of the host that is no message, the closest set of imports.
    private string ClosestSet(string name)
    {
        if (_side == Side.Script || FindMessage(name) is not null || !MaySearch()) return string.Empty;
        var names = new List<string>();
        foreach (var set in Sets())
            foreach (var importSet in set.ImportSets) names.Add(importSet.Name);
        return GesNameDistance.Closest(name, names) is { } closest ? $" The closest set of imports is {closest}." : string.Empty;
    }

    // Takes the entries of a named set in place of its name (specs/Language.md#sets-of-imports). Their errors are located in the schema. What
    // it opens counts only among the standard imports and without a list of the host; in an open list a set stands for what it imports.
    private void ResolveSet(GesImportSyntax import, GesImportItem item, GesImportSet importSet, GesImportReach target)
    {
        if (_side == Side.Script)
        {
            Fail(ValidateInvalidImport, item, "A set of imports is for the host.");
            return;
        }

        if (import.Direction != Direction.None)
        {
            Fail(ValidateInvalidImport, item, $"'{item.Name}' is a set of imports, which has no direction.");
            return;
        }

        if (import.Origin?.Text is { } from && from != importSet.Module)
        {
            Fail(ValidateUnknownImport, item, $"{from} has no set of imports {item.Name}; {(importSet.Module.Length == 0 ? "a source without a module" : importSet.Module)} has it.");
            return;
        }

        var isOpen = _side == Side.Open;
        if (!isOpen) _hasOpenList = true;
        if (!_taken.Add((importSet, isOpen))) return;
        var place = (_side, _sourceName, _moduleName, _sourceId, _line);
        (_sourceName, _moduleName, _sourceId, _line) = (importSet.SourceName, importSet.Module, null, 0);
        foreach (var entry in importSet.Entries)
        {
            if (!entry.IsOpen) Resolve(entry.Import, target);
            else if (!isOpen && !_isOpenFinal)
            {
                _side = Side.Open;
                Resolve(entry.Import, Opened);
                _side = Side.Standard;
            }
        }

        (_side, _sourceName, _moduleName, _sourceId, _line) = place;
    }

    private static bool IsFrom(string? module, string? from) => module is not null && (from is null || module == from);

    // The first set with a module of this name, or null.
    private GesSchemaSet? SetOf(string module)
    {
        foreach (var set in Sets())
            foreach (var name in set.Modules)
                if (name == module) return set;
        return null;
    }

    private static bool HasMessages(GesSchemaSet set, string module)
    {
        foreach (var schema in set.Schemas)
            if (schema.Kind != GesSchemaKind.Schema && schema.Module == module) return true;
        return false;
    }

    // Whether an import of a script names something the host does not open; its own lists are not bound by that.
    private bool IsClosed(bool isVisible) => _side == Side.Script && _hasOpenList && !isVisible;

    // Whether a declaration is open to scripts or imported by the host. Only these may appear in the diagnostic of a script's import.
    private bool SeesEverything => _side != Side.Script || !_hasOpenList;

    private bool IsVisible(GesSchema schema) => SeesEverything || Opened.Schemas.ContainsKey(schema) || Imported.Schemas.ContainsKey(schema);

    private bool IsVisible(GesResolvedExternal external) => SeesEverything || Opened.Externals.ContainsKey(external) || Imported.Externals.ContainsKey(external);

    private bool IsVisible(GesHandleType type) => SeesEverything || Opened.Handles.Contains(type) || Imported.Handles.Contains(type);

    private bool IsVisible(GesExtensionDeclaration extension) => SeesEverything || Opened.Extensions.Contains(extension) || Imported.Extensions.Contains(extension);

    private bool IsVisible(GesSchema message, Direction direction)
    {
        if (SeesEverything) return true;
        if (message.Kind == GesSchemaKind.Messages && message.Fields.Count == 0)
        {
            foreach (var member in message.Members)
                if (!IsVisible(member, direction)) return false;
            return true;
        }

        return direction != Direction.Outbound && (Opened.Inbound.ContainsKey(message) || Imported.Inbound.ContainsKey(message)) ||
               direction != Direction.Inbound && (Opened.Outbound.ContainsKey(message) || Imported.Outbound.ContainsKey(message));
    }

    private bool IsVisible(Brought brought, Direction direction)
    {
        foreach (var schema in brought.Schemas)
            if (!IsVisible(schema)) return false;
        foreach (var external in brought.Externals)
            if (!IsVisible(external)) return false;
        foreach (var type in brought.Handles)
            if (!IsVisible(type)) return false;
        foreach (var extension in brought.Extensions)
            if (!IsVisible(extension)) return false;
        foreach (var message in brought.Messages)
            if (!IsVisible(message, direction)) return false;
        return true;
    }

    // The visible names of a kind in the order of the set, then of GES's modules, those of one module when it is given.
    private List<string> VisibleNames(ItemKind kind, Direction direction, string? from)
    {
        var names = new List<string>();
        foreach (var set in Sets())
        {
            if (kind == ItemKind.Module && SeesEverything)
            {
                names.AddRange(set.Modules);
                continue;
            }

            foreach (var schema in set.Schemas)
            {
                var isMessage = schema.Kind != GesSchemaKind.Schema;
                if (kind == ItemKind.Module || kind == (isMessage ? ItemKind.Message : ItemKind.Type))
                    Note(schema.Name, schema.Module, !schema.IsAbstract && (isMessage ? IsVisible(schema, direction) : IsVisible(schema)));
            }

            if (kind is ItemKind.Module or ItemKind.Type)
                foreach (var external in set.Externals) Note(external.Syntax.Name, external.Scope.Module, IsVisible(external));
            if (kind is ItemKind.Module or ItemKind.Handle)
                foreach (var type in set.HandleTypes) Note(type.Name, type.Module, IsVisible(type));
            if (kind is ItemKind.Module or ItemKind.Extension)
                foreach (var extension in set.Extensions) Note(extension.Namespace, extension.Module, IsVisible(extension));
        }

        return names;

        void Note(string name, string module, bool isVisible)
        {
            if (!isVisible || from is not null && module != from) return;
            var noted = kind == ItemKind.Module ? module : name;
            if (noted.Length > 0 && !names.Contains(noted)) names.Add(noted);
        }
    }

    private string Closest(string name, ItemKind kind, Direction direction, string? from)
        => MaySearch() && GesNameDistance.Closest(name, VisibleNames(kind, direction, from)) is { } closest ? $" The closest is {Written(kind, closest)}." : string.Empty;

    private static string Written(ItemKind kind, string name) => kind switch
    {
        ItemKind.Type or ItemKind.Extension => ":" + name,
        ItemKind.Handle => "@" + name,
        _ => name
    };

    private static string Noun(ItemKind kind) => kind switch
    {
        ItemKind.Module => "module",
        ItemKind.Message => "message",
        ItemKind.Type => "type",
        ItemKind.Handle => "handle type",
        _ => "extension namespace"
    };

    private void FailUnknown(GesImportSyntax import, GesImportItem item)
    {
        var missing = $"no {Noun(item.Kind)} {item.Place.Text}";
        if (import.Origin is not { } origin || _set is null && SetOf(origin.Text) is null)
        {
            var start = _set is null ? $"No schemas are given that '{item.Place.Text}' could be imported from." : $"The schemas have {missing}.";
            Fail(ValidateUnknownImport, item, start, import.Origin is null ? () => Closest(item.Name, item.Kind, import.Direction, null) : null);
            return;
        }

        var elsewhere = VisibleModule(item, import.Direction);
        if (elsewhere is null) Fail(ValidateUnknownImport, item, $"{origin.Text} has {missing}.", () => Closest(item.Name, item.Kind, import.Direction, origin.Text));
        else Fail(ValidateUnknownImport, item, elsewhere.Length == 0 ? $"{origin.Text} has {missing}; a source without a module has it."
            : $"{origin.Text} has {missing}; {elsewhere} has it.");
    }

    // The module of a visible declaration with this name, empty for one of a source without a module, or null.
    private string? VisibleModule(GesImportItem item, Direction direction)
    {
        switch (item.Kind)
        {
            case ItemKind.Message:
                foreach (var set in MessageSets())
                    if (set.FindMessage(item.Name) is { } message && IsVisible(message, direction)) return message.Module;
                return null;
            case ItemKind.Type:
                return OpenType(item.Name, false);
            case ItemKind.Handle:
                return _set?.FindHandle(item.Name)?.Public is { } type && IsVisible(type) ? type.Module : null;
            default:
                foreach (var set in Sets())
                    foreach (var extension in set.Extensions)
                        if (extension.Namespace == item.Name && IsVisible(extension)) return extension.Module;
                return null;
        }
    }

    private void FailNotOpen(GesImportSyntax import, GesImportItem item)
    {
        var direction = import.Direction switch
        {
            Direction.Inbound => "inbound ",
            Direction.Outbound => "outbound ",
            _ => string.Empty
        };
        Fail(ValidateImportNotOpen, item, $"The host does not open '{direction}{item.Place.Text}' to scripts.");
    }

    private void Fail(string code, GesImportItem item, string message, Func<string>? ending = null)
        => Fail(code, item.Place, item.Kind switch
        {
            ItemKind.Message => GesDiagnosticSymbolKind.Message,
            ItemKind.Type or ItemKind.Handle => GesDiagnosticSymbolKind.Type,
            _ => GesDiagnosticSymbolKind.GlobalDefinition
        }, message, ending);

    // The ending of a text looks for the closest name when all findings are in order. What is visible is the same then, seen from its side.
    private void Fail(string code, GesImportName place, GesDiagnosticSymbolKind symbolKind, string message, Func<string>? ending = null)
    {
        Hide(code);
        // A text of the host that could not be read may open this import, and one of its open list may give it its form.
        if (_side == Side.Script && (code == ValidateImportNotOpen && (_unread.Open || _unread.Standard) || code == ValidateConflictingImport && _unread.Open)) return;
        var location = Location(place);
        // Only the entry of a set has a line of its own among the imports of the host.
        if (_side != Side.Script && _line == 0 && !_reported.Add((code, location))) return;
        var side = _side;
        _findings.Add(new GesDiagnostic(GesDiagnosticPhase.Validate, code, message, place.Text, symbolKind, location, location.ModuleName), _rank, ending: ending is null ? null : () =>
        {
            var current = _side;
            _side = side;
            var text = ending();
            _side = current;
            return text;
        });
    }

    // What the failed import would have brought is missing for a reason that is reported here.
    private void Hide(string code)
    {
        if (_item is { } item) Hide(code, item);
        else
            foreach (var each in _import!.Items) Hide(code, each);
    }

    private void Hide(string code, GesImportItem item)
    {
        var hidden = _findings.Hidden;
        switch (item.Kind)
        {
            // A name without a direction in a list of the host may also be a set of imports, which brings anything.
            case ItemKind.Message when _import!.Direction == Direction.None && _side != Side.Script: hidden.HideImports(); break;
            case ItemKind.Message: hidden.HideMessages(_import!.Direction); break;
            case ItemKind.Module:
                hidden.HideTypes();
                hidden.HideExtensions();
                break;
            // A type brings every type that its fields reach.
            case ItemKind.Type or ItemKind.Handle: hidden.HideTypes(); break;
            // The name may be a misspelling of any other.
            default:
                if (code == ValidateUnknownImport) hidden.HideExtensions();
                else hidden.HideNamespace(item.Name);
                break;
        }
    }

    // In a list of the host the line is the place of the text in the list.
    private GesSourceLocation Location(GesImportName place)
        => new(_sourceName, _line == 0 ? place.Line : _line, place.Column, _line == 0 ? place.EndLine : _line, place.EndColumn, _moduleName.Length == 0 ? "UnknownModule" : _moduleName, _sourceId);
}
