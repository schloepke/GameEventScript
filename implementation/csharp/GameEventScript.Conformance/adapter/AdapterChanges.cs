// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

// Change requests to the host as owner (specs/Conformance/MarkdownFormat.md#ordered-steps): the scripted native decisions
// of the handle setup, the submit and answer actions and the proposals and answers of one phase.
internal sealed class AdapterChanges : IGesChangeAnswerSink, IGesCompensationSink
{
    // The compensations of one phase: sends on a route, answers to the owner's sink and failures of the observer.
    private readonly List<object> _compensations = new();
    private readonly List<object> _subscriptions = new();
    // The inactive root rules the observer heard and the entries of one phase's rejected loads without their root.
    private readonly List<object> _rootRules = new();
    private readonly List<object> _loadOrphans = new();
    private readonly List<object> _answers = new();
    private readonly List<object> _proposals = new();
    private readonly List<object> _checks = new();
    private readonly List<object> _sends = new();
    // The proposals the participants left pending, by transaction id, which a later accepting answer writes.
    private readonly Dictionary<long, GesChangeProposal> _pending = new();
    private readonly AdapterHandles? _handles;

    internal AdapterChanges(AdapterHandles? handles) => _handles = handles;

    // The host the participants report accepted changes to; set once it is built.
    internal GameEventScriptHost? Host { get; set; }

    internal static void Validate(JsonElement store)
    {
        foreach (var name in new[] { "validators", "participants" })
        {
            if (store.GetProperty(name).ValueKind != JsonValueKind.Object) throw new ArgumentException("Invalid change decisions.");
            foreach (var item in store.GetProperty(name).EnumerateObject()) _ = Decision(item.Value, name == "validators" ? "undecided" : "later");
        }

        if (!VirtualClock.ValidDuration(store.GetProperty("changeTimeoutMicroseconds").GetString())) throw new ArgumentException("Invalid change timeout.");
        if (store.TryGetProperty("compensationWindowMicroseconds", out var window) && !VirtualClock.ValidDuration(window.GetString()))
            throw new ArgumentException("Invalid compensation window.");
        if (store.GetProperty("routes").ValueKind != JsonValueKind.Object || store.GetProperty("routes").EnumerateObject().Any(route => route.Value.ValueKind != JsonValueKind.String))
            throw new ArgumentException("Invalid change routes.");
    }

    internal void Register(GesHostBuilder builder, JsonElement store, IEnumerable<GesHandleType> types)
    {
        var routes = new Dictionary<string, ScriptedRoute>(StringComparer.Ordinal);
        foreach (var item in store.GetProperty("routes").EnumerateObject())
        {
            var name = item.Value.GetString()!;
            if (!routes.TryGetValue(name, out var route)) routes.Add(name, route = new ScriptedRoute(this, name));
            builder.WithChangeRoute(types.First(type => type.Name == item.Name), route);
        }

        foreach (var item in store.GetProperty("validators").EnumerateObject())
            builder.WithChangeValidator(item.Name, new ScriptedValidator(item.Value));
        foreach (var item in store.GetProperty("participants").EnumerateObject())
            builder.WithChangeParticipant(item.Name, new ScriptedParticipant(this, item.Value));
        builder.WithChangeRequestTimeout(long.Parse(store.GetProperty("changeTimeoutMicroseconds").GetString()!, NumberStyles.None, CultureInfo.InvariantCulture));
        if (store.TryGetProperty("compensationWindowMicroseconds", out var window))
            builder.WithCompensationWindow(long.Parse(window.GetString()!, NumberStyles.None, CultureInfo.InvariantCulture));
    }

    internal void Clear()
    {
        _answers.Clear();
        _proposals.Clear();
        _checks.Clear();
        _sends.Clear();
        _compensations.Clear();
        _subscriptions.Clear();
        _rootRules.Clear();
        _loadOrphans.Clear();
        _handles?.Clear();
    }

    internal void Capture(Dictionary<string, object> observation)
    {
        observation["changeAnswers"] = _answers.ToArray();
        observation["changeProposals"] = _proposals.ToArray();
        observation["changeChecks"] = _checks.ToArray();
        observation["changeSends"] = _sends.ToArray();
        observation["compensations"] = _compensations.ToArray();
        observation["subscriptions"] = _subscriptions.ToArray();
        observation["rootRules"] = _rootRules.ToArray();
        observation["loadOrphans"] = _loadOrphans.ToArray();
        if (_handles is not null) _handles.Capture(observation);
        else
        {
            observation["storeChanges"] = Array.Empty<object>();
            observation["sourceWatches"] = Array.Empty<object>();
        }
    }

    void IGesCompensationSink.CompensationAnswered(GesCompensationRequest request, GesTransactionReason reason)
    {
        var item = new Dictionary<string, object> { ["event"] = "answered", ["author"] = request.Author, ["transaction"] = request.Transaction };
        if (reason != GesTransactionReason.None) item["reason"] = Tag(reason);
        _compensations.Add(item);
    }

    // The observer's report of a removal rule without effect.
    internal void RuleInactive(string type, string root) => _rootRules.Add(new Dictionary<string, object> { ["type"] = type, ["root"] = root });

    // The entries a load would have left without their root; those the document holds have a position.
    internal void Orphaned(GesStoreLoadResult result)
    {
        foreach (var orphan in result.Orphans)
        {
            var item = new Dictionary<string, object> { ["entry"] = orphan.Handle.ToString()! };
            if (orphan.Origin is { } origin) (item["line"], item["column"]) = (origin.Line!, origin.Column!);
            _loadOrphans.Add(item);
        }
    }

    // The observer's report of a compensation that failed.
    internal void Failed(long id, GesTransactionReason reason)
        => _compensations.Add(new Dictionary<string, object> { ["event"] = "failed", ["id"] = id, ["reason"] = Tag(reason) });

    // Asks the host as owner to compensate a request; it answers the sink at its next pump, or at once with a full queue.
    internal bool Compensate(GameEventScriptHost host, JsonElement target)
    {
        host.CompensateChangeRequest(CompensationRequest(target), this);
        return true;
    }

    internal static void ValidateCompensate(JsonElement target) => _ = CompensationRequest(target);

    private static GesCompensationRequest CompensationRequest(JsonElement target)
    {
        RuntimeValues.Fields(target, "author", "transaction", "type");
        return new GesCompensationRequest(target.GetProperty("author").GetInt32(), target.GetProperty("transaction").GetInt64(), target.GetProperty("type").GetString()!);
    }

    // Gives the host the owner's answer to a sent compensation and reports whether the host still waited for it.
    internal static bool ReceiveCompensation(GameEventScriptHost host, JsonElement target)
    {
        var (id, reason) = CompensationAnswer(target);
        return host.ReceiveCompensationAnswer(id, reason);
    }

    internal static void ValidateReceiveCompensation(JsonElement target) => _ = CompensationAnswer(target);

    private static (long Id, GesTransactionReason Reason) CompensationAnswer(JsonElement target)
    {
        if (target.ValueKind != JsonValueKind.Object || target.EnumerateObject().Any(p => p.Name is not ("id" or "reason")))
            throw new ArgumentException("Invalid received compensation answer.");
        var id = target.GetProperty("id").GetInt64();
        if (id < 0) throw new ArgumentException("Invalid received compensation answer.");
        if (!target.TryGetProperty("reason", out var raw)) return (id, GesTransactionReason.None);
        var reason = Enum.Parse<GesTransactionReason>(raw.GetString()!, ignoreCase: true);
        if (reason == GesTransactionReason.None) throw new ArgumentException("A failed compensation has a reason.");
        return (id, reason);
    }

    void IGesChangeAnswerSink.ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer)
    {
        var item = new Dictionary<string, object>
        {
            ["id"] = answer.TransactionId,
            ["author"] = request.Author,
            ["transaction"] = request.Transaction,
            ["status"] = answer.Status == GesChangeStatus.Applied ? "applied" : "rejected",
        };
        if (answer.Status == GesChangeStatus.Rejected) item["reason"] = Tag(answer.Reason);
        if (answer.Detail is { } detail) item["detail"] = detail;
        if (answer.Conflicts > 0) item["conflicts"] = answer.Conflicts;
        if (answer.Issues.Count > 0) item["issues"] = Issues(answer.Issues);
        _answers.Add(item);
    }

    // Submits the request; the host answers the sink at its next pump, or at once with a full queue.
    internal bool Submit(GameEventScriptHost host, JsonElement target)
    {
        host.SubmitChangeRequest(Request(target), this);
        return true;
    }

    // Checks the request with the public change check against the types the host owns (specs/HostRuntime.md#change-checks);
    // it changes nothing, so the host's own state stays as it was.
    internal bool Check(JsonElement target)
    {
        var result = GesChangeCheck.Check(Request(target), _handles?.Reader ?? new NoReader());
        var item = new Dictionary<string, object> { ["status"] = result.Accepted ? "accepted" : "rejected" };
        if (!result.Accepted) item["reason"] = Tag(result.Reason);
        if (result.Issues.Count > 0) item["issues"] = Issues(result.Issues);
        item["entries"] = Entries(result.Changes);
        _checks.Add(item);
        return true;
    }

    private sealed class NoReader : IGesChangeReader
    {
        public GesHandleType? HandleType(string typeName) => null;

        public IGesHandleResolver Resolver(GesHandleType type) => throw new InvalidOperationException("No type is owned.");
    }

    // Answers a pending request; the participant writes an accepted one and reports it, as it does when it decides at once.
    internal bool Answer(GameEventScriptHost host, JsonElement target)
    {
        var id = target.GetProperty("id").GetInt64();
        var decision = Decision(target.GetProperty("decision"), null)!;
        if (!host.AnswerChangeRequest(id, decision)) return false;
        if (decision.Accepted && _pending.TryGetValue(id, out var proposal)) _handles!.Apply(host, proposal.Changes);
        _pending.Remove(id);
        return true;
    }

    // Gives the host the owner's answer to a sent request and reports whether the host still waited for it.
    internal static bool Receive(GameEventScriptHost host, JsonElement target)
    {
        var (id, reason, detail, conflicts, issues) = Received(target);
        return host.ReceiveChangeAnswer(id, reason, detail, conflicts, issues);
    }

    internal static void ValidateReceive(JsonElement target) => _ = Received(target);

    private static (long Id, GesTransactionReason Reason, string? Detail, int Conflicts, GesChangeIssue[]? Issues) Received(JsonElement target)
    {
        RuntimeValues.Fields(target, "id", "decision");
        var id = target.GetProperty("id").GetInt64();
        if (id < 0) throw new ArgumentException("Invalid received change answer.");
        var decision = target.GetProperty("decision");
        if (decision.ValueKind == JsonValueKind.String)
            return decision.GetString() == "accept" ? (id, GesTransactionReason.None, null, 0, null) : throw new ArgumentException("Invalid received change answer.");
        if (decision.ValueKind != JsonValueKind.Object || decision.EnumerateObject().Any(p => p.Name is not ("reject" or "detail" or "conflicts" or "issues")))
            throw new ArgumentException("Invalid received change answer.");
        var reason = Enum.Parse<GesTransactionReason>(decision.GetProperty("reject").GetString()!, ignoreCase: true);
        if (reason == GesTransactionReason.None) throw new ArgumentException("A rejection has a reason.");
        var conflicts = decision.TryGetProperty("conflicts", out var count) ? count.GetInt32() : 0;
        return (id, reason, decision.TryGetProperty("detail", out var detail) ? detail.GetString() : null, conflicts, ParseIssues(decision));
    }

    // The issues of a scripted decision or answer, `[{ operation, detail }]`; null without.
    internal static GesChangeIssue[]? ParseIssues(JsonElement decision)
    {
        if (!decision.TryGetProperty("issues", out var raw)) return null;
        if (raw.ValueKind != JsonValueKind.Array) throw new ArgumentException("Invalid change issues.");
        return raw.EnumerateArray().Select(item =>
        {
            if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Any(p => p.Name is not ("operation" or "detail")))
                throw new ArgumentException("Invalid change issue.");
            return new GesChangeIssue(item.GetProperty("operation").GetInt32(), item.TryGetProperty("detail", out var detail) ? detail.GetString() : null);
        }).ToArray();
    }

    // The issues of an answer or a check as observed: `[{ operation, detail }]`, the detail only when present.
    internal static object[] Issues(IReadOnlyList<GesChangeIssue> issues) => issues.Select(issue =>
    {
        var item = new Dictionary<string, object> { ["operation"] = issue.Operation };
        if (issue.Detail is { } detail) item["detail"] = detail;
        return (object)item;
    }).ToArray();

    internal static void ValidateSubmit(JsonElement target) => _ = Request(target);

    internal static void ValidateAnswer(JsonElement target)
    {
        RuntimeValues.Fields(target, "id", "decision");
        if (target.GetProperty("id").GetInt64() < 0 || Decision(target.GetProperty("decision"), null) is null) throw new ArgumentException("Invalid change answer.");
    }

    internal static GesChangeRequest Request(JsonElement target)
    {
        if (target.ValueKind != JsonValueKind.Object || target.EnumerateObject().Any(p => p.Name is not ("author" or "transaction" or "key" or "overwrite" or "operations")))
            throw new ArgumentException("Invalid change request.");
        var operations = target.GetProperty("operations").EnumerateArray().Select(Operation).ToArray();
        var overwrite = target.TryGetProperty("overwrite", out var flag) && flag.GetBoolean();
        var key = target.TryGetProperty("key", out var keyText)
            ? GesValue.ParseLiteralStrict(keyText.GetString()!) ?? throw new ArgumentException("The change key is no data literal.")
            : default;
        return new GesChangeRequest(target.GetProperty("author").GetInt32(), target.GetProperty("transaction").GetInt64(), operations, overwrite, key);
    }

    private static GesChangeOperation Operation(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Any(p => p.Name is not ("verb" or "type" or "entry" or "field" or "index" or "value" or "base")))
            throw new ArgumentException("Invalid change operation.");
        var verb = Enum.Parse<GesChangeVerb>(item.GetProperty("verb").GetString()!, ignoreCase: true);
        var entry = item.TryGetProperty("entry", out var handle) ? GesHandle.Parse(handle.GetString()!) : null;
        var field = item.TryGetProperty("field", out var name) ? name.GetString() : null;
        var index = item.TryGetProperty("index", out var position) ? position.GetInt32() : 0;
        var operand = item.TryGetProperty("value", out var text)
            ? GesValue.ParseLiteralStrict(text.GetString()!) ?? throw new ArgumentException("The change operand is no data literal.")
            : default;
        var @base = item.TryGetProperty("base", out var raw) ? ParseBase(raw.GetString()!) : null;
        return new GesChangeOperation(verb, item.GetProperty("type").GetString()!, entry, field, index, operand, @base);
    }

    // A base in its text form: `absent`, `bytes:` with lowercase hex or `hash:` with 16 lowercase hex digits.
    internal static GesChangeBase ParseBase(string text)
    {
        if (text == "absent") return GesChangeBase.Absent;
        if (text.StartsWith("bytes:", StringComparison.Ordinal)) return GesChangeBase.FromBytes(Convert.FromHexString(text["bytes:".Length..]));
        if (text.StartsWith("hash:", StringComparison.Ordinal) && text.Length == "hash:".Length + 16)
            return GesChangeBase.FromHash(ulong.Parse(text["hash:".Length..], System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture));
        throw new ArgumentException("Invalid change base.");
    }

    internal static string BaseText(GesChangeBase @base) => @base.Kind switch
    {
        GesChangeBaseKind.Absent => "absent",
        GesChangeBaseKind.Bytes => "bytes:" + Convert.ToHexString(@base.Bytes).ToLowerInvariant(),
        _ => "hash:" + @base.Hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture),
    };

    // A scripted decision: `accept`, the word for no decision, or `{ reject, detail, issues }`; a validator or participant that
    // fails throws.
    private static GesChangeDecision? Decision(JsonElement raw, string? none)
    {
        if (raw.ValueKind == JsonValueKind.String)
        {
            var word = raw.GetString();
            if (word == "accept") return GesChangeDecision.Accept;
            if (none is not null && (word == none || word == "fail")) return null;
            throw new ArgumentException("Invalid change decision.");
        }

        if (raw.ValueKind != JsonValueKind.Object || raw.EnumerateObject().Any(p => p.Name is not ("reject" or "detail" or "issues")))
            throw new ArgumentException("Invalid change decision.");
        var reason = Enum.Parse<GesTransactionReason>(raw.GetProperty("reject").GetString()!, ignoreCase: true);
        if (reason == GesTransactionReason.None) throw new ArgumentException("A rejection has a reason.");
        return GesChangeDecision.Reject(reason, raw.TryGetProperty("detail", out var detail) ? detail.GetString() : null, ParseIssues(raw));
    }

    private static string Tag(GesTransactionReason reason)
    {
        var name = reason.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    private static object Encode(GesChangeProposal proposal) => new
    {
        id = proposal.TransactionId,
        author = proposal.Author,
        transaction = proposal.Transaction,
        entries = Entries(proposal.Changes),
    };

    private static object[] Entries(IReadOnlyList<GesChangeEntry> changes) => changes.Select(change => (object)new
    {
        entry = change.Entry.ToString(),
        current = RuntimeValues.Encode(change.Current),
        proposed = RuntimeValues.Encode(change.Proposed),
        fields = change.Fields.ToArray(),
    }).ToArray();

    // Records each sent request with its operations, copied during the call; a route named `fail` throws, and a route named
    // `subscribed` keeps the whole store of each of its types current, like a static network subscription.
    private sealed class ScriptedRoute(AdapterChanges owner, string name) : IGesChangeRoute
    {
        public void Send(long transactionId, GesValue key, IReadOnlyList<GesChangeOperation> operations, bool overwrite)
        {
            var sent = new Dictionary<string, object>
            {
                ["id"] = transactionId,
                ["route"] = name,
                ["operations"] = operations.Select(SentOperation).ToArray(),
            };
            if (overwrite) sent["overwrite"] = true;
            if (!key.IsNothing) sent["key"] = RuntimeValues.Encode(key);
            owner._sends.Add(sent);
            if (name == "fail") throw new InvalidOperationException("The scripted route fails.");
        }

        public void Compensate(long transactionId, string typeName)
        {
            owner._compensations.Add(new Dictionary<string, object> { ["event"] = "compensate", ["id"] = transactionId, ["route"] = name, ["type"] = typeName });
            if (name == "fail") throw new InvalidOperationException("The scripted route fails.");
        }

        public bool Subscribe(GesSubscriptionTarget target)
        {
            // A connection refuses a view its network does not list itself (specs/Network.md#choosing-a-view).
            if (owner._handles!.Views(target.TypeName) is { } views && !views.Lists(target.Projection))
            {
                Record("refuse", target);
                return false;
            }

            Record("subscribe", target);
            if (name == "fail") throw new InvalidOperationException("The scripted route fails.");
            return true;
        }

        public void Unsubscribe(GesSubscriptionTarget target)
        {
            Record("unsubscribe", target);
            if (name == "fail") throw new InvalidOperationException("The scripted route fails.");
        }

        public bool SubscribesStore(string typeName, string projection) => name == "subscribed";

        public bool HasViews(string typeName) => owner._handles!.Views(typeName) is not null;

        public string? ReadView(string typeName, string projection) => owner._handles!.Views(typeName)!.Read(projection);

        private void Record(string kind, GesSubscriptionTarget target)
            => owner._subscriptions.Add(new Dictionary<string, object> { ["event"] = kind, ["route"] = name, ["type"] = target.TypeName, ["target"] = target.ToString() });

        private static Dictionary<string, object> SentOperation(GesChangeOperation operation)
        {
            var verb = operation.Verb.ToString();
            var item = new Dictionary<string, object> { ["verb"] = char.ToLowerInvariant(verb[0]) + verb[1..], ["type"] = operation.TypeName };
            if (operation.Projection.Length > 0) item["projection"] = operation.Projection;
            if (operation.Entry is { } entry) item["entry"] = entry.ToString();
            if (operation.Field is { } field) item["field"] = field;
            if (operation.Index != 0) item["index"] = operation.Index;
            if (operation.Verb is not (GesChangeVerb.RemoveFirst or GesChangeVerb.Remove or GesChangeVerb.RemoveAll)) item["value"] = RuntimeValues.Encode(operation.Operand);
            if (operation.Base is { } @base) item["base"] = BaseText(@base);
            return item;
        }
    }

    private sealed class ScriptedValidator(JsonElement decision) : IGesChangeValidator
    {
        public GesChangeDecision? Validate(string typeName, GesChangeRequest request)
        {
            if (decision.ValueKind == JsonValueKind.String && decision.GetString() == "fail") throw new InvalidOperationException("The scripted validator fails.");
            return Decision(decision, "undecided");
        }
    }

    // Records each proposal; an accepting participant writes the proposed states itself and reports them to the host.
    private sealed class ScriptedParticipant(AdapterChanges owner, JsonElement decision) : IGesChangeParticipant
    {
        public GesChangeDecision? Decide(GesChangeProposal proposal)
        {
            owner._proposals.Add(Encode(proposal));
            if (decision.ValueKind == JsonValueKind.String && decision.GetString() == "fail") throw new InvalidOperationException("The scripted participant fails.");
            var result = Decision(decision, "later");
            if (result is { Accepted: true }) owner._handles!.Apply(owner.Host!, proposal.Changes);
            else if (result is null) owner._pending[proposal.TransactionId] = proposal;
            return result;
        }
    }
}
