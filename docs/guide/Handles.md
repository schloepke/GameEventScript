<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Refer to host objects with handles

> **Since: 0.7.0**

A handle points at an object that lives outside the script: a drone in the simulation, a contact on the radar, a unit
definition in a repository. The script passes handles around, compares them, uses them as Map keys and timer names,
and reads the object's state when it needs it. The handles in this guide point at objects that a resolver answers
for: the host owns them, and a script only reads their state. A host can also keep stores of its own and change their
entries in transactions; [Keep and change state with stores](Stores.md) covers those.

This guide builds one small example from the schema to the host. Exact rules are in
[Language](../../specs/Language.md#handles), [Schemas](../../specs/Schemas.md#handles),
[Host runtime](../../specs/HostRuntime.md#handles) and the [Handle API](../../specs/PublicApi.md#handle-api).

## Declare a handle type

A handle type lives in a schema source (`.gess`). It names the schema of the object's state and the form of its
identity: an `id`, which is an integer Number, a Text or [several values](#name-an-object-by-several-values), and a `version`.

```gess
schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
handle @Target of :Contact with id :Number integer between 0 and 65535
```

`@Target` has integer ids and no versions, so every `@Target` handle means the contact's current state. A type
`versioned by revision` counts revisions, `versioned by hash(#sha1)` or `hash(#sha256)` carries a hash the owner computes
(a Git commit, for example), and `versioned by hash(#ges)` lets GES hash the state itself. An *attached* type such as
`handle @UnitSlot of :Slot attached to @Unit with part :Number integer between 0 and 15` addresses one part of a
root object, shares its version and lives only as long as it; a *keyed* type such as `handle @Stats of :Brain keyed by @Enemy` belongs to a root
but has its own version and owner, and `on remove cascade` or `on remove restrict` says [what happens when the root
goes](Stores.md#say-what-a-removed-root-does-to-its-entries). A *lease* type,
`handle @UnitLease of :Editor leases @Unit idle 900s`, is a keyed type that records who works on each entry; its owner grants and
enforces the leases, and clients take and show them, as in [Let one client at a time edit an
entry](Network.md#let-one-client-at-a-time-edit-an-entry). A type without `of` is stateless: its handles name objects, such as repositories,
whose state no script reads. [Schemas](../../specs/Schemas.md#handles) lists every form.

## Use handles in a script

Scripts write handle types with `@`. A parameter `target as @Target` binds only handles of that type, `is @Target`
tests a value, and a member such as `target.strength` reads the object's state:

```ges
module radar
on Spotted(target as @Target) {
  if target.strength > 50 { emit Track(target: target as :Text, label: target.label) }
}
```

[Meta members](#ask-the-handle-itself) such as `target.@id` read the handle itself and need no state, and neither do
comparing handles, using them as Map keys or naming a timer with one. Every plain member, and `target as :Contact`,
reads the state. An object that does not exist reads as `nothing`, so `target.strength > 50` is simply not true for
it. A script has no handle literal and no cast to `@Target`: handles arrive in messages, documents, state and
extension results.

The compiler has to know the handle types. Pass them from the schema set to the Program builder, or give it the set and
[import](Language.md#import-from-schemas) what a script needs; a type that neither names is `validate.unknownHandleType`.

## Ask the handle itself

Members written with `.@` read the handle or what the host knows about its object, never a state field:

| Member | Value |
| --- | --- |
| `h.@id` | the id; for a type with a root a Map with `root` and `part` |
| `h.@version` | the carried version, or `nothing`; only for a type with versions |
| `h.@root`, `h.@part` | the root's handle and the part, for a type with a root |
| `h.@cached` | whether the host holds the state without asking another side |
| `h.@resolved` | whether the state the handler reads is current |
| `h.@missing` | whether the object is missing, `nothing` when that is not known |

The first four never resolve. `@cached`, `@resolved` and `@missing` depend on what the receiving host has cached, so
a script that branches on them may act differently on two hosts. A handler parameter marked `resolved` avoids that:
the host makes its state current before the handler runs, and skips the handler when the object is missing.

```ges
module tracker
on Lock(target as @Target resolved, other as @Target) {
  emit Locked(id: target.@id, label: target.label)
  if other.@cached and not other.@missing { emit Near(target: other, label: other.label) }
}
```

`Lock` runs only when contact `target` exists. The host counts each skipped handler, and the message's other handlers
still run. `resolved` belongs to handler parameters only. Exact rules are in
[Language](../../specs/Language.md#handle-meta-members) and
[Host runtime](../../specs/HostRuntime.md#resolved-arguments).

## Read through projections

A projection names the part of a state that a handle may read. It is declared in the schema source, like a
schema whose fields come from another one. A projection with `where` is *filtered*: it holds only the objects whose
state passes the rule.

```gess
projection :ContactLabel of :Contact as { label }
projection :Threat of :Contact as { label, strength } where strength > 50
```

A script writes the view in the handle type: `target as @Target(:ContactLabel)` binds a handle that reads only
`label`. `target.strength` on it is `validate.invalidProjection`, and `target as :Contact` is `validate.handleWidening`:
a script never reads more than its view. A handle converts to a narrower view where a parameter or field declares
one, so a `@Target` passes to `@Target(:ContactLabel)`, but never back.

`as :P` converts to a projection: `target as :ContactLabel` gives a Record named `ContactLabel`, and it works on a
plain `:Contact` Record too. Through a filtered view, an object outside the filter becomes `nothing`. In
`on Danger(target as @Target(:Threat))`, `target` is `nothing` for a contact with strength 50 or less, and so is
`as :Threat` on such a contact. A handle that passed keeps its view when the state changes later.

A projection is part of the type only. A projected handle equals the same handle without one and writes the same
text. See [Schemas](../../specs/Schemas.md#projections) and [Language](../../specs/Language.md#projections).

## Resolve state in C\#

The host registers one resolver per handle type whose state a Program reads. Loading such a Program without one
fails with `link.missingHandleResolver`. A resolver answers each read with the state as a Record, as `.gesd` text
whose schema header names the state schema, or as missing:

```csharp
using System;
using GameEventScript.Api;
using GameEventScript.CSharpBridge;
using GameEventScript.Runtime.Values;
using static GameEventScript.Runtime.Values.GesValue;

var schemas = GesSchemaSet.Parse("""
    schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
    handle @Target of :Contact with id :Number integer between 0 and 65535
    """);
var target = schemas.HandleType("Target");

var program = new GesProgramBuilder()
    .WithSchemas(schemas)
    .WithImports("@Target")
    .AddScript("""
        module radar
        on Spotted(target as @Target) {
          if target.strength > 50 { emit Track(target: target as :Text, label: target.label) }
        }
        """, "radar.ges")
    .Compile();

var host = GameEventScriptHost.CreateBuilder()
    .WithHandleResolver(target, new Radar())
    .Build();
var output = host.Subscribe("Track", ["target", "label"], (message, _) =>
    Console.WriteLine($"{message.Arguments.GetAsText("label")} {message.Arguments.GetAsText("target")}"));
host.Load(program);
if (host.Start().State != GesStartState.Ready)
    throw new InvalidOperationException("Host startup failed.");

foreach (var id in new long[] { 3, 4 })
{
    host.Receive(GameEventScriptMessage.Create("Spotted", [
        new GesMessageArgument("target", GesHandle(GameEventScript.Api.GesHandle.Create("Target", GesInteger(id))))
    ]));
}
host.RunToCompletion();
output.Unsubscribe();

sealed class Radar : IGesHandleResolver
{
    public void Resolve(GesHandleResolveCall call)
    {
        if (call.Handle.Id.Equals(GesInteger(3)))
            call.SetDocument(":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 72\n");
        else
            call.SetMissing();
    }
}
```

The program prints `Alpha @Target:3`; contact 4 is missing, so no `Track` follows. The host calls the resolver from
script execution on its serial path, at most once per object and handler invocation: every read of `@Target:3` in
one handler sees the same answer.

## Resolve state in Swift

The Swift port has the same steps with Swift spelling:

```swift
import GameEventScriptCompiler
import GameEventScriptRuntime
import GameEventScriptSwiftBridge

struct Radar: GesHandleResolver {
    func resolve(_ call: GesHandleResolveCall) throws {
        if call.handle.id == .integer(3) {
            try call.setDocument(":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 72\n")
        } else {
            try call.setMissing()
        }
    }
}

let schemas = try GesSchemaSet(parsing: """
    schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
    handle @Target of :Contact with id :Number integer between 0 and 65535
    """)
let target = try schemas.handleType("Target")

let program = try GesProgramBuilder()
    .withSchemas(schemas)
    .withImports("@Target")
    .addScript("""
        module radar
        on Spotted(target as @Target) {
          if target.strength > 50 { emit Track(target: target as :Text, label: target.label) }
        }
        """, sourceName: "radar.ges")
    .compile()

let host = try GameEventScriptHost.makeBuilder()
    .withHandleResolver(Radar(), for: target)
    .build()
let track = try GesMessageSignature(name: "Track", parameters: ["target", "label"])
let output = try host.subscribe(track) { message, _ in
    print("\(message.arguments[1].textValue ?? "") \(message.arguments[0].textValue ?? "")")
}
_ = try host.load(program)
guard try host.start().state == .ready else {
    fatalError("Host startup failed.")
}

for id: Int64 in [3, 4] {
    try host.receive(GameEventScriptMessage(name: "Spotted", arguments: [
        GesMessageArgument(name: "target", value: .handle(GesHandle(typeName: "Target", id: .integer(id)))),
    ]))
}
_ = try host.runToCompletion()
output.unsubscribe()
```

It prints the same `Alpha @Target:3`.

## Name an object by several values

> **Since: 0.7.0**

Sometimes several values together name an object: the page of a search result is named by the tags, the state and the page
number someone asked for. Declare a schema of those values, or a List, as the id:

```gess
schema :Page as { titles: :List(:Text max 80) max 20 }
schema :PageQuery as {
  tags: :List(:Text max 24) max 8
  state: :Tag(#open, #done) optional
  page: :Number integer between 1 and 10000 default 1
}
handle @ResultPage of :Page with id :PageQuery versioned by revision
```

You hand the handle type a value, and it writes the id. `IdValue` (Swift `idValue(_:)`) gives the value back:

```csharp
using System;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Runtime.Values.GesValue;

var schemas = GesSchemaSet.Parse("""
    schema :Page as { titles: :List(:Text max 80) max 20 }
    schema :PageQuery as {
      tags: :List(:Text max 24) max 8
      state: :Tag(#open, #done) optional
      page: :Number integer between 1 and 10000 default 1
    }
    handle @ResultPage of :Page with id :PageQuery versioned by revision
    """);
var pages = schemas.HandleType("ResultPage");
var page = pages.CreateHandle(GesRecord("PageQuery", ("tags", GesList([GesText("urgent"), GesText("Partner")]))));
Console.WriteLine(page);
Console.WriteLine(pages.IdValue(page));
```

```swift
import GameEventScriptRuntime

let schemas = try GesSchemaSet(
    parsing: """
        schema :Page as { titles: :List(:Text max 80) max 20 }
        schema :PageQuery as {
          tags: :List(:Text max 24) max 8
          state: :Tag(#open, #done) optional
          page: :Number integer between 1 and 10000 default 1
        }
        handle @ResultPage of :Page with id :PageQuery versioned by revision
        """
)
let pages = try schemas.handleType("ResultPage")
let page = try pages.handle(.record(typeName: "PageQuery", [(key: "tags", value: .list([.text("urgent"), .text("Partner")]))]))
print(page)
print(try pages.idValue(page))
```

Both print the handle with its default written out, and the value with the tags in their own order:

```text
@ResultPage:'{"tags":["Partner","urgent"],"page":1}'
:Record("PageQuery", [page: 1, state: nothing, tags: ["Partner", "urgent"]])
```

The id is a Text with exactly one spelling per value: Lists count as sets, so order and repeats do not matter, defaults are
written out, and a number is rounded to its `step`. Two clients that ask for the same tags in another order therefore share
one entry in every cache, store and subscription. Any other spelling is refused, also when it comes from the network or a
file. In a script, `page.@id` gives the value, here the `:PageQuery` Record, so `page.@id.tags` reads the tags, and
`page as :Text` gives the handle's text; the host needs the type registered for this, as for reading the state. Code from `ges schema generate` holds the canonical text as `IdText` (Swift and
TypeScript `idText`), makes a handle from the id's value with `FromIdValue` (Swift `init(idValue:)`, TypeScript
`fromIdValue`) and gives it back with `IdValue()`; for a List id you can also pass the elements directly, such as
`new WorkflowListHandle(new[] { "urgent", "Partner" })`, and read them back sorted from `Id`. In TypeScript without generated
code, `createHandle` and `idValue` from `@gameeventscript/runtime/handle-id` do the same over a layout's handle type.
[Schemas](../../specs/Schemas.md#ids-of-several-values) lists the types an id can hold.

## List a store

`@Target` followed by a selector reads the host's *store* of the type: every object of the type it knows.

```ges
module census
on Count() {
  emit Contacts(count: @Target[:count], first: @Target[:keys][:first])
  for contact in @Target[:entries] {
    if contact.value.strength > 50 { emit Strong(target: contact.key, label: contact.value.label) }
  }
  let weak be @Target[:values][:filter c where c.strength < 10 :select c => c.label]
  emit Weak(labels: weak)
}
```

`[:count]` is the number of objects, `[:keys]` a List of their handles, `[:values]` a List of their states and
`[:entries]` a List of Maps with `key` and `value`. Every read lists in key order. `@Target(:Threat)[:keys]` reads
through a projection, and through a filtered one it lists only the objects that pass the rule. For a type with a root
and a part, `@Stats(drone)[:entries]` lists the parts of one root, such as the `@Stats` of one drone.

A read that feeds a `for` loop or an iterator chain, as both above do, reads the entries one at a time instead of
listing them first. A chain that drops most entries never reads them all. Any other use, such as a message argument,
holds the whole List. Within one handler invocation every read of a store sees the same objects.

The host asks the type's resolver for the list. `Handles(root)` (Swift `handles(root:)`) returns the handles, and
`Enumerate(root)` (Swift `enumerate(root:)` with a `GesHandleEnumeration`) returns handles with their states, so the
host reads them without one resolve call per object. Both default to no answer, and a store read of such a type is
`nothing`. See [Language](../../specs/Language.md#stores) and [Host runtime](../../specs/HostRuntime.md#stores).

## Keep content in store files

Content written by hand, such as units or contacts, fits a store document. Its header names the handle type, and
each entry is the state of one object under its id:

```gesd
:Store(@Target)
3: [label: 'Alpha', strength: 72]
17: [label: 'Bravo', strength: 8]
```

Larger stores group Text ids in `module` blocks, split files with `import` and refer to other entries with short
references such as `@scout`. `GesStore.Read` (Swift `GesStore.read`) reads a store through files the host passes.
The result is a resolver of its type, so the host can register it with `WithHandleResolver` and scripts can read and
list its entries. The way back needs no host either: `GesStore.Create(type, entries)` (Swift `GesStore(type, entries:)`)
builds a store from handles and states, for example the rows of a database, and `store.Print()` (Swift `store.text()`)
or `GesStore.Print(stores)` for several types writes the store document a host would print for the same entries
([creating and printing stores](../../specs/Documents.md#creating-and-printing-stores)). A typed store generated with
`--stores` does the same with models: `UnitStore.Create([(handle, unit)]).Print()` (Swift
`UnitStore(entries:).text()`), and `GesStore.Print([hulls.Store, units.Store])` prints several typed stores as one
document ([model stores](../../specs/Schemas.md#model-stores)). Both CLIs check store files
against the schema:

```sh
ges document check contacts.gesd --schema radar.gess
```

The format is in [Documents](../../specs/Documents.md#stores), the API in
[Public API](../../specs/PublicApi.md#stores).

## Write handles as text and in documents

A handle's text is `@Type:id`, followed by `~version` when it carries one and `/part` for a type with a part:
`@Target:3`, `@Drone:7~120`, `@UnitSlot:drone.gnabblo/1`; a keyed handle writes its own version last, as in
`@Stats:3/7~12`. A Text id that is not plain ASCII letters, digits, `.`, `_` and `-`, or
that would read as an integer, is quoted: `@Unit:'One Two'`, `@Unit:'7'`. `as :Text`, console output and the API's
`ToString`/`description` all write this form. `parse` does not read handles back; a value that arrives as text stays
text.

[Documents](../../specs/Documents.md#handles) (`.gesd`) read handles as values and as Map keys, and the document
formatter prints them back in the same form. Checked against a schema, a handle may carry a version or a ref only in
an `@Name~` field, such as `unit` here; on `target`, `@Target:3~5` fails with `document.unexpectedVersion`:

```gess
schema :Composition as { name: :Text max 64, slots: :Number integer between 0 and 16 }
handle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)
schema :Sighting as {
  target: @Target
  seen: :List(@Target) max 16
  unit: @Unit~ optional
  memory: :Map(@Target → :Contact) max 64
}
```

```gesd
:Schema(:Sighting)
target: @Target:3
seen: [@Target:3, @Target:17]
unit: @Unit:drone.gnabblo~#live
memory: [
  @Target:3: [label: 'Alpha', strength: 42]
]
```

Handle Map keys follow the Text keys, ordered by type name and then by id.

`ges document check` only reads a document. With the schema files, it also checks each document against the schema
its header names, so `@Target:3~5` on `target` above fails there:

```sh
ges document check sighting.gesd --schema sighting.gess
```

> **Since: Unreleased** — all errors

It lists every error of a document, not only the first, so one run shows all that is to be repaired.

## Refs

In a document, a version may also be a *ref*: `@Unit:drone.gnabblo~#live` or `@Unit:drone.gnabblo~'1.0'` names a
version through the owner instead of stating it, like a branch or a tag. A ref with the characters of a tag is written
`~#name`; any other is quoted Text, such as `~'feature/x'`, so a `/` always starts the part. A ref never reaches a script. Before a
handle that carries one goes into a message, the host turns it into a version with
`GameEventScriptHost.ResolveRef(handle)` (Swift `resolveRef(_:)`), which asks the type's resolver through
`ResolveRef`/`resolveRef(_:)` and returns the handle with the concrete version. `Receive`, `Emit` and `Publish` of a
message that still holds a ref fail with `wire.unresolvedRef`.

## Try it with the CLI

Both CLIs load a schema set with the repeatable `--schema` option of `compile`, `check` and `run` and import its
handle types, external types and extensions into every compilation, including scenarios, `:load`, `:reload`, `:edit` and interactive input:

```sh
ges check radar.ges --schema radar.gess
ges run game.ges --schema "schemas/*.gess"
ges run game.gesb --schema radar.gess
```

`--import` and `--open` name what to import instead of every handle type, external type and extension, and what the scripts may import themselves.

With `--schema`, every handle type a `.gesb` input imports must match the one the schemas declare, or loading fails with
`link.mismatchedHandleType`. `:reload` reads the schema files again and keeps the session if they fail.

The CLI registers no resolver. A Program that only passes, compares and tests handles runs; one that reads state,
like the radar above, fails to load with `link.missingHandleResolver`. See the
[C# CLI](../../implementation/csharp/GameEventScript.Tool/README.md#handle-types) and
[Swift CLI](../../implementation/swift/GameEventScriptTool/README.md#handle-types) guides.
