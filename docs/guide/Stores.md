<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Keep and change state with stores

> **Since: 0.7.0**

Script values never change. State that must outlive a handler lives in a *store*: the entries of one handle type,
each entry one Record under a key. A Program can declare its own stores, and the host keeps them. Scripts read
entries like any handle and change them only in `transaction` blocks, which apply all of their changes or none.

This guide builds one small squad example step by step and then shows how a host loads, prints and shares stores.
Exact rules are in [internal stores](../../specs/Language.md#internal-stores),
[transactions](../../specs/Language.md#transactions), [deferred sends](../../specs/Language.md#deferred-sends),
[ownership](../../specs/Language.md#ownership) and the host's [storage](../../specs/HostRuntime.md#storage).

## Declare a store

A `handle` declaration in a source declares an *internal store*. It names a record type of the Program and the key of
each entry:

```ges
module squad

record :Unit as {
  name: :Text default 'Recruit',
  hp: :Number clamped between 0 and 100 default 50,
  tags: :List(:Text) max 2 default []
}
handle @Unit of :Unit with id :Number integer between 1 and 99

record :Gear as { ammo: :Number default 30 }
handle @Gear of :Gear keyed by @Unit with part :Number integer between 1 and 4
```

`with id` gives `@Unit` an integer key from 1 to 99; a key may also be a Text, such as `with id :Text max 32`.
`@Gear` is *keyed by* `@Unit`: each gear entry belongs to one unit, and `with part` lets one unit hold up to four of
them. Every stored field needs a bounded size, so a List field needs `max`, and every field needs a label.

`@Unit(1)` makes the handle of one entry, and `@Gear(unit, 1)` the handle of one part of a root. A key outside the
declared range gives `nothing`.

## Read entries

An entry reads like any [handle](Handles.md): `unit.hp` reads a field, and a missing entry reads as `nothing`.
`unit.@missing` is `true` while the entry does not exist. Once an entry exists, a field that no transaction wrote reads
its record default.

The whole store reads with selectors: `@Unit[:count]`, `@Unit[:keys]`, `@Unit[:values]` and `@Unit[:entries]` list the
entries in key order, and `@Gear(unit)[:count]` counts the parts of one root. `@Unit[:argmax u => u.hp]` returns the
handle of the entry with the highest `hp`. `@Unit[:bytes]` reads the store's size in
[logical bytes](../../specs/HostRuntime.md#logical-bytes), and `@Unit[:entryBytes]` the size of one full entry. See
[store reads](../../specs/Language.md#stores).

## Change entries in a transaction

A `transaction` block stages changes with verbs and applies them when the block ends:

```ges
on Main(args) {
  let ada be @Unit(1)
  emit ConsoleOut('missing: ', ada.@missing, ', name: ', ada.name)
  let t be transaction {
    set ada.name to 'Ada'
    append 'pilot' to ada.tags
    add 200 to @Unit(2).hp
    subtract 5 from @Gear(ada, 1).ammo
  }
  emit ConsoleOut('transaction ', t.@id, ': ', t.status)
  emit ConsoleOut('Ada: ', ada.name, ' hp ', ada.hp, ', unit 2: hp ', @Unit(2).hp, ', ammo: ', @Gear(ada, 1).ammo)
  emit ConsoleOut('units: ', @Unit[:count], ', bytes: ', @Unit[:bytes], ', strongest: ', @Unit[:argmax u => u.hp])
  let full be transaction {
    append 'medic' to ada.tags
    append 'scout' to ada.tags
  }
  emit ConsoleOut('second: ', full.status, ' ', full.reason, ', tags: ', ada.tags)
  emit Patrol()
}
```

The verbs are `set … to`, `add … to`, `subtract … from`, `scale … by`, `raise … to at least`, `lower … to at most`,
`append … to`, `remove first from` and `remove`. Writing a missing entry creates it from the record defaults first.
When the block ends, each changed entry passes through its record's constructor, so `add 200` to a field
`clamped between 0 and 100` stores 100.

- **Staged reads.** Inside the block, reads still see the stores as they were before it. A change is visible only after
  the commit.
- **All or nothing.** A verb that cannot apply rejects the whole block, and no store changes. The second block above
  appends beyond `max 2`, so neither tag is added. A rejection is not a fault: the handler goes on.
- **Places inside a field.** A path may go on into the record a field holds and through a List of records by index, as in
  `set @Unit(1).weapon.power to 3` or `set flow.steps[2].name to 'Refuel'`
  ([places inside a field](../../specs/Language.md#places-inside-a-field)). The clamps and computed fields of that record
  apply when the block ends, like those of the entry. When that record clamps, computes or bounds a field, its constructor
  then runs as well, so for such a record setting it whole can be faster than changing a place in it.
- **No sends inside.** A block cannot `emit`, `publish`, `cancel` or contain another block.

`let t be transaction { … }` binds the block's entry in the host's
[transaction log](../../specs/HostRuntime.md#transaction-log), a handle of the built-in type `@Transaction`.
`t.status` is `#applied` or `#rejected`, `t.reason` holds the reason of a rejection, such as `#indexOutOfBounds`,
`#typeMismatch`, `#fieldRule` or `#storageLimit`, and `t.@id` is the transaction's number. The log keeps the latest
transactions, 64 by default. The table of reasons is in [transactions](../../specs/Language.md#transactions).

> **Since: Unreleased** — failures

A [failure](Language.md) never replaces a stored value unnoticed: a block that would write one is rejected with `#failedValue`, and
`failure of t.failure` holds its reason. Write `default nothing` behind the value where `nothing` is fine there. Where the reason itself
belongs into the state, its schema says so with a [`:Failure` alternative](../../specs/Schemas.md#failures):

```gess
schema :Obstacle as { cell: :Number integer }

schema :UnitState as {
  route: :List(:Number integer) max 64 | :Nothing | :Failure(#noPath, #blocked) with :Obstacle
}

handle @Unit of :UnitState with id :Number integer between 0 and 65535 versioned by revision
```

`set @Unit(3).route to route(...)` then stores the route or why there is none, and `failure of @Unit(3).route` reads it. Another reason
is a change of the entry, although `=` ignores it. A failure with another tag still rejects the block. A cast or a
calculation that fails counts too, and so does a failure in a typed field of the record you write, such as `text: :Text`: `set unit.hp to input as :Number` with the text `"abc"` rejects the block with the reason
`#invalidText` instead of resetting `hp`, and `scale` of an infinite value by 0 rejects it with `#invalidMath`.

The host may set a *storage limit* in logical bytes. A commit that would grow the stores beyond it is rejected with
`#storageLimit`; a commit that frees bytes always passes. The *store document limits* are something else: they bound the
documents a host [loads and prints](#load-print-and-inspect-stores).

## React to changes

A *deferred send* waits for a store event instead of a time. It is delivered after the handler that caused the event,
never inside it:

```ges
on Patrol {
  emit on removal of @Unit(2) Lost(unit: 2)
  emit on every change of @Unit as unit named 'health' Health(unit: unit)
  transaction { subtract 30 from @Unit(1).hp }
  transaction { remove @Unit(2) }
}

on Health(unit) { emit ConsoleOut('changed ', unit, ': hp ', unit.hp) }
on Lost(unit) {
  emit ConsoleOut('lost unit ', unit)
  cancel 'health'
}
```

The conditions `change`, `creation` and `removal` watch one entry, all parts of one root (`@Gear(unit)`) or a whole
store (`@Unit`). A removal is not a change. Removing a root also removes the entries of types `attached to` it, with
their own removal sends, and an attached entry without its root rejects the block with `#missingRoot`; what happens to
`keyed by` entries is [for their type to say](#say-what-a-removed-root-does-to-its-entries). Without `every` the send fires once; `every` repeats it and needs `named`, so that `cancel` can
stop it. Deferred sends share their names with [named timers](Language.md#schedule-work-and-communicate).
`as unit` binds the entry that fired; it must be the whole value of one message argument. The message reads the
current state through the handle, so `Health` sees the new `hp`.

The four sections so far form one program. Save them together as `squad.ges` and run it:

```sh
ges run squad.ges --quiet
```

```text
missing: true, name: nothing
transaction 1: #applied
Ada: Ada hp 50, unit 2: hp 100, ammo: 25
units: 2, bytes: 77, strongest: @Unit:2
second: #rejected #indexOutOfBounds, tags: ["pilot"]
changed @Unit:1: hp 20
lost unit 2
```

Ada's `hp` reads 50, the default, because no verb wrote it. The removal of unit 2 is no change, so only unit 1 reports
one.

A transaction has outcome conditions too: `success`, `failure`, `conflict` (the owner parked the request's conflicts) and
`result` (either outcome) watch an `@Transaction`.
The outcome of a local block is known when the block ends, so these sends fire at once, after the handler. There are no
value conditions: to wait for `hp < 10`, watch the entry and test the value in the handler. See
[deferred sends](../../specs/Language.md#deferred-sends) and their
[host rules](../../specs/HostRuntime.md#deferred-sends).

## Repeat a transaction safely

`transaction keyed by K { … }` makes a block *idempotent*. The host keeps the first result of each key for its
[idempotency window](../../specs/HostRuntime.md#idempotency-keys), 60 seconds by default. A block with the same key in
that window does nothing and binds the first transaction again:

```ges
module squad.orders

record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 99

on Main(args) {
  emit Buy(order: 'A-17', item: 'medkit')
  emit Buy(order: 'A-17', item: 'medkit')
  emit Buy(order: 'A-18', item: 'radio')
  emit Buy(order: 'A-19', item: 'flare')
}

on Buy(order, item) {
  let t be transaction keyed by order { append item to @Unit(1).tags }
  emit on success of t Bought(order: order, number: t.@id)
  emit on failure of t Refused(order: order, reason: t.reason)
}

on Bought(order, number) { emit ConsoleOut('bought ', order, ' in transaction ', number) }
on Refused(order, reason) { emit ConsoleOut('refused ', order, ': ', reason) }
```

```text
bought A-17 in transaction 1
bought A-17 in transaction 1
bought A-18 in transaction 2
refused A-19: #indexOutOfBounds
```

The second `A-17` appends nothing and reports transaction 1. A key is a Text of 1 to 128 UTF-8 bytes or an integer
Number; see [transaction keys](../../specs/Language.md#transaction-keys).

## Who owns a store

Every handle type has at most one *source* in a host, and the host *owns* the type when that source is the truth for it.
Ownership decides whether a block commits ([ownership](../../specs/Language.md#ownership),
[sources](../../specs/HostRuntime.md#sources)):

| Store | Registration | Transaction blocks |
| --- | --- | --- |
| internal | the Program's `handle` declaration | commit |
| external, kept by the host | `WithHandleStorage(type)` | commit |
| external, kept by the application | `WithHandleSource(type, source)` | commit, then the source's `Commit` |
| external, read only | an authoritative `WithHandleResolver(type, resolver)` | rejected with `#readOnly` |
| external, owned elsewhere | a cache resolver, or nothing | a change request through a route, otherwise `#notOwned` |

External types come from a [schema](Schemas.md), as in the [handles guide](Handles.md). A writable native source
implements `IGesHandleSource` (Swift `GesHandleSource`): the host passes each committed block's changes to `Commit`,
and a throwing `Commit` rejects the block with `#sourceFailed`. Changes the application makes itself reach scripts
through `ReportChanges(changes)` (Swift `reportChanges(_:)`); the next frame applies them and fires the deferred sends
that watch them.

> **Since: Unreleased** — commit writer

A host that keeps external types itself can write every change to disk or a database before it counts:
`WithCommitWriter(writer)` (Swift `withCommitWriter(_:)`) registers one `IGesCommitWriter` (`GesCommitWriter`) for all types of
`WithHandleStorage`. The host calls `Write(commit)` once per transaction that changes them, after all checks and before
anything changes. `commit.Changes` lists the changed entries with their new states, and `commit.PrintStores(...)` prints whole
types as they will be, ready for a file; the host keeps the text of each entry, so the next save formats only what changed since.
`commit.PrintStoresUtf8(...)` (Swift `printStoresUtf8(_:format:)`) gives the same document as UTF-8 bytes, which a file takes as
they are; in C# that saves building and encoding the string. Use only one of the two calls in C#, because the host keeps the texts
in the form of the last one.

A writer that throws rejects the transaction with `#sourceFailed`, and nothing changed. It promises that way that it kept nothing; one that cannot tell throws a fatal error, after which the host must not
be used any further. [Commit writer](../../specs/HostRuntime.md#commit-writer) has the details, for example why a writer of several
files writes them beside their targets first and renames them last.

Neither call returns a document the host could not load. When a type has grown over the
[store document limits](#load-print-and-inspect-stores), it throws; a writer that lets the error pass rejects the transaction with
`#documentLimit`, so what is on disk stays loadable and a script can tell the player that the save is full. Name the types of
each file and give a type that grows a file of its own:
without names the document also holds the internal stores, whose growth can so refuse a later commit that never touched them.

One block writes the types of one source only: the host's own storage, internal stores included, counts as one source,
and each native source as another. A block that writes more is rejected with `#severalSources`. Work that spans
sources belongs to several blocks. A compiler told that a type is read only reports a block that writes it as
`validate.invalidVerb`.

## Change requests

A host that does not own a type can still propose changes to it. With a route to the owner, `WithChangeRoute(type,
route)` (Swift `withChangeRoute(_:for:)`), a block that writes only that owner's types becomes a *change request*. Its
`@Transaction` is `#pending` until the owner answers, and an outcome send fires when the answer arrives:

```ges
module designs.editor

on Rename(design as @Design, name) {
  let t be transaction { set design.name to name }
  emit on result of t Renamed(design: design, status: t.status)
}
```

The owner receives requests through `SubmitChangeRequest(request, sink)` (Swift `submitChangeRequest(_:sink:)`), or
through a [network](Network.md). A Program on the owner can decide them with a change request handler. It only reads
and decides; it cannot write, send or draw random values:

```ges
module designs.review

on changeRequest(request) for @Design {
  for change in request.changes {
    if change.proposed has value and change.proposed.mass > 500 { reject #tooHeavy }
  }
  accept
}

on Review(c as @Conflict) {
  emit Ask(path: c.path, mine: c.current, theirs: c.proposed)
  transaction { remove c }
}
```

`reject #tooHeavy` rejects the request with `#refused` and the detail `#tooHeavy`. The schema of the type sets the
owner's *change policy*:

```gess
schema :Design as { name: :Text max 32, mass: :Number integer between 0 and 1000 }
handle @Design of :Design with id :Text max 32 versioned by revision conflicts keep max 16 without overwrite
```

- `conflicts reject`, the default, rejects a request with `#conflict` when another writer changed what it read.
- `conflicts keep` parks such conflicts instead: each one becomes an entry of the built-in store `@Conflict`, which a
  script resolves later and removes, like `Review` above.
- `without overwrite` rejects a request that could undo another writer's change unseen, such as a
  `transaction overwrite { … }` block, with `#overwriteForbidden`.

If an answer does not arrive in time, the writer settles the request as `#unreachable`. When the owner applied it after
all, *compensation* undoes it at the owner, within `WithCompensationWindow(microseconds)`; the owner takes it with
`CompensateChangeRequest(request, sink)`. See [change requests](../../specs/Language.md#change-requests), the host's
[change requests](../../specs/HostRuntime.md#change-requests), [change bases](../../specs/HostRuntime.md#change-bases),
[parked conflicts](../../specs/HostRuntime.md#parked-conflicts) and
[compensation](../../specs/HostRuntime.md#compensation).

## Say what a removed root does to its entries

> **Since: 0.7.0**

A `keyed by` type has entries of its own below a root: their own versions, owner and rights. When the root goes, the last
clause of the type decides what becomes of them:

```gess
schema :Account as { name: :Text max 32 }
schema :Inventory as { gold: :Number integer between 0 and 9999 default 0 }
schema :Invoice as { total: :Number integer between 0 and 9999 default 0 }
schema :AuditLog as { text: :Text max 64 default '' }

handle @Account of :Account with id :Number integer between 0 and 999
handle @Inventory of :Inventory keyed by @Account versioned by revision on remove cascade
handle @Invoice of :Invoice keyed by @Account with part :Number integer between 0 and 99 on remove restrict
handle @AuditLog of :AuditLog keyed by @Account on remove keep
```

- `cascade` removes the inventory with its account in the same commit, with its own removal sends and pushes. Use it when a new
  account with the same id must not find the old one's data.
- `restrict` refuses to remove an account that still has an invoice, with `#missingRoot`. The transaction's `orphanType` names
  the type, here `'Invoice'`.
- `keep`, the default, leaves the audit log where it is.

```ges
module accounts

on Close(account as @Account) {
  let closing be transaction { remove account }
  if closing.orphanType has value { emit Refused(because: closing.orphanType) }
}

on Settle(account as @Account) {
  transaction { remove @Invoice(account); remove account }
}
```

The state after the whole block counts, so `Settle` works in either order, and so does removing an account and creating it again in one
block. Under `cascade` and `restrict` an entry also needs its account to be created. The host enforces this only where it keeps
both types with `WithHandleStorage`; elsewhere the policies act as `keep`, and the observer's `RootRuleInactive` tells the
owner so when the host starts. A document that would leave entries without their account does not load, and the result's
`Orphans` list them with their positions. [Entries and their root](../../specs/HostRuntime.md#entries-and-their-root) has the exact
rules.

## Load, print and inspect stores

The host keeps its stores between handlers, also when a Program detaches; the application decides whether and how to
save them. A [store document](../../specs/Documents.md#stores) holds the entries of one or more types:

```gesd
:Store(@Unit)
1: [name: 'Ada', tags: ['pilot']]
2: [hp: 100]
```

`LoadStores(document)` (Swift `loadStores(_:)`) replaces the entries of the document's types as one transaction; the
record constructor fills omitted defaults and checks each field. `PrintStores()` (Swift `printStores()`) prints
what the host itself keeps as a document that `LoadStores` reads back, and `PrintStores(types)` prints the types you
name, also those of a native source. Entries no host owns print the same way through
`GesStore.Create(type, entries).Print()` (Swift `GesStore(type, entries:).text()`) for an external handle type. `SnapshotStores()` returns an immutable table per store, and
`StorageBytes`, `StorageLimit` and `LastTransactionId` report the rest ([host storage](../../specs/PublicApi.md#host-storage)).
`Reset()` empties the host's stores and transaction log; `Reset(keepStorage: true)` keeps them
([host reset](../../specs/HostRuntime.md#host-reset)).

> **Since: Unreleased** — store document limits

A document may have about 16 million characters and a million items, that is entries, fields and list elements, and
`PrintStores` throws a `GesDocumentException` (`GesDocumentError`) with `document.limitExceeded` instead of printing one the
host could not load again. Nothing is lost then: raise the limits, or print fewer types at a time, since each document has
them for itself. The host property `StoreDocumentLimits` (Swift `storeDocumentLimits`) takes a new `GesDocumentLimits` at any
time, so a server can raise them while it runs; `WithStoreDocumentLimits(limits)` of the builder sets them from the start. You can
[warn before a save is refused](#warn-before-a-save-is-refused).

A small text can hold many items, and reading a million of them takes gigabytes of memory. So lower the limits before a host loads
a text you did not write, such as the save file of a player: `host.StoreDocumentLimits = GesDocumentLimits.Default` allows what
any other document may have. Reads without a host, `GesStore.Read`, start with those and take `limits` as an argument. The
[specification](../../specs/HostRuntime.md#store-document-limits) has the exact numbers and rules.

`ges document check`, `ges store export` and the build steps read store files and the state documents of their types with the
limits a host starts with, so what they accept such a host can load. A host with higher limits can save files the CLIs refuse.

Both CLIs check a store document against the internal types of a Program:

```sh
ges document check units.gesd --program squad.ges
```

### In C\#

```csharp
using System;
using GameEventScript.Api;
using GameEventScript.CSharpBridge;
using GameEventScript.Runtime.Values;
using static GameEventScript.Runtime.Values.GesValue;

var program = new GesProgramBuilder()
    .AddScript("""
        module squad
        record :Unit as { hp: :Number clamped between 0 and 100 default 50 }
        handle @Unit of :Unit with id :Number integer between 1 and 99
        on Hit(id, damage) {
          let t be transaction { subtract damage from @Unit(id).hp }
          emit Health(hp: @Unit(id).hp, status: t.status)
        }
        """, "squad.ges")
    .Compile();

var host = GameEventScriptHost.CreateBuilder()
    .WithStorageLimit(64 * 1024)
    .Build();
var output = host.Subscribe("Health", ["hp", "status"], (message, _) =>
    Console.WriteLine($"hp {message.Arguments.GetAsText("hp")}, {message.Arguments.GetAsText("status")}"));
host.Load(program);
var loaded = host.LoadStores("""
    :Store(@Unit)
    1: [hp: 80]
    2: [hp: 100]
    """);
if (!loaded.IsCommitted || host.Start().State != GesStartState.Ready)
    throw new InvalidOperationException("Host startup failed.");

host.Receive(GameEventScriptMessage.Create("Hit", [
    new GesMessageArgument("id", GesInteger(1)),
    new GesMessageArgument("damage", GesInteger(25)),
]));
host.RunToCompletion();

Console.Write(host.PrintStores());
foreach (var store in host.SnapshotStores())
    Console.WriteLine($"{store.TypeName}: {store.Count} entries, {store.Bytes} bytes");
host.Reset(keepStorage: true);
output.Unsubscribe();
```

It prints:

```text
hp 55, applied
:Store(@Unit)
1: [hp: 55]
2: [hp: 100]
Unit: 2 entries, 48 bytes
```

`LoadStores` works on a loading host, so the stores are ready before `Start`. The host refuses it, and `PrintStores`,
from its own callbacks and while it pumps.

### In Swift

```swift
import GameEventScriptCompiler
import GameEventScriptRuntime
import GameEventScriptSwiftBridge

let program = try GesProgramBuilder()
    .addScript("""
        module squad
        record :Unit as { hp: :Number clamped between 0 and 100 default 50 }
        handle @Unit of :Unit with id :Number integer between 1 and 99
        on Hit(id, damage) {
          let t be transaction { subtract damage from @Unit(id).hp }
          emit Health(hp: @Unit(id).hp, status: t.status)
        }
        """, sourceName: "squad.ges")
    .compile()

let host = try GameEventScriptHost.makeBuilder()
    .withStorageLimit(64 * 1024)
    .build()
let health = try GesMessageSignature(name: "Health", parameters: ["hp", "status"])
let output = try host.subscribe(health) { message, _ in
    print("hp \(message.arguments[0]), \(message.arguments[1])")
}
_ = try host.load(program)
let loaded = try host.loadStores("""
    :Store(@Unit)
    1: [hp: 80]
    2: [hp: 100]
    """)
guard loaded.isCommitted, try host.start().state == .ready else {
    fatalError("Host startup failed.")
}

try host.receive(GameEventScriptMessage(name: "Hit", arguments: [
    GesMessageArgument(name: "id", value: .integer(1)),
    GesMessageArgument(name: "damage", value: .integer(25)),
]))
_ = try host.runToCompletion()

print(try host.printStores(), terminator: "")
for store in try host.snapshotStores() {
    print("\(store.typeName): \(store.count) entries, \(store.bytes) bytes")
}
try host.reset(keepStorage: true)
output.unsubscribe()
```

It prints the same lines, except that the status prints as the symbol `#applied`.

## Warn before a save is refused

> **Since: Unreleased**

A host refuses to print a document over its [limits](#load-print-and-inspect-stores). To hear of a growing store before that, measure
what you printed. `Measure` (Swift `measure(_:)`) counts the characters and items exactly, and `Percent` tells how much of the
closer limit they use. In a commit writer that prints its file:

```csharp
public void Write(GesStorageCommit commit)
{
    var text = commit.PrintStores(["Unit"]);
    var limits = commit.Host.StoreDocumentLimits;
    if (text.Length >= limits.MaxItems / 2 && limits.Measure(text) is { Percent: >= 80 } usage)
        Warn($"The units use {usage.Percent} % of the save limit ({usage.Items} items, {usage.InputScalars} characters).");
    Save(text);
}
```

```swift
func write(_ commit: GesStorageCommit) throws {
    let text = try commit.printStores(["Unit"])
    let limits = commit.host.storeDocumentLimits
    if text.utf8.count >= limits.maxItems / 2 {
        let usage = try limits.measure(text)
        if usage.percent >= 80 { warn("The units use \(usage.percent) % of the save limit (\(usage.items) items, \(usage.inputScalars) characters).") }
    }
    try save(text)
}
```

Measuring reads the whole text once, which costs more than printing it: roughly 10 to 30 milliseconds per million characters. So the
example first looks at the length: a text never has more items than characters, so one shorter than half of the smaller limit, here
`MaxItems`, uses less than half of both. The text of `host.PrintStores()` is measured the same way, for example once a minute
instead of in each commit. The limits count characters, not bytes, so a writer that saves
the bytes of `PrintStoresUtf8` measures the text of `host.PrintStores()` now and then.
