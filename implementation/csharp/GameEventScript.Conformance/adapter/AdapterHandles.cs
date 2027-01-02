// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Tests.Conformance;

// The per-case handle setup: the handle types the compiler and the host know, and the scripted resolver answers
// (specs/Conformance/MarkdownFormat.md#handle-setup).
internal sealed class AdapterHandles
{
    private readonly JsonElement _store;
    private readonly List<IGesHandleWaiter> _waiters = new();
    // The states the sources hold apart from the scripted answers: what a host committed or a step reported; Nothing for a
    // removed entry. They answer reads in place of the scripted answers.
    private readonly Dictionary<GesHandle, GesValue> _states = new();
    // What the store listeners heard and what the scripted sources read of their watches, in call order, for one phase.
    private readonly List<object> _storeChanges = new();
    private readonly List<object> _sourceWatches = new();
    // The commit writer of the case; null without one.
    private RecordingWriter? _writer;
    // The handle texts the cache resolvers hold: the case's held handles and the initial states accepted subscriptions filled.
    private HashSet<string> _held = new(StringComparer.Ordinal);

    // The types whose cache resolver keeps several views (specs/HostRuntime.md#several-views), by name.
    private readonly Dictionary<string, ScriptedViews> _views = new(StringComparer.Ordinal);

    // The types the host owns through a store, a source or an authoritative resolver, with what reads them; the reader of
    // the change check (specs/HostRuntime.md#change-checks).
    private readonly Dictionary<string, (GesHandleType Type, IGesHandleResolver Resolver)> _owned = new(StringComparer.Ordinal);

    // The leases the host enforces with their traced policy and listener; null without any.
    private GesLeases? _leases;
    private GameEventScriptConformanceLeases? _observedLeases;

    private AdapterHandles(JsonElement store) => _store = store;

    // The lease type a submitted request names its session for.
    internal GesHandleType? LeaseType => _leases?.Type;

    // Runs one step on the leases of the host.
    internal bool StepLeases(JsonElement step)
    {
        if (_leases is null) return false;
        _observedLeases!.Step(_leases, step);
        return true;
    }

    // The reader of the change check over the types the host owns, as registered.
    internal IGesChangeReader Reader => new OwnedReader(_owned);

    internal static AdapterHandles? From(JsonElement test) => test.TryGetProperty("handles", out var store) ? new AdapterHandles(store) : null;

    internal static void Validate(JsonElement store)
    {
        Fields(
            store,
            "schemas",
            "hostSchemas",
            "resolvers",
            "answers",
            "refAnswers",
            "resolveRefs",
            "stores",
            "lists",
            "enumerable",
            "caches",
            "views",
            "held",
            "access",
            "sources",
            "storage",
            "streams",
            "validators",
            "participants",
            "changeTimeoutMicroseconds",
            "compensationWindowMicroseconds",
            "routes",
            "listeners",
            "leases",
            "commitWriter",
            "storeDocumentLimits");
        _ = SchemaApiObservations.DocumentLimits(store.GetProperty("storeDocumentLimits"));
        AdapterChanges.Validate(store);
        if (store.GetProperty("listeners").ValueKind != JsonValueKind.Object || store.GetProperty("listeners").EnumerateObject().Any(item =>
                item.Value.ValueKind != JsonValueKind.Array || item.Value.GetArrayLength() == 0 || item.Value.EnumerateArray().Any(mode => mode.ValueKind != JsonValueKind.String || mode.GetString() is not ("record" or "fail"))))
            throw new ArgumentException("Invalid store listeners.");
        var writes = store.GetProperty("commitWriter");
        if (writes.ValueKind != JsonValueKind.Null
            && (writes.ValueKind != JsonValueKind.Array || writes.GetArrayLength() == 0 || writes.EnumerateArray().Any(mode => mode.ValueKind != JsonValueKind.String || mode.GetString() is not ("write" or "fail"))))
            throw new ArgumentException("Invalid commit writer.");
        _ = Parse(store.GetProperty("schemas"));
        if (store.GetProperty("access").ValueKind != JsonValueKind.Object) throw new ArgumentException("Invalid access marks.");
        foreach (var mark in store.GetProperty("access").EnumerateObject()) _ = Access(mark.Value.GetString());
        if (store.GetProperty("sources").ValueKind != JsonValueKind.Array) throw new ArgumentException("Invalid source list.");
        if (store.GetProperty("storage").ValueKind != JsonValueKind.Array) throw new ArgumentException("Invalid storage list.");
        if (store.GetProperty("streams").ValueKind != JsonValueKind.Array) throw new ArgumentException("Invalid streaming list.");
        _ = Parse(store.GetProperty("hostSchemas"));
        var resolvers = store.GetProperty("resolvers");
        if (resolvers.ValueKind is not (JsonValueKind.Null or JsonValueKind.Array)) throw new ArgumentException("Invalid resolver list.");
        foreach (var answer in store.GetProperty("answers").EnumerateArray())
        {
            Fields(answer, "handle", "answer", "text", "version");
            _ = GesHandle.Parse(answer.GetProperty("handle").GetString()!);
            if (answer.GetProperty("answer").GetString() is not ("document" or "record" or "model" or "missing" or "notVisible" or "unchanged" or "fail" or "pending" or "stalled")) throw new ArgumentException("Invalid handle answer.");
        }

        foreach (var answer in store.GetProperty("refAnswers").EnumerateArray())
        {
            Fields(answer, "ref", "answer", "version");
            if (GesHandle.Parse(answer.GetProperty("ref").GetString()!).Ref.IsNothing) throw new ArgumentException("A ref answer names no ref.");
            if (answer.GetProperty("answer").GetString() is not ("version" or "missing" or "fail")) throw new ArgumentException("Invalid ref answer.");
        }

        foreach (var reference in store.GetProperty("resolveRefs").EnumerateArray()) _ = GesHandle.Parse(reference.GetString()!);
        foreach (var listing in store.GetProperty("lists").EnumerateArray())
        {
            Fields(listing, "type", "root", "handles");
            if (listing.GetProperty("root").ValueKind != JsonValueKind.Null) _ = GesHandle.Parse(listing.GetProperty("root").GetString()!);
            foreach (var handle in listing.GetProperty("handles").EnumerateArray()) _ = GesHandle.Parse(handle.GetString()!);
        }

        foreach (var handle in store.GetProperty("held").EnumerateArray()) _ = GesHandle.Parse(handle.GetString()!);
        if (store.GetProperty("caches").ValueKind != JsonValueKind.Array) throw new ArgumentException("Invalid cache list.");
        foreach (var type in store.GetProperty("views").EnumerateObject())
            foreach (var view in type.Value.EnumerateObject())
                foreach (var entry in view.Value.EnumerateObject())
                {
                    _ = GesHandle.Parse(entry.Name);
                    _ = GesValue.ParseLiteralStrict(entry.Value.GetString()!) ?? throw new ArgumentException("The view's record is no data literal.");
                }

        if (store.GetProperty("enumerable").ValueKind is not (JsonValueKind.Null or JsonValueKind.Array)) throw new ArgumentException("Invalid enumerable list.");
        if (store.GetProperty("stores").ValueKind is not (JsonValueKind.Null or JsonValueKind.Object)) throw new ArgumentException("Invalid host stores.");
    }

    // Imports every handle type of the case's schemas and the modules that GES ships and tells the compiler the access marks and, when the case says so, the types the
    // host enumerates.
    internal GesSchemaSet Schemas => Parse(_store.GetProperty("schemas"));

    internal void Configure(GesProgramBuilder builder)
    {
        GameEventScriptConformanceEnvironment.Configure(builder, Parse(_store.GetProperty("schemas")));
        foreach (var mark in _store.GetProperty("access").EnumerateObject()) builder.WithHandleAccess(Access(mark.Value.GetString()), mark.Name);
        var enumerable = _store.GetProperty("enumerable");
        if (enumerable.ValueKind == JsonValueKind.Array) builder.WithEnumerableHandleTypes(enumerable.EnumerateArray().Select(name => name.GetString()!));
    }

    // The same for a validation without the compiler.
    internal void Configure(GesScriptValidator validator)
    {
        GameEventScriptConformanceEnvironment.Configure(validator, Parse(_store.GetProperty("schemas")));
        foreach (var mark in _store.GetProperty("access").EnumerateObject()) validator.WithHandleAccess(Access(mark.Value.GetString()), mark.Name);
        var enumerable = _store.GetProperty("enumerable");
        if (enumerable.ValueKind == JsonValueKind.Array) validator.WithEnumerableHandleTypes(enumerable.EnumerateArray().Select(name => name.GetString()!));
    }

    // Registers a fresh scripted resolver for every selected type of the host store.
    internal void Register(GesHostBuilder builder, IGesClock clock)
    {
        var resolvers = _store.GetProperty("resolvers");
        var selected = resolvers.ValueKind == JsonValueKind.Null ? null : resolvers.EnumerateArray().Select(name => name.GetString()!).ToHashSet(StringComparer.Ordinal);
        var answers = new Dictionary<GesHandle, List<JsonElement>>();
        foreach (var answer in _store.GetProperty("answers").EnumerateArray())
        {
            var handle = GesHandle.Parse(answer.GetProperty("handle").GetString()!);
            if (!answers.TryGetValue(handle, out var list)) answers.Add(handle, list = new List<JsonElement>());
            list.Add(answer);
        }

        // A ref is part of the text form but not of handle equality, so ref answers are found by text.
        var refAnswers = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var answer in _store.GetProperty("refAnswers").EnumerateArray())
            refAnswers[GesHandle.Parse(answer.GetProperty("ref").GetString()!).ToString()] = answer;

        var lists = new Dictionary<(string Type, GesHandle? Root), GesHandle[]>();
        foreach (var listing in _store.GetProperty("lists").EnumerateArray())
        {
            var root = listing.GetProperty("root").ValueKind == JsonValueKind.Null ? null : GesHandle.Parse(listing.GetProperty("root").GetString()!);
            lists.Add((listing.GetProperty("type").GetString()!, root), listing.GetProperty("handles").EnumerateArray().Select(handle => GesHandle.Parse(handle.GetString()!)).ToArray());
        }

        // A store read from the case's files answers for its own type in place of the scripted resolver.
        var set = Parse(_store.GetProperty("hostSchemas"));
        var stores = _store.GetProperty("stores").ValueKind == JsonValueKind.Object
            ? SchemaApiObservations.ReadStores(set, _store.GetProperty("stores")).ToDictionary(store => store.Type.Name, StringComparer.Ordinal)
            : new Dictionary<string, GesStore>(StringComparer.Ordinal);
        var calls = new Dictionary<GesHandle, int>();
        var caches = _store.GetProperty("caches").EnumerateArray().Select(name => name.GetString()!).ToHashSet(StringComparer.Ordinal);
        // Handle equality ignores the version, so a pinned handle is held only in exactly the text form's version.
        var held = _held = _store.GetProperty("held").EnumerateArray().Select(handle => GesHandle.Parse(handle.GetString()!).ToString()).ToHashSet(StringComparer.Ordinal);
        var sources = _store.GetProperty("sources").EnumerateArray().Select(name => name.GetString()!).ToHashSet(StringComparer.Ordinal);
        var storage = _store.GetProperty("storage").EnumerateArray().Select(name => name.GetString()!).ToHashSet(StringComparer.Ordinal);
        var streams = _store.GetProperty("streams").EnumerateArray().Select(name => name.GetString()!).ToHashSet(StringComparer.Ordinal);
        var routed = _store.GetProperty("routes");
        foreach (var type in set.HandleTypes)
        {
            if (_store.GetProperty("leases") is { ValueKind: JsonValueKind.Object } setup && setup.GetProperty("type").GetString() == type.Name)
            {
                _observedLeases = GameEventScriptConformanceLeases.Create(type, clock, setup, out _leases);
                builder.WithLeases(_leases);
                continue;
            }

            // Another host owns a routed type, so only a cache resolver may serve it here.
            if (routed.TryGetProperty(type.Name, out _) && !caches.Contains(type.Name)) continue;
            if (storage.Contains(type.Name)) builder.WithHandleStorage(type);
            else if (_store.GetProperty("views").TryGetProperty(type.Name, out var views))
            {
                var resolver = new ScriptedViews(type, views);
                _views[type.Name] = resolver;
                builder.WithHandleResolver(type, resolver);
            }
            else if (stores.TryGetValue(type.Name, out var store))
            {
                builder.WithHandleResolver(type, store);
                _owned[type.Name] = (type, store);
            }
            else if (sources.Contains(type.Name))
            {
                var source = new ScriptedSource(new ScriptedResolver(type.Name, answers, refAnswers, lists, calls, null, _waiters, _states, streams.Contains(type.Name), _sourceWatches), _states);
                builder.WithHandleSource(type, source);
                _owned[type.Name] = (type, source);
            }
            else if (selected is null || selected.Contains(type.Name))
            {
                var cache = caches.Contains(type.Name) ? held : null;
                var resolver = new ScriptedResolver(type.Name, answers, refAnswers, lists, calls, cache, _waiters, _states, streams.Contains(type.Name), _sourceWatches);
                builder.WithHandleResolver(type, resolver);
                _owned[type.Name] = (type, resolver);
            }
        }

        foreach (var item in _store.GetProperty("listeners").EnumerateObject())
            foreach (var mode in item.Value.EnumerateArray())
                builder.WithStoreListener(item.Name, new RecordingListener(_storeChanges, mode.GetString() == "fail"));
        if (SchemaApiObservations.DocumentLimits(_store.GetProperty("storeDocumentLimits")) is { } limits) builder.WithStoreDocumentLimits(limits);
        if (_store.GetProperty("commitWriter") is { ValueKind: JsonValueKind.Array } writes)
            builder.WithCommitWriter(_writer = new RecordingWriter(writes.EnumerateArray().Select(mode => mode.GetString() == "fail").ToArray()));
    }

    internal void Clear()
    {
        _storeChanges.Clear();
        _sourceWatches.Clear();
        _writer?.Commits.Clear();
        _ = _observedLeases?.TakeTrace();
    }

    internal void Capture(Dictionary<string, object> observation)
    {
        observation["storeChanges"] = _storeChanges.ToArray();
        observation["sourceWatches"] = _sourceWatches.ToArray();
        observation["leases"] = _observedLeases?.TakeTrace() ?? [];
        observation["commits"] = _writer?.Commits.ToArray() ?? [];
    }

    // Whether the host prints its storage as the commit writer printed it in its last call.
    internal bool PrintsLastCommit(GameEventScriptHost host) => _writer?.Printed is { } printed && host.PrintStores() == printed;

    // Checks one reported batch: each change names a handle, its kind and, unless removed, its record literal.
    internal static void ValidateReport(JsonElement changes)
    {
        if (changes.ValueKind != JsonValueKind.Array || changes.GetArrayLength() == 0) throw new ArgumentException("Invalid reported batch.");
        foreach (var change in changes.EnumerateArray()) _ = Change(change);
    }

    // Reports the batch to the host as one call and, once the host took it, makes the sources answer its states; a batch
    // the host rejects reports false and changes no state.
    internal bool Report(GameEventScriptHost host, JsonElement changes)
    {
        var batch = changes.EnumerateArray().Select(Change).ToArray();
        try
        {
            host.ReportChanges(batch);
        }
        catch (ArgumentException)
        {
            return false;
        }

        foreach (var change in batch)
        {
            var state = change.Kind == GesHandleChangeKind.Removed ? default : change.State;
            if (_views.TryGetValue(change.Handle.TypeName, out var views)) views.Set(change.Projection, change.Handle, state);
            else _states[change.Handle] = state;
        }

        return true;
    }

    // Checks one accepted subscription: its target as `@Type`, `root <handle>` or a handle text, and the initial state it fills.
    internal static void ValidateAccept(JsonElement accepted)
    {
        if (accepted.ValueKind != JsonValueKind.Object || accepted.EnumerateObject().Any(property => property.Name is not ("target" or "fill" or "projection")))
            throw new ArgumentException("Invalid accepted subscription.");
        _ = Target(accepted);
        foreach (var entry in accepted.GetProperty("fill").EnumerateArray())
        {
            Fields(entry, "handle", "record");
            _ = GesHandle.Parse(entry.GetProperty("handle").GetString()!);
            _ = GesValue.ParseLiteralStrict(entry.GetProperty("record").GetString()!) ?? throw new ArgumentException("The filled record is no data literal.");
        }
    }

    // Fills the caches with an accepted subscription's initial state without reporting it, as a network applies an answer,
    // then reports the acceptance to the host.
    internal bool Accept(GameEventScriptHost host, JsonElement accepted)
    {
        foreach (var entry in accepted.GetProperty("fill").EnumerateArray())
        {
            var handle = GesHandle.Parse(entry.GetProperty("handle").GetString()!);
            var record = GesValue.ParseLiteralStrict(entry.GetProperty("record").GetString()!)!.Value;
            if (_views.TryGetValue(handle.TypeName, out var views))
            {
                views.Set(Projection(accepted), handle, record);
                continue;
            }

            _held.Add(handle.ToString());
            _states[handle] = record;
        }

        return host.AcceptSubscription(Target(accepted));
    }

    // A target text `root <handle>` names a root's parts, one without a key a store; otherwise the handle names an entry.
    private static GesSubscriptionTarget Target(JsonElement accepted)
    {
        var text = accepted.GetProperty("target").GetString()!;
        var projection = Projection(accepted);
        if (text.StartsWith("root ", StringComparison.Ordinal)) return GesSubscriptionTarget.ForHandle(GesHandle.Parse(text.Substring(5)), true, projection);
        return text.Contains(':') ? GesSubscriptionTarget.ForHandle(GesHandle.Parse(text), false, projection) : GesSubscriptionTarget.ForStore(text.StartsWith('@') ? text.Substring(1) : throw new ArgumentException("Invalid target."), projection);
    }

    // Writes the proposed states an accepting participant applies and reports them to the host: an entry without a current
    // state is created, one without a proposed state removed.
    internal void Apply(GameEventScriptHost host, IReadOnlyList<GesChangeEntry> changes)
    {
        var batch = changes.Select(change => change.Proposed.IsNothing ? new GesHandleChange(GesHandleChangeKind.Removed, change.Entry)
            : new GesHandleChange(change.Current.IsNothing ? GesHandleChangeKind.Created : GesHandleChangeKind.Changed, change.Entry, change.Proposed)).ToArray();
        host.ReportChanges(batch);
        foreach (var change in batch) _states[change.Handle] = change.Kind == GesHandleChangeKind.Removed ? default : change.State;
    }

    // The change decisions of the setup, registered on the host builder.
    internal void RegisterChanges(GesHostBuilder builder, AdapterChanges changes) => changes.Register(builder, _store, Parse(_store.GetProperty("hostSchemas")).HandleTypes);

    private static GesHandleChange Change(JsonElement change)
    {
        if (change.ValueKind != JsonValueKind.Object || change.EnumerateObject().Any(property => property.Name is not ("handle" or "kind" or "record" or "projection")))
            throw new ArgumentException("Invalid reported change.");
        var handle = GesHandle.Parse(change.GetProperty("handle").GetString()!);
        var kind = change.GetProperty("kind").GetString() switch
        {
            "created" => GesHandleChangeKind.Created,
            "changed" => GesHandleChangeKind.Changed,
            "removed" => GesHandleChangeKind.Removed,
            _ => throw new ArgumentException("Invalid reported change kind."),
        };
        var hasRecord = change.TryGetProperty("record", out var record);
        if (hasRecord == (kind == GesHandleChangeKind.Removed)) throw new ArgumentException("A reported change has a record exactly unless it removes.");
        if (!hasRecord) return new GesHandleChange(kind, handle, default, Projection(change));
        var state = GesValue.ParseLiteralStrict(record.GetString()!) ?? throw new ArgumentException("The reported record is no data literal.");
        return new GesHandleChange(kind, handle, state, Projection(change));
    }

    // The view a reported change or an accepted subscription names; none without the field.
    private static string Projection(JsonElement element) => element.TryGetProperty("projection", out var projection) ? projection.GetString()! : "";

    // The views of a type with several, for its route; null for any other type.
    internal ScriptedViews? Views(string typeName) => _views.TryGetValue(typeName, out var views) ? views : null;

    // Reports to the host that every answer given as pending has arrived; the host asks again at its next pump.
    internal void Arrive()
    {
        foreach (var waiter in _waiters) waiter.Arrived();
        _waiters.Clear();
    }

    // Resolves each scripted ref through the started host, in order: the returned handle or Nothing, or the failure.
    internal object[] ResolveRefs(GameEventScriptHost host)
    {
        var results = new List<object>();
        foreach (var item in _store.GetProperty("resolveRefs").EnumerateArray())
        {
            var text = item.GetString()!;
            try
            {
                var resolved = host.ResolveRef(GesHandle.Parse(text));
                results.Add(new { @ref = text, value = resolved is null ? RuntimeValues.Encode(default) : RuntimeValues.Encode(GesValue.GesHandle(resolved)) });
            }
            catch (GesHandleException exception)
            {
                results.Add(new { @ref = text, error = new { phase = "runtime", code = exception.Code, symbol = exception.Symbol } });
            }
        }

        return results.ToArray();
    }

    private static GesHandleAccess Access(string? mark) => mark switch
    {
        "writable" => GesHandleAccess.Writable,
        "acceptsChanges" => GesHandleAccess.AcceptsChanges,
        "readOnly" => GesHandleAccess.ReadOnly,
        "cached" => GesHandleAccess.Cached,
        _ => throw new ArgumentException("Invalid access mark."),
    };

    private static GesSchemaSet Parse(JsonElement schemas)
        => GesSchemaSet.Parse(schemas.EnumerateArray().Select((text, index) => new GesSchemaSource($"handles-{index + 1}.gess", text.GetString()!)).ToArray());

    private static void Fields(JsonElement element, params string[] allowed)
    {
        if (element.ValueKind != JsonValueKind.Object || element.EnumerateObject().Any(property => !allowed.Contains(property.Name, StringComparer.Ordinal)))
            throw new ArgumentException("Unknown field or invalid object.");
        foreach (var name in allowed) _ = element.GetProperty(name);
    }

    // A cache with several views of a type: each listed view holds the entries and states the case or its actions gave it, and
    // a projection without a view of its own reads none. The state schema's name is the full state.
    internal sealed class ScriptedViews : IGesHandleResolver
    {
        private readonly Dictionary<string, Dictionary<GesHandle, GesValue>> _entries = new(StringComparer.Ordinal);

        internal ScriptedViews(GesHandleType type, JsonElement views)
        {
            foreach (var view in views.EnumerateObject())
            {
                var entries = new Dictionary<GesHandle, GesValue>();
                foreach (var entry in view.Value.EnumerateObject()) entries[GesHandle.Parse(entry.Name)] = GesValue.ParseLiteralStrict(entry.Value.GetString()!)!.Value;
                _entries.Add(view.Name == type.StateName ? "" : view.Name, entries);
            }
        }

        // Whether a subscription that names this view has one, without a name the full state's or the only one.
        internal bool Lists(string projection) => _entries.ContainsKey(projection) || projection.Length == 0 && _entries.Count == 1;

        internal string? Read(string projection) => _entries.ContainsKey(projection) ? projection : null;

        internal void Set(string projection, GesHandle handle, GesValue state)
        {
            if (state.IsNothing) _entries[projection].Remove(handle);
            else _entries[projection][handle] = state;
        }

        public GesHandleAuthority Authority => GesHandleAuthority.Cache;

        public bool HasViews => true;

        public bool? Contains(GesHandle handle) => _entries.TryGetValue(handle.Projection, out var entries) && entries.ContainsKey(handle);

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => throw new InvalidOperationException("A resolver with several views lists one of them.");

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root, string projection) => _entries.TryGetValue(projection, out var entries) ? entries.Keys.ToArray() : null;

        public void Resolve(GesHandleResolveCall call)
        {
            if (!_entries.TryGetValue(call.Projection?.Name ?? "", out var entries)) call.SetNotVisible();
            else if (entries.TryGetValue(call.Handle, out var state)) call.SetState(state);
            else call.SetMissing();
        }
    }

    // Answers each object's reads in the authored order; the last answer repeats, and an object without one fails. The
    // resolvers of all types share the answers and the read counts; each lists its own type's scripted handles. A cache
    // resolver holds exactly the case's held handles; an authoritative one leaves Contains to the host.
    private sealed class ScriptedResolver(
        string type,
        Dictionary<GesHandle, List<JsonElement>> answers,
        Dictionary<string, JsonElement> refAnswers,
        Dictionary<(string Type, GesHandle? Root), GesHandle[]> lists,
        Dictionary<GesHandle, int> calls,
        HashSet<string>? held,
        List<IGesHandleWaiter> waiters,
        Dictionary<GesHandle, GesValue> states,
        bool streams,
        List<object> watches) : IGesHandleResolver
    {
        /// <summary>Records what the host reports as watched or subscribed of this type after a change of its watches.</summary>
        public void WatchesChanged(GameEventScriptHost host)
        {
            var handles = host.WatchedHandles(type);
            watches.Add(new Dictionary<string, object?>
            {
                ["type"] = type,
                ["watched"] = host.IsWatched(type),
                ["handles"] = handles?.Select(handle => handle.ToString()).ToArray(),
            });
        }

        /// <summary>A cache when the case declares the type's resolver one, otherwise authoritative.</summary>
        public GesHandleAuthority Authority => held is null ? GesHandleAuthority.Authoritative : GesHandleAuthority.Cache;

        /// <summary>A cache holds the case's held handles in exactly their versions; an authoritative resolver answers through a state read.</summary>
        public bool? Contains(GesHandle handle) => held?.Contains(handle.ToString());

        /// <summary>
        /// Lists the case's scripted handles of this type, or of one root's parts, as the committed and reported states
        /// changed them; without a listing the type does not enumerate.
        /// </summary>
        public IReadOnlyList<GesHandle>? Handles(GesHandle? root)
        {
            if (!lists.TryGetValue((type, root), out var listed)) return null;
            var handles = listed.Where(handle => !states.TryGetValue(handle, out var state) || !state.IsNothing).ToList();
            foreach (var (handle, state) in states)
            {
                if (state.IsNothing || handle.TypeName != type || handles.Contains(handle)) continue;
                if (root is null ? handle.HasPart : !handle.HasPart || !handle.Id.Equals(root.Id)) continue;
                handles.Add(handle);
            }
            return handles;
        }

        /// <summary>
        /// Enumerates a streaming type's listed handles in key order, reading each state only when the host takes it: a
        /// committed or reported state, else the next scripted answer, a record or a skipped missing entry.
        /// </summary>
        public IEnumerable<(GesHandle Handle, GesValue State)>? Enumerate(GesHandle? root)
        {
            if (!streams || Handles(root) is not { } handles) return null;
            var ordered = handles.ToList();
            ordered.Sort((left, right) => left.CompareTo(right));
            return Stream(ordered);
        }

        private IEnumerable<(GesHandle Handle, GesValue State)> Stream(List<GesHandle> handles)
        {
            foreach (var handle in handles)
            {
                if (states.TryGetValue(handle, out var held))
                {
                    if (!held.IsNothing) yield return (handle, held);
                    continue;
                }

                var answer = Next(handle);
                var kind = answer.GetProperty("answer").GetString();
                if (kind == "missing") continue;
                if (kind != "record") throw new InvalidOperationException("The case's source fails to enumerate " + handle + ".");
                var record = GesValue.ParseLiteralStrict(answer.GetProperty("text").GetString()!) ?? throw new ArgumentException("The record answer is no data literal.");
                var version = answer.GetProperty("version");
                yield return (version.ValueKind == JsonValueKind.Null ? handle : handle.WithVersion(RuntimeValues.Decode(version)), record);
            }
        }

        /// <summary>Answers one state read from the case's scripted answers; a pending answer fails outside a current read.</summary>
        public void Resolve(GesHandleResolveCall call)
        {
            if (Held(call)) return;
            var answer = Next(call.Handle);
            if (answer.GetProperty("answer").GetString() is "pending" or "stalled") throw new InvalidOperationException("The case's pending answer for " + call.Handle + " is no state read.");
            Answer(call, answer);
        }

        /// <summary>Answers the current reads of held messages; a pending answer keeps the waiter until the next step, a stalled one never reports.</summary>
        public void ResolveCurrent(GesHandleResolveBatch batch, IGesHandleWaiter waiter)
        {
            for (var index = 0; index < batch.Count; index++)
            {
                var call = batch[index];
                if (Held(call)) continue;
                var answer = Next(call.Handle);
                var kind = answer.GetProperty("answer").GetString();
                if (kind is not ("pending" or "stalled")) Answer(call, answer);
                else
                {
                    call.SetPending();
                    if (kind == "pending" && !waiters.Contains(waiter)) waiters.Add(waiter);
                }
            }
        }

        // Answers from a committed or reported state in place of the scripted answers.
        private bool Held(GesHandleResolveCall call)
        {
            if (!states.TryGetValue(call.Handle, out var state)) return false;
            if (state.IsNothing) call.SetMissing();
            else call.SetState(state);
            return true;
        }

        private JsonElement Next(GesHandle handle)
        {
            if (!answers.TryGetValue(handle, out var list)) throw new InvalidOperationException("The case has no answer for " + handle + ".");
            calls.TryGetValue(handle, out var count);
            calls[handle] = count + 1;
            return list[Math.Min(count, list.Count - 1)];
        }

        private static void Answer(GesHandleResolveCall call, JsonElement answer)
        {
            var version = answer.GetProperty("version");
            var passed = version.ValueKind == JsonValueKind.Null ? (GesValue?)null : RuntimeValues.Decode(version);
            switch (answer.GetProperty("answer").GetString())
            {
                case "document":
                    var text = answer.GetProperty("text").GetString()!;
                    if (passed is { } documentVersion) call.SetDocument(text, documentVersion);
                    else call.SetDocument(text);
                    break;
                case "record":
                    var record = GesValue.ParseLiteralStrict(answer.GetProperty("text").GetString()!) ?? throw new ArgumentException("The record answer is no data literal.");
                    if (passed is { } recordVersion) call.SetState(record, recordVersion);
                    else call.SetState(record);
                    break;
                case "model":
                    var state = GesValue.ParseLiteralStrict(answer.GetProperty("text").GetString()!) ?? throw new ArgumentException("The model answer is no data literal.");
                    var model = ScriptedModel.For(call.HandleType, state);
                    if (passed is { } modelVersion) call.SetState(model, modelVersion);
                    else call.SetState(model);
                    break;
                case "missing":
                    call.SetMissing();
                    break;
                case "notVisible":
                    call.SetNotVisible();
                    break;
                case "unchanged":
                    call.SetUnchanged();
                    break;
                default:
                    throw new InvalidOperationException("The case's resolver fails for " + call.Handle + ".");
            }
        }

        /// <summary>Answers a ref from the case's scripted ref answers; a ref without one fails.</summary>
        public GesValue ResolveRef(GesHandle handle)
        {
            if (!refAnswers.TryGetValue(handle.ToString(), out var answer) || answer.GetProperty("answer").GetString() == "fail")
                throw new InvalidOperationException("The case's resolver fails for " + handle + ".");
            return answer.GetProperty("answer").GetString() == "missing" ? default : RuntimeValues.Decode(answer.GetProperty("version"));
        }
    }

    // A model answer (specs/Conformance/MarkdownFormat.md#handle-setup): the literal is the state as the host keeps it, which
    // the host trusts, and the model's value is a lazy Record over a source of its fields, as a generated model's would be.
    private sealed class ScriptedModel(string name, ulong hash, GesValue record) : IGesModel
    {
        internal static ScriptedModel For(GesHandleType type, GesValue record)
        {
            var name = record.CustomTypeName ?? throw new ArgumentException("The model answer is no Record.");
            var hash = name == type.StateName ? type.Resolved.State!.Public.Hash : type.FindProjection(name)?.Hash ?? 0;
            return new ScriptedModel(name, hash, record);
        }

        public string SchemaName => name;

        public ulong SchemaHash => hash;

        public GesValue ToGesValue() => RecordForms.Lazy(record);

        public GesValue ToStoredValue() => record;
    }

    // A writable source over the case's scripted answers: it keeps the states its host commits, which then answer reads in
    // place of the scripted answers, a removed entry as missing.
    // The change check's reader: the registered types and their resolvers; a cache resolver's authority owns nothing.
    private sealed class OwnedReader(Dictionary<string, (GesHandleType Type, IGesHandleResolver Resolver)> owned) : IGesChangeReader
    {
        public GesHandleType? HandleType(string typeName) => owned.TryGetValue(typeName, out var item) ? item.Type : null;

        public IGesHandleResolver Resolver(GesHandleType type) => owned[type.Name].Resolver;
    }

    private sealed class ScriptedSource(ScriptedResolver answers, Dictionary<GesHandle, GesValue> states) : IGesHandleSource
    {
        public GesHandleAuthority Authority => GesHandleAuthority.Authoritative;

        public void WatchesChanged(GameEventScriptHost host) => answers.WatchesChanged(host);

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => answers.Handles(root);

        public IEnumerable<(GesHandle Handle, GesValue State)>? Enumerate(GesHandle? root) => answers.Enumerate(root);

        public GesValue ResolveRef(GesHandle handle) => answers.ResolveRef(handle);

        public void Resolve(GesHandleResolveCall call) => answers.Resolve(call);

        public void Commit(IReadOnlyList<GesHandleChange> changes)
        {
            foreach (var change in changes) states[change.Handle] = change.Kind == GesHandleChangeKind.Removed ? default : change.State;
        }
    }

    // Records each commit of the host's own storage and its print; a call whose mode is fail throws after recording.
    private sealed class RecordingWriter(bool[] fails) : IGesCommitWriter
    {
        private int _calls;

        internal List<object> Commits { get; } = new();

        internal string? Printed { get; private set; }

        public void Write(GesStorageCommit commit)
        {
            Printed = commit.PrintStores();
            Commits.Add(new Dictionary<string, object>
            {
                ["kind"] = commit.Kind switch
                {
                    GesStorageCommitKind.Block => "block",
                    GesStorageCommitKind.ChangeRequest => "changeRequest",
                    GesStorageCommitKind.Compensation => "compensation",
                    GesStorageCommitKind.Load => "load",
                    _ => throw new InvalidOperationException("Unknown commit kind."),
                },
                ["id"] = commit.TransactionId,
                ["author"] = commit.Author,
                ["types"] = commit.Types.ToArray(),
                ["changes"] = commit.Changes.Select(change => new Dictionary<string, object>
                {
                    ["kind"] = change.Kind switch { GesHandleChangeKind.Created => "created", GesHandleChangeKind.Changed => "changed", _ => "removed" },
                    ["entry"] = change.Handle.ToString(),
                    ["state"] = RuntimeValues.Encode(change.State),
                    ["revision"] = change.Revision,
                }).ToArray(),
            });
            var fail = fails[Math.Min(_calls, fails.Length - 1)];
            _calls++;
            if (fail) throw new InvalidOperationException("The case's commit writer fails.");
        }
    }

    // Records each call of the host's store listener; a failing one throws after recording.
    private sealed class RecordingListener(List<object> calls, bool fail) : IGesStoreListener
    {
        public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
        {
            calls.Add(new Dictionary<string, object>
            {
                ["type"] = typeName,
                ["created"] = created.Select(handle => handle.ToString()).ToArray(),
                ["changed"] = changed.Select(handle => handle.ToString()).ToArray(),
                ["removed"] = removed.Select(handle => handle.ToString()).ToArray(),
            });
            if (fail) throw new InvalidOperationException("The case's store listener of @" + typeName + " fails.");
        }
    }
}
