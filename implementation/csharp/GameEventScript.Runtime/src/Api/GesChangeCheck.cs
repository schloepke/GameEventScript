// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

/// <summary>
/// The owner's checks of a change request as one pure function (specs/HostRuntime.md#change-checks): the route, the
/// overwrite rule, the replay of every operation with the comparison of its base, the merge-away of mismatched bases and
/// the field, type and record rules. An owner host runs the same checks on every request it decides; an embedding that
/// owns its state without a host calls this function and keeps what needs state itself.
/// </summary>
public static class GesChangeCheck
{
    /// <summary>
    /// Checks a change request against the committed entries the reader gives, as an owner host does before its native
    /// validators' result counts, its change request handlers run and it commits or proposes the request: it changes
    /// nothing and keeps nothing.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="reader">The caller's owned types and the resolvers of their committed entries.</param>
    /// <returns>
    /// The proposed state and changed fields of each entry the request changes, or the reason the checks reject it with:
    /// <see cref="GesTransactionReason.NotOwned"/>, <see cref="GesTransactionReason.OverwriteForbidden"/>,
    /// <see cref="GesTransactionReason.Conflict"/>, <see cref="GesTransactionReason.FieldRule"/>,
    /// <see cref="GesTransactionReason.TypeMismatch"/>, <see cref="GesTransactionReason.IndexOutOfBounds"/>,
    /// <see cref="GesTransactionReason.SourceFailed"/> or <see cref="GesTransactionReason.SeveralSources"/>.
    /// </returns>
    /// <remarks>
    /// The function reads each entry it changes once through its type's resolver, and the handles of a <c>removeAll</c>
    /// through <see cref="IGesHandleResolver.Handles(GesHandle?)"/>; a resolver that answers <c>notVisible</c> or does not enumerate
    /// rejects the request with <see cref="GesTransactionReason.SourceFailed"/>, and one that throws raises
    /// <c>runtime.handleResolveFailed</c>, as it ends an owner host's frame. Conflicts never park, since
    /// parking writes the owner's <c>@Conflict</c> store; the caller keeps idempotency keys, rights, the decision, the commit
    /// and its log itself. The call allocates its result and a working set the size of the request.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> or <paramref name="reader"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The reader answers a type of another name, or no resolver for its type.</exception>
    /// <exception cref="GesFatalRuntimeException">A resolver or an external getter failed (<c>runtime.handleResolveFailed</c>).</exception>
    public static GesChangeCheckResult Check(GesChangeRequest request, IGesChangeReader reader)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));
        if (reader is null) throw new ArgumentNullException(nameof(reader));
        if (request.Refused is { } refused) return new GesChangeCheckResult(request.RefusedReason, [], refused);
        var storage = new GesStorage(1, Clock);
        var bindings = new Dictionary<string, GesHandleBinding>(StringComparer.Ordinal);
        HashSet<string>? unowned = null;
        foreach (var operation in request.Operations)
        {
            var name = operation.TypeName;
            if (bindings.ContainsKey(name) || unowned?.Contains(name) == true) continue;
            var type = reader.HandleType(name);
            if (type is not null && !string.Equals(type.Name, name, StringComparison.Ordinal))
                throw new InvalidOperationException($"The reader answered @{type.Name} for @{name}.");
            // Only a type with state that the caller reads authoritatively is owned, as for a host.
            if (type is null || !type.HasState || type.IsInternal || storage.Store(name) is not null)
            {
                (unowned ??= new(StringComparer.Ordinal)).Add(name);
                continue;
            }

            var resolver = reader.Resolver(type) ?? throw new InvalidOperationException($"The reader has no resolver for @{name}.");
            if (resolver.Authority != GesHandleAuthority.Authoritative)
            {
                (unowned ??= new(StringComparer.Ordinal)).Add(name);
                continue;
            }

            storage.DeclareExternal(type, resolver, false);
            bindings.Add(name, new GesHandleBinding(type, resolver));
        }

        var checker = new GesChangeChecker(storage, bindings, false, true);
        storage.Begin();
        checker.Route(request, null);
        if (!storage.Rejected) checker.Check(request);
        if (storage.Rejected || !checker.CheckProposal(request))
        {
            var reason = storage.Reason;
            var issues = storage.Issues?.Issues ?? GesChangeIssue.Empty;
            storage.Discard();
            return new GesChangeCheckResult(reason, [], issues);
        }

        var staged = new List<(GesHandle Entry, GesValue Current, GesValue Proposed)>();
        storage.CollectChanges(staged);
        storage.Discard();
        var changes = new GesChangeEntry[staged.Count];
        for (var index = 0; index < changes.Length; index++)
        {
            var (entry, current, proposed) = staged[index];
            changes[index] = new GesChangeEntry(entry, current, proposed, GesChangeChecker.ChangedFields(request, entry));
        }

        return new GesChangeCheckResult(GesTransactionReason.None, GesReadOnlyArray<GesChangeEntry>.FromOwnedArray(changes), GesChangeIssue.Empty);
    }

    // The state that operations on one missing entry create, normalized by the type's field rules; Nothing when they leave none
    // or form no valid state, which the checks of the owner reject. Bases and the overwrite rule do not count here.
    internal static GesValue Created(GesHandleType type, IReadOnlyList<GesChangeOperation> operations)
    {
        var storage = new GesStorage(1, Clock);
        var resolver = new MissingResolver();
        storage.DeclareExternal(type, resolver, false);
        var checker = new GesChangeChecker(storage, new Dictionary<string, GesHandleBinding>(StringComparer.Ordinal) { [type.Name] = new(type, resolver) }, false, true);
        storage.Begin();
        checker.Create(operations);
        var staged = new List<(GesHandle Entry, GesValue Current, GesValue Proposed)>();
        if (!storage.Rejected && storage.CheckProposal()) storage.CollectChanges(staged);
        storage.Discard();
        return staged.Count == 0 ? default : staged[0].Proposed;
    }

    // The operation as a connection whose network trims its client's Texts takes it over (specs/Network.md#trimmed-text): with
    // the Texts of its operand trimmed as the state's schema declares them at its place. The same operation when nothing changes,
    // also for a verb without a Text operand and a place the state does not have, which the checks judge.
    internal static GesChangeOperation Trimmed(GesHandleType type, GesChangeOperation operation)
    {
        if (operation.Verb is not (GesChangeVerb.Set or GesChangeVerb.Append)) return operation;
        var state = type.Resolved.State!;
        var path = operation.Target;
        var operand = operation.Operand;
        GesValue trimmed;
        if (path.IsEntry) trimmed = GesChangeTrim.Record(state, operand);
        else if (GesStatePlaces.Missing(state, path, out var place) != GesTransactionReason.None) return operation;
        else if (operation.Verb == GesChangeVerb.Append || path.EndsInElement) trimmed = GesChangeTrim.Element(place!.Alternatives, operand);
        else trimmed = GesChangeTrim.Value(place!.Alternatives, operand);
        return ReferenceEquals(trimmed.ObjectValue, operand.ObjectValue)
            ? operation
            : new GesChangeOperation(operation.Verb, operation.TypeName, operation.Entry, path, trimmed, operation.Base, operation.Projection);
    }

    // A store without entries.
    private sealed class MissingResolver : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call) => call.SetMissing();

        public IReadOnlyList<GesHandle> Handles(GesHandle? root) => [];
    }

    // The idempotency keys of the working storage never run, so its clock never ticks.
    private static readonly IGesClock Clock = new GesVirtualClock();
}

/// <summary>
/// The caller's view of the state it owns, which <see cref="GesChangeCheck.Check"/> reads (specs/HostRuntime.md#change-checks):
/// the handle type of each name a request changes and the resolver of its committed entries.
/// </summary>
public interface IGesChangeReader
{
    /// <summary>Gives the handle type the caller owns under a name; the check calls it once per name of a request.</summary>
    /// <param name="typeName">The handle type name an operation changes, without <c>@</c>.</param>
    /// <returns>
    /// The type of that name, or <see langword="null"/> when the caller does not own it, which rejects the request with
    /// <see cref="GesTransactionReason.NotOwned"/>; so does a type without state.
    /// </returns>
    GesHandleType? HandleType(string typeName);

    /// <summary>
    /// Gives the resolver of an owned type's committed entries, as an owner registers it with
    /// <see cref="GesHostBuilder.WithHandleResolver"/>; a resolver whose authority is a cache owns nothing and rejects the
    /// request with <see cref="GesTransactionReason.NotOwned"/>.
    /// </summary>
    /// <param name="type">A type <see cref="HandleType"/> gave.</param>
    /// <returns>The resolver.</returns>
    IGesHandleResolver Resolver(GesHandleType type);
}

/// <summary>The result of <see cref="GesChangeCheck.Check"/>: what a request proposes, or why the checks reject it.</summary>
public sealed class GesChangeCheckResult
{
    internal GesChangeCheckResult(GesTransactionReason reason, IReadOnlyList<GesChangeEntry> changes, IReadOnlyList<GesChangeIssue> issues)
    {
        Reason = reason;
        Changes = changes;
        Issues = issues;
    }

    /// <summary>Gets whether the request passes the checks.</summary>
    public bool Accepted => Reason == GesTransactionReason.None;

    /// <summary>Gets the reason the checks reject the request with; <see cref="GesTransactionReason.None"/> when it passes.</summary>
    public GesTransactionReason Reason { get; }

    /// <summary>
    /// Gets one change per entry the request changes, in the order of the first operation on it, with the state before the
    /// request, the proposed state normalized by the type's field rules and the changed field paths; empty when the checks
    /// reject the request or it changes nothing.
    /// </summary>
    public IReadOnlyList<GesChangeEntry> Changes { get; }

    /// <summary>
    /// Gets the issues of a rejection in ascending operation order (specs/HostRuntime.md#answer-issues), as an owner host's
    /// answer carries them: every conflicting operation for <see cref="GesTransactionReason.Conflict"/>, every operation
    /// without a base for <see cref="GesTransactionReason.OverwriteForbidden"/>, and the operation that breaks a field, type,
    /// list or record rule; empty when the request passes or the reason names no operation.
    /// </summary>
    public IReadOnlyList<GesChangeIssue> Issues { get; }
}
