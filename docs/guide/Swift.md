<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Embed GES in Swift

This walkthrough runs a script and receives its output in a Swift closure. It
uses the same program and message flow as the [C# guide](CSharp.md), so the two
examples can be compared directly.

This guide tracks the development checkout. Match the package tag to the
documentation for your release. Binding macros require 0.2.0 or newer;
versioned changes are listed in the [changelog](../../CHANGELOG.md).

## Add the package

Use Swift 6.1 or newer. In Xcode, choose **File → Add Package Dependencies** and
enter `https://github.com/schloepke/GameEventScript.git`. This is a package
dependency URL, not a package collection URL.

Select a published tag and add `GameEventScriptRuntime`,
`GameEventScriptCompiler` and `GameEventScriptSwiftBridge` to your target.
`GameEventScriptSyntax` is optional for editors and terminal displays, and
`GameEventScriptGenerator` (since 0.5.0) for build tools that generate typed
schema code; a game does not ship it.

For a command-line SwiftPM project, create this `Package.swift` and replace
`<release-version>` with a real [release](https://github.com/schloepke/GameEventScript/releases)
such as `0.1.0`. Features added after that tag require a newer release or a local
checkout dependency.

```swift
// swift-tools-version: 6.1
import PackageDescription

let package = Package(
    name: "GesExample",
    platforms: [.macOS("10.15")],
    dependencies: [
        .package(url: "https://github.com/schloepke/GameEventScript.git", exact: "<release-version>")
    ],
    targets: [
        .executableTarget(name: "GesExample", dependencies: [
            .product(name: "GameEventScriptRuntime", package: "GameEventScript"),
            .product(name: "GameEventScriptCompiler", package: "GameEventScript"),
            .product(name: "GameEventScriptSwiftBridge", package: "GameEventScript")
        ])
    ]
)
```

The root package declares macOS 10.15 for its SwiftSyntax build dependency and iOS 13, tvOS 13 and watchOS 6 for the Swift
Concurrency of NetworkSockets. These are deployment minimums, not a restriction to Apple
platforms; platform acceptance is recorded in the
[implementation guide](../../implementation/swift/README.md).

## Compile and execute a rule

Save this as `Sources/GesExample/main.swift`:

```swift
import GameEventScriptRuntime
import GameEventScriptCompiler
import GameEventScriptSwiftBridge

let program = try GesProgramBuilder()
    .addScript("""
        module tutorial.damage
        function damage(base, bonus) be base + bonus
        on Calculate(base, bonus) {
            emit Done(value: damage(base: base, bonus: bonus))
        }
        """, sourceName: "damage.ges")
    .compile()

let host = try GameEventScriptHost.makeBuilder()
    .withRandomSeed(123)
    .build()

let done = try GesMessageSignature(name: "Done", parameters: ["value"])
let output = try host.subscribe(done) { message, _ in
    print(try Int.fromGesValue(message.arguments[0]))
}
let instance = try host.load(program)

guard try host.start().state == .ready else {
    fatalError("Host startup failed.")
}

try host.receive(GameEventScriptMessage(name: "Calculate", nativeArguments: [
    ("base", 30),
    ("bonus", 12),
]))

let result = try host.runToCompletion()
guard result.state == .completed else {
    fatalError("Execution stopped: \(result.state)")
}

instance.detach()
output.unsubscribe()
```

Run `swift run GesExample`. The closure prints `42`. In an application, place the
code in a throwing function on the host's serial execution path. The
`fatalError` calls make failures visible in this small example; production code
should present or record structured diagnostics instead of terminating the app.

The compiler accepts source text. The host loads the resulting immutable program,
starts the initial group, and queues an external message. `runToCompletion()`
performs dispatch; `receive` alone does not run the script. Argument labels and
their order must match `Calculate(base, bonus)`.

## Declare the messages of your game

> **Since: Unreleased**

The compiler cannot know that your application sends `Calculate` and takes `Done`, so it puts a warning for each into `warnings` of the builder. Say so in a
[schema](Schemas.md#6-describe-messages), `contract.gess`, whose text is `contract` here:

```gess
module tutorial.contract

message Calculate(base: :Number, bonus: :Number)
message Done(value: :Number)
```

Then import them with their direction, `inbound` for what the script receives:

```swift
let program = try GesProgramBuilder()
    .withSchemas(GesSchemaSet(parsing: contract))
    .withImports("inbound Calculate", "outbound Done")
    .withMessageStrictness(.error)
    .addScript(source, sourceName: "damage.ges")
    .compile()
```

Now `emit Doen(value: 1)` or a handler `on Calculate(base)` does not compile, where it would run and do nothing. Without `withMessageStrictness` both are
warnings. [Check the messages](Language.md#check-the-messages) tells when to use which level, also in the CLI and build files.

## Use the host lifecycle deliberately

Load all initial programs and register native handlers before calling `start()`.
Initializations run in load order without ordinary message dispatch, and the
host becomes ready only when the entire initial group succeeds.

Loading into a ready host instead queues per-instance initialization. The
instance's `startResult` is absent while pending. Pump the host and inspect that
result before relying on the new program being ready. Failed initialization
removes the affected instance and cancels its captured deliveries.

Retain handles when you need to detach a program or unsubscribe a callback.
Letting a handle leave scope does not automatically remove its registration.
Ordinary detach preserves already captured delivery snapshots.

## Ship Runtime without Compiler

Precompile content with the Swift CLI:

```sh
ges compile damage.ges -o artifacts/damage.gesb --schema contract.gess --import 'inbound Calculate' --import 'outbound Done' --messages error
```

Without the [schema](#declare-the-messages-of-your-game) it writes the same program, but warns that nothing sends `Calculate` and nothing takes `Done`.

Then load bytes provided by your application using
`try GameEventScriptProgram.read(bytes)`, where `bytes` is `[UInt8]`.
Your app performs file or network I/O before this call. The reader and host
validate the program; they do not require Compiler.

Use Runtime plus optional SwiftBridge in the shipped app. The public package
contains multiple products, but a Runtime-only build does not compile the
Compiler or bridge macros.

## Bind native data with annotations

> **Since: 0.2.0** (renamed in 0.5.0)

SwiftBridge macros generate explicit field descriptors:

```swift
@GesType("BotState")
struct BotState {
    @GesField
    let energy: Double

    @GesField(unit: .meter)
    let distance: Double
}

let bot = try BotState.createGesType()
let registry = try GesBridgeExternalTypeRegistry([bot.binding])
let value = bot.wrap(BotState(energy: 100, distance: 4))
```

Scripts learn the type from a [schema](Schemas.md#21-declare-what-extensions-offer), which the compiler gets with
`withSchemas` and an import:

```gess
external :BotState as { energy: :Number, distance: :Quantity(m) }
```

```swift
let builder = GameEventScriptProgram.makeBuilder().withSchemas(schemas).withImports(":BotState")
let differences = try schemas.checkExternalTypes(registry) // For your tests: empty when the schema and the struct agree.
```

Supply the registry to the host
builder's `withExternalTypeRegistry`. Keep the descriptor used to wrap values;
unwrapping requires that same descriptor. Add `@GesConstruct` only when scripts
should also be allowed to construct the type, and declare the `constructor` in the schema. Unannotated members remain hidden.

SwiftSyntax is a build-time dependency, including in consuming applications. The
generated descriptors do not require SwiftSyntax at runtime. Manual KeyPath and
getter bindings remain available for foreign or unsupported native types.
See the [SwiftBridge guide](../../implementation/swift/GameEventScriptSwiftBridge/README.md)
for complete binding examples and conversion guarantees.

## Call a function directly

> **Since: Unreleased**

A message is the right way to report an event. For a calculation your code needs at once, call an
[exported function](Language.md#names-and-message-arguments) and read its result, without a host:

```swift
import GameEventScriptCompiler
import GameEventScriptRuntime

final class Printer: GesMessageReceiver {
    func emit(_ message: GameEventScriptMessage) -> Bool {
        print(message.name, message.arguments[0])
        return true
    }

    func publish(_ message: GameEventScriptMessage) -> GesPublishResult {
        GesPublishResult(localAccepted: emit(message), outboundAttempted: false, outboundAccepted: false)
    }
}

let program = try GesProgramBuilder()
    .addScript("""
        function falloff(_ range) be 1 / (1 + range / 10)
        export function damage(base, armor, range) {
            if range > 40 { fail #outOfRange }
            let hit be (base - armor) * falloff(range)
            if hit <= 0 { return 0 }
            emit Hit(damage: hit)
            return hit
        }
        """, sourceName: "damage.ges")
    .compile()

let caller = try GesFunctionCaller(program: program)
let damage = try caller.prepare("damage", labels: ["base", "armor", "range"])
let messages = Printer()

var result = try damage.call(.integer(50), .integer(8), .integer(10), context: messages)
if result.isCompleted { print(result.value) }

result = try damage.call(.integer(50), .integer(8), .integer(90), context: messages)
if result.status == .failed { print("#\(result.failure.failureTag ?? "")") }
```

It prints `Hit 21`, `21` and `#outOfRange`.

`prepare` finds the function by its name and labels once, so keep what it returns. A Program lists its functions in `exportedFunctions`, each with what
it `needs`: nothing, a context for its messages, or a host for stores, delayed sends and transactions. `prepare` refuses a
function that needs a host and says which statement needs it, and `ges dump` shows the same as comments.

Each call ends with a status and never throws because of the script (a wrong number of arguments does): `.completed`, `.failed` with the reason of a `fail`, `.limitReached` or
`.faulted` with a diagnostic, or `.refused` when it could not start. Only a completed call sends its messages, to the receiver or host context the
call names. For calls in a tight loop, set `arguments[0]`, `arguments[1]` and so on and use `callWithArguments`: the buffer keeps its values, so
you set only what changes. The rules are in [Host runtime](../../specs/HostRuntime.md#function-calls).

### Change state with a function call

A function that uses [stores](Stores.md), transactions or delayed sends runs in a host. Prepare it on the instance that `load` returned:

```swift
import GameEventScriptCompiler
import GameEventScriptRuntime

struct Printer: GesNativeMessageHandler {
    func handle(_ message: GameEventScriptMessage, context: GesContext) { print(message.name, message.arguments[0]) }
}

let program = try GesProgramBuilder()
    .addScript("""
        record :Unit as { hp: :Number default 40, shield: :Number default 10 }
        handle @Unit of :Unit with id :Number integer between 1 and 99

        on initialization { transaction { set @Unit(1) to :Unit() } }

        export function absorb(_ unit as @Unit, damage as :Number) {
            let held be damage when damage < unit.shield otherwise unit.shield
            transaction {
                subtract held from unit.shield
                subtract damage - held from unit.hp
            }
            if unit.hp <= 0 { emit Died(unit: unit) }
            return unit.hp
        }
        """, sourceName: "units.ges")
    .compile()

let host = try GameEventScriptHost.makeBuilder().build()
let instance = try host.load(program)
_ = try host.subscribe(GesMessageSignature(name: "Died", parameters: ["unit"]), handler: Printer())
_ = try host.start()

let absorb = try instance.prepareFunction("absorb", labels: ["_", "damage"])
let unit = GesValue.handle(try GesHandle(parsing: "@Unit:1"))
print(try absorb.call(unit, .integer(30)).value)
print(try absorb.call(unit, .integer(30)).value)
_ = try host.runToCompletion()
```

It prints `20`, `-10` and `Died @Unit:1`.

A call is one transaction. Each block is checked at once and the following lines read its result, but everything commits together when the
function returns, and the messages go into the queue after that. If it returns a failure, meets a limit or an error, or the
commit is refused (`.rejected`), nothing has changed and nothing was sent.

You may call as soon as the host has started, also while messages wait or a handler is paused between two frames. While the host
itself runs, from a native handler for example, the call is `.refused`. [Host
runtime](../../specs/HostRuntime.md#function-calls-of-a-host) has the exact rules. With an [automatic
runner](../../specs/HostRuntime.md#c-automatic-runner), prepare the function on the registration its `load` returned; then any thread may call.

## Show every finding of a script

> **Since: Unreleased**

An editor or a build tool asks for the findings of a script instead of catching an error. `validate()` of the program builder returns all errors and warnings in one list, also
while a source does not parse, and its result compiles without a second check:

```swift
let validation = builder.validate()
for finding in validation.diagnostics {
    print("\(finding.sourceLocation?.sourceName ?? "")(\(finding.sourceLocation?.line ?? 0)): \(finding.severity) \(finding.code): \(finding.message)")
}
if !validation.hasErrors { program = try builder.compile(validation) }
```

An editor that links no compiler checks scripts with `GesScriptValidator` of the Syntax module, with the same findings
([example](../../implementation/swift/GameEventScriptSyntax/README.md#check-a-script-without-the-compiler)).

## Read data documents

> **Since: 0.5.0**

Configuration and content files can use [GES documents](../../specs/Documents.md)
(`.gesd`), whose values are written like GES literals. GES does not touch the
file system; read the text yourself and pass it to `GesDocument(parsing:)`:

```swift
let document = try GesDocument(parsing: """
    :Schema(:DriveUnit)
    name: 'Basic Track Drive'
    maxForce: 21.4kN   // newton
    """)
print(document.schema?.name ?? "")                  // DriveUnit
print(document.entries.get("maxForce")!)            // 21400N
print(document.text(), terminator: "")              // maxForce: 21.4kN ...
```

Invalid text throws `GesDocumentError` with a stable `code` such as
`document.unquotedText` and the `line` and `column` of the error. The schema
header is a reference for your application; GES does not validate it.


## Send data compactly with a schema

> **Since: 0.5.0**

A [schema](../../specs/Schemas.md) (`.gess`) describes a data format with ranges and steps and
yields a very compact binary encoding. The writer and reader allocate nothing on success and need no VM.

```swift
let schemas = try GesSchemaSet(parsing: """
    schema :Drone as {
      id: :Number integer between 0 and 255 key
      x: :Quantity(m) between -200m and 200m step 5cm
      heading: :Quantity(°) wrapping between 0° and 360° step 0.5°
    }
    """)
let drone = try schemas.schema("Drone").bind()
let (id, x, heading) = (drone.field("id")!, drone.field("x")!, drone.field("heading")!)

var buffer = [UInt8](repeating: 0, count: drone.maxByteCount)
try buffer.withUnsafeMutableBytes { bytes in
    var writer = GesSchemaWriter(drone, into: bytes)
    try writer.writeInteger(id, 7)
    try writer.writeNumber(x, 12.34)
    try writer.writeNumber(heading, 90)
    let length = try writer.finish()                      // 4 bytes

    var reader = GesSchemaReader(drone, data: UnsafeRawBufferPointer(rebasing: bytes[0..<length]))
    print(try reader.readKey())                           // 7
    print(try reader.readNumber(x))                       // 12.35
}

for field in try schemas.schema("Drone").fields {         // id: Number, x: Quantity, heading: Quantity
    print("\(field.name): \(field.alternatives[0].kind.rawValue)")
}
```

`GesSchema` is the read-only description of a declaration: its fields with their types, limits and
markers, its parameters and its hash. Binding turns it into the layout that writer and reader use.

A value outside its range is an error, never clamped. `checkDocument(_:)` checks GES documents against
the same schemas.

## Reset the host and keep its state

> **Since: 0.7.0**

A host can restart its scripts and hold state of its own. Scripts change that
state in [internal stores](Stores.md) through transaction blocks; your
application reads, saves and loads it:

```swift
let host = try GameEventScriptHost.makeBuilder()
    .withStorageLimit(64 * 1024)                 // logical bytes; 0 means no limit
    .build()
// Load Programs that declare internal stores, start and pump as above.

print("\(host.storageBytes) of \(host.storageLimit) bytes")
for store in try host.snapshotStores() {
    print("\(store.typeName): \(store.count) entries")
}
for timer in host.pendingTimers {
    print("\(timer.name) sends \(timer.messageName) at \(timer.deadline)")
}

let saved = try host.printStores()               // a store document of what the host keeps
try host.reset()                                 // empties the stores, requeues initialization
guard try host.start().state == .ready else {
    fatalError("Host startup failed.")
}
let load = try host.loadStores(saved)            // one ordinary transaction
if !load.isCommitted {
    print("Load rejected: \(load.reason)")
}
```

`reset()` discards queued, delayed and timer work and returns the host to the
loading state. It keeps the loaded Programs, native handlers, subscriptions and
the random generator, and queues every initialization again for the next
`start()`. By default it also empties the stores the host keeps and its
transaction log; `reset(keepStorage: true)` keeps them. A reset while the host
starts or pumps, or from one of its callbacks, throws `GesApiError.invalidOperation`.
After a failed start the initial Programs are already detached; load them again.
See [Host reset](../../specs/HostRuntime.md#host-reset).

`pendingTimers` lists the [named timers](../../specs/Language.md#named-timers-and-heartbeats)
as `GesTimerInfo` snapshots, ordered by deadline. `deadline` and `period` are
microseconds on the host clock; `period` is 0 for a one-shot timer.

A commit that would exceed the storage limit is rejected as a whole.
`snapshotStores()` returns an immutable table per store. `printStores(_:format:)`
prints owned types as a [store document](../../specs/Documents.md#stores), and
`loadStores(_:types:)` replaces exactly those types' entries in one
transaction. Without types, the print holds what the host itself keeps, not the
types of native sources, and the load every type of the document's header. See
[Loading stores](../../specs/HostRuntime.md#loading-stores)
and [Printing stores](../../specs/HostRuntime.md#printing-stores).

> **Since: Unreleased** — store document limits

`printStores` throws a `GesDocumentError` instead of returning a document too large for this host to load. The builder's
`withStoreDocumentLimits(_:)` and the property `storeDocumentLimits` set the
[limits](../../specs/HostRuntime.md#store-document-limits); set them to `.default` before you load a text you did not write.
`storeDocumentLimits.measure(text)` tells how much of them a printed text uses, so you can
[warn before a save is refused](Stores.md#warn-before-a-save-is-refused).

Handle types from a schema can also live outside the scripts. Give the compiler
the schema set and import the types, then register one source per type on the host builder. Imports and access marks are Unreleased:

```swift
let builder = GesProgramBuilder()
    .withSchemas(schemas)
    .withImports("@Target", "@Drone")
    .withHandleAccess(.readOnly, for: ["Target"])
```

`withHandleAccess(_:for:)` tells the compiler what scripts may do with the entries of a type, so a `transaction` that writes a read-only
type is a compile error instead of a rejected block in the game. It takes names without `@` and also holds for types that only a
script imports.

| Registration | Use it when |
| --- | --- |
| `withHandleResolver(_:for:)` | Your application owns the objects and scripts only read them |
| `withHandleStorage(_:)` | The host keeps the entries itself, like an internal store |
| `withHandleSource(_:for:)` | Your application owns the objects and commits script changes through `GesHandleSource.commit(_:)` |

A second registration for the same type throws `GesApiError.invalidArgument`. The
[handle guide](Handles.md) walks through a resolver; [stores](Stores.md) covers
ownership and change requests from other hosts.

`receive(_:)`, and a native handler's `GesContext.emit(_:)` and `publish(_:)`,
are `throws(GesWireError)`: they reject a message argument that holds a handle
with a ref such as `~#live` with `wire.unresolvedRef`. Call them with `try`, as
the first example does, and resolve refs first with `try host.resolveRef(handle)`.

## Integrate with your event loop

The portable host is synchronous and expects serialized access. It does not
create threads or implicitly move callbacks to the main actor. Keep application
UI work on the appropriate actor.

> **Since: 0.2.0**

Future-only work returns `.waiting`. Consult `nextMessageDelay`
and arrange a later pump, or use the optional synchronized Swift host runner.
`runToCompletion()` does not sleep until delayed messages become due. The
runner takes exclusive ownership of the host; use its API instead of accessing
the raw host concurrently.

Next: [learn the language](Language.md), explore the
[Swift implementation](../../implementation/swift/README.md), consult
[host runtime](../../specs/HostRuntime.md) for ordering and failure guarantees, or
[connect a client and a server](Network.md) with schema records.
