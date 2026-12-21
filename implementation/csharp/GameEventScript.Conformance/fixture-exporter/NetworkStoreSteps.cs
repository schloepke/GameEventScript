// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

// The store steps and store events of the networkApi kind on one connection, as the C# adapter runs and traces them
// (NetworkApiObservations). The exporter runs them on both sides of its simulator run and records those of the server,
// with their trace lines, for a client-only port that replays the server.
internal sealed class NetworkStoreSteps(GesNetworkConnection connection, GesSchemaSet set, IGesClock clock, GesNetworkServerEnd? end = null)
{
    private readonly Dictionary<string, Objects> _owners = [];
    private readonly List<string> _unchanged = [];
    private GesChangeRequest? _request;
    // The owner host without a Program that decides this side's change requests (own steps with decide: host).
    private GameEventScriptConformanceChangeOwner? _decider;
    private GesCompensationRequest? _compensation;
    private GesLeases? _leases;
    private GameEventScriptConformanceLeases? _observedLeases;
    private readonly GameEventScriptConformanceLeaseViews _leaseViews = new();

    internal static readonly HashSet<string> Actions = new(StringComparer.Ordinal)
    {
        "own", "storeSubscribe", "storeUnsubscribe", "storeChanged", "fetch", "resolve", "read", "list", "change", "answer", "compensate",
        "compensationAnswer", "setParty", "leases", "lease", "leaseView",
    };

    // Moves the steps to another connection of the side: a server end's next client, or the session a client resumed. The
    // owned objects and the decider stay, as in the C# adapter.
    internal void Rebind(GesNetworkConnection next) => connection = next;

    // The lines an owner logged while answering since the last call: `<side> unchanged <id>`.
    internal List<string> TakeLogged()
    {
        var lines = new List<string>(_unchanged);
        _unchanged.Clear();
        lines.AddRange(TakeLeaseLines());
        return lines;
    }

    // The lines of the leases' policy and listener since the last call.
    internal List<string> TakeLeaseLines() => _observedLeases?.TakeLines() ?? [];

    // The changes the lease views of a client reported since the last call.
    internal List<string> TakeViewChanges() => _leaseViews.TakeChanges();

    // Runs a store step and returns its trace lines; InvalidOperationException and ArgumentException propagate.
    internal List<string> Run(string name, JsonElement step)
    {
        var trace = new List<string>();
        switch (step.GetProperty("action").GetString())
        {
            case "own":
                var owned = HandleType(set, step.GetProperty("type").GetString()!);
                var objects = new Objects(owned, step.GetProperty("objects"), !step.TryGetProperty("enumerable", out var enumerable) || enumerable.GetBoolean(),
                    step.TryGetProperty("unchanged", out var answersUnchanged) && answersUnchanged.GetBoolean() ? (_unchanged, name) : null,
                    step.TryGetProperty("traceParty", out var traceParty) && traceParty.GetBoolean() ? (_unchanged, name) : null,
                    step.TryGetProperty("traceResolve", out var traceResolve) && traceResolve.GetBoolean() ? (_unchanged, name) : null);
                _owners[owned.Name] = objects;
                if (step.TryGetProperty("decide", out var decide) && decide.GetString() == "host") _decider = new GameEventScriptConformanceChangeOwner(owned, objects);
                connection.Own(owned, objects, step.TryGetProperty("party", out var party) ? party.GetInt32() : 0, _decider?.Host);
                break;
            case "setParty":
                connection.SetParty(step.TryGetProperty("values", out var partyValues) ? GesDocument.Parse(partyValues.GetString()!).Value : default);
                trace.Add($"{name} setParty");
                break;
            case "leases":
                if (_leases is not null) throw new InvalidOperationException("A case has one leases step.");
                _observedLeases = GameEventScriptConformanceLeases.Create(HandleType(set, step.GetProperty("type").GetString()!), clock, step, out _leases);
                if (end is not null) end.AddLeases(_leases);
                else connection.UseLeases(_leases, _leases.OpenSession());
                trace.Add($"{name} leases");
                break;
            case "lease":
                _observedLeases!.Step(_leases!, step.GetProperty("step"));
                break;
            case "leaseView":
                trace.Add(_leaseViews.Step(connection, set, step));
                break;
            case "storeSubscribe":
                trace.Add($"{name} storeSubscribe {(connection.ChangeRoute.Subscribe(Target(set, step)) ? "true" : "false")}");
                break;
            case "storeUnsubscribe":
                connection.ChangeRoute.Unsubscribe(Target(set, step));
                trace.Add($"{name} storeUnsubscribe");
                break;
            case "storeChanged":
                var changedType = HandleType(set, step.GetProperty("type").GetString()!);
                if (!_owners.TryGetValue(changedType.Name, out var changedObjects)) throw new ArgumentException("The side owns no objects of the type.");
                var created = new List<GesHandle>();
                var changed = new List<GesHandle>();
                var removed = new List<GesHandle>();
                if (step.TryGetProperty("set", out var setObjects))
                    foreach (var raw in setObjects.EnumerateArray()) (changedObjects.Set(changedType, raw) ? created : changed).Add(Handle(changedType, raw));
                if (step.TryGetProperty("remove", out var removeObjects))
                    foreach (var raw in removeObjects.EnumerateArray())
                    {
                        var handle = Handle(changedType, raw);
                        changedObjects.Remove(handle);
                        removed.Add(handle);
                    }

                connection.StoreListener.StoreChanged(changedType.Name, created, changed, removed);
                trace.Add($"{name} storeChanged");
                break;
            case "fetch":
                var fetched = HandleType(set, step.GetProperty("type").GetString()!);
                trace.Add($"{name} fetch {Status(connection.Fetch(fetched, step.GetProperty("module").GetString()!, View(step)))}");
                break;
            case "resolve":
                var handles = step.GetProperty("handles").EnumerateArray().Select(raw => Handle(set, raw)).ToArray();
                trace.Add($"{name} resolve {Status(connection.Resolve(handles, View(step)))}");
                break;
            case "read":
                var cache = connection.Store(HandleType(set, step.GetProperty("type").GetString()!), View(step));
                trace.Add($"{name} cache {cache.Type.Name}{ViewText(View(step))} {cache.Entries.Count}");
                foreach (var entry in cache.Entries)
                    trace.Add($"{name} entry {Identity(entry.Handle)} {Version(entry.Handle.Version)} {entry.Value.ToJson()}");
                break;
            case "list":
                var listed = connection.Store(HandleType(set, step.GetProperty("type").GetString()!))
                    .Handles(step.TryGetProperty("root", out var root) ? Handle(set, root) : null) ?? [];
                trace.Add($"{name} list {listed.Count}");
                foreach (var handle in listed) trace.Add($"{name} listed {Identity(handle)}");
                break;
            case "change":
                var operations = step.GetProperty("operations").EnumerateArray().Select(Operation).ToArray();
                var key = step.TryGetProperty("key", out var keyText)
                    ? GesValue.ParseLiteralStrict(keyText.GetString()!) ?? throw new ArgumentException("The change key is no data literal.")
                    : default;
                connection.ChangeRoute.Send(step.GetProperty("transaction").GetInt64(), key, operations, step.TryGetProperty("overwrite", out var overwrite) && overwrite.GetBoolean());
                trace.Add($"{name} change sent");
                break;
            case "answer":
                if (_request is not { } kept) throw new ArgumentException("No change request arrived.");
                var answer = step.GetProperty("reason").GetString()!;
                var reason = answer == "applied" ? GesTransactionReason.None : Enum.Parse<GesTransactionReason>(answer, true);
                var detail = step.TryGetProperty("detail", out var detailText) ? detailText.GetString() : null;
                var conflicts = step.TryGetProperty("conflicts", out var parked) ? parked.GetInt32() : 0;
                trace.Add($"{name} answer {Status(connection.AnswerChange(kept, reason, detail, conflicts, GameEventScriptConformanceChangeOwner.StepIssues(step)))}");
                break;
            case "compensate":
                connection.ChangeRoute.Compensate(step.GetProperty("transaction").GetInt64(), step.GetProperty("type").GetString()!);
                trace.Add($"{name} compensation sent");
                break;
            case "compensationAnswer":
                if (_compensation is not { } compensation) throw new ArgumentException("No compensation arrived.");
                var compensationText = step.GetProperty("reason").GetString()!;
                connection.CompensationAnswers.CompensationAnswered(compensation,
                    compensationText == "compensated" ? GesTransactionReason.None : Enum.Parse<GesTransactionReason>(compensationText, true));
                trace.Add($"{name} compensation answered");
                break;
            default:
                throw new NotSupportedException("No store step.");
        }

        return trace;
    }

    // The trace lines of a store event, as the C# adapter writes them; null for another event.
    internal List<string>? EventLines(string name, GesNetworkEvent next)
    {
        var trace = new List<string>();
        switch (next.Kind)
        {
            case GesNetworkEventKind.StoreUpdated:
                trace.Add($"{name} store {next.Route}");
                foreach (var change in next.Changes) trace.Add($"{name} storeChange {Camel(change.Kind.ToString())} {Identity(change.Handle)}");
                foreach (var (label, handles) in new[] { ("cacheAdded", next.Added), ("cacheChanged", next.Changed) })
                    foreach (var handle in handles) trace.Add($"{name} {label} {Identity(handle)}");
                foreach (var removal in next.Removed) trace.Add($"{name} cacheRemoved {Identity(removal.Handle)} {Camel(removal.Reason.ToString())}");
                foreach (var removal in next.Evicted) trace.Add($"{name} cacheEvicted {Identity(removal.Handle)}");
                break;
            case GesNetworkEventKind.SubscriptionRefused:
                trace.Add($"{name} subscriptionRefused {next.Route} {TargetText(next.Subscription!)} {Camel(next.Refusal.ToString())}");
                break;
            case GesNetworkEventKind.ChangeRequested:
                var request = _request = next.ChangeRequest!;
                var keyText = request.Key.ValueKind == GesBytecodeTypeKind.Nothing ? "" : " key " + Key(request.Key);
                trace.Add($"{name} changeRequested {next.Route} {request.Author} {request.Transaction} {request.Operations.Count}{(request.Overwrite ? " overwrite" : "")}{keyText}");
                foreach (var operation in request.Operations)
                {
                    var entry = operation.Entry is { } handle ? Identity(handle) : "-";
                    var baseText = operation.Base is { } @base ? " " + BaseText(@base) : "";
                    trace.Add($"{name} operation {Camel(operation.Verb.ToString())} {operation.TypeName}{ViewText(operation.Projection)} {entry} {operation.Path ?? "-"} {operation.Operand.ToJson()}{baseText}");
                }

                if (_decider is { } decider) trace.AddRange(decider.Decide(name, request, connection.ChangeAnswers));
                break;
            case GesNetworkEventKind.ChangeAnswered:
                var detail = next.Detail.Length == 0 ? "-" : next.Detail;
                trace.Add($"{name} changeAnswered {next.Route} {next.Transaction} {(next.Reason == GesTransactionReason.None ? "applied" : Camel(next.Reason.ToString()))} {detail}{(next.Conflicts > 0 ? " " + next.Conflicts : "")}{GameEventScriptConformanceChangeOwner.IssuesText(next.Issues)}");
                break;
            case GesNetworkEventKind.CompensationRequested:
                var compensation = _compensation = next.CompensationRequest!;
                trace.Add($"{name} compensationRequested {next.Route} {compensation.Author} {compensation.Transaction} {compensation.TypeName}");
                break;
            case GesNetworkEventKind.CompensationAnswered:
                trace.Add($"{name} compensationAnswered {next.Route} {next.Transaction} {(next.Reason == GesTransactionReason.None ? "compensated" : Camel(next.Reason.ToString()))}");
                break;
            default:
                return null;
        }

        return trace;
    }

    // The trace lines of a server end's store event of the client's connection, as the C# adapter writes them; null for
    // another event. A change request is kept for the answer step and decided by the side's decider.
    internal List<string>? ServerEndEventLines(string name, GesNetworkEndEvent next, GesNetworkConnection client)
    {
        switch (next.Kind)
        {
            case GesNetworkEndEventKind.ChangeRequested:
                var request = _request = next.ChangeRequest!;
                var trace = new List<string>();
                var keyText = request.Key.ValueKind == GesBytecodeTypeKind.Nothing ? "" : " key " + Key(request.Key);
                trace.Add($"{name} changeRequested {next.Route} {request.Author} {request.Transaction} {request.Operations.Count}{(request.Overwrite ? " overwrite" : "")}{keyText}");
                foreach (var operation in request.Operations)
                {
                    var entry = operation.Entry is { } handle ? Identity(handle) : "-";
                    var baseText = operation.Base is { } @base ? " " + BaseText(@base) : "";
                    trace.Add($"{name} operation {Camel(operation.Verb.ToString())} {operation.TypeName}{ViewText(operation.Projection)} {entry} {operation.Path ?? "-"} {operation.Operand.ToJson()}{baseText}");
                }

                if (_decider is { } decider) trace.AddRange(decider.Decide(name, request, client.ChangeAnswers));
                return trace;
            case GesNetworkEndEventKind.CompensationRequested:
                var compensation = _compensation = next.CompensationRequest!;
                return [$"{name} compensationRequested {next.Route} {compensation.Author} {compensation.Transaction} {compensation.TypeName}"];
            default:
                return EndEventLines(name, next);
        }
    }

    // The trace lines of a client end's store event, as the C# adapter writes them; null for another event. A client end
    // receives no change or compensation requests.
    internal static List<string>? EndEventLines(string name, GesNetworkEndEvent next)
    {
        var trace = new List<string>();
        switch (next.Kind)
        {
            case GesNetworkEndEventKind.StoreUpdated:
                trace.Add($"{name} store {next.Route}");
                foreach (var change in next.Changes) trace.Add($"{name} storeChange {Camel(change.Kind.ToString())} {Identity(change.Handle)}");
                foreach (var (label, handles) in new[] { ("cacheAdded", next.Added), ("cacheChanged", next.Changed) })
                    foreach (var handle in handles) trace.Add($"{name} {label} {Identity(handle)}");
                foreach (var removal in next.Removed) trace.Add($"{name} cacheRemoved {Identity(removal.Handle)} {Camel(removal.Reason.ToString())}");
                foreach (var removal in next.Evicted) trace.Add($"{name} cacheEvicted {Identity(removal.Handle)}");
                break;
            case GesNetworkEndEventKind.SubscriptionRefused:
                trace.Add($"{name} subscriptionRefused {next.Route} {TargetText(next.Subscription!)} {Camel(next.Refusal.ToString())}");
                break;
            case GesNetworkEndEventKind.ChangeAnswered:
                var detail = next.Detail.Length == 0 ? "-" : next.Detail;
                trace.Add($"{name} changeAnswered {next.Route} {next.Transaction} {(next.Reason == GesTransactionReason.None ? "applied" : Camel(next.Reason.ToString()))} {detail}{(next.Conflicts > 0 ? " " + next.Conflicts : "")}{GameEventScriptConformanceChangeOwner.IssuesText(next.Issues)}");
                break;
            case GesNetworkEndEventKind.CompensationAnswered:
                trace.Add($"{name} compensationAnswered {next.Route} {next.Transaction} {(next.Reason == GesTransactionReason.None ? "compensated" : Camel(next.Reason.ToString()))}");
                break;
            default:
                return null;
        }

        return trace;
    }

    // The value JSON of the GES literals of a client's change steps, which a port without literal parsing reads: operands
    // as `parse` reads them, keys as `parse strict` does, or null for a key that is no data literal.
    internal static JsonObject Literals(JsonElement steps, bool strict)
    {
        var literals = new JsonObject();
        foreach (var step in steps.EnumerateArray())
        {
            if (step.GetProperty("action").GetString() != "change" || !step.TryGetProperty("side", out var side) || side.GetString() != "client") continue;
            if (strict)
            {
                if (step.TryGetProperty("key", out var key) && !literals.ContainsKey(key.GetString()!))
                    literals[key.GetString()!] = GesValue.ParseLiteralStrict(key.GetString()!) is { } value ? value.ToJson() : null;
                continue;
            }

            foreach (var operation in step.GetProperty("operations").EnumerateArray())
                if (operation.TryGetProperty("operand", out var operand) && !literals.ContainsKey(operand.GetString()!))
                    literals[operand.GetString()!] = GesValue.ParseLiteral(operand.GetString()!).ToJson();
        }

        return literals;
    }

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    private static string Status(GesNetworkSendStatus status) => status switch
    {
        GesNetworkSendStatus.Queued => "queued",
        GesNetworkSendStatus.NotConnected => "notConnected",
        GesNetworkSendStatus.QueueFull => "queueFull",
        GesNetworkSendStatus.MessageTooLarge => "messageTooLarge",
        GesNetworkSendStatus.NotSubscribed => "notSubscribed",
        _ => "invalidRoute"
    };

    private static GesHandleType HandleType(GesSchemaSet set, string name)
        => set.HandleTypes.FirstOrDefault(type => type.Name == name) ?? throw new ArgumentException("No such handle type.");

    private static GesHandle Handle(GesSchemaSet set, JsonElement raw) => Handle(HandleType(set, raw.GetProperty("type").GetString()!), raw);

    // A handle of {"id", "part"}: the id belongs to the root of an attached or keyed type. One given as a value is made by
    // the type.
    private static GesHandle Handle(GesHandleType type, JsonElement raw)
    {
        var id = Id(type.Root ?? type, raw.GetProperty("id"));
        var part = raw.TryGetProperty("part", out var rawPart) ? KeyValue(rawPart) : default;
        if (type.Root is not { } root) return GesHandle.Create(type.Name, id);
        var rootHandle = GesHandle.Create(root.Name, id);
        return type.IsKeyed ? GesHandle.CreateKeyed(type.Name, rootHandle, part) : GesHandle.CreateAttached(type.Name, rootHandle, part);
    }

    private static GesValue KeyValue(JsonElement raw) => raw.ValueKind == JsonValueKind.Number ? GesValue.GesInteger(raw.GetInt64()) : GesValue.GesText(raw.GetString()!);

    private static GesValue Id(GesHandleType type, JsonElement raw) => raw.ValueKind == JsonValueKind.Object ? type.CreateHandle(IdPart(raw)).Id : KeyValue(raw);

    // The value of an id of several values in the corpus transport: Lists, Records by their entries, Texts and Tags, the
    // forms the recorded networkApi cases use; the adapters read every other form.
    private static GesValue IdPart(JsonElement raw)
    {
        var type = raw.GetProperty("type").GetString();
        if (type == ":List") return GesValue.GesList(raw.GetProperty("items").EnumerateArray().Select(IdPart).ToArray());
        if (type == ":Text") return GesValue.GesText(raw.GetProperty("value").GetString()!);
        if (type == ":Tag") return GesValue.GesTag(raw.GetProperty("value").GetString()!);
        if (raw.TryGetProperty("entries", out var entries) && type is not null && type.StartsWith(':'))
        {
            var keys = entries.EnumerateArray().Select(entry => entry.GetProperty("key").GetString()!).ToArray();
            var values = entries.EnumerateArray().Select(entry => IdPart(entry.GetProperty("value"))).ToArray();
            return type == ":Map" ? GesValue.GesMap(keys, values) : GesValue.GesRecord(type[1..], keys, values);
        }

        throw new ArgumentException("The exporter reads no id value of this form.");
    }

    private static string Key(GesValue key) => key.ValueKind == GesBytecodeTypeKind.Integer ? key.AsInteger().ToString(CultureInfo.InvariantCulture) : key.AsText();

    private static string Identity(GesHandle handle) => Key(handle.Id) + (handle.HasPart ? " " + Key(handle.Part) : "");

    private static string Version(GesValue version) => version.IsNothing
        ? "-"
        : version.ValueKind == GesBytecodeTypeKind.Integer
            ? version.AsInteger().ToString(CultureInfo.InvariantCulture)
            : Convert.ToHexString(version.AsBytes()).ToLowerInvariant();

    // The view a step names, empty for none, and its text behind a type's name in a trace line.
    private static string View(JsonElement step) => step.TryGetProperty("projection", out var projection) ? projection.GetString()! : "";

    private static string ViewText(string view) => view.Length == 0 ? "" : "(:" + view + ")";

    // The target of a store subscription step: {"type"} for the store, with "root" for a root's parts or "handle" for one entry,
    // and with the "projection" it reads through.
    private static GesSubscriptionTarget Target(GesSchemaSet set, JsonElement step)
    {
        var type = HandleType(set, step.GetProperty("type").GetString()!);
        if (step.TryGetProperty("handle", out var handle)) return GesSubscriptionTarget.ForHandle(Handle(type, handle), false, View(step));
        if (step.TryGetProperty("root", out var root) && type.Root is { } rootType)
        {
            var rootHandle = GesHandle.Create(rootType.Name, Id(rootType, root));
            return GesSubscriptionTarget.ForHandle(type.IsKeyed ? GesHandle.CreateKeyed(type.Name, rootHandle) : GesHandle.CreateAttached(type.Name, rootHandle), true, View(step));
        }

        return GesSubscriptionTarget.ForStore(type.Name, View(step));
    }

    private static string TargetText(GesSubscriptionTarget target) => target.Kind switch
    {
        GesSubscriptionKind.Store => "store " + target.TypeName + ViewText(target.Projection),
        GesSubscriptionKind.Root => $"root {target.TypeName}{ViewText(target.Projection)} {Key(target.Handle!.Id)}",
        _ => $"entry {target.TypeName}{ViewText(target.Projection)} {Identity(target.Handle!)}"
    };

    // An operation of {"verb", "type", "entry", "path", "operand", "base", "projection"}: the operand is a GES literal.
    private GesChangeOperation Operation(JsonElement raw)
    {
        var verb = Enum.Parse<GesChangeVerb>(raw.GetProperty("verb").GetString()!, true);
        var entry = raw.TryGetProperty("entry", out var rawEntry) ? Handle(set, rawEntry) : (GesHandle?)null;
        return new GesChangeOperation(
            verb,
            raw.GetProperty("type").GetString()!,
            entry,
            raw.TryGetProperty("path", out var path) ? path.GetString() : null,
            raw.TryGetProperty("operand", out var operand) ? GesValue.ParseLiteral(operand.GetString()!) : GesValue.GesNothing(),
            raw.TryGetProperty("base", out var @base) ? ParseBase(@base.GetString()!) : null,
            View(raw));
    }

    private static GesChangeBase ParseBase(string text)
    {
        if (text == "absent") return GesChangeBase.Absent;
        if (text.StartsWith("bytes:", StringComparison.Ordinal)) return GesChangeBase.FromBytes(Convert.FromHexString(text["bytes:".Length..]));
        if (text.StartsWith("hash:", StringComparison.Ordinal) && text.Length == "hash:".Length + 16)
            return GesChangeBase.FromHash(ulong.Parse(text["hash:".Length..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
        throw new ArgumentException("Invalid change base.");
    }

    private static string BaseText(GesChangeBase @base) => @base.Kind switch
    {
        GesChangeBaseKind.Absent => "absent",
        GesChangeBaseKind.Bytes => "bytes:" + Convert.ToHexString(@base.Bytes).ToLowerInvariant(),
        _ => "hash:" + @base.Hash.ToString("x16", CultureInfo.InvariantCulture),
    };

    // The objects of an owner, as the C# adapter's: states parsed from GES literals, an optional revision, and objects the
    // receiver may not read. One that is not enumerable cannot list them; one with a log answers unchanged while the held
    // version is the object's revision and logs "side unchanged id".
    private sealed class Objects : IGesHandleResolver
    {
        private readonly List<GesHandle> _handles = [];
        private readonly Dictionary<GesHandle, (GesValue State, long? Revision, bool Visible, string? VisibleIf)> _objects = [];
        private readonly bool _enumerable;
        private readonly (List<string> Lines, string Side)? _log;

        // Traces the party values each resolve call passes: "side partyValues id json".
        private readonly (List<string> Lines, string Side)? _partyLog;

        // Traces each resolve call with the projection it asks for: "side resolves id full|projection[ held]".
        private readonly (List<string> Lines, string Side)? _callLog;

        internal Objects(
            GesHandleType type, JsonElement objects, bool enumerable, (List<string> Lines, string Side)? log, (List<string> Lines, string Side)? partyLog,
            (List<string> Lines, string Side)? callLog)
        {
            _callLog = callLog;
            _enumerable = enumerable;
            _log = log;
            _partyLog = partyLog;
            foreach (var raw in objects.EnumerateArray()) Set(type, raw);
        }

        internal bool Set(GesHandleType type, JsonElement raw)
        {
            var handle = Handle(type, raw);
            var created = !_objects.ContainsKey(handle);
            if (created) _handles.Add(handle);
            _objects[handle] = (
                GesValue.ParseLiteral(raw.GetProperty("state").GetString()!),
                raw.TryGetProperty("revision", out var revision) ? revision.GetInt64() : null,
                !raw.TryGetProperty("visible", out var visible) || visible.GetBoolean(),
                raw.TryGetProperty("visibleIf", out var visibleIf) ? visibleIf.GetString() : null);
            return created;
        }

        internal void Remove(GesHandle handle)
        {
            if (_objects.Remove(handle)) _handles.Remove(handle);
        }

        // Whether the call's party values hold the Boolean party value of the name as true.
        private static bool Allows(GesHandleResolveCall call, string name) => call.PartyValues.AsMap()?.Get(name) is { } value && value.Equals(GesValue.GesBoolean(true));

        public void Resolve(GesHandleResolveCall call)
        {
            if (_partyLog is { } partyLog) partyLog.Lines.Add($"{partyLog.Side} partyValues {Key(call.Handle.Id)} {call.PartyValues.ToJson()}");
            if (_callLog is { } callLog) callLog.Lines.Add($"{callLog.Side} resolves {Key(call.Handle.Id)} {call.Projection?.Name ?? "full"}{(call.HeldVersion.IsNothing ? "" : " held")}");
            if (!_objects.TryGetValue(call.Handle, out var entry)) call.SetMissing();
            else if (!entry.Visible || entry.VisibleIf is { } party && !Allows(call, party)) call.SetNotVisible();
            else if (_log is { } log && entry.Revision is { } held && call.HeldVersion.ValueKind == GesBytecodeTypeKind.Integer && call.HeldVersion.AsInteger() == held)
            {
                log.Lines.Add($"{log.Side} unchanged {Key(call.Handle.Id)}");
                call.SetUnchanged();
            }
            else if (entry.Revision is { } revision) call.SetState(entry.State, GesValue.GesInteger(revision));
            else call.SetState(entry.State);
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => _enumerable ? _handles : null;
    }
}
