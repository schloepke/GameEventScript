// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Api;

/// <summary>
/// Reads the state of the objects of one handle type for a host (specs/HostRuntime.md#handles). The host calls it
/// synchronously from script execution on its serial path, at most once per object and handler invocation.
/// </summary>
public interface IGesHandleResolver
{
    /// <summary>
    /// Answers one state read with exactly one of <see cref="GesHandleResolveCall.SetState(GesValue)"/>,
    /// <see cref="GesHandleResolveCall.SetState(IGesModel)"/>, <see cref="GesHandleResolveCall.SetDocument(string)"/>, <see cref="GesHandleResolveCall.SetMissing"/>,
    /// <see cref="GesHandleResolveCall.SetNotVisible"/> and <see cref="GesHandleResolveCall.SetUnchanged"/>. The call must not be retained after returning. Throwing ends the
    /// read with <c>runtime.handleResolveFailed</c>.
    /// </summary>
    /// <param name="call">The reusable call holding the handle and receiving the answer.</param>
    void Resolve(GesHandleResolveCall call);

    /// <summary>
    /// Turns the ref a handle read from a document carries into the version it names. The default implementation is
    /// for types without refs: it throws, which <see cref="GameEventScriptHost.ResolveRef(GesHandle)"/> reports as
    /// <c>runtime.handleResolveFailed</c>.
    /// </summary>
    /// <param name="handle">A handle of this resolver's type that carries a ref.</param>
    /// <returns>The version: an integer Number, or Bytes of 20 or 32 bytes for a hash; Nothing when no such ref exists.</returns>
    /// <exception cref="InvalidOperationException">The default implementation: the type has no refs.</exception>
    GesValue ResolveRef(GesHandle handle) => throw new InvalidOperationException($"@{handle.TypeName} has no refs.");

    /// <summary>
    /// Lists the objects a script reads as the store <c>@Name</c>, or the parts of one root as <c>@Name(root)</c>
    /// (specs/HostRuntime.md#stores), in any order and without versions or views. The host calls it at most once per
    /// root and handler invocation and sorts the result into key order. The default implementation is for types that do
    /// not enumerate: it returns <see langword="null"/>, and the store reads as Nothing. Throwing, or a list with a
    /// <see langword="null"/>, a handle of another type or root, or a repeated handle, ends the read with
    /// <c>runtime.handleResolveFailed</c>.
    /// </summary>
    /// <param name="root">The root handle of a type with a part, whose parts to list; <see langword="null"/> for every object of the type.</param>
    /// <returns>The handles, or <see langword="null"/> when the type does not enumerate.</returns>
    IReadOnlyList<GesHandle>? Handles(GesHandle? root) => null;

    /// <summary>
    /// Gets whether the resolver keeps several views of the objects, each with entries and states of its own, as the cache of a
    /// network with several views does (specs/HostRuntime.md#several-views). The host then reads each projection through
    /// the resolver instead of deriving it from a full state, lists a store through <see cref="Handles(GesHandle?, string)"/> and
    /// never calls <see cref="Enumerate"/>. The value must not change; the default is <see langword="false"/>.
    /// </summary>
    bool HasViews => false;

    /// <summary>
    /// Lists the objects of one view, as <see cref="Handles(GesHandle?)"/> does; called only when <see cref="HasViews"/> is
    /// <see langword="true"/>. The default implementation lists without regard to the view.
    /// </summary>
    /// <param name="root">The root handle of a type with a part, whose parts to list; <see langword="null"/> for every object of the type.</param>
    /// <param name="projection">The projection the script reads through, without <c>:</c>; empty without one.</param>
    /// <returns>The handles without versions or views, or <see langword="null"/> when the view does not enumerate or is not kept.</returns>
    IReadOnlyList<GesHandle>? Handles(GesHandle? root, string projection) => Handles(root);

    /// <summary>
    /// Enumerates the objects a script reads as the store <c>@Name</c>, or the parts of one root as <c>@Name(root)</c>,
    /// each with its full state Record, in ascending key order (specs/HostRuntime.md#stores). A handle that carries a
    /// version gives the version of its state. The host takes the entries one at a time as a lazy read reaches them,
    /// at most once per root and handler invocation, checks each state like an answer of
    /// <see cref="Resolve(GesHandleResolveCall)"/> and keeps it for later reads of the invocation; it disposes the
    /// enumerator when the read ends early. The default implementation returns <see langword="null"/>, and the host
    /// lists the store through <see cref="Handles(GesHandle?)"/> and reads each state on its own. Throwing, or an entry
    /// with a <see langword="null"/> handle, a handle of another type or root, or a handle not after the one before it,
    /// ends the read with <c>runtime.handleResolveFailed</c>.
    /// </summary>
    /// <param name="root">The root handle of a type with a part, whose parts to enumerate; <see langword="null"/> for every object of the type.</param>
    /// <returns>The entries in key order, or <see langword="null"/> when the source does not enumerate natively.</returns>
    IEnumerable<(GesHandle Handle, GesValue State)>? Enumerate(GesHandle? root) => null;

    /// <summary>
    /// Answers the state reads of several handles of one type and projection from one List of the current message, the
    /// read handle first and the others in List order. Each call follows the rules of
    /// <see cref="Resolve(GesHandleResolveCall)"/>. The default implementation calls <see cref="Resolve"/> for each call
    /// in order. Throwing ends the read of the first handle with <c>runtime.handleResolveFailed</c>; the others stay
    /// unresolved.
    /// </summary>
    /// <param name="batch">The reusable batch of calls; valid only during this invocation.</param>
    void ResolveMany(GesHandleResolveBatch batch)
    {
        if (batch is null) throw new ArgumentNullException(nameof(batch));
        for (var index = 0; index < batch.Count; index++) Resolve(batch[index]);
    }

    /// <summary>
    /// Gets whether this resolver reads the objects themselves or a copy of another side's objects
    /// (specs/HostRuntime.md#resolver-authority). The default is <see cref="GesHandleAuthority.Authoritative"/>. It tells
    /// whether reads are current, not who may change the objects.
    /// </summary>
    GesHandleAuthority Authority => GesHandleAuthority.Authoritative;

    /// <summary>
    /// Answers <c>h.@cached</c> without reading the state and without asking another side: whether the local store holds
    /// the object, and for a handle that carries a version exactly that version. The host calls it on its serial path at
    /// most once per handle and handler invocation. The default implementation returns <see langword="null"/>: an
    /// authoritative resolver then answers through a state read, a cache through <see langword="false"/>. Throwing ends
    /// the read with <c>runtime.handleResolveFailed</c>.
    /// </summary>
    /// <param name="handle">A handle of this resolver's type, with the version it carries, if any.</param>
    /// <returns>Whether the store holds the object, or <see langword="null"/> to let the host find out.</returns>
    bool? Contains(GesHandle handle) => null;

    /// <summary>
    /// Answers the state reads of the <c>resolved</c> arguments of a message before its handlers run
    /// (specs/HostRuntime.md#resolved-arguments), without blocking. Each call takes an answer of
    /// <see cref="Resolve(GesHandleResolveCall)"/> or <see cref="GesHandleResolveCall.SetPending"/> when the answer
    /// is not current yet; the resolver then calls <see cref="IGesHandleWaiter.Arrived"/> of
    /// <paramref name="waiter"/> once anything it waited for has arrived, and the host asks again for the calls still
    /// pending. The default implementation calls <see cref="ResolveMany(GesHandleResolveBatch)"/>, so every answer is
    /// current. Throwing ends the message's held state with <c>runtime.handleResolveFailed</c>.
    /// </summary>
    /// <param name="batch">The reusable batch of calls; valid only during this invocation.</param>
    /// <param name="waiter">The waiter to notify when a pending answer has arrived; it may be retained until then.</param>
    void ResolveCurrent(GesHandleResolveBatch batch, IGesHandleWaiter waiter) => ResolveMany(batch);

    /// <summary>
    /// Tells a native source of a host (specs/HostRuntime.md#sources) that the entries its scripts watch changed: a
    /// deferred send began or stopped watching the type. The source may ask <see cref="GameEventScriptHost.IsWatched"/>
    /// and <see cref="GameEventScriptHost.WatchedHandles"/> which entries to report through
    /// <see cref="GameEventScriptHost.ReportChanges"/>. The host calls it on its serial path; the default implementation
    /// does nothing. Throwing is reported to the observer as <c>runtime.handleResolveFailed</c>.
    /// </summary>
    /// <param name="host">The host whose watches changed.</param>
    void WatchesChanged(GameEventScriptHost host)
    {
    }
}

/// <summary>
/// Whether a <see cref="IGesHandleResolver"/> reads the objects themselves or a copy of them
/// (specs/HostRuntime.md#resolver-authority).
/// </summary>
public enum GesHandleAuthority
{
    /// <summary>The resolver reads the objects themselves: every read is current and <c>h.@resolved</c> is true.</summary>
    Authoritative,

    /// <summary>
    /// The resolver reads a local copy of another side's objects, such as a network cache: only the <c>resolved</c>
    /// arguments of a message and the handles that came with it are current for its handlers.
    /// </summary>
    Cache,
}

/// <summary>
/// Notified by a <see cref="IGesHandleResolver"/> when an answer it gave as pending in
/// <see cref="IGesHandleResolver.ResolveCurrent"/> has arrived. The host asks again at its next pump.
/// </summary>
public interface IGesHandleWaiter
{
    /// <summary>
    /// Reports that answers have arrived. The resolver calls it from the host's serial path, for example while the
    /// host pumps its network connection; it does nothing but mark the host's held messages for another ask.
    /// </summary>
    void Arrived();
}

/// <summary>
/// The state reads a host asks a <see cref="IGesHandleResolver"/> to answer together
/// (<see cref="IGesHandleResolver.ResolveMany"/>). The host reuses the instance and its calls; they are valid only during
/// the synchronous invocation.
/// </summary>
public sealed class GesHandleResolveBatch
{
    private readonly List<GesHandleResolveCall> _calls = new();
    private int _count;

    internal GesHandleResolveBatch()
    {
    }

    /// <summary>Gets the number of calls, at least one during an invocation.</summary>
    public int Count => _count;

    /// <summary>Gets a call; the first is the read that started the batch.</summary>
    /// <param name="index">The zero-based index, less than <see cref="Count"/>.</param>
    /// <returns>The call.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the batch.</exception>
    public GesHandleResolveCall this[int index] => (uint)index < (uint)_count ? _calls[index] : throw new ArgumentOutOfRangeException(nameof(index));

    // The projection plans of the host that owns the batch, which its calls use (specs/HostRuntime.md#lazy-records).
    internal GesProjectedRecordPlans? Projections { get; init; }

    internal GesHandleResolveCall Add(GesHandle handle, GesHandleType handleType, GesSchema? projection, int party, GesValue heldVersion = default, GesValue partyValues = default)
    {
        if (_count == _calls.Count) _calls.Add(new GesHandleResolveCall { Projections = Projections });
        var call = _calls[_count++];
        call.Begin(handle, handleType, projection, party, heldVersion, partyValues);
        return call;
    }

    internal void End()
    {
        for (var index = 0; index < _count; index++) _calls[index].End();
        _count = 0;
    }
}

/// <summary>
/// One state read a host asks a <see cref="IGesHandleResolver"/> to answer. The host reuses the instance; it is valid
/// only during the synchronous <see cref="IGesHandleResolver.Resolve"/> call.
/// </summary>
public sealed class GesHandleResolveCall
{
    // The projection plans of the host that owns the call: with them, the check projects a lazy state lazily
    // (specs/HostRuntime.md#lazy-records); without them it projects eagerly.
    internal GesProjectedRecordPlans? Projections { get; init; }

    internal enum AnswerKind : byte
    {
        None,
        State,
        Document,
        Model,
        Missing,
        NotVisible,
        Unchanged,
        Pending,
        Several,
    }

    private GesHandle? _handle;
    private GesHandleType? _handleType;
    private GesSchema? _projection;
    private int _party;
    private bool _repeated;
    private GesValue _heldVersion;
    private GesValue _partyValues;

    // The party values of a read without any: an empty Map, shared by every call.
    private static readonly GesValue NoPartyValues = GesValue.GesMap([], []);

    internal GesHandleResolveCall()
    {
    }

    /// <summary>
    /// Creates a call that native code passes to a resolver itself (<see cref="IGesHandleResolver.Resolve"/>), to read its
    /// answer, such as <see cref="Model"/>, afterwards. The call stays valid until it is passed to a host.
    /// </summary>
    /// <param name="handle">The handle whose state is read, with the version it carries, if any.</param>
    /// <param name="handleType">The handle type registered with the resolver.</param>
    /// <param name="projection">The projection to read through, or <see langword="null"/> for the full view.</param>
    /// <param name="party">The party the read is for: 0 for the host itself.</param>
    /// <param name="heldVersion">
    /// The version of the answer the caller holds for this read, so the resolver may answer <see cref="SetUnchanged"/>;
    /// Nothing when it holds none.
    /// </param>
    /// <param name="partyValues">
    /// The party values of the reading party as a Map keyed by their names, which <see cref="PartyValues"/> passes on
    /// unchecked; Nothing for none.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="handle"/> or <paramref name="handleType"/> is <see langword="null"/>.</exception>
    public GesHandleResolveCall(GesHandle handle, GesHandleType handleType, GesSchema? projection = null, int party = 0, GesValue heldVersion = default, GesValue partyValues = default)
        => Begin(handle ?? throw new ArgumentNullException(nameof(handle)), handleType ?? throw new ArgumentNullException(nameof(handleType)), projection, party, heldVersion, partyValues);

    /// <summary>Gets the handle whose state is read, with the version it carries, if any.</summary>
    /// <exception cref="InvalidOperationException">The call is used outside its resolver invocation.</exception>
    public GesHandle Handle => _handle ?? throw new InvalidOperationException("The resolve call is only valid during its resolver invocation.");

    /// <summary>Gets the handle type registered with the resolver, whose state schema the answer must fit.</summary>
    /// <exception cref="InvalidOperationException">The call is used outside its resolver invocation.</exception>
    public GesHandleType HandleType => _handleType ?? throw new InvalidOperationException("The resolve call is only valid during its resolver invocation.");

    /// <summary>
    /// Gets the projection the script reads through, or <see langword="null"/> for the full view. The answer may be the
    /// full state or the state of this projection or of a projection between them; the host narrows it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The call is used outside its resolver invocation.</exception>
    public GesSchema? Projection => _handle is null ? throw new InvalidOperationException("The resolve call is only valid during its resolver invocation.") : _projection;

    /// <summary>Gets the party the read is for: 0 for the host itself, otherwise the host-local number of a network party.</summary>
    /// <exception cref="InvalidOperationException">The call is used outside its resolver invocation.</exception>
    public int Party => _handle is null ? throw new InvalidOperationException("The resolve call is only valid during its resolver invocation.") : _party;

    /// <summary>
    /// Gets the <see href="https://gameeventscript.org/docs/reference/network/#party-values">party values</see> of the reading
    /// party: a Map from each set party value's name to its value, empty for the host's own reads and for a connection
    /// without set party values. A network owner passes those its connection holds, so a resolver that applies a stricter
    /// rule of its own reads the same values (specs/Network.md#visibility-rules).
    /// </summary>
    /// <exception cref="InvalidOperationException">The call is used outside its resolver invocation.</exception>
    public GesValue PartyValues => _handle is null ? throw new InvalidOperationException("The resolve call is only valid during its resolver invocation.") : _partyValues;

    /// <summary>
    /// Gets whether <see cref="IGesHandleResolver.ResolveCurrent"/> asks again for a call it answered pending, after the
    /// waiter reported an arrival: an answer that arrived since then is current. False for every other call.
    /// </summary>
    /// <exception cref="InvalidOperationException">The call is used outside its resolver invocation.</exception>
    public bool Repeated => _handle is null ? throw new InvalidOperationException("The resolve call is only valid during its resolver invocation.") : _repeated;

    /// <summary>
    /// Gets the version of the answer the asker holds for exactly this read (handle, projection and party), or Nothing
    /// when it holds none or the type has no versions (specs/HostRuntime.md#unchanged-answers). While the object has not
    /// changed since that version for this read, the resolver may answer <see cref="SetUnchanged"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The call is used outside its resolver invocation.</exception>
    public GesValue HeldVersion => _handle is null ? throw new InvalidOperationException("The resolve call is only valid during its resolver invocation.") : _heldVersion;

    /// <summary>
    /// Gets whether the resolver answered <see cref="SetUnchanged"/>. Native code that passed its own call to a resolver
    /// reads the answer here.
    /// </summary>
    public bool Unchanged => Answer == AnswerKind.Unchanged;

    internal AnswerKind Answer { get; private set; }
    internal GesValue Record { get; private set; }

    /// <summary>
    /// Gets the model the resolver answered with <see cref="SetState(IGesModel)"/>, or <see langword="null"/> for any other
    /// answer. Native code that passed its own call to a resolver reads the answer here.
    /// </summary>
    public IGesModel? Model { get; private set; }
    internal string? Text { get; private set; }
    internal GesValue Version { get; private set; }

    // Whether the answer of a versioned type comes from a store that hides its versions: the state is read without one.
    internal bool Unversioned { get; private set; }

    // Whether the state answer is a committed state of a host's own storage, which the check takes as it is.
    internal bool Committed { get; private set; }

    // Answers with a committed state of a host's own storage (specs/HostRuntime.md#reading-the-storage).
    internal void SetCommitted(GesValue state, GesValue version)
    {
        Set(AnswerKind.State, state, null, version);
        Committed = Answer == AnswerKind.State;
    }

    /// <summary>Answers with the state as a Record of the state schema.</summary>
    /// <param name="record">The state Record.</param>
    public void SetState(GesValue record) => Set(AnswerKind.State, record, null, default);

    /// <summary>Answers with the state as a Record of the state schema and the version of the object it describes.</summary>
    /// <param name="record">The state Record.</param>
    /// <param name="version">The version: an integer Number for a revision, Bytes for a hash.</param>
    /// <exception cref="ArgumentException"><paramref name="version"/> is not Nothing and the type has no <c>versioned by</c>.</exception>
    public void SetState(GesValue record, GesValue version) => Set(AnswerKind.State, record, null, version);

    /// <summary>
    /// Answers with the state as a generated model of the state schema, or of the read projection or one between them
    /// (specs/HostRuntime.md#model-answers). The host keeps the model's <see cref="IGesModel.ToGesValue"/> without checking
    /// it, unless the host checks models (<see cref="GesHostBuilder.WithModelChecks(bool)"/>).
    /// </summary>
    /// <param name="model">The model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <see langword="null"/>.</exception>
    public void SetState(IGesModel model) => SetModel(model, default);

    /// <summary>Answers with the state as a generated model and the version of the object it describes.</summary>
    /// <param name="model">The model.</param>
    /// <param name="version">The version: an integer Number for a revision, Bytes for a hash.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="version"/> is not Nothing and the type has no <c>versioned by</c>.</exception>
    public void SetState(IGesModel model, GesValue version) => SetModel(model, version);

    /// <summary>Answers with the state as <c>.gesd</c> document text whose schema header names the state schema.</summary>
    /// <param name="text">The document text.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public void SetDocument(string text) => Set(AnswerKind.Document, default, text ?? throw new ArgumentNullException(nameof(text)), default);

    /// <summary>Answers with the state as <c>.gesd</c> document text and the version of the object it describes.</summary>
    /// <param name="text">The document text.</param>
    /// <param name="version">The version: an integer Number for a revision, Bytes for a hash.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="version"/> is not Nothing and the type has no <c>versioned by</c>.</exception>
    public void SetDocument(string text, GesValue version) => Set(AnswerKind.Document, default, text ?? throw new ArgumentNullException(nameof(text)), version);

    /// <summary>Answers that the object does not exist: its state reads give <c>nothing</c>.</summary>
    public void SetMissing() => Set(AnswerKind.Missing, default, null, default);

    /// <summary>
    /// Answers that the asking party may not see the object: its state reads give <c>nothing</c>, as for a missing
    /// object, and the host reports <c>runtime.handleNotVisible</c> to its observer.
    /// </summary>
    public void SetNotVisible() => Set(AnswerKind.NotVisible, default, null, default);

    /// <summary>
    /// Answers that the answer the asker holds, the one of <see cref="HeldVersion"/>, is still current for this read, so the
    /// host keeps it without a new state (specs/HostRuntime.md#unchanged-answers). The version must cover everything the
    /// answer depends on. Without a held version, or for a type without versions, the read fails with
    /// <c>runtime.invalidHandleState</c>.
    /// </summary>
    public void SetUnchanged() => Set(AnswerKind.Unchanged, default, null, default);

    /// <summary>
    /// Answers that the state is not current yet, only from <see cref="IGesHandleResolver.ResolveCurrent"/>: the
    /// resolver notifies the waiter once it arrives. Any other resolver method that answers pending fails with
    /// <c>runtime.invalidHandleState</c>.
    /// </summary>
    public void SetPending() => Set(AnswerKind.Pending, default, null, default);

    internal void Begin(GesHandle handle, GesHandleType handleType, GesSchema? projection, int party, GesValue heldVersion = default, GesValue partyValues = default)
    {
        _handle = handle;
        _handleType = handleType;
        _projection = projection;
        _party = party;
        _partyValues = partyValues.IsNothing ? NoPartyValues : partyValues;
        _repeated = false;
        _heldVersion = handleType.Version == GesHandleVersionKind.None ? default : heldVersion;
        Answer = AnswerKind.None;
        Record = default;
        Model = null;
        Text = null;
        Version = default;
        Unversioned = false;
        Committed = false;
    }

    // Drops the references the call holds, so that it keeps no state, model or text alive between invocations. Scalars stay:
    // Begin sets every one of them, and a public member read outside the invocation fails on the absent handle (Doctrine-2,
    // R9). Held version and version may hold Bytes.
    internal void End()
    {
        _handle = null;
        _handleType = null;
        _projection = null;
        _partyValues = default;
        _heldVersion = default;
        Record = default;
        Model = null;
        Text = null;
        Version = default;
    }

    internal void MarkRepeated() => _repeated = true;

    // Answers with a state whose version the store it comes from hides (specs/Network.md#reading-handles).
    internal void SetUnversioned(GesValue record)
    {
        Set(AnswerKind.State, record, null, default);
        Unversioned = true;
    }

    private void SetModel(IGesModel model, GesValue version)
    {
        if (model is null) throw new ArgumentNullException(nameof(model));
        Set(AnswerKind.Model, default, null, version);
        Model = model;
    }

    private void Set(AnswerKind answer, GesValue record, string? text, GesValue version)
    {
        if (_handle is null) throw new InvalidOperationException("The resolve call is only valid during its resolver invocation.");
        if (!version.IsNothing && _handleType!.Version == GesHandleVersionKind.None) throw new ArgumentException($"@{_handleType.Name} has no version.", nameof(version));
        Answer = Answer == AnswerKind.None ? answer : AnswerKind.Several;
        Record = record;
        Model = null;
        Text = text;
        Version = version;
        Committed = false;
    }
}

/// <summary>
/// Thrown by <see cref="GameEventScriptHost.ResolveRef"/> when a ref cannot be turned into a version.
/// </summary>
public sealed class GesHandleException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="code">The stable code, such as <c>runtime.handleResolveFailed</c>.</param>
    /// <param name="symbol">The handle's text form.</param>
    /// <param name="message">An explanation for people; informative text.</param>
    /// <param name="innerException">The resolver's exception, if any.</param>
    public GesHandleException(string code, string symbol, string message, Exception? innerException = null) : base(message, innerException)
    {
        Code = code ?? throw new ArgumentNullException(nameof(code));
        Symbol = symbol ?? throw new ArgumentNullException(nameof(symbol));
    }

    /// <summary>Gets the stable code, <c>runtime.handleResolveFailed</c>.</summary>
    public string Code { get; }

    /// <summary>Gets the handle's text form.</summary>
    public string Symbol { get; }
}
