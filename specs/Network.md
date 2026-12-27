<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# GES network

> **Since: 0.6.0**

This document owns GES network sessions. A `network` declaration in a
[schema source](Schemas.md) names which wire roots a client and a server exchange, and
in which delivery class. A session carries the encoded records of those roots between
the two sides over a transport: a TCP stream, WebSocket messages, UDP datagrams or the
in-process [pair](#pairs). A server with a key of its own [encrypts](#encryption) its sessions.
The [network guide](../docs/guide/Network.md) introduces it step by step.

The session core is a synchronous state machine without threads, sockets, clocks or
allocation of its own resources at run time: bytes and the current time go in, bytes
and events come out. Transports are plug-ins around it. Equal inputs at equal times give
equal bytes and events in every port. Only the ephemeral keys of an encrypted session are
drawn at random; a [test seed](#ephemeral-keys) makes them deterministic as well.

## Principles

- A payload is the encoding of one record or message of a route's root, produced and
  read by the [schema writer and reader](Schemas.md#writer-and-reader). The session
  decodes no payload; it only converts the states of a [topic](#topics) between full
  records and [deltas](Schemas.md#deltas). The one exception is a server of a network that
  says [`trim text from client`](#trimmed-text), which trims the Texts of what it received.
- Both sides hold the same network declaration bound with the same parameter values.
  The handshake compares hashes and closes the session on any difference.
- Data from the peer is untrusted. Every limit is known before a packet is read; a
  violation closes the session with a [code](#codes), never with a crash.
- Time is a monotonic Int64 count of microseconds, the unit of the
  [host clock](HostRuntime.md). The core never reads a clock.

## Declaration

A network declares the routes of one client–server pair:

```gess
wire schema :World as { tick: :Number integer between 0 and 65535 }
wire schema :World_Cards as { count: :Number integer between 0 and 255 }
wire messages GameCommands as (Move, Fire)
wire schema :GameArena as { width: :Number integer between 0 and 4096 }

network :Game as {
  client sends GameCommands reliable
  server sends :GameArena bulk
  server publishes :World latest
  server publishes :World_Cards latest at most every 200ms
}
```

The [schema grammar](Schemas.md#grammar) reads it:

```text
network = "network" ":" TypeName "as" "{" ( route | party | trim ) { sep ( route | party | trim ) } "}"
route   = ( "client" | "server" ) ( ( "sends" | "publishes" ) ( ":" TypeName | MessageName )
          ( "reliable" | "latest" | "bulk" ) [ "at" "most" "every" value ]
          | "owns" "@" TypeName ( [ "as" ":" TypeName ] clauses | "{" line { sep line } "}" )
          | "subscribes" "@" TypeName [ "(" ":" TypeName ")" ] )
line    = "as" ( "@" TypeName | ":" TypeName ) clauses | "attached" "@" TypeName clauses
clauses = [ "sending" "state" ]
          [ "accepting" "changes" "from" ( "client" | "server" ) [ "where" expression ] ]
          [ "visible" "where" expression ]
party   = "party" LowerName ":" type
trim    = "trim" "text" "from" "client"
```

Routes, party values, the `trim` line and the lines of an `owns` block are separated by commas or line breaks; repeated and trailing
separators are allowed. Each route and each line of a block stays on one line; only a rule may continue on later lines
where a [computed expression](Schemas.md#computed-fields) may, after an operator, a keyword or a comma.

- **Side.** `client` routes go from the client to the server, `server` routes the other
  way.
- **`sends`** names a schema, a message or a message set with a `wire`
  [role](Schemas.md#roles). Its class is `reliable` or `bulk`. A message or message set is
  named without `:` (`client sends Move reliable`, `client sends GameCommands reliable`), a
  schema with it, since messages and message sets have a [namespace of their
  own](Schemas.md#declarations). A set with [parameters](Schemas.md#set-parameters) carries
  them with every message. *Since: 0.7.0 — message and set routes without `:`.*
- **`publishes`** names a schema with a `wire` role, a topic. Its class is `latest` or
  `reliable`. A topic carries states, not events ([topics](#topics)).
- **`at most every`** stands only on `publishes` and states the shortest interval
  between two updates of the topic. Its value is a time quantity, written as a literal
  or a constant, greater than zero and at most `3600s`. It is rounded up to whole
  microseconds. The session itself does not enforce it; generated code exposes it as a
  [constant](Schemas.md#network-constants).
- **`owns`** names a [handle type](Schemas.md#handles) whose objects that side owns: `server owns @Target`. Its
  handles cross the network as identities; the owner is the side that can resolve them. A network names a handle type
  in at most one `owns` route, with or without a [block](#owns-blocks), and an attached type in none, since its root's owner owns it; a keyed type has a route of its own. An `owns` route carries no
  payload, has no class, rate, route index or channel and does not count towards the route limit. The owning side is
  the [owner](Documents.md#the-store-model) of the type's store and alone answers index and resolve requests; the
  other side only reads. The session synchronizes the type's [store](#stores). *Since: 0.7.0.*
- **`as :P`** after `owns` names a [projection](Schemas.md#projections) of the handle type's state: the other side
  reads that type's state only as `:P`. Every handle of the type in a route from the owner, at any depth of its root,
  reads `:P` or a projection that narrows it (`@Unit(:UnitPublic)`); a full view or a wider projection would show the
  other side fields the owner does not share. [Reading handles](#reading-handles) owns the rule for several views. Routes towards the owner may carry any view. A
  [pinned](Schemas.md#handles) `@X(:P)~` of a type with a revision version in a route from the owner is an error: a
  revision counts changes of the whole state, which the projected side cannot follow, so such handles cross that
  route unpinned. A content hash pins the projection's own hash. Without `as` the other side reads full views and
  keeps revisions. *Since: 0.7.0.*
- **`sending state`** declares that the owner sends the state of its handles along with them, so the other side does
  not resolve them; [sending state](#sending-state) owns the rules. *Since: 0.7.0.*
- **`accepting changes from`** names the other side, whose [change requests](HostRuntime.md#change-requests) to the
  type's store the owner accepts for its decision: `server owns @Unit accepting changes from client`. It needs a type
  with state. Without it the owner answers every change request to the store with `#noRight`; with it, the owner's host
  decides the requests whose operations the other side has the [right](#rights-to-change) to. `accepting changes from client where
  rule` adds a rule for the entries it may change, which reads what a [visibility rule](#visibility-rules) reads. In a
  [block](#owns-blocks) the clause belongs to its line. Without a block an attached type's store follows its root's route.
  *Since: 0.7.0.*
- **`subscribes`** names a handle type with state whose store the other side owns, directly or through its root:
  `client subscribes @Unit`, or one of its views, `client subscribes @Unit(:UnitPublic)`. The connection of that side keeps the whole store current through a
  [static subscription](#static-subscriptions). Like `owns` it carries no payload, has no class, rate, route index or
  channel and does not count towards the route limit; a network names a view in at most one `subscribes` route.
  Without a projection it means the [unnamed view](#choosing-a-view), and a named one must be a view the network lists.
  *Since: 0.7.0.*
- **`party`** declares a [party value](#party-values): `party viewer: @Profile`. It is no route. *Since: 0.7.0.*
- **`trim text from client`** declares that white space at the ends of the client's Texts does not count:
  [trimmed text](#trimmed-text). It is no route, stands anywhere among them and at most once. *Since: 0.7.0.*
- **`visible where`** after `owns` gives the type's store a [visibility rule](#visibility-rules): `server owns @Profile
  visible where card.isPublic or self = party.viewer`. *Since: 0.7.0.*
- A side names a root at most once per verb.
- A network holds 1 to 64 routes that send or publish. The position of a route, counting from 0, is its
  route index; its channel on the wire is the index plus 1. A network without such a route, even with `owns` routes, is `schema.syntax`, like an
  empty one.

A network shares the namespace of schemas and tag sets. It is no
type: a field or another route cannot name it. Code generation alone accepts it as a root and
writes its [constants and typed functions](Schemas.md#network-constants). A root may be abstract
nowhere in a network.

| Code | Condition |
| --- | --- |
| `schema.unknownName` | a route or a line of a block names no declared handle type with `@` or no declared projection after `as` or in `subscribes @X(:P)`, no declared message or message set without `:`, no declared schema with it, or a rate names no constant of its file; a set named with `:`, the spelling of 0.6.0, adds a hint to the spelling without it |
| `schema.invalidRoute` | a route names a declaration of the wrong kind or without a `wire` role, an abstract schema, a class its verb does not take, a rate on `sends`, or a rate that is no time, not positive or above `3600s`; `accepting changes from` names the owning side itself (reported at the side); or a `subscribes` route names a type no side owns or one its own side owns, a view the network does not list (reported at the projection), no view of a type with several views and no full state, or an attached type without a store; an `owns` route names a [lease type](#lease-stores) whose root the same side does not own; in a [block](#owns-blocks), `as` names another handle type than the block's, or `attached` no type with state attached to it (reported at the name) |
| `schema.duplicateRoute` | a side names the same root twice with the same verb, two `owns` routes name the same handle type, two `subscribes` routes the same view, two lines of a block the same view or attached type, or a network says `trim text from client` twice (reported at the second line) |
| `schema.syntax` | `trim` is not followed by `text from client`, also for `trim text from server`; a block is empty or lists no view (reported at `{`), a line starts with neither `as` nor `attached`, a clause or view stands beside the block, or `owns @X as @X` stands without one |
| `schema.invalidHandle` | an `owns` route names an attached handle type or accepts changes to a type without state, a `subscribes` route names a type without state, or a route from the owner [pins a handle](#reading-handles) that reads a view without a version; reported at the route's root |
| `schema.invalidProjection` | a projection after `as` does not narrow the handle type's state (reported at the projection), or a route from the owner carries a handle that [reads no listed view](#reading-handles) (reported at the route's root) |
| `schema.tooLarge` | a network has more than 64 routes |
| `schema.duplicateName` | a network declares a party value twice (reported at the second name) *Since: 0.7.0.* |

### Trimmed text

> **Since: 0.7.0**

`trim text from client` declares the Texts that the client sends as input of a person, whose white space at the ends is an
accident: a name typed with a space behind it means the name. It covers every Text of the client's
[routes](#declaration) and of its [change requests](#change-requests), at any depth, except those whose type says
[`untrimmed`](Schemas.md#untrimmed-text), which owns the word and what trimming is. Ids and parts of handles, tags and Bytes
are no such Texts.

```gess
network :Game as {
  trim text from client
  client sends ClientCommands reliable
  server publishes :World latest
}
```

- The line is part of the contract of both ends and so of the [network hash](#network-hash): a client built without it does not
  open a session with a server that has it.
- What the server sends is never trimmed, whichever side owns a store; `trim text from server` is `schema.syntax`.
- The line changes no encoding: routes, stores and bytes are those of the same network without it.
- A form reads it as `TrimsText` of the network (Swift `trimsText`, `trimsText` of the
  [generation layout](Schemas.md#generation-layout)) and trims what it takes over with
  [`TrimText`](Schemas.md#untrimmed-text), before it checks a length and before it sends.
- The server's connection trims as well, whatever the client did: an application of the server never sees white space at the
  ends of such a Text. The client's connection trims nothing, neither what it sends nor what it receives.

**Messages.** The payload of a [`message`](#events) event of a client's route is the encoding of the received record or message
with its Texts trimmed, in every delivery, also of a [tick](#ticks), a [bulk transfer](#transfers) and a compressed
message. That includes the Texts in nested records, unions, Lists, values of Maps and parameters of message sets. Everything
else keeps its bytes, also what follows the record in the payload. A payload without such white space stays the same, and one that
is no valid encoding of the route's root reaches the application as it arrived, which finds the error when it reads it.

The protocol works on the bytes that arrived: the states of a topic, their deltas and confirmations, the hash of a transfer
and its [progress](#events) are those of the same network without the line. The bytes an event occupies in the
[queue of received events](#limits) are those of its trimmed payload.

**Change requests.** The operand of each operation of a [change request](#change-requests) is trimmed as the state of the
handle type declares the place it writes, whatever [view](#choosing-a-view) the operation goes through: a field, also one in a nested
record or an element of a List, an element that is appended, and each Text of a whole record, List or Map. An operand whose place the
state does not have, and one that does not fit the place's type, stays as it is and fails as it would without the line, and so do
messages and values in a place without a type. Entries, paths, keys and [bases](HostRuntime.md#change-bases) stay as
they arrived. Trimming comes first, so the [rights](#rights-to-change), the [leases](#leases), the host's checks, validators,
participants and [parked conflicts](HostRuntime.md#parked-conflicts) see the trimmed operand.

The base of an operation is what the client read, not what it sent. A client that sent a Text with white space bases its next
change on the state the store gives it, which holds the trimmed Text. A [compensation](HostRuntime.md#compensation)
restores the state before the change as it was stored.

### Owns blocks

> **Since: 0.7.0**

A block lists several views of a handle type's state, each with clauses of its own, so parties with different rights
read different fields and entries of the same objects:

```gess
server owns @Workflow {
  as @Workflow visible where party.isAdmin
  as :WorkflowPublic visible where party.isPartner
  as :ArchivedWorkflow visible where party.isAdmin
}
```

- `as @X` lists the full state and names the block's own type; without that line the other side never reads the full
  state. `as :P` lists a [projection](Schemas.md#projections) of the state, also a filtered one. A block lists at least one
  view and each view once.
- The clauses `sending state`, `accepting changes from` and `visible where` belong to their line. Nothing is inherited from
  another line, and no clause stands outside the braces. A rule reads the full state, whatever its line lists.
- Each view is a [store](#stores) of its own, with its own index, channel, cache and rule.
- The order of the lines does not matter: the network orders the views of a type with the full state first and the
  projections then in ascending scalar order of their names.
- A route without a block equals a block with its one line, [network hash](#network-hash) included: `owns @X` is the line
  `as @X`, and `owns @X as :P` the line `as :P`.
- In a block a type attached to `@X` has no store unless a line names it: its handles may cross the network, but the other
  side cannot read their state ([attached types](#attached-types)). Without a block its store follows the root's route, with the same `sending state` and
  `accepting changes from`; a rule on that route, `visible where` or `accepting changes from client where`, is therefore an error when the
  network reaches such a type, and a block is the way to write it.

#### Attached types

A line `attached @Part` of a block gives a type with state [attached](Schemas.md#handles) to the block's root a store of its
own, also when no route reaches the type:

```gess
server owns @Account {
  as @Account visible where self = party.account
  as :AccountPublic
  attached @AccountPersonal accepting changes from client visible where self.@root = party.account
}
```

- The line takes the clauses of a view, `sending state`, `accepting changes from` and `visible where`, and inherits none from the
  root's lines: without `visible where` the other side reads every entry. The store shows the full state of the type;
  projections of it are read from that state, and no line lists them as views.
- Each line is judged alone. Its rules read the attached state, `self`, [`self.@root`](#visibility-meta-members) and the
  party values, never the state of the root, so a change of the root never re-tests its attached entries. A side that sees
  only the attached entry learns the identity of the root, which is part of the attached identity, and nothing else of it. One
  that sees only the root learns of the attached entry only by asking for it.
- Creating and removing an attached entry goes through its line ([rights to change](#rights-to-change)).
- A side that holds a root handle builds the handle of an attached type without a part from it, such as `GesHandle.createAttached("AccountPersonal",
  account)` in TypeScript. For a type with a part, a [root subscription](#store-subscriptions) covers all entries of a root.
- A type attached to the root that the network reaches and the block does not name has no store. Its handles still cross the
  network; a subscription to it is refused with `notShared`, and every other call that needs its store is an argument error.

**The lifetime of an attached entry** ends with its root, with and without a block. When the owner's `StoreListener`
hears that an entry of the root type was removed, the connection removes every attached entry of that root the receiver
holds: after the frames of the root's own views it queues per attached type, in store order, one pushed frame of `missing` markers in identity
order. It does so whether or not the receiver sees the root or subscribes to anything, and without asking the attached
type's resolver. Subscriptions stay. The receiver reports the entries as `removed` with the reason `missing`.

The owner of the data removes the attached state itself. The [host's own storage](HostRuntime.md#entries-and-their-root)
does so with the root, in the same commit. Entries of a `keyed by` type that the storage removes with their root (`on remove
cascade`) are removals of their own type and reach the receiver through that type's store. Anywhere else whoever removes the root removes its attached entries: a native
source when it stores both, and with a root outside the storage of its attached entries a commit of its own, by the embedding or a
script with a `removal` watch of the root. A resolver must answer `missing` for an attached entry without its
root: GES does not check this, and a receiver that asks for the entry later gets what the resolver answers.

#### Choosing a view

Where a handle type stands without a view, as in `client subscribes @X`, it means the full state if the network lists it,
and else the only listed view. With several projections and no full state there is no such view, and the name must be
written. A named view, as in `client subscribes @X(:P)`, is exactly that view and never a wider one.
`FindStore(typeName)` (Swift `findStore(_:)`) follows the first rule, `FindStore(typeName, viewName)` (Swift
`findStore(_:_:)`) the second.

The [store subscriptions](#store-subscriptions), fetches, resolves and reads of a connection follow the same rules. A receiver
that subscribes to a view the network does not list, or names no view where there is no unnamed one, is refused by its own
connection with `notShared`, without a frame, as is one that subscribes to an [attached type](#attached-types) without a
line; the other calls reject it as an argument error.

#### Reading handles

A handle that a route from the owner carries, at any depth of its root, reads the state of its object through one listed
view. With one view it must be read as that view or as a projection that narrows it. With several, `@X(:P)` reads `:P` if it
is listed, and else the nearest listed view that `:P` selects from, directly or through further projections, as long as
neither `:P` nor a projection between them has a `where` of its own: reading such a wider view would show an entry the
filter hides. `@X` reads the full state. A handle without such a view is `schema.invalidProjection`. Routes towards the
owner may carry any handle.

A [pinned](Schemas.md#handles) handle needs a view whose entries carry the version; otherwise it is `schema.invalidHandle`.
A revision and a hash the owner computes count changes of the whole object, so a view that shows only a part of it would
reveal that something hidden changed. The entries of these [stores](#stores) therefore carry no such version:

- a projection among several views; `as @X` keeps the version;
- every view of a block that has an `attached` line and either several views or a rule, and the stores of its `attached` lines,
  whose version is their root's.

A `hash(#ges)` covers only the fields of the view itself, so every view of the type keeps it, but not the store of an
`attached` line, whose version it is not. A handle of an attached type pins its root's version and needs a root view that
carries it. A single view follows the rules of `as :P` above: its revision handles cross unpinned.

### Party values

> **Since: 0.7.0**

A party value is a value about the party at the other end of a connection that the embedding knows and the
[visibility rules](#visibility-rules) of the network read: who the viewer is, which role, team or level it holds.
`party name: type` declares one; several lines declare several, in declared order, each name once. A party line is no
route: it carries no payload, has no class, rate, route index or channel and does not count towards the route limit.
Party values belong to the network, not to a side: a rule on a `client owns` route reads the values the client's
embedding sets for its connection to the server.

The type is a declared handle type `@Name` without `~`, projection and [`in`](Schemas.md#restricted-handles), `:Boolean`, a closed Tag (`:Tag(#a, …)`, a tag
set or a named type of one), or a `:Number`, `:Quantity(unit)` or `:Percentage` with at most `integer` and a range
whose bounds are literals or constants. A party value is one type: no union, no `optional`, no `default`. Any other
type, such as a Text, an open Tag, a List, a Record, a step, `delta within`, `wrapping` or a parameter bound, is
`schema.invalidRoute` at the type.

A party value is absent until the embedding sets it on the connection; values never travel. They describe the party's
rights and account, such as a profile, a role or a team, which change rarely, at login, logout or a promotion. They
are not meant for what changes every tick, such
as the viewer's position or what it currently sees: interest management of that kind belongs to the engine, which
decides what it publishes ([extension points](Schemas.md#extension-points)), not to a rule that is tested per entry and party.

`SetParty(values)` (Swift `setParty(_:)`) sets all party values of a connection at once, on the side that owns stores
with rules or with resolvers that read them; the server end sets those of one client with `SetParty(client, values)` (Swift `setParty(_:client:)`).
`values` is a Map or Record keyed by party values of the network: a value it does not name, or names with `nothing`,
becomes absent, so Nothing or an empty Map clears all. Each value must fit its declared type: a handle of its type (a
version it carries is dropped, as an `@Name` field drops it), a Boolean, a tag of its closed set, or a number of its
kind and unit that is whole for `integer` and lies in the range; anything else, a name the network does not declare or
values that are no Map or Record is an argument error that changes nothing. A call from inside a resolver the
connection runs, while it resolves or lists entries, is a usage error. `Party` (Swift `party`) returns the values set, as a Map in key order. Setting values
equal to those the connection holds does nothing. Before the handshake the connection keeps the values for it; after
it closed a call has no effect, and a closed connection forgets its values.

GES authenticates no party. The embedding sets the values after its own login and must clear them at logout itself,
for example with `SetParty(nothing)`: until then the other side keeps seeing what the old values showed.

When the values change while connected, the owner re-tests at once, in every store it owns with a resolver, with a
[visibility rule](#visibility-rules) or without, every entry the other side holds and every entry its
[subscriptions](#store-subscriptions) cover: each resolve call passes the party values, so a resolver may hide entries by
values no rule reads. It asks the resolver once per entry for all [views](#owns-blocks) of a type and queues one pushed frame per store with the entries that became visible or changed, in full or
as deltas, and `notVisible` markers for the held entries that no longer are, as a commit's push does. The frames are
queued during the call, so a message sent after the call arrives after them. The resolver answers these reads without
held versions, since what the other side holds was answered for the old values; a store whose answers did not change
pushes nothing. Party values change rarely, so the owner does not narrow the re-test to the stores whose rules read a
changed value.

### Visibility rules

> **Since: 0.7.0**

`visible where rule` after `owns @Name` or in a line of its [block](#owns-blocks) decides per entry and party whether the owner shows an entry of the type's store
to the other side; it never changes an entry's content, encoding or version. The rule is a
[computed expression](Schemas.md#computed-fields) that gives a Boolean and reads:

- the fields of the type's **full state**, stored and computed, by their names and paths, never only the fields of the
  view `as :P` the other side reads, so a rule may test a field the view does not share;
- `self`, the entry's handle, a handle of the route's type that is never absent;
- `party.name`, a [party value](#party-values) of this network;
- the [meta members](#visibility-meta-members) `.@root`, `.@id` and `.@part` of these handles and of a handle field;
- the constants of the network's file.

An entry is visible only when the rule is **true**: false and nothing hide it. The three-valued `and`, `or` and `not`
of scripts decide what an absent value gives, and an unset party value is absent: `card.isPublic or self = party.viewer`
shows a public card to every party, even one whose viewer is not set, and a private card to nobody until the viewer is
set, then to its owner alone; `not (self = party.viewer)` hides every entry while the viewer is not set. Reading a party
value therefore never needs a guard, while an optional field of the state still does, as in a computed field.

<a id="visibility-meta-members"></a>**Meta members.** A rule reads the identity of `self`, of a party value of a handle
type and of a handle field of the state through [meta members](Language.md#handle-meta-members), without reading a state:

| Member | Handle types | Gives |
| --- | --- | --- |
| `h.@root` | attached to or keyed by a root | the root's handle, which compares by `=` and `<>` with handles of the root type and has `@id` itself |
| `h.@id` | with an id of their own that is a Number | that Number |
| `h.@part` | with a part that is a Number | that Number |

So `server owns @Loadout visible where self.@root = party.account` shows the entries of a type `keyed by @Account` to the
party whose account is their root, and `self.@root.@id` reads the id of the root. A type with a root has no `@id` of its
own in a rule, because in scripts it is a Map of the root's id and the part. No expression reads a Text, so a Text id or part is an error, while the handles that hold
them still compare. A meta member gives nothing where its handle is absent, so one of a party value needs no guard and one
of an optional handle field does; `h.@root has value` proves the same as `h has value`. Other meta members, and meta
members outside a visibility rule, are errors.

The owner applies the rule on every read it answers for the other side: an [index](#stores) leaves out the entries it
hides, a resolve answers them `notVisible`, [sent state](#sending-state) leaves them out, and a
[subscription's](#store-subscriptions) initial state and pushes mark them `notVisible`. The resolver answers first,
with the party values of the connection in `PartyValues` (Swift `partyValues`) of each call, so it may apply a
stricter rule of its own: its `missing` and `notVisible` stand, and only a state it answers is tested. The rule reads
the full state, so a store whose `owns` route has a projection needs a resolver that answers with the full state; one
that answers with the view's Record fails the read, which closes the connection with `network.storeFailed`. An entry
the rule hides travels as `notVisible`, which tells the other side that an object of that identity exists; the owner
keeps no cache per party value and tests each answer anew. `GesSchemaValues.IsVisible(store, state, handle,
partyValues)` (Swift `isVisible(_:state:handle:partyValues:)`) tests the rule for one entry as the owner does.

The rule is part of the network hash. The rule of `accepting changes from client where rule` is written, read and tested in the
same way and fails with the same codes; it decides which of the visible entries the other side may
[change](#rights-to-change).

| Code | Condition |
| --- | --- |
| `schema.invalidRoute` | `visible where` follows a `sends`, `publishes` or `subscribes` route, the owned type has no state (reported at `visible`), the route has no [block](#owns-blocks) and the network has a store of a type attached to the owned type (reported at `visible`, else at the `where` of the rule for changes), or a party value has a type it cannot have (reported at the type) |
| `schema.unknownName` | `party.name` names no party value of the network |
| `schema.invalidExpression` | the rule gives no Boolean or reads what a computed expression cannot; `self` or `party.name` stands outside a visibility rule, or `party` without `.name`; a [meta member](#visibility-meta-members) stands outside a visibility rule, follows no handle, is none of `@root`, `@id` and `@part` (reported at its name), names a root, id or part the handle's type does not have, or an id or part that is a Text, or `@root` compares with a handle of another type |
| `schema.computedMayBeAbsent` | the rule reads an optional field of the state that may be absent without `has value` or `default` |
| `schema.syntax` | `visible` without `where`, a party value without `:` and type, with `optional`, a `default` or a union |

### Binding

Binding a network binds every route root with the same
[parameter values](Schemas.md#binding); the parameters of all roots must be given. A
bound network holds, per route, the bound root and its largest encoding, and the network
hash.

### Network hash

The network hash is FNV-1a 64, as for the [schema hash](Schemas.md#schema-hash), over
this canonical form: UTF-8 lines, each ending with one line feed, tokens separated by
one space.

```text
gesn1
network <TypeName>
route <client|server> <sends|publishes> <RootName> <class> <rate> <binding hash>
```

One `route` line follows per route in route order, then one `party` line per [party value](#party-values) in declared
order *(Since: 0.7.0)*:

```text
party <name> <type>
```

`<type>` is written as the [canonical form](Schemas.md#canonical-form) writes a field type, such as `@Profile`,
`Boolean`, `Tag(#red #blue)` or `Number integer between 0e0 99e0`; a tag set or named type is written as the type it
stands for. Then the line `trim client` follows only for a network with [`trim text from client`](#trimmed-text)
*(Since: 0.7.0)*, wherever the source has it, so every other network keeps its hash. Then one `owns` line follows per view of an `owns` route in ascending scalar order of the handle type's name,
the views of one type with the full state first and then in ascending scalar order of the projection's name
*(Since: 0.7.0)*:

```text
owns <client|server> <HandleName> <handle hash> <state hash> [as <ProjectionName> <projection hash>] [sending] [accepting [where <rule>]] [visible <rule>]
```

`<handle hash>` is the [handle hash](Schemas.md#canonical-form) and `<state hash>` the schema hash of the state schema,
each as 16 lowercase hexadecimal digits, so both sides agree on the identity and the state of each owned type.
`as` and the schema hash of the projection follow only with a projection, `sending` only with `sending state` and
`accepting` only with `accepting changes from`, so an `owns` route without them keeps its line. `visible` and the
[visibility rule](#visibility-rules) in the [prefix form](Schemas.md#canonical-form) of computed expressions follow only
with a rule, and a network without party values and rules keeps its hash *(Since: 0.7.0)*. `where` and the rule
of `accepting changes from` follow `accepting` in the same form.

The `owns` lines of a type are followed by one line per [`attached` line](#attached-types) of its block that has a rule, in
ascending scalar order of the attached type's name, with the handle hash and state hash of the attached type *(Since: 0.7.0)*:

```text
attached <client|server> <HandleName> <handle hash> <state hash> [accepting [where <rule>]] [visible <rule>]
```

An `attached` line without a rule shows only in the `store` line below, so a block whose lines say what a route without a
block means has that route's hash. One `store` line per [store](#stores) follows in store order:

```text
store <HandleName> <client|server> <ViewName> <view binding hash> [sending] [accepting] [subscribed]
```

`<ViewName>` is the projection or the state schema the other side reads, `<view binding hash>` its binding hash with
the network's parameter values, `sending` marks a store whose owner sends state, `accepting` one whose owner accepts change requests
and `subscribed` one the other side subscribes to with a `subscribes` route *(Since: 0.7.0)*. A network without `owns` routes
keeps its hash, and one without `subscribes` routes its hash of before.

 `<class>` is `reliable`, `latest` or
`bulk`; `<rate>` is the interval in microseconds as a decimal integer, `0` without a
rate; `<binding hash>` is the root's [binding hash](Schemas.md#binding-hash) as 16
lowercase hexadecimal digits. Classes, rates, order, names and parameter values thus all
change the network hash.

## Sessions

A session connects one client and one server. Each side runs one connection, the state
machine of this document. A server runs one connection per client.

```mermaid
---
title: Connection states
accTitle: Connection states
accDescr: A client sends hello and waits for welcome; a server waits for hello, asks the host and sends welcome; both then exchange data until closed.
---
stateDiagram-v2
    [*] --> Hello: client created
    [*] --> AwaitHello: server created
    Hello --> Connected: welcome received
    AwaitHello --> AwaitAccept: valid hello
    AwaitHello --> AwaitHello: retry with key sent
    Hello --> Hello: retry received
    AwaitAccept --> Connected: host accepts
    AwaitAccept --> Closed: host refuses
    Connected --> Closed: close, error, timeout
    Hello --> Closed: close, error, timeout
    AwaitHello --> Closed: close, error, timeout
    Connected --> Suspended: transport lost, timeout, restarting (reconnecting client); transport lost, timeout (server with resume window)
    Suspended --> Connected: welcome over a new transport (client); host resumes (server)
    Suspended --> Closed: close, error, last attempt failed, resume window passed
```

A client of a [client end with a reconnect policy](#reconnecting) suspends instead of
closing when its established session loses the transport, and so does a server with a
[resume window](#resuming) whose client holds a resume key *(Since: 0.7.0)*; the other
states and transitions are the same for every connection.

1. The client sends `hello` with its network hash, the binding hash of every route, its
   limits, the compressions it accepts and the host's token, sealed when the session is
   [encrypted](#encryption).
2. The server checks the protocol and the hashes. On a difference it closes the session
   with `network.protocolMismatch` or `network.schemaMismatch`. Otherwise it reports the
   event `connecting` with the token, and the host accepts or refuses the client.
3. On acceptance the server sends `welcome` and reports `connected`; the client reports
   `connected` when it receives `welcome`. Refusal closes with `network.refused` and the
   host's detail.
4. Both sides then exchange `data` packets until one side sends `close`, the transport
   ends, an error closes the session or the peer stays silent for the timeout.

A client sends nothing but `hello` and `close` before `welcome`; a server sends nothing but
`retry`, `welcome` and `close` before acceptance. Either receiving anything else is
`network.malformed`. On a datagram transport the handshake repeats lost packets and the
server validates the client's address first; the
[datagram handshake](#datagram-handshake) adds those rules. A server with a key answers a
`hello` that is not sealed with a `retry` that carries its public key; [encryption](#encryption)
adds those rules.

### Delivery classes

| Class | Delivery |
| --- | --- |
| `reliable` | every message, complete, in the order sent across all reliable routes of the direction |
| `latest` | the newest message per route; a message not yet started is replaced by a newer one |
| `bulk` | every message, complete, in the order sent across all bulk routes of the direction, after all other traffic; each message is a [transfer](#transfers) |

Transmission order within a packet is: reliable, then latest, then the [tick frame](#tick-frames),
then bulk; [cancel frames](#control-frames) precede them all. A reliable or
bulk message is sent completely before the next one of its class starts; messages of
different classes interleave in fragments. On a stream or message transport a latest
message, once started, is completed; a newer message of the same route then waits in its
place and is itself replaceable. On a datagram transport a newer message starts once the
current one is sent, and the receiver drops an older incomplete one
([latest messages on datagrams](#latest-messages-on-datagrams)).

### Sending

A side sends a payload on its `sends` routes and publishes one on its `publishes` routes,
the [topics](#topics). Both return a status and never throw; the checks apply in table
order:

| Status | Meaning |
| --- | --- |
| `invalidRoute` | the route index is out of range, or the route is not sent by this side with this verb |
| `notConnected` | the connection is not `Connected` |
| `notSubscribed` | a published topic of the server is not subscribed |
| `messageTooLarge` | the payload is longer than the route root's largest encoding; on a bulk route also longer than the transfer limit of either side |
| `queueFull` | the reliable queue would exceed its byte limit, also with the [store frames](#sending-state) a message carries; on a bulk route, 8192 transfers are queued, the new transfer id would be 8192 ahead of the oldest one whose cancel the peer has not confirmed on a datagram transport, or the queued bulk bytes plus the payload would exceed the transfer limit of either side |
| `queued` | the message is queued |

A latest message never makes the queue full itself; it replaces the waiting one. Only the
[store frames](#sending-state) it carries can.

### Topics

A topic is a `publishes` route. Its messages are states: each one is a full record of the
topic's schema, and the receiver gets the full record. On the wire a state travels as a
full record or as a [delta](Schemas.md#deltas) against an earlier state the receiver has
confirmed, whichever is shorter.

*Since: 0.7.0 —* **States, not events.** A topic is a state, not a sequence of events: each
state replaces the one before, and a receiver may miss states in between, start with the
last one only or receive the last one again, as a client of a [server end](#ends) does when
its subscription starts. A `reliable` topic delivers every state it sends, in order, but is
no event stream either. Events that each receiver must see exactly once, such as a chat line
or a hit, go to individual receivers as messages of a `sends` route.

**Subscriptions.** The server decides which client receives which of its topics. A server
connection starts with none of them subscribed; the host subscribes and unsubscribes a
topic per connection, and publishing on a topic that is not subscribed reports
`notSubscribed`. Both are usage errors on a client connection and for a route that is no
topic the server publishes, and do nothing when the state does not change. Subscribing a
connection sends nothing by itself; the host publishes the current state when it wants the
client to start with it, which a [server end](#ends) does for reliable topics. Unsubscribing drops the waiting latest state of the topic and the
sender's ring; a latest state already started is completed and reliable states already
queued are sent. The topics a client publishes are always subscribed.

**Numbering.** Every state has a number modulo 65536. A latest state's number is its
[message id](#frames), taken when its first fragment is sent; a latest state replaced
before it started gets no number. Reliable states are numbered from 0 per topic in the
order they are published. The receiver takes the same numbers: the message id of a latest
state and its own count of the reliable states of the topic.

**Rings.** Each side holds a ring of states with their numbers per topic and direction.
When a state enters
it, the oldest states leave while the ring holds more than 32 states or more than the
baseline limit of full record bytes, but the newest state always stays. The baseline
limit is the smaller of the limits both sides announce in the handshake.

**Sending a state.** Its base is the newest state of the sender's ring that is
confirmed. On a stream or message transport a state is confirmed when the packet
carrying its last fragment is acknowledged, and an acknowledgement confirms every packet
up to the sequence it names. On a datagram transport a reliable state is confirmed when
every byte of its message is acknowledged, and a latest state when a
[confirmation frame](#confirmation-frames) of the receiver names it. The
sender writes a delta against the base when there is one, the
[delta encoding](Schemas.md#deltas-between-records) succeeds, and the delta is shorter
than the full record; otherwise the full record. Then the state enters the ring.

**Receiving a state.** The receiver takes the base from its ring, decodes the delta
against it and reports the full record; a full record is reported as received. The state
then enters the receiver's ring. The receiver's ring always still holds the base: it
received the base and, after it, only states that also entered the sender's ring since,
so the states from the base on fit the same limits. On a datagram transport the receiver
of a latest topic skips states that were lost or overtaken; it then holds fewer states
after the base, which fit the limits all the more.

### Ticks

> **Since: 0.6.0**

A tick is a set of latest topic states that one side publishes as one state of its world.
The receiver reports a tick only when it holds every state the tick names, and then reports
them together, so it never sees a new `World` beside an old `World_Cards`.

**Publishing.** A side opens a tick, publishes the states of its members and closes it.
While a tick is open, a publish on a latest topic the side publishes makes the state a
member of the tick; `include` makes the topic a member with its last published state
without publishing it again, and does nothing when the topic is a member already.
Reliable topics, sends and transfers are never members and pass unchanged while a tick is
open. A second publish of a member in one tick replaces its first state. Closing a tick
reports `notConnected` on a connection that is not connected, which drops the tick, and
otherwise `queued`; an empty tick sends nothing. Opening a tick while one is open,
closing or including without an open tick, including a topic that has no published state
and including a route that is no latest topic the side publishes are usage errors. On a
server a topic that the connection has not subscribed is no member there.

**Numbering.** One tick is in transmission at a time; a closed tick waits behind it. A
waiting tick is replaced by a newer one: each of its members becomes a latest state that
the newer tick's state of the same topic replaces, and the newer tick names the states of
its own members. Ticks are numbered per direction from 0 modulo 65536 when their
[tick frame](#tick-frames) is first written; a replaced tick gets no number.

**Sending.** A tick starts when no earlier tick is in transmission. A published member
then becomes the topic's waiting latest state. An included member names the topic's newest
state when the receiver holds it and no newer state of the topic waits: on a stream or
message transport the newest completely sent state, on a datagram transport a
[confirmed](#confirmation-frames) one. Otherwise the tick publishes the topic's last
published state again, as a delta against the confirmed base or as the full record. With
no confirmed state at all every member therefore travels as a full record, and a tick
never depends on a state lost earlier. A member state that is dropped before it starts
leaves the tick; a tick left without members ends. The sender writes the tick frame after
the last fragment of every state it names. A tick whose members are all held by the
receiver sends only the tick frame, and the receiver reports only the `tick` event; a host
uses it to move its timeline on while the world rests.

**Receiving.** A state whose [mode byte](#topic-messages) marks it as a tick member enters
the receiver's ring as usual but is not reported on arrival. The receiver holds it until
its tick is reported or a newer member state of the route replaces it; held states count
toward the pending received bytes. The receiver holds at most one incomplete tick. A tick
frame whose number is 1 to 32767 ahead of the held tick, or of the last reported tick when
none is held, replaces the held one; any other is ignored. When the receiver holds every
state that the held tick names — held, last reported or in the ring — it reports, in route
order, a `message` event for each member whose named state is newer than the last state
it reported on that topic, followed by one `tick` event with the tick number.

**Datagram delivery.** A packet with a tick frame asks for acknowledgement. A lost tick
frame is sent again while its tick is the newest one in transmission and no newer tick
started.

**Rates.** A tick is published as often as the host closes ticks. `at most every` of a
member stays advice to the host, as for single states.

**Mixing.** A topic may be published alone and as a member of ticks on the same
connection. A state published alone is reported on arrival; the receiver then counts it
as the last reported state of that topic.

### Transfers

A message on a bulk route is a transfer: data of up to the transfer limit, sent with its
size and hash, compressed when that is shorter, and cancellable without closing the
session.

**Sending.** A transfer gets its id when it is queued: the next number of the bulk
numbering, which the host reads from the connection right after `send`. The sender
computes the SHA-256 hash of the data and, when both sides accept Deflate and the data
is not empty, compresses it with the [reference encoder](#deflate). The compressed form
is sent when it is shorter than the data, otherwise the data itself. The message is:

| Field | Encoding |
| --- | --- |
| compression | 1 byte: `0` none, `1` Deflate |
| size | varint of up to 64 bits, the length of the data |
| hash | 32 bytes, SHA-256 of the data |
| data | the data, or its raw Deflate stream ([RFC 1951](https://www.rfc-editor.org/rfc/rfc1951)) |

The size varint follows the [varint rules](#values) with up to ten bytes; a value above
64 bits is not canonical.

**Receiving.** The receiver checks a complete transfer in this order and cancels it with
the code, without reporting it, when a check fails:

| Check | Code |
| --- | --- |
| the message is empty or its size varint cannot be read | `network.transferCorrupt` |
| the size exceeds the receiver's transfer limit or the route root's largest encoding | `network.transferTooLarge` |
| the compression is unknown, or Deflate while the receiver does not accept it | `network.transferCorrupt` |
| fewer than 32 bytes follow the size | `network.transferCorrupt` |
| uncompressed data whose length differs from the size, or compressed data at least as long as the size | `network.transferCorrupt` |
| the Deflate stream is invalid or does not yield exactly the size | `network.transferCorrupt` |
| the hash of the data differs | `network.transferCorrupt` |

A transfer that passes is reported as `message` with the data and the transfer's id. A
message frame of a bulk route whose total exceeds the receiver's transfer limit, limited
by the route root's largest encoding, plus 43 header bytes is `network.messageTooLarge`.
Bulk bytes pending at the receiver count toward their own limit of twice the transfer
limit plus 86 instead of the pending received bytes; exceeding it is
`network.queueFull`.

**Progress.** Both sides report `transferProgress` with the route, the id, the bytes
and the total of the transfer's message, header included. The receiver reports the
bytes it holds whenever a frame adds bytes; the sender reports the bytes the peer
acknowledged: on a stream or message transport the written bytes up to the end of
each acknowledged packet that is one of the last 256 data packets it sent, on a datagram transport the acknowledged bytes of the
transfer. A progress event replaces the newest pending event when that reports the same
transfer, so a host that takes events late sees one event with the latest count. The
receiver's `message` follows its last progress event.

**Cancelling.** The sender's host cancels a queued transfer by its id with an optional
code, `network.transferCancelled` when it gives none, as long as not every byte was sent
once; afterwards, for an id no queued transfer of the route carries and on a connection
that is not connected the cancel reports false and changes nothing. A route this side
does not send as bulk or an invalid code is `invalidArgument`. Cancelling sends a
[cancel frame](#control-frames) to the receiver, also for a transfer not yet started, and
reports `transferCancelled` locally. The receiver cancels a transfer that fails a check
the same way. A cancelled transfer sends no further bytes, keeps its id, and reports
neither progress nor `message`; the session continues.

On a stream or message transport the sender writes the cancel frame in queue order: in
place of a transfer not yet started, and before the rest of a started one. The receiver
then accepts a cancel only for the transfer in progress or, when none is, for the next
id; any other is `network.malformed`. On a datagram transport cancel frames are sent at
once and resent until acknowledged. The receiver takes the id as a frame of the bulk
class of [datagram delivery](#datagram-delivery): it ignores a cancel for an id it
already reported, skipped or cancelled, an id outside that window is
`network.malformed`, and it marks a transfer ahead of it cancelled, so the next transfers
are reported without it. A received cancel reports `transferCancelled` with the peer's
code once per transfer and stops the sender's transfer when it is still queued.

#### Deflate

The reference encoder writes one final block with the fixed Huffman code (`BFINAL` 1,
`BTYPE` 01) and greedy matches; the end-of-block symbol follows the last symbol and the
last byte is padded with zero bits. Both ports produce the same bytes for the same data.

1. Two tables of 32768 entries hold chain heads and links. Every head starts at none;
   links are written before they are read. The hash of position `p` is
   `((d[p] << 10) xor (d[p+1] << 5) xor d[p+2]) and 32767`. Inserting `p` with at least
   three bytes from `p` on stores the head of its hash as the link at `p and 32767` and
   makes `p` the head; a position with fewer bytes is not inserted.
2. At position `p` with at least three bytes left the encoder walks the chain from the
   head of `p`'s hash, at most 32 candidates, stopping before a candidate more than
   32768 bytes back. It compares each candidate with `p` up to the smaller of 258 and
   the bytes left; a longer match replaces the best one, the first of equal length
   stays, and a match of the full length ends the walk. The next candidate is the link
   stored at the current candidate's slot.
3. A best match of at least 3 bytes is written as length and distance and every
   position it covers is inserted; otherwise the byte at `p` is written as a literal
   and inserted. The encoder continues after the written bytes.

Every Deflate stream ([RFC 1951](https://www.rfc-editor.org/rfc/rfc1951)) of any block
types is accepted when it ends with its final block, yields exactly the size and leaves
no byte after the final block's last byte. Code tables that zlib rejects are invalid:
over-subscribed lengths, and incomplete ones except a single literal or distance code of
length 1. The fixture `conformance/fixtures/Network/deflate.json` holds the reference
encoder's output and accepted and rejected streams.

### Stores

> **Since: 0.7.0**

A network synchronizes one [store](Documents.md#the-store-model) per view of a handle type it can carry with state:

- every view of a type an `owns` route names that has a state, in the order of the `owns` lines of the [network
  hash](#network-hash): one per route without a [block](#owns-blocks), one per `as` line of a block;
- then, in ascending scalar order of their names, the types [attached](Schemas.md#handles) to an owned root: every type an
  [`attached` line](#attached-types) of a block names, with the clauses of that line, and every one with a state whose root a
  route without a block names and that a route root, the view of an earlier store or a `subscribes` route reaches at any
  depth, with `sending state` and `accepting changes from` of its root's route. Its root's owner owns it.

A stateless type has no store: its handles cross the network as identities only. A store's position, counting from 0,
is its store index; its channel is the route count plus the index plus 1. The *view* of a store is the projection of
its `owns` route or line, or else the type's state schema; it is bound with the network's parameter values, and every entry
travels in its encoding as an [entry](Schemas.md#entry-deltas).

The owner registers one [resolver](HostRuntime.md#handles) per handle type it owns, which serves every view of the type, and
the host passes the party every call of those stores reads. The resolver is authoritative: a writable or read-only native [source](HostRuntime.md#sources), a
store read from files or any other authoritative resolver; registering a cache (authority `cache`) is an argument
error, since a cache never makes a side the owner ([ownership](Language.md#ownership)). The receiver keeps a *cache*: a store of the same type and view behind the same read API, which
the receiver reads but does not own. Each change replaces the cache by a new store, and the connection reports
`storeUpdated` with the store index and the [cache view](#cache-updates) of the change. The cache is the receiver's only copy; a host registers the connection's
resolver of the type to let scripts read it. With several views the resolver answers each call from the cache of the view the
call's projection [reads](#reading-handles), and a call that reads none as missing; it lists the entries of the view a
projection reads, without one those of the full state, and cannot list when there is none. It then reports `HasViews`, and so does the change route for
the type ([several views](HostRuntime.md#several-views)). That resolver answers from the cache; a handle the cache lacks answers
*missing* and, while the connection is connected, queues a resolve request for it, so a later read finds it. Its
authority is `cache`, and it answers `contains` for a handle the cache holds, a pinned handle only in exactly its version.
To a call whose [held version](HostRuntime.md#unchanged-answers) is the version the cache answers for the entry, the
native version it arrived with (the content hash for a type `versioned by hash(#ges)`), it answers `unchanged`.

For a [`resolved` parameter](HostRuntime.md#resolved-arguments) the resolver gives the *current* answer, or answers
pending and requests the entry. Current from the cache are:

- every answer once the connection is no longer connected;
- a pinned handle whose exact version the cache holds;
- an entry of a store that [sends state](#sending-state), unless the receiver evicted it: the owner sent it before the
  message, so a handle the cache lacks is missing;
- an identity asked again after the waiter reported an arrival, once its request is answered.

Every other identity is requested, joining a request that is already on its way, and answered pending. A request that
finds the send queue holding its largest number of messages is sent once the queue has room; until then its identities
stay pending, also when asked again, and the cache does not answer them as current. When an answer to
an identity a held message waits for arrives, the resolver reports it to the waiter of each host that asked; the host
asks again in its next frame. Closing the connection reports an arrival to every waiter, and the cache then answers.

*Since: 0.7.0 —* a handle whose [id of several values](Schemas.md#ids-of-several-values) is not its canonical text names no
entry: a connection neither requests nor subscribes to it, and an owner's reported change of one is not sent. A frame that
carries one is `wire.invalidText`.

Requests and answers:

1. **Fetch.** The receiver asks for the index of one module, or of every entry with the empty module name: an index
   request. A module is the part of an entry id before a dot; the empty name selects every entry, `drone` the entries
   whose id starts with `drone.`.
2. **Index.** The owner lists the identity and [entry hash](Schemas.md#entry-deltas) of every object its resolver's
   `handles` lists in that module and resolves visible, in identity order, in one or more pages. Objects resolved
   missing or not visible are left out. The entry hash is SHA-256 over the full record of the view state, whatever the
   type's version form.
3. **Compare.** After the final page the receiver drops the cached entries of the module the index no longer lists and
   requests those that are new or have another entry hash, with resolve requests in pages. Entries with an equal
   entry hash are not sent again. The owner forgets what it remembers of entries its index no longer lists.
4. **Resolve.** For a resolve request the owner resolves the listed identities in one batch, as `ResolveMany` does, and
   answers each with an entry: in full, as a delta against the entry the receiver holds, `unchanged`, `missing` or
   `notVisible`. Requests of identities the receiver has requested already and not yet received are not repeated.
5. **Apply.** The receiver checks each entry's entry hash against the full record it rebuilt from the entry, before it
   decodes it, puts it into the cache and drops entries answered `missing`, `notVisible` or `removed`.

The owner hashes the state it encodes: the encoding rounds each value to its step and bounds, so the receiver rebuilds
exactly the hashed bytes, also from a resolver answer between steps. Two answers that encode alike have one entry hash
and travel once. For a type `versioned by hash(#ges)` the owner decodes its own full record of each entry it writes and
carries the content hash of that state as the native version, so the version the receiver answers is that of the state
it holds; a host that resolves the object itself hashes the value as answered. Resolvers should answer values on their
steps, so that both versions agree.

The owner remembers per connection the entry hash and encoding of each entry the receiver holds, the encoding shared with
every connection that holds the same state ([push work](#push-work)), and sends a delta against it only when the delta is
shorter than the full encoding. It also remembers the version its resolver answered for
that entry and passes it as the [held version](HostRuntime.md#unchanged-answers) of every later resolve of the entry, for
an index, a resolve request, sent state or a subscription. An entry its resolver answers `unchanged` is the one the
receiver holds: the owner lists its remembered entry hash in an index and answers it `unchanged`, or leaves it out
where only changes travel, without checking, hashing or encoding a state. A fetch or resolve that finds no room in the send queue
reports `queueFull`, and the host repeats it; the receiver's own resolve requests after an index or a miss wait in the
queue regardless of its byte limit. An owner request that arrives while the send queue holds its byte limit waits, in
arrival order, until the queue has room; waiting requests count toward the pending received bytes.

**Several views.** The views of a [block](#owns-blocks) share the resolver and nothing else: each has its own index,
requests, remembered entries, subscriptions and frames, and an entry may be held in one view and not in another. The owner
asks the resolver for the full state, without a projection in the call; the resolver answers the object's state and need not
know the views. A push and a party change ask once for all views, without a held version, because the views may hold different
ones; an index, a request, a subscription's initial state and sent state ask for their view. Each view then applies its
[rule](#visibility-rules) to that state, its projection and the projection's `where`. An entry that fails either is answered
`notVisible` in that view, or left out of an index, like an object of a [filtered projection](#cache-eviction).

The entries of a store [without a version](#reading-handles) carry *none* in the version field, and the resolver of its cache
answers without one. An entry with a version there is malformed, so a change of a hidden field leaves no trace: an entry whose
view encodes alike is not sent at all.

#### Cache updates

> **Since: 0.7.0**

Each `storeUpdated` event carries the *cache view* of its change: four lists of identities, each in handle order, that
tell what the cache holds now against what it held before.

| List | Holds |
|---|---|
| `added` | entries the cache did not hold, whatever brought them: an answer to a fetch or resolve, the initial state or a pushed frame of a [subscription](#store-subscriptions) or the [state sent](#sending-state) with a message |
| `changed` | entries the cache held and now holds at another entry hash |
| `removed` | entries the cache held that the owner answered or pushed `missing`, `notVisible` or `removed`, or that an index no longer lists; and an entry the cache did not hold that the owner answered `notVisible` while an unanswered [subscription](#store-subscriptions) covers it, such as the initial state of an entry subscription to an entry that is not visible *(Since: 0.7.0)* |
| `evicted` | entries this side [evicted](#cache-eviction) to make room |

Each entry of `removed` and `evicted` carries its *removal reason*, so a view can tell a private object from a deleted one.

An entry arriving with the entry hash the cache holds is in no list. The view is net: an identity stands in at most
one list of an event, because an apply never evicts the entries it puts or removes. An eviction reports its entries only
in `evicted`: in the event of the apply that needed the room for entries of the same store, and in an event of its own
for each other store. The cache view is independent of the *changes* the cache watchers hear (below), which leave out
what a fill brings for the first time and what an eviction drops.

##### Removal reasons

> **Since: 0.7.0**

| Reason | List | The cache dropped the entry because |
|---|---|---|
| `missing` | `removed` | the owner answered or pushed `missing`: it has no such object, as for an object it deleted |
| `notVisible` | `removed` | the owner answered or pushed `notVisible`: the object exists, but the owner does not show it to this side, or it left a [filtered projection](Schemas.md#filtered-projections) |
| `removed` | `removed` | the owner answered or pushed the [entry form](Schemas.md#entry-deltas) `removed`: the object left the listed set |
| `unlisted` | `removed` | an index no longer lists it; an index leaves out missing and invisible objects alike and does not tell which |
| `evicted` | `evicted` | this side evicted it; the owner may still have the object |
| `reset` | `removed` | a [new session after a reconnect](#reconnecting) emptied the cache; the owner may still have the object |

The reason is the last marker of the entry in the frame, or the pages of one pushed frame, that removed it. It needs no
wire data of its own: the markers and the index already carry it. The changes the cache watchers hear keep their
`removed` kind; the reason of a pushed removal stands in the event's `removed` list.

#### Cache eviction

When an apply would take the store bytes past their [limit](#limits), the receiver evicts the least recently used
entries of all its caches first, until the new entries fit: an entry is used when it is received or read, and entries
of equal use go in store index and then [scalar order](Semantics/Determinism.md#text-order) of their entry ids. It keeps the entries it is applying, entries a held message
waits for and entries it has requested and not yet received. A snapshot of a held message and the states a running
handler reads are copies, so eviction never changes them. For the evicted entries of each store the receiver queues
forget frames in identity order and reports `storeUpdated` for every other store it changed, with its evicted
entries in the [cache view](#cache-updates). Only when the entries it
may evict do not free enough bytes does it close with `network.queueFull`.

The owner drops what it remembers of a forgotten entry, so its next answer sends the entry in full. A delta against an
evicted entry, or `unchanged` for an entry the receiver no longer holds, that the owner sent before it read the forget
frame is dropped, and the receiver requests the entry again.

**Filtered projections.** A store whose view is a [filtered projection](Schemas.md#filtered-projections) holds only the
objects whose state passes the rule. The owner leaves the others out of its index and answers them `notVisible`, both
to a resolve request and as a marker when the receiver holds an entry that left the view; the receiver drops it like
any `notVisible` entry. Outside the view an entry has no version, so the owner forgets what it remembered of it, and an
object that enters the view again travels in full. The receiver's cache holds only the entries it received: its
resolver lists the cache alone.

An owner without a registered resolver answers every index with no entries and every identity with `missing`. A resolver
that throws, answers a handle of another type, or gives a state that does not encode in the view, and an entry that does
not fit a store frame, close the connection with `network.storeFailed`; its detail names the handle type. *Since:
0.7.0 —* The error stays with the owner: when an error caused the close, such as one the resolver threw or the
call rejected, the owner's own `closed` event (on a server end `clientDisconnected`) carries its description as the
cause, and the `close` packet carries only the detail. A resolver of a type without `versioned by` that answers with a
version is rejected at that call ([versions](HostRuntime.md#handles)).

Script-declared handle types never travel: a network names only handle types of its schema set, and a program's own
types have no store or route. A per-field marker that sends one field's state while another field of the same type
sends handles alone is not part of this version: the choice is one per [view](#owns-blocks) of a handle type and network.

#### Change requests

A receiver sends the [change requests](HostRuntime.md#change-requests) of its host to the owner of a store whose route
is `accepting changes from` its side. A connection's `ChangeRoute` (Swift `changeRoute`) is the route a host registers
for each type whose store this side receives. Its send queues the operations of one block as one request frame on the
channel of the first operation's store, in block order, with the overwrite flag, the block's idempotency key and each operation's base. An
operation goes to the [view](#choosing-a-view) its `Projection` names (Swift `projection`), without one to the unnamed
view. A script's operation names the projection of the handle it is written through where the type has
[several views](HostRuntime.md#several-views), and none otherwise. It throws, which settles the transaction as `#unreachable`,
when the connection is not connected, an operation names a type or view without a store this side receives, or the request does
not fit a store frame or the send queue's byte limit.

The owner answers a request at once, without an event, when an operation lacks the [right](#rights-to-change) to its change
(`#noRight`), a store the request names has no registered resolver (`#notOwned`), another session leases an entry it changes
([`#leased`](#lease-checks)) or it asks for a [lease](#lease-requests-on-a-connection). Otherwise it reports `changeRequested` with the
store index and the request, with its operands [trimmed](#trimmed-text) where the network says so, whose author is the party the store's resolver was registered with; a store that accepts
changes needs a party of at least 1. That party is the request's author in the owner's [key
table](HostRuntime.md#idempotency-keys): a host that wants a repeat after a reconnect recognized passes the reconnected
peer the same party, since GES authenticates no party itself. The host submits the request with `SubmitChangeRequest` and the connection's
`ChangeAnswers` sink (Swift `changeAnswers`), or answers it with `AnswerChange(request, reason, detail, conflicts, issues)`, where `conflicts` counts the conflicts it
parked and requires `#conflict`, and `issues`, the [issues](HostRuntime.md#answer-issues) of a rejection, name operations
of the request in strictly ascending order with an optional detail tag; other issues and issues with an application are
an invalid argument. Both queue the
answer on the request's channel regardless of the send queue's byte limit; an answer that finds the connection no longer
connected is dropped. When the queue holds its largest number of messages, `AnswerChange` reports `queueFull`, and an
automatic answer or one through the sink closes the connection with `network.queueFull`.

<a id="rights-to-change"></a>**Rights to change** *(Since: 0.7.0)*. The owner checks each operation of a request
against the one store it names, so the rights of several views never add up. The other side has the right to an operation
when all of the following hold:

1. The store accepts changes from it.
2. The entry is visible through the store's view: the resolver answers a state, and the `where` of a filtered projection and
   the store's [visibility rule](#visibility-rules) pass on it.
3. The rule of `accepting changes from client where rule`, if any, is true for the entry. It is tested like a visibility rule on the
   entry's current full state with the connection's party values, so a resolver that answers with the view's Record closes
   the connection with `network.storeFailed`.
4. Through a projection the operation writes a place the view shows: its path is at or below a place of the state that the
   view takes, by its name, renamed or from inside a Record, through every projection between them. A view that takes `icon: look.icon`
   gives the right to `look.icon` and what lies below it, but neither to `look` nor to another field of it. No projection gives the right to set or
   remove a whole entry, to `removeAll` or to create an entry, since each writes fields the view does not show.

An operation's [path](HostRuntime.md#change-paths) names the **field of the state**, also where a view renames it: through
`as { label: title }` a change of the label writes `title`. Scripts already send this name, and the owner's host, its checks and its log know no other.

**Entries that come and go.** Only the state before the request counts for an entry that exists, so a change that takes it out
of the view, such as archiving it, is allowed. An entry that is missing has no state to test. Through the full state the
request may create it: the visibility rule and the rule for changes are then tested on the state the request's operations leave it
in, so nobody creates an entry they could not see or change. Operations that leave a missing entry without a valid state
pass, and the host's checks reject them. An entry of an [attached type](#attached-types) is tested by its own line, never by
the rights to its root: whether the root exists is the host's check, whose answer
[`#missingRoot`](HostRuntime.md#entries-and-their-root) tells a writer that may create the entry that there is no such root. A
line whose root is not for everyone should therefore name its root in a rule. Removing a root in turn needs only the right to the
root: that its attached entries go with it is the owner's policy, not the writer's change, so the writer needs no right to
them and need not see them. `removeAll` needs the right to every entry it covers; a resolver that cannot list its
entries gives none.

**The refusal.** When one operation lacks its right, the owner rejects the whole request with `#noRight` and one
[issue](HostRuntime.md#answer-issues) per such operation, each with the detail `noRight`. The answer does not tell which condition failed:
a hidden entry, one the rule protects and, through a projection, a missing one are answered alike. Answers carry no state and no version, also not with `#conflict`.

**Repeats.** A request whose key the owner's host already knows passes without these checks, since a [repeat](HostRuntime.md#idempotency-keys)
runs nothing and only receives the first answer; without this, a repeated "archive" would be refused although it had worked.
The host is the one passed to `Own`; without it every request is checked. Keys belong to the party of `Own`, so different users
need different parties. If the key is free again when the host takes the request, for example because its time ran out, the
host rejects the request with `#noRight` and the same issues, and so does [`GesChangeCheck`](HostRuntime.md#change-checks).

The owner checks rights when the request arrives. An embedding that decides requests later than it reads the connection must
itself handle what changed in between. The rights are no validation: the host's [checks](HostRuntime.md#change-checks),
validators and handlers decide the requests that pass.

The receiver reports the answer as `changeAnswered` with the store index, the transaction id of the request, the reason
(`None` when applied), the detail, the number of parked conflicts and the issues; its host passes them to `ReceiveChangeAnswer`. The connection keeps no state of a
request: a request whose answer never arrives, for example because the connection closed, is settled by the host's
[timeout](HostRuntime.md#change-requests) or `Reset`.

A receiver whose host applied a request after its timeout [compensates](HostRuntime.md#compensation) it through the same
route: `Compensate(id, type)` queues a compensation frame on the channel of the type's store, among several views the first
that accepts changes, and throws as a send does. The owner knows the request by its author and id, whatever view it used.
The owner answers a compensation at once with `#notFound`, without an event, when the store does not accept changes or
has no registered resolver, since it applied no request there. Otherwise it reports `compensationRequested` with the
store index and a `GesCompensationRequest` of the resolver's party, the transaction id and the type; the host passes it
to `CompensateChangeRequest` with the connection's `CompensationAnswers` sink (Swift `compensationAnswers`), which queues
the answer as a change answer is queued. The receiver reports it as `compensationAnswered` with the store index, the
transaction id and the reason (`None` when compensated); its host passes them to `ReceiveCompensationAnswer`. A
compensation is sent once: the connection does not repeat it after a lost connection, and an unanswered one is settled
by the host.

#### Store subscriptions

A receiver keeps a cache current through [subscriptions](HostRuntime.md#subscriptions): the owner sends the initial
state of what a subscription covers and then pushes each change of a covered entry. The connection's `ChangeRoute`
(Swift `changeRoute`) carries them; its `Subscribe(target)` queues a subscribe frame on the channel of the target's
store, the view it [names](#choosing-a-view), with a subscription number one above the last of the connection, the target kind and the root or entry identity,
regardless of the send queue's byte limit. It answers false, and sends nothing, when the connection is not connected, the
type has no store this side receives, a root target names a type without a part, an entry target's handle has a part
exactly when its type has none, or the send queue holds its largest number of messages. `Unsubscribe(target)` ends the
subscription at once and queues an unsubscribe frame with its number while the connection is connected; when the queue
holds its largest number of messages it closes the connection with `network.queueFull`.

A target without such a view, or of an [attached type](#attached-types) without a line, is refused with `notShared`: `Subscribe` answers false, sends nothing and reports
`subscriptionRefused` with the store index -1, which names no store. Targets of two views of a type are two subscriptions,
each with its own number, initial state and end, and one entry may arrive through several.

The owner answers a subscribe frame in arrival order:

1. Without a registered resolver the subscription waits for `Own` (Swift `own`): it counts toward the
   [subscription limit](#limits) at once, which refuses it with `limit` when the other side already holds as many, and
   `Own` serves the waiting subscriptions in arrival order, after a [static subscription](#static-subscriptions) of the
   store. An unsubscribe frame ends a waiting subscription.
2. For a store or root target it lists the objects of its resolver's `handles` that the target covers, together with the
   covered entries the receiver holds, in identity order without repeats; a resolver that cannot list (`handles` none)
   refuses with `notEnumerable`. A store target covers every entry, a root target the parts of its root, an entry target
   its entry.
3. It resolves them in one batch. The initial state is the visible entries and, for entries the receiver holds, the
   `missing` or `notVisible` markers; its bytes are the encodings of the visible states in the view. *Since: 0.7.0 —*
   An entry target whose resolver answers `missing` is refused with `missing`, after a `missing` marker when the receiver
   holds the entry; only [leases](#pushed-leases) accept it. One whose resolver answers `notVisible` is accepted like any other: its initial state is the
   `notVisible` marker, whether or not the receiver holds the entry, with no bytes, and the subscription then holds the
   entry exactly as an accepted subscription holds an entry that leaves the view; when the entry becomes visible, a push
   sends its full state. An owner that does not want to reveal whether an object exists answers `notVisible` for missing
   objects too; that is the owner's choice, not a rule of GES.
4. It refuses with `limit` when the other side holds as many accepted subscriptions on the stores this side owns as the
   [subscription limit](#limits) allows, or the initial state would take the bytes of their initial states past the
   subscribed bytes limit. Later growth of a subscription is never refused.
5. Otherwise it queues the initial state as entries frames, as it answers a resolve request, and then the answer
   `accepted`. A host passed to `Own(type, resolver, party, host)` (Swift `own(_:resolver:party:host:)`) counts the
   target as an [owned subscription](HostRuntime.md#subscriptions) while it lasts.

An unsubscribe frame ends the subscription with that number; a number without one, such as a refused subscription's,
is ignored.

**Pushing.** The owner host registers the connection's `StoreListener` (Swift `storeListener`) for each store this side
owns with `WithStoreListener`; a [server end](#ends) has one listener that pushes every change to all its clients'
connections in one [push round](#push-work). After each commit the listener collects the created, changed and removed
entries any subscription of the other side covers, resolves them in one batch and queues them, in identity order, as one
pushed frame per subscribed view, in store order, of one or more pages: entries in full, as deltas, `missing`, `notVisible` or `removed`, as an answer sends
them. A push that does not fit the send queue or whose resolver fails closes the connection as an answer does; in a round
a failing resolver closes every connection of its group.

What a pushed frame holds for a changed entry that a subscription of its view covers depends on whether the view shows the
entry, which takes a true [rule](#visibility-rules) and, for a [filtered projection](Schemas.md#filtered-projections), a state
that passes its `where`, and on whether the receiver holds it in that view:

| The entry | The receiver holds it | The receiver does not hold it |
| --- | --- | --- |
| is shown | a delta or the full state; nothing when its encoding is unchanged | the full state |
| exists and is not shown | `notVisible` | nothing |
| is missing or removed | `missing` or `removed` | nothing |

So a commit that changes only entries a view does not show, or only fields it does not share, sends nothing for that view. A
commit that moves an entry from one view to another arrives as one frame per view, in store order and not as one state: the
receiver may apply the entry's arrival in the first view before its departure from the second, or the reverse, and for a
moment hold it in both or in neither.

**Receiving.** The receiver reports an accepted answer by no event and passes it to `AcceptSubscription` of its
`ReceivingHost`, after the initial state it answers, once the embedding has taken the events received before it, so that
the changes they carry fire before the acceptance; a refusal ends the subscription and reports `subscriptionRefused`
with the store index, the target and the refusal (`limit`, `missing` or `notEnumerable`, or its own `notShared`). The connection has already
passed the refusal to `RefuseSubscription` of its `ReceivingHost` (Swift `receivingHost`, held weakly), the host whose
change route it is, so the event only informs the embedding, which does not pass it on. An answer to a subscription the
receiver ended already is ignored, and an acceptance still waiting in the event queue when its subscription ends is
dropped. The receiver counts the pages of a pushed frame toward the store bytes, making room
for each page as an apply does (below), and applies the final page as one state. The `storeUpdated` event of an apply
carries the *changes* its host reports to `ReportChanges` for the watches of the cache, in handle order: a pushed frame
creates, changes and removes entries; any other arrival changes only an entry the cache held at another entry hash
that no unanswered subscription covers, whose acceptance takes the membership of the filtered watches from the initial
state instead, so a watch without a filter hears no change the initial state brought, and an eviction changes nothing.

While a subscription the owner accepted covers an entry, the cache is current for it: the resolver answers from the
cache, and a handle the cache lacks is missing without a request. [Eviction](#cache-eviction) keeps every entry a
subscription covers, also one still unanswered. When the remaining entries do not free enough bytes for an apply or a
page of a pushed frame, the receiver refuses its newest subscription with `limit`: it queues the unsubscribe frame, ends
the subscription in its receiving host and reports `subscriptionRefused`, and repeats this until the entries fit; only
without a subscription left does it close with `network.queueFull`.

*Since: 0.7.0 —* **Entries that are not visible.** A receiver that subscribes to an entry the owner does not show
reports a `storeUpdated` event whose `removed` list holds the entry with the [removal reason](#removal-reasons)
`notVisible`, also when its cache did not hold the entry, and no change for the watches; then the acceptance. The cache
holds no entry for it, and its resolver answers it as missing, without a request, as for any subscribed entry the cache
lacks. The event tells such an entry from one still waiting for its initial state, which has no event yet. While the
entry stays invisible nothing more arrives; when it becomes visible, a pushed frame brings its full state, reported in
`added` and as a created change. An entry the owner has no object for is refused with `missing` instead.

A closed connection ends every subscription without an event, whichever side closed it: the owner releases its owned
subscriptions, and the receiver forgets its own. Disposing an [end](#ends) (Swift `release()`) also releases the owned subscriptions
of its connections.

#### Push work

> **Since: 0.7.0**

An owning side does the work of a store change once wherever its result does not depend on the connection. A [server
end](#ends) pushes each change to all its clients in one *push round*; a connection whose own `StoreListener` (Swift
`storeListener`) a host registered runs the same round for itself alone. The connections whose resolve calls of the
store see equal inputs, the same resolver, host, party and [party values](#party-values), form one *group*: a
resolver's answer depends only on the inputs of its call ([handles](HostRuntime.md#handles)).

| Work of a push | Runs once per |
|---|---|
| collecting the created, changed and removed identities of the type, in identity order | change |
| the resolve call | changed entry and group, for all [views](#owns-blocks) of the type |
| the [visibility rule](#visibility-rules) | changed entry, group and view |
| checking the answered state, its projection and filter, its encoding in the view, its [entry hash](Schemas.md#entry-deltas) and, for a type `versioned by hash(#ges)`, its native version | answered state and view, for all groups and connections |
| the entry record, in full or as a delta | answered state, view and *base*: the entry hash a receiver holds, or none |
| the coverage of the subscriptions, the comparison with what the receiver holds, the pages and their queueing | connection and subscribed view |

A type with several views passes no held version ([several views](#stores)). With one view a resolve call of a group passes as held version the version the group's first connection holding the entry holds. An
`unchanged` answer covers only the connections that hold that version: for the others the round resolves the entry once
more without a held version. An answered state is the same when the resolver answers with the same Record, model or
document under the same passed version; each connection then compares its entry hash with the one it holds and copies
the entry record written for its base. Index, resolve and subscribe answers, [sent state](#sending-state) and the
re-test of a party change resolve per connection, the last once per entry for all views and the others per view, but check, encode and hash an answered state through the same table.
The owner keeps the encoding of each entry's current state while some connection holds the entry; an encoding of an
older state lives on while some connection holds it, as its base. An entry no connection holds any more, because the
receivers dropped or evicted it or their connections closed, leaves the table; one that no connection took leaves it
when its resolver answers it missing or an index of its module no longer lists it. Every connection receives exactly the
pushed frame it would receive alone.

#### Static subscriptions

> **Since: 0.7.0**

A store that the network marks `subscribed` with a [`subscribes` route](#declaration) is subscribed by the connection
itself, under the reserved subscription number `0` with the store target, without a subscribe frame and without
counting in the receiver's host. When a connection becomes connected:

- The receiver holds the subscription as unanswered at once. Its change route's `SubscribesStore(type, projection)`
  (Swift `subscribesStore(_:projection:)`) answers true for the store's view, [named](#choosing-a-view) as in a subscription, from the connection's creation until the subscription ends,
  so its host counts every [watch](HostRuntime.md#subscriptions) of the store as covered.
- The owner serves the subscription as it answers a subscribe frame of a store target, before it queues any message of
  its own: the initial state and the answer `accepted` arrive before every message the owner sends after the handshake.
  Without a registered resolver it waits for `Own` (Swift `own`) and serves it there. A host passed to `Own` counts it as an owned subscription.

The subscription follows the rules of the other subscriptions: the same [limits](#limits) on the owner, which refuse it
with `limit`; the same pushing, current cache and [eviction](#cache-eviction) exemption; the same refusal by the
receiver when only subscribed entries could free the store bytes. Each subscribed view has a static subscription of its own,
so a refusal ends only that view's; the limits count them all. A refusal ends it for that connection with a
`subscriptionRefused` event; it is not repeated. A store subscription of the receiver's own on the same store is held
beside it.

#### Leases

> **Since: 0.7.0**

A side that owns a [lease type](Schemas.md#leases) and its root may hand the connection the
[`GesLeases`](HostRuntime.md#leases) of the type. Its connection then gives the other side a session, decides its requests
for leases, pushes every lease that begins or ends and refuses a change to an entry that another session leases:

```gess
network :Desk as {
  party user: :UserId
  server owns @Workflow accepting changes from client
  server owns @WorkflowLease accepting changes from client
}
```

A [server end](#ends) takes the leases for all its clients with `AddLeases(leases)` (Swift `addLeases(_:)`), before or after
they connect. A connection without an end takes them with `UseLeases(leases, session)` (Swift `useLeases(_:session:)`), where
the embedding opened the session, calls `Advance` at `NextDeadline` and reports removed entries of the root to the
connection's `StoreListener` or to `Removed`. Leases need an owned store of the root, else the call is an argument error; a
network without a route of the lease type still enforces them, for an application that grants leases by its own commands.

##### Lease stores

A lease type has a [route](#declaration) of its own. The side that owns it must own its root in the same network, since only
the owner of the entries can enforce their leases; a root without a route or with the other side as owner is
`schema.invalidRoute`, reported at the route's root. Otherwise the route is that of any keyed type, with views, rules and
subscriptions of its own.

The leases are the only source of the store: `Own` (Swift `own`) for a lease type with leases, and leases for a type with another
source, are argument errors. They live in memory, so entries of a document or a store file never become leases: an owner that
registers such entries with `Own` shows them as ordinary entries, and they grant nothing and protect nothing.

##### Who sees a lease

A lease is visible to the other side only while both hold:

1. at least one line of the root's route shows it the leased entry: through any view, its filter, the resolver and the line's
   `visible where`;
2. the lease line's own `visible where` holds for the record of the lease.

A lease that is not visible looks like no lease. A resolve, an entry subscription and the initial state of a store or root
subscription answer it `missing`, never `notVisible`, a listing leaves it out, and it is neither pushed nor counted. So nobody learns from the
lease store that a hidden entry exists or that somebody works on it. This holds for every store of a lease type, also one that the
owner fills with `Own` instead of leases. An owner that has no source for the root shows no lease.

Visibility is tested again when

- the leased entry changes, appears or is removed: the owner asks once for the lease of each such entry and tests only those;
- the [party values](#party-values) change: for every lease, as for all entries;
- the root gets its source with `Own`.

A lease that becomes visible is pushed as a new entry and one that becomes hidden as `missing`. When one change does both, the root's frame
leaves first and then that of the lease: the receiver never reads a lease of an entry it does not have yet, and when the entry
goes, its lease follows at once, in the same packet when both fit. A lease whose visibility does not change is not sent again.

The owner asks the root's resolver synchronously in one batch per view, after it knows which leases stand. If that resolver fails
or gives an invalid answer, the connection closes with `network.storeFailed`, as for the root's own store, and no lease is sent.

A holder that no longer sees the entry no longer sees its own lease either. The lease itself stays until it ends, its requests to
keep it are refused with `#noRight`, and it can give the lease back.

##### Lease sessions

The other side's session follows its connection. `LeaseSession(client, type)` of a server end and `LeaseSession(type)` of a
connection (Swift `leaseSession(client:type:)`, `leaseSession(_:)`) give its number, or 0 without one, for the questions and
commands of an application that changes entries itself.

| The client | Its session |
| --- | --- |
| connected as a new client | is opened before `clientConnected`; a handshake that fails or is refused opens none |
| suspended in a [resume window](#resuming) | is suspended, so its leases last for their `grace` time, and without one end at once |
| resumed | goes on once the resumption is [final](#resuming); a client that resumes while still connected was suspended for a moment |
| closed, replaced or expired | is closed with all its leases |

When [party values](#party-values) change, the leases of the session end, since they belong to the user who took them; setting
equal values ends none.

##### Lease requests on a connection

A change request with an operation on the lease store is a [request for a lease](HostRuntime.md#lease-requests). The
connection decides it when it arrives, without an event, and answers it. The [rights](#rights-to-change) differ from those of
other stores:

- The lease line must accept changes. A projection of it grants nothing, whatever the operation.
- Giving a lease back, `Remove`, needs no more.
- `Set` also needs the right to change the leased entry through at least one line of the root: the line accepts changes, shows the
  entry, and its rule for changes passes. So a missing or hidden entry and an id the root cannot have are `#noRight`, not `#notFound`.
- `Set` needs the right to the record as well: the lease line's `visible where` and its rule for changes must pass on the record of the
  lease that stands, or on the record the [policy](HostRuntime.md#lease-policy) grants, which then begins no lease.

The party of the request, which the policy reads, is that of the root's resolver, and the policy also gets the connection's party values.
A root without a resolver answers `#notOwned`. A request that arrives while the leases are deciding or reporting another
change is `#refused`, and so is one after the application closed the session. [Keys](#rights-to-change) of lease requests are not
remembered: each request is judged anew.

##### Lease checks

Every other change request is checked against the leases when it arrives. The owner decides in this order, and the first
refusal is the answer:

1. A malformed request closes the connection.
2. An operation without its right: `#noRight`, which also hides whether a lease exists.
3. A store without a source: `#notOwned`.
4. An entry another session leases, as [`Check`](HostRuntime.md#lease-checks) names it: `#leased`, for the whole request.
5. Everything else belongs to the application, which hears `changeRequested`.

So `#leased` comes before any event, base check or parked conflict. A request whose [key](#rights-to-change) the owner's host
knows passes, as with rights, since a repeat only fetches the first answer; when the key is free again the host rejects it with `#leased`
and the same issues. A request that passes names the other side's session of every lease type, its
`LeaseSession(type)`, so an owner's host that [has the leases](HostRuntime.md#leases-in-a-host) checks it once more when it decides it. Requests are decided in the order they arrive: a request that saves an entry and the next one that gives its lease
back work in one packet. An application that decides requests later without such a host must itself handle a lease that began or ended in between.

##### Pushed leases

Subscribers of the lease store receive a lease that begins as a new entry and one that ends as `missing`, like the changes of every store.
A takeover is two pushed frames, first `missing` and then the new entry, also when both records are equal, both fall into one
`poll` or the client is suspended, so no reader misses that the holder changed. A change leaves before the
answer to the request that caused it. An entry subscription to an entry without a lease is
accepted, unlike one to a [missing entry](#store-subscriptions) of another store: its initial state is the `missing` marker, and the next lease
arrives as a push.

A server end calls `Advance` first in each `poll`, its next deadline includes that of the leases, and its `StoreListener`
passes the removed entries of the root to them. A `poll` with nothing due allocates nothing for leases. The policy and the
listeners of the leases may call the end and its connections; a change they cause while a connection resolves entries is
pushed right after that.

##### Lease views

`GesLeaseView` is the client's side of a lease on one entry: which entry this client, somebody else or nobody works on, with the
requests that take, keep and return the lease. It is created with a connection, the lease type and a handle of the leased entry or of
its lease. It belongs to the network, since it needs a connection, its cache of the lease store and the answers to change requests.

The application subscribes to the lease store, or to the entry that the view names as `lease`, before it asks for a lease; a view subscribes to
nothing. It never takes a lease by itself, also not after one ended or the owner started again.

| State | Meaning |
| --- | --- |
| `mine` | this client's session holds the lease, taken through a view |
| `other` | somebody else holds it; a lease that this client took with a change request of its own counts as this |
| `free` | the owner shows no lease, which may hide one of an entry the client does not see |
| `unknown` | the connection is not connected, or no accepted subscription covers the lease |

`holder` is the record of the lease in the view of the store, also of one's own, and Nothing while the state is `free` or `unknown`. `lostReason` says why
this client lost a lease it held, until it holds one again. A lease it returned itself was not lost:

| Reason | When |
| --- | --- |
| `takenOver` | the lease ended and another one followed, at once or later |
| `ended` | the lease ended and none followed: its `idle` time passed, the owner released it, the entry was removed or is no longer visible |
| `session` | the session that held it is gone: the connection closed, or it [reconnected](#reconnecting) without [resuming](#resuming) |
| `refused` | the owner answered the holder's request to take or keep the lease with `#leased` or `#indexOutOfBounds` |

| Call | Sends | Is sent |
| --- | --- | --- |
| `acquire(idle)` | `Set` on the lease, with the optional shorter idle time | with a subscription that covers the lease, accepted or not yet answered |
| `takeOver(idle)` | the same with `overwrite` | likewise |
| `acted()` | `Set` with the operand `#acted` | while the state is `mine`, at most every 30 seconds, or every third of the idle time the client asked for if that is shorter |
| `release()` | `Remove` on the lease | while this client holds the lease or a request to take it is unanswered |

Each call returns whether a request was sent, which also needs a session, connected or [suspended](#reconnecting), and room in the send queue. An idle time that is not positive is
an argument error. `acted()` is meant for every action of the user; the 30 seconds also run from a request to take the lease. A client does not know the idle time
of the type, so with one of less than a minute and a half it passes the time to `acquire`. `refusal` and its detail keep why the owner refused the last request to take the lease,
`#leased` or the reason of the policy, and `#unreachable` when the session went away before the answer.

**Changes.** A view reports a change after the events that caused it are taken, when no further event waits, so a `poll` of an end
reports at most one change per view. While a request to take or return the lease is unanswered, a connected view keeps its state: the pushed entry leaves before
the answer, and the view goes from `free` to `mine` without showing its own lease as somebody else's. A `release()`
called before the answer to an `acquire()` thus ends in `free`, whatever the first answer was. A resumed session shows its lease again, or what took its
place.

The views of one entry on one connection share their state, since the session holds the lease and not the view. Ending a
view with `Detach` (Swift and TypeScript `detach`) releases nothing: the lease stays until its idle time passes, the session ends or another view releases it.
The requests of views have transaction ids from 2^62 on. Their `changeAnswered` events reach the application like others, which ignores
them, as a host does for ids it did not give; an application keeps its own ids below.

### Sending state

> **Since: 0.7.0**

A route *carries state* when it is `reliable` or `latest` and its root reaches, at any depth, a handle type whose store
its side owns with `sending state`. Binding the network computes this per route root once, through fields, union
members, List and Map elements, Map keys and references. Bulk routes never carry state.

Before a message on a route that carries state is queued, the owner collects the identities of every handle it names
whose store sends state, at any depth, Map keys included, without repeats, and resolves them per store in one batch. A handle
of a type with several views counts for the store of the view it [reads](#reading-handles) alone, and only when that line of
the [block](#owns-blocks) has `sending state`. It
then queues one entries frame per store, in identity order, with the entries the receiver lacks or holds at another
entry hash, and a `missing` or `notVisible` marker for entries the receiver holds that are no longer visible. An
entry the receiver holds at the same entry hash is not sent again. The message itself follows unchanged; a payload
that does not decode is queued as it is, and the receiver rejects it. The store frames count toward the send queue's
message and byte limits together with the message: a send whose message and store frames do not fit the send queue
reports `queueFull` and queues neither, and the owner keeps what it remembers of the entries the receiver holds. A
payload longer than its route allows reports `messageTooLarge` before any state is collected.

A store frame is a reliable message, so the receiver applies the entries before it reports the message that names
them. A `latest` message set after store frames are queued does not start until those frames are sent, on a datagram
transport acknowledged. A newer message on the route replaces a waiting one as before, so a tick never arrives before
the state it names and never waits for a superseded tick.

### Limits

Each connection has receive and send limits. The defaults are fixed values of this
document; the host may change them per connection.

> **Since: 0.6.0** — derived limits

A limit the host leaves unset whose default below names a need takes the larger of its
default and that need, at most 1073741824, so a bound network never exceeds a default
limit by its own largest message. A value the host sets applies unchanged. The needs are
the largest encodings of the roots of the bound network:

- pending received bytes: the largest message this side receives on a route that is not
  `bulk`, with the mode byte of a topic message;
- queued reliable bytes to send: the largest root of a `reliable` route this side sends,
  with the mode byte of a topic message;
- baseline limit: the largest root of a topic;
- pending received bytes and queued reliable bytes to send, with [stores](#stores): the largest [store
  frame](#store-frames);
- queued reliable bytes to send, for a route this side sends that [carries state](#sending-state): its reliable
  need above plus the largest store frame, so that a message with the state of one store frame fits an empty queue;
  state of more entries may need a larger limit the host sets;
- transfer limit: the largest root of a `bulk` route.

| Limit | Default | Exceeded |
| --- | --- | --- |
| largest packet received and sent, 1200 to 65535 bytes; 0 selects the default | 16384; 1200 on a datagram transport | `network.packetTooLarge` |
| baseline limit: full record bytes of a topic's ring, 0 to 1073741824 | 65536, or the need | older states leave the ring |
| pending received bytes: incomplete messages and undelivered events, without bulk, 1 to 1073741824 | 4194304, or the need | `network.queueFull` |
| transfer limit: data of one transfer sent and received, 0 to 1073741824 | 67108864, or the need | status `messageTooLarge`; `network.transferTooLarge` |
| frames received per second, token bucket of one second, 1 to 1000000 | 4096 | `network.rateExceeded` |
| queued reliable bytes to send, 1 to 1073741824 | 1048576, or the need | status `queueFull` |
| timeout without a received packet, 0 to 1 h, 0 for none | 10 s | `network.timeout` |
| keepalive after the last sent packet, 0 to 1 h, 0 for none | 1 s | |
| delay of an acknowledgement, 0 to 1 h | 10 ms | |
| send budget in bytes per second, 0 to 1073741824, 0 for none | 0 | sending waits |
| store bytes: encoded entries of all receiver caches, unfinished indexes and pushed frames, 1 to 1073741824 *(Since: 0.7.0)* | 67108864 | newest subscription refused; `network.queueFull` |
| subscriptions the other side holds on the stores this side owns, 0 to 1048576 *(Since: 0.7.0)* | 256 | subscription refused with `limit` |
| subscribed bytes: encoded initial states of those subscriptions, 0 to 1073741824, checked at subscribe *(Since: 0.7.0)* | 67108864 | subscription refused with `limit` |

A message is longer than its route allows when its total length exceeds the
[largest encoding](Schemas.md#largest-encoding) of the route's bound root, plus the mode
byte of a [topic message](#topic-messages): `network.messageTooLarge`. A side sends packets no larger than the smaller of its own
packet limit and the peer's announced one, and transfers no larger than the smaller transfer
limit. Deflate is used only when both sides accept it. A value outside its range is
`invalidArgument`.

At most 65536 events wait untaken; any further event other than `closed` closes the
connection with `network.queueFull`. Taken events free their place.

At most 65536 reliable messages wait to be sent or acknowledged, also before the handshake,
whatever their length; a further send or publish on a `reliable` route reports `queueFull`. A
message frees its place once the peer has acknowledged it ([retention](#retention)).

The frame bucket starts full with as many frames as the limit and refills with the limit
per second, counted in exact integer steps of one microsecond. On a datagram transport a
frame is accepted only while the bucket holds one. On a stream or message transport the
bucket limits what the receiver takes in instead: received bytes are accepted while it
holds at least one frame, and every frame of a packet they complete draws one frame, also
below zero. A packet with more frames than the limit closes the connection, and so do bytes
passed while the bucket holds less than one frame. The connection reports whether it takes
further bytes, and its next deadline includes the time at which the bucket holds a frame
again. A host leaves the received bytes unread until then, so the transport's flow control
slows the sender. The send budget is a
bucket of at most the send packet size that starts full, also when a budget replaces none,
and refills with the budget per second; a data
packet with frames is sent only while the bucket is not negative and is then subtracted
in full, an encrypted packet with its type byte and tag. `hello`, `welcome`, `close` and data packets without frames ignore the budget.
The host may change the budget at any time, for example from the measured round-trip
time; this is the congestion hook.

### Acknowledgement and keepalive

Every data packet carries a sequence number, 0 for the first and then one higher per
packet modulo 65536, and from the first received data packet on an acknowledgement: the
newest received sequence and a bit for each of the 32 sequences before it, bit 0 for the
sequence one older, set when that sequence was received. A data packet with at least one
message, cancel or tick frame, a keepalive and a [probe](#datagram-delivery) ask for acknowledgement and
set flag bit 1; a packet that only acknowledges or [confirms](#confirmation-frames) does
not, so acknowledgements never answer each other. A message, cancel or tick frame in a
packet that does not ask is `network.malformed`. An asking packet is acknowledged by the next
data packet, which a side sends at the latest after the acknowledgement delay. A side
that has sent nothing for the keepalive interval sends a data packet without frames, the
keepalive.

The keepalive also keeps intermediaries open. A reverse proxy, load balancer or NAT that
closes an idle TCP or WebSocket connection after a time of its own ends the session
unless packets pass more often: keep the keepalive interval of both sides below the
shortest idle timeout on the path, for example 1 s, the default, against a proxy's
typical 60 s. *Since: 0.7.0.*

The round-trip time is measured when an acknowledgement names a newer sequence than
before and that packet asked for acknowledgement and is one of the last 256 data packets
the side sent: the sample is the time since that packet was sent. It includes the peer's acknowledgement delay. The first sample sets the
estimate; each later one moves it by an eighth of the difference, in integer arithmetic
that truncates toward zero.

On a stream or message transport packets arrive complete and in order, so nothing is
resent, a data packet must carry exactly the next sequence, and an acknowledgement must
name a sequence the receiver has sent and not be older than the previous one. A datagram
transport follows [datagram delivery](#datagram-delivery) instead.

### Retention

> **Since: 0.7.0**

On every transport a side keeps each reliable message, store frames included, and each
transfer it sends in its send queue until the peer has acknowledged it. On a stream or
message transport that is when an acknowledgement names the packet that carried the
message's last fragment, or a later packet; for a cancelled transfer the packet that
carried its [cancel frame](#control-frames). A transfer the peer refused needs no cancel
frame and leaves once the messages queued before it have left. On a datagram transport a
message leaves once all its fragments are acknowledged ([datagram delivery](#datagram-delivery)).

Retained messages count toward the queued reliable bytes, the 65536 reliable messages and,
for transfers, the queued bulk bytes of [sending](#sending), and the connection reports their
bytes as queued send bytes on every transport. A written message is no longer sent again on
a stream or message transport and can no longer be cancelled; retention changes neither the
packets nor their order, it only holds the bytes about one round trip plus the peer's
acknowledgement delay longer than writing them.

Each side counts, per direction and as 64-bit numbers, the reliable messages, store frames
included, and the transfers, cancelled ones included, it has completely received in order.
The id of the next reliable message and of the next transfer it receives is the respective
count modulo 65536. A [cancel frame](#control-frames) on a stream or message transport is
likewise kept until the peer acknowledges the packet that carried it, so that a
[resumed](#resuming) session sends it again *(Since: 0.7.0)*.

### Datagram delivery

On a datagram transport each packet travels alone and may be lost, duplicated, delayed
or reordered. The sender keeps what is not acknowledged and resends what is lost; the
receiver ignores what it has already and restores the order of each class. Loss
detection follows QUIC ([RFC 9002](https://www.rfc-editor.org/rfc/rfc9002)) in integer
microseconds; every division truncates toward zero.

**Receiving data packets.** A data packet whose flags and sequence are valid is placed
by its distance to the newest received sequence modulo 65536: 1 to 32767 ahead makes it
the newest; up to 32 behind is received when its bit is not yet set. The first data
packet is received with any sequence. A packet with the newest sequence, a set bit or a
sequence more than 32 behind is a duplicate or too old and is ignored without reading
further; it still counts as a received packet for the timeout.

**Acknowledging.** An asking packet makes an acknowledgement due after the
acknowledgement delay, as on other transports, and at once when 16 asking packets have
arrived since the last data packet this side sent.

**Sent packets.** The sender records its last 1024 data packets: the send time, whether
the packet asked, and the fragments of messages it carried. A fragment names its message
and the range of bytes it carried. A packet that does not ask is settled when sent; an
asking packet stays outstanding until it is acknowledged or lost. Only an outstanding
packet needs its fragments again, so the recorded fragments are those from the oldest
outstanding packet among the last 1023 sent on, at most 16384. While the packet 1024
before the next one is still outstanding, the send window is full: no frame is due, and
a data packet is written only for an acknowledgement, the keepalive or a probe. Before
such a packet is written, that outstanding packet is declared lost, so its fragments are
due again. A packet ends before a message frame whose fragment would exceed 16384
recorded fragments.

**Acknowledgements received.** The newest sequence of an acknowledgement names the
newest packet sent with that sequence: with `n` packets sent, the packet
`n − 1 − ((n − 1 − sequence) mod 65536)`, counted from 0. Naming a packet before the
first, or any packet before one was sent, is `network.malformed`. The named packet and
each packet a set bit names, counting back from it, are acknowledged when they are
recorded and outstanding; acknowledging a packet acknowledges its fragments. A packet
already acknowledged or declared lost stays as it is, so every range of bytes is
outstanding in at most one packet.

The round trip is sampled as on other transports when the named packet is newer than
every packet acknowledged before and asked for acknowledgement. Besides the estimate a
side keeps the variation and the newest sample. The first sample sets the variation to
half the sample; each later one moves it by a quarter of the difference between the
absolute difference of estimate and sample and the variation, computed before the
estimate moves. Until the first sample, loss detection uses an estimate and a newest
sample of 333000 µs and a variation of 166500 µs.

**Loss detection.** The largest is the newest packet acknowledged. An outstanding packet
older than the largest is lost when it is at least 3 packets older, or when its loss
delay has passed since it was sent: nine eighths of the larger of estimate and newest
sample, at least 1000 µs. Detection runs after every acknowledgement received and when
the earliest loss delay of an outstanding packet older than the largest ends. Lost
packets are handled in packet order; their fragments are queued to be resent in that
order.

**Probe timeout.** While a packet is outstanding and no outstanding packet older than the
largest awaits its loss delay, the probe timeout counts from the last asking packet sent:
the estimate, plus the larger of four times the variation and 1000 µs, plus the local
acknowledgement delay, doubled for each expiry since an acknowledgement last
acknowledged an outstanding packet, at most 10 times. On expiry the side sends a probe:
a data packet that asks even when no frame is due.

**Reliable and bulk messages.** Each class sends its messages in order as on other
transports; a message keeps its place in the send queue and counts toward the queue limit
until every byte of it is acknowledged, and the queue head leaves then. At most 8192
messages per class are started and still queued; the next one waits. A cancelled
transfer leaves the queue at once; its lost fragments are not resent. Until the peer
confirms its cancel frame, its id stays open: a new transfer whose id would be 8192 or
more ahead of the oldest open id, queued or cancelled, is `queueFull`. In a packet each
class first resends the ranges of its lost fragments in the order they were lost, then
continues with new fragments. A range that does not fit the packet is split; its rest
waits. A message of total 0 is acknowledged when its one frame is.

The receiver accepts a frame of a class whose id is 0 to 8191 ahead of the next message
of the class to report, modulo 65536; an id up to 8192 behind is a duplicate and
ignored, and any other id is `network.malformed`. The frames of one id arrive in any
order; they must name the same channel and total, else `network.malformed`. Bytes of a
range received already keep their first value. A message counts its total toward the
pending received bytes from its first frame, before the receiver reserves memory for it,
and a cancelled transfer frees its memory at once, so the pending limits bound the memory
of incomplete messages; memory kept for reuse stays within the same limits. Complete
messages are reported in id order: a message complete before an earlier one waits for it.

**Packet order.** A data packet carries owed confirmation frames first, then lost and new
cancel frames, then reliable resends and new reliable fragments, then per latest route its resends, its current
message and a newer one, then the tick frame, then bulk resends and new bulk fragments.

### Latest messages on datagrams

A newer message of a latest route starts as soon as every fragment of the current one is
sent once; the current one is then no longer sent. A lost fragment of a latest message is
resent only while that message is still the route's current one and no newer message
waits; otherwise it is dropped.

The receiver holds at most one incomplete message per latest route. A frame of the
message in progress continues it. A frame whose id is 1 to 32767 ahead of the message in
progress, or ahead of the last reported message of the route when none is in progress,
drops the message in progress and starts a new one; before the first message every id
is ahead. A frame of the message in progress with another total is `network.malformed`.
Any other frame is ignored. A latest message counts its total toward the
pending received bytes from its first frame and is reported when complete.

### Confirmation frames

On a datagram transport the receiver of a latest topic confirms states for the sender's
base. When a state of a latest topic enters the receiver's ring, the receiver owes the
sender one confirmation frame for it; a newer state of the same route replaces a
confirmation not yet sent. A data packet carries all owed confirmations first, in route
order. They are never resent, do not ask for acknowledgement, so a data packet with only
confirmations does not ask, and ignore the send budget;
an owed confirmation makes a data packet due like a received asking packet.

| Field | Encoding |
| --- | --- |
| channel | varint `0` |
| kind | 1 byte `0` |
| topic | varint, the channel of the topic's route |
| number | 2 bytes, the state's number |

A confirmation counts toward the frame limit. One whose topic is not a latest topic the
receiving side publishes is `network.malformed`; one that names a state no longer in the
ring is ignored.

### Datagram handshake

- The client sends `hello` and repeats it while no `welcome` arrives: after 1 s, then
  after twice the previous interval each time. Without `welcome` it closes with
  `network.timeout` like any connection, so loss can fail the handshake.
- A `retry` received in the state `Hello` after the first `hello` was sent stores its
  cookie when the cookie is not empty, takes its key as [encryption](#security-levels)
  allows, and the client sends `hello` at once; the interval starts again at 1 s. Any
  other `retry` is ignored.
- A server in `AwaitAccept` ignores `hello`; a server in `Connected` answers each `hello`
  with the same `welcome` bytes it sent first. In both states it does not read the `hello`.
- The client accepts the first `welcome` it can read in the state `Hello` and ignores data
  packets before it and every `welcome` after it. Its `hello` repetitions are identical,
  so any `welcome` answers the `hello` it holds. An encrypted `welcome` answers only the
  `hello` that holds the same ephemeral key: when a late `retry` changes the cookie after
  the server accepted the earlier `hello`, the client cannot read its `welcome` and the
  handshake ends on the timeout.
- A side sends `close` once; when it is lost, the peer closes on its timeout.

### Address validation

A server answers a client it does not know without keeping state, so a forged source
address gains no connection and at most as many bytes as it sent. A gate holds a secret
key of 32 bytes and a window length, and checks each datagram of an unknown address:

| Result | Condition | Server action |
| --- | --- | --- |
| drop | the datagram is not a `hello`, is shorter than 1200 bytes, has a wrong magic, or its fields up to the cookie cannot be read within the bounds of a `hello` | ignore it |
| retry | the cookie is empty or not valid | send the gate's 27-byte `retry` |
| accept | the cookie is valid | create a server connection and pass it the datagram |

Reading the fields within the bounds means: the version varint, the 8 bytes of the
network hash, a route count from 1 to 64 with its hashes, the four limit varints and a
cookie of at most 64 bytes. The connection checks the version and the rest.

A cookie is 24 bytes: the window number as 8 bytes, signed, the current time divided by
the window length rounded toward negative infinity, followed by the first 16 bytes of
HMAC-SHA256 with the key over the four bytes `GESC` (`47 45 53 43`), the window number's 8
bytes and the address. A cookie is valid when its window number is the current or the
previous one and its HMAC bytes match, compared in constant time. The address is the
client's address as the transport gives it; the socket transports use the 4 or 16 bytes
of the IP address followed by the port as 2 bytes, most significant first. The `retry`
holds type 2, the varint `24`, a fresh cookie for the current window and the varint `0`,
no key; the gate holds no server key.

### Timeout and closing

A connection closes with `network.timeout` when no packet has arrived for the timeout,
counted from its creation, also during the handshake.

The host closes a connection with a detail text; the code is `network.closed`. Closing
drops all queued messages and queues one `close` packet; the connection reports
`closed` at once. An error found in received data closes the same way with its code and
sends it to the peer. A received `close` reports `closed` with the peer's code and
detail. When the host reports the end of the transport, the connection reports `closed`
with `network.transportClosed` unless it has closed already. After `closed` a
connection ignores received data and sends nothing beyond its `close` packet.

A server may close with `network.restarting` instead of `network.closed`, which asks the
client to [reconnect](#reconnecting) *(Since: 0.7.0)*. A client of a client end with a
reconnect policy whose established session ends with `network.transportClosed`,
`network.timeout` or a received `network.restarting` reports no `closed`: it suspends, and
the end connects again. A server with a [resume window](#resuming) whose client holds a resume
key suspends on `network.transportClosed` and `network.timeout` alike. Every other close is
final.

### Events

| Event | Data |
| --- | --- |
| `connecting` | the client's token; server only |
| `connected` | |
| `message` | route index and payload; for a topic, the full record; for a transfer, its data and id |
| `tick` | tick number; after the `message` events of the tick's changed members |
| `closed` | code, detail, whether the peer sent it and, when an error made this side close, its local cause *(cause: Since: 0.7.0)* |
| `transferProgress` | route index, transfer id, bytes and total of the transfer's message |
| `transferCancelled` | route index, transfer id, code and whether the peer cancelled it |
| `storeUpdated` | store index, the [changes](#store-subscriptions) for the cache's watches and the [cache view](#cache-updates) `added`, `changed`, `removed`, `evicted`; a receiver cache changed *(Since: 0.7.0)* |
| `changeRequested` | store index and the [change request](#change-requests); owner only *(Since: 0.7.0)* |
| `changeAnswered` | store index, transaction id, reason, detail, parked conflicts and [issues](HostRuntime.md#answer-issues) of an answer; receiver only *(Since: 0.7.0)* |
| `compensationRequested` | store index and the [compensation request](#change-requests); owner only *(Since: 0.7.0)* |
| `compensationAnswered` | store index, transaction id and reason of a compensation answer; receiver only *(Since: 0.7.0)* |
| `subscriptionRefused` | store index, target and refusal of an ended [subscription](#store-subscriptions); receiver only *(Since: 0.7.0)* |

A connection reports events in the order they arise. A `message` event's payload is valid
until the next event is taken.

## Wire format

### Values

Integers of fixed width are little-endian. A varint is unsigned LEB128 of a value that
fits 32 bits: seven bits per byte, least significant group first, the high bit set on
every byte but the last. It takes at most five bytes and is canonical: a last byte of
zero is allowed only as the single byte of the value 0. Anything else is
`network.malformed`. Text is a varint length and that many bytes.

### Packets

A packet's first byte is its type. A packet is read completely; bytes left over after
its last field are `network.malformed`, and so is an unknown type.

| Type | Packet |
| --- | --- |
| 1 | `hello` |
| 2 | `retry` |
| 3 | `welcome` |
| 4 | `close` |
| 5 | `data` |
| 6 | `sealed`, a [sealed packet](#sealed-packets) |

**`hello`** (client to server):

| Field | Encoding |
| --- | --- |
| magic | the four bytes `GESN` (`47 45 53 4e`) |
| version | varint, `1` |
| network hash | 8 bytes |
| route count | varint, 1 to 64 |
| binding hashes | 8 bytes per route, in route order |
| packet limit | varint, 1200 to 65535 |
| baseline limit | varint, 0 to 1073741824 |
| transfer limit | varint, 0 to 1073741824 |
| compressions | varint, bit 0 for Deflate; another bit set is `network.malformed` |
| cookie | varint length up to 64, then the bytes; length `0` on a stream or message transport |
| security | 1 byte: `0` plain, `1` key request, `2` sealed, `3` plain with a resume block, `4` sealed with a resume block *(3 and 4: Since: 0.7.0)*; another value is `network.malformed` |
| ephemeral key | 32 bytes, the client's ephemeral public key; only when sealed |
| token | varint length, then the bytes: up to 512 bytes when plain, `0` for a key request, 16 to 528 bytes when sealed, the [sealed token](#handshake-keys); with security `4`, 48 to 560 bytes, the token and the resume block sealed together |
| resume block | only with security `3`: 32 bytes, see [resuming](#resuming) |

On a datagram transport zero bytes follow the token up to at least 1200 bytes in all; a
shorter datagram `hello` or another byte after the token is `network.malformed`. A
connection does not check the cookie; the [gate](#address-validation) does.

A wrong magic or version is `network.protocolMismatch`, checked before anything else.
A different route count or network hash is `network.schemaMismatch`. Its detail names
the root of each route of the server whose binding hash differs or which the client
lacks, in route order and separated by `, `; it names the network when no root differs.
Both are checked before the security byte, so they close without encryption.

**`welcome`** (server to client): version varint `1`, then the server's packet limit as a
varint, 1200 to 65535, its baseline limit and its transfer limit as varints, 0 to
1073741824 each, and its compressions as in `hello`. A server with a [resume window](#resuming)
appends a resume field *(Since: 0.7.0)*: the byte `1` and a resume key of 16 bytes for a
new session, or the byte `2`, a resume key of 16 bytes and the server's received counts of
reliable messages and transfers as 8 bytes each for a resumed one. Another byte, a shorter
field, a count above 2^63-1 or the byte `2` in answer to a `hello` without a resume block is
`network.malformed`. On an encrypted session the server's ephemeral public key of 32 bytes
follows the type, then these fields sealed with the [welcome key](#handshake-keys).

**`retry`** (server to client): the cookie as varint length 0 to 64, then the bytes, and
the server's public key as varint length `0` or `32`, then the bytes. A `retry` with
neither a cookie nor a key, with a cookie on a stream or message transport, or received
by a server is `network.malformed`; so is a `retry` on a stream or message transport
beyond the [one a client accepts](#security-levels).

**`close`**: the code as text of 1 to 64 bytes from `!` to `~`, then the detail as
UTF-8 text of at most 512 bytes. A longer detail is shortened to whole scalars before it
is sent.

**`data`**:

| Field | Encoding |
| --- | --- |
| flags | 1 byte; bit 0 is set when an acknowledgement follows, bit 1 when the packet asks for acknowledgement; the other bits are zero, and a packet with message, cancel or tick frames sets bit 1 |
| sequence | 2 bytes |
| acknowledgement | 2 bytes newest received sequence, 4 bytes earlier sequences, when flagged |
| frames | until the end of the packet |

### Frames

| Field | Encoding |
| --- | --- |
| channel | varint, route index plus 1 |
| message id | 2 bytes |
| offset | varint, the position of the chunk in the message |
| total | varint, the length of the message |
| chunk length | varint |
| chunk | the bytes |

A message is sent in one frame or, when it does not fit, in fragments of consecutive
offsets. The sender fills each packet: a fragment takes the largest chunk that fits the
remaining space. Channel 0 is a [control frame](#control-frames).

Reliable messages are numbered from 0 per direction across all reliable routes and [store
frames](#store-frames), bulk
messages likewise across bulk routes, and latest messages per route; the number wraps
from 65535 to 0. A reliable or latest message takes its number when its first fragment
is sent; a bulk message, a [transfer](#transfers), when it is queued.

The receiver checks each message frame. The first three checks apply on every
transport; on a datagram transport [datagram delivery](#datagram-delivery) replaces the
others:

- a channel beyond the route and store count is `network.malformed`; a route the peer does
  not send is `network.unexpectedRoute`;
- a total beyond the route's largest encoding is `network.messageTooLarge`;
- a chunk of length 0 in a message of nonzero total, or a chunk ending beyond the total, is
  `network.malformed`;
- a frame at offset 0 starts a message; its id must be the next of its numbering, and no
  message of its class may be in progress (for latest: of its route);
- a frame at a later offset continues the message in progress of its class (for latest:
  of its route) with the same channel, id and total, at the offset where the previous
  chunk ended;
- anything else is `network.malformed`.

A message is complete and reported when its chunks reach its total.

### Control frames

A frame on channel 0 is a control frame; a kind byte follows the channel. Kind `0` is a
[confirmation frame](#confirmation-frames), valid only on a datagram transport. Kind `2`
is a [tick frame](#tick-frames). Kind `1` is a cancel frame of a [transfer](#transfers):

| Field | Encoding |
| --- | --- |
| channel | varint `0` |
| kind | 1 byte `1` |
| route | varint, the channel of the transfer's bulk route |
| transfer id | 2 bytes |
| code | text of 1 to 64 bytes from `!` to `~` |

A cancel names a route the sender of the transfer sends; the receiver of the transfer
sends one back for a transfer that failed a check. A cancel sent back for an id the sender has not
given a transfer yet, while its ids have not wrapped around, is `network.malformed`. Another kind, a route that is not a
bulk route, or a malformed field is `network.malformed`. On a datagram transport a
packet with a cancel frame asks for acknowledgement, and a cancel frame in a packet that
does not ask is `network.malformed`. Control frames count toward the frame limit.

### Tick frames

> **Since: 0.6.0**

Kind `2` is the frame of a [tick](#ticks):

| Field | Encoding |
| --- | --- |
| channel | varint `0` |
| kind | 1 byte `2` |
| tick | 2 bytes, the tick number |
| count | varint, 1 to the route count |
| per member, in route order | varint, the channel of the topic's route; 2 bytes, the number of the state it names |

A count of 0 or above the route count, a member that is not a latest topic the sending
side publishes, and a repeated or unordered member are `network.malformed`.

### Topic messages

A message of a [topic](#topics) starts with a mode byte:

| Mode | Rest of the message |
| --- | --- |
| 0 | the full record |
| 1 to 32 | a delta against the state that many states before this one in the topic's numbering |

Bit `0x80` of the mode byte marks a state of a latest topic as a [tick](#ticks) member;
the low seven bits keep the modes above.

The receiver closes with `network.malformed` when a topic message is empty, its mode
without the tick bit is above 32, the tick bit is set on a reliable topic, its base is not in the ring, or the delta does not decode against the base or
leaves bytes over.

### Store frames

> **Since: 0.7.0**

A store frame is a reliable message on the channel of its [store](#stores). Both sides send on it, and it is
numbered with the direction's reliable messages. Its largest length is the store frame limit of the network: at least
65536 bytes and room for the largest entry of every store with a header, at most 1073741824. A frame starts with a kind
byte:

| Kind | Sender | Rest of the frame |
| --- | --- | --- |
| `0` index request | receiver | the module, text of at most 256 bytes |
| `1` index answer | owner | the module; 1 byte, `1` on the final page, else `0`; varint count; per object its [identity and entry hash](Schemas.md#entry-deltas) in ascending identity order |
| `2` resolve request | receiver | varint count; per object its identity |
| `3` entries | owner | varint count; per object an [entry](Schemas.md#entry-deltas) |
| `4` forget | receiver | varint count, at least 1; per object its identity |
| `5` change request | receiver | varint transaction id, at least 1; a flags byte (bit `1` for an overwrite block, bit `2` for a key); with bit `2` the key, a kind byte (`0` Text, `1` Number) and a varint length followed by the UTF-8 bytes of a Text of 1 to 128 bytes or the 8 bytes Little Endian of an Int64; varint count, at least 1; per operation the varint store index, the verb byte (`0` `set` to `9` `removeAll` in the order of `GesChangeVerb`), an entry byte (`0` none, `1` an identity of the store's type, `2` an identity of its root, for `removeAll` only) followed by the identity, the [path](HostRuntime.md#change-paths) text (empty for the whole entry), the operand as [value JSON](MessageFormat.md) text and the [base](HostRuntime.md#change-bases) form byte (`0` none, `1` absent, `2` bytes followed by a varint count of at most 8 and the bytes, `3` hash followed by its 8 bytes Little Endian) |
| `6` change answer | owner | varint transaction id; the [reason tag](Language.md#transactions) without `#`, empty when applied; the detail tag without `#`, empty for none; varint number of [parked conflicts](HostRuntime.md#parked-conflicts), 0 unless the reason is `conflict`; varint number of [issues](HostRuntime.md#answer-issues), 0 when applied; per issue the varint operation position and its detail tag without `#`, empty for none |
| `7` compensation | receiver | varint transaction id of the request to compensate, at least 1 |
| `8` compensation answer | owner | varint transaction id; the reason tag without `#`, empty when compensated: `conflict`, `expired`, `notFound`, `notCompensable`, `ownerLimit` or `unreachable` |
| `9` subscribe | receiver | varint subscription number, above every earlier one of the direction; the target byte (`0` store, `1` root, `2` entry); for a root the identity of the root, written as a partless identity, for an entry its identity |
| `10` unsubscribe | receiver | varint subscription number |
| `11` subscription answer | owner | varint subscription number; the answer byte: `0` accepted, `1` limit, `2` missing, `3` notEnumerable |
| `12` pushed | owner | 1 byte, `1` on the final page, else `0`; varint count; per object an [entry](Schemas.md#entry-deltas) |

A page fills a frame up to the store frame limit. The receiver closes with `network.malformed` when a kind is unknown or
sent by the wrong side, an index answer names another module than the oldest unanswered index request or lists an
identity outside it or out of order, an identity, entry or count is malformed, a delta does not apply, an entry hash
differs from the rebuilt full record, or bytes are left over. The owner closes with `network.malformed` when a forget frame
has no identity or a malformed one, or bytes are left over; it reads a forget frame at once, even while earlier requests
wait for room in the send queue.
A change request on a channel other than its first operation's store, naming a store this side does not own, an unknown
verb or entry byte, a flags byte with a bit other than `1` and `2`, a key of an unknown kind, an empty Text key or one of more than 128
bytes, a Number key whose length is not 8, an unknown base form, a base on a verb that carries none or of more
than 8 bytes, a root identity on another verb or on a type without a root, a text that is no [change path](HostRuntime.md#change-paths) or a path that
does not fit the verb, an operand that is no value, a
transaction id of 0 or no operation closes the owner with `network.malformed`; so does an answer with an unknown reason,
a transaction id of 0, a detail that is no tag name or comes with an application, or issues that come with an
application, name an operation above 2³¹−1, do not name their operations in strictly ascending order or have a detail
that is no tag name at the receiver. A receiver knows the reasons of its own version: one of 0.7.0 closes at
`documentLimit` or `failedValue` (*Since: Unreleased*), so the sides are updated together. The receiver does not know the request's operations;
its host leaves out an issue
for an operation the request did not have. A compensation with
a transaction id of 0 or bytes left over closes the owner with `network.malformed`, and a compensation answer with a
transaction id of 0, a reason no compensation answers with or bytes left over closes the receiver. A change request or
compensation frame sent by the owner or an answer sent by the receiver is a kind sent by the wrong side.
A subscribe frame whose number is not above every earlier one, with an unknown target byte, a root target on a type
without a part, a malformed identity or bytes left over, and an unsubscribe frame with a number above every subscribe
frame's or bytes left over close the owner with `network.malformed`. A subscription answer with a number of 0 or above
every subscribe frame's or of a subscription the owner accepted already, an unknown answer or bytes left over, and a pushed frame without its final byte or with one
other than `0` and `1` close the receiver with `network.malformed`; the entries of a pushed frame follow the rules of
an entries frame.

### Transports

- **Stream** (TCP): each packet is preceded by its length as a canonical varint. A
  length of 0 is `network.malformed`, a length above the packet limit
  `network.packetTooLarge`.
- **Message** (WebSocket, in-process): one binary message per packet. A packet above the
  packet limit is `network.packetTooLarge`.
- **Datagram** (UDP over IPv4 or IPv6): one datagram per packet. A packet above the
  packet limit is `network.packetTooLarge`, an empty one `network.malformed`. The server
  passes the datagrams of an unknown address through
  [address validation](#address-validation) and those of a known address to its
  connection. A socket transport may drop datagrams when its receive queues are full, as
  the network could.

The client of a stream or WebSocket transport opens the connection; the WebSocket
endpoint path is chosen by the host. A text WebSocket message closes with
`network.malformed`.

## Encryption

A server with a key of its own encrypts its sessions with the [cipher suite](#cipher-suite).
The server's key is a static X25519 key pair; each session adds an ephemeral key pair
on each side. The client learns that only the holder of the server's key can read the
session; the server learns nothing about the client but its token. The data of a
session is secret and authentic and stays secret when the server's key is disclosed
later; the token stays secret only as long as the server's key does.

GesNetwork assumes that the client receives the server's public key from outside the
protocol, for example with its build or its configuration. It neither signs nor
distributes keys.

### Security levels

A session reaches one of three levels:

| Level | Meaning |
| --- | --- |
| `none` | not encrypted |
| `encrypted` | encrypted with a server key that the client received in a `retry`; protects only against attackers who read but do not change packets, for development and local networks |
| `verified` | encrypted with the server key that the client was given in advance, its pinned key |

A connection's level is `none` until it is connected. A server reports `encrypted` for
every encrypted session, because it cannot tell whether the client pinned its key.

> **Since: 0.6.0** — client and server security

The client's options hold its security; a client without one is a usage error. Its first
`hello`, its answer to a `retry` with a key and the lowest level it reaches follow it:

| Client security | First `hello` | `retry` with a key | Lowest level |
| --- | --- | --- | --- |
| pinned, with the server public key of 32 bytes | sealed with the pinned key | its key is ignored | `verified` |
| development | key request | the client takes the key and sends a sealed `hello` | `encrypted` |
| none | plain, with the token | the client takes the key and sends a sealed `hello` | `none` |

A client without a pinned key takes the key of each `retry` that carries one, so a key
from a later `retry` replaces an earlier one: until a `welcome` authenticates, any of them
may be forged. On a stream or message transport a client accepts one `retry`, only in
answer to a `hello` that is not sealed, and only with an empty cookie and a key; any other
`retry` there is `network.malformed`. On a datagram transport the
[datagram handshake](#datagram-handshake) processes a `retry` in the state `Hello` after
the client sent its first `hello` and ignores it otherwise.

> **Since: 0.7.0** — clients without GES encryption

A client implementation without GES encryption, such as the TypeScript client, supports
only the client security none and cannot send a sealed `hello`. It checks a `retry` as
above; a valid `retry` with a key closes the session with `network.insecure`, because the
server requires encryption the client cannot provide.

The server's options hold its security, a key of its own or none; a server without a
security is a usage error. A server
checks the protocol and the hashes of every `hello` first and closes a difference
without encryption. Then:

- A server with a key answers a plain `hello` and a key request with a `retry` that holds
  an empty cookie and its public key and stays in `AwaitHello`. It never accepts a plain
  `hello`.
- A server without a key closes on a key request or a sealed `hello` with
  `network.insecure`.
- A server with a key opens the token of a sealed `hello`; when the token does not
  authenticate, it closes with `network.authenticationFailed`.

A client reads `welcome` in the form its `hello` asks for, plain or sealed. A sealed
`welcome` that does not authenticate is ignored on a datagram transport and closes the
session with `network.authenticationFailed` on the others.

### Ephemeral keys

A client draws an ephemeral private key for each sealed `hello` whose bytes differ from
the previous one; repeating a `hello` sends the same bytes again. A server draws one when
it reads a sealed `hello` whose token authenticates. A private key is 32 bytes from the
system's cryptographic random generator; X25519 clamps it.

For tests and golden bytes only, a connection may instead derive its ephemeral keys from
a test seed: the `n`-th key of the connection, counted from 0, is
`SHA-256("GESK" ‖ side ‖ seed ‖ n)`, with side the byte `0` for a client and `1` for a
server and the seed and `n` as 8 bytes each. Such keys are known to everyone who knows
the seed; the API marks the option as insecure.

### Handshake keys

`Extract(salt, ikm)` and `Expand(prk, info, length)` are the two steps of HKDF with
SHA-256. Labels are ASCII bytes without a terminator. `S` is the server's public key, the
pinned one or the one the client took, `s` its private key; `ce` and `CE` are the
client's ephemeral private and public key, `se` and `SE` the server's.

1. The client computes `es = X25519(ce, S)` and the server `es = X25519(s, CE)`.
2. Both derive `hello_key = Expand(Extract(S, es), "ges hello", 32)`. The token is sealed
   with ChaCha20-Poly1305 under `hello_key` with a nonce of 12 zero bytes. Its additional
   data is the `hello` from the type byte through the token's length varint, so it covers
   the cookie; the token's length is the plaintext's length plus 16.
3. On acceptance the server computes `ee = X25519(se, CE)` and the client, on `welcome`,
   `ee = X25519(ce, SE)`. Both compute the transcript `T`, SHA-256 of the `hello` from
   its type byte through the token's last byte, without padding, followed by `SE`, and
   `prk = Extract(T, es ‖ ee)`.
4. `welcome_key = Expand(prk, "ges welcome", 32)` seals the `welcome` fields with a nonce
   of 12 zero bytes. A sealed `welcome` is the type byte `3`, `SE`, the sealed fields and
   the tag; its additional data is the type byte and `SE`.
5. The client's secret is `Expand(prk, "ges client", 32)`, the server's
   `Expand(prk, "ges server", 32)`. Each side seals with its own secret and opens with
   the peer's.

An X25519 result of 32 zero bytes closes the session with `network.authenticationFailed`.
Each key seals one plaintext only: a `hello` with other bytes has a fresh `CE`.

### Sealed packets

From `Connected` on, each side of an encrypted session sends only sealed packets, both
`data` and `close`:

| Field | Encoding |
| --- | --- |
| type | 1 byte, `6` |
| sequence | 2 bytes, the packet number modulo 65536 |
| sealed packet | the inner packet sealed, then the tag of 16 bytes |

The inner packet is a `data` packet without its sequence, type byte `5` included, or a
`close` packet. Another inner type is `network.malformed`. The additional data is the
3 bytes of type and sequence. A sealed `data` packet is 17 bytes longer than its plain
form; the packet limit applies to the sealed packet.

Each side numbers its sealed packets from 0 per direction; a `close` takes the next
number, and a `data` packet's sequence is the low 16 bits of its number. A sender does
not check the number against 2^62: even a million packets per second take more than
100000 years to reach it. A direction's key changes every 2^24 packets without a signal:

- `iv = Expand(secret, "ges iv", 12)`
- `key = Expand(secret, "ges key" ‖ epoch, 32)`, with `epoch = number >> 24` as 8 bytes
- `nonce = iv XOR (number as 8 bytes ‖ 4 zero bytes)`

The receiver reconstructs the number. On a stream or message transport it is the count
of sealed packets received before. On a datagram transport it is the number closest to
the expected number with the same low 16 bits, with the expected number one above the
largest authenticated number, 0 before the first, as RFC 9000 appendix A.3 decodes it;
a candidate at or above 2^62 is not chosen. The receiver keeps the keys of the epochs
next to that of the largest authenticated number, so a forged packet never causes a key
derivation.

A packet is authenticated before it changes any state. One that does not authenticate is
dropped on a datagram transport, without counting as received for the timeout; on the
other transports it closes the session with `network.authenticationFailed`.

Before `welcome` the server closes without encryption, refusals included, so their
detail is not protected. A client accepts a plain `close` until it has read a sealed
`welcome`; a server accepts one until it has authenticated a sealed `data` packet, because the
client closes without encryption until it reads the `welcome`. After that a plain packet
is dropped on a datagram transport, without counting as received for the timeout, and is
`network.malformed` on the others. A plain `data` packet on an encrypted session and a
sealed packet on a session that is not encrypted are never valid.

### Replayed hellos

The server cannot tell a replayed sealed `hello` from a new one; it reports `connecting`
with the token again. Whoever replays it lacks `ce` and can neither read nor send in the
resulting session. On a datagram transport a replay must come from the client's address
while its cookie is valid; on the other transports it may come from anywhere. Hosts
should therefore use single-use or short-lived tokens, tokens bound to a time, and grant
rights only at the client's first message, which proves the client holds `ce`.

### Cipher suite

The suite is X25519, ChaCha20-Poly1305 and HKDF-SHA256. Every port produces the same
bytes; a port may use a platform implementation of a primitive, such as CryptoKit,
swift-crypto, .NET or libsodium, and keeps its own implementation for platforms without
one. `conformance/fixtures/Network/crypto.json` holds the vectors both ports and every
platform implementation must reproduce; `scripts/test-network-crypto.py` checks them
against an independent oracle.

- **X25519** follows RFC 7748, section 5: the scalar is clamped, bit 255 of the
  u-coordinate is masked, the Montgomery ladder runs 255 steps with conditional swaps
  and the result is encoded canonically. A public key is the scalar multiplied with
  u = 9.
- **ChaCha20-Poly1305** follows RFC 8439, section 2.8, with a 32-byte key, a 12-byte nonce
  and the 16-byte tag after the ciphertext.
- **HKDF** follows RFC 5869 with HMAC-SHA-256 (RFC 2104, FIPS 180-4); SHA-256 also
  computes the transcript and test-seed keys.

Implementations run in constant time with respect to secrets. X25519 uses no branch and
no memory index that depends on the scalar or the result, and fixed iteration counts
for field arithmetic and inversion. Poly1305 compares the tag over all 16 bytes without
an early exit; opening releases no plaintext and changes no buffer when the tag does not
match. Checking a shared secret for zero combines all 32 bytes before branching. Test
vectors do not establish these properties; reviews of the code do.

## Codes

| Code | Condition |
| --- | --- |
| `network.protocolMismatch` | a `hello` has a wrong magic or version |
| `network.schemaMismatch` | the network hash or route count differs |
| `network.malformed` | a packet or frame breaks this format or the session order |
| `network.packetTooLarge` | a packet exceeds the packet limit |
| `network.messageTooLarge` | a message exceeds its route's largest encoding, or a bulk message the transfer limit plus 43 header bytes |
| `network.queueFull` | pending received bytes, pending bulk bytes, store bytes or untaken events exceed their limit |
| `network.rateExceeded` | more frames arrive than the frame limit allows; on a stream or message transport a packet with more frames than the limit or bytes passed while the connection takes none |
| `network.timeout` | no packet arrived within the timeout |
| `network.refused` | the server's host refused the client |
| `network.unexpectedRoute` | a frame uses a route the peer does not send |
| `network.closed` | the host closed the connection |
| `network.transportClosed` | the transport ended without a `close` packet |
| `network.restarting` | the server closed the connection and asks the client to [reconnect](#reconnecting) *(Since: 0.7.0)* |
| `network.notResumed` | a suspended client of a server ended without being [resumed](#resuming): its resume window passed, a `hello` that presented its key started a new session or was refused, or the server end held more suspended clients than it keeps *(Since: 0.7.0)* |
| `network.transferTooLarge` | a transfer's size exceeds the receiver's transfer limit; cancels the transfer |
| `network.transferCorrupt` | a transfer's header, compressed data or hash is invalid; cancels the transfer |
| `network.transferCancelled` | the host cancelled a transfer without its own code |
| `network.insecure` | a server without a key receives a key request or a sealed `hello`; a client without GES encryption receives a `retry` with a key |
| `network.storeFailed` | the owner's resolver of a [store](#stores) failed or gave an invalid answer, or an entry does not fit a store frame *(Since: 0.7.0)* |
| `network.authenticationFailed` | a sealed `hello` does not authenticate, an X25519 result is 32 zero bytes, or a sealed `welcome` or packet does not authenticate on a stream or message transport |

## Security

A session that is not encrypted neither hides nor authenticates anything: the token is
shown to whoever can read the transport and the peer's identity is not proven. Such a
session belongs on a transport that protects both, such as TLS; a browser client uses
WebSocket only over `wss`. The in-process transport and TLS need no encryption of their
own; their hosts give both sides the security none.

An [encrypted](#encryption) session hides and authenticates every packet after
`welcome` and the token. It does not hide the `hello` and `retry` fields, a plain
`welcome`, a `close` before `welcome`, or the size and timing of packets. At the level
`encrypted` an attacker who can change packets can read the session; only `verified`
proves the server. The protocol never proves the client; the token does.

A [resume key](#resuming) proves only that a `hello` comes from someone who read the
previous session's `welcome`. On a plain session anyone who reads the transport can take the
session over; on an encrypted one the key travels sealed and a resumed session needs a fresh
handshake, so it is never weaker than the session it continues. A replayed resume `hello`
moves a session to a new transport only until the first authenticated `data` packet, which a
replay cannot produce; it can still end a connected client's old transport and delay the
client until it reconnects again. Keys are compared in constant time, rotated with every
resumption and forgotten with the session.

An attacker who can drop or forge packets can always prevent a session or end it early:
on a datagram transport through lost packets, forged `retry` packets or a forged plain
`close` during the handshake. Address validation proves only that the client receives at its
address.

## API

> **Since: 0.6.0**

The core is the package `GameEventScript.Network` (C#, `netstandard2.1`) and
`GameEventScriptNetwork` (Swift, without Foundation). It depends only on Runtime.
The socket transports are the separate packages `GameEventScript.Network.Sockets`
(C#, .NET 8, `TcpListener`, `WebSocket.CreateFromStream` and `Socket` for UDP) and
`GameEventScriptNetworkSockets` (Swift, SwiftNIO). The [public API](PublicApi.md#network)
owns the member names per port.

A socket listener holds at most 64 clients that wait for the host or still run their
WebSocket upgrade. Accepting pauses while it holds them all; a validated UDP `hello`
beyond them is dropped, and the client sends it again. One IP address holds at most 8 of
these clients: the listener closes its further TCP and WebSocket sockets and drops its
further UDP `hello` packets. A client the host takes frees its place. The WebSocket clients
of a [trusted proxy](#trusted-proxies) count for their own address *(Since: 0.7.0)*.

The WebSocket listener reads a request head of at most 16384 bytes including its empty
line; a longer head is answered 400 and closed. A request on another path is answered
404, a malformed upgrade request 400 and a WebSocket version other than 13 is answered 426.
*Since: 0.7.0* — 16384 bytes, formerly 8192.

A WebSocket listener may be given an allowlist of origins, such as
`https://game.example`, compared without regard to ASCII case. With one, an upgrade
request that does not carry exactly one `Origin` header naming one of them, in visible
ASCII, is answered 403 and closed; the path and the request itself are checked first. A
browser sends the page's origin, so the allowlist keeps pages of other sites from
opening sessions with a visitor's cookies or network position; clients outside a browser
send none, so a listener for them has no allowlist, the default. An empty allowlist, or an
origin that is empty or holds other characters than visible ASCII, is an invalid
argument. *Since: 0.7.0* — origin allowlist.

A socket session hands its socket about 256 KiB of packets that are not yet written and
then stops. Further packets wait in the connection, so a peer that reads slowly fills the
connection's send queue and `send` reports `queueFull`. The close packet of a closed
connection passes that bound, so closing always reaches the socket.

A TCP or WebSocket session passes received bytes only while its connection takes them.
The rest waits in about 64 read chunks, and then the session stops reading, so the
peer's sending slows down; a session reports the end of its transport after the last
chunk. A UDP session passes every datagram; one longer than its receive buffer closes a
known client's connection with `network.packetTooLarge` and is dropped otherwise.

A TCP or WebSocket session that closes in order first writes its last packets, then ends
its sending: TCP by closing its sending half, WebSocket with a close frame, which also
answers the peer's close frame. It then reads and drops received bytes until the peer's
end, for at most 10 s, before it closes the socket, so the peer reads the last packets
instead of a reset. A TCP connect fails after 10 s, and so does a WebSocket upgrade, on
the listener as on the client and there with the TLS handshake of `wss`.

An insecure test key seed derives a connection's ephemeral keys from a known value, so
anyone who knows it reads the session; it exists only for tests and golden bytes. The
socket listeners and connects refuse options and connections that use it.

| Concept | C# | Swift |
| --- | --- | --- |
| declaration | `GesNetwork` from `GesSchemaSet.Network(name)` | `GesNetwork` from `GesSchemaSet.network(_:)` |
| bound declaration | `GesBoundNetwork` | `GesBoundNetwork` |
| connection | `GesNetworkConnection` | `GesNetworkConnection` |
| options | `GesNetworkOptions` | `GesNetworkOptions` |
| event | `GesNetworkEvent`, a `ref struct` with a borrowed payload | `GesNetworkEvent`, a struct with a borrowed payload |
| send and publish status | `GesNetworkSendStatus` | `GesNetworkSendStatus` |
| codes | `GesNetworkCodes` | `GesNetworkCodes` |
| client and server end | `GesNetworkClientEnd`, `GesNetworkServerEnd` | `GesNetworkClientEnd`, `GesNetworkServerEnd` |
| end event | `GesNetworkEndEvent`, a `ref struct` with a borrowed payload | `GesNetworkEndEvent`, a struct with a borrowed payload |
| in-process pair | `GesNetworkPair` | `GesNetworkPair` |
| simulated network | `GesNetworkSimulator` | `GesNetworkSimulator` |
| address validation | `GesNetworkCookies` | `GesNetworkCookies` |
| [client address](#client-addresses) | `GesNetworkAddress` | `GesNetworkAddress` |
| server key | `GesNetworkKey` | `GesNetworkKey` |
| security level | `GesNetworkSecurity` | `GesNetworkSecurity` |
| reconnect policy | `GesNetworkReconnect` | `GesNetworkReconnect` |
| store of a bound network | `GesNetworkStore` | `GesNetworkStore` |

The options hold the [encryption](#security-levels) settings: the client's security,
the server's security and the insecure test seed for [ephemeral keys](#ephemeral-keys).
The default options set no security; a connection or listener needs the security of its
side, and the other side's is ignored. A connection reports the level it reached.

> **Since: 0.6.0** — presets

Presets create options with a transport and the security of one side; the other values
keep their defaults:

| Preset | Transport | Security | Other values |
| --- | --- | --- | --- |
| in process | message | none on both sides | packets of 65535 bytes, no acknowledgement delay, no timeout, no keepalive |
| message, for example WebSocket | message | the given client or server security | |
| stream, for example TCP | stream | the given client or server security | |
| datagram, for example UDP | datagram | the given client or server security | |
 A server key
is generated from the system's random generator or created from a private key of 32
bytes; it exposes its public key.

A host drives a connection like this:

1. Create a client connection with the bound network, the token and the current time, or
   a server connection with the bound network and the current time.
2. Pass every received packet or stream chunk with the current time; on a stream or message
   transport leave them unread while the connection takes no further bytes.
3. Take events until none is left; accept or refuse a `connecting` client.
4. Send and publish, directly or through the [typed functions](Schemas.md#network-constants)
   of generated code, and on the server subscribe and unsubscribe topics. Register the resolver of each
   [store](#stores) this side owns; fetch indexes and request entries of the stores it receives, and register their
   resolvers with the host.
5. Take packets to transmit into a buffer until none is left. The buffer holds at least
   1200 bytes; a smaller one is a usage error.
6. Call `advance` with the current time no later than the connection's next deadline,
   then take packets again.

### Ends

> **Since: 0.6.0**

An end owns connections and their transports and drives them from one call, so a host
does not write the drive loop of [API](#api) itself. A client end holds one connection; a
server end holds an acceptor and every accepted connection. Ends are synchronous and
threadless in the core; the socket packages add connectors, acceptors and a
[wait](#waiting).

**Creating.** A client end takes the bound network, a connector, the options and a token;
a server end takes the bound network and an acceptor. Both take a
[clock](HostRuntime.md). A connector opens a client transport: in-process as one side of a
[pair](#pairs) or, in the socket packages, TCP, WebSocket or UDP with host and port. An
acceptor hands over the transports of new clients. Creating starts no I/O; the first
`poll` connects or accepts.

**Polling.** `poll` reads the current time from the end's clock and then, in this order,
accepts waiting clients, passes every received packet to its connection, takes events
until none is left and hands each to the caller's handler, and transmits every due
packet. A handler may send, publish, open and close ticks and close connections; the
packets this produces leave in the same `poll`. A handler that polls its own end again is
a usage error. When the handler closes the connection whose event it handles, or refuses
the client, the end skips that connection's remaining events of the `poll` up to its
disconnect event. `poll` never blocks and never calls the handler outside its own call.
The next deadline of an end is the earliest time at which a `poll` has work without new
input: the current time before the first `poll` and after a send, publish, tick close or
close outside a `poll`, else the earliest deadline of its connections.

**Sending before the handshake.** A client end keeps sends, publishes and ticks made
before `connected` and passes them to the connection when it connects: reliable and bulk
messages in order, the newest state of each latest route and the newest closed tick. The
kept reliable bytes obey the connection's send queue limit, and the kept transfers its
limits for queued transfers against this side's transfer limit, each counted uncompressed
with its header; a send that does not fit reports `queueFull`. A kept transfer beyond the
transfer limit the server announces keeps its place in the transfer ids and is cancelled
at once with `network.transferTooLarge`. Closing drops what is kept.

**Server.** The server end accepts a `connecting` client after its event unless the
handler accepted or refused it, also when the handler throws. Each client gets a stable end-local id, which events carry and
per-client calls take; an unknown id is a usage error. By default the server end
subscribes every connected client to every topic it publishes; the host can turn that
off when it creates the end and subscribes and unsubscribes topics per client at any
time. `publish` and ticks reach every connected, subscribed client; `send` without a
client reaches every connected client. Both report `messageTooLarge` when the payload
exceeds the limits of some client, and then no client receives it, else `queueFull` when the queue of some client is full, and then the others received it.

The server end keeps the last published state of each topic, also while no client is
connected or subscribed: one copy of the full record per topic, which the next publish
replaces. A newly arriving client receives the current state of either class:

- **latest:** a tick that includes a topic gives a client that has not received that state
  the state itself, so a client that joined later holds the complete world after its first
  tick. A client that connects while a tick is open joins it. Subscribing sends nothing.
- **reliable** *(Since: 0.7.0)*: whenever the subscription of a connected client to a
  reliable topic starts, the end publishes the kept state to that client at once, as the
  topic's next reliable state on its connection. A subscription starts when the end
  subscribes the client as it connects, or later by `Subscribe` (Swift `subscribe`) of a
  client that was not subscribed; a client subscribed before it connects receives the state
  when it connects. It is queued at that moment: after every reliable message queued to the
  client before, before every later one. At connection that is before every message the host
  sends to the client after `clientConnected`, after the initial states of the
  [static subscriptions](#static-subscriptions). A state that does not fit the client's send
  queue closes its connection with `network.queueFull`, so the client never misses it
  silently. `Unpublish(route)` (Swift `unpublish(route:)`) forgets the kept state of a
  reliable topic, for a topic whose state no longer holds: a subscription that starts later
  receives nothing until the next publish. It sends nothing, and a client that holds the
  state keeps it. A route that is no reliable topic the server publishes is an argument
  error.

Since a topic is a [state](#topics), receiving the last one again is never wrong; a host
that needs every client to see an event once sends it as a message. A closed client leaves the end after
its `clientDisconnected` event. The server end's `StoreListener` (Swift `storeListener`) pushes each commit of a store
the server owns to every client's connection in one [push round](#push-work), each client receiving what its
[subscriptions](#store-subscriptions) cover *(Since: 0.7.0)*. `AddLeases` (Swift `addLeases(_:)`) enforces the
[leases](#leases) of a lease type on every client *(Since: 0.7.0)*.

**Events.** An end reports the events of its connections, named by side, and adds
`received`:

| End event | Data |
| --- | --- |
| `connecting` | server: client id, [address](#client-addresses), token and the [previous client](#resuming) whose resume key the `hello` presented, or none |
| `connected` | client: the reached security level |
| `reconnecting` | client: attempt, delay, and code, detail and whether the peer closed of the drop *(Since: 0.7.0)* |
| `reconnected` | client: the reached security level and whether the session resumed *(Since: 0.7.0)* |
| `clientConnected` | server: client id, [address](#client-addresses) and the reached security level |
| `clientSuspended` | server: client id, and code, detail and whether the peer closed of the drop of a client with a [resume window](#resuming) *(Since: 0.7.0)* |
| `clientResumed` | server: client id, [address](#client-addresses) of the resumed client and the reached security level *(Since: 0.7.0)* |
| `disconnected` | client: code, detail, whether the peer closed and the local cause |
| `clientDisconnected` | server: client id, code, detail, whether the peer closed and the local cause |
| `message` | client id on the server; route index and payload, borrowed until the handler returns |
| `tick` | client id on the server; tick number |
| `transferProgress`, `transferCancelled` | client id on the server; as the connection's events |
| `storeUpdated`, `changeRequested`, `changeAnswered`, `compensationRequested`, `compensationAnswered`, `subscriptionRefused` | client id on the server; as the connection's events *(Since: 0.7.0)* |
| `received` | the last event of every `poll` that reported at least one `message` or `tick` |

After `received` every state of the latest complete tick and every message of the `poll`
has been reported, so a host commits its view there.

<a id="decoded-messages"></a>

**Decoded messages** *(Since: 0.7.0)*. The untyped server end has a second poll, `PollValues` (Swift
`pollValues`), for a host that serves a network it does not know at compile time. It does all `poll` does and reports the
same events in the same order, each with a value. For a `message` event the value is the payload decoded with the route's
root, as `GesSchemaValues.Decode` (Swift `decode`) gives it: a Message for a message set, for a set with
[parameters](Schemas.md#set-parameters) its envelope, and a Record for a schema. For every other event it is
Nothing. The payload stays borrowed until the handler returns, while the value belongs to the host and may be kept.

A payload that does not decode never reaches the handler: the end closes that client with `network.closed` and the detail
`undecodable <root>`, the declared name of the route's root, with its `:` for a schema, as a typed end does, and skips its
remaining events up to `clientDisconnected`. The other clients of the `poll` are not affected. Whether a payload decodes
follows the [value path](Schemas.md#value-path), which also rejects what it cannot hold as a value. An error of the
handler leaves the call as from `poll`. A host may use `poll`, the decoding poll and a typed end over the same end in
turn; each event goes to the one that took it. Decoding allocates the values of each message, so `poll` and the typed ends
remain the polls without allocation.

**Resuming.** A server end resumes clients of a server with a [resume window](#resuming)
through `Resume` (Swift `resume(client:previous:)`) during their `connecting` event; it
reports `clientSuspended` once per drop and `clientResumed` once the client's first packet
commits the resumption *(Since: 0.7.0)*.

**Closing.** `close` closes the client's connection, one client's or every client's with
a detail; the `close` packets leave with the next `poll`. A host that will not poll again, such
as a page that is left, polls once after `close`; otherwise the peer only sees the transport end,
and a server with a [resume window](#resuming) keeps the session until it passes. Closing every client with
`reconnect` uses `network.restarting`, so that client ends with a reconnect policy connect
again, for example to a restarted server *(Since: 0.7.0)*. Releasing an end releases its
transports once the packets already handed to them have left; a released end cannot be
polled.

**Isolation.** An end belongs to one caller at a time, like a Host, and is not
thread-affine. Swift ends are not `Sendable`; `poll` takes a non-escaping closure, which
inherits the caller's isolation, so an end lives inside a `@MainActor` type or any actor
and its handler reads that actor's state directly. The connections of a server end belong to it: they share the
states they publish and what they encode, so nobody may drive two connections of one end in parallel, not even through
their own API. Connections of different ends share nothing. C#
`Poll<THandler>(ref THandler handler)` calls a struct handler without allocating; a class
handler works through the same interface.

### Reconnecting

> **Since: 0.7.0**

A client end created with a reconnect policy connects again when its established session
loses the transport (`network.transportClosed`), times out (`network.timeout`) or the
server closes it with `network.restarting`. Every other close, a refusal and a session
that never reached `connected` stay final. Without a policy every drop is final.

**Policy.** The policy holds whole microseconds and percentages:

| Field | Range | Default |
| --- | --- | --- |
| first delay | 0 to one hour | 500 ms |
| factor | 100 to 1000 % | 200 % |
| largest delay | first delay to one hour | 30 s |
| attempts | 0 for no limit, else at most 2^31-1 | 0 |
| jitter | 0 to 20 % | 20 % |
| resume | whether an attempt asks the server to [resume](#resuming) the session | true |

A value outside its range is an argument error. The delay of attempt 1 is the first
delay; each further attempt's is the previous one times the factor divided by 100,
truncated toward zero, at most the largest delay. To the delay `d` the end adds a whole
number from 0 to `d × jitter / 100`, truncated: drawn from the system's random generator,
or, with the options' insecure test key seed `s` and the end's draws counted from 0 as
`n`, the first 8 bytes of SHA-256 of `"GESR"`, `s` and `n`, each 8 bytes Little Endian,
read Little Endian modulo the span plus 1, so tests see fixed delays. The policy
500 ms, 200 %, 30 s, 20 % with seed 7 gives the delays 565681, 1070138, 2133463 and
4030772 µs for attempts 1 to 4.

**Drop.** At a drop the connection suspends: its state is `suspended`, it has no
transport, sends nothing and has no deadline. At its next `poll` the end releases the
transport, reports `reconnecting` with the attempt, its delay and the code, detail and
origin of the drop, and schedules the attempt; its next deadline is the attempt's time.
After the last attempt of a limited policy the next drop closes the connection with the
code, detail and origin of that drop, without a packet, and the end reports
`disconnected`. `close` stops reconnecting at once and reports `disconnected` with
`network.closed`; a connection without a transport sends no `close` packet.

**Attempt.** When the attempt is due, the end opens a new transport through its
connector, and the connection greets the server again with a new `hello`, a fresh
handshake and fresh keys, carrying the token set last; `SetToken` (Swift `setToken`)
on the end sets it, for example from the `reconnecting` event, at most 512 bytes. A server
sees a new client. A drop before `welcome` counts the next attempt; a refusal or another
error closes the connection for good.

**Sending while reconnecting.** Sends, publishes, ticks, transfers, store requests,
change requests and subscriptions of every class queue on the suspended connection within
its usual limits, as on a connected one. A [resumed](#resuming) session delivers them; a new
session drops them, so only what is sent after `reconnected` reaches the server.

**New session.** A `welcome` without a resumed resume field starts a new session. The connection
drops what the previous session queued, sent or partly received, restarts the numbering of
every message, transfer, topic state and tick, so the next state of each topic travels as
a full record, and forgets the server's subscriptions to this side's stores; it keeps the
token and its party values. Events already reported stay. The end then reports
`reconnected` with the reached security, then:

1. `changeAnswered` with the reason `unreachable` for every change request still waiting
   for its answer, in sending order;
2. a `storeUpdated` event per receiver store whose cache held entries: the cache is
   empty, and its `removed` list names every entry with the reason `reset`, in handle
   order; the cache watchers hear no change;
3. the [static subscriptions](#static-subscriptions), sent again;
4. every other store subscription, sent again under its number in ascending order and
   accepted again by the owner's answer.

`reconnected` takes the place of the client's `connected`: sends kept before the first
handshake are not involved. A [resumed](#resuming) session reports `reconnected` with resumed
set and none of the four steps above.

### Resuming

> **Since: 0.7.0**

A server with a resume window, an option of 0 to one hour in microseconds, 0 by default for
none, keeps the session of a client whose transport ended, so that a reconnecting client end
continues it: every reliable message and transfer of either side arrives exactly once, and
the client keeps its caches, subscriptions and open change requests. A client ignores the
option.

**Resume key.** The `welcome` of a server with a window carries a resume key of 16 bytes from
the system's cryptographic random generator, sealed with the other `welcome` fields on an
encrypted session. For tests and golden bytes only, a connection with the insecure test key
seed `s` instead takes the first 16 bytes of SHA-256 of `"GESS"`, `s` and `n`, each 8 bytes
Little Endian, where `n` counts the keys a server end's connections drew, from 0; a
connection outside a server end counts its own. A server connection with a window and a key
suspends instead of closing on `network.transportClosed` and `network.timeout`: it keeps
everything it queued, sent and received, its subscriptions and its party values, and sends
nothing.

**Resume hello.** An attempt of a client end whose policy resumes and whose last `welcome`
carried a key sends a `hello` with a resume block: the key, then the client's
[received counts](#retention) of reliable messages and transfers, 8 bytes each. A plain
`hello` uses security `3` and appends the block after the token; a sealed one uses security
`4` and seals the block after the token. A key request carries no block. A resume `hello` that
would exceed 1200 bytes is sent without the block.

**Server.** The server reads the block and reports `connecting` for a new client with its
token, as for every `hello`, and names the previous client: the suspended or connected client
of the server end whose valid key the block holds, with a window, at a security no higher
than the new session's (a session that reached `encrypted` resumes only over an encrypted
one). Each candidate's key is compared in constant time. The host checks the token as for any
client and then resumes with `Resume(client, previous)` (Swift `resume(client:previous:)`),
accepts the client for a new session, or refuses it. The previous client must be the one the
event names, and only during that event; another call is a usage error. A `hello` that
presented a key and was not resumed ends the previous client with `network.notResumed`: a
suspended one without a packet, a connected one with a `close` packet.

On `Resume` the connecting client leaves the end without an event and its transport carries
the previous client's session. A still connected previous client loses its old transport
first, without a `close` packet. When the presented counts lie outside what the session holds
(below what the client acknowledged or above what the server sent), the connecting client
closes with `network.malformed` and the previous one with `network.notResumed`. Otherwise the
server sends a `welcome` with the resume field `2`, a new resume key and its own received
counts, then what the client lacks.

**Commit.** The client's first `data` packet over the new transport, authenticated on an
encrypted session, makes the resumption final: the new key replaces the old one, and the end
reports `clientResumed` for the previous client. Until then both keys stay valid and a
transport that ends returns the session to suspended, so a replayed `hello`, which never
authenticates a packet, takes nothing over for good. A client sends its first `data` packet
at once after a resuming `welcome`.

**Replay.** Both sides continue from the peer's received counts. Every reliable message and
transfer the peer received leaves the send queue; the rest is sent again from its start, byte
for byte with its original ids, and every cancel frame not yet acknowledged is sent again.
Partly received messages are dropped and the peer sends them again. The numbering of latest
messages, the rings of latest topics and the tick numbering restart, a tick in transmission
is dropped and a closed tick that waits starts; each latest route sends its newest state
again in full, a topic only to a subscribed client. A reliable topic's ring holds again the
states the peer received. A new transfer of a bulk route restarts at offset 0. The client
keeps its caches and reports no `reset` removals; nothing it queued while suspended is
dropped.

**Window.** A suspended client ends with `network.notResumed` and `clientDisconnected` when
the window passes, counted from its `clientSuspended` event; an uncommitted resumption does
not restart it. The server end keeps at most a bound of suspended clients, 256 by default and
0 or more when the host creates the end; beyond it the client suspended longest ends with
`network.notResumed`. While suspended, the client stays in the end: sends, publishes, pushes
of its subscriptions and change answers queue within the usual limits, and the end's next
deadline includes the window's end. What exceeds them acts as on a connected client: a send
reports `queueFull`, and a push or answer beyond the [message limit](#limits) ends the client with
`network.queueFull`, so that its next `hello` names no previous client and starts a new session.

**Client.** A client end reports `reconnected` with resumed set after a resuming `welcome`. A
`welcome` with the field `1` or none starts a [new session](#reconnecting). A client whose
policy does not resume sends no block and always starts a new session. A client without GES
encryption, such as the TypeScript client, presents the key only in the plain block of security `3`.
A resumption needs the same client end, which holds the key, the counts and what it retained: a client
whose end is gone, such as a reloaded browser page or a restarted process, connects as a new session,
and its previous client ends when the window passes or the host closes it. A restarted server holds no
suspended clients.

### Client addresses

> **Since: 0.7.0**

A server end knows the address of each client's transport, so a host can limit, ban or record
it. The transport's link supplies the address as an optional value, and the end reads it once,
when it takes the link from the acceptor:

| Transport | Address |
| --- | --- |
| TCP | the peer of the socket |
| UDP | the validated address the datagrams come from |
| WebSocket | the peer of the socket, or behind a [trusted proxy](#trusted-proxies) the address that proxy forwards |
| in-process | none |
| an own link | what it supplies, by default none |

The events `connecting`, `clientConnected` and `clientResumed` carry the address. The end also
gives it by client id, from the client's `connecting` event until the handler of its
`clientDisconnected` event returns; an unknown id is a usage error. A [resumed](#resuming)
client has the address of its new transport, which may differ; while it is suspended it has
its last one. The address identifies no player: many clients can share one, and one client
can change it.

An address is an IPv4 or IPv6 address with a port from 0 to 65535, where 0 means unknown.
An IPv4 address mapped into IPv6 (`::ffff:203.0.113.7`) is the IPv4 address, so a client has
one address however the server listens. Addresses compare by value, the port included.
Without its port an address is the key of a limit per address, and its *prefix*, the first
bits with the others 0 and no port, the key of a limit per network.

**Text.** An address prints as `203.0.113.7` or `2001:db8::1`, the latter in the form of RFC
5952, and with a known port as `203.0.113.7:4711` or `[2001:db8::1]:4711`. Reading also
accepts every other IPv6 spelling of RFC 4291, brackets without a port and port 0. White
space, zone ids, host names, and leading zeros in an IPv4 address or a port are errors.

**Refusing early.** An acceptor is an interface a host may wrap: the wrapper takes a link from the
socket listener, reads its address, and closes a link it does not want before the end sees it.
GES then has read no `hello` and derived no key; spent are the TCP connection, the WebSocket
upgrade or the UDP address validation. A TCP or WebSocket client sees its transport end; a UDP
client hears nothing and times out. Refusing a `connecting` client instead gives it a code and
shows the host its token, after the handshake's cryptography.

**Personal data.** An address can identify a person. GES only hands it to the host: it writes it
into no log, trace, error text, recording or packet and forgets it with the client. The cookie of
the [address validation](#address-validation) holds only a keyed hash of it. What a host stores
of it is the host's matter.

### Trusted proxies

> **Since: 0.7.0**

Behind a proxy or load balancer the peer of every socket is the proxy. A WebSocket listener
therefore takes an optional list of trusted proxies: addresses (`10.0.0.5`, `2001:db8::5`)
and networks (`10.0.0.0/8`) without ports. An entry of another form, or a network with bits
beyond its length, is an invalid argument. Without the list, the default, the listener reads
no header. With it, the address of an upgrading client is found like this:

1. Start with the peer of the socket.
2. While the current address is in the list, take the next entry of `X-Forwarded-For` from
   the right; several header lines count as one list in their order.
3. Stop at the first address that is not in the list: it is the client's. Stop also at an entry
   that is no address, and when none is left; then the last address reached counts.

Each proxy appends the address it was called from, so the reading meets the entries of the
trusted proxies first and never reaches what a client wrote itself; the header of a peer that is
not in the list changes nothing. An entry is an address as above, with a port or not; a
forwarded address without one has port 0. Other headers, such as `Forwarded` or `X-Real-IP`, and the
PROXY protocol are not read.

**Every address in the list can claim any client address.** The list must hold only the proxies
themselves, never a network that clients share with them.

All clients of a proxy share its address, so a socket from a trusted proxy counts only against the
listener's 64 clients until its request is read, and then for the 8 of its client's address. An
upgrade beyond them is answered 429 and closed. When the proxy forwards no address, its clients
count for the proxy's.

### Waiting

> **Since: 0.6.0**

The socket packages wait on an end until one of its sockets has input or its next
deadline passes, whichever comes first, without polling: C# `WaitAsync` and a blocking
`Wait`, Swift `wait() async`. The core has no wait. Without an argument a server end can wait
only when its acceptor is the socket listener itself.

*(Since: 0.7.0)* With a [wrapped acceptor](#client-addresses) the host passes the listener: C#
`WaitAsync(listener)` and `Wait(listener)`, Swift `wait(on: listener) async`. It must be the one the
end's acceptor takes its connections from. The socket package does not check this: with another
listener the wait ends only at the end's deadline or for that listener's work. A connection the
acceptor refuses ends a wait too.

### Pairs

> **Since: 0.6.0**

A pair is a client end and a server end connected in one process without sockets, by the
message transport with the in-process options unless the host gives others. Its two
modes:

- **realtime** uses the system clock; packets reach the other end at its next `poll`, and
  the ends connect while they poll.
- **synchronous** uses one virtual clock starting at 0 that only the pair moves. Creating
  the pair runs the handshake; the server accepts the client without a `connecting`
  event, and both ends report their connected events on their first `poll`. Every send,
  publish, tick close, close and `poll` on either end runs both connections until no
  packet moves, so what one end sends is reported by the other end's next `poll`.
  Acknowledgements are not delayed: the pair runs with an acknowledgement delay of 0. Timers — keepalive, timeout and resending — fire only
  when the host advances the pair's clock; the handshake, sending and delivery never need
  it. Advancing a realtime pair, or a pair while one of its ends is polled, is a usage
  error.

A client end of a pair may have a [reconnect policy](#reconnecting) *(Since: 0.7.0)*:
each attempt connects to a new server connection, which the server end accepts with its next
`poll`. `DropTransport` (Swift `dropTransport`) ends the transport between the ends at once,
as a network failure does: the packets on their way are lost and both connections see the
end of the transport. It is a usage error while an end is polled.

In both modes a packet waits in the pair while the receiving connection takes no further
bytes, in a synchronous pair until the host advances the clock far enough to refill the
[frame bucket](#limits). While 64 packets wait for it, the sending connection keeps its
further packets, as with a socket whose peer stops reading; only the close packet of a
closed connection still leaves.

### Simulated network

The simulated network connects a client and a server connection in one process with
seeded latency, deterministic in every port. It draws from the
[random generator](Semantics/Determinism.md) created from its seed. Each packet is
delayed by the base latency plus a draw from 0 to the jitter inclusive, but never
arrives before a packet sent earlier in the same direction, so order is preserved. Equal
seeds, options and inputs give equal packets, events and times. A packet for a stream or
message connection that takes no further bytes arrives at the time its frame bucket holds
a frame again, whatever other deadlines the connection has, and the packets behind it
wait too. While 64 packets are
under way to such a connection, the sender keeps its further packets as in a
[pair](#pairs); a deadline it has reached that needs a packet, such as a keepalive, waits
with them until the connection takes bytes again.

Between datagram connections the simulated network may also lose, duplicate and reorder
packets, with a loss and a duplicate rate in per mille, 0 to 1000, and reordering on or
off. For each packet it draws the delay; with a loss rate above 0 a number from 0 to 999
that loses the packet when below the rate; then, for a packet not lost and a duplicate
rate above 0, a number from 0 to 999 that adds a copy when below the rate, and the copy's
delay. With reordering a packet or copy arrives after its own delay, not held behind
packets sent earlier; packets due at the same time arrive in the order sent, a packet
before its copy. Loss, duplicates and reordering require both connections to use the
datagram transport.

Dropping the transport *(Since: 0.7.0)* loses every packet under way, reports the end
of the transport to both connections and moves no further packet; a reconnecting client
end connects to a new server connection over a new transport and a new simulated network.
