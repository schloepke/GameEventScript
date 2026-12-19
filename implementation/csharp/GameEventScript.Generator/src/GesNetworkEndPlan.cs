// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;

namespace GameEventScript.Generator;

// One typed end of a network: the routes its side sends and publishes, and the routes of the other side that it receives,
// each with the name of its event. Both emitters of both ports name events alike: by the root, or by verb and root when the
// other side both sends and publishes that root.
internal sealed class GesNetworkEndPlan
{
    private static readonly string[] ClientEvents = ["Connected", "Disconnected", "Reconnecting", "Reconnected", "Tick", "TransferProgress", "TransferCancelled", "Received"];
    private static readonly string[] ServerEvents = ["Connecting", "ClientConnected", "ClientDisconnected", "ClientSuspended", "ClientResumed", "Tick", "TransferProgress", "TransferCancelled", "Received"];

    private GesNetworkEndPlan(bool client, List<GesLayoutRoute> outgoing, List<(GesLayoutRoute Route, string Event)> incoming, List<GesLayoutOwner> owners)
    {
        Client = client;
        Outgoing = outgoing;
        Incoming = incoming;
        var side = client ? "client" : "server";
        HasStores = owners.Exists(owner => owner.Side != side);
        Requests = owners.Exists(owner => owner.Side == side && owner.AcceptingChanges);
        Answers = owners.Exists(owner => owner.Side != side && owner.AcceptingChanges);
    }

    internal bool Client { get; }

    // `Client` or `Server`, the name of the typed end.
    internal string Name => Client ? "Client" : "Server";

    internal List<GesLayoutRoute> Outgoing { get; }

    internal List<(GesLayoutRoute Route, string Event)> Incoming { get; }

    // Whether the other side owns stores that this side reads: the end reports StoreUpdated.
    internal bool HasStores { get; }

    // Whether this side owns stores that accept changes from the other side: the end reports ChangeRequested and
    // CompensationRequested.
    internal bool Requests { get; }

    // Whether the other side owns stores that accept changes from this side: the end reports ChangeAnswered and
    // CompensationAnswered.
    internal bool Answers { get; }

    internal IEnumerable<GesLayoutRoute> Topics
    {
        get
        {
            foreach (var route in Outgoing)
                if (route.Verb == "publishes") yield return route;
        }
    }

    internal bool HasTopics
    {
        get
        {
            foreach (var _ in Topics) return true;
            return false;
        }
    }

    // Whether the side publishes a reliable topic, whose kept state the server's typed end can forget.
    internal bool HasReliableTopics
    {
        get
        {
            foreach (var route in Topics)
                if (route.Class == "reliable") return true;
            return false;
        }
    }

    // The events that the end reports besides its received routes: those of every end of the side and those of its stores.
    internal List<string> Fixed
    {
        get
        {
            var events = new List<string>(Client ? ClientEvents : ServerEvents);
            if (HasStores) events.Add("StoreUpdated");
            if (Requests) events.AddRange(["ChangeRequested", "CompensationRequested"]);
            if (Answers) events.AddRange(["ChangeAnswered", "CompensationAnswered"]);
            return events;
        }
    }

    internal static GesNetworkEndPlan Plan(GesLayoutNetwork network, bool client)
    {
        var side = client ? "client" : "server";
        var outgoing = network.Routes.FindAll(route => route.Side == side);
        var received = network.Routes.FindAll(route => route.Side != side);
        var incoming = received.ConvertAll(route =>
        {
            var both = received.Exists(other => other.Root == route.Root && other.Verb != route.Verb);
            return (route, both ? (route.Verb == "sends" ? "Sent" : "Published") + route.Root : route.Root);
        });
        var plan = new GesNetworkEndPlan(client, outgoing, incoming, network.Owners);
        var names = new List<(string, string)>();
        foreach (var name in plan.Fixed) names.Add((name, "the event " + name));
        foreach (var (route, name) in incoming) names.Add((name, $"the event of the route '{route.Side} {route.Verb} {route.Written}'"));
        GesSchemaPlanner.Unique($"{network.Name}.{plan.Name}", names);
        return plan;
    }

    // The types that the emitters nest in a network and its typed ends hide every top-level type of their name for the code
    // inside, which names roots, tag sets and the network itself: Swift without qualification, C# through the namespace, whose
    // network class must not contain a member of its own name. Both ports and languages reject such a hiding alike.
    internal static void CheckNested(GesLayoutNetwork network, ICollection<string> topLevel, bool swift)
    {
        var names = new List<(string, string)>();
        foreach (var client in new[] { true, false })
        {
            var end = Plan(network, client);
            var side = client ? "client" : "server";
            names.Add((end.Name, $"{GesSchemaPlanner.NestedTypeOrigin}of the {side} end"));
            names.Add((swift ? end.Name + "Event" : $"I{end.Name}Handler", $"{GesSchemaPlanner.NestedTypeOrigin}of the {side} {(swift ? "events" : "handler")}"));
            if (!end.HasTopics) continue;
            GesSchemaPlanner.Unique($"{network.Name}.{end.Name}", [("Topic", $"{GesSchemaPlanner.NestedTypeOrigin}of the {side} topics"), ("Tick", $"{GesSchemaPlanner.NestedTypeOrigin}of the {side} ticks")], topLevel);
        }

        // The members of the network type, in each language's spelling, must not repeat one another.
        names.Add((swift ? "hash" : "Hash", "the network hash constant"));
        names.Add((swift ? "bound" : "Bound", "the bound network property"));
        if (network.Parties.Length > 0) names.Add(("Party", $"{GesSchemaPlanner.NestedTypeOrigin}of the party values"));
        foreach (var owner in network.Owners)
            if (owner.Visibility is not null) names.Add((GesRulePlan.Function(owner, swift), $"the visibility rule function of @{owner.Handle}{(owner.View.Length > 0 ? " as :" + owner.View : "")}"));
        foreach (var route in network.Routes)
        {
            var label = $"the route {route.Side} {route.Verb} {route.Written}";
            var constant = swift ? GesSchemaPlanner.Camel(route.Name) : route.Name;
            names.Add((constant, $"the index constant of {label}"));
            if (route.RateMicroseconds != 0) names.Add((constant + "EveryMicroseconds", $"the rate constant of {label}"));
            names.Add(($"{(swift ? route.Side : GesSchemaPlanner.Pascal(route.Side))}{(route.Verb == "publishes" ? "Publish" : "Send")}{route.Root}", $"the function of {label}"));
        }

        if (!swift)
        {
            // C# forbids a member named like its enclosing type, so no member of the network class may take the network's name.
            foreach (var (name, origin) in names)
            {
                if (name == network.Name)
                    throw new GesGeneratorException(GesGeneratorException.NameCollision, $"In '{network.Name}', {origin} is generated as '{name}', the name of the network class that holds it.");
            }
        }

        GesSchemaPlanner.Unique(network.Name, names, topLevel);
    }
}
