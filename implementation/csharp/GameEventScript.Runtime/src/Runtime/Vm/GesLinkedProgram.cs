// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBinaryBindKind;
using static GameEventScript.Api.GesBindingSegment;

namespace GameEventScript.Runtime.Vm;

internal sealed class GesLinkedProgram
{
    internal readonly struct OutboundMessageSignature
    {
        internal OutboundMessageSignature(string name, string[] argumentNames, string signatureId)
        {
            Name = name;
            ArgumentNames = GesReadOnlyArray<string>.FromOwnedArray(argumentNames);
            SignatureId = signatureId;
            IsValid = true;
        }

        internal bool IsValid { get; }
        internal string Name { get; }
        internal IReadOnlyList<string> ArgumentNames { get; }
        internal string SignatureId { get; }
    }

    internal readonly struct Handler(
        GesMessageSignature signature,
        GesTagName[] requiredTags,
        GesTagName[][]? requiredTagAlternatives,
        GesTagName[] excludedTags,
        bool matchArguments,
        ushort entryAddress,
        ushort requiredRegisterCount,
        ushort requiredCallStackDepth,
        ushort[]? resolvedArguments = null)
    {
        internal GesMessageSignature Signature { get; } = signature;
        internal GesTagName[] RequiredTags { get; } = requiredTags;
        internal GesTagName[][]? RequiredTagAlternatives { get; } = requiredTagAlternatives;
        internal GesTagName[] ExcludedTags { get; } = excludedTags;
        internal bool MatchArguments { get; } = matchArguments;
        internal ushort EntryAddress { get; } = entryAddress;
        internal ushort RequiredRegisterCount { get; } = requiredRegisterCount;
        internal ushort RequiredCallStackDepth { get; } = requiredCallStackDepth;
        // The ascending positions of the `resolved` arguments, or null (specs/HostRuntime.md#resolved-arguments).
        internal ushort[]? ResolvedArguments { get; } = resolvedArguments;
    }

    internal IGesProgramProfiler? Profiler { get; set; }

    internal GesLinkedProgram(GameEventScriptProgram program, IGesExtensionRegistry extensionRegistry, IGesExternalTypeRegistry typeRegistry, IReadOnlyDictionary<string, GesHandleBinding>? handleResolvers = null, bool forFunctions = false)
    {
        Program = program ?? throw new ArgumentNullException(nameof(program));
        GesProgramCallGraphValidator.Validate(program);
        ValidateResourceMetadata(program);
        StringPool = BuildStringPool(program.StringConstants);
        StringScalarCounts = BuildStringScalarCountsIfNeeded(StringPool);
        TextConstants = new GesValue[StringPool.Length];
        TagConstants = new GesValue[StringPool.Length];
        for (var i = 0; i < TextConstants.Length; i++)
        {
            TextConstants[i].SetText(StringPool[i], FetchStringScalarCount((ushort)i));
            TagConstants[i].SetTag(StringPool[i]);
        }
        CodeSegmentSize = checked((ushort)program.Code.Length);
        RecordConstructors = BuildIdIndexedBindTable(program, Record);
        ExtensionCallBinds = BuildIdIndexedBindTable(program, ExtensionCall);
        ExternalTypeBinds = BuildIdIndexedBindTable(program, ExternalType);
        OutboundMessageSignatures = BuildOutboundMessageSignatures(program);
        BoundExtensionCalls = BindExtensions(extensionRegistry ?? GesEmptyExtensionRegistry.Instance, forFunctions);
        BoundExternalTypeConstructors = BindExternalTypes(typeRegistry ?? GesEmptyExternalTypeRegistry.Instance, forFunctions);
        HandleResolvers = handleResolvers;
        // A caller without a host runs exported functions only: it has no resolvers and no handlers, and an import it misses matters
        // only to the functions that reach it (RequireImports).
        HandleBindings = forFunctions ? null : BindHandleTypes(handleResolvers);
        Handlers = forFunctions ? [] : BuildHandlers(program);
        ChangeRequestHandlers = forFunctions ? [] : BuildChangeRequestHandlers(program);
        RequiredRegisterCapacity = program.RequiredRegisterCount;
    }

    private GesChangePath?[]? _changePaths;

    // The path of a verb at a nested place (specs/Bytecode.md#transactions), read from its string constant once.
    internal GesChangePath ChangePath(ushort stringIndex)
        => (_changePaths ??= new GesChangePath?[StringPool.Length])[stringIndex] ??= GesChangePath.ParseTemplate(StringPool[stringIndex], out _)!.Value;

    // The constructor of a script record by its type name; null for a type the Program does not construct.
    internal GesBindingSegment.Entry? RecordConstructor(string typeName)
    {
        foreach (var bind in RecordConstructors)
            if (bind.Kind == Record && string.Equals(FetchString(bind.Name), typeName, StringComparison.Ordinal)) return bind;
        return null;
    }

    private HashSet<string>? _recordTypeNames;

    // Whether the Program knows a type name as a Record type: a script record it constructs, the state of an internal store
    // or a schema type the host's handle types reach (specs/Schemas.md#schema-types-in-scripts). An external value never passes a
    // hint, cast or test to such a type, even when its definition has that name.
    internal bool NamesRecordType(string typeName) => (_recordTypeNames ??= RecordTypeNames()).Contains(typeName);

    private HashSet<string> RecordTypeNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var bind in RecordConstructors)
            if (bind.Kind == Record) names.Add(FetchString(bind.Name));
        // The host's handle types: the compiler knows the schema types of every handle type it is given, also of those the
        // Program never names.
        var bindings = new List<GesHandleBinding>();
        if (HandleResolvers is not null) bindings.AddRange(HandleResolvers.Values);
        if (HandleBindings is not null)
            foreach (var binding in HandleBindings.Values)
                if (binding is not null) bindings.Add(binding);
        var pending = new Stack<GesResolvedDeclaration>();
        foreach (var binding in bindings)
        {
            var type = binding.Type;
            if (type.IsInternal)
            {
                names.Add(type.StateName);
                continue;
            }

            if (type.Resolved.State is not { } state) continue;
            pending.Push(state);
            foreach (var projection in type.Projections) pending.Push(projection.Declaration);
        }

        var visited = new HashSet<GesResolvedDeclaration>();
        while (pending.Count > 0)
        {
            var declaration = pending.Pop();
            if (declaration.Kind != GesSchemaKind.Schema || declaration.Abstract || !visited.Add(declaration)) continue;
            names.Add(declaration.Name);
            foreach (var field in declaration.Fields)
                foreach (var alternative in field.Alternatives) Reach(alternative, pending);
        }

        return names;

        static void Reach(GesResolvedType type, Stack<GesResolvedDeclaration> pending)
        {
            if (type is { Kind: GesSchemaTypeKind.Reference or GesSchemaTypeKind.Failure, Reference: { } reference }) pending.Push(reference);
            if (type.Element is { } element)
                foreach (var alternative in element) Reach(alternative, pending);
        }
    }

    // Per member name of the string pool: the last lazy Record shape read under that name and the field's index in it.
    private (GesRecordShape? Shape, int Index)[]? _memberIndexes;

    // The declared index of a member in a lazy Record's shape, -1 when the shape has no such field; resolved once per name
    // and shape, like an inline cache, and then read without a name search.
    internal int MemberIndex(ushort keyPointer, GesRecordShape shape)
    {
        ref var slot = ref (_memberIndexes ??= new (GesRecordShape?, int)[StringPool.Length])[keyPointer];
        if (!ReferenceEquals(slot.Shape, shape)) slot = (shape, shape.IndexOf(StringPool[keyPointer]));
        return slot.Index;
    }

    // Per instruction address: where the member or key that instruction reads was found last in a Map or Record that holds
    // its fields (GesValueMap.IndexOfKey). Like the caches above it belongs to this host's use of the Program.
    private ushort[]? _keyPlaces;

    internal ref ushort KeyPlace(int address) => ref (_keyPlaces ??= new ushort[CodeSegmentSize])[address];

    private GesMapLayout?[]? _mapLayouts;
    private GesTypeReference?[]? _typeReferences;

    // The type value of a LoadType constant, parsed on first use; the validator guarantees canonical text.
    internal GesTypeReference TypeReference(ushort stringIndex)
    {
        _typeReferences ??= new GesTypeReference?[StringPool.Length];
        return _typeReferences[stringIndex] ??= GesTypeReference.Parse(StringPool[stringIndex]);
    }
    private readonly Dictionary<uint, int[]?> _dataConstructionPositions = [];

    // Canonical key order of a constant map-literal key list, computed on first use.
    internal GesMapLayout MapLayout(ushort keyNamesIndex)
    {
        _mapLayouts ??= new GesMapLayout?[Program.UInt16IndexLists.Slices.Count];
        return _mapLayouts[keyNamesIndex] ??= new GesMapLayout(Program.UInt16IndexLists.Resolve(keyNamesIndex), StringPool);
    }

    // Argument positions of a constant data-construction type and label list, resolved on first use;
    // null when the shape is invalid and construction yields Nothing.
    internal int[]? DataConstructionPositions(ushort typeIndex, ushort labelsIndex)
    {
        var key = (uint)typeIndex << 16 | labelsIndex;
        if (_dataConstructionPositions.TryGetValue(key, out var cached)) return cached;
        var names = Program.UInt16IndexLists.Resolve(labelsIndex);
        var labels = new string[names.Length];
        for (var i = 0; i < labels.Length; i++) labels[i] = StringPool[names[i]];
        var positions = GesDataConstruction.Positions(StringPool[typeIndex], labels);
        _dataConstructionPositions[key] = positions;
        return positions;
    }

    internal GameEventScriptProgram Program { get; }
    internal string[] StringPool { get; }
    internal GesValue[] TextConstants { get; }
    // The string constants as Tag values with their words, for the instructions and filters that name a tag.
    internal GesValue[] TagConstants { get; }
    internal int[]? StringScalarCounts { get; }
    internal ushort CodeSegmentSize { get; }
    internal OutboundMessageSignature[] OutboundMessageSignatures { get; }
    internal GesBindingSegment.Entry[] RecordConstructors { get; }
    internal GesBindingSegment.Entry[] ExtensionCallBinds { get; }
    internal GesBindingSegment.Entry[] ExternalTypeBinds { get; }
    internal IGesExtensionFunction?[] BoundExtensionCalls { get; }
    internal IGesExternalTypeConstructor?[] BoundExternalTypeConstructors { get; }
    internal Handler[] Handlers { get; }

    // The change request handler of each type the Program decides, in binding order (specs/Language.md#change-requests).
    internal (string TypeName, ushort EntryAddress)[] ChangeRequestHandlers { get; }
    // The host's resolver of each handle type the Program imports, null for a type the host does not resolve.
    internal Dictionary<string, GesHandleBinding?>? HandleBindings { get; }

    // Every resolver of the host, so that a handle the Program does not name by type can still read state.
    internal IReadOnlyDictionary<string, GesHandleBinding>? HandleResolvers { get; }
    internal int RequiredRegisterCapacity { get; }

    internal string FetchString(ushort index) => StringPool[index];
    internal int FetchStringScalarCount(ushort index) => StringScalarCounts is { } counts ? counts[index] : StringPool[index].Length;

    private Handler[] BuildHandlers(GameEventScriptProgram program)
    {
        var count = 0;
        foreach (var bind in program.Bindings.Entries)
        {
            if (bind.Kind is MessageHandler or MessageNameHandler) count++;
        }

        if (count == 0) return [];
        var handlers = new Handler[count];
        var handlerIndex = 0;
        Dictionary<object, GesTagName[][]>? alternatives = null;
        foreach (var bind in program.Bindings.Entries)
        {
            if (bind.Kind is not (MessageHandler or MessageNameHandler)) continue;
            var name = FetchString(bind.Name);
            var arguments = ReadStrings(bind.ArgumentNames);
            handlers[handlerIndex++] = new Handler(
                GesMessageSignature.Create(name, arguments),
                ReadTags(bind.RequiredTags),
                ReadTagAlternatives(bind.RequiredTagAlternatives, ref alternatives),
                ReadTags(bind.ExcludedTags),
                bind.Kind == MessageHandler,
                bind.EntryAddress,
                bind.RequiredRegisterCount,
                bind.RequiredCallStackDepth,
                bind.ResolvedArguments.Count > 0 ? [.. bind.ResolvedArguments] : null);
        }

        return handlers;
    }

    private (string TypeName, ushort EntryAddress)[] BuildChangeRequestHandlers(GameEventScriptProgram program)
    {
        List<(string, ushort)>? handlers = null;
        foreach (var bind in program.Bindings.Entries)
        {
            if (bind.Kind == ChangeRequestHandler) (handlers ??= []).Add((FetchString(bind.Name), bind.EntryAddress));
        }

        return handlers is null ? [] : [.. handlers];
    }

    // Handlers whose entries share one group set (as the Program reader produces) share one resolved copy.
    private GesTagName[][]? ReadTagAlternatives(GesReadOnlyArray<GesReadOnlyArray<ushort>> groups, ref Dictionary<object, GesTagName[][]>? resolved)
    {
        if (groups.Count == 0) return null;
        var storage = groups.Storage!;
        resolved ??= new Dictionary<object, GesTagName[][]>(); // Arrays compare by reference.
        if (resolved.TryGetValue(storage, out var shared)) return shared;
        var values = new GesTagName[groups.Count][];
        for (var group = 0; group < values.Length; group++) values[group] = ReadTags(groups[group]);
        resolved.Add(storage, values);
        return values;
    }

    // The tags of a handler's filters, which the Program validator has checked.
    private GesTagName[] ReadTags(GesReadOnlyArray<ushort> pointers)
    {
        if (pointers.Count == 0) return [];
        var tags = new GesTagName[pointers.Count];
        for (var index = 0; index < tags.Length; index++) tags[index] = TagConstants[pointers[index]].TagName;
        return tags;
    }

    private string[] ReadStrings(System.Collections.Generic.IReadOnlyList<ushort> pointers)
    {
        if (pointers.Count == 0) return [];
        var values = new string[pointers.Count];
        for (var index = 0; index < values.Length; index++) values[index] = FetchString(pointers[index]);
        return values;
    }

    private IGesExtensionFunction?[] BindExtensions(IGesExtensionRegistry registry, bool forFunctions)
    {
        var result = new IGesExtensionFunction?[ExtensionCallBinds.Length];
        for (ushort bindId = 0; bindId < ExtensionCallBinds.Length; bindId++)
        {
            var bind = ExtensionCallBinds[bindId];
            if (bind.Kind != ExtensionCall || bind.Id != bindId) continue;
            var fullName = FetchString(bind.Name);
            var reference = GesExtensionReference.FromImport(fullName, ReadStrings(bind.ArgumentNames)) ?? throw LinkError(
                GesDiagnosticCodes.LinkInvalidExtensionReference,
                $"External extension reference '{fullName}' has an invalid name.", fullName);
            result[bindId] = registry.Resolve(reference);
            if (result[bindId] is null && !forFunctions) throw MissingExtension(bindId, reference.SignatureId);
        }

        return result;
    }

    private GesDynamicLinkException MissingExtension(ushort bindId, string signature)
        => CallSiteLinkError(GesDiagnosticCodes.LinkMissingExtension, $"Unknown extension :{signature}", signature, GesBytecodeOpCode.CallExternal, bindId);

    private GesDynamicLinkException MissingConstructor(ushort bindId, string signature)
        => CallSiteLinkError(GesDiagnosticCodes.LinkMissingExternalTypeConstructor, $"Unknown external type constructor :{signature}", signature, GesBytecodeOpCode.CreateExternalType, bindId);

    // The type of a `handle` the Program declares, which a caller without a host needs for the keys of the handles its functions
    // make; a host has the type in its storage.
    internal GesHandleType? DeclaredHandleType(string typeName)
    {
        if (_declaredHandleTypes is null)
        {
            _declaredHandleTypes = new Dictionary<string, GesHandleType>(StringComparer.Ordinal);
            foreach (var bind in Program.Bindings.Entries)
            {
                if (bind.Kind != StoreType) continue;
                var layout = GesStoreTypeLayout.Read(bind.ArgumentNames);
                var name = FetchString(bind.Name);
                // Only the name of a root matters to the handles keyed by it.
                var root = layout.Rooted ? GesHandleType.CreateInternal(FetchString(layout.RootName), "", default, null, false) : null;
                _declaredHandleTypes[name] = GesHandleType.CreateInternal(name, FetchString(layout.StateName), layout.Parted || !layout.Rooted ? layout.Key(layout.Parted) : default, root, layout.Parted);
            }
        }

        return _declaredHandleTypes.TryGetValue(typeName, out var type) ? type : null;
    }

    private Dictionary<string, GesHandleType>? _declaredHandleTypes;

    // Refuses a function of a caller without a host that reaches an import its registries do not have.
    internal void RequireImports(GesExportedFunction function)
    {
        foreach (var bindId in function.ReachedBinds(ExtensionCall))
            if (BoundExtensionCalls[bindId] is null)
                throw MissingExtension(bindId, GesExtensionReference.FromImport(FetchString(ExtensionCallBinds[bindId].Name), ReadStrings(ExtensionCallBinds[bindId].ArgumentNames))!.SignatureId);
        foreach (var bindId in function.ReachedBinds(ExternalType))
            if (BoundExternalTypeConstructors[bindId] is null)
                throw MissingConstructor(bindId, new GesExternalTypeConstructorReference(FetchString(ExternalTypeBinds[bindId].Name), ReadStrings(ExternalTypeBinds[bindId].ArgumentNames)).SignatureId);
    }

    private IGesExternalTypeConstructor?[] BindExternalTypes(IGesExternalTypeRegistry registry, bool forFunctions)
    {
        var result = new IGesExternalTypeConstructor?[ExternalTypeBinds.Length];
        for (ushort bindId = 0; bindId < ExternalTypeBinds.Length; bindId++)
        {
            var bind = ExternalTypeBinds[bindId];
            if (bind.Kind != ExternalType || bind.Id != bindId) continue;
            var reference = new GesExternalTypeConstructorReference(FetchString(bind.Name), ReadStrings(bind.ArgumentNames));
            var constructor = registry.Resolve(reference);
            if (constructor is null)
            {
                if (forFunctions) continue;
                throw MissingConstructor(bindId, reference.SignatureId);
            }

            if (!string.Equals(constructor.Definition.SignatureId, reference.SignatureId, StringComparison.Ordinal))
                throw CallSiteLinkError(
                    GesDiagnosticCodes.LinkMismatchedExternalTypeConstructor,
                    $"External type constructor registry returned :{constructor.Definition.SignatureId} for :{reference.SignatureId}",
                    reference.SignatureId, GesBytecodeOpCode.CreateExternalType, bindId);
            result[bindId] = constructor;
        }

        return result;
    }

    // Compares each imported handle type with the host's registration; a type whose state the Program reads needs one.
    private Dictionary<string, GesHandleBinding?>? BindHandleTypes(IReadOnlyDictionary<string, GesHandleBinding>? resolvers)
    {
        Dictionary<string, GesHandleBinding?>? result = null;
        foreach (var bind in Program.Bindings.Entries)
        {
            if (bind.Kind != HandleType) continue;
            var name = FetchString(bind.Name);
            GesHandleBinding? binding = null;
            if (resolvers is not null && resolvers.TryGetValue(name, out var registered))
            {
                if (registered.Type.LinkHash != GesProgramDumper.HandleTypeHash(bind))
                    throw LinkError(GesDiagnosticCodes.LinkMismatchedHandleType,
                        $"The registered handle type @{name} differs from the one the Program was compiled with.", name);
                binding = registered;
            }
            else if (bind.EntryAddress != ushort.MaxValue)
            {
                var message = $"No resolver reads the state or the id of several values of @{name}. Register the handle type with the host; for its ids a resolver that answers every read as missing is enough.";
                throw GesSourceCallSites.LocateAddress(Program, bind.EntryAddress) is { } location
                    ? new GesDynamicLinkException(new GesDiagnostic(GesDiagnosticPhase.Link, GesDiagnosticCodes.LinkMissingHandleResolver, message, name, SourceLocation: location, ProgramName: Program.ModuleName))
                    : LinkError(GesDiagnosticCodes.LinkMissingHandleResolver, message, name);
            }

            (result ??= new Dictionary<string, GesHandleBinding?>(StringComparer.Ordinal))[name] = binding;
        }

        return result;
    }

    private OutboundMessageSignature[] BuildOutboundMessageSignatures(GameEventScriptProgram program)
    {
        var binds = BuildIdIndexedBindTable(program, OutboundMessage);
        if (binds.Length == 0) return [];
        var signatures = new OutboundMessageSignature[binds.Length];
        for (var index = 0; index < binds.Length; index++)
        {
            var bind = binds[index];
            if (bind.Kind != OutboundMessage || bind.Id != index) continue;
            var name = FetchString(bind.Name);
            var arguments = ReadStrings(bind.ArgumentNames);
            signatures[index] = new OutboundMessageSignature(name, arguments,
                GesMessageSignature.CreateSignatureId(name, arguments));
        }

        return signatures;
    }

    private static GesBindingSegment.Entry[] BuildIdIndexedBindTable(GameEventScriptProgram program, GesBinaryBindKind kind)
    {
        var maxId = -1;
        foreach (var entry in program.Bindings.Entries)
            if (entry.Kind == kind && entry.Id != ushort.MaxValue && entry.Id > maxId) maxId = entry.Id;
        if (maxId < 0) return [];
        var result = new GesBindingSegment.Entry[maxId + 1];
        foreach (var entry in program.Bindings.Entries)
            if (entry.Kind == kind && entry.Id != ushort.MaxValue) result[entry.Id] = entry;
        return result;
    }

    private static string[] BuildStringPool(GesStringConstantSegment table)
    {
        var strings = new string[table.Slices.Length];
        for (var index = 0; index < strings.Length; index++) strings[index] = table.Resolve((ushort)index);
        return strings;
    }

    private static int[]? BuildStringScalarCountsIfNeeded(string[] strings)
    {
        for (var index = 0; index < strings.Length; index++)
        {
            if (GesText.CountScalars(strings[index]) == strings[index].Length) continue;
            var counts = new int[strings.Length];
            for (var countIndex = 0; countIndex < strings.Length; countIndex++)
                counts[countIndex] = GesText.CountScalars(strings[countIndex]);
            return counts;
        }

        return null;
    }

    private void ValidateResourceMetadata(GameEventScriptProgram program)
    {
        ushort requiredRegisterCount = 0;
        ushort requiredCallStackDepth = 0;
        foreach (var bind in program.Bindings.Entries)
        {
            if (bind.Kind is not (MessageHandler or MessageNameHandler or ChangeRequestHandler or ExportedFunction)) continue;
            requiredRegisterCount = Math.Max(requiredRegisterCount, bind.RequiredRegisterCount);
            requiredCallStackDepth = Math.Max(requiredCallStackDepth, bind.RequiredCallStackDepth);
        }

        if (program.RequiredRegisterCount != requiredRegisterCount ||
            program.RequiredCallStackDepth != requiredCallStackDepth)
        {
            throw LinkError(
                GesDiagnosticCodes.LinkInvalidProgram,
                $"Program resource metadata is inconsistent. Program requires {program.RequiredRegisterCount} registers and " +
                $"{program.RequiredCallStackDepth} call-stack entries, but its entry points require maxima of " +
                $"{requiredRegisterCount} and {requiredCallStackDepth}.");
        }
    }

    private GesDynamicLinkException LinkError(string code, string message, string? symbol = null)
        => new(new GesDiagnostic(
            GesDiagnosticPhase.Link,
            code,
            message,
            symbol,
            ProgramName: Program.ModuleName));

    // A failure of an import that the source calls: one diagnostic per call site the SourceMap locates, in source
    // order, or one without a location.
    private GesDynamicLinkException CallSiteLinkError(string code, string message, string symbol, GesBytecodeOpCode opCode, ushort bindId)
    {
        var locations = GesSourceCallSites.Locate(Program, opCode, bindId);
        if (locations.Count == 0) return LinkError(code, message, symbol);
        var diagnostics = new GesDiagnostic[locations.Count];
        for (var index = 0; index < diagnostics.Length; index++)
            diagnostics[index] = new GesDiagnostic(GesDiagnosticPhase.Link, code, message, symbol, SourceLocation: locations[index], ProgramName: Program.ModuleName);
        return new(diagnostics);
    }
}

// Canonical GesValueMap order for a fixed key list: ascending scalar keys, last duplicate wins.
internal sealed class GesMapLayout
{
    internal GesMapLayout(GesUInt16IndexList keyNames, string[] stringPool)
    {
        InputCount = keyNames.Length;
        var keys = new string[keyNames.Length];
        var sources = new int[keyNames.Length];
        for (var i = 0; i < keys.Length; i++)
        {
            keys[i] = stringPool[keyNames[i]];
            GesText.RequireValidUnicode(keys[i], nameof(keyNames));
            sources[i] = i;
        }

        // Sort by key, then input position, so each run of equal keys ends with its last input: the last value wins.
        Array.Sort(sources, (left, right) => GesText.ScalarComparer.Compare(keys[left], keys[right]) is var order and not 0 ? order : left.CompareTo(right));
        var count = 0;
        for (var i = 0; i < sources.Length; i++)
        {
            if (count > 0 && string.Equals(keys[sources[count - 1]], keys[sources[i]], StringComparison.Ordinal)) sources[count - 1] = sources[i];
            else sources[count++] = sources[i];
        }

        Keys = new string[count];
        for (var i = 0; i < count; i++) Keys[i] = keys[sources[i]];
        Shared = GesMapKeys.Create(Keys);
        Sources = sources.AsSpan(0, count).ToArray();
    }

    internal int InputCount { get; }
    internal string[] Keys { get; }
    internal GesMapKeys Shared { get; }
    // Staged input position supplying each canonical entry.
    internal int[] Sources { get; }
}
