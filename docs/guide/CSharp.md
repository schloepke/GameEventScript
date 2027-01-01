<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Embed GES in C#

This walkthrough compiles a script, loads it into a host and receives its result
in a C# callback. Your application owns input, persistent state and output; the
script supplies the event-driven rule.

This guide tracks the development checkout. Use matching package versions and
check the [changelog](../../CHANGELOG.md) before using new APIs with a published
release. The complete API contract is in [Public API](../../specs/PublicApi.md).

## Create a console application

Use a .NET 8 or newer application for this example. The libraries themselves
target .NET Standard 2.1.

```sh
dotnet new console -n GesExample
cd GesExample
dotnet add package GameEventScript.Runtime
dotnet add package GameEventScript.Compiler
dotnet add package GameEventScript.CSharpBridge
```

Without `--version`, NuGet selects the latest stable package. To pin a release,
add `--version <release-version>` to each package command, using the same version.
To use unreleased functionality, use project references to a matching repository
checkout instead; see the [implementation guide](../../implementation/csharp/README.md).

| Package | When you need it |
| --- | --- |
| Runtime | Always: values, programs and execution |
| Compiler | When your application compiles source text |
| CSharpBridge | Delegate callbacks, native bindings and optional background pumping |
| Syntax | Optional editor or terminal highlighting |
| Generator | Build tools that generate typed schema code; not shipped with a game (since 0.5.0) |

## Compile and execute a rule

Replace `Program.cs` with this complete example:

```csharp
using System;
using GameEventScript.Api;
using GameEventScript.CSharpBridge;
using GameEventScript.Runtime.Values;
using static GameEventScript.Runtime.Values.GesValue;

var program = new GesProgramBuilder()
    .AddScript("""
        module tutorial.damage
        function damage(base, bonus) be base + bonus
        on Calculate(base, bonus) {
            emit Done(value: damage(base: base, bonus: bonus))
        }
        """, "damage.ges")
    .Compile();

var host = GameEventScriptHost.CreateBuilder()
    .WithRandomSeed(123)
    .Build();

var output = host.Subscribe("Done", ["value"], (message, _) =>
    Console.WriteLine(message.Arguments.GetAsInteger("value")));
var instance = host.Load(program);

if (host.Start().State != GesStartState.Ready)
    throw new InvalidOperationException("Host startup failed.");

host.Receive(GameEventScriptMessage.Create("Calculate", [
    new GesMessageArgument("base", GesInteger(30)),
    new GesMessageArgument("bonus", GesInteger(12))
]));

var result = host.RunToCompletion();
if (result.State != GesExecutionState.Completed)
    throw new InvalidOperationException($"Execution stopped: {result.State}");

instance.Detach();
output.Unsubscribe();
```

`using static GameEventScript.Runtime.Values.GesValue` lets value factories read
like literals: `GesInteger(30)`, `GesText("Ada")` or `GesNothing()`. The `Ges`
member prefix keeps them distinct from type names such as `List<T>`; Swift writes
the same values as `.integer(30)` and `.text("Ada")`.

Run `dotnet run`. The callback prints `42`.

`Compile()` creates an immutable program that you can reuse in multiple hosts.
`Load()` registers a program instance; `Start()` completes the initial loading
phase. `Receive()` queues the external `Calculate(base, bonus)` message, and
`RunToCompletion()` processes the queue. Receiving a message does not by itself
execute the script.

The seed makes this host's random stream repeatable. Reproducible execution also
requires the same program, inputs, ordering and relevant clock observations;
see [Determinism](../../specs/Semantics/Determinism.md).

## Declare the messages of your game

> **Since: Unreleased**

The compiler cannot know that your application sends `Calculate` and takes `Done`, so it puts a warning for each into `Warnings` of the builder. Say so in a
[schema](Schemas.md#6-describe-messages), `contract.gess`:

```gess
module tutorial.contract

message Calculate(base: :Number, bonus: :Number)
message Done(value: :Number)
```

Then import them with their direction, `inbound` for what the script receives:

```csharp
var program = new GesProgramBuilder()
    .WithSchemas(GesSchemaSet.Parse(System.IO.File.ReadAllText("contract.gess")))
    .WithImports("inbound Calculate", "outbound Done")
    .WithMessageStrictness(GesMessageStrictness.Error)
    .AddScript(source, "damage.ges")
    .Compile();
```

Now `emit Doen(value: 1)` or a handler `on Calculate(base)` does not compile, where it would run and do nothing. Without `WithMessageStrictness` both are
warnings. [Check the messages](Language.md#check-the-messages) tells when to use which level, also in the CLI and build files.

## Call a function directly

> **Since: Unreleased**

A message is the right way to report an event. For a calculation your code needs at once, call an
[exported function](Language.md#names-and-message-arguments) and read its result, without a host:

```csharp
using System;
using GameEventScript.Api;
using static GameEventScript.Runtime.Values.GesValue;

var program = new GesProgramBuilder()
    .AddScript("""
        function falloff(_ range) be 1 / (1 + range / 10)
        export function damage(base, armor, range) {
            if range > 40 { fail #outOfRange }
            let hit be (base - armor) * falloff(range)
            if hit <= 0 { return 0 }
            emit Hit(damage: hit)
            return hit
        }
        """, "damage.ges")
    .Compile();

var caller = new GesFunctionCaller(program);
var damage = caller.Prepare("damage", ["base", "armor", "range"]);
var messages = new Printer();

var result = damage.Call(GesInteger(50), GesInteger(8), GesInteger(10), context: messages);
if (result.IsCompleted) Console.WriteLine(result.Value);

result = damage.Call(GesInteger(50), GesInteger(8), GesInteger(90), context: messages);
if (result.Status == GesFunctionStatus.Failed) Console.WriteLine($"#{result.Failure.FailureTag}");

sealed class Printer : IGesMessageReceiver
{
    public bool Emit(GameEventScriptMessage message)
    {
        Console.WriteLine($"{message.Name} {message.Arguments.GetAsInteger("damage")}");
        return true;
    }

    public GesPublishResult Publish(GameEventScriptMessage message) => new(Emit(message), false, false);
}
```

It prints `Hit 21`, `21` and `#outOfRange`.

`Prepare` finds the function by its name and labels once, so keep what it returns. A Program lists its functions in `ExportedFunctions`, each with what
it `Needs`: nothing, a context for its messages, or a host for stores, delayed sends and transactions. `Prepare` refuses a
function that needs a host and says which statement needs it, and `dotnet ges dump` shows the same as comments.

Each call ends with a status and never throws because of the script (a wrong number of arguments does): `Completed`, `Failed` with the reason of a `fail`, `LimitReached` or
`Faulted` with a diagnostic, or `Refused` when it could not start. Only a completed call sends its messages, to the receiver or host context the
call names. For calls in a tight loop, set `Arguments[0]`, `Arguments[1]` and so on and use `CallWithArguments`: the buffer keeps its values, so
you set only what changes. The rules are in [Host runtime](../../specs/HostRuntime.md#function-calls).

### Change state with a function call

A function that uses [stores](Stores.md), transactions or delayed sends runs in a host. Prepare it on the instance that `Load` returned:

```csharp
using System;
using GameEventScript.Api;
using GameEventScript.CSharpBridge;
using static GameEventScript.Runtime.Values.GesValue;

var program = new GesProgramBuilder()
    .AddScript("""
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
        """, "units.ges")
    .Compile();

var host = GameEventScriptHost.CreateBuilder().Build();
var instance = host.Load(program);
host.Subscribe("Died", ["unit"], (message, _) => Console.WriteLine($"Died {message.Arguments[0]}"));
host.Start();

var absorb = instance.PrepareFunction("absorb", ["_", "damage"]);
var unit = GesHandle(GameEventScript.Api.GesHandle.Parse("@Unit:1"));
Console.WriteLine(absorb.Call(unit, GesInteger(30)).Value);
Console.WriteLine(absorb.Call(unit, GesInteger(30)).Value);
host.RunToCompletion();
```

It prints `20`, `-10` and `Died @Unit:1`.

A call is one transaction. Each block is checked at once and the following lines read its result, but everything commits together when the
function returns, and the messages go into the queue after that. If it returns a failure, meets a limit or an error, or the
commit is refused (`Rejected`), nothing has changed and nothing was sent.

You may call as soon as the host has started, also while messages wait or a handler is paused between two frames. While the host
itself runs, from a native handler for example, the call is `Refused`. [Host
runtime](../../specs/HostRuntime.md#function-calls-of-a-host) has the exact rules. With an [automatic
runner](../../specs/HostRuntime.md#c-automatic-runner), prepare the function on the registration its `Load` returned; then any thread may call.

## Load several programs before starting

Register initial native handlers and load all initial programs before calling
`Start()` once. Initializations run in load order; ordinary messages wait until
the initial group has succeeded. If startup fails, create a new host rather than
continuing with a partly initialized group.

After a host is ready, an additional `Load()` queues that instance's initialization.
Its `StartResult` remains absent while pending. Continue pumping and inspect the
result before treating the new instance as ready. A failed later initialization
removes that instance without undoing other running programs.

Keep instance and subscription handles when you need to detach or unsubscribe.
The host retains registrations independently of your local handle variables.
Ordinary detachment does not retroactively cancel already captured message
deliveries; initialization failure has different cancellation rules.

## Ship precompiled programs

Compile during your content build instead of inside the shipped application:

```sh
dotnet ges compile damage.ges -o artifacts/damage.gesb --schema contract.gess --import 'inbound Calculate' --import 'outbound Done' --messages error
```

Without the [schema](#declare-the-messages-of-your-game) it writes the same program, but warns that nothing sends `Calculate` and nothing takes `Done`.

Read the file in your application and pass its bytes to Runtime:

```csharp
var bytes = System.IO.File.ReadAllBytes("damage.gesb");
var program = GameEventScriptProgram.Read(bytes);
```

Replace the builder section of the previous example with this code. The
application can now omit Compiler. CSharpBridge still depends only on Runtime.
File access remains in your application, not in the portable runtime.

## Handle failures and delayed work

Compilation failures throw `GesCompileException`, whose `Diagnostics`
contain every error with its stable code and source location. Check startup and execution results;
do not assume a returned result means all handlers succeeded. Record structured
diagnostics rather than parsing English messages.

> **Since: Unreleased**

An editor or a build tool asks for the findings instead of catching an exception. `Validate` returns all errors and warnings in one list, also
while a source does not parse, and its result compiles without a second check:

```csharp
var validation = builder.Validate();
foreach (var finding in validation.Diagnostics)
    Console.Error.WriteLine($"{finding.SourceLocation?.SourceName}({finding.SourceLocation?.Line}): {finding.Severity} {finding.Code}: {finding.Message}");
if (!validation.HasErrors) program = builder.Compile(validation);
```

An editor that links no compiler checks scripts with `GesScriptValidator` of the Syntax module, with the same findings
([example](../../implementation/csharp/GameEventScript.Syntax/README.md#check-a-script-without-the-compiler)).

> **Since: 0.2.0**

A queue containing only future messages returns `Waiting`.
`RunToCompletion()` does not sleep. Use `NextMessageDelay` to arrange a later pump
in your event loop, or use the optional C# host runner. Avoid repeatedly calling
the pump in a busy loop. The simple example above has no delayed work and expects
`Completed`.

A host accepts one caller at a time. Keep raw host access serialized. The native
runner supplies synchronization and automatic pumping; use its API consistently
rather than mixing runner calls with unsynchronized raw host access.

## Read data documents

> **Since: 0.5.0**

Configuration and content files can use [GES documents](../../specs/Documents.md)
(`.gesd`), whose values are written like GES literals. GES does not touch the
file system; read the text yourself and pass it to `GesDocument.Parse`:

```csharp
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

var document = GesDocument.Parse("""
    :Schema(:DriveUnit)
    name: 'Basic Track Drive'
    maxForce: 21.4kN   // newton
    """);
Console.WriteLine(document.Schema?.Name);                 // DriveUnit
Console.WriteLine(document.Entries.Get("maxForce"));      // 21400N
Console.Write(document.Print());                          // maxForce: 21.4kN ...
```

Invalid text throws `GesDocumentException` with a stable `Code` such as
`document.unquotedText` and the `Line` and `Column` of the error. The schema
header is a reference for your application; GES does not validate it.


## Send data compactly with a schema

> **Since: 0.5.0**

A [schema](../../specs/Schemas.md) (`.gess`) describes a data format with ranges and steps and
yields a very compact binary encoding. The writer and reader allocate nothing on success and need no VM.

```csharp
var schemas = GesSchemaSet.Parse("""
    schema :Drone as {
      id: :Number integer between 0 and 255 key
      x: :Quantity(m) between -200m and 200m step 5cm
      heading: :Quantity(°) wrapping between 0° and 360° step 0.5°
    }
    """);
var drone = schemas.Schema("Drone").Bind();
var (id, x, heading) = (drone.Field("id"), drone.Field("x"), drone.Field("heading"));

Span<byte> buffer = stackalloc byte[(int)drone.MaxByteCount];
var writer = new GesSchemaWriter(drone, buffer);
writer.WriteInteger(id, 7);
writer.WriteNumber(x, 12.34);
writer.WriteNumber(heading, 90);
var length = writer.Finish();                             // 4 bytes

var reader = new GesSchemaReader(drone, buffer.Slice(0, length));
Console.WriteLine(reader.ReadKey());                      // 7
Console.WriteLine(reader.ReadNumber(x));                  // 12.35

foreach (var field in schemas.Schema("Drone").Fields)     // id: Number, x: Quantity, heading: Quantity
    Console.WriteLine($"{field.Name}: {field.Alternatives[0].Kind}");
```

`GesSchema` is the read-only description of a declaration: its fields with their types, limits and
markers, its parameters and its hash. Binding turns it into the layout that writer and reader use.

A value outside its range is an error, never clamped. `CheckDocument` checks GES documents against
the same schemas.

## Reset the host and keep its state

> **Since: 0.7.0**

A host can restart its scripts and hold state of its own. Scripts change that
state in [internal stores](Stores.md) through transaction blocks; your
application reads, saves and loads it:

```csharp
var host = GameEventScriptHost.CreateBuilder()
    .WithStorageLimit(64 * 1024)                 // logical bytes; 0 means no limit
    .Build();
// Load Programs that declare internal stores, start and pump as above.

Console.WriteLine($"{host.StorageBytes} of {host.StorageLimit} bytes");
foreach (var store in host.SnapshotStores())
    Console.WriteLine($"{store.TypeName}: {store.Count} entries");
foreach (var timer in host.PendingTimers)
    Console.WriteLine($"{timer.Name} sends {timer.MessageName} at {timer.Deadline}");

var saved = host.PrintStores();                  // a store document of what the host keeps
host.Reset();                                    // empties the stores, requeues initialization
if (host.Start().State != GesStartState.Ready)
    throw new InvalidOperationException("Host startup failed.");
var load = host.LoadStores(saved);               // one ordinary transaction
if (!load.IsCommitted)
    Console.WriteLine($"Load rejected: {load.Reason}");
```

`Reset()` discards queued, delayed and timer work and returns the host to the
loading state. It keeps the loaded Programs, native handlers, subscriptions and
the random generator, and queues every initialization again for the next
`Start()`. By default it also empties the stores the host keeps and its
transaction log; `Reset(keepStorage: true)` keeps them. A reset while the host
starts or pumps, or from one of its callbacks, throws `InvalidOperationException`.
After a failed start the initial Programs are already detached; load them again.
See [Host reset](../../specs/HostRuntime.md#host-reset).

`PendingTimers` lists the [named timers](../../specs/Language.md#named-timers-and-heartbeats)
as `GesTimerInfo` snapshots, ordered by deadline. `Deadline` and `Period` are
microseconds on the host clock; `Period` is 0 for a one-shot timer.

A commit that would exceed the storage limit is rejected as a whole.
`SnapshotStores()` returns an immutable table per store. `PrintStores(types)`
prints owned types as a [store document](../../specs/Documents.md#stores), and
`LoadStores(document, types)` replaces exactly those types' entries in one
transaction. Without `types`, the print holds what the host itself keeps, not the
types of native sources, and the load every type of the document's header. See
[Loading stores](../../specs/HostRuntime.md#loading-stores)
and [Printing stores](../../specs/HostRuntime.md#printing-stores).

> **Since: Unreleased** — store document limits

`PrintStores` throws a `GesDocumentException` instead of returning a document too large for this host to load. The builder's
`WithStoreDocumentLimits(limits)` and the property `StoreDocumentLimits` set the
[limits](../../specs/HostRuntime.md#store-document-limits); set them to `GesDocumentLimits.Default` before you load a text you
did not write. `StoreDocumentLimits.Measure(text)` tells how much of them a printed text uses, so you can
[warn before a save is refused](Stores.md#warn-before-a-save-is-refused).

Handle types from a schema can also live outside the scripts. Give the compiler
the schema set and import the types, then register one source per type on the host builder. Imports and access marks are Unreleased:

```csharp
var builder = new GesProgramBuilder()
    .WithSchemas(schemas)
    .WithImports("@Target", "@Drone")
    .WithHandleAccess(GesHandleAccess.ReadOnly, "Target");
```

`WithHandleAccess` tells the compiler what scripts may do with the entries of a type, so a `transaction` that writes a read-only type is
a compile error instead of a rejected block in the game. It takes names without `@` and also holds for types that only a
script imports.

| Registration | Use it when |
| --- | --- |
| `WithHandleResolver(type, resolver)` | Your application owns the objects and scripts only read them |
| `WithHandleStorage(type)` | The host keeps the entries itself, like an internal store |
| `WithHandleSource(type, source)` | Your application owns the objects and commits script changes through `IGesHandleSource.Commit` |

A second registration for the same type is an `ArgumentException`. The
[handle guide](Handles.md) walks through a resolver; [stores](Stores.md) covers
ownership and change requests from other hosts.

`Receive`, and a native handler's `Emit` and `Publish`, throw `GesWireException`
with `wire.unresolvedRef` for a message argument that holds a handle with a ref
such as `~#live`. Resolve it first with `host.ResolveRef(handle)`.

## Connect native data

CSharpBridge supplies attribute-based external type bindings with `GesType`,
`GesField` and `GesConstruct`. Scripts learn the type from an `external` declaration in a
[schema](Schemas.md#21-declare-what-extensions-offer), which the compiler gets with `WithSchemas` and an import;
the host separately needs the executable registry. `schemas.CheckExternalTypes(registry)` in your
tests tells whether both agree.

The [C# bridge guide](../../implementation/csharp/GameEventScript.CSharpBridge/README.md)
contains a complete `BotState` example using these attributes, units and
`GesParam`, plus annotated extension functions.

Expose only the fields and constructors your script needs. Programs contain
no declarations, CLR objects or reflection state. Use native
message handlers for application actions, and extensions or external fields for
the read-only data your scripts consult.

Next: [learn the language](Language.md), explore the
[C# implementation and embedding examples](../../implementation/csharp/README.md),
consult the [host lifecycle](../../specs/HostRuntime.md) and
[external type contract](../../specs/PublicApi.md), or
[connect a client and a server](Network.md) with schema records.
