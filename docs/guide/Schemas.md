<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Describe data with schemas

> **Since: 0.5.0**

A schema (`.gess`) describes what your data looks like: which fields exist, in which range and
how precise they are. From that one description you get three things:

- a very compact binary encoding, for example to send game state from a server to its clients;
- typed [models](#14-mark-roots-and-generate-models) for C#, Swift and TypeScript, the data your program keeps,
  for example a client's view of the world;
- a check of [GES documents](../../specs/Documents.md) (`.gesd`), for example your configuration files.

This guide builds a schema step by step. [Schemas](../../specs/Schemas.md) defines the exact rules.

## 1. A first schema

Save this as `game.gess`:

```gess
schema :Player as {
  id: :Number integer between 0 and 1023 key
  x: :Quantity(m) between 0m and 500m step 10cm
  y: :Quantity(m) between 0m and 500m step 10cm
  heading: :Quantity(°) wrapping between 0° and 360° step 1°
  health: :Number integer between 0 and 100
  shielded: :Boolean
}
```

```bash
ges schema check game.gess
```

It lists every error of every file, without those that only follow from another one. An editor gets the same list with the
range of each error from `GesSchemaSet.Validate` in C# or `GesSchemaSet.validate(sources:)` in Swift, and the highlighter shows them
in a source: `new GesSyntaxHighlighter(GesSyntaxLanguage.Gess).Highlight(validation, "game.gess")` *(Since: Unreleased)*.

A range and a step decide how many bits a field takes. A record holds only these bits, with no
field names, type tags or units:

| Field | Possible values | Bits |
| --- | --- | --- |
| `id` | 1024 | 10 |
| `x` | 5001, every 10 cm from 0 m to 500 m | 13 |
| `y` | 5001 | 13 |
| `heading` | 360, since 360° is the same point as 0° | 9 |
| `health` | 101 | 7 |
| `shielded` | 2 | 1 |

That makes 53 bits, so a `Player` always takes 7 bytes. Sender and receiver can only read this
because both hold the same schema.

## 2. Choose ranges and steps

Each number needs a decision about how exact it has to be:

- `integer` keeps whole numbers exact.
- `step` rounds to a multiple: `x` above is exact to 10 cm. The narrower the range and the coarser
  the step, the fewer bits it takes. This loss is what you declare; both sides round the same way.
- `between a and b` includes both ends. A value outside is an error for the caller. Nothing is
  clamped silently.
- `wrapping between a and b` is a circle, for angles. `-90°` is stored as `270°`.
- A fractional number without a step always takes 64 bits.

Literals are written in their field's unit. Prefixes are only spelling: `:Quantity(N) between 0kN
and 50kN` is valid, `:Quantity(kN)` is not.

## 3. Use the other field types

```gess
schema :Weapon as {
  kind: :Tag(#laser, #cannon, #missile)
  label: :Text max 16
  ammo: :Number integer between 0 and 255 optional
}

schema :Tank as {
  name: :Text max 32
  position: :Point(m) {
    x between 0m and 500m step 10cm
    y between 0m and 500m step 10cm
  }
  weapons: :List(:Weapon) max 4
}
```

- `:Tag(...)` is one tag of a closed set, stored as its index: 2 bits for `kind`. `:Tag max 32` allows any
  tag of up to 32 characters, stored like a Text: 6 bits and 8 per character. Prefer a closed set for data
  you send often.
- `:Text max n` and `:List(T) max n` store a count, then their contents. `max` counts UTF-8 bytes or
  elements, and without it a field cannot be encoded.
- `:Dice max 5 between 1 and 20` stores up to 5 rolls in 5 bits each, here for a d20. Without a range a
  roll takes 31 bits. A Dice value always holds its rolls sorted, whatever their order in the data.
- `optional` adds one presence bit. An absent value reads as `nothing`.
- `:Point` and `:Vector` list the axes they transmit. An axis left out is not sent and must be zero.
- `:Box(m) { ... }` holds an axis-aligned box as its corners `lower` and `upper`, `:Poly(m) max 16 { x ..., y ... }`
  a polygon of up to 16 points in the plane z = 0, and `:Disc(m) { x ..., y ..., radius ... }` a filled circle in that plane
  as its `center` and `radius`. Code reads them as the runtime's `GesBox`, `GesPoly` and `GesDisc`, and scripts as `:Box`,
  `:Poly` and `:Disc` of the geometry library.
- `:Date between '2026-01-01' and '2030-12-31'`, `:Time default '17:00'`, `:Instant`, `:DateTime`, `:YearWeek` and
  `:YearMonth` hold [dates and times](../../specs/Semantics/Time.md) as their counts, a Date in 22 bits and a Time in 27
  without a range. `:Duration exact between 'PT0S' and 'PT8H'` holds milliseconds, `:Duration calendar` months and days,
  and `:Duration` all three. Bounds and defaults are ISO text, and a document checked against the schema writes the
  value as text too, `due: '2026-12-16'`. Generated code holds them as the runtime's `GesDate`, `GesDuration` and their
  siblings, in C#, Swift and TypeScript.
- `:Weapon` refers to another schema, whose fields follow inline. References cannot form a cycle, except through
  a recursive List, shown below.

A single switch is a `:Boolean` field and takes one bit. Several switches fit one field,
`:Flags(#armed, #cloaked, #docked)`, with one bit per member. Code and scripts write it as a flag Map such as
`[armed:, docked:]`, and generated code holds it as a C# `[Flags]` enum or a Swift `OptionSet`. `:Bytes max 16`
stores a count and raw bytes, such as a hash or an identifier.

A field can also hold one of several types. Such a union stores the index of the alternative, then
its value. The kind of a value selects the alternative, so alternatives must differ in their type name:

```gess
schema :Target as {
  facing: :Quantity(°) wrapping between 0° and 360° step 1° | :Tag(#north, #south)
  note: :Text max 8 | :Nothing
}
```

`facing` takes 1 + 9 bits for an angle and 1 + 1 bits for a tag. `:Nothing` takes no bits of its own, so
`note` may be left out like an `optional` field, and this also works for list elements:
`:List(:Text max 8 | :Nothing) max 4`.

A tag set that several fields share gets a name once:

```gess
tags :Mount as (#front, #right, #rear, #left)

schema :Turret as {
  mount: :Mount
  covers: :List(:Mount) max 4
}
```

`:Mount` behaves exactly like `:Tag(#front, #right, #rear, #left)` written in place, with the same bytes and
hash. Generated code declares one `Mount` type that both fields use. Its cases stand in declared order: `(int)mount` in C# and
`mount.ordinal` in Swift count them from 0, for arrays and bits your program keeps in memory. Do not store these numbers:
a tag inserted into the schema moves the ones after it.

A tree of records holds itself through one List with a `depth`:

```gess
schema :Bind as {
  name: :Text max 16
  units: :List(:Bind) max 8 depth 3
}
```

A `:Bind` holds up to 8 binds, each of them up to 8 more, and those hold none: at most three records nest. The
bytes are those of three schemas, one per level, and the deepest List takes no bits. A tree that goes deeper fails to
encode with `wire.tooDeep`, whose message names the depth, such as
`wire.tooDeep at 'units[].units[].units': deeper than depth 3`. See [recursion](../../specs/Schemas.md#recursion).

> **Since: 0.7.0** — clauses on their own lines

A field with many clauses may go on over several lines, with comments between them:

```gess
schema :Squad as {
  name: :Text max 16
  leaders: :List(scout: :Text max 32 | veteran: :Number integer between 0 and 65535 | squad: :Squad)
    max 8 depth 3
    // Most squads lead themselves.
    optional
}
```

It means the same as on one line. Break before a clause, such as `max`, `between`, `step`, `optional` or `default`, never inside one; a
line that starts with a word and a colon, such as `key: :Text`, is always the next field. `ges schema format` writes
fields wider than 100 characters this way. See [clauses across lines](../../specs/Schemas.md#clauses-across-lines).

## 4. Share values with constants and parameters

```gess
constant $maxHealth be 135
parameter worldSize: :Quantity(m)

schema :Bot as {
  x: :Quantity(m) between 0m and worldSize step 1cm
  y: :Quantity(m) between 0m and worldSize step 1cm
  health: :Number integer between 0 and $maxHealth
}
```

A constant is a name for a literal in this file. A parameter is decided later, for example per
map. You supply it when you *bind* the schema:

```bash
ges schema hash game.gess --root Bot --param worldSize=5000m
```

Each binding fixes all widths, here 19 bits for `x` and `y`. You can bind one schema several
times with different values, for two zones of different size in one session. The wire does not
say which binding a record uses, so choose it from your own context, such as the connection.

A constant and a parameter stay in their file. To use a constant in several files of one set, declare it once
as `shared constant $maxWeight be 500kg`; every file of the set can then name `$maxWeight`, and a file constant of the
same name is an error that names both places. Like a file constant, it only stands for its literal and changes neither
the hash nor generated code.

When both sides of a connection need a value, declare it with `let` inside the schema instead:

```gess
schema :SoundView as {
  let retention be 2s
  let maximumSources be 16
  sources: :List(:Text max 32) max maximumSources
}
```

The fields of the schema can name it, and generated code gets it as a static member in base units:
`SoundView.retention` is `2.0` seconds in Swift, and `SoundView.MaximumSources` is `16` in C#. A `let`
is never sent, but it belongs to the hash, so both sides agree on it.

A field with `default` may be left out of a value or document, and then takes a literal, a `let`, or the
value of another field of the same type:

```gess
schema :DriveUnit as {
  power: :Quantity(W) between 0W and 5kW default 0W
  maxPower: :Quantity(W) between 0W and 5kW default power
  efficiency: :Percentage between 0% and 100% default 100%
}
```

A `.gesd` file can leave out `efficiency` and `maxPower`, and a generated model takes them as default
arguments: `DriveUnit(power: 2000)` has a `maxPower` of `2000`. The wire still carries every field, so
defaults cost no bits and no presence flags. Rules that reject data, such as `power <= maxPower`, stay in
your code; a default only fills in.

A `:Text` field takes a text literal, written as in GES with the quote doubled inside, and at most `max` bytes long.
Unlike `optional`, a reader always gets a value: `dueTime: :Text max 5 default "17:00"` or `info: :Text max 512
default ""`.

A field whose type is another schema takes a record literal as its default. It names the fields that differ,
and every other field keeps its own default; `[:]` names none:

```gess
schema :Unit_Consumer as {
  power: :Quantity(W) between 0W and 1_000_000W default 0W
  efficiency: :Percentage between 0% and 100% default 100%
}

schema :DriveUnit as { electricity: :Unit_Consumer default [:] }
schema :WeaponUnit as { electricity: :Unit_Consumer default [efficiency: 90%] }
```

A generated Swift model then declares `electricity: Unit_Consumer = Unit_Consumer(efficiency: 0.9)`. The literal
applies only when the whole record is left out; a record that is given, even partly, fills in from its own schema.

Fields that many schemas share are declared once in an `abstract` schema and taken with `with`:

```gess
abstract schema :Unit_Common as {
  id: :Text max 64
  weight: :Quantity(kg) between 0kg and 1t
}

schema :DriveUnit as {
  with :Unit_Common
  maxSpeed: :Quantity(m/s) between 0m/s and 100m/s step 1m/s
}
```

`DriveUnit` has the fields `id`, `weight` and `maxSpeed`, on the wire and in documents, as if written there.
Generated models of it adopt the protocol `Unit_Common` (C# `IUnit_Common`), so code that reads the shared
fields once works for every unit. `with :GameMap all optional without (id)` takes the fields of a plain
schema as optional ones and leaves `id` out, for files that override some values.

A value that both sides derive from others is written once, as a computed field, with the expressions of
[script records](../../specs/Language.md#records-and-custom-types):

```gess
schema :SoundMade as {
  energy: :Quantity(J) between 0J and 1MJ step 1J
  duration: :Quantity(s) between 0s and 60s step 1ms
  power: :Quantity(W) computed by 0W when duration <= 0s, otherwise energy / duration
}
```

`power` is never sent. Decoding a value adds it, and generated code in every language gives it as a property that
computes the same bits as a script, units and integer rules included; `ges schema check` rejects an expression whose
units do not fit, such as `energy + duration`.

Over a List, a computed field adds, counts and tests the elements:

```gess
schema :Quest as {
  steps: :List(:Step) max 8
  points: :Number computed by steps[:sum step => step.points]
  finished: :Number integer computed by steps[:count step where step.done]
  complete: :Boolean computed by steps[:all step where step.done]
  started: :Boolean computed by steps[:any step where step.done]
}

schema :Step as { points: :Number integer between 0 and 100, done: :Boolean }
```

> **Since: 0.7.0** — `:count` with a condition, `:any` and `:all` in schemas, `integer` computed fields

With `integer` a computed field is an integer in generated code too, here an `Int` in Swift and a `long` in C#, where
`points` is a `Double`. Loading the schema proves that the expression is whole and fits Int64, so it takes sums,
differences, products and counts of whole numbers, `min`, `max`, `abs`, `clamp`, `default` and choices, but no division or
rounding. A field it calculates with needs a range, as `points` of `:Step` has, or the result might not fit.

See [computed fields](../../specs/Schemas.md#computed-fields).

> **Since: 0.5.0** — functions in computed fields

The functions of GES work there too, such as `sqrt area`, `sin heading`, `deg atan2(dy, dx)`, `hypot(dx, dy)` or
`side²`, and a field named with a word that GES reserves is read in backticks, as `` `length` / 2 ``. A square root has
the same bits everywhere; trigonometry, `exp`, `ln` and other powers come from each platform's math library and may differ
in their last bits between a server and its clients, so a decision both must agree on, such as whether a target is in a
cone, belongs in a stored field.

> **Since: 0.5.0** — spatial computed fields

A computed field may also be a vector, point, box, disc or polygon, built with the constructors of scripts:

```gess
schema :Arena as {
  columns: :Number integer between 1 and 1000
  rows: :Number integer between 1 and 1000
  spacing: :Quantity(m) between 0m and 10m step 1cm
}

schema :Ground as {
  arena: :Arena
  size: :Vector(m) computed by
    :Vector(x: (arena.columns - 1) * arena.spacing, y: (arena.rows - 1) * arena.spacing, z: 0m)
  bounds: :Box(m) computed by :Box(lower: :Point(x: 0m, y: 0m, z: 0m), upper: :Point(x: size.x, y: size.y, z: 0m))
  area: :Quantity(m²) computed by size.x * size.y
  diagonal: :Quantity(m) computed by abs size
}
```

Later fields read the parts, such as `size.x`, `bounds.center` or `zone.radius`, and vectors and points take the
arithmetic of scripts: `origin + size`, `size / 2`, `size * 50%`. `abs` of a vector is its length. Generated code gives
`size` as a `GesVector` and `bounds` as a `GesBox`, so neither a server nor a client builds them by hand. See
[computed spatial values](../../specs/Schemas.md#computed-spatial-values).

### Name the module of a file

> **Since: Unreleased**

With many files it helps to say which part of the game each belongs to. The first declaration of a file may name its module:

```gess
module engine.damage

message Hit(target: :Number integer between 0 and 65535, _ damage: :Number integer between 0 and 1000)
```

The name follows the rules of `module` in scripts, and several files may share one. It changes nothing about the
declarations: no hash, no byte and no generated type, and every name still exists only once in the whole set. Tools and hosts
read it as `Module` of a declaration and list all with `GesSchemaSet.Modules` (Swift `modules`).

The word means something else in a [store document](Handles.md): there `module` groups Text ids and `import` splits a store
into files. See [schema modules](../../specs/Schemas.md#schema-modules). Scripts [import](Language.md#import-from-schemas) declarations by these names.

## 5. Find the object with a key

`key` marks the first field of a schema as the identity of the object, like `id` of `Player`. It
is written at bit 0, so a receiver can read it first and then decide what to do with the rest. A
key is an `integer` number, a `:Tag` or a `:Text`, and it cannot be `optional`.

## 6. Describe messages

A message has a name, ordered arguments and optional tags, like a message in a GES script:

```gess
message Hit(target: :Number integer between 0 and 65535, _ damage: :Number integer between 0 and 1000) tags (#critical, #splash)
message Died(target: :Number integer between 0 and 65535)
```

- `target` is a labeled argument, as in `Hit(target: 7, 25)`. With `_`, as in `_ damage`, the
  argument has no label; the name then only identifies it in your code.
- Each declared tag takes one bit, since any combination may be present.
- The name of the message is not transmitted.

A `Hit` takes 16 + 10 + 2 = 28 bits. That only works if the receiver already knows that a `Hit`
comes next, for example on a channel that carries nothing else.

## 7. Choose between messages with a message set

Usually one stream carries different messages, and the receiver has to find out which one comes.
That is what a message set declares:

```gess
message Hit(target: :Number integer between 0 and 65535, _ damage: :Number integer between 0 and 1000) tags (#critical, #splash)
message Died(target: :Number integer between 0 and 65535)
messages Combat as (Hit, Died)
```

`messages Combat as (Hit, Died)` says: a record of `Combat` is exactly one of these messages. Its
encoding starts with the index of the message in this list, which takes 1 bit for two messages, and
the message follows:

| Record | Bits | Bytes |
| --- | --- | --- |
| `Hit` in `Combat` | 1 + 28 = 29 | 4 |
| `Died` in `Combat` | 1 + 16 = 17 | 3 |

The order in the list matters, because it decides the index; changing it changes the
[hash](#9-compare-the-hash-at-connection-setup). A message may belong to several sets, for example
one per channel. A set is not a data type: a field cannot have the type `:Combat`. You encode and
decode it as the root of a record.

## 8. How it runs

A schema is data your program reads at run time, and needs neither a compiler nor a VM for it.
If you prefer typed code, you can [generate it](#13-generate-typed-code) instead; the bytes are the
same:

| Step | C# | Result |
| --- | --- | --- |
| Read the sources, once | `GesSchemaSet.Parse(sources)` | all declarations, checked |
| Pick a declaration | `schemas.Schema("Combat")` | a description with its hash |
| Bind parameters, per session or map | `.Bind(parameters)` | the widths and layout, immutable and shareable |
| Resolve fields, once | `bound.Member("Hit").Field("target")` | handles that cost no lookup later |
| Write or read each record | `GesSchemaWriter`, `GesSchemaReader` | bytes in your buffer, without allocations |

Fields are written and read in declaration order; anything else is the error `wire.fieldOrder`. A
union alternative has its own handle, such as `facing:Tag`, after `SelectAlternative` or `ReadAlternative`.
This writes and reads the `Combat` set in C#:

```csharp
using System;
using GameEventScript.Api;

var schemas = GesSchemaSet.Parse("""
    message Hit(target: :Number integer between 0 and 65535, _ damage: :Number integer between 0 and 1000) tags (#critical, #splash)
    message Died(target: :Number integer between 0 and 65535)
    messages Combat as (Hit, Died)
    """);
var combat = schemas.Schema("Combat").Bind();
var hit = combat.Member("Hit");
var (target, damage, critical, splash) = (hit.Field("target"), hit.Field("damage"), hit.Field("#critical"), hit.Field("#splash"));

Span<byte> buffer = stackalloc byte[(int)combat.MaxByteCount];
var writer = new GesSchemaWriter(combat, buffer);
writer.SelectMember(combat.MemberIndex("Hit"));
writer.WriteInteger(target, 7);
writer.WriteInteger(damage, 25);
writer.WriteBoolean(critical, true);
writer.WriteBoolean(splash, false);
var length = writer.Finish();

var reader = new GesSchemaReader(combat, buffer.Slice(0, length));
if (reader.ReadMember() == combat.MemberIndex("Hit"))
{
    Console.WriteLine($"{length} bytes: target {reader.ReadInteger(target)}, damage {reader.ReadInteger(damage)}, critical {reader.ReadBoolean(critical)}");
}
```

`stackalloc` suits a small schema like this one, whose largest encoding takes a few bytes. `MaxByteCount`
can reach 64 MiB, more than a thread's stack holds, so for large schemas keep one buffer per connection
or take it from a pool.

And the same in Swift, which follows the same steps with its own spelling:

```swift
import GameEventScriptRuntime

let schemas = try GesSchemaSet(parsing: """
    message Hit(target: :Number integer between 0 and 65535, _ damage: :Number integer between 0 and 1000) tags (#critical, #splash)
    message Died(target: :Number integer between 0 and 65535)
    messages Combat as (Hit, Died)
    """)
let combat = try schemas.schema("Combat").bind()
let hit = combat.member("Hit")!
let (target, damage, critical, splash) = (hit.field("target")!, hit.field("damage")!, hit.field("#critical")!, hit.field("#splash")!)

var buffer = [UInt8](repeating: 0, count: combat.maxByteCount)
try buffer.withUnsafeMutableBytes { bytes in
    var writer = GesSchemaWriter(combat, into: bytes)
    try writer.selectMember(combat.memberIndex("Hit")!)
    try writer.writeInteger(target, 7)
    try writer.writeInteger(damage, 25)
    try writer.writeBoolean(critical, true)
    try writer.writeBoolean(splash, false)
    let length = try writer.finish()

    var reader = GesSchemaReader(combat, data: UnsafeRawBufferPointer(rebasing: UnsafeRawBufferPointer(bytes)[0..<length]))
    if try reader.readMember() == combat.memberIndex("Hit")! {
        print("\(length) bytes: target \(try reader.readInteger(target)), damage \(try reader.readInteger(damage)), critical \(try reader.readBoolean(critical))")
    }
}
```

For rare data where convenience matters more than speed, `GesSchemaValues` encodes and decodes a
whole Record, Map or Message at once. A decoded `Bot` is a Record with the type name `Bot`.

## 9. Compare the hash at connection setup

Both sides must hold the same schema and the same parameter values, because nothing on the wire
describes the data. A record has no header and no length either, so your transport frames it.
Each declaration has a hash for this, which you compare when a connection starts:

- `bound.Hash` changes with field order, types, bounds and steps. It ignores comments, layout and
  the spelling of literals, so `50kN` and `50000N` hash alike.
- `bound.BindingHash` also covers the parameter values.

There is no compatibility between different hashes: if they differ, the two sides cannot talk.
The hash detects mistakes and is no security measure. Data from a peer stays untrusted, and the
decoder rejects anything outside the schema.

A [GES network](Network.md) session frames the records and compares the network's hash in its
handshake for you.

## 10. Check documents with the same schema

A schema can also check a `.gesd` file, which names it in its header. This one allows either a name
or a whole unit in a list:

```gess
schema :Unit as {
  name: :Text
  count: :Number integer between 1 and 12
}

schema :Loadout as {
  units: :List(:Text | :Unit)
  facing: :Quantity(°) wrapping between 0° and 360° | :Tag(#north, #east, #south, #west)
}
```

Types without a limit, such as `:Map` or `:Text` without `max`, are fine here. They only fail when you
bind such a schema for encoding, with `schema.notEncodable`.

> **Since: 0.7.0** — blocks

Tree-shaped records, such as views, read more easily as blocks. Mark the field that names the kind with
`block word`, an optional main value with `block value` and the children with `block body`:

```gess
tags :Kind as (#column, #row, #text, #spacer)

schema :Node as {
  kind: :Kind block word
  path: :Text max 32 optional block value
  gap: :Number integer between 0 and 8 optional
  children: :List(:Node) max 8 depth 4 optional block body
}

schema :View as { body: :Node }
```

A document checked against `:View` may then write each node either as a Map or as a block; both read to the
same records:

```gesd
:Schema(:View)
body: column gap: 2 {
  row "rows" {
    text "label"
    spacer
  }
}
```

Formatting keeps records as Maps unless you ask for blocks. To convert existing documents once, format them
with their schema and `--blocks`; without `--blocks` the same command turns blocks back into Maps:

```sh
ges document format views/main.gesd --schema view.gess --blocks -o views/main.gesd
```

Embeddings choose the same with the `Blocks` layout option (Swift `blocks:`) of `GesDocumentFormat` when they
print a document against a schema, print stores or print models.

> **Since: 0.7.0** — names of entries

A value can also name an entry of a list in the same document, and the check tells you when no such entry exists. Here a
view declares slots and places them: only a `slot` names one, a `fill` holds any tag, and a `slot` without a name means
the first one declared:

```gess
tags :Kind as (#row, #text, #slot, #fill)

schema :Node as {
  kind: :Kind block word
  text: :Text max 64 optional block value
  slot: :Tag max 32 name in slots or first when kind (#slot) optional
  children: :List(:Node) max 16 depth 8 optional block body
}

schema :Slot as { name: :Tag max 32 key }

schema :View as {
  slots: :List(:Slot) max 8 default []
  body: :Node
}
```

```gesd
:Schema(:View)
slots: [[name: #body], [name: #actions]]
body: row {
  text "Title"
  slot
  slot slot: #actions
}
```

`slot slot: #action` would be `document.unknownName` at the name. See
[dependent fields](../../specs/Schemas.md#conditions-of-a-name) for the exact rules.

Names also reach into the entry that a handle names. When views are entries of a store, a node can use another view, and
`h.l` stands for the list `l` in the entry of the handle `h`:

```gess
tags :Kind as (#view, #fill, #slot, #row, #text)

handle @View of :View with id :Text max 32

schema :Node as {
  kind: :Kind block word
  view: @View optional
  text: :Text max 64 optional block value
  slot: :Tag max 32 name in slots or first when kind (#slot) optional
  children: :List(:Node) max 16 depth 8
    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)
    optional
    block body
}

schema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }

schema :View as {
  slots: :List(:Slot) max 8 default []
  body: :Node
}
```

```gesd
:Store(@View)
card: [
  slots: [[name: #body], [name: #aside, optional: true]]
  body: row { slot slot: #aside, slot }
]
home: [
  body: view view: @card {
    text "Welcome"
    fill slot: #aside { text "Today" }
  }
]
```

The clauses on `children` read: each child names a slot of the view in `view`. A `#fill` names it in its field `slot`, any
other child means the first slot, and every slot must be named unless it is `optional`. Reading the store, as `ges document
check views.gesd --schema view.gess` does, compares the views after all of them are read. A mistyped slot, a slot filled
twice, a forgotten one and a `fill` outside a `view` are errors, and a second line shows where the used view is declared. Had line 9 written
`fill slot: #asid`, the check would report:

```text
views.gesd(9,16): error document.unknownName: Invalid GES document (document.unknownName) at line 9, column 16, field 'body.children[].slot': @View:card declares no '#asid' in 'slots' (#body, #aside).
views.gesd(2,1): note: The entry is declared here.
```

A single name works the same way: `number: :Tag max 32 name in view.slots`. See
[names in another entry](../../specs/Schemas.md#names-in-another-entry).

Some places cannot fill a slot, such as the route that opens a view. There `@View in :Page` takes only views that pass the
rule of a [filtered projection](../../specs/Schemas.md#filtered-projections). With `:View` and `:Slot` as above, reduced to
what matters here:

```gess
handle @View of :View with id :Text max 32
handle @Route of :Route with id :Text max 32

schema :View as { slots: :List(:Slot) max 8 default [] }

schema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }

schema :Route as { view: @View in :Page }

// A view that needs no slot filled.
projection :Page of :View as { slots } where slots[:all s where s.optional]
```

```gesd
:Store(@Route)
home: [view: @home]
card: [view: @card]
```

`home` is fine, but `card` has the required slot `#body`:

```text
routes.gesd(3,14): error document.invalidEntry: Invalid GES document (document.invalidEntry) at line 3, column 14, field 'view': @View:card is no :Page.
views.gesd(2,1): note: The entry is declared here.
```

The same clause restricts one alternative of a union or a list, as in `children: :List(view: @View in :Page | node: :Node)`, and
`when kind (#view)` after it restricts it to some records. The handle itself still reads the whole view. See
[restricted handles](../../specs/Schemas.md#restricted-handles).

## 11. Look into encoded data

`ges schema dump` makes bytes readable through the schema and names the first error with its bit:

```bash
ges schema dump game.gess --root Combat --data hit.bin
```

```text
message Hit index=0
target bit=1 width=16 value=7
damage bit=17 width=10 value=25
#critical bit=27 width=1 value=true
#splash bit=28 width=1 value=false
bytes 4
```

Also useful are `ges schema format`, which prints the recommended layout, and `ges schema canonical`,
which prints exactly what the hash covers.

## 12. Send only what changed

A record that mostly repeats is cheaper as a delta. `delta within` declares the largest change you
expect between two updates, in the units of the field, and a change within it takes only a few bits:

```gess
schema :Drone as {
  id: :Number integer between 0 and 255 key
  x: :Quantity(m) between -200m and 200m step 5cm delta within 1.55m
  y: :Quantity(m) between -200m and 200m step 5cm delta within 1.55m
}
```

A full record takes 8 + 13 + 13 = 34 bits, 5 bytes. A delta has the key and one change bit per field,
and a small move takes 7 bits per axis: 8 + 2 + 7 + 7 = 24 bits, 3 bytes. A larger move still works and
takes 14 bits for that axis.

A delta is made from two full records. The baseline is simply the record the other side holds:

```csharp
var length = GesSchemaDelta.Encode(drone, record, baseline, buffer);
var decoded = GesSchemaDelta.Decode(drone, received.AsSpan(0, length), baseline, recordBuffer);
```

In Swift, the same calls take raw buffers:

```swift
let length = try record.withUnsafeBytes { current in
    try baseline.withUnsafeBytes { held in
        try GesSchemaDelta.encode(drone, record: current, baseline: held, into: buffer)
    }
}
```

`Decode` writes the full record again, so a receiver keeps it as its next baseline. A key comes first in
a delta as well, so a receiver can find the object's baseline with `ReadKey` before it decodes the rest.
Which record counts as confirmed is up to your game, since nothing on the wire marks a delta. For rare
data, `GesSchemaValues` takes a baseline value instead. `ges schema dump --baseline` makes a delta
readable. See [Deltas](../../specs/Schemas.md#deltas) for the exact form.

A list usually goes whole, since nothing tells its elements apart. A list of a schema with a key is
different: its delta names the removed positions, the added elements and a nested delta for each
changed one, so moving one drone in a list of fifty costs a few bytes rather than the whole list:

```gess
schema :Drone as {
  id: :Number integer between 0 and 255 key
  x: :Quantity(m) between -200m and 200m step 5cm delta within 1.55m
  y: :Quantity(m) between -200m and 200m step 5cm delta within 1.55m
}

schema :Fleet as {
  tick: :Number integer between 0 and 255
  drones: :List(:Drone) max 50
}
```

This needs no extra syntax, but it needs your help: keep such lists sorted by key in every record. If
the keys of the baseline or the new record do not strictly ascend, the delta falls back to the whole
list, which stays correct but saves nothing. See [Keyed lists](../../specs/Schemas.md#keyed-lists).

## 13. Generate typed code

> **Since: 0.5.0**

The writer and reader look fields up through handles. When your schemas are fixed at build time,
`ges schema generate` writes a type per schema instead, with fields you assign directly and the
parameters as constants:

```bash
ges schema generate game.gess --root Fleet --language csharp --namespace Game.Net -o Fleet.g.cs
ges schema generate game.gess --root Fleet --language swift --namespace Wire -o Fleet.swift
ges schema generate game.gess --root Fleet --language typescript -o Fleet.ts
```

For the `:Fleet` of the previous section, `Drone` becomes a struct and `Fleet` a class, because its
list needs storage. The code writes and reads the same bytes, with the same errors, as the writer and
reader, deltas included:

```csharp
var buffer = new byte[Fleet.MaxByteCount];
var fleet = new Fleet { Tick = 1 };
fleet.Drones.Add(new Drone { Id = 7, X = 12.5, Y = -3.05 });
var length = fleet.Write(buffer);

var received = new Fleet();
received.Read(buffer.AsSpan(0, length));

var baseline = new Fleet();
baseline.CopyFrom(fleet); // what the other side holds
var drone = fleet.Drones[0];
drone.X += 0.4;
fleet.Drones[0] = drone;
var deltaLength = fleet.WriteDelta(baseline, buffer);

var next = new Fleet();
next.ReadDelta(buffer.AsSpan(0, deltaLength), received);
```

A class keeps its storage, so once it has held its largest data, writing and reading allocate
nothing. A baseline therefore needs its own storage: fill it with `CopyFrom` rather than assigning
the list of the record that reads, which `ReadDelta` rejects with `wire.overlappingBuffers` in debug
builds and builds that define `GES_CHECK_SHARING`, and for generated C# also in Unity's editor and
development players. Records
compare by what goes on the wire with `WireEquals`, and `Quantize` rounds a record
to the values a receiver reads. `--values` adds the conversion to GES values and messages for data
from scripts. Generated C# is C# 9 and runs in Unity; generated Swift needs no Foundation. Check the
files in and add `--check` to your build, so that a schema change cannot leave stale code behind.
The generated code needs Runtime only. To generate from your own build tool rather than the CLI, use
the Generator package (`GameEventScript.Generator`, Swift `GameEventScriptGenerator`), which your game
does not ship. See [Tools](../../specs/Schemas.md#tools) for the exact shape.

## 14. Mark roots and generate models

> **Since: 0.5.0**

Instead of repeating `--root` in a build script, mark the roots in the schemas. A role belongs to a group, so one set of
files can feed several generations:

```gess
wire(world) schema :World as { tick: :Number integer between 0 and 1000000, bots: :List(:World_Bot) max 64 }
schema :World_Bot as { id: :Number integer between 0 and 255 key, position: :Point(m) { x between 0m and 2km step 1cm, y between 0m and 2km step 1cm } }

model(view) schema :WorldView as { tick: :Number integer, bots: :List(:BotView) }
schema :BotView as { bot: :Number integer key, name: :Text, position: :Point(m) }
```

```bash
ges schema generate *.gess --wire world --language swift --namespace Wire -o Wire.swift
ges schema generate *.gess --model view --language swift --namespace Model -o Model.swift
```

Large sets compile faster and give readable diffs as one file per schema: `-d Generated/Wire` writes
`Wire.World.swift`, `Wire.World_Bot.swift` and a shared `_Wire.swift` into a directory that `generate` owns, and
`--split file` writes one file per `.gess` instead. A manifest `.ges-generated.json` lists the files, so the next run
removes the ones a schema no longer needs and leaves your own files alone; `--check` compares the whole directory.

A schema without a role is generated when a root reaches it. `ges schema check` already rejects a wire root that cannot be
encoded, such as a `:Text` without `max`; roles change no hash. A model is the data your program keeps rather than sends,
such as a client's view of the world: a Swift struct that is `Hashable`, `Sendable` and `Codable`, or a C# class that compares
by value, with no ranges or steps needed. Spatial fields in wire and model code alike are the runtime's `GesPoint` and
`GesVector`, which add, subtract and measure like Points and Vectors in scripts:

```swift
let bot = Model.BotView(bot: 1, name: "Ada", position: GesPoint(x: 10, y: 20))
let target = GesPoint(x: 40, y: 60)
let heading = (target - bot.position).normalized // GesVector(x: 0.6, y: 0.8)
```

A program that tests many entities against a set of tags need not hash them. Swift has `GesTagSet` for it, one 64-bit word
instead of the hash table of a `Set`, which takes every generated tag enum of at most 64 tags, here the `:Mount` of
[section 3](#3-use-the-other-field-types):

```swift
let exposed: GesTagSet<Model.Mount> = [.front, .rear]
let hit = exposed.contains(turret.mount)
```

In C#, a `ulong` with the bits `1UL << (int)mount` does the same.

A model and a wire record of the same schema meet in a plain GES value. Generate both with `--values`, and the model
gains `toGesValue()` and `init(gesValue:)` (C# `ToGesValue()` and `FromGesValue(value)`), which read and write the same Record as the
wire record's `toGesValue()` and `read(gesValue:)`:

```swift
let wire = Wire.Panel_Report()
try wire.read(gesValue: report.toGesValue())             // fails like a write for a text above its max
let copy = try Model.Panel_Report(gesValue: wire.toGesValue())
```

That Record holds the computed fields. A model's `toStoredValue()` (C# `ToStoredValue()`) leaves them out at every depth:
it is the value a handle resolver answers, a writable source commits and a store puts, because the host computes those
fields itself. A resolver may also answer the model itself, which the host keeps without checking it:

```swift
try call.setState(unit, version: .integer(revision))   // C#: call.SetState(unit, GesValue.GesInteger(revision))
```

Libraries handle the models of any schema through the Runtime's protocols. `GesModel` (C# `IGesModel`) is a schema model
with values, `GesMessageModel` (C# `IGesMessageModel`) the model of a [message](#17-carry-values-with-every-message-of-a-set). It knows
its message's name, so a registry of handlers needs only the type:

```swift
struct Registry {
    var handlers: [String: (GameEventScriptMessage) throws -> Void] = [:]

    mutating func on<Message: GesMessageModel>(_: Message.Type, _ handle: @escaping (Message) throws -> Void) {
        handlers[Message.messageName] = { message in try handle(try Message(message: message)) }
    }
}

registry.on(Model.MoveTo.self) { move in fly(to: move.target) }
```

A C# interface cannot require a static method here, so C# code passes the reader that every model declares:

```csharp
public void On<TModel>(GesMessageModelReader<TModel> reader, Action<TModel> handle) where TModel : IGesMessageModel
    => _handlers.Add(reader.MessageName, message => handle(reader.Read(message)));

registry.On(Model.MoveTo.ModelReader, move => FlyTo(move.Target));
```

`GesModelReader<TModel>` (Swift `init(gesValue:)`) does the same for schema models. Where generic code compares models, it
asks for `GesModel & Equatable` (C# `where TModel : IGesModel, IEquatable<TModel>`), which every generated model meets.

See [Model answers](../../specs/HostRuntime.md#model-answers), [Roles](../../specs/Schemas.md#roles),
[Model types](../../specs/Schemas.md#model-types) and [Generic code over models](../../specs/Schemas.md#generic-code-over-models).

## 15. Pack dense data into words

> **Since: 0.5.0**

A map of millions of points needs neither a class per point nor a GES value per point. Mark a schema of small fixed-width
fields `packed`, and generated code holds each record as one machine word:

```gess
wire(map) model(map) packed schema :MapPoint as {
  height: :Number integer between 0 and 4095
  surface: :Number integer between 0 and 15
  wear: :Number integer between 0 and 15
  flags: :Flags(#impassable, #blocksLineOfSight, #indestructible, #reserved)
}

wire(map) model(map) schema :MapTrack as { points: :List(:MapPoint) max 1000000 }
```

The fields take 12 + 4 + 4 + 4 = 24 bits, so `MapPoint` is a 32-bit word; `packed(64)` would ask for a wider one. Only
integers and stepped numbers with fixed ranges, Booleans, closed Tags, Flags and other packed schemas fit; `ges schema check`
names any other field. The word is exactly the record's wire encoding, so the word's bytes are what the wire carries.

Generate the models first and point the wire code at them, so both share `MapPoint` and convert directly:

```bash
ges schema generate map.gess --model map --language swift --namespace Model -o Model.swift
ges schema generate map.gess --wire map --language swift --namespace Wire --models Model -o Wire.swift
```

```swift
var point = Model.MapPoint(height: 812, surface: 3, wear: 0, flags: [.impassable])
point.wear = 2                                      // a precondition checks the range
let track = Model.MapTrack(points: Array(repeating: point, count: 1_000_000))

let wire = Wire.MapTrack()
wire.read(model: track)                             // shares the array of words
let bytes = try wire.encoded()                      // about 4 MB, a word at a time
let copy = Model.MapTrack(wire: wire)
```

In C# the same is `wire.CopyFrom(track)`, `wire.ToBytes()` and `wire.ToModel()`. Swift declares each namespace component
as an enum, so generations of one target that share a leading component declare it once: wire code with `--models`
extends the components it shares with the models (`--namespace Game.Wire --models Game.Model` writes
`extension Game { enum Wire {} }` and then `extension Game.Wire { … }`), and `--extend-namespace Game` makes any other generation extend `Game`, such as a
second group in `Game.Panels`. C# merges namespaces and needs neither. Avoid `toGesValue()` on such records: it
builds one GES value per point. Scripts and `.gesd` documents see a packed record as an ordinary Record.

See [Packed schemas](../../specs/Schemas.md#packed-schemas) and
[Packed records and models](../../specs/Schemas.md#packed-records-and-models).

## 16. Give message arguments defaults

> **Since: 0.7.0**

A script often sends only the arguments that matter. An argument with `default` may be left out of a message before
it is typed:

```gess
tags :FireMode as (#aimed, #snap)
wire(combat) message Fire(count: :Number integer between 1 and 1024 default 1, mode: :FireMode default #aimed, loud: :Boolean default false)
```

A default is a literal: a number in the argument's unit, range and step, `true` or `false`, a tag of the set, a text
such as `"hi"` within the argument's `max`, or `[]` and `[:]` for a List or a Map. The wire still carries every argument, so a default costs no bits and decoding stays
strict. The default belongs to the hash, so both sides fill in alike.

The *lenient read* fills in: it takes a message such as `Fire(mode: #snap)`, whose labels must keep their declared
order, and gives `Fire(count: 1, mode: #snap, loud: false)`. An optional argument left out becomes `nothing`, and a
left-out argument without a default is `wire.missingField`. Use it where a script's message enters your code, never
in a decoder:

```csharp
var complete = GesSchemaValues.CompleteMessage(schemas.Schema("Fire"), message);
fire.ReadMessageLenient(message); // generated with --values
```

Swift spells them `GesSchemaValues.completeMessage(_:_:)` and `read(lenientMessage:)`. Generated initializers take the
defaults too: Swift `Fire(count: Int64 = 1, mode: FireMode = .aimed, loud: Bool = false)`, and C# where the defaulted
arguments come last. A script's own `emit Fire(mode: #snap)` stays as written; the compiler fills nothing in. See
[Argument defaults](../../specs/Schemas.md#argument-defaults) and [Lenient read](../../specs/Schemas.md#lenient-read).

> **Since: Unreleased** — message check

The lenient read checks labels, and a model checks kinds, but neither checks a range: a model holds `Fire(count: 5000)`. A host that
takes scripts' messages into models asks the *message check* first. It takes the message as the script sent it and lists all that
does not fit at once:

```csharp
foreach (var issue in GesSchemaValues.CheckMessage(schemas.Schema("Fire"), message))
    Console.Error.WriteLine($"{issue.Place}: {issue.Detail} ({issue.Code})"); // count: between 1 and 1024 (wire.outOfRange)
```

An empty list means that the message fits. `Place` leads into Records and Lists, such as `entries[3].level`. Swift spells it
`GesSchemaValues.checkMessage(_:_:parameters:)`. See [Message check](../../specs/Schemas.md#message-check).

## 17. Carry values with every message of a set

> **Since: 0.7.0**

A [message set](#7-choose-between-messages-with-a-message-set) may take parameters, values that go along with
whichever message it carries, such as the drones a command is for:

```gess
schema :DroneId as { id: :Number integer between 0 and 4095 }
message MoveTo(target: :Point(m) { x between 0m and 2000m step 0.1m, y between 0m and 2000m step 0.1m })
message Hold(until: :Quantity(s) between 0s and 600s step 1s default 0s)

wire(drones) model(drones) messages DroneCommands(ids: :List(:DroneId) max 64 default []) as (MoveTo, Hold)
```

Parameters follow the rules of message arguments, defaults and the lenient read included. The set writes them first,
then the index and the message. As a value, such a set is a message of its own, with the parameters and the argument
`message`: `DroneCommands(ids: [[id: 3]], message: MoveTo(target: :Point(4m, 2m)))`. Generated wire code holds the
parameters next to the selected member, as C# `commands.Ids`.

`model(drones)` on the set generates its model: a value type with the parameters and a `Case` for the carried message,
and a model type for each message. They convert to and from GES messages, for a server that hands a script's command
on:

```swift
let command = Model.DroneCommands(ids: [Model.DroneId(id: 3)], .moveTo(Model.MoveTo(target: GesPoint(x: 40, y: 60))))
let message = command.toMessage()
let copy = try Model.DroneCommands(lenientMessage: message)   // also init(message:)
```

C# writes `new DroneCommands(new DroneCommands.Case.MoveTo(new MoveTo(point)), ids)`, `ToMessage()`, `FromMessage` and
`FromMessageLenient`. Two model sets that share messages convert their cases into each other where the case fits.

A message may share its name with a schema, such as a command `Shield` beside the component `:Shield`. Generated wire
and model code declare both in one namespace, so `--message-suffix Message` (`GesSchemaGenerateOptions.MessageSuffix`,
Swift `messageSuffix`) names the message type `ShieldMessage`; scripts still send `Shield`. Hashes, documents, GES
messages and bytes keep the declared name, so both sides may choose different suffixes. Wire code with `--models` names
the model messages with its own suffix, so generate those models with the same one:

```bash
ges schema generate drones.gess --wire drones --language csharp --namespace Game.Net --message-suffix Message -o Drones.g.cs
ges schema generate drones.gess --model commands --language csharp --namespace Game.Commands --message-suffix Message -o Commands.g.cs
```

See [Set parameters](../../specs/Schemas.md#set-parameters), [Model message sets](../../specs/Schemas.md#model-message-sets)
and [Message type names](../../specs/Schemas.md#message-type-names).

## 18. Fixed lists, empty defaults and free data

> **Since: 0.7.0**

```gess
model(units) schema :Vehicle as {
  name: :Text
  wheels: :List(:Number between 0 and 1 step 0.01) exactly 4 default 1
  crew: :List(:Text max 16) max 8 default []
  settings: :Map default [:]
  script: :List default []
}
```

- `:List(T) exactly 4` always holds four elements and is sent without a count. Its `default` is the element that fills
  it: a left-out `wheels` is four times `1`, and a shorter List is filled at its end. Without a default, a shorter List
  is `wire.tooShort` when encoded and `document.outOfRange` in a document. See
  [Fixed lists](../../specs/Schemas.md#fixed-lists).
- `[]` and `[:]` are the empty defaults of Lists and Maps. Only an empty literal works; `[]` on a Map is
  `schema.invalidDefault`.
- A `:Map`, or a `:List` without an element type, holds free data whose shape the schema leaves open. It has no wire
  encoding, so it belongs to a model, which holds it as the Runtime's immutable `GesDataMap` and `GesDataList`. Reading
  accepts nested Maps, Lists, scalars, Points, Vectors, Records and spatial values, and rejects other external values with
  `wire.typeMismatch`. Swift models that hold free data stay `Hashable`, `Sendable` and `Codable`.

The generated Swift model takes the defaults as arguments, so `Model.Vehicle(name: "Rover")` has four wheels at `1`, an
empty crew and `GesDataMap.empty` settings. See [Model types](../../specs/Schemas.md#model-types).

## 19. Name host objects with handles

> **Since: 0.7.0**

A schema source also declares *handle types*: references to objects the host owns, such as a drone in the
simulation, together with the schema of their state:

```gess
schema :DroneState as {
  x: :Quantity(m) between -200m and 200m step 5cm
  y: :Quantity(m) between -200m and 200m step 5cm
}

handle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision conflicts keep

wire schema :Sighting as { drone: @Drone, seen: :List(@Drone~) max 16 }
```

A field of type `@Drone` sends only the id, `@Drone~` also the version. Generated code holds them as `DroneHandle`.
After `versioned by`, the owner may name a change policy: `conflicts reject` is the default, `conflicts keep` parks
conflicting change requests for later, and `without overwrite` refuses changes that may undo another writer's change.
A type `keyed by` a root may end with `on remove cascade`, `on remove restrict` or `on remove keep`, which says [what
happens to its entries](Stores.md#say-what-a-removed-root-does-to-its-entries) when the root is removed.
Neither policy is part of the hash. How scripts read handles and how a host answers them is the subject of
[Refer to host objects with handles](Handles.md); [Handles](../../specs/Schemas.md#handles) lists every form.

## 20. Show only part of a state with projections

> **Since: 0.7.0**

A projection selects fields of another schema, for a party that needs only part of an object, such as a unit list that
shows names and icons:

```gess
schema :Presentation as { icon: :Text max 64, color: :Text max 16 optional }

model(units) schema :Composition as {
  name: :Text max 64
  kinds: :List(:Text max 16) max 8
  mass: :Quantity(kg) between 0kg and 100000kg
  presentation: :Presentation
}

handle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)

model(units) projection :UnitDisplay of :Composition as { name, kinds, icon: presentation.icon }
model(units) projection :UnitLabel of :UnitDisplay as { name }
```

`name` takes a field as it is; `icon: presentation.icon` takes a field from inside a Record under a new name. A
projection is a schema everywhere else: `:UnitDisplay` encodes and hashes exactly like a schema with these three fields.
A script reads `@Unit(:UnitDisplay)` and can see only those fields, and a projection of a projection narrows further.

A projection with `where` holds only the entries that pass a rule, written like a computed field:

```gess
model(heat) schema :HeatState as {
  temperature: :Quantity(K) between 0K and 2000K step 1K
  limit: :Quantity(K) between 0K and 2000K step 1K
  label: :Text max 32 optional
  hot: :Boolean computed by temperature > limit
}

model(heat) projection :Overheating of :HeatState as { temperature, limit } where temperature > limit
projection :Hot of :HeatState where hot
```

Without `as { ... }` it takes every stored field. The rule belongs to the hash, since two rules hold different entries.

Generated models convert to a projection from each schema it narrows: Swift `UnitDisplay(composition)`, C#
`UnitDisplay.From(composition)`. The model of a filtered projection's source tests the rule, as C#
`heat.MatchesOverheating` and `heat.MatchesHot` (Swift `matchesOverheating`, `matchesHot`). With `--stores`, model
generation also writes a typed `UnitStore` that reads [store files](../../specs/Documents.md#stores) of `@Unit`, keeps one index per
projection and answers scripts as their resolver:

```bash
ges schema generate units.gess --model units --stores --language swift --namespace Model -o Units.swift
```

```swift
let units = try Model.UnitStore.read(roots: [GesStoreRoot(name: "content", path: "Units.gesd")], files: files)
let display = units["scout"].map { Model.UnitDisplay($0.value) }
let shown = units.index(Model.UnitDisplay.self)     // handles with the versions of :UnitDisplay
```

Writing is symmetric to reading. A model generated with `--documents` (which `--stores` includes) prints the document
its `init(document:)` reads back, and a typed store is created from typed entries and prints the store document its
`read` reads back. Several typed stores print as one document through their untyped `store`:

```swift
let tower = try Model.Unit(document: text)
let saved = try tower.document()                    // ":Schema(:Unit)\n..."
let edited = try Model.UnitStore(entries: [(handle: Model.UnitHandle(uncheckedId: "ruin.radarTower"), state: tower)])
let file = try edited.text()                        // ":Store(@Unit)\n..."
let both = try GesStore.text([hulls.store, edited.store])
```

C# names them `tower.ToDocument()`, `UnitStore.Create([(handle, tower)])`, `edited.Print()` and
`GesStore.Print([hulls.Store, edited.Store])`.

See [Projections](../../specs/Schemas.md#projections),
[Filtered projections](../../specs/Schemas.md#filtered-projections) and
[Model stores](../../specs/Schemas.md#model-stores).

## 21. Declare what extensions offer

> **Since: Unreleased**

A script calls functions that your game adds, such as `:navigation.bearing(from: a, to: b)`
([Extensions](../../specs/Language.md#extensions)). An `extension` block writes down which functions there are, what they take
and what they give, beside the types they use:

```gess
schema :Nav_Mark as { name: :Text, position: :Point(m) }

extension :navigation {
  function bearing(from: :Point(m), to: :Point(m)) → :Quantity(°) optional
  function marks(near: :Point(m)) → :List(:Nav_Mark)
  function log(_ text: :Text) → :Nothing
  predicate reachable(_ target: :Point(m))
}
```

`optional` marks a value that may be `nothing`, `_` an argument without a label, and `:Nothing` a function that gives no
value. Limits such as `max 32` stay out; put them into a named type when they matter to a reader.

The block is a description. `ges schema check` finds mistakes in it, `ges schema format` prints it, and your code reads it:

```csharp
foreach (var extension in schemas.Extensions)
    Console.WriteLine($"{extension.Reference.SignatureId}, {extension.Arguments.Count} arguments");
```

Swift reads `schemas.extensions` in the same way. A script [imports](Language.md#import-from-schemas) the namespace, or the
host imports it for every script; a call that no block declares does not compile. The types of arguments are not checked. Schema hashes and bytes stay the same with or without it. Code generated with values, documents or `--schemas` carries its source texts, so keep
declarations that a client should not ship in a file of their own.

Nothing keeps the block and your game in step by itself, so let a test compare them. `CheckExtensions` lists what a schema
declares and the registry lacks, and what the registry offers and no schema declares. Here someone renamed a function:

```csharp
using System;
using GameEventScript.Api;
using GameEventScript.CSharpBridge;

var schemas = GesSchemaSet.Parse("""
    extension :race {
      function time() → :Quantity(s)
      function lap(_ number: :Number integer) → :Quantity(s) optional
    }
    """);
var registry = GesBridgeExtensionRegistry.Create(typeof(RaceFunctions));

foreach (var issue in schemas.CheckExtensions(registry, "race"))
    Console.WriteLine($"{issue.Kind}: {issue.Reference.SignatureId}");

[GesExtension("race")]
static class RaceFunctions
{
    [GesFunction("time", GesQuantityUnit.UnitSecond)]
    public static double Time() => 12.5;

    [GesFunction("lapTime", GesQuantityUnit.UnitSecond)]
    public static double? LapTime([GesParam("_", GesBytecodeTypeKind.Float)] long number) => number == 1 ? 12.5 : null;
}
```

```swift
import GameEventScriptRuntime
import GameEventScriptSwiftBridge

let schemas = try GesSchemaSet(parsing: """
    extension :race {
      function time() → :Quantity(s)
      function lap(_ number: :Number integer) → :Quantity(s) optional
    }
    """)
let registry = try GesBridgeExtensionRegistry([
    GesBridgeExtension(namespace: "race", name: "time") { $0.setFloat(12.5, unit: .second) },
    GesBridgeExtension(namespace: "race", name: "lapTime", parameters: ["_"]) { $0.setFloat(12.5, unit: .second) }
])

for issue in try schemas.checkExtensions(registry, namespaces: ["race"]) {
    print("\(issue.kind): \(issue.reference.signatureID)")
}
```

```text
Missing: race.lap(_)
Undeclared: race.lapTime(_)
```

Swift prints the kinds in lowercase. In a test, assert that the list is empty. Name the namespaces this registry is responsible
for, or none for all that the schemas declare. The check compares names and labels, not types, and a registry you wrote yourself
shows undeclared functions only if it implements `References` (Swift `references`).

Your game may also add types of its own, whose values it makes itself. An `external` block writes down their fields and how a script
makes one, and extensions can then name them:

```gess
external :Route as {
  length: :Quantity(m)
  stops: :List(:Point(m))
  constructor (stops)
}

extension :navigation {
  function route(from: :Point(m), to: :Point(m)) → :Route optional
  function middle(_ a: :Point(unit), _ b: :Point(unit)) → :Point(unit)
}
```

An argument of a constructor names a field and has its type. `unit` stands for any one unit: `middle` of two points in metres gives a
point in metres. A schema or message cannot have a field of an external type, because its values have no encoding.

`CheckExternalTypes` compares these declarations with the registry of your types, their fields, constructors, kinds and units:

```csharp
var types = GesBridgeExternalTypeRegistry.Create(typeof(Route));
foreach (var issue in schemas.CheckExternalTypes(types, "Route"))
    Console.WriteLine($"{issue.Kind}: {issue.Constructor?.SignatureId ?? issue.TypeName} {issue.FieldName}");
```

```swift
let types = try GesBridgeExternalTypeRegistry([Route.createGesType().binding])
for issue in try schemas.checkExternalTypes(types, types: ["Route"]) {
    print("\(issue.kind): \(issue.constructor?.signatureID ?? issue.typeName) \(issue.fieldName)")
}
```

Scripts import such a type by its name or module, and the compiler then knows its fields and constructors:

```ges
import :Route
import :navigation

on Go(start, goal) {
    let route be :navigation.route(from: start, to: goal)
    emit Planned(length: route.length)
}
```

GES itself declares its shapes and host functions this way. `import ges.geometry` brings `:Box`, `:Poly`, `:Disc` and `:geometry.*`, and
`import ges.host` brings `:host.now()` and `:host.storage()`; neither needs a schema. Print the declarations with
`ges schema builtin ges.geometry`.

An [`imports` block](../../specs/Schemas.md#sets-of-imports) names what your scripts get and may import, once for the game, its tools and the build:
see [Import from schemas](Language.md#import-from-schemas).

See [Extensions](../../specs/Schemas.md#extensions), [External types](../../specs/Schemas.md#external-types) and the
[registry check](../../specs/PublicApi.md#registry-check).

## 22. Let content add fields

> **Since: Unreleased**

A game's contract names the components it knows. Content that brings a new one, such as a repair kit, would have to change the
contract. If the contract writes `open`, another source can add the field instead:

```gess
// contract.gess
schema :Heat as { limit: :Number integer between 0 and 100 }
open schema :Components as { heat: :Heat optional }
schema :Composition as { name: :Text max 32, components: :Components }
handle @Composition of :Composition with id :Text max 64 versioned by hash(#ges)

// repair.gess, a second file
schema :RepairKit as { charges: :Number integer between 0 and 9 }
extend schema :Components with { repairKit: :RepairKit optional }
```

Read both sources as one set, or put the second on top of the set the game already has:

```csharp
var content = GesSchemaSet.Extend(contract, new GesSchemaSource("repair.gess", text));
```

```swift
let content = try GesSchemaSet(extending: contract, sources: [GesSchemaSource(name: "repair.gess", text: text)])
```

Documents and scripts now use `components.repairKit` like any other field. Added fields are always `optional`, so everything written
before stays valid. No hash of the contract changes: a script compiled with the repair kit loads in a host that knows
only the contract, where the field reads as `nothing`, and an entry without a repair kit keeps its version.

One thing stays with the contract: a schema with added fields has no bytes on the wire, so send a handle or a projection of
declared fields, not the state itself. A tool that wants to know whether two sets add the same compares `ExtensionHash` (Swift
`extensionHash`).

Models generated from the contract keep what they do not know. The model of an open schema has a member `AddedFields` (Swift
`addedFields`), and documents and stores that reach one take the set to read with. A server reads its content with the extended set
and finds each new component where it stands:

```swift
let store = try CompositionStore.read(roots: roots, files: files, schemas: content)
for entry in store.entries {
    if let kit = entry.value.components.addedFields.get("repairKit") { register(kit, for: entry.handle) }
}
// The host needs the handle type of that set, too: the contract's own refuses a state with added fields.
builder.withHandleResolver(store, for: store.store.type)
```

`kit` is a Record of `:RepairKit`, checked and with its defaults, which a script can take as it is. A loadout editor gets the document and
the content's schemas as text, changes the model and writes a document that the server accepts:

```csharp
var content = GesSchemaSet.Extend(contract, schemaSources);
var composition = Composition.FromDocument(text, content);
composition.Components.Heat = new Heat(60);
var changed = composition.ToDocument(schemas: content);
```

Without the set, reading and writing such a document fail; no field is lost silently. The same holds for wire records, which refuse a model with
added fields.

See [Added fields](../../specs/Schemas.md#added-fields) and [Models of open schemas](../../specs/Schemas.md#models-of-open-schemas).

## What schemas leave to you

Deciding which objects a client receives belongs to your game. Transport, channels and splitting
large data are the job of [GES network](Network.md), which carries schema records between a client
and a server. [Extension points](../../specs/Schemas.md#extension-points) names where each layer attaches.
