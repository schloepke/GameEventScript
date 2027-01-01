<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Learn Game Event Script

Write a rule, send it a message, and let your application handle the result.
Game Event Script (GES) is designed for this event-driven workflow: scripts
describe decisions, while your C# or Swift application owns the game world.

This guide follows the current development checkout. Features marked
**Unreleased** require a build from that checkout until the next package release.
The [changelog](../../CHANGELOG.md) identifies changes since the last release.

## Run your first script

Install one CLI from a repository checkout. The C# installer needs the repository's
.NET SDK and the .NET 8 runtime; the Swift installer needs Swift 6.1 or newer.
These commands build and install the tool locally. For NuGet tool installation
(since 0.3.0) and standalone downloads, see [CLI installation](distribution/Tools.md).
The CLI is not a SwiftPM library product.

```sh
# Choose one, from the repository root:
./scripts/install-csharp-tool.sh
./scripts/install-swift-tool.sh
```

Save the following as `damage.ges`:

```ges
module tutorial.damage

function damage(base, bonus) be base + bonus

on Main(args) {
    emit Hit(amount: damage(base: 30, bonus: 12))
}

on Hit(amount) {
    emit ConsoleOut("Damage: ", amount)
}
```

Run it using the tool you installed:

```sh
dotnet ges run damage.ges
# Or:
ges run damage.ges
```

The script prints `Damage: 42`. The CLI also reports execution status on stderr;
add `--quiet` to hide the success summary.

The CLI sends `Main(args)` once. That handler enqueues `Hit(amount)`. When the
current message finishes, the host delivers `Hit` and eventually delivers
`ConsoleOut` to the CLI. An `emit` queues work; it is not a synchronous call to
another handler. `ConsoleOut` is supplied by the CLI, not built into the language.

An embedded application chooses its own starting message and native handlers.
Continue with [C#](CSharp.md) or [Swift](Swift.md) to run the same kind of flow
inside your product.

## Names and message arguments

Messages and types start with uppercase letters: `Hit`, `:Number`. Local names,
functions and tags start with lowercase letters: `amount`, `damage`, `#critical`.
A `module` name such as `tutorial.damage` identifies the program; it does not
create a namespace.

> **Since: 0.5.0** — underscores in message and type names

Message and type names can group related names with single underscores:
`Unit_Fire`, `:Unit_Weapon_Sniper`. Each part starts with an uppercase letter, so
write `:Unit_Type1` instead of `:Unit_1`. The underscore belongs to the name and
forms no hierarchy: a `:Unit_Weapon` is no `:Unit`.

Argument labels are part of a message or function's signature:

```ges
function damage(base, bonus) be base + bonus
function double(_ value) be value + value

on Main(args) {
    emit ConsoleOut(damage(base: 30, bonus: 12))
    emit ConsoleOut(double(21))
}
```

`damage(base: 30, bonus: 12)` matches `damage(base, bonus)`. `double(21)` is
positional because `_ value` declares an unlabeled argument. Keep named argument
order consistent: labels and their order participate in signature matching.

> **Since: Unreleased** — function blocks

A function or predicate that needs more than one expression takes a block and ends with `return`:

```ges
function rank(points, bonus) {
    let total be points + bonus
    if total > 90 { return "gold" }
    if total > 50 { return "silver" }
    return "bronze"
}

function firstOver(items, limit) {
    for item in items {
        if item > limit return item
    }
}

on Main(args) {
    emit ConsoleOut(rank(points: 80, bonus: 15), " ", firstOver(items: [3, 8, 9], limit: 5))
}
```

This prints `gold 8`. A `return` leaves every loop at once; `return` alone, or a body that reaches its end, gives `nothing`,
as `firstOver` does when no item is over the limit. Functions, predicates and the fields of a record only compute: `emit`,
`publish`, `cancel`, `subscribe` and `transaction` in them are errors (`validate.functionEffect`). Let the function return
what it found and send or store it in the handler. The [specification](../../specs/Language.md#functions-and-predicates) has
all rules.

> **Since: Unreleased** — failures

A function that cannot give a result can say why. `fail` ends it with a failure, a `nothing` that carries a reason and, if
you like, details. `try` asks for that reason:

```ges
function weaponOf(kind) {
    return #laser when kind is #scout, otherwise fail #unarmed with [kind: kind]
}

on Main(args) {
    let kind be #civil
    try let weapon be weaponOf(kind: kind) on failure as reason, details {
        emit ConsoleOut("no weapon: ", reason, " ", details.kind)
    }
    emit ConsoleOut("armed: ", weapon has value, ", with ", weapon default "bare hands")
}
```

This prints `no weapon: #unarmed #civil` and `armed: false, with bare hands`. Code that does not care about the reason sees a
`nothing` as before, and `=` does not tell failures apart. A failure passes through further operations, so `weaponOf(kind: kind).damage * 2` still
has the reason `#unarmed`. To ask without `try`, use `x is failure`, `failure of x` and `failure details of x`.

GES gives reasons itself where values are there but have no result:

| Reason | Example |
| --- | --- |
| `#invalidText` | `"abc" as :Number`, `parse strict "[1, "` |
| `#invalidCast` | `[1, 2] as :Number` |
| `#invalidMath` | `0 / 0`, `3m + 2s`, `5 mod 0`, `sqrt(-1)` |

What is merely absent, such as a missing key or list element, stays a plain `nothing`.

Typed parameters and record fields keep a failure whatever their type, so `:Note(text: titleOf(x))` with `text: :Text` still knows why there is no
title. Only a cast you write yourself makes a value of it: `titleOf(x) as :Text` is the text `nothing`.

A [transaction](Stores.md) that would write a failure is rejected with `#failedValue`, so an error does not empty a field
unnoticed. Where an empty field is what you want, drop the reason with `default nothing`:
`set unit.weapon to weaponOf(kind: kind) default nothing`. The [specification](../../specs/Language.md#failures) lists how each
operation treats a failure. A [schema](../../specs/Schemas.md#failures) stores and sends a failure where its type says so, as in
`path: :List(:Number) max 8 | :Failure(#noPath, #blocked)`.

> **Since: Unreleased** — exported functions

`export function` is a function for your application instead of for scripts. The application calls it with values and gets its result back,
without a message, and at a cost of well under a microsecond for a small calculation:

```ges
function falloff(_ range) be 1 / (1 + range / 10)

export function damage(base, armor, range) {
    if range > 40 { fail #outOfRange }
    let hit be (base - armor) * falloff(range)
    if hit <= 0 { return 0 }
    emit Hit(damage: hit)
    return hit
}
```

It is no plain function: it may contain everything a handler may, such as `emit`, and what it sends goes out only if it returns without an
error. With a [store](Stores.md) it may change state too: all `transaction` blocks of one call commit together at its end or not at all. No script calls it, not even its own; share code through a plain function, as `falloff` does here. The guides for
[C#](CSharp.md#call-a-function-directly) and [Swift](Swift.md#call-a-function-directly) call this one;
the [specification](../../specs/Language.md#exported-functions) has the rules.

> **Since: 0.5.0** — names in backticks

A name that is also a GES keyword can be written in backticks. `` `length` ``
is the plain name `length`, so it reads a field or binding of that name where
plain `length` would be the intrinsic. Words that already work as argument
labels, such as `length`, `e` or `to`, also name record fields and members
without backticks; any other keyword, such as `record` or `if`, needs them:

```ges
record :Box as {
    length: :Number,
    `record`: :Number,
    half: :Number computed by `length` / 2
}

on Main(args) {
    let box be :Box(length: 8, `record`: 1)
    emit ConsoleOut(box.length, ' ', box.half, ' ', box.`record`)
}
```

## Values and local bindings

Use `let name be expression` to bind a value. Bindings are immutable: compute a
new value instead of assigning to an existing name.

```ges
on Main(args) {
    let base be 100
    let bonus be 20%
    let total be base + bonus
    let label be "Damage: " + (total as :Text)
    emit ConsoleOut(label)
}
```

Common data values include Number, Boolean, Text, Tag, List, Map and `nothing`.
Numbers may carry a unit, such as seconds (`0.2s`), meters (`10m`), degrees
(`90°`), speeds (`3m/s`), forces (`21400N`), frequencies (`20Hz` or `20/s`),
areas (`2m²`), volumes (`0.5m³`), intensities (`0.014W/m²`), levels (`6dB`),
thermal conductance (`3kW/K`), heat capacity (`2kJ/K`), pressures (`101.3kPa`),
densities (`1000kg/m³`), specific energies (`46MJ/kg`) and heat capacities
(`4.18kJ/(kg·K)`), torques (`5N·m`), moments of inertia (`2kg·m²`), angular
accelerations (`90°/s²`), mass flows (`3kg/s`), resistances (`4.7kΩ`),
charges (`2Ah`), data sizes (`512KiB`) and rates (`8Mbit/s`), user-interface
lengths (`12dp`, `1.5em`, `40ch`), impulses (`3N·s`), spring stiffness (`200N/m`),
damping (`15N·s/m`), volume flows (`2L/s`), area densities (`40kg/m²`),
attenuation (`3dB/km`), capacitance (`100µF`), illuminance (`500lx`), luminous
flux (`800lm`), magnetic fields (`50µT`), thermal conductivity
(`0.6W/(m·K)`), energy per area (`2J/cm²`), inductance (`10mH`), radiation
doses (`2mSv`) or range per power (`50m/kW`).
Prefixed spellings like `250ms`, `2km`, `2t`, `1KiB` or `3rpm` are converted to
the base unit, here `0.25s`, `2000m`, `2000kg`, `1024B` and `18°/s`. Write the
unit directly after the number and mind its case: `2T` is two tesla, `2t` two
tonnes, and `5KB` is rejected because it could mean `kB` or `KiB`.
Units follow physics where it is defined: `10m / 2s` is `5m/s`, `2kg * 3m/s²`
is `6N`, `2m * 3m` is `6m²`, `(3m)²` is `9m²`, `1 / 2s` is `0.5Hz` and
`12V / 2A` is `6Ω`; a force times a length stays energy (`2N * 3m` is `6J`),
so a torque comes from a literal or `as :Quantity(N·m)`;
unsupported combinations such as `2N + 3J` give `nothing`.
The complete unit list and derivation table are in the
[language specification](../../specs/Language.md#quantities). A percentage
such as `20%` represents the ratio `0.2`, so `100 * 20%` gives `20`.

Adding a Percentage to a Number applies a relative increase: `base + bonus`
means `base + base * bonus`. The example therefore prints `Damage: 120`, while
`base` remains `100`. Similarly, `100 - 20%` gives `80`. The Percentage type
matters: `100 + 0.2` is ordinary addition and gives `100.2`.

> **Since: 0.7.0** — date and time values

Dates, times and amounts of time have their own types, written as constructors over ISO 8601 text or numbers:

```ges
on Main(args) {
    let due be :Date("2026-12-16")
    let reminder be due - :Duration("P3D")
    let meeting be :Instant(:DateTime(due, :Time("09:30")), offset: "+01:00")
    emit ConsoleOut("Due ", due.iso, ", week ", due.week, ", remind on ", reminder.iso, ", meeting at ", meeting.iso)
}
```

This prints `Due 2026-12-16, week 51, remind on 2026-12-13, meeting at 2026-12-16T08:30Z`. A month added to January 31
gives the last day of February, `:Duration("P1D")` and `:Duration("PT24H")` stay different (a day is a calendar step, 24
hours an exact length), and mixing types that do not fit, such as a Date plus `20s`, gives `nothing`. `emit after
:Duration("PT0.5S") Tick()` waits like `emit after 0.5s Tick()`. The forms, parts and rules are in
[date and time semantics](../../specs/Semantics/Time.md).

There are no global variables. Each handler invocation has fresh local
bindings. State that outlives a handler lives in your application, in the
messages you send, or in an internal store that the program declares itself.

> **Since: 0.7.0** — internal stores and transactions

`handle` declares a store whose entries the host keeps, one record per key, and
a `transaction` block changes it all at once or not at all:

```ges
record :Unit as { hp: :Number clamped between 0 and 100 default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 999

on Hit(id, damage) {
  let result be transaction {
    subtract damage from @Unit(id).hp
  }
  if result.status is #rejected { emit Failed(reason: result.reason) }
  emit Health(hp: @Unit(id).hp)
}
```

Inside the block, verbs such as `set`, `add` and `append` stage changes, and
reads still see the stores as they were before the block. The host then applies
every change or none, and the block cannot send messages. A missing entry reads
as `nothing`. [Keep and change state with stores](Stores.md) walks through
stores, transactions and their host API; the rules are in
[internal stores](../../specs/Language.md#internal-stores) and
[transactions](../../specs/Language.md#transactions).

Native handlers and extensions can perform other game-state changes; their side
effects and persistence are owned by your application. A transaction never
rolls back their external effects. See
[state ownership](../../specs/Language.md#state-ownership).

## Missing values and decisions

An invalid list index or a missing map field yields `nothing`. Check for a value
before relying on it:

```ges
on Main(args) {
    let player be args[0]
    if player has value {
        emit ConsoleOut("Hello, ", player)
    } else {
        emit ConsoleOut("Hello, player")
    }
}
```

Run `ges run greeting.ges --args Ada`, or the corresponding `dotnet ges` command,
after saving this example as `greeting.ges`. All CLI arguments are Text, including
arguments that look like numbers. Convert deliberately with `as :Number`, or use
`parse` when you want literal recognition. Failed Number conversions yield
`nothing`; see [Number semantics](../../specs/Semantics/Numbers.md) for exact rules.

> **Since: 0.5.0** — `parse strict`

`parse` returns unrecognized input unchanged as Text, so `parse "standard"` and
`parse "[1, 2"` are both Text. Use `parse strict` when only complete literals are
acceptable: it yields `nothing` instead, with the reason `#invalidText`, and Text must then be quoted:

```ges
on Main(args) {
    let energy be parse strict args[0] default 100kW
    emit ConsoleOut("Energy: ", energy)
}
```

> **Since: 0.2.0**

Conditional bindings combine a presence check and a local name:

```ges
on Main(args) {
    if let player be args[0]; player is :Text {
        emit ConsoleOut("Hello, ", player)
    } else {
        emit ConsoleOut("No player supplied")
    }
}
```

The checks short-circuit from left to right. `player` is available in subsequent
header checks and in the then branch, but not in the else branch or after the
`if`. This tests presence, not whether the value is truthy: `false` is a value.

## Work with collections

Lists preserve element order. Selectors express filtering, projection and
aggregation without mutable loop variables:

```ges
on Main(args) {
    let scores be [10, 0, 30, 20]
    let positive be scores[:filter score where score > 0]
    let doubled be positive[:select score => score * 2]
    emit ConsoleOut(doubled)
    emit ConsoleOut("Total: ", positive[:sum])
}
```

Use `for item in items { ... }` when each element should produce messages.
Use maps for named data; keys are text, with tag access available as a convenience.
Maps and lists, including nested values, are immutable.

> **Since: 0.2.0**

`[:fold acc be seed, item => expression]` accumulates from an
explicit seed; `[:reduce acc, item => expression]` uses the first element:

```ges
on Main(args) {
    let scores be [10, 30, 20]
    let total be scores[:fold acc be 100, score => acc + score]
    let reduced be scores[:reduce acc, score => acc + score]
    emit ConsoleOut(total, ", ", reduced)
}
```

This prints `160, 60`. An empty fold returns its seed; an empty reduce returns
`nothing`.

### Combine sources and bind components

> **Since: 0.4.0**

Use a Cartesian selector when every item from one source should be combined
with every item from another. Bind the components directly and project the
result into the data you need:

```ges
function deck() be [:cartesian
    ['clubs', 'spades', 'hearts', 'diamonds'],
    ['7', '8', '9', '10', 'J', 'Q', 'K', 'A']
    :select suit, rank => [suit: suit, rank: rank]
]
```

This produces 32 card Maps in suit order, with ranks advancing inside each
suit. `suits[:cartesian ranks][:select suit, rank => ...]` is the same form with
a leading source. Separate brackets and compact `:selector` boundaries are
interchangeable. For three sources, `[:cartesian A, B, C]` supplies three flat
components.

A `for` can bind components without creating a pair List for each iteration:

```ges
on Main(args) {
    for suit, rank in [:cartesian ['clubs', 'hearts'], ['7', 'A']] {
        emit ConsoleOut(suit, " ", rank)
    }
}
```

Binary List multiplication also forms a Cartesian product: `[1, 2] * [3, 4]`
returns `[[1, 3], [1, 4], [2, 3], [2, 4]]`. It materializes the product and stays
left-associative: `A * B * C` produces `[[a, b], c]` items. Selectors are not
automatically rewritten into this binary opcode.

| Selector | Meaning |
| --- | --- |
| `[:cartesian A, B, C]` | Every combination, last source advances fastest |
| `[:lockstep A, B, C]` or `[:zip A, B, C]` | Corresponding items, stops at the shortest source |
| `[:union A, B, C]` | Existing `\|` behavior, applied left to right |
| `[:intersect A, B, C]` | Existing `&` behavior, applied left to right |
| `[:difference A, B, C]` | Existing `-` behavior, applied left to right |

All these forms require at least two sources, including a leading source.
They preserve the language's sequence and type-specific behavior: List union
retains duplicates; Map union merges keys with right-hand overrides. Infix
`A zip B` still produces Maps with `left` and `right` fields; the selector
produces positional Lists.

One binding receives the whole item. Multiple bindings take List positions or
Map values in key order; missing components become `nothing`, excess components
are ignored. A scalar fills only the first binding. Direct Map iteration yields
values; use `:entries` to bind keys too:

```ges
function greetingValues(data) be data[:entries
    :filter key, value where key = 'hello'
    :select key, value => value
]
```

The filter retains each complete entry; the select then projects its value.
The compiler can pass components directly through this pipeline. The same
binding form works in projections such as `:sum key, value => value`, and in
fold/reduce after the accumulator binding.

`items[:foreach item => expression]` evaluates one expression per item and
returns `nothing`. Prefer a `for` body when several statements are needed.
All sources evaluate once, left to right, before the combined operation checks
them. An invalid source combination returns `nothing`, but effects in later
source expressions still run. Ordinary faults and execution limits still stop
execution.
Early terminals such as `:first` stop a fused pipeline, so effects in later
projections are not executed for remaining elements.

Extension names are contiguous: write `:board.cards(...)`, never
`:board . cards(...)`. Whitespace before the argument list remains allowed.

> **Since: Unreleased** — nested namespaces

A larger library may nest its namespaces, as in `:board.discard.top(...)`. The
last name is always the function, so read a field of a result behind
parentheses: `:board.top().id`, not `:board.top.id`.

### Import from schemas

> **Since: Unreleased**

A game describes its messages, handles and extension functions in [schemas](Schemas.md). A script says which of them it uses with
`import`, after `module` and before everything else:

```ges
module ai.carrier

import engine.damage
import :SensorContact, @Target from engine.perception
import inbound DamageEvents leading (drone)
import outbound LocomotionCommands

on Hit(drone, part, damage) {
    if damage > 50 { emit Retreat(drone: drone) }
}
```

- A name without a sigil is a module of the schemas and brings its types, handle types and extensions. `:Name` is a type of the schemas or of the game, `@Name` a handle type, and
  `:navigation.core` an extension namespace.
- Messages need a direction: `inbound` for what the host delivers, `outbound` for what it accepts. `leading (drone)` tells that this host puts
  `drone` before the declared arguments; ask the author of the host.
- Import `@Unit` rather than only a projection such as `:UnitDisplay`. The handle type brings its projections, and it is what tells the host how
  to turn a unit into one.

Every function of the game that a script calls, such as `:navigation.core.distance(a, to: b)`, has to be declared and imported. Otherwise the script
does not compile:

```text
carrier.ges(12,16): error validate.undeclaredExtension: No declaration has the extension :navigation.distance(_, to). The closest is :navigation.core.distance(_, to).
```

GES has two modules of its own, which need no schemas:

```ges
import ges.geometry
import ges.host

on Placed(at) {
    let area be :Disc(center: at, radius: 5m)
    emit Marked(bounds: :geometry.bounds(area), time: :host.now())
}
```

The game has to offer the [geometry library](../../specs/PublicApi.md#geometry-library) to run this; `ges run` does.

Imports hold for all sources that are compiled together. The host may import for every script and limit what scripts import themselves:

```csharp
var program = new GesProgramBuilder()
    .WithSchemas(contract, open: ["engine.damage", "engine.perception", "inbound DamageEvents leading (drone)", "outbound LocomotionCommands"])
    .WithImports("@Target")
    .AddScript(source, "Carrier.ges")
    .Compile();
```

In Swift the calls are `withSchemas(contract, open: [...])` and `withImports("@Target")`; the CLIs take `--schema`, `--open` and `--import`. Nothing else
is needed: scripts and schemas compile without the game, its registries or a host. `ges check` therefore finds a misspelled import in an editor or a
build:

```sh
ges check carrier.ges --schema contract.gess --import '@Target'
```

A [build file](Build.md#check-scripts-against-your-schemas) gives the same lists to all scripts of a step.

When the game, its build and your editor need the same lists, write them once, in a schema:

```gess
module game.scripts

imports CarrierScripts {
  @Target
  open engine.damage
  open engine.perception
  open inbound DamageEvents leading (drone)
  open outbound LocomotionCommands
}
```

Then the name is enough: `.WithSchemas(contract).WithImports("CarrierScripts")`, or `--import CarrierScripts`. What stands behind `open` a script may import
itself; everything else is closed. A set may include another by its name. `ges schema check` tells whether everything in it exists, and so does
`schemas.CheckImportSets()` in a test (Swift `checkImportSets()`). A
script cannot name a set. See [Sets of imports](../../specs/Schemas.md#sets-of-imports).

An `import` in a [store document](Handles.md) is another language: it names a file. See [imports](../../specs/Language.md#imports) for all rules.

### Check the messages

> **Since: Unreleased**

A misspelled message goes nowhere, and nothing fails. Schemas and imports say which messages your game sends and takes, so the compiler finds a
handler nothing reaches and a message nothing takes:

```text
carrier.ges(6,1): warning validate.unreachableHandler: No message reaches the handler Hit(drone, damage). The closest is Hit(drone, part, damage).
carrier.ges(9,11): warning validate.undeliverableSend: Nothing takes the message Turn(bearing). The closest is Turn(angle).
```

- A handler warns when no imported inbound message has its arguments and no message in the script has them. Either it misses an argument, as here, or the
  host delivers the message in another form: then say so in the import, with `partial` or `leading`.
- A send warns when neither a handler of the script nor an imported outbound message takes it. Optional arguments may be left out. A host that takes a
  message with any arguments is imported so: `import outbound ConsoleOut by name`.

A message your game knows but no schema declares gives a warning too. Declare it, `message Turn(angle: :Quantity(rad))`, and import it with its
direction. You choose what a finding is:

| Level | Use it |
| --- | --- |
| `warn` | as it comes: the script compiles, and you see what does not fit |
| `error` | once your schemas declare every message of the game: a script with a finding does not compile. Right for the build, a server that takes scripts of players, and their editor |
| `off` | where nobody declares the messages: a quick try, or the snippets of a test |

| Where | How |
| --- | --- |
| C# | `.WithSchemas(contract).WithImports("CarrierScripts").WithMessageStrictness(GesMessageStrictness.Error)` |
| Swift | `.withSchemas(contract).withImports("CarrierScripts").withMessageStrictness(.error)` |
| CLI | `ges check carrier.ges --schema contract.gess --import CarrierScripts --messages error` |
| [Build file](Build.md#check-scripts-against-your-schemas) | `scripts #carriers, set: contract, files: ['*.ges'], imports: ['CarrierScripts'], messages: #error` |

The level changes no byte of the program. `ges check`, `ges compile` and `ges run` know `Main(args)`,
`ConsoleOut`, `ConsoleErr` and `ErrorCode` by themselves; with `--import`, `check` and `compile` know only what you name, such as `'inbound Main from ges.cli'`.
The [card games](../../examples/card-game/README.md) are a whole example: [one schema](../../examples/card-game/environment/board.gess) declares what
the table and its scripts exchange, and every game compiles with `error`.

A script that uses `parse` or sends a message it got as a value gets no warnings for its handlers, because such a message could be anything; with `error` they are judged, and each such send is a warning. A script that
passes on what it receives keeps them when it first tests what the value is; the compiler then checks each of these messages:

```ges
on Relay(message) {
    if message is Hit(drone, part, damage) or message is Gone(_) { emit message }
}
```

See [message checks](../../specs/Language.md#message-checks) and [guarded sends](../../specs/Language.md#guarded-sends).

## Schedule work and communicate

`emit` delivers locally. `publish` also crosses the configured host publish
boundary. Publishing does not automatically provide networking: your embedding
supplies the sink and decides how messages reach other hosts.

> **Since: 0.2.0**

Use a time quantity to delay a message:

```ges
on Main(args) {
    emit after 0.2s Ready()
}

on Ready() {
    emit ConsoleOut("Ready")
}
```

The CLI waits for delayed work in batch mode. Embedded hosts remain synchronous:
your application's event loop or optional bridge runner resumes processing when
work becomes due. `emit after 10 Ready()` is invalid because `10` has no time unit.

> **Since: 0.7.0** — named timers

Name a delayed send to replace or cancel it later: `emit after 30s named 'timeout' GiveUp()`
schedules a timeout, and sending it again with the same name restarts it.
`emit every 1s named 'beat' Heartbeat()` repeats until `cancel 'beat'` stops it;
`cancel named` stops all named timers of the program and `cancel all` also its
unnamed delayed sends. See [named timers](../../specs/Language.md#named-timers-and-heartbeats).

> **Since: 0.7.0** — deferred sends

A deferred send waits for a store event instead of a time:
`emit on change of @Unit(id) Redraw(unit: @Unit(id))` sends `Redraw` after the
handler whose transaction changed that entry. `creation` and `removal` watch
other events, `success`, `failure`, `conflict` and `result` watch the outcome
of a transaction, and `every … named` repeats until `cancel`. See
[react to changes](Stores.md#react-to-changes) and
[deferred sends](../../specs/Language.md#deferred-sends).

## Explore and debug

```sh
ges check damage.ges
ges compile damage.ges -o artifacts/damage.gesb
ges dump artifacts/damage.gesb
ges run --interactive --color
```

Use `dotnet ges` instead of `ges` with the C# tool. In the interactive console,
`:help` lists commands, `:load damage.ges` adds a program, and `emit Main(args: [])`
sends its starting message. `:handler` lists registered handlers; `:source` and
`:dump` inspect a selected module. Ctrl+N inserts a newline; Enter submits input.
Temporary input bindings do not persist between submissions.

> **Since: 0.5.0** — GES documents and schemas

Data can live outside scripts. [GES documents](../../specs/Documents.md)
(`.gesd`) use the same literal syntax for configuration and content, and
[GES schemas](../../specs/Schemas.md) (`.gess`) describe their structure and a compact binary
encoding. `ges document check` and `ges schema check` verify these files.

For exact syntax, read the [language reference](../../specs/Language.md).
For message ordering, initialization, limits and timing, read the
[host runtime contract](../../specs/HostRuntime.md). The
[CLI guide](../../implementation/csharp/GameEventScript.Tool/README.md) covers
commands and terminal behavior in full.

### Numeric sums and averages

`values[:sum]` and `values[:average]` aggregate numbers, quantities with compatible
units, percentages, Boolean (0/1), and Dice (sum of rolls), matching `is numeric`.
They do not parse text or concatenate lists or strings. A nonnumeric projected value makes the result
`nothing`, including when it is the only element. Later projections still run.
Empty input gives `0` for sum and `nothing` for average.

```ges
[1m, 2m][:sum]                         // 3m
[1m, 2m][:average]                     // 1.5m
['a', 'b'][:sum]                       // nothing
['a', 'b'][:fold text be '', x => text + x] // 'ab'
```
