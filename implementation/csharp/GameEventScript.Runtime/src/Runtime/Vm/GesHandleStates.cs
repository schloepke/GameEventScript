// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime.Vm;

// One handle type a host registered with its resolver.
internal sealed class GesHandleBinding(GesHandleType type, IGesHandleResolver resolver, GesHandleSourceKind kind = GesHandleSourceKind.Resolver)
{
    internal GesHandleType Type { get; } = type;
    internal IGesHandleResolver Resolver { get; } = resolver;

    // Which source the host registered: a resolver (read-only when authoritative), its own storage or a writable source.
    internal GesHandleSourceKind Kind { get; } = kind;

    // Whether the resolver keeps several views, each read through itself (specs/HostRuntime.md#several-views).
    internal bool HasViews { get; } = resolver is { HasViews: true };

    // Whether a committed state of the type needs no content hash.
    internal bool IsUnhashed { get; } = type.Version is GesHandleVersionKind.None or GesHandleVersionKind.Revision;

    // Whether the resolver answers with what a function call left staged, which no later handler may see.
    internal bool IsStaged { get; } = resolver is GesStagedSource;
}

internal enum GesHandleSourceKind : byte
{
    Resolver,
    Storage,
    Writable,
}

// A resolved handle state: the normalized state Record of the read view, or Nothing for a missing or not visible object,
// and the view's version. A projected read answered with the full state also keeps that state and its version, so the
// cache serves later reads of other views; they live apart, so the states the VM copies on every read stay small.
internal readonly struct GesHandleState
{
    private readonly GesHandleFullState? _full;

    internal GesHandleState(GesValue state, GesValue version, bool notVisible = false, GesValue full = default, GesValue fullVersion = default)
    {
        State = state;
        Version = version;
        NotVisible = notVisible;
        // Only a full state or a full version other than the view's needs the separate part.
        if (!full.IsNothing || (!fullVersion.IsNothing && !GesHandleStates.VersionEquals(fullVersion, version))) _full = new GesHandleFullState(full, fullVersion);
    }

    internal GesValue State { get; }
    internal GesValue Version { get; }
    internal bool NotVisible { get; }
    internal GesValue Full => _full is { } full ? full.State : default;
    internal GesValue FullVersion => _full is { } full ? full.Version : Version;

    // The version the answer carried, which a later read passes as the held version: that of the full state when the
    // answer had one, else that of the view; nothing for an answer without a state.
    internal GesValue AnswerVersion => State.IsNothing ? default : FullVersion;
}

// The full state and its version of a projected read answered with the full state.
internal sealed class GesHandleFullState(GesValue state, GesValue version)
{
    internal GesValue State { get; } = state;
    internal GesValue Version { get; } = version;
}

// Keys of a state cache: type and identity as handle equality has them, the carried version and the projection.
internal sealed class GesHandleStateComparer : IEqualityComparer<GesHandle>
{
    internal static readonly GesHandleStateComparer Instance = new();

    public bool Equals(GesHandle? left, GesHandle? right)
        => left is not null && right is not null && left.Equals(right) && GesHandleStates.VersionEquals(left.Version, right.Version) &&
           string.Equals(left.Projection, right.Projection, StringComparison.Ordinal);

    public int GetHashCode(GesHandle handle) => handle.GetHashCode();
}

// The answers a message's `resolved` arguments received before its handlers ran (specs/HostRuntime.md#resolved-arguments):
// the states by handle and view, and by object whether it was answered missing.
internal sealed class GesHeldSnapshot
{
    internal Dictionary<GesHandle, GesHandleState> States { get; } = new(GesHandleStateComparer.Instance);
    internal Dictionary<GesHandle, bool> Missing { get; } = new();

    // The failure of each handle whose resolver failed or answered invalidly; such a handle also counts as missing.
    private Dictionary<GesHandle, GesDiagnostic>? _failed;

    // The same for the types whose resolver keeps several views, by handle and view.
    private Dictionary<(GesHandle Handle, string Projection), (bool Missing, GesDiagnostic? Failure)>? _views;

    internal void Add(GesHandleBinding binding, GesHandle handle, GesHandleState state)
    {
        States[handle] = state;
        if (binding.HasViews) (_views ??= new())[(handle, handle.Projection)] = (state.State.IsNothing, null);
        else Missing[handle] = state.State.IsNothing;
    }

    internal void Fail(GesHandleBinding binding, GesHandle handle, GesDiagnostic diagnostic)
    {
        if (binding.HasViews)
        {
            (_views ??= new())[(handle, handle.Projection)] = (true, diagnostic);
            return;
        }

        (_failed ??= new())[handle] = diagnostic;
        Missing[handle] = true;
    }

    // Whether the object was answered missing, in the handle's view where the resolver keeps several, with the failure; null
    // when the snapshot does not hold it.
    internal bool? Find(GesHandle handle, out GesDiagnostic? failure)
    {
        failure = null;
        if (_views is { } views && views.TryGetValue((handle, handle.Projection), out var view))
        {
            failure = view.Failure;
            return view.Missing;
        }

        if (!Missing.TryGetValue(handle, out var missing)) return null;
        if (missing) _failed?.TryGetValue(handle, out failure);
        return missing;
    }
}

// Resolves handle states for the VM and refs for the host (specs/HostRuntime.md#handles).
internal static class GesHandleStates
{
    // Asks the type's resolver for the state of the handle's view, checks it against the schema it names and the view,
    // with defaults applied, and checks the versions. Failures throw a runtime fault that ends the handler. A state the host
    // holds passes its version, and an unchanged answer keeps it.
    internal static GesHandleState Resolve(
        GesHandleBinding binding, GesHandleResolveCall call, GesHandle handle, GesSchema? projection, int party, bool modelChecks, GesHandleCache.Entry? held = null)
    {
        // An id of several values that is not spelled canonically names no entry, so no source sees it.
        if (!binding.Type.TakesId(handle)) return default;
        call.Begin(handle, binding.Type, projection, party, held is null ? default : held.AnswerVersion);
        try
        {
            try
            {
                binding.Resolver.Resolve(call);
            }
            catch (GesVmException exception) when (exception.IsAnswerFailure)
            {
                throw Fatal(exception);
            }
            catch (GesFatalRuntimeException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw Fault(GesDiagnosticCodes.RuntimeHandleResolveFailed, $"The resolver of @{handle.TypeName} failed.", handle.ToString(), exception);
            }

            // A committed state of the host's own storage read whole and without a version is the answer as it is.
            if (call.Committed && projection is null && !handle.HasVersion && binding.IsUnhashed) return new GesHandleState(call.Record, call.Version);
            return held is null ? Check(binding.Type, call, modelChecks) : Check(binding.Type, call, modelChecks, held.State);
        }
        finally
        {
            call.End();
        }
    }

    // Asks the resolver for all calls of the batch at once; the caller checks each call and ends the batch.
    internal static void ResolveMany(GesHandleBinding binding, GesHandleResolveBatch batch)
    {
        try
        {
            binding.Resolver.ResolveMany(batch);
        }
        catch (GesFatalRuntimeException)
        {
            throw;
        }
        catch (Exception exception)
        {
            var first = batch[0].Handle;
            throw Fault(GesDiagnosticCodes.RuntimeHandleResolveFailed, $"The resolver of @{first.TypeName} failed.", first.ToString(), exception);
        }
    }

    // Checks the answer of one call while it is still valid. A model answer is trusted unless the host checks models. An
    // unchanged answer keeps the held state, the one the asker passed as the call's held version.
    internal static GesHandleState Check(GesHandleType type, GesHandleResolveCall call, bool modelChecks, in GesHandleState held = default)
    {
        var handle = call.Handle;
        var answer = call.Answer;
        // An unchanged answer to a held version costs no text; the symbol of a fault is written only then.
        if (answer == GesHandleResolveCall.AnswerKind.Unchanged)
        {
            if (call.HeldVersion.IsNothing)
            {
                var unheld = handle.ToString();
                throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The resolver of @{handle.TypeName} answered unchanged, but no version of {unheld} is held.", unheld);
            }

            return held;
        }

        var symbol = new Symbol(handle);
        var passed = call.Version;
        if (answer is GesHandleResolveCall.AnswerKind.None or GesHandleResolveCall.AnswerKind.Several)
            throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The resolver of @{handle.TypeName} must give exactly one answer.", symbol);
        if (answer == GesHandleResolveCall.AnswerKind.Pending)
            throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The resolver of @{handle.TypeName} answered pending outside a resolve of current state.", symbol);

        if (!passed.IsNothing && !IsVersionOf(type.Version, passed))
            throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The resolver of @{handle.TypeName} passed no valid version of its type.", symbol);
        if (answer is GesHandleResolveCall.AnswerKind.Missing or GesHandleResolveCall.AnswerKind.NotVisible)
            return new GesHandleState(default, Resolved(type, handle, passed, symbol, false), answer == GesHandleResolveCall.AnswerKind.NotVisible);
        // The host's own stores answer Records of the Program's state type, normalized when they were committed.
        if (type.IsInternal)
        {
            var revision = Resolved(type, handle, passed, symbol, true);
            return new GesHandleState(call.Record, revision, false, default, revision);
        }

        var projection = call.Projection;
        GesValue state;
        // A committed state of the host's own storage was checked and normalized when it was committed and carries its computed
        // fields; it is taken as it is (specs/HostRuntime.md#reading-the-storage).
        var delivered = call.Committed ? CommittedState(type, call.Record, out state) : answer switch
        {
            GesHandleResolveCall.AnswerKind.Document => CheckedState(type, projection, call.Text!, symbol, true, out state),
            GesHandleResolveCall.AnswerKind.Model => ModelState(type, projection, call.Model!, symbol, modelChecks, out state),
            _ => CheckedRecord(type, projection, call.Record, symbol, true, out state),
        };
        var view = projection?.Declaration ?? type.Resolved.State!;
        var projected = ReferenceEquals(delivered, view) ? state : Project(view, state, symbol, call.Projections);
        var full = ReferenceEquals(delivered, type.Resolved.State) && projection is not null ? state : default;
        if (type.Version == GesHandleVersionKind.GesHash)
        {
            // A model answer is trusted unless the host checks models, and so is the content hash its resolver passes with it
            // (specs/HostRuntime.md#model-answers); a projected view of it is still hashed.
            var computed = answer == GesHandleResolveCall.AnswerKind.Model && !modelChecks && !passed.IsNothing ? passed : Hash(type, delivered, state);
            if (!passed.IsNothing && !VersionEquals(passed, computed))
                throw Fault(GesDiagnosticCodes.RuntimeHandleVersionMismatch, $"The content hash of {symbol} differs.", symbol);
            // An object outside a filtered view reads as nothing and has no version there.
            if (projected.IsNothing) return new GesHandleState(default, default, false, full, computed);
            var viewVersion = ReferenceEquals(delivered, view) ? computed : Hash(type, view, projected);
            if (handle.HasVersion && !VersionEquals(handle.Version, viewVersion))
                throw Fault(GesDiagnosticCodes.RuntimeHandleVersionMismatch, $"The content hash of {symbol} differs.", symbol);
            return new GesHandleState(projected, viewVersion, false, full, computed);
        }

        var version = Resolved(type, handle, passed, symbol, !call.Unversioned);
        return new GesHandleState(projected, projected.IsNothing ? default : version, false, full, version);
    }

    // The state of one view of an object whose full state a resolver answered and the caller checked without a projection: what
    // Check gives for a call with that projection (specs/Network.md#push-work). An object outside a filtered view keeps its full
    // state and has no state there.
    internal static GesHandleState Through(GesHandleType type, GesHandle handle, GesSchema projection, in GesHandleState full)
    {
        if (full.State.IsNothing) return full;
        var view = projection.Declaration;
        var projected = Project(view, full.State, new Symbol(handle), null);
        if (projected.IsNothing) return new GesHandleState(default, default, false, full.State, full.Version);
        var version = type.Version == GesHandleVersionKind.GesHash ? Hash(type, view, projected) : full.Version;
        return new GesHandleState(projected, version, false, full.State, full.Version);
    }

    // The state of a narrower view derived from a cached wider state, with that view's version. A content hash the
    // handle carries must be the view's. An object outside a filtered view reads as nothing, without version.
    internal static GesHandleState Narrow(GesHandleType type, GesHandle handle, GesSchema projection, GesHandleState wider, GesProjectedRecordPlans? plans = null)
    {
        if (wider.State.IsNothing) return new GesHandleState(default, wider.Version, wider.NotVisible);
        var symbol = new Symbol(handle);
        var projected = Project(projection.Declaration, wider.State, symbol, plans);
        if (projected.IsNothing) return default;
        if (type.Version != GesHandleVersionKind.GesHash) return new GesHandleState(projected, wider.Version);
        var version = Hash(type, projection.Declaration, projected);
        if (handle.HasVersion && !VersionEquals(handle.Version, version))
            throw Fault(GesDiagnosticCodes.RuntimeHandleVersionMismatch, $"The content hash of {symbol} differs.", symbol);
        return new GesHandleState(projected, version);
    }

    private static GesValue Hash(GesHandleType type, GesResolvedDeclaration declaration, GesValue state)
    {
        Span<byte> bytes = stackalloc byte[GesHash32.Length];
        GesSchemaValues.ProjectedHash(type, declaration, state).CopyTo(bytes);
        return GesValue.GesBytes(bytes);
    }

    private static GesValue Project(GesResolvedDeclaration view, GesValue state, Symbol symbol, GesProjectedRecordPlans? plans)
    {
        try
        {
            return GesSchemaValues.Project(view, state, plans);
        }
        catch (GesWireException exception)
        {
            throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The state of {symbol} does not fit :{view.Name}.", symbol, exception);
        }
    }

    // The schema an answer may name: the state schema, the read projection, or a projection between them.
    private static GesResolvedDeclaration? AnswerDeclaration(GesHandleType type, GesSchema? projection, string? name)
    {
        if (name is null) return null;
        if (string.Equals(name, type.StateName, StringComparison.Ordinal)) return type.Resolved.State;
        if (projection is null) return null;
        if (string.Equals(name, projection.Name, StringComparison.Ordinal)) return projection.Declaration;
        return type.FindProjection(name) is { } between && projection.Declaration.Narrows(between.Declaration) ? between.Declaration : null;
    }

    private static string Expected(GesHandleType type, GesSchema? projection)
        => projection is null ? $":{type.StateName}" : $":{type.StateName} or :{projection.Name}";

    // The ref of a handle turned into its version by the type's resolver, or null when the resolver knows no such ref.
    internal static GesHandle? ResolveRef(GesHandleBinding? binding, GesHandle handle)
    {
        if (handle.Ref.IsNothing) return handle;
        if (binding?.Type.TakesId(handle) == false) return null;
        var symbol = handle.ToString();
        if (binding is null) throw new GesHandleException(GesDiagnosticCodes.RuntimeHandleResolveFailed, symbol, $"No resolver turns refs of @{handle.TypeName} into versions.");
        GesValue version;
        try
        {
            version = binding.Resolver.ResolveRef(handle);
        }
        catch (GesFatalRuntimeException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new GesHandleException(GesDiagnosticCodes.RuntimeHandleResolveFailed, symbol, $"The resolver of @{handle.TypeName} failed.", exception);
        }

        if (version.IsNothing) return null;
        if (!IsVersionOf(binding.Type.Version, version))
            throw new GesHandleException(GesDiagnosticCodes.RuntimeHandleResolveFailed, symbol, $"The resolver of @{handle.TypeName} returned no valid version.");
        return handle.WithVersion(version);
    }

    // Whether the value is a version of the kind; a type without versions has none.
    internal static bool IsVersionOf(GesHandleVersionKind kind, GesValue version) => kind switch
    {
        GesHandleVersionKind.Revision => version.ValueKind == GesBytecodeTypeKind.Integer && version.Unit == GesQuantityUnit.UnitNone,
        GesHandleVersionKind.Sha1 => version.ValueKind == GesBytecodeTypeKind.Bytes && version.AsBytes().Length == GesHash20.Length,
        GesHandleVersionKind.Sha256 or GesHandleVersionKind.GesHash => version.ValueKind == GesBytecodeTypeKind.Bytes && version.AsBytes().Length == GesHash32.Length,
        _ => false,
    };

    internal static bool VersionEquals(GesValue left, GesValue right)
    {
        if (left.ValueKind != right.ValueKind) return false;
        return left.ValueKind switch
        {
            GesBytecodeTypeKind.Integer => left.AsInteger() == right.AsInteger(),
            GesBytecodeTypeKind.Bytes => left.AsBytes().SequenceEqual(right.AsBytes()),
            _ => left.IsNothing && right.IsNothing,
        };
    }

    // The version of a revision or hash type: the passed one, which must match the carried one, else the carried one. A
    // state needs one of them; a missing object may have none.
    private static GesValue Resolved(GesHandleType type, GesHandle handle, GesValue passed, Symbol symbol, bool required)
    {
        if (type.Version == GesHandleVersionKind.None) return default;
        if (passed.IsNothing)
        {
            if (required && !handle.HasVersion)
                throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The resolver of @{handle.TypeName} passed no version for {symbol}, which carries none.", symbol);
            return handle.Version;
        }

        if (handle.HasVersion && !VersionEquals(passed, handle.Version))
            throw Fault(GesDiagnosticCodes.RuntimeHandleVersionMismatch, $"The resolver of @{handle.TypeName} delivered another version of {symbol}.", symbol);
        return passed;
    }

    // The state Record a block commits to an external type, checked and normalized as a resolver's answer is
    // (specs/HostRuntime.md#sources); null when it does not fit the state schema.
    internal static GesValue? Normalized(GesHandleType type, GesValue record)
    {
        try
        {
            return Checked(type, record);
        }
        catch (GesVmException)
        {
            return null;
        }
    }

    // The state a script reads of a Record a block committed to the host's own storage: checked and normalized as a Record
    // answer is, with the computed fields added.
    // `earlier` is a committed Record of which this one may share parts, with the state read of it; Nothing without one.
    internal static GesValue Derived(GesHandleType type, GesValue record, in GesValue earlier = default, in GesValue read = default)
    {
        if (GesStatePlan.Of(type) is { } plan && record.ObjectValue is GesCustomObject custom && string.Equals(custom.TypeName, type.StateName, StringComparison.Ordinal)
            && plan.Normalize(in record, true, in earlier, in read, out var derived) <= GesStatePlan.Outcome.Changed) return derived;
        CheckedRecord(type, null, record, new Symbol("@" + type.Name), true, out var state);
        return state;
    }

    private static GesResolvedDeclaration CommittedState(GesHandleType type, GesValue record, out GesValue state)
    {
        state = record;
        return type.Resolved.State!;
    }

    // The same for a caller that reports why a state does not fit: it throws runtime.invalidHandleState.
    internal static GesValue Checked(GesHandleType type, GesValue record)
    {
        CheckedRecord(type, null, record, new Symbol("@" + type.Name), false, out var state);
        return state;
    }

    // A model answer: the model must name the state schema, the read projection or one between them with the schema hash the
    // host knows. Its value already holds the defaults and computed fields and leaves out absent optional fields, so the host
    // keeps it as it is; with model checks, or with added fields, the host checks its stored value like a Record answer instead.
    private static GesResolvedDeclaration ModelState(GesHandleType type, GesSchema? projection, IGesModel model, Symbol symbol, bool checks, out GesValue state)
    {
        if (AnswerDeclaration(type, projection, model.SchemaName) is not { } declaration || declaration.Public.Hash != model.SchemaHash)
            throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The model answering {symbol} is no {Expected(type, projection)} model of this schema set.", symbol);
        if (checks) return CheckedRecord(type, projection, model.ToStoredValue(), symbol, true, out state);
        state = GesSchemaValues.KeptFailures(declaration, model.ToGesValue());
        // Nothing has checked what a model holds in its added fields, and a set without them refuses it.
        if (declaration.ReachesOpen && GesSchemaValues.HoldsAdded(declaration, in state)) return CheckedRecord(type, projection, model.ToStoredValue(), symbol, true, out state);
        return declaration;
    }

    // A Record answer checked directly against the schema it names, as a document answer would be checked after printing it
    // (GesSchemaValueCheck), as a Record with defaults applied and, for a state a script reads, computed fields added; returns
    // that schema. No text is printed or read.
    private static GesResolvedDeclaration CheckedRecord(GesHandleType type, GesSchema? projection, GesValue record, Symbol symbol, bool derive, out GesValue state)
    {
        if (record.ObjectValue is not GesCustomObject || AnswerDeclaration(type, projection, record.CustomTypeName) is not { } declaration)
            throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The state of {symbol} is no {Expected(type, projection)} Record.", symbol);
        if (ReferenceEquals(declaration, type.Resolved.State) && GesStatePlan.Of(type) is { } plan && plan.Normalize(in record, derive, default, default, out state) <= GesStatePlan.Outcome.Changed) return declaration;
        state = FullyChecked(type, projection, record, symbol, declaration, derive);
        return declaration;
    }

    // The full check, which says why a state does not fit, and the normalization after it. GesStatePlan gives the same state in one
    // walk where it can.
    internal static GesValue FullyChecked(GesHandleType type, GesSchema? projection, GesValue record, Symbol symbol, GesResolvedDeclaration declaration, bool derive)
    {
        if (GesSchemaValueCheck.Failing(record.AsMap()!, declaration, out var chosen) is { } failure)
            throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The state of {symbol} does not fit :{declaration.Name}.", symbol, failure);
        try
        {
            return GesSchemaValues.NormalizeState(declaration, GesSchemaValues.DocumentShapes(declaration, record, chosen), type.Declarations, chosen, derive);
        }
        catch (GesWireException exception)
        {
            throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The state of {symbol} does not fit {Expected(type, projection)}.", symbol, exception);
        }
    }

    // The document read and checked against the schema it names, as a Record with defaults applied and, for a state a script
    // reads, computed fields added; returns that schema. A committed state keeps only its stored fields.
    private static GesResolvedDeclaration CheckedState(GesHandleType type, GesSchema? projection, string text, Symbol symbol, bool derive, out GesValue state)
    {
        try
        {
            var syntax = GesDocumentReader.Read(text, names: true);
            // Bare names have their values once the check gave them.
            GesValue value = default;
            if (syntax.HasNames) GesDocumentReading.Validate(syntax);
            else value = GesDocumentReading.Read(syntax, out _);
            var named = syntax.Schema == GesDocumentSchemaSyntax.Type ? syntax.SchemaName : null;
            if (AnswerDeclaration(type, projection, named) is not { } declaration)
                throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The state document of {symbol} does not name {Expected(type, projection)}.", symbol);
            if (GesSchemaDocumentCheck.Failing(syntax.Lines, syntax.Root!, declaration, null, out var chosen) is { } failure)
                throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The state of {symbol} does not fit :{declaration.Name}.", symbol, failure);
            if (syntax.HasNames) value = GesDocumentReading.Read(syntax, out _);
            state = GesSchemaValues.NormalizeState(declaration, GesSchemaValues.DocumentShapes(declaration, value, chosen), type.Declarations, chosen, derive);
            return declaration;
        }
        catch (GesDocumentException exception)
        {
            throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The state document of {symbol} does not read.", symbol, exception);
        }
        catch (GesWireException exception)
        {
            throw Fault(GesDiagnosticCodes.RuntimeInvalidHandleState, $"The state of {symbol} does not fit {Expected(type, projection)}.", symbol, exception);
        }
    }

    // Asks the type's resolver which handles it holds, of the store or of one root's parts; null when it does not enumerate.
    // Of a resolver with several views, those of the view the projection reads.
    internal static IReadOnlyList<GesHandle>? Handles(GesHandleBinding binding, GesHandle? root, string projection = "")
    {
        if (root is not null && !binding.Type.TakesId(root)) return [];
        IReadOnlyList<GesHandle>? handles;
        try
        {
            handles = binding.HasViews ? binding.Resolver.Handles(root, projection) : binding.Resolver.Handles(root);
        }
        catch (GesVmException exception) when (exception.IsAnswerFailure)
        {
            throw Fatal(exception);
        }
        catch (GesFatalRuntimeException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw Fault(GesDiagnosticCodes.RuntimeHandleResolveFailed, $"The resolver of @{binding.Type.Name} failed to list its handles.", "@" + binding.Type.Name, exception);
        }

        if (handles is not null && binding.Type.IdForm is not null)
            foreach (var handle in handles) CheckListed(binding.Type, handle);
        return handles;
    }

    // A handle a source lists has the canonical text of its id of several values; a missing handle is the caller's to refuse.
    internal static void CheckListed(GesHandleType type, GesHandle? handle)
    {
        if (handle is not null && !type.TakesId(handle)) throw InvalidHandles(type, $"the handle {handle}, whose id is not the canonical text");
    }

    // Starts the source's native enumeration of the store or of one root's parts; null when it does not enumerate.
    internal static IEnumerator<(GesHandle Handle, GesValue State)>? Enumerate(GesHandleBinding binding, GesHandle? root)
    {
        if (root is not null && !binding.Type.TakesId(root)) return null;
        try
        {
            return binding.Resolver.Enumerate(root)?.GetEnumerator();
        }
        catch (GesFatalRuntimeException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw Fault(GesDiagnosticCodes.RuntimeHandleResolveFailed, $"The source of @{binding.Type.Name} failed to enumerate.", "@" + binding.Type.Name, exception);
        }
    }

    // A list of handles the resolver gave that the store read cannot use.
    internal static GesVmException InvalidHandles(GesHandleType type, string reason)
        => Fault(GesDiagnosticCodes.RuntimeHandleResolveFailed, $"The resolver of @{type.Name} listed {reason}.", "@" + type.Name);

    // The text form of the handle or type a fault names, written only when a fault is thrown, so a valid answer costs no text.
    internal readonly struct Symbol
    {
        private readonly GesHandle? _handle;
        private readonly string? _text;

        internal Symbol(GesHandle handle) => _handle = handle;

        internal Symbol(string text) => _text = text;

        public override string ToString() => _text ?? _handle!.ToString();
    }

    private static GesVmException Fault(string code, string message, Symbol symbol, Exception? inner = null) => Fault(code, message, symbol.ToString(), inner);

    internal static GesVmException Fault(string code, string message, string symbol, Exception? inner = null)
        => new(new GesDiagnostic(GesDiagnosticPhase.Runtime, code, message, Symbol: symbol,
            TechnicalDetails: inner is null ? null : GesRuntimeExceptionText.Describe(inner)), inner)
        { IsAnswerFailure = true };

    // Whether what Resolve or Handles threw is an ordinary error or an invalid answer of the source itself, which rejects a store
    // load or a change request with #sourceFailed (specs/HostRuntime.md#change-requests); a fatal error goes through both.
    internal static bool IsSourceFailure(Exception exception) => exception is not GesFatalRuntimeException or GesVmException { IsAnswerFailure: true };

    // A fatal error a resolver threw that another host made of an answer of its own resolver.
    private static GesVmException Fatal(GesVmException thrown) => new(thrown.Diagnostic, thrown);

    // Values that hold a handle with a ref, which never enter the VM. The walk enters only containers that hold a handle;
    // beyond RecursionDepth levels it continues on an explicit stack, so no nesting escapes the check.
    internal static bool HoldsRef(GesValue value) => value.MayHoldHandle && Holds(value, null, 0, null);

    // Values that hold a handle of one of the host's internal types, which never leave the host.
    internal static bool HoldsInternal(GesValue value, GesStorage storage) => value.MayHoldHandle && Holds(value, storage, 0, null);

    private const int RecursionDepth = 256;

    // A handle with a ref, or with `internals` a handle of an internal type.
    private static bool Matches(GesHandle handle, GesStorage? internals)
        => internals is null ? !handle.Ref.IsNothing : internals.IsInternal(handle.TypeName);

    // Checks the value and its children at once, or pushes the children onto `deep` when it is given.
    private static bool Holds(GesValue value, GesStorage? internals, int depth, Stack<GesValue>? deep)
    {
        switch (value.ValueKind)
        {
            case GesBytecodeTypeKind.Handle:
                return value.Handle is { } handle && Matches(handle, internals);
            case GesBytecodeTypeKind.List:
            {
                var items = value.AsList();
                for (var index = 0; index < items.Length; index++)
                    if (ChildHolds(items[index], internals, depth, deep)) return true;
                return false;
            }
            case GesBytecodeTypeKind.Message when value.ObjectValue is GameEventScriptMessage message:
            {
                var arguments = message.Arguments;
                for (var index = 0; index < arguments.Count; index++)
                    if (ChildHolds(arguments.ValueAt(index), internals, depth, deep)) return true;
                return false;
            }
            // A lazy Record is scanned through its source, without building its map: only its Handle and Nested fields can hold
            // a handle (specs/HostRuntime.md#lazy-records).
            case GesBytecodeTypeKind.Custom when value.ObjectValue is GesCustomObject { Lazy: { } lazy }:
            {
                var kinds = lazy.Shape.Kinds;
                for (var index = 0; index < kinds.Length; index++)
                    if (kinds[index] is GesRecordFieldKind.Handle or GesRecordFieldKind.Nested && ChildHolds(lazy.ReadField(index), internals, depth, deep))
                        return true;
                return false;
            }
            case GesBytecodeTypeKind.Map or GesBytecodeTypeKind.Custom when value.AsMap() is { } map:
                for (var index = 0; index < map.Length; index++)
                    if ((map.HandleKey(index) is { } key && Matches(key, internals)) || ChildHolds(map.ValueAt(index), internals, depth, deep)) return true;
                return false;
            case GesBytecodeTypeKind.Nothing when value.ObjectValue is GesFailure failure:
                return ChildHolds(failure.Details, internals, depth, deep);
            default:
                return false;
        }
    }

    private static bool ChildHolds(GesValue child, GesStorage? internals, int depth, Stack<GesValue>? deep)
    {
        if (!child.MayHoldHandle) return false;
        if (deep is not null)
        {
            deep.Push(child);
            return false;
        }

        return depth + 1 < RecursionDepth ? Holds(child, internals, depth + 1, null) : DeepHolds(child, internals);
    }

    private static bool DeepHolds(GesValue value, GesStorage? internals)
    {
        var pending = new Stack<GesValue>();
        pending.Push(value);
        while (pending.TryPop(out var current))
            if (Holds(current, internals, 0, pending)) return true;
        return false;
    }

    // The first message argument that holds a handle of an internal type, or -1.
    internal static int InternalArgument(GameEventScriptMessage message, GesStorage storage)
    {
        var arguments = message.Arguments;
        for (var index = 0; index < arguments.Count; index++)
            if (HoldsInternal(arguments.ValueAt(index), storage)) return index;
        return -1;
    }

    // The first message argument that holds a ref, or -1.
    internal static int RefArgument(GameEventScriptMessage message)
    {
        var arguments = message.Arguments;
        for (var index = 0; index < arguments.Count; index++)
            if (HoldsRef(arguments.ValueAt(index))) return index;
        return -1;
    }

    internal static GesWireException UnresolvedRef(string path) => new(GesWireException.UnresolvedRef, path);

    // The runtime fault of a value with a ref that a callback hands to a script.
    internal static GesVmException UnresolvedRefFault(string symbol)
        => new(new GesDiagnostic(GesDiagnosticPhase.Runtime, GesWireException.UnresolvedRef, $"{symbol} returned a handle with an unresolved ref.", Symbol: symbol));
}
