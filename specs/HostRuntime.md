<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Host runtime specification

> **Since: 0.1.0**

This document defines the portable runtime boundary shared by
Swift, Kotlin, Go, Rust, C++, C#, and Unity implementations. C# is the
reference implementation. Language-specific threading and reflection
must stay outside the portable core.

## Responsibilities

`GameEventScriptProgram` is the immutable parsed `.gesb` artifact. It contains
portable runtime segments and optional debug/source/build/opaque segments, but
no VM state, random generator, delegate, host binding, or queue. The normative
container is defined by [Binary format](BinaryFormat.md). A program may be loaded into multiple hosts at
the same time. All public program segments copy their input and expose read-only views. Its
resource metadata contains only portable integers: per-handler requirements in
message-handler binds and their maxima in the program header model.

`GameEventScriptHost` is one autonomous serial execution unit. It owns the local
message queue, exact- and name-subscription indexes, private random stream,
runtime limits, observer, optional outbound sink, linked program instances, and
at most one reusable `GesVirtualMachine`. A host may contain only native handlers and
does not create a VM until the first program is loaded. Host construction accepts
a seed, entropy bytes, or an immutable sequence configuration, never a live
mutable generator; building two hosts from the same configuration creates two
independent streams.

`GesProgramInstance` is one host-specific link of one program. `Load` is
additive and returns an instance. Linking resolves extension and external-type
references against that host. The host assigns a stable, non-reused registration
ID. The instance retains only its host and ID for lifecycle operations; it does
not retain a detach closure. `Detach` is idempotent and removes the instance from
future dispatch snapshots. Before registering anything, loading rejects a cyclic
synchronous call graph or requirements above `MaxRegisterValues` and
`MaxCallDepth`. It then pre-warms the reusable register storage from the program
maximum.

`GesSubscription` represents one native registration. `Unsubscribe`
uses the same host-owned registration-ID model, is idempotent, and affects future
snapshots only. Registration IDs are host-local lifecycle identities and are not
wire or program identities.

Portable native handlers implement `IGesNativeMessageHandler` and
receive the message plus the host's context through `Handle`. The Core stores the
handler object directly and contains no `Action` delegate adapter. C# callers may
use the `Action<GameEventScriptMessage, GesContext>` convenience
overloads in `CSharpBridge`; other ports provide their own language-idiomatic
adapters without changing the Core contract.

An extension function may throw `GesExtensionFaultException` to
deliberately report a defined failure, or throw any other exception
unanticipated by the runtime; [Diagnostics](Diagnostics.md) owns the resulting
stable codes and the shared "current handler only, host stays reusable, never
`nothing`" contract shared with native handlers and the external-type boundary.

`GesContext` is created once per host and passed to native handlers
and extensions. It exposes the host random stream, limits, `Emit`, and `Publish`.
Its random generator supports nested `Push()`, `Push(Int64)`, and `Pop()` scopes.
It does not own a queue, VM, or scheduler. A context or its random generator must
not be retained for asynchronous use after a native or extension callback.

`GesVirtualMachine` is the host's reusable virtual machine. It executes Programs
and contains only the currently resumable execution: active linked program, instruction
pointer, registers, frames, stages, and active message. Random state and its
scope stack belong to the host-owned generator so extensions observe the same
active scoped stream as bytecode. The host
reuses this machine serially for every script handler and fully resets it after
completion or failure. VM pooling across hosts is not part of this architecture.

All portable failures follow [Diagnostics](Diagnostics.md). Ordinary runtime handler failures
are reported to the observer, abort/reset only the failing handler, and leave the
remaining immutable dispatch snapshot runnable. A pump result that observed a
handler failure uses `RuntimeError` and carries its first diagnostic. Successful
VM stepping, resume, and dispatch do not allocate diagnostic objects.

Native callback atomicity means that the portable scheduler does not preempt a
callback; it does not imply a transaction over application state. Initialization
output staging and failure cleanup below cover host-managed registrations and
outputs, not state already changed by native callbacks. Application-state
ownership is defined in [Language](Language.md#state-ownership).

## Compatibility of message behavior

Within a compatible release line, the enqueue-time recipient snapshot, dispatch
priority and registration order, FIFO rules, initialization barriers, delayed
message tie-breaking, and specified failure/detach handling remain part of the
observable language contract. A compiler or runtime update must not independently
change them. This preserves the specified ordering guarantees, not wall-clock
execution speed or ordering between independent hosts.

For recompiled code, changed random results or opcode counts can affect subsequent
messages and frame/limit outcomes under the exceptions in
[Determinism](Semantics/Determinism.md#compatibility-and-recompilation). Delayed
execution additionally depends on clock observations and embedding pump calls.
A speed improvement alone is not a promise of identical real-time interleaving
with external inputs. Native callbacks remain subject to the embedding's contract.

## Loading and startup

`Build()` creates a host in its initial loading phase. `IsReady` is false, even
when `IsIdle` is true. Register native handlers and call `Load` for every initial
Program before `Start`. `Receive` returns false before a successful Start;
`ExecuteFrame` and `RunToCompletion` reject pumping a host that is not ready.

`Load` validates and links before committing registration. Validation, resource,
link, and initialization-queue capacity failures leave registrations, queued
messages, active execution and random state unchanged. An initialization snapshot
reserves one queue slot under `MaxQueuedMessages`; insufficient capacity
raises `link.initializationQueueFull`. A Program without initialization needs no
slot. Loading is available to embedding code and native message handlers.
Reentrant loading during active script/extension execution or the initial Start
is rejected; paused execution between frames does not prohibit host-side loading.
Scripts and extension contexts have no loading API.

The initial lifecycle is summarized below. The readiness barrier completes
initializations before ordinary message dispatch begins. The two Reset
transitions are *Since: 0.7.0* ([host reset](#host-reset)).

```mermaid
flowchart TD
    accTitle: Initial host loading and startup
    accDescr: Build creates a loading host. Register handlers and load initial programs, then Start runs their initialization in load order. Only complete group success makes the host ready. Failure discards the group and leaves the host not ready until a reset. Reset returns a ready or failed host to the loading state with its programs kept.
    Build["Build: loading host"] --> Load["Register handlers and load programs"]
    Load --> Start["Start: initialize in load order"]
    Start --> Result{"All initializations succeed?"}
    Result -->|Yes| Ready["Ready: receive and pump messages"]
    Result -->|No| Failed["Group discarded; host remains not ready"]
    Ready -->|Reset| Load
    Failed -->|Reset| Load
```

### Initial group

`Start()` runs only initialization snapshots, in Load order. Handlers inside one
instance retain their declaration order. All initial registrations are already
available when any initialization emits, so its enqueue-time snapshot can include
another member of the group. No ordinary queued message is dispatched by Start.

Every initialization uses the ordinary runtime safety limits. Exhaustion fails
startup; the initial group never becomes partially ready. `MaxProcessedMessagesPerRun`
paces ordinary pumps and does not bound Start: Start completes every
initialization snapshot of the group, however many there are, because a failed
Start is terminal while a paced pump resumes later. Successful Start marks
the host ready and returns `StartResult.Ready`, while emitted messages may remain
queued. StartResult also reports initialization opcode, completed-snapshot, emit,
and publish counters; these exclude subsequent ordinary dispatch. A runtime fault or exhausted safety limit returns `RuntimeError` or
`RuntimeLimitReached`, with a structured diagnostic. Failure removes the group's
registrations and discards all its queued outputs, reporting each discarded
message as defined in [Send IDs](#send-ids). The host remains not ready and
cannot be started again until a [reset](#host-reset) (*Since: 0.7.0*). Repeating Start returns its
original result without executing code. Reentrant Start and pump calls are rejected.

### Later instances

After Start, Load queues initialization at the normal FIFO position and returns
an Instance with absent `StartResult`. No extra priority is assigned to init.
The current logical message completes before the new initialization starts.
A later initialization may pause across `ExecuteFrame` calls. Its instance cannot
execute ordinary handlers until all its initialization handlers succeed. A later
Program without initialization has an immediate Ready result.

Success stores Ready on the instance and releases its buffered outputs. Failure
stores RuntimeError or RuntimeLimitReached and its diagnostic, removes the
instance's registrations, discards its buffered outputs, and cancels every pending
recipient entry belonging to that instance. Other recipients of the same logical
message retain their order and still execute. Messages with no surviving recipient
are removed without dispatch or undeliverable redistribution. Each discarded
output and removed message is reported as defined in [Send IDs](#send-ids). This failure
cancellation is stronger than ordinary Detach, which retains captured recipients.
The host remains ready; the embedding decides whether to retry with a new Load.
A new instance never inherits the previous instance's captured deliveries.

The instance's immutable completed StartResult remains readable after removal.
A startup safety limit is represented by `runtime.initializationLimitReached`;
the regular runtime-limit observer also identifies the limit and bound. Runtime
faults retain their original diagnostic code and context.

### Initialization outputs

Init `Emit` captures recipients and reserves its FIFO position immediately.
Local delivery waits until that instance succeeds. Queue limits include staged messages and queued initialization
snapshots. Overflow of staged outputs exhausts the initialization. External
Receive calls between paused init frames enter the ordinary queue independently
and are not discarded as that init's output. Observer emit notifications describe
attempts; their existence is not proof of committed delivery.

Init `Publish` also defers the external sink call: until the entire initial group
succeeds, or until the individual later init succeeds. Its immediate result has
`OutboundDeferred` when a sink exists, with OutboundAttempted/OutboundAccepted
false. AnyAccepted includes deferred acceptance. The observer receives the final
publish result on release; failed initializations never call the sink. Successful
local acceptance during init is provisional. Sink rejection/failure at release
retains ordinary publish semantics and does not undo successful initialization.
Direct external effects performed by arbitrary native callbacks are not rolled
back. Host readiness promises successful init, not completion of its emitted
message chains.

### Subscriptions

> **Since: 0.7.0**

A host keeps the entries of a type another host owns only as a cache. A [subscription](Language.md#subscriptions) asks
that owner, through the type's change route, to keep the cache current. A `GesSubscriptionTarget` names what is
subscribed: its `TypeName` without `@` and its `Kind`, `Store` for the whole store, `Root` for the parts of one root,
or `Entry` for one entry, with the root or entry `Handle` (absent for a store), and by its `Projection` the
[view](Network.md#choosing-a-view) it reads, named without `:`: a projection, the state schema for the full state, or empty
when it names none. Two targets are equal when type, kind, `Projection` and handle identity are, so two views of one entry are
two subscriptions with counts of their own; the version, reference and projection of the handle do not count. A script's
store form `@X(:P)` names `P`, on every routed type; an entry handle names the projection it carries only on a type with
[several views](#several-views). The targets of a type the host owns name no view.

**Counting.** Each Program instance holds a set of targets; the host counts holders per target. `subscribe` of a target
the instance already holds yields true and asks nothing. Otherwise, on a type with a route, the host calls the route's
`Subscribe(target)` (Swift `subscribe(_:)`) only when no instance held the target before; true counts the instance as
holder and yields true, while false or a thrown non-fatal exception counts nothing and yields false. While other
instances hold the target, the instance is counted without a route call. `unsubscribe` of a target the instance does not
hold yields false. Otherwise the instance stops holding it and yields true; when it was the last holder, the host calls
the route's `Unsubscribe(target)` (Swift `unsubscribe(_:)`), whose exceptions it ignores.

**Own stores.** A type the host owns ([Ownership](Language.md#ownership)) is always current, so it needs no route:
`subscribe` yields true and counts the instance as holder, and `unsubscribe` follows the counting above without a route
call. The host counts the distinct targets of each own type; a target's first and last holder change the
[watches](#sources) its native source reads. A type without a route yields false, as does an operand that is no handle
of a type with state, outside a running instance, or during an active random-scope fault.

**Release.** Detaching an instance, also after a failed initialization, releases its targets as `unsubscribe` does, in
the order the instance subscribed them. A [reset](#host-reset) releases every target of every instance, in the order
the targets were first counted, while [owned subscriptions](#subscriptions) of network connections stay. A route's
non-fatal exception is ignored there too; a fatal one is raised after every target is released, the first one when
several fail.

**Refusal.** The owner may refuse a subscription it accepted to ask for, and a cache may give one up when it has no room
for the entries it covers ([store subscriptions](Network.md#store-subscriptions)). A network connection passes such a
refusal to its receiving host itself; another route's embedding passes it to `RefuseSubscription(target, reason)` (Swift `refuseSubscription(_:reason:)`), with a `GesSubscriptionRefusal` of
`Limit` (a limit of the owner or of the cache), `Missing` (the owner has no object for an entry target; one it does not
show is accepted, *Since: 0.7.0*), `NotEnumerable` (the owner cannot list the entries of a store or root target) or
`NotShared` (the network does not list the target's view; the connection refuses it itself while `Subscribe` yields false, so no
instance holds it yet and only the observer hears it). Every instance gives the target up, its
count becomes 0, and the observer hears `SubscriptionRefused(target, reason)` (Swift `subscriptionRefused(_:reason:)`);
the route hears no unsubscription. It yields whether the host held the target. A target it does not hold changes
nothing and yields false; the observer still hears the refusal when the type has a route, as for a
[static subscription](#subscriptions). A later `subscribe` of the target asks the route again.

**Acceptance.** The owner accepts a subscription after it sent the target's initial state, which a cache applies without
reporting changes. A network connection passes the acceptance to its receiving host itself; another route's embedding
passes it to `AcceptSubscription(target)` (Swift `acceptSubscription(_:)`) once the initial state is in the cache. When
the next pump starts, after the changes [reported](#sources) before the acceptance have fired, the covered
[watches](#subscriptions) of the type through a filtered projection take their membership from what the cache then holds,
as at setup, and fire nothing: a store watch only for a store target, an entry watch for a target that covers its entry.
A watch without a filter hears no change the initial state brought. It yields whether the host holds the target; a type
without a route changes nothing and yields false.

**Static subscriptions.** A route may keep a whole store current on its own, as a network connection does for a
[`subscribes` route](Network.md#static-subscriptions), without any instance holding the store target. Its
`SubscribesStore(typeName, projection)` (Swift `subscribesStore(_:projection:)`) answers whether it does, for a type with
[several views](#several-views) for the view the watch reads and else with an empty projection; the host counts nothing for it and
asks it for watches only. A thrown non-fatal exception counts as false.

**Owned subscriptions.** A network connection counts the accepted subscriptions of the other side on a store this host
owns as holders of their targets while they last, so the store's native source [watches](#sources) them as it watches
the host's own subscriptions; a closed connection releases them. A [reset](#host-reset) keeps them.

**Watches.** A watch of a type the host caches through a route ([Deferred sends](#deferred-sends)) is set up only
while a subscription of the host covers it: a store subscription covers every watch of the type, a root subscription the
watches of that root's parts and of its entries, and an entry subscription a watch of that entry. A covered watch
through a filtered [projection](Schemas.md#projections) keeps its [membership](#deferred-sends) from what the cache holds:
an entry the cache does not hold (`Contains` answers false) is outside the view without a request, so a store watch
starts with the listed entries the cache holds that pass the rules, a reported change tests the rules on the cached state,
and a reported removal, which also stands for an owner's `notVisible`, leaves the view. An
[acceptance](#subscriptions) takes the membership afresh from the initial state. An eviction is not reported,
fires nothing and leaves the membership as it was: a later reported creation of the entry enters the view afresh, and a
reported change compares with the membership from before the eviction. Testing the rules reads a held entry through the
resolver as a handler's read does, a use of the cache entry, which a covering subscription keeps from eviction anyway.
The cache's changes reach the watches through `ReportChanges` (Swift `reportChanges(_:)`): the embedding reports the
changes a connection applied to a cache of a type the host caches through a route, and the next frame forgets the
states read of those entries and fires the watches of the cache, sends in setup order and entries in key order, as for a
commit of an owned store, without a transaction log entry.

### Several views

> **Since: 0.7.0**

The owner of a type may share it in several [views](Network.md#owns-blocks), each with entries, states and changes of its own.
Two members tell the host; a [network connection](Network.md#stores) answers both, and by default there are no views:

- The change route's `HasViews(typeName)` (Swift `hasViews(_:)`) tells that the type has several, and its `ReadView(typeName,
  projection)` (Swift `readView(_:projection:)`) gives the view a handle with this projection [reads](Network.md#reading-handles): the view's
  projection, empty for the full state, or none (C# null, Swift nil). The default gives the projection itself. A thrown
  non-fatal exception counts as false and as none.
- The resolver's `HasViews` (Swift `hasViews`) tells that it keeps them.

Scripts then behave as follows. With a single view nothing changes but the base of a change through a projection: an
owner that shares `@X` only as `:P` lets a script read `:P` alone, so its [base](#change-bases) comes from there, as below.

- **Reads.** The resolver answers every projection itself. The host derives no projection from a full state it read, neither for
  reads nor for conversions such as `target as :P` and parameters of type `@X(:P)`: an unpinned handle passes to a filtered projection exactly when the
  resolver answers a state through it. A pinned handle keeps the state of its version, which the projection is derived from.
  Whether a [resolved argument](#resolved-arguments) is missing counts for the view of its handle, as do `@cached`, `@resolved` and `@missing`.
- **Stores.** `@X(:P)[...]` lists through `Handles(root, projection)` (Swift `handles(root:projection:)`), called at most once per
  projection, root and handler invocation, and reads the states through `P`; a read without a projection passes none. The
  host never calls `Enumerate` of such a resolver.
- **Subscriptions.** A subscription names exactly one view, and the route refuses one that the owner does not share.
- **Watches.** A watch belongs to the view `ReadView` gives for its projection; without one it yields false. Only
  subscriptions of this view cover it, where the state schema's name and no name both mean the full state, and only its acceptance takes the
  membership afresh. The firing handle carries the watched projection.
- **Reports.** A `GesHandleChange` names the view its entry changed in with `Projection` (Swift `projection`), empty for the full state, and fires only the
  watches of this view. A network connection sets it for types with several views only.
- **Changes.** An operation names the projection of the handle it is written through
  (`GesChangeOperation.Projection`), whichever view the handle reads, so a projection the owner does not share is settled as
  `#unreachable`; `remove` of the whole store names none. Its [base](#change-bases) comes from the state read through that
  projection: a place it shows has one unless the projection takes it from inside a record and lacks it, while a whole entry has none, nor has an entry the
  view does not hold, since it may exist all the same.

`IsWatched` and `WatchedHandles` do not tell views apart. A type with an [`attached` line](Network.md#attached-types) has a name of
its own and one view, so both tell it apart from its root.

### Host reset

> **Since: 0.7.0**

`Reset()` (Swift `reset()`) discards all queued, delayed and active work and
returns the host to the loading state. It keeps the loaded Programs, their
instances, native handlers and subscriptions, the reusable VM and the random
generator, which is neither reseeded nor rewound. The random states of [prepared functions](#random-of-a-function) start again. It clears the runnable and
startup queues, delayed entries and [named timers](#named-timers), buffered
initialization outputs, a paused handler, the idle phase, the host's start result,
every instance's `StartResult` and the [state cache](#state-cache). The discarded entries are not reported
individually; the observer receives one `HostReset` instead. The initialization
of each attached instance is queued again in load order under new send IDs, which
keep counting, so a following `Start` runs it as the initial group and the
[Initial group](#initial-group) rules apply again. Until then `IsReady` is false
and the loading rules apply. Every [store subscription](#subscriptions) is released.

A reset is allowed on a loading, ready or failed host and between the frames of a
paused handler. A failed start has already detached its initial group, so a reset
after it yields a loading host without those Programs; the embedding loads them
again before the next `Start`. A reset is rejected while the host starts or pumps,
including from a native handler or another host callback, and from an observer or
publish-sink callback of a host operation outside pumping, such as `Detach` or a
captured context's `Emit` or `Publish`; the rejection changes nothing.

`Reset(keepStorage)` (Swift `reset(keepStorage:)`) also decides the host's
[storage](#storage) (*Since: 0.7.0*). By default every store the host keeps itself,
internal or [external](#sources), is emptied, the transaction log cleared, transaction ids start again at 1 and the VM
drops its cached handle states; with `keepStorage` the stores and the log keep their
contents; a paused handler has no unfinished block, since it
[never pauses inside one](#frames-and-transaction-blocks). Either way the declared store types, and the storage limit remain. Native sources and store files are never touched; the
host only forgets the states it read of them and their pending [reports](#sources).

## Random Ownership, Boundaries, and Limits

`MaxRandomScopeDepth` is the exact number of simultaneously active regular
random scopes permitted in one host. Zero permits no nested scope. On first use,
the generator allocates that many parent-state slots plus one reserved fault-gate slot;
the gate does not reduce the configured usable depth. Runtime boundary markers
are separate metadata and do not count as random scopes.

The host marks the random scope depth when every native or script handler starts.
An extension call adds a nested marker. A script marker remains active while its
VM execution is paused between frames, and may therefore be released on a
different thread from the one that created it. Markers and scope state are
ordinary host-owned heap state; they never use thread-local, async-local, or
native call-stack storage.

The first push beyond `MaxRandomScopeDepth` copies the current valid stream into
the reserved gate slot, latches a `MaxRandomScopeDepth` runtime-limit fault, and
uses the current state only as disposable work until the active boundary returns.
Further pushes increment only a suppressed-depth counter and matching pops
decrement it; neither operation may reach the valid parent stack. Random draws
after the fault cannot alter the saved stream. `Emit` and `Publish` attempted
while the gate is active are observed as rejected, and Publish does not invoke
the outbound sink.

At boundary release the generator restores the gate state, unwinds every regular
scope above the marker, and clears the gate. Bytecode observes a rejected push
immediately and stops the current handler. An extension or native handler is an
atomic trusted callback and cannot be preempted portably; the VM or host stops
the handler as soon as that callback returns. No exception is part of this
contract. The observer receives one runtime-limit event and the pump returns
`RuntimeLimitReached`; the host remains reusable.

A pop may not cross the innermost runtime marker. Crossing it is a runtime error.
A callback that returns with otherwise balanced execution but leaves scopes open
is also a runtime error, after the marker first restores the parent stream. If a
different runtime limit already aborted a script body before its generated pops,
marker cleanup is expected recovery and adds no second imbalance diagnostic.

## Function calls

> **Since: Unreleased**

An application calls an [exported function](Language.md#exported-functions) directly and has its result when the call
returns. `GesFunctionCaller` does so without a host, for functions that need nothing or only a context
([what a function needs](ProgramModel.md#exported-functions)). A loaded Program's instance does so [through its
host](#function-calls-of-a-host), for every function.

A caller is made from one Program, with an optional extension registry, external type registry, runtime limits and random
seed. `Prepare(name, labels)` finds the function and gives a prepared function, which is called any number of times. It fails
with `link.missingExportedFunction` for an unknown signature, with `link.functionNeedsHost`, whose message and place name the
reason, for a function that needs a host, with `link.missingExtension` or `link.missingExternalTypeConstructor` when the
function reaches an import the registries lack, and with `link.requiredRegisterCountExceeded` or
`link.requiredCallStackDepthExceeded` when it needs more than the limits allow. Imports that no prepared function reaches do
not matter.

A call passes the arguments in the order of the labels, either directly, up to six of them, or through the argument buffer
of the prepared function, which keeps each value until it is replaced or cleared. Another number of arguments is an error of
the application and raised as such. A handle with a ref is refused with `wire.unresolvedRef`, since only a host resolves it.

Every call ends with one status:

| Status | Meaning | Carries |
| --- | --- | --- |
| `Completed` | the function returned a value, which may be `nothing` | the value |
| `Failed` | it returned a [failure](Language.md#failures), its own or one it passed on | the failure |
| `Rejected` | the [commit](#transaction-of-a-call) at the end of a call through a host was refused; a call without a host never ends so | the reason |
| `LimitReached` | a limit ended it | `runtime.functionLimitReached` with the name of the limit in `symbol` |
| `Faulted` | a runtime error ended it | the diagnostic |
| `Refused` | the call is not allowed now, and nothing ran | the diagnostic |

Only a `Completed` call has an effect: a call with any other status sends nothing. The caller and everything it prepared stay
usable after each of them. A result also gives the number of executed steps, and stays valid after further calls. The caller
keeps no reference to the arguments, messages and values of a call after it, except what the application leaves in the
argument buffer.

`MaxExecutionSteps` limits the steps of one call. `Prepare` and each call may give another limit, which has to be positive;
that of the call wins over that of `Prepare`, and this over the runtime limits of the caller. A call may execute exactly as
many steps as its limit. All other limits are those of the caller.

One caller, with all it prepared, belongs to one thread at a time; several callers may share a Program and run at the same
time. A call of a function whose caller is running another call, from an extension or from the receiver of its messages, is
`Refused` with `runtime.functionBusy`. A caller touches no host, so native handlers and extensions may use one while a host
runs.

### Sends of a call

This section is about calls without a host; those of a host [hold more](#what-a-call-holds).

A function that sends needs a context, which the application passes with the call: a `GesContext` or its own
`IGesMessageReceiver` (Swift `GesMessageReceiver`) with `Emit(message)` and `Publish(message)`. Without one the call is
`Refused` with `runtime.functionWithoutContext`, before anything runs. A function that sends nothing ignores the context.

The messages of a call are held until the function returns. When it completes, the receiver gets them in the order in which
the function sent them; otherwise they are dropped. The answers a function reads are settled at the send:

- A `GesContext` belongs to a host, which answers as it would to a send at once, with its handlers, its queue and its sink. A held
  message counts against the queue: its place is reserved, and the next send sees the queue without it. A result-bearing send that
  finds the queue full ends the call with `LimitReached` and `MaxQueuedMessages`, a statement only drops the message, as in a
  handler. A held publication answers with `OutboundDeferred` when the host has a sink. One that holds a handle of an internal type
  ends the call with `Faulted` and `runtime.internalHandleOutbound`.
- For any other receiver every send succeeds.

What the receiver returns is ignored, as the function has its answers by then. An exception of the receiver leaves the call;
the messages behind it are lost, and the caller stays usable.

### Calls without a host

An extension function that the called function uses gets a `GesContext` of the call. It draws from the random state of the
function, counts against the limits of the call, and its sends are held with those of the function. When the call has no
context, they are not accepted, and the extension reads `false`. The host library (`:host.…`) needs a host.

A function may make and compare handles without a host. What only a host knows ends the call with `Faulted` and
`runtime.functionNeedsHost`, with the handle or the type in `symbol`, where the code did not show the read before
([Program model](ProgramModel.md#exported-functions)): the state of an object, `@cached`, `@resolved` and `@missing`, the root of an
entry and the [id of several values](Schemas.md#ids-of-several-values) of a type the Program does not declare or name there.

### Random of a function

Every prepared function has a random state of its own, which goes on from call to call and from which no other function
draws. With a seed it starts at FNV-1a 64 over the eight bytes of the seed, lowest first, and the UTF-8 bytes of the signature
ID, such as `draw(_,sides)`. So the values of a function do not depend on which other functions are prepared or called, and
preparing it twice gives the same values twice. Without a seed it starts at random. A call that does not complete keeps
what it drew.

A function that a host prepared without a seed starts at FNV-1a 64 over the eight bytes of the host's seed, the eight bytes of the load position of
its Program, both lowest first, and the signature ID. The load position counts the calls of `Load` on the host that succeeded, from 1. A host without a seed of its own takes
a random one for all its functions, and one with entropy bytes or a random sequence uses the seed it was given with them. A
[reset](#host-reset) starts the random state of every prepared function again. The stream of the handlers is never touched.

### Function calls of a host

> **Since: Unreleased**

`PrepareFunction(name, labels)` on the instance that `Load` returned prepares a function that may need the host, with an optional
step limit and an optional seed. Arguments, statuses, results, step limits and the argument buffer are those above. It is allowed at any time and fails as
`Prepare` does, except that the function may need a host. A call takes no context, since the host is its context; passing one is an
error of the application. In Swift the prepared function does not keep the host alive; when the host is gone, its calls are refused.

A call is allowed when the host is ready, the instance has [initialized](#loading-and-startup) and the host executes nothing. Messages may
wait in the queue, and a handler may stand [paused](#frames-and-transaction-blocks). Every other call is `Refused` and nothing
happens, not even at the observer:

- `runtime.functionBusy`: the host pumps, starts or calls the application. So a native handler, an extension, an observer, a listener,
  a commit writer, a publish sink, a source or resolver never calls into the host that called it. The code also stands for a
  transaction block that is still open because an observer threw, against its contract; the next frame, or a reset, ends the block.
- `runtime.functionNotReady`: the host has not started, its start failed, or the instance has not initialized or is detached.

Only the host that executes refuses. A call may reach another host, whose function may call a third one, at any depth.

A call runs outside the pump. It takes no message from the queue, fires no timer, ends no lease and does not move the time: it reads the monotonic and
the [wall clock](#wall-clock) once when it begins and keeps both readings, also when the application sets a clock in a
resolver. What became due before it waits for the next frame; a `cancel` of the call still finds it. The application may move the clocks between
a paused frame and the call; the paused handler keeps the reading of its message.

A call has a [state cache](#state-cache) of its own, empty when it begins. Its steps, limits and random draws are not those of a handler, and
`ExecutionResult` counts none of them. A handler that stands paused beside the call reads the new state of what the
call changed when it goes on, and its next block works on it. Values it bound before stay as they are.

The observer hears `FunctionCallStarted(function)`, then everything the host reports for the call, its messages included, then
`FunctionCallCompleted(function, status, steps)`. Beside a paused handler both stand between `DispatchStarted` and
`DispatchCompleted` of that handler.

### Transaction of a call

All [transaction blocks](#transactions) of one call are one transaction. When a block ends, it is checked at once, against what the blocks
before it left: field rules, roots, keys, sources and the storage limit. An accepted block is visible to every later read
and block of the call, a rejected one drops its own changes only, and the script reads the outcome of each as usual. Nobody else
sees anything before the function has returned.

Then the host commits what the blocks left, once. The [commit writer](#commit-writer) or the native source hears one transaction with the final
state of each entry that differs, the entries get one new revision, and the store listeners, the watchers and with them the network
hear one commit. When nothing differs in the end, neither the writer nor a listener is called.

Reads of an entry of the host's own storage that a block changed already show the revision the commit gives, unless later blocks change
the entry back. A native source hears of the call only at the commit, so a changed entry of a versioned type shows no version until then. The blocks
of a call together may write what one block may write, the host's own storage or one native source; a block that would add another
is rejected with `#severalSources`.

A call that does not complete changes nothing. That holds for a function that returns a [failure](Language.md#failures), for a limit, for a runtime error and
for a commit the writer or the source refuses. The last gives `Rejected` with the reason, `#sourceFailed` or `#documentLimit`; the function
had read its blocks as applied, so only the caller learns of it. Afterwards the stores, the log, the keys, the timers, the
queue and the subscriptions are as before the call. A [fatal error](Diagnostics.md) of the writer or the source ends the call with `Faulted` and its
diagnostic, and the host no longer knows what is stored.

**Ids.** The accepted blocks share one transaction id, taken by the first of them. Every rejected block and every change request takes one of its
own. The numbers go on from the log and count only when the call completes. `@Transaction` shows a block as `#applied` within the call as soon as it is
accepted. A [key](#idempotency-keys) works across the blocks of a call and counts from the commit on.

**Observer.** The transactions of a call are reported before `FunctionCallCompleted` in the order of their ids: `TransactionCommitted` with the bytes
of the whole call and `TransactionRejected` for each rejected block. For a call that did not complete, only the rejected blocks and a
refused commit are reported, with id 0, since they enter no log.

**Change requests.** A block for a type [another host owns](#change-requests) is a request of its own and leaves with the messages
of the call. Within the call it is pending. It counts against the pending transactions of the host and not as a source of the call. The
[leases](#leases) of an entry refuse the requests of others, not the blocks of a call, as for a handler.

After the commit nothing takes the call back. An error of a listener, a watcher or a route reaches the observer, and the call is `Completed`.

### What a call holds

Everything that acts beyond the stores waits until the call completes: `emit` and `publish` in every form, `cancel`, `subscribe`, `unsubscribe` and
change requests. After the commit the host does it in the order of the script, before the caller has the result; a call that does not complete drops it. The
messages are then delivered by the pump as usual, and get their [send ids](#send-ids) at that point.

The answers a script reads are those it would have got at once, with everything the call holds already in place:

- `cancel` finds the timers and [deferred sends](#deferred-sends) of the instance and those the call has set, and not those the call has
  cancelled or replaced. A named send replaces what bears the name at that point.
- `subscribe` and `unsubscribe` see the [targets](#subscriptions) as the call has left them. For a new target the route is asked whether it would
  take it (`CanSubscribe`, Swift `canSubscribe(_:)`, true by default); the subscription itself follows with the release.
- `MaxQueuedMessages` and `MaxNamedTimers` count what is held. The places are reserved, so what the script was told is queued finds
  its place. What the commit itself triggers, such as a watcher that fires, cannot take them and meets the limit instead.
- A send whose result is read and that finds the queue full ends the call with `LimitReached`; a statement drops the message, which the host
  reports at the release, as for a handler.

A deferred send begins to watch when it is released, after the commit. A change of the call itself therefore does not fire it, but a
condition that holds by then fires it at once.

## External Type Boundary

External types use two deliberately separate inputs. Compilation receives their
declarations from [imported schemas](Schemas.md#external-types-in-scripts) (**Since: Unreleased**),
which contain only declarative type, field,
constructor, parameter, and signature data and no executable
bindings. The resulting program stores only portable external-constructor import
bindings; it never stores a declaration.

Host linking receives an `IGesExternalTypeRegistry` that resolves a
constructor import to an `IGesExternalTypeConstructor`. A resolved
constructor must report exactly the definition requested by the import. Runtime
values cross the portable boundary as `IGesExternalValue`, exposing
their declarative definition and field values without exposing a platform host
object.

A constructor or a field accessor may likewise throw
`GesExtensionFaultException` or an unanticipated exception; see
[Diagnostics](Diagnostics.md) for the resulting codes and contract.

The C# bridge implements the registry. Its
reflection metadata, attributes, CLR instances, field delegates, conversion,
and constructor invocation remain entirely inside `CSharpBridge`. Portable JSON
conformance uses a fixture schema, a manual constructor registry, and a value
implementation and therefore does not depend on C# reflection.

## Handles

> **Since: 0.7.0**

A [handle](Language.md#handles) refers to an object outside the host. Like external types, handles use two separate
inputs: compilation receives the declarative [handle types](PublicApi.md#handle-api), and the host receives one
resolver per handle type that reads state. GES never owns, stores or changes the objects; it reads them. A
[store](Documents.md#the-store-model) is such a resolver, so a host holds at most one store per handle type.

**Program and link.** A Program records every handle type it names, with the [link hash](Schemas.md#canonical-form) of
the declaration the compiler used, which covers its state schema, and whether the Program reads state of that type: a
plain member, which is no [meta member](Language.md#handle-meta-members), or a cast of a statically typed handle to the state schema or, **Since:
0.7.0**, to one of its projections; a cast of any other value reads no state. *Since: 0.7.0 —* `@id` of a
statically typed handle whose id, or whose root's id, holds [several values](Schemas.md#ids-of-several-values) counts as
such a read, since the host's type gives its value. Load compares each recorded link hash with
the host's catalog, if one is configured, and fails with
`link.mismatchedHandleType` on a difference. A type whose state the Program reads needs a resolver, otherwise Load
fails with `link.missingHandleResolver`, located at the first instruction that reads the type's state as
[link call sites](Diagnostics.md#link-call-sites) describe. Comparing, `is`, Map keys, timer names and passing a handle on
need no resolver. A read whose handle type is not statically known, such as `.@Root` or a state cast of an untyped
value, is not recorded; at run time it resolves through the type's resolver when the host registered one and otherwise
reads the object as missing, so it gives `nothing` without a fault.

**Resolution.** Reading state resolves the whole object lazily, the first time a handler reads it. The resolver
receives the handle, with its version if it carries one, and answers synchronously with exactly one of:

- the state as a Record of the state schema, optionally with the object's version;
- the state as `.gesd` document text, whose [schema header](Documents.md#schema-header) must name the state schema,
  optionally with the version;
- *missing*: the object does not exist, so every state read gives `nothing` and `h as :State` gives `nothing`.

The host checks the answer against the state schema as [document checking](Schemas.md#document-checking) does, with
defaults applied. *Since: 0.7.0 —* A Record answer may hold the [geometry library's](PublicApi.md#geometry-library)
`:Box`, `:Poly` and `:Disc` values wherever the schema declares that shape, at any depth; each is checked as the document
form of that field, so a unit, an axis or a radius outside the field's block fails like a document, and a shape where the
schema declares none fails. The host then adds the state's [computed fields](Schemas.md#computed-fields) in declaration
order, as decoding does, so `h.field` and `h as :State` read them; an answer that sets one fails, and the
[content hash](Schemas.md#content-hash) stays over the stored fields. This holds for every state that is not the host's
own: resolvers, store files and external stores. A writable source's `Commit` takes, and an external store keeps, only
the stored fields at every depth. *Since: 0.7.0 —* A generated model gives exactly that value through
`ToStoredValue()` (Swift `toStoredValue()`, [PublicApi](PublicApi.md#schema-code-generation)), so a resolver, a `Commit`
or a store's `Put` takes a model's value as it is; its `ToGesValue()` carries the computed fields and fails as a Record answer. The
host computes each computed field once, from the stored fields alone. *Since: 0.7.0 —* The host checks a value
answer directly on the value, with the same rules that check a [document](Schemas.md#document-checking): it accepts exactly the
states whose printed document would read and fit, without printing one. A state that does not fit, a document that does not read or names another schema, and an answer
without a result fail with `runtime.invalidHandleState`. A resolver that throws or reports a failure fails with
`runtime.handleResolveFailed`. Both stop the handler like an extension fault. A resolver failure is classified like an
[extension failure](PublicApi.md#diagnostics-and-failure-transport): a fatal runtime failure (C#
`GesFatalRuntimeException`, Swift `GesFatalRuntimeError`), such as an `ExtensionFaultException` with its own code,
propagates unchanged, and every other one becomes `runtime.handleResolveFailed`; the same holds for `ResolveRef`. An attached or keyed handle is resolved by its own type's resolver alone; when an
attached handle carries no root version, the resolver may pass the root's version it delivered.

**Versions.** For a type `versioned by hash(#ges)` GES computes the [content hash](Schemas.md#content-hash) of the resolved
state; a resolver need not pass one. For every other versioned type the resolver passes the version it delivered;
when it passes none for a state, the version the handle carries applies, because the resolver answered for it, and a
handle that carries none fails with `runtime.invalidHandleState`, because no receiver could cache the state. A
*missing* answer needs no version. A passed version that differs from the computed hash, or from the version the
handle carries, fails with `runtime.handleVersionMismatch`. A resolver of an unversioned type passes none: *Since:
0.7.0 —* `SetState` or `SetDocument` with a version other than Nothing rejects the call itself with an invalid
argument (C# `ArgumentException`, Swift `GesApiError.invalidArgument`) whose message names the type, such as `@Profile has
no version.`, so a resolver that lets it escape fails the read with `runtime.handleResolveFailed`. A handle read without a version
picks up the resolved version for `as :State` and later reads in the same handler, but `h.@version` keeps
reporting the version the value itself carries.

**Ids of several values.** *Since: 0.7.0.* A handle of a type with an [id of several
values](Schemas.md#ids-of-several-values), or of one that takes such an id from its root, names an object only with the canonical
text. With any other Text it reads as *missing* without a call of the resolver, its [ref](#handles) finds no version, it has no parts, a
subscription to it is refused, and a verb on it rejects the transaction with `#typeMismatch`, also in a change request. A
resolver or source that lists one fails with `runtime.handleResolveFailed`; a change it reports for one is ignored.
*Since: Unreleased —* A host whose scripts only read `@id` of such handles, never their state, still registers the type,
because the Program does not hold the form of the id. A resolver that answers *missing* is enough, and it keeps the link check of
the type:

```csharp
sealed class IdsOnly : IGesHandleResolver
{
    public void Resolve(GesHandleResolveCall call) => call.SetMissing();
    public GesValue ResolveRef(GesHandle handle) => default;
}

builder.WithHandleResolver(schemas.HandleType("Stock"), new IdsOnly());
```

```swift
struct IdsOnly: GesHandleResolver {
    func resolve(_ call: GesHandleResolveCall) throws { try call.setMissing() }
    func resolveRef(_ handle: GesHandle) -> GesValue { .nothing }
}

try builder.withHandleResolver(IdsOnly(), for: schemas.handleType("Stock"))
```

**Projections.** *Since: 0.7.0.* A handle that a parameter or field of type `@Name(:P)` bound carries the
[projection](Schemas.md#projections) `P`; reading its state passes `P` to the resolver (C# `call.Projection`, Swift
`call.projection`, absent for the full view). The resolver answers with the state of the whole object, which the host
converts to `P`, or with a Record or document of `P` itself; the host checks the answer against the schema it names and
then against `P`, so a resolver that knows the projection may deliver less. For a type `versioned by hash(#ges)` the version is the
content hash of the projected Record; a revision or owner's hash is the object's. A passed version is compared with the
version of what the resolver delivered: the full state's hash for a full state, the projection's for a projected one.
Narrowing to a pinned projection computes that projection's version in the same way when a parameter binds, and
reads the object as missing when the resolver answers *missing* or *not visible*. Narrowing to an unpinned view drops
the version and resolves nothing. A handle with a projection that reaches a parameter or field of a wider view, which
only an untyped value can, binds `nothing`. A plain Record converted with `as :P` is projected with the schema of the
host's registered handle type that has `P`, without a resolver call; its Program links only with that resolver
(`link.missingHandleResolver`).

Through a [filtered projection](Schemas.md#filtered-projections) the host tests the rule on the state the projection
reads: an object that fails it reads as *missing* through that view and has no version, and narrowing to the view binds
`nothing` for it. A resolver that answers with a Record or document of the filtered projection itself is trusted to
deliver a member of the view; the host does not test the rule on that answer.

**Parties and visibility.** *Since: 0.7.0.* Each read names the party it is for (C# `call.Party`, Swift
`call.party`): 0 for the host itself, otherwise the host-local number that a [network](Network.md) assigns to a
connection. A resolver may answer *not visible* (`SetNotVisible`, Swift `setNotVisible()`) when that party may not see
the object at all. The script cannot tell it from *missing*: every state read gives `nothing`, so the answer does not
reveal that the object exists. The host reports it to the observer with the diagnostic code `runtime.handleNotVisible`,
which no handler sees and which does not stop the handler. A not-visible answer is cached like a missing one.

**Batches.** *Since: 0.7.0.* The first state read of a handle that is an element of a List the handler's message
delivered, at any depth of its arguments, resolves that List's other elements of the same type and projection that are
not cached yet, together: the host calls the resolver's batch entry once (C# `ResolveMany`, Swift `resolveMany`) with
all of them, the read handle first and the rest in List order, and caches every answer. Each element is answered with
one of the answers above and checked alone, so one invalid answer fails the handler as a single read does. The default
batch entry resolves each handle on its own, in that order, so a resolver need not implement it. Handles that the
handler builds or takes from other values resolve one by one.

**Cache.** Each handler invocation owns one cache keyed by handle type, identity, carried version and projection. Every state
read of the same object in that invocation, including across pauses, uses the first answer, so a handler sees one
consistent state per object. A full state answer also serves later reads of the same object through any projection,
which the host derives from it, unless the resolver keeps [several views](#several-views). The cache starts with the states of the message's
[resolved arguments](#resolved-arguments) and ends with the invocation. Between handlers the host keeps only the
[state cache](#state-cache), which lends no state without asking the resolver; nothing is shared between hosts. Cached
states are immutable values, so entries, and the values a handler took from them, may share storage.
Resolvers are called only from script execution on the host's serial path, never from loading or the pump itself.
A resolver call never pauses the handler.

**Refs.** A handle read from a document may carry a ref instead of a version. `ResolveRef` (Swift `resolveRef`)
asks the type's resolver to turn it into a version and returns the handle with that version; a handle without a ref
returns unchanged. A resolver that answers Nothing knows no such ref, and `ResolveRef` returns no handle (C# null,
Swift nil). An attached handle's ref is its root's and resolves through the attached type's resolver; a keyed handle's ref is its own. A resolver of a type
without refs need not implement `ResolveRef`: the default reports an API error, which the host reports as
`runtime.handleResolveFailed`. A ref never reaches the VM: `Receive`, `Emit`, `Publish`, extension results and external field
values reject a value that contains one with `wire.unresolvedRef`, before anything is enqueued.

**Wire.** A schema-encoded handle carries its identity and, for `@Name~`, its version; the state never travels.
Network routes `owns` declare which side holds the objects of a type; the owner answers index and resolve requests for
its stores and the other side resolves from a cache that a session fills, as [Network stores](Network.md#stores)
specifies.

A state holds a [failure](Language.md#failures) only where its schema has a [`:Failure` alternative](Schemas.md#failures). Elsewhere one in the
answer of a resolver, source or model or in a loaded document becomes a plain `nothing` before the state is checked. Scripts compare
failures as `nothing`, but a state is data: its content hash, its change bases, its deltas, the revisions and the notices of a store
tell two failures with different tags or details apart, and a failure from `nothing`. *Since: Unreleased.*

### Model answers

*Since: 0.7.0.* A resolver may answer with a generated [model](Schemas.md#model-types) instead of a Record: C#
`call.SetState(model)` or `SetState(model, version)` with an `IGesModel`, Swift `call.setState(model, version:)` with a
`GesModel`. The model must be of the state schema, of the read projection or of a projection between them, as a Record
answer may be: its `SchemaName` names that schema and its `SchemaHash` must equal the hash the host's schema set has for
it, otherwise the read fails with `runtime.invalidHandleState`. The host takes the model's `ToGesValue()` (Swift
`toGesValue()`), which already holds the defaults and the computed fields and leaves out absent optional fields as a
state does, as the state without checking it, since generated code holds only values of its schema. A model written by
hand follows the same form. *Since: Unreleased.* A model that holds [added fields](Schemas.md#models-of-open-schemas) is the
exception: which ones the schema has is a matter of the host's set, so the host checks its stored value like a Record answer, with
defaults and computed fields, and one its handle type does not know is `runtime.invalidHandleState`. A model of a wider schema is narrowed as a full state is, and versions
follow the rules above. For a type `versioned by hash(#ges)` without a passed version the host computes the content
hash of that value, a canonical encoding and a hash per answer; a resolver that knows the hash passes it instead. The
host trusts a content hash passed with a model as it trusts the model, without computing it again, so a wrong one is
the version of the state; only with model checks it computes the hash and a passed one that differs fails with
`runtime.handleVersionMismatch`. *Since: 0.7.0.* The content hash of a projected view of a model state, when the
read projection is narrower than the model, is always computed.

The model's value may be a [lazy Record](PublicApi.md#lazy-records), as a generated model's is
([lazy model values](Schemas.md#lazy-model-values)): a snapshot of the model taken when the host calls `ToGesValue()`,
which later changes of the model do not change. The host keeps it lazy ([lazy Records](#lazy-records)). It reads a field of it for each member a script reads and never builds its full map for a
version it compares by value (`revision`, `sha1`, `sha256`). An unfiltered projection of it, to the read projection or
for `as :P`, is again a lazy Record over it; a filtered projection's rule reads the full state. The content hash of a
`hash(#ges)` type, which the host computes when it takes the answer, reads the fields it covers without building the
full map, so a later whole use still charges it. A Record answer is checked and
normalized like any Record, also when it is lazy.

A host built with `WithModelChecks(true)` (Swift `withModelChecks(true)`) checks a model answer like a Record answer: it
takes the model's `ToStoredValue()` and applies the schema rules, the defaults and the computed fields, so a resolver
test sees the failures a Record answer would give. Model checks are off by default.

Native code that wants a resolver's answer creates its own call (C#
`new GesHandleResolveCall(handle, handleType, projection, party)`, Swift
`GesHandleResolveCall(handle:handleType:projection:party:)`, both optionally with the held version and the
[party values](Network.md#party-values) a network connection passes as `PartyValues`, Swift `partyValues`, an empty
Map otherwise), passes it to the resolver and reads the model through
`call.Model` (Swift `call.model(as:)`); the host offers no read of its own for native code.

*Since: 0.7.0.* A resolver's answer depends only on the inputs of its call: the handle, the handle type, the
projection, the party, the party values and the held version. An asker may answer several reads with equal inputs by one
call, as a network owner does for the connections of a [push round](Network.md#push-work); a resolver that reads other
state of a reader, such as the client it believes to be current, sees one call for all of them. What differs between
readers belongs into their party values.

### Unchanged answers

*Since: 0.7.0.* A read of a versioned type passes the version of the answer the asker holds for exactly this read,
handle, projection and party, as `HeldVersion` (Swift `heldVersion`); it is Nothing when the asker holds none and always
for a type without versions. While the object has not changed since that version for this read, the resolver may answer
`SetUnchanged()` (Swift `setUnchanged()`), and the host keeps the answer it holds without a new state, check, hash or
copy. The resolver decides this per read, so the version it compares must cover everything its answer depends on.
GES's own projections, filtered ones included, are a function of the state, the party and the rule, so a version of the
state covers every view of it. A network owner's [visibility rules](Network.md#visibility-rules) also read the
connection's party values, but the owner tests them on each answer itself and reads without held versions after the
values change, so a version of the state covers those answers too. A resolver whose answers also depend on other data,
such as relations between parties or the party values it reads itself, passes versions that cover them or does not
answer unchanged. An unchanged answer to a read that holds no version fails
with `runtime.invalidHandleState`.

The held version is the version the resolver passed with the held answer or, for a type `versioned by hash(#ges)`
without a passed version, the content hash the host computed of it. Native code that calls a resolver itself passes the
version it holds to the call's constructor and reads `Unchanged` (Swift `isUnchanged`) afterwards.

### State cache

*Since: 0.7.0.* A host holds the states of versioned types across handlers, so that the first read of an object in
a later handler can pass a held version and the resolver can answer [unchanged](#unchanged-answers):

- **Entries.** An entry is keyed by handle type, identity, projection and party and holds the last checked state of that
  read with its version. Only answers with a state and a version are held: a type without versions is resolved anew in
  every handler, a missing or not visible answer drops the entry, and the host's own [stores](#storage) are not held. A
  read of a pinned handle uses an entry only when it holds that version.
- **Reads.** The first read of an object in a handler invocation, alone, in a batch or for a message's
  [resolved arguments](#resolved-arguments), passes the held version and replaces the entry with the answer; an
  unchanged answer keeps it. Within the invocation its own cache answers every later read as before.
- **Limit.** `WithHandleCacheLimit(entries)` (Swift `withHandleCacheLimit(_:)`) sets the most entries, 1024 by default;
  0 holds none and a negative limit is rejected. Beyond it the least recently used entries go. The entries a running or
  paused handler has read stay until it ends, so the count may exceed the limit meanwhile.
- **Diagnostics.** `HandleCacheCount` (Swift `handleCacheCount`) is the number of entries, `HandleCacheEvictions`
  (Swift `handleCacheEvictions`) how many the limit has dropped since the host was built.
- **Forgetting.** `ForgetHandleStates()` drops every entry, `ForgetHandleStates(typeName)` those of a type and
  `ForgetHandleStates(handle)` those of one object, of every projection and party (Swift `forgetHandleStates()`,
  `forgetHandleStates(of:)` for a type name or a handle). A committed transaction and a
  [reported change](#sources) drop the entries of the objects they change, and a [reset](#host-reset) drops them all. A
  handler that has already read a state keeps it.

### Resolver authority

> **Since: 0.7.0**

A resolver declares its authority (C# `Authority`, Swift `authority`, a `GesHandleAuthority`):

- **Authoritative**, the default: the resolver reads the objects themselves, such as the owner's store, and makes its
  host the [owner](Language.md#ownership) of its type, read only unless it is a writable [source](#sources). Every read is
  current, so `h.@resolved` is true; `h.@cached` and `h.@missing` tell whether the object exists.
- **Cache**: the resolver reads a local copy of another side's objects, such as a [network cache](Network.md#stores).
  A read answers from the copy and may be stale. Only the handles of a message's snapshot, which its
  [resolved arguments](#resolved-arguments) filled, and a pinned handle that the cache holds in exactly that version count
  as resolved.

`Contains` (Swift `contains`) answers whether the resolver holds an object, with the version the handle carries if it
carries one; `nothing` (C# null, Swift nil) lets the host find out with a state read. The host asks it for `h.@cached`,
`h.@resolved` and `h.@missing` and never for anything else. These answers depend on the receiving host's cache, so a
script that branches on them is not deterministic on receivers ([meta members](Language.md#handle-meta-members)).

### Resolved arguments

> **Since: 0.7.0**

A handler parameter marked [`resolved`](Language.md#resolved-parameters) needs the current state of its argument before
the handler runs. The Program records the positions of these parameters per handler; a message whose captured handlers
mark none is queued as before.

- **Asking.** When a message whose handlers mark `resolved` arguments is enqueued, the host asks each cache resolver
  for the current state of those arguments, in one batch per resolver (C# `ResolveCurrent`, Swift `resolveCurrent`).
  Each call answers as a state read does, or *pending* when the answer is not current yet; the resolver keeps the
  waiter and calls its `Arrived` (Swift `arrived`) from the host's serial path once anything it waited for has
  arrived. The default `ResolveCurrent` answers every call through the batch entry. Authoritative resolvers are not
  asked at enqueue time; their state is read when the message is dispatched, once per message.
- **Holding.** A message with a pending answer is held outside the queue. `Receive(message, source, route,
  latestReplaces)` (Swift `receive(_:source:route:latestReplaces:)`) receives a message on an ordered route of one
  source, such as a connection's channel: while a message of a route is held, every later message of that route is held
  behind it, also one that needs no state. A message received without a route, and every local send, is held alone and
  holds back nothing. Held messages count towards `PendingMessageCount` and `MaxQueuedMessages`; `HeldMessageCount`
  (Swift `heldMessageCount`) reports them alone. While messages are held and nothing else is due, a pump reports
  `Waiting`.
- **Release.** After a waiter reports an arrival, the next frame asks again for the calls still pending, before due
  delayed work is promoted. A call asked again reports `Repeated` (Swift `isRepeated`), so the resolver can tell that an
  answer that arrived since it answered pending is current; a [network cache](Network.md#stores) answers it from the
  cache once its request is answered. It queues every held message whose answers are complete, in route order: a message whose
  answer is still pending blocks the later messages of its route. Unrouted messages are queued in hold order.
- **Latest replaces.** A message received with `latestReplaces` drops the held messages of its route with the same
  signature before it is held itself, and before the queue limit is checked, so it also finds room in a full queue; each
  dropped message is reported through `MessageDiscarded` with its send ID. The complete messages that then lead the
  route are queued in route order, since no dropped message blocks them any more.
- **Dropping.** `DiscardHeld(source)` (Swift `discardHeld(source:)`) drops the held messages of one source, for example
  when its connection closes, and reports each through `MessageDiscarded`. A host reset drops all of them.
- **Snapshot.** The answers become the message's snapshot. Before each handler of the message runs, the host reads the
  state of its `resolved` arguments from the snapshot, resolving an authoritative resolver's handles once into it, and
  seeds the handler's [cache](#handles) with the snapshot's states, so every handler of the message reads the same
  state. A handle without a registered resolver counts as missing. Handles nested in the states are not resolved.
- **Skipping.** When a `resolved` argument of a handler is missing, that handler does not run. The host increments
  `SkippedDispatchCount` (Swift `skippedDispatchCount`) and reports `DispatchSkipped` (Swift `dispatchSkipped`) to the
  observer with the message's send ID, the handler's signature and the zero-based position of the first missing
  argument; the message's other handlers run. An invalid answer or a failing resolver, a fatal runtime failure included,
  fails the handle for the whole message: each handler that marks it records `runtime.invalidHandleState`,
  `runtime.handleResolveFailed` or the fatal failure's own code for itself, naming the handle, and is skipped the same
  way. A cache resolver that fails while a message is received fails its handles in the message's snapshot, so nothing
  escapes `Receive` and the message is not dropped. A message whose handlers are all skipped counts as delivered.

### Stores

> **Since: 0.7.0**

A [store read](Language.md#stores) asks the resolver of the type for its handles (C# `Handles`, Swift `handles`):
with no root for every object of the type, with the root's handle, without version, for the parts of one root. The
resolver answers in any order, and the host checks the answer and sorts it into key order:

- **Not enumerable.** The default answer, no list (C# null, Swift nil), means the type does not enumerate, and the read
  gives `nothing`. A type without a resolver, and a root value that is no handle of the root type, give `nothing`
  without a call.
- **Checks.** Every handle must be of the read type, with a part exactly when the type has one, and of the given root; none
  may appear twice. A failed check or a throwing resolver fails the handler with `runtime.handleResolveFailed`, naming
  the type. Versions and projections of the listed handles are dropped.
- **Projections.** A read through `@Name(:P)` lists the same handles and narrows each state to `P` like a parameter
  of that view; through a filtered projection it lists only the objects that pass the rule and reads the state of every
  listed handle, also for `[:count]` and `[:keys]`. The resolver is asked for the full states.
- **Stores read from files.** A [store](Documents.md#stores) the host registers as a resolver lists every entry; its
  type has no parts, so a root lists none.
- **Cache.** The host asks once per type and root and handler invocation, also across pauses, and every later read of
  the same store in that invocation reuses the answer. `[:values]` and `[:entries]` read the states of the listed
  handles through the [cache](#handles), resolving the uncached ones in one batch in key order; a
  [lazy read](Language.md#lazy-store-reads) resolves them as the iteration reaches them, up to 32 at a time.
- **Enumeration.** A resolver may also enumerate its entries with their states in key order (C# `Enumerate`, Swift
  `enumerate` returning a `GesHandleEnumeration`); the default, no enumeration, lists through `Handles` as above. A
  read of states, the first of its type and root in the invocation, prefers the enumeration: a lazy read takes one
  entry at a time, any other read drains it. Every read of the same type and root while the enumeration runs, keys and
  count included, shares it, so the invocation enumerates once. The host disposes (Swift: releases) the enumeration
  when it completes, fails, its last lazy read ends early, a commit changes an entry of its type or the invocation
  ends, also by a fault; a later read then enumerates afresh. A read still running when a commit ends its enumeration
  fails with `runtime.handleResolveFailed` once it needs an entry beyond those already read, also when the source had
  none left, because the host asks an ended source nothing more. Each handle must be of the read type and root and come
  strictly after the one before it in key order; each state is checked like a resolver's answer, a version on the
  handle being its state's version, and kept for the invocation unless it already holds one. A throwing enumeration or
  a failed check fails the handler with `runtime.handleResolveFailed`. A completed enumeration is the invocation's
  answer for the handles, so later reads reuse it. `GesStore` and internal stores enumerate; a view of a network cache
  does not. A native source enumerates the state of the batch it last reported plus the host's own commits, like its
  reads ([Sources](#sources)).
- **Compiler.** A host may tell the compiler which types enumerate (C# `GesProgramBuilder.WithEnumerableHandleTypes`,
  Swift `withEnumerableHandleTypes`); a store read of another type then compiles with the warning
  `validate.handleTypeNotEnumerable`. Without it the compiler does not warn.

### Sources

> **Since: 0.7.0**

A host has at most one *source* per handle type; it decides whether the host [owns](Language.md#ownership) the type and
whether transaction blocks commit to it. The builder registers it, and a second registration for a type that already has
a source is an argument error; a native source for a type a loaded Program declares fails `Load` with
`link.mismatchedStoreType` ([Internal stores](#internal-stores)).
A Program with a [change request handler](Language.md#change-requests) fails `Load` with
`link.invalidChangeRequestHandler` unless the host holds an owned source of the handler's type that takes change
requests: a writable source, or a read-only one with a participant ([Change requests](#change-requests)).

| Registration (C#; Swift in [PublicApi](PublicApi.md#handle-sources)) | Source | Blocks that write it |
| --- | --- | --- |
| `WithHandleStorage(type)` | the host's own storage, counted and reset like internal stores | commit |
| `WithHandleSource(type, source)` | a writable native source, an authoritative `IGesHandleSource` | commit, then `Commit` |
| `WithHandleResolver(type, resolver)`, authoritative | a read-only source: an engine's state, store files | rejected with `#readOnly` |
| `WithLeases(leases)` | the leases of a [lease type](#leases-in-a-host), read-only | rejected with `#readOnly` |
| `WithHandleResolver(type, resolver)`, cache | none: another side owns the type | rejected with `#notOwned` |
| nothing | none | rejected with `#notOwned` |

Only external types with a state take these registrations; the host's storage keeps revisions or content hashes, not
SHA digests.

- **One source per block.** A block writes the types of at most one source: the host's own storage, internal stores
  included, counts as one source and each native source as another. A block that writes more is rejected as a whole with
  `#severalSources` when it commits, before any record rule, the storage limit or a `Commit`, so a commit is all or
  nothing. Only a row that changes its entry writes a source: one that removes a missing entry or leaves every field at
  its current value counts for none. Work that spans several sources belongs to several blocks.
- **Commit.** After a block passed every verb, record rule and the [storage limit](#transactions), and before it takes
  its transaction id, the host passes the writable source the changes of its type in one `Commit` call, in key order (a
  [commit writer](#commit-writer) of the host's own storage gets them in application order),
  each with its kind (`Created`, `Changed`, `Removed`) and its normalized state. Reads of the committed entries show the new
  states at once, and the host fires the block's watchers once, as for an internal store. A source never reports its
  commits back. A throwing `Commit` rejects the block with `#sourceFailed`, and the host changes nothing. The throw
  promises that the source kept nothing; a source that cannot tell throws a fatal exception, with the consequences of
  a [commit writer's](#commit-writer). A block that writes an entry its source answers *not
  visible* for is rejected with `#sourceFailed` before any `Commit`.
- **Reports.** A native source reports the changes it makes itself with `ReportChanges(changes)` (Swift
  `reportChanges(_:)`), one batch per call, from the host's serial path. The next frame applies the batches in report
  order between messages: it forgets the states the host read of their entries and fires the watchers of each batch once,
  as one committed block does, without a transaction log entry. An empty batch fires nothing, and a change of a type
  that has neither a native source nor a change route ([cache changes](#subscriptions)) is an argument error. Between reports a native source reads unchanged: a source that changes
  an entry reports it before the host's next frame, so the reads and watchers of one frame see one state. The host keeps
  the states it read for one handler invocation and asks the source again after a report.
- **Watches.** When a [deferred send](Language.md#deferred-sends) starts or stops watching a type with a native source,
  or a [subscription](#subscriptions) target of the type gains its first or loses its last holder, the host calls the
  source's `WatchesChanged(host)` (Swift `watchesChanged(_:)`, default nothing), so it can report only what is watched
  or subscribed: `IsWatched(typeName)` tells whether a send watches or a subscription holds the type,
  `WatchedHandles(typeName)` lists the watched or subscribed entries and roots in key order, or none (C# null, Swift nil)
  when a send watches or a subscription holds the whole store. A source need not tell watches from subscriptions. A throwing
  `WatchesChanged` is reported to the observer as `runtime.handleResolveFailed`. Whether `on creation of` or `on removal
  of` holds already as the send runs is a read of the entry, with the handler's party and the invocation's states: an entry
  answered *not visible* holds neither, so only a later change fires; a throwing source fails the handler with
  `runtime.handleResolveFailed`. `WatchedHandles` lists each entry once, without version, ref or projection.
- **Network.** The side of a [network](Network.md#stores) that `owns` a type registers an authoritative resolver for it;
  a cache is an argument error.

### Store listeners

> **Since: 0.7.0**

A *store listener* is native code that hears the changes of one type the host owns, for example a connection that
pushes them to its subscribers. The builder registers it with `WithStoreListener(typeName, listener)` (Swift
`withStoreListener(_:for:)`). A type may have several listeners, for example the connections of a server and a writer of
files; the same listener object twice for one type, the type `Transaction`, and a type with a change route or a cache
resolver in the builder are argument errors, as is a later route or cache resolver for a type with a listener. An
internal type is named before a Program declares it.

- **Calls.** After each commit that changed the type, the host calls the listener's `StoreChanged(typeName, created,
  changed, removed)` (Swift `storeChanged(_:created:changed:removed:)`) once, with the keys of the entries the commit
  created, changed and removed, each list in application order. A commit is a transaction block, an accepted
  [change request](#change-requests), a [compensation](#compensation) or a [store load](#loading-stores); a batch a
  native source [reports](#sources) counts as one commit too. A commit that leaves the type unchanged calls nothing.
  The host owns the lists; they are valid only during the call.
- **Reset.** `Reset()` without keeping the storage calls the listeners of each type of its own storage that held entries
  once, after the host is back in the loading state, with all of them as removed and the other lists empty, in code-point
  order of the type names; so subscribers drop them. `Reset(keepStorage: true)` calls nothing.
- **Order.** The listeners hear a commit before its watchers fire, one call per changed type in the order the commit
  first changed each type. The listeners of one type hear the same lists in the order of their registration.
- **Failure.** A fatal exception propagates like one of a native handler, and the type's later listeners are not called.
  Any other exception is reported to the observer as `runtime.storeListenerFailure`; the next listener still hears the
  lists, the commit stands and the host goes on.

## Storage

> **Since: 0.7.0**

Each host owns the storage of the [internal stores](Language.md#internal-stores) its
Programs declare and of the external types it [stores itself](#sources), a storage limit, the transaction ids and the
[transaction log](#transaction-log). Scripts change it only through
[transaction blocks](Language.md#transactions); the embedding reads it.

### Internal stores

`Load` declares one store per `StoreType` binding of the Program
([BinaryFormat](BinaryFormat.md#required-payloads)), roots before the types keyed by them. A
store is the resolver of its handle type, so state reads, `has value`, meta members
and [store reads](#stores) take the same path as for every other handle type: an
entry resolves with its Record and its revision, a missing key resolves as missing, and
every store enumerates its entries in key order. Each type has one monotonic revision
counter, which a host creates at 0 with the type's store: every committed change of an
entry's fields, from a block or a [load](#loading-stores), and every removal takes the
counter's next value, and the changed entry carries it as its revision. A new entry takes the
next value too, also when its fields equal the defaults. The counter is kept while the host lives,
also when `Reset` clears the stores, and starts again with a new host. A store is shared by all instances of the host:
another Program that declares a type of the same name with the same type hash uses the
existing store. Detaching an instance keeps the stores and their entries.

`Load` fails with `link.mismatchedStoreType`, before any of the Program's
registrations take effect, when

- a type is keyed by a root that neither the Program nor the host declares;
- the host already has a resolver of its own for the type's name;
- a loaded Program declares the type with another type hash or another entry size;
- the type's entry size is below 8 plus the bytes of its complete key, the root's key
  included ([BinaryFormat](BinaryFormat.md#required-payloads));
- the Program's types are keyed in a cycle.

A failed `Load` forgets the stores it created. A root that the
host registers as an external handle type links through the Program's `HandleType`
binding, whose hash is checked as for every other handle type ([Handles](#handles)).
The builder rejects registering a handle type named `Transaction`.

A message that carries a handle of an internal type, or of `@Transaction`, in an
argument, also nested in a List, Map or Record, never leaves the host: publishing it,
directly or through a delayed or named publication when it is due, fails with
`runtime.internalHandleOutbound`, naming the message and the argument's label or
position. The compiler rejects the statically visible cases
([Language](Language.md#internal-stores)).

The embedding inspects the storage through the host: `StorageBytes` (the logical bytes
of all stores), `StorageBytesOf(typeName)` (0 for an undeclared type),
`LastTransactionId` (0 before the first block) and `SnapshotStores()`, which returns
an immutable `GesStoreSnapshot` per store in type-name order, with its entries in key
order, and is rejected from the host's own callbacks (Swift spellings in
[PublicApi](PublicApi.md#host-storage)).

### Logical bytes

The storage counts logical bytes, the size of what a document of the entries would
hold, not what a runtime allocates. An entry counts 8, its key and its fields:

| Value | Bytes |
| --- | --- |
| `nothing` | 0 |
| [failure](Language.md#failures) | 4 plus its details (*Since: Unreleased*) |
| Boolean | 1 |
| Number, Quantity, Percentage | 8 |
| Tag | 4 |
| Text | 2 plus its UTF-8 length |
| Vector, Point | 24 |
| Range | 16 |
| Bytes | 4 plus its length |
| Dice | 4 plus 4 per roll |
| Handle | its key: 8 for an integer and 2 plus the UTF-8 length for a Text, for the id or root and for the part |
| List | 4 plus its elements |
| Record | the sum of its fields |

`[:bytes]` reads the bytes a store holds now; `[:entryBytes]` is the compiler's bound
for one entry ([Language](Language.md#internal-stores)). The Program carries that bound
in its `StoreType` binding ([BinaryFormat](BinaryFormat.md#required-payloads)); the Program and the
host report it to the embedding, so that a game can check before Start that the entries
it expects fit the storage limit ([PublicApi](PublicApi.md#host-storage)).

### Transactions

The blocks of a [function call](#transaction-of-a-call) are one transaction; this section is about those of handlers. A block stages its changes as pending entries, one per entry it touches; reads during
the block see the stores as they were before it. The commit of a block that no verb
rejected sums the change of the bytes of every pending entry. With a limit above 0, a
positive change that would raise the host's bytes above the limit rejects the block
with `#storageLimit`; a block that frees bytes or keeps them always commits, also when
the usage is already above a lowered limit. A rejected block applies none of its
changes and is not a runtime error: the handler goes on.

A handler never pauses inside a block ([Frames and transaction blocks](#frames-and-transaction-blocks)). One that ends inside
a block, by a runtime error or a runtime limit, ends the block at once without writing it. Such a block takes no transaction id,
enters no log and leaves its idempotency key free.

Every committed or rejected block takes the next transaction id, starting at 1, and
enters the log. After the writes of a commit, an entry whose fields changed has a new
revision, and the VM drops what the running invocation and its message's snapshot have
cached of each changed, inserted or removed entry, so later reads in the same handler
see the committed state; an insert or a removal also drops the cached store reads.
Other handlers of a message see the stores as they are when they read them.

The [observer](PublicApi.md#nativemessagehandler-and-runtimeobserver) receives `TransactionCommitted(id, delta)` with
the change of the host's bytes, negative when the block freed bytes, after the writes,
or `TransactionRejected(id, reason)` with the first reason (`GesTransactionReason`).

No write is dropped: an arithmetic result that is not a number, or a failure that its field does not take, rejects the block with
`FailedValue` ([Failures in a transaction](Language.md#failures-in-a-transaction)).

`WithStorageLimit(bytes)` on the builder sets the limit of the hosts it builds, and the
host's `StorageLimit` property reads and changes it; 0 or less, the default, means no
limit. Lowering the limit below the usage keeps the stored entries.

### Entries and their root

> **Since: 0.7.0**

Some types tie their entries to their root: an [attached](Schemas.md#handles) type always, and a `keyed by` type with
[`on remove cascade` or `on remove restrict`](Schemas.md#handles). When the host's own storage (`WithHandleStorage`) keeps both
such a type and its root, no transaction leaves a new entry without its root. Three rules apply to the state *after* all operations
of a block or a [change request](#change-requests), so the order of the operations does not matter:

- **Missing root.** An entry of such a type that the transaction creates, also after removing it, or writes while it removes
  the root, needs its root in the state after it; otherwise the whole transaction is rejected with `#missingRoot`. Root and
  entry may be created together. An entry whose root was missing before the transaction may still change and go.
- **Restrict.** A transaction that removes a root while an entry declared `on remove restrict` stays is rejected with
  `#missingRoot` too. Removing every such entry in the same transaction, or creating the root again in it, satisfies the rule.
- **Cascade.** A transaction that removes roots also removes every entry attached to them and every entry declared `on
  remove cascade`, all parts included, whether a verb names the root or `remove all` covers it. Entries of a root that the
  transaction removes and creates again stay.

Entries `keyed by` a root with `on remove keep` or without the clause, and those of internal stores, never depend on their root:
they are created without it and stay when it goes. A root has no root itself, so one removal never sets off another.

Of all entries that would have no root, the first one in handle order decides: its type is the `orphanType` of the
[log](#transaction-log) entry, and the [issue](#answer-issues) of a change request lies on the operation that concerns it. The
answer to the writer does not name the type, which the writer may not see.

The cascaded removals are part of the same commit: the storage bytes, the [log](#transaction-log) entry's bytes, the creation, change and
removal sends of [watched](Language.md#deferred-sends) entries, the [store listeners](#store-listeners) and a
[compensation](#compensation) treat them like the transaction's own; each is a removal of its own type and takes that type's next
revision. [Validators, change request handlers](#change-requests) and
participants see only the operations of the request and the entries it writes.

A [load](#loading-stores) never cascades, since it would delete entries its document does not mention: one that leaves an
entry of such a type without its root, in a type it replaces or of a root type it replaces, is rejected with `#missingRoot`, and
its result lists every one of them.

No rule applies when the storage does not keep both types: with a stateless root, or one that a native
source, a resolver or another host owns, the storage does not know whether the root exists. Every policy then acts as `keep`.
Whoever removes such a root removes the dependent entries in a transaction of its own, since a block writes one source. A host
that owns a type with `on remove cascade` or `on remove restrict` or its root, but does not keep both in its own
storage, reports the rule to the [observer](PublicApi.md#nativemessagehandler-and-runtimeobserver) with `RootRuleInactive(type,
root)` (Swift `rootRuleInactive(_:rootName:)`): once per type, in type order, at each start of the host and before any
initialization. It is no error. A host that only caches both types hears nothing.

### Loading stores

`LoadStores(document, types)` (Swift `loadStores(_:types:)`) replaces the entries of
handle types with those of a [store document](Documents.md#stores) as one ordinary
transaction. `types` names the types without `@`; without it, every type of the header
that the host knows is loaded. Exactly the named types are replaced, every other type
keeps its entries. A name given twice is an argument error; a name the readable header
does not name is `store.typeNotInHeader` at the header, before anything is read.

The document is read as one root, as [reading a store](Documents.md#reading-a-store)
describes, with the document as the root file and no file it may import, within the host's
[store document limits](#store-document-limits); reading errors
throw `GesStoreException` (Swift `GesStoreError`) and load nothing. An entry of a type tied to its root in the host's storage
needs [its root](#entries-and-their-root), else the load is rejected with `#missingRoot`; any other `keyed by` entry loads as it
is written, with or without its root. An internal type is
read against the record constructor of a loaded Program that declares it; `@Conflict`,
which no Program declares, is read against its fixed fields, all of which a document must
write as the [print](#printing-stores) does:

- an id outside the declared key range is `store.invalidId`;
- a written field the constructor does not take, a computed field included, is
  `document.unknownField`;
- the constructor applies defaults, clamps and computed fields as a write does, so a
  field equal to its default may be omitted; a field rule that turns a written value
  into `nothing` is `document.outOfRange` at the field, and a failing constructor reports
  its code.

A readable load takes the next transaction id and enters the [log](#transaction-log);
the observer receives `TransactionCommitted` or `TransactionRejected` as for a block,
and the result (`GesStoreLoadResult`) carries the id and the reason. With `#missingRoot` its `Orphans` list every entry
that would have [no root](#entries-and-their-root), in handle order: each a `GesStoreOrphan` with the `Handle` and, when the
document holds the entry, its `Origin`, the position of its key; an entry the host keeps has none. The block rules
apply: the whole load commits or none of it, the storage limit rejects it with
`#storageLimit`, and a load that changes host storage and a native source together is
`#severalSources`. A type the host does not keep is `#notOwned`, as is an internal type
whose declaring Programs are all detached; `@Transaction`, a read-only source and a
cache are `#readOnly`; a writable native source that cannot list or resolve its current
entries is `#sourceFailed`. A fatal error the source throws while it lists or resolves them (C# `GesFatalRuntimeException`,
Swift `GesFatalRuntimeError`) reaches the caller of `LoadStores` like one of its `Commit`
([fatal failure](#commit-writer)): the load changes nothing and takes no transaction id. A committed load removes the entries the document does not
hold, writes the others, and fires the creation, change and removal sends of the
[watched](Language.md#deferred-sends) entries it changed, like a commit.

The host refuses `LoadStores` from its own callbacks, while it pumps or starts, and while
a script handler is paused, with `InvalidOperationException` (Swift
`GesApiError.invalidOperation`). Loading works on a loading host as well as on a ready
one.

### Reading the storage

> **Since: 0.7.0**

Native code reads the committed entries of the types the host [stores itself](#sources) (`WithHandleStorage`) without a
copy; a script's internal stores stay private to its Programs.

| Call (C#; Swift in [PublicApi](PublicApi.md#reading-the-storage)) | Gives |
| --- | --- |
| `StorageResolver(type)` | the type's authoritative resolver, for a [network](Network.md#stores) connection or another reader |
| `StoredState(handle)` | one entry, or none (C# null, Swift nil) |
| `StoredEntries(type, root)` | the entries in key order, or those of one root's parts |

- **Types.** Each call takes a type registered with `WithHandleStorage`; any other type, internal ones and those of a
  native source or a cache included, is an argument error.
- **Resolver.** The resolver is the same object for the life of the host, before `Start` and across resets, so that all
  connections of a server form one group in a [push round](Network.md#push-work). It answers each entry with its
  committed state and revision, lists handles in key order and the parts of one root by a search among the sorted keys,
  and enumerates them. Its answers are states the host checked and normalized when it committed them, so a reader takes
  them unchecked.
- **Entries.** An entry (`GesStoredEntry`) holds the handle, with the revision as its version where the type is
  versioned by revision, and the state Record a script reads with `as :State`, computed fields included. Both are built at
  the first read after a change and kept with the entry until the next one, so repeated reads allocate nothing and hand
  out the same objects, the resolver's answers included. `StoredState` ignores a version, ref or projection of the handle;
  an id of [several values](Schemas.md#ids-of-several-values) names an entry only in its canonical spelling.
- **Committed states only.** A transaction block or change request stages its changes apart from the storage, so a read
  while it runs, from an extension, a validator or a participant, sees the state before it. A [store
  listener](#store-listeners) reads the whole commit, every type of it included.
- **When.** The host is serial and these calls belong to its caller: between frames, in a store listener, a change
  validator or participant, a native handler or an extension. Nothing is synchronized.
- **Enumeration.** `StoredEntries` reads lazily and ends before the type's next change: going on with an enumeration
  after a commit, store load or reset that changed the type's entries is a usage error, C# `InvalidOperationException` and
  a trap in Swift, whose iterators cannot throw. A change of another type leaves it valid. A list taken first
  (`ToList()`, `Array(...)`) lasts.

### Commit writer

> **Since: Unreleased**

A *commit writer* is native code that writes each commit of the types a host [stores itself](#sources)
(`WithHandleStorage`) before the commit counts, for example to files or a database. The builder registers one with
`WithCommitWriter(writer, keepsTexts)` (Swift `withCommitWriter(_:keepsTexts:)`); a second one is an argument error. The hosts of one builder share it, and a
host without a type of `WithHandleStorage` never calls it.

- **Place.** A transaction reaches the writer after every verb, [validator, handler and lease](#change-requests), record
  rule, [root rule](#entries-and-their-root) with its cascades and the storage limit, and before anything changes: the
  log and the transaction id, the [key](#idempotency-keys), the entries with their revisions and bytes, the watchers, the
  [store listeners](#store-listeners) and the answer. When `Write(commit)` (Swift `write(_:)`) returns, the host commits.
- **Calls.** The host calls it once per transaction that creates, changes or removes at least one entry of such a type:
  a transaction block, an accepted [change request](#change-requests), a [compensation](#compensation) or a [store
  load](#loading-stores). It does not call it for a transaction it rejects, for one that leaves every such entry as it
  was, for one that changes only internal stores, the `@Conflict` entries of a [parked](#parked-conflicts) request
  included, for types of a native source, a cache or [leases](#leases-in-a-host), whose changes no block of this host
  stores, and for `Reset`.
- **Commit.** `GesStorageCommit` gives the `Host`, the `Kind` (`Block`, `ChangeRequest`, `Compensation` or `Load`), the
  `TransactionId` the transaction takes, the `Author`, the party whose request it applies or compensates and 0 for the
  host's own blocks and loads, the names of the changed `Types` in the order the transaction first changes them, and the
  `Changes`. An application that loads its own files at the start marks that load itself, for example with a flag of the
  writer, which then returns at once.
- **Changes.** Each `GesCommitChange` has the `Kind` (`Created`, `Changed` or `Removed`), the `Handle` without a version,
  the `State` and the `Revision`. The changes are in application order, in which they take their revisions and the
  listeners hear them, across all types: a load begins with the entries it replaces, and entries removed [with their
  root](#entries-and-their-root) come last. A native source's `Commit` gets its changes in key order instead. A database
  with foreign keys therefore checks them at the end of its transaction (SQLite: `DEFERRABLE INITIALLY DEFERRED`), since a
  removed root precedes its entries and an entry may precede its new root. The state is the normalized Record of the
  stored fields, those equal to their default included, without computed fields and absent optional fields; it is
  Nothing for a removal. The revision is the value the type's [counter](#internal-stores) gives the change, a removal
  included, and 0 for a type that is not `versioned by revision`. A stored revision is history: a new host counts from 0 again.
- **Printing.** `PrintStores(types, format)` (Swift `printStores(_:format:)`) prints types of the host's own storage as they
  will be after the transaction, unchanged types included: exactly the text the host's [`PrintStores`](#printing-stores)
  gives once it is committed. A type the host's own storage does not keep, one with a native source included, and a name
  given twice are argument errors. A text over the host's [store document limits](#store-document-limits) is refused as there,
  and that error rejects the transaction with `#documentLimit` when it leaves the writer; a writer that catches it may print
  otherwise, for example each type alone. `PrintStoresUtf8(types, format)` (Swift `printStoresUtf8(_:format:)`) gives the same
  document as bytes: exactly the UTF-8 form of that text, without a byte order mark, with the same errors and under the same
  limits, which count characters and never bytes. Each call prints the whole types, but a repeated print is cheap: the host keeps the
  printed text of each entry of these types until the entry changes, in the layout of the last such print, which costs about the
  memory of the document and nothing in a host whose writer never prints; `keepsTexts: false` keeps none. Types printed alone and
  together have different layouts, so a writer that alternates between them formats every entry again. C# also keeps the texts
  in the form of the last call, as strings or as bytes, so a writer there uses one of the two calls; Swift shares them.
- **During the call.** `StoredState` and `StoredEntries` read the state before the transaction. The host refuses to pump,
  start, reset, load, print or snapshot its stores, whether it pumps or loads. The same holds during the `Commit` of a
  native source. The commit object and, in C#, its lists end with the call; using them afterwards is a usage error, C#
  `InvalidOperationException` and in Swift a trap, or `GesApiError.invalidOperation` from `printStores` and `printStoresUtf8`. The handles and
  states may be kept, and so may the Swift arrays.
- **Failure.** A writer that throws rejects the whole transaction with `#sourceFailed`, its changes of internal stores
  included, and with `#documentLimit` when the error is a `GesDocumentException` (Swift `GesDocumentError`) with
  `document.limitExceeded` and a limit name, as a [refused print](#store-document-limits) throws it. The host cannot tell where such an
  error comes from, so a writer that reads other documents catches theirs. The rejected transaction takes the next id and a log
  entry, the types keep their revision counters, and no watcher or listener hears of it; a change request answers the same
  reason and leaves its [key](#idempotency-keys) free, a load has it in its result, and a compensation answers `#conflict`. The
  host does not report the exception; the writer does, if somebody should know.
- **Fatal failure.** An ordinary throw promises that nothing of the transaction was kept, so a repeat may write it
  again. A writer that cannot tell, for example because it failed between two files, throws a fatal exception (C#
  `GesFatalRuntimeException`, Swift `GesFatalRuntimeError`). It moves nothing: no entry, revision, byte count, log
  entry or key, and no listener, watcher or answer. It reaches the caller of the pump for a change request or a compensation and the caller
  of `LoadStores` for a load; for a transaction block it ends the handler as a [runtime
  error](Diagnostics.md) in the result of the pump and at the observer. The host no longer knows what is stored and
  must not be used any further, although it does not check this and would go on with the next message.

The promise covers what the writer reports, not what happens to the process: when it ends after the write and before the
host changes its memory, the stored commit counts although nobody saw its answer, and a [keyed](#idempotency-keys)
repeat after a restart writes it again. A writer of several files undoes a partial write itself or makes it
harmless: it writes every new file beside its target first and renames them last.

### Printing stores

`PrintStores(types, format)` (Swift `printStores(_:format:)`) prints the entries of handle types the
host owns as one [store document](Documents.md#stores) that `LoadStores` reads back to
the same entries, with the given [layout options](Documents.md#recommended-layout); the
blocks option writes records of state schemas with a block form as blocks. *Since: 0.7.0 — format.* `types` names the types without `@`, in the order of the header and
the sections. Without it, the types the [host's own storage](#sources) keeps are printed in code-point order of the
names: the internal types, those of `WithHandleStorage`, and `@Conflict` while it holds
[parked conflicts](#parked-conflicts). A type with a native source, read-only or writable, and a
[lease type](#leases-in-a-host) are printed only by naming them, since one load cannot change the host's storage
and a native source together (`#severalSources`) and none changes a read-only one.
The result is an empty Text when no type is printed. A name given twice, and a type the
host does not own, is an argument error (`ArgumentException`, Swift
`GesApiError.invalidArgument`): an unknown type, a cache, `@Transaction`, and an
internal type whose declaring Programs are all detached.

Types a host owns, and so may name, are those of its own storage and of every native source, read-only ones
included. A
single type is printed at the root, several types in sections; a type without entries
has no section. Entries follow in key order, each keyed by its handle without type and
version. An entry writes the fields of its state that hold a value other than
`nothing` and other than their default; an internal type writes only its
constructor's arguments, so never a computed field. A native source lists and resolves
its entries as a block reads them, and an entry it answers not visible for is left
out; a read-only source prints no entry before its first applied
[report](#sources), then what it reads. A source that fails to list or resolve its
entries throws a runtime error.

The host refuses `PrintStores` from its own callbacks, while it pumps or starts, and
while a script handler is paused, with `InvalidOperationException` (Swift
`GesApiError.invalidOperation`), and a document it could not load because of its
[store document limits](#store-document-limits).

Entries that no host owns print the same document through
[stores created from them](Documents.md#creating-and-printing-stores). *Since: 0.7.0.*

### Store document limits

> **Since: Unreleased**

The *store document limits* of a host bound the documents it loads and prints: how many input scalars and how many items one
document may have, counted as [document limits](Documents.md#limits) are. They have higher defaults than any other document:

| Limits (`GesDocumentLimits`) | Input scalars | Items | Apply by default to |
| --- | --- | --- | --- |
| `Stores` (Swift `stores`) | 16,777,216 | 1,048,576 | [`LoadStores`](#loading-stores), [`PrintStores`](#printing-stores), the `PrintStores` and `PrintStoresUtf8` of a [commit writer](#commit-writer) and the store files and state documents [the CLIs read](Documents.md#limits) |
| `Default` (Swift `default`) | 1,048,576 | 65,536 | every other document, [stores read](Documents.md#reading-a-store) without a host included |

A value of 0 or less is no limit. The builder sets the limits with `WithStoreDocumentLimits(limits)` (Swift
`withStoreDocumentLimits(_:)`), and `StoreDocumentLimits` (Swift `storeDocumentLimits`) reads and changes them on the host. The
nesting limit of 64 and the Range total are fixed and no part of them.

- **What a host prints, it can load.** A print whose document is over these limits or nests deeper than 64 levels throws the
  error a load of it would report, `GesDocumentException` (Swift `GesDocumentError`) with `document.limitExceeded`, the
  position in the refused text, the limit's name and its value, instead of returning the text. The host stays as it was. A state
  the storage accepts can nest too deeply for a document: a Record or Message without a declared place writes an explicit form of two levels.
- **Exactly the reader's count.** A document at a limit is printed, and one scalar or item more refuses it. Both counts depend on
  the text and so on the layout options. A loaded document can print longer than it was, over the limit: the print writes the
  content hash that a [pin](Documents.md#references) may leave out, and its own layout.
- **In a commit writer** the refused print is an ordinary error: when it leaves the writer, the transaction is rejected with
  `#documentLimit` and changes nothing, so scripts and clients can tell it from a failed write. The same change may commit once
  the limit is raised or entries are removed. While a document stays over its limit, a transaction that makes it smaller is
  refused too. A host whose writer prints nothing refuses no transaction because of these limits, and such an error from
  the `Commit` of a native source is `#sourceFailed` like any other.
- **Changing them** applies to the next load or print, each of which reads them once when it starts, and has no other effect.
  So a commit writer that changes them has the new ones in the next print, of the same commit too, while a load that called the
  writer has already read its document.

One document may hold several types, which then share its limits; each type printed alone has them for itself.

*Since: Unreleased — document usage:* an application that wants to warn before a print is refused measures a text it printed, in a
commit writer with the limits of `commit.Host`. `GesDocumentLimits.Measure(text)` (Swift `measure(_:)`) returns a `GesDocumentUsage`
with `InputScalars` and `Items`, `Limits`, the limits it was asked on, and `Percent`:

- **Exact counts.** `InputScalars` and `Items` are the numbers a read compares with its limits, not estimates, also for a text over
  them. `Percent` is `100 * count / limit` rounded up, of the limit for which it is higher, and at most 2,147,483,647. So these limits take
  a text exactly when `Percent` is at most 100. A limit of 0 or less adds nothing to it, and an empty text has 0 of everything.
- **Any document** can be measured: a store file, without the files it imports, a state document or another
  [document](Documents.md). A text that is none has no count, and measuring it throws the reading error a load would report first.
  That is also how a document that nests too deeply is told; `Percent` says nothing about nesting, which is a property of one value and does
  not grow with the store. What a host or a commit printed can always be measured.
- **Only on request.** Measuring reads the text once, without checking types or building values, in time and memory
  proportional to its length; a print does nothing for it and nothing is kept. A document never has more items than scalars, so
  a text shorter than some share of both limits needs no measurement to be below that share.

### Transaction log

The log keeps the latest `GesRuntimeLimits.MaxTransactionLog` transactions, 64 by
default; a nonpositive value selects the default. It is the resolver of the built-in
handle type `@Transaction`, whose id is the transaction id: a logged transaction
resolves with revision 0 and a Record of type `Transaction` with the fields

| Field | Value |
| --- | --- |
| `compensated` | true once the owner confirmed the [compensation](#compensation) of a change request this host settled `#unreachable`, false otherwise (*Since: 0.7.0*) |
| `conflicts` | the number of [parked conflicts](#parked-conflicts) of a change request rejected with `#conflict`, 0 otherwise (*Since: 0.7.0*) |
| `detail` | the detail tag a [change request](#change-requests) was rejected with, absent otherwise (*Since: 0.7.0*) |
| `failure` | the [failure](Language.md#failures-in-a-transaction) a transaction rejected with `#failedValue` would have written, with its details, absent otherwise (*Since: Unreleased*) |
| `issues` | the [issues](#answer-issues) of a rejected change request, and the one of a block rejected with `#failedValue`, as a List of `ChangeIssue` Records, empty otherwise (*Since: 0.7.0*) |
| `orphanType` | the name of the type, as Text without `@`, whose entry would have [no root](#entries-and-their-root) in a transaction this host rejected with `#missingRoot`, absent otherwise (*Since: 0.7.0*) |
| `reason` | the reason tag of a rejected block or change request ([Language](Language.md#transactions)), absent for a committed or pending one |
| `status` | `#applied`, `#rejected`, or `#pending` while a change request waits for its participant (*Since: 0.7.0*) |

An id that was never assigned or that the log has already dropped resolves as missing.
A pending transaction stays readable beyond the log's capacity until it is answered, and
a keyed one while its [idempotency key](#idempotency-keys) lives; another settled one the
log has already dropped is forgotten. `@Transaction[:keys]` lists the pending and keyed
transactions older than the logged ones first, then the logged transactions, each in id
order.

### Idempotency keys

> **Since: 0.7.0**

The host keeps the first result of each [keyed transaction](Language.md#transaction-keys)
in a key table, by author and key: author 0 for the host's own blocks. An entry lives from
the first result until the *idempotency window* has passed on the host clock,
`WithIdempotencyWindow(microseconds)` (Swift `withIdempotencyWindow(_:)`), 60 s by default.
A pending transaction keeps its key until it settles and then for the window. While the
entry lives, the same author and key repeat that first result: a repeated block does
nothing and binds the first transaction's `@Transaction` handle, whose status, reason,
detail, conflicts and issues stay readable from the key table after the log has dropped it.
Window 0 turns keys off: a keyed block then runs like an unkeyed one, its key still
checked. Delivery later than the window is a matter for the embedding's validation, not
the key table.

The results `#unreachable`, `#pendingLimit` and `#ownerLimit` leave the key free, so a
retry runs anew, and so do `#missingRoot`, `#leased`, `#sourceFailed` and `#documentLimit`, whose cause may be gone by then
(*Since: Unreleased* — `#sourceFailed`, `#documentLimit`). The table holds at most `GesRuntimeLimits.MaxIdempotencyKeys` keys, 1024
by default, and at most `MaxIdempotencyKeysPerParty` of one party's change requests, 256 by
default; the host's own blocks count only against the first bound, and a nonpositive value
disables a bound. A new key beyond a bound rejects its transaction with `#ownerLimit`,
without dropping a live key. Expired keys are swept lazily. `Reset` empties the table,
also when it keeps the storage; `PrintStores` and `LoadStores` neither print, load nor
touch it.

### Change requests

> **Since: 0.7.0**

A host that owns a handle type takes *change requests* for it: the transaction of another party, as a list of the
verbs of a [transaction block](Language.md#transactions) in block order. An embedding or the network layer submits one
with `SubmitChangeRequest(request, sink)` (Swift `submitChangeRequest(_:sink:)`); the host answers the sink exactly once
with `ChangeAnswered(request, answer)`, the answer holding the host's transaction id, the reason (`None` when applied),
an optional detail tag, the number of [parked conflicts](#parked-conflicts) (`Conflicts`, 0 unless parked) and the
[issues](#answer-issues) of a rejection (`Issues`).

A `GesChangeRequest` holds the `Author` party, the author's own `Transaction` id, the `Operations` and an optional
idempotency `Key`, a Text or Number as a [block key](Language.md#transaction-keys) is (C# Nothing, Swift nil, for none;
the constructor rejects another value and normalizes an integral Float to Int64). Each
`GesChangeOperation` has a `Verb` (`Set`, `Add`, `Subtract`, `Scale`, `Raise`, `Lower`, `Append`, `RemoveFirst`,
`Remove`, `RemoveAll`), a `TypeName` without `@`, an optional `Entry` handle, the optional [`Path`](#change-paths) of a
place in the entry's state, the `Operand` and the `Projection` whose [view](Network.md#rights-to-change) a network sends it through,
empty for none, which no host reads *(Since: 0.7.0)*. `RemoveAll` without an entry removes every entry of the type, with a root
handle every part of the root. A request may also name its sender's session in [leases](#leases-in-a-host) the host enforces *(Since: 0.7.0)*.

**Queue.** A submitted request counts as a queued message for `MaxQueuedMessages`. When the queue is full, the host
answers at once, before `SubmitChangeRequest` returns, with id 0 and `#ownerLimit`. Otherwise the next frame checks the
queued requests in submission order between messages, before the next queued message.

**Checks.** The host checks one request in this order; the first rejection decides, and later checks do not run.
Checks 1 and 3 to 6 are the public [change check](#change-checks), which the host runs with its validators between
the route and the other checks:

1. *Route.* Each type the request names, in first-named order, must have an owned source on this host
   ([Sources](#sources)): an internal type or one without a source is `#notOwned`, a type with a read-only source and no
   participant is `#readOnly`.
2. *Leases and validators.* A host with [leases](#leases-in-a-host) rejects a request that changes an entry another session
   leases with `#leased` *(Since: 0.7.0)*. Then the native validator of each type, once per type in first-named order (`WithChangeValidator`, Swift
   `withChangeValidator(_:_:)`), decides `Accept` or `Reject(reason, detail, issues)`, usually `#noRight` or `#refused`,
   with optional [issues](#answer-issues). No decision (C# null, Swift nil), a throwing validator and a decision with
   an issue for an operation the request does not have are `#undecided`.
3. *Overwrite.* On a type declared `without overwrite` ([Schemas](Schemas.md#handles)), an operation that can undo
   another writer's change without carrying a [base](#change-bases) is `#overwriteForbidden`: every operation of a
   request with the `Overwrite` flag, a `RemoveAll`, and a `Set`, `Remove` or `RemoveFirst` without a base, also any verb below an
   element of a List. The other verbs combine with any concurrent change and need none, and neither does an operation whose
   place an [earlier one replaced](#change-bases).
4. *Replay.* The host stages the operations as the verbs of a block do, on the current state, with a native source's
   entries loaded as a block loads them. A source that hides an entry, does not list its entries for a `RemoveAll`, throws an
   ordinary error or gives an invalid answer rejects the request with `#sourceFailed`, as it does a
   [store load](#loading-stores), and the frame goes on. A fatal error the source throws (C# `GesFatalRuntimeException`, Swift
   `GesFatalRuntimeError`) keeps its own code, ends the frame and reaches its caller: the request changes nothing, takes no
   transaction id and gets no answer, and its [key](#idempotency-keys) stays free. *Since: Unreleased — failures of the
   source.* Operands are not cast as a
   script's values are: a field the record lacks, a value of another kind and a value outside the field's rule are
   `#fieldRule`; arithmetic on a non-number and a List verb on a field that is no List are `#typeMismatch`; an index beyond
   the List, `Append` beyond the `max` of the List at the path and `RemoveFirst` on an empty List are `#indexOutOfBounds`.
   [Paths](#change-paths) that go on below a field follow the rules given there. A result
   that is not a number, also of one element of a List, is `#failedValue` with the detail `#invalidMath`, as in a block. A path to a place the state's schema does not have rejects
   whatever the base. Before it stages any other operation with a base, the host compares the base with
   the one its committed value of the same path gives (`Absent` for a missing entry), unless an earlier operation of the
   request [replaced the place](#change-bases); a mismatch is decided after the replay, below.
5. *Bases.* A mismatched path whose staged value gives the same base as the committed one is *merged away*: the request
   makes the change that already happened. A path that goes on below an element of a List is never merged away, since the
   index may name another element by now. Any other mismatched path, and a replay that failed while a base mismatched,
   is `#conflict`, which then replaces the replay's own reason except `#sourceFailed`. When every remaining conflict is on a type declared
   `conflicts keep` whose source is not read-only, and the replay succeeded, the host [parks](#parked-conflicts) them
   instead, and the later checks do not run.
6. *Record rules.* The staged entries must belong to one source (`#severalSources`) and pass the state schema
   (`#fieldRule`), and no transaction leaves a new entry [without its root](#entries-and-their-root) (`#missingRoot`).
7. *Handlers.* The [change request handlers](Language.md#change-requests) of the loaded Programs, per type in
   first-named order and for each type the Programs in load order, each with a `request` of the changes to its type
   (with the request's `key`), whose `current` and `proposed` include the [computed fields](Schemas.md#computed-fields)
   of their schemas. `accept` continues, `reject` is `#refused` with the tag as detail, and a handler that faults,
   reaches a limit or pauses is `#undecided`. A handler that collected issues with `refuse` rejects with `#refused` at
   `accept` or `reject`, and the host maps its issues to operations as [issues at places](#issues-at-places) describes;
   an issue whose entry is no entry of the handler's type that the request changes, or whose index is no whole number from
   1 to 2³¹−1, is `#undecided`. A handler runs to its end at once, between messages.
8. *Decision.* A request of a read-only type goes to that type's participant (`WithChangeParticipant`, Swift
   `withChangeParticipant(_:_:)`); every other request commits as one transaction with the storage limit, `Commit` and
   watchers of a block. Its staged entries are those check 6 passed and normalized, which nothing changes in between, so
   the commit neither checks nor normalizes them again.
   The participant's `GesChangeEntry` values and those of the [change check](#change-checks) hold stored fields only, which
   is what `Commit` and `ReportChanges` take; computed fields stay with the handlers.

Every checked request takes the next transaction id, rejected ones included, and enters the
[log](#transaction-log); a request rejected at once for a full queue takes none.

**Keys.** A keyed request enters the [key table](#idempotency-keys) by its author and key before the checks. While the
key lives, a repeat takes no id and runs no check: a settled first request answers it at once with the first
transaction's id, reason, detail, conflicts and issues; a first request still pending at a participant answers it with the same
answer when it settles. A repeat with other operations is still a repeat. A repeat waiting for its first request keeps
the place in the queue its submission took until it is answered. A first result of `#unreachable`,
`#pendingLimit`, `#ownerLimit`, `#missingRoot`, `#leased`, `#sourceFailed` or `#documentLimit` frees the key, so the next submission runs anew, and a new key beyond a bound is
`#ownerLimit`. The author is the host-local party the embedding or [network](Network.md#change-requests) gives the
sender; GES authenticates no party, and a repeat across a reconnect is recognized only when the embedding gives the
reconnected sender the same party. A request delivered after its key's window is a new request; rejecting late
deliveries is a matter for the type's validator.

**Participants.** A participant receives a `GesChangeProposal` with the transaction id, the request and the `Changes`,
one `GesChangeEntry` per entry the request writes, in the order of the first operation on it: the `Entry` handle, the `Current` and `Proposed`
records (Nothing for an absent entry) and the `Fields`, the distinct [paths](#change-paths) the request's
operations name for the entry, empty when it creates or removes the whole entry. The host stages nothing; its
log shows the transaction as `#pending`. The participant decides at once or returns no decision and answers later with
`AnswerChangeRequest(id, decision)` (Swift `answerChangeRequest(_:decision:)`, throwing), which returns whether the
request was still pending and rejects a decision with an issue for an operation the request does not have as an invalid
argument. A throwing participant, and one that decides at once with such an issue, is `#undecided`. An accepted request counts as applied: the participant writes the
entries itself and reports them with `ReportChanges`. While `MaxPendingTransactions` requests are pending, a further
one is rejected with `#pendingLimit` before its participant is asked.

**Timeout and reset.** `WithChangeRequestTimeout(microseconds)` (Swift `withChangeRequestTimeout(_:)`), 0 by default for
no timeout, bounds how long a request stays pending on the host's clock; the next frame at or after the deadline
answers it with `#unreachable`, and a pending request keeps the host from being idle. `Reset` answers every queued
request with id 0 and every pending one with `#unreachable`. The observer receives `TransactionCommitted(id, 0)` or
`TransactionRejected(id, reason)` when a pending request is settled.

**Sending.** A host sends change requests for a type another side owns through a *route*,
`WithChangeRoute(type, route)` (Swift `withChangeRoute(_:for:)`): an `IGesChangeRoute` (Swift `GesChangeRoute`) per external
type with a state that has no owned source on this host, usually one [network connection](Network.md#change-requests)
for the types of one owner. A
block that writes only routed types of one route stages no state: its commit records the verbs as `GesChangeOperation`s
in block order, takes the next transaction id, logs it as `#pending` and calls `Send(id, key, operations, overwrite)`
on the route before the handler continues, with the block's [key](Language.md#transaction-keys) (Nothing, Swift nil,
for none) and its `overwrite` flag; a repeat of a keyed block sends nothing; the operations are valid only during the call. A block that also writes a type of
another source or route is `#severalSources`, and while `MaxPendingTransactions` transactions are pending the block is
`#pendingLimit`, both without a send. A record write records `Set` without a path, a field write `Set` with the path of the field
or of one list element, `remove` records `Remove` and `remove all` `RemoveAll`; operands are the script's
values, checked only for an index that is a positive integer (`#typeMismatch`, `#indexOutOfBounds`) and a value
where the verb needs one (`#typeMismatch`). The owner's checks decide the rest.

The embedding passes the owner's answer to `ReceiveChangeAnswer(id, reason, detail, conflicts, issues)` (Swift
`receiveChangeAnswer(_:reason:detail:conflicts:issues:)`), `None` when applied, with the number of conflicts the owner parked,
which the log shows as the transaction's `conflicts` and only a `Conflict` answer may carry, and the
[issues](#answer-issues) of a rejection, which an applied answer may not carry; the host keeps the operations it sent,
so the log shows each issue with its entry and path and leaves out one that names an operation the block did not send.
It returns whether the transaction was still pending,
and the route may call it during `Send`. A route that throws settles the transaction as `#unreachable`. The timeout and
`Reset` apply as to a participant's request, and the owner's changes arrive through the type's cache like any other
change.

### Change paths

> **Since: 0.7.0**

The `Path` of an operation names the place in the entry's state that its verb changes, as one text; without a path the
operation concerns the whole entry.

```text
path = name [ "[" index "]" ] { "." name [ "[" index "]" ] }
```

`health` is a field, `tags[2]` an element of a List, `card.bio` a field of a record and `steps[3].name` a field of an
element. `name` is a field name of the state or of a record in it, in the names of the state also where a
[projection](Network.md#rights-to-change) renames a field, and `index` the one-based position in a List, a decimal number from 1 to
2³¹−1 without sign or leading zero. A path has at most 16 parts, its names and indices counted alone. Each path has exactly
one spelling, so equal texts are equal paths. The same spelling stands in the changes of a
[proposal](#change-requests), the [issues](#answer-issues) and the keys of [parked conflicts](#parked-conflicts).
The verbs of a [script](Language.md#places-inside-a-field) write such paths with expressions as indexes, in an internal store through the records of the program.

A path goes on through a record, also an optional one, and through one element of a List. Everything else only ends
it: a union, a Map, a handle, a List inside a List, whose elements have no path, and a Vector, Point, Box, Disc or Poly.
A computed field has no path.

**At the owner.** A verb does at any place what it does at a field of the entry, and everything beside the place stays:

- A path whose name the record there lacks, or that goes on through anything but a record or an element of a List of one schema, is
  `#fieldRule`. One with an index on a field that is no List is `#typeMismatch`, and an index beyond the List
  `#indexOutOfBounds`, also on the way.
- `Set` to Nothing gives a field its default or leaves out an optional one. An element takes no Nothing (`#typeMismatch`).
- A write below an absent record creates the record with the literal defaults of its schema. Further operations may fill it, since only the final
  state must satisfy the schema. `Set` to Nothing there creates nothing and leaves the record absent, and `RemoveFirst`
  is `#indexOutOfBounds`. No write creates an element.
- The operations of a request run in order, each on the result of those before it, and an index counts in the List as
  they left it.

The constructor of an operation checks the text and that it fits the verb. Any other text, the empty one included, is an
argument error. `Set` takes a path or none, `Remove` and `RemoveAll` take none, every other verb needs one, and the path of
`Append` and `RemoveFirst` ends at a field, not at an element. Whether the state has the place is the owner's
[check](#change-requests).

### Change checks

> **Since: 0.7.0**

Checks 1 and 3 to 6 of [change requests](#change-requests), without the read-only rule of check 1 and without parking,
are one public function: C# `GesChangeCheck.Check(request, reader)`, Swift `GesChangeCheck.check(_:reader:)`
([PublicApi](PublicApi.md#change-requests)). It is the single implementation of these checks: an owner host runs it on
every request it decides, and an embedding that owns its state without a host calls it directly. It is synchronous,
changes nothing and keeps nothing between calls.

The *reader* (`IGesChangeReader`, Swift `GesChangeReader`) gives the caller's owned state: `HandleType(name)` gives the
handle type of a name the request changes, or none, and `Resolver(type)` the resolver of its committed entries. A name
without a type, a type without state, an internal type and a type whose resolver's authority is a cache are
`#notOwned`, as a type without an owned source is for a host; a reader that answers a type of another name is an
invalid operation. The function reads each entry once through the resolver, whose failures have the consequences the
[replay](#change-requests) gives those of a native source: `#sourceFailed`, or a fatal error that reaches the caller of the
function. It does not check whether an entry has [its
root](#entries-and-their-root), which is the caller's matter like the removal of the entries that go with a removed root.
It also takes every operand as it is, as a host does: [trimmed text](Network.md#trimmed-text) is the matter of the server's connection,
so a request built or submitted without one keeps the white space of its Texts.

The result (`GesChangeCheckResult`) holds the `Reason`, `None` when the request passes, and on a pass the `Changes`, one
`GesChangeEntry` per entry the request writes with its current and proposed state and changed fields exactly as a
[participant](#change-requests) receives them; a request that changes nothing passes with no changes. A rejection holds
no changes but the [issues](#answer-issues) the host's answer would carry (`Issues`). Conflicts are `#conflict` also on
a `conflicts keep` type, since parking writes the owner's `@Conflict` store.

### Answer issues

> **Since: 0.7.0**

A rejected change request carries, beside its one reason and detail, a list of *issues*: each a `GesChangeIssue` with
the 0-based position of an `Operation` in the request and an optional `Detail` tag that names the problem for the writer,
such as `displayNameEmpty`, so that a writer can mark the fields of a form. The issues name their operations in strictly
ascending order, at most one issue per operation, and only a rejection carries any; an applied answer and a rejection
that concerns the request as a whole carry none.

The host makes the issues of its own checks, each with the reason's tag as detail:

| Reason | Issues |
| --- | --- |
| `#overwriteForbidden` | every operation without a base that the [overwrite check](#change-requests) forbids, every operation of a request with the `Overwrite` flag |
| `#conflict` | every operation whose base conflicts, parked ones included, none that merged away; a conflict replaces the issue of a failed replay |
| `#fieldRule`, `#typeMismatch`, `#indexOutOfBounds` of the replay | the operation that failed |
| `#fieldRule` of the record rules | of the operations on the entry whose staged state breaks its type's rules, the one whose [path](#change-paths) shares the most leading names and indices with the first place that breaks them; the first of several equal ones, the nearest operation of [issues at places](#issues-at-places) |
| `#failedValue` | the first operation whose operand holds a [failure](Language.md#failures-in-a-transaction) that its place does not take, or whose base entry or index is one, with the failure's tag as detail, or whose arithmetic has no number as its result, with `#invalidMath` (*Since: Unreleased*) |
| `#missingRoot` | the first operation on the entry that would have [no root](#entries-and-their-root), or, when the request does not write that entry, the first operation that removes its root |

A network owner names the operations without the [right to change](Network.md#rights-to-change) with the detail `noRight`, and the
[check of leases](#lease-checks), by a network owner or a [host](#leases-in-a-host), those that would change an entry another session leases with the detail `leased`.
Every other reason of the host, `#notOwned`, `#readOnly`, `#sourceFailed`, `#severalSources`, the limits, `#undecided`
and `#unreachable`, carries none, and so does a [change request handler](Language.md#change-requests)'s `reject` without a
`refuse` before it; with one, it carries the handler's issues at places. A
validator's or participant's rejection carries the issues of its decision, `Reject(reason, detail, issues)` (Swift
`reject(_:detail:issues:)`), which checks the order and the tags; an issue whose operation the request does not have
decides nothing, as described for each. Native code that names places rather than operations maps them with
`GesChangeRequest.IssuesAt` (Swift `issues(at:)`, [PublicApi](PublicApi.md#change-requests)) by the rule below.

#### Issues at places

An issue at a place names an entry, a [path](#change-paths) into its state or the whole entry, and an optional detail, and
concerns operations of the request:

- The *operations on the entry* are those that name it and every `RemoveAll` of its type that removes it, of the whole
  type or of its root.
- An issue at place P concerns each operation on the entry whose path O is *related* to P: O equals P, lies inside it or
  contains it. Two paths are related when they agree on every part of the shorter one, names and indices counted alone; a
  step without an index covers every element of its List, and an operation on the whole entry contains every place, as the
  issue of the whole entry concerns every operation on it. So `card` contains `card.displayName`, `steps` contains
  `steps[3].name`, and `steps[2].name` and `steps[3].name` are not related.
- When no operation on the entry is related to P, the issue concerns the *nearest* one, which shares the most leading
  parts with P, the first of equal ones; so the first operation on the entry when none shares a part. Every issue thus
  names at least one operation.

Paths compare as the request writes them; an index an earlier operation shifted compares as written. Issues are mapped
in the order they were named, an operation keeps the first issue that concerns it, and the result lists one issue per
concerned operation in ascending operation order, with the detail of its place's issue. An issue on an entry no operation
is on is an error: `IssuesAt` throws, and a handler's request is `#undecided`.

The log's `issues` field of a [transaction](#transaction-log) lists them as Records of type `ChangeIssue` with the
fields `detail`, the tag or absent, `entry`, the handle the operation names or absent for a `RemoveAll` of the whole
type, and `path`, the operation's [path](#change-paths), the empty Text for the
whole entry. An owner host and a writer host that [sent](#change-requests) the block show the same issues.

What needs state stays with the caller: a host keeps the [keys](#idempotency-keys), the queue and its limits, the
validators, the read-only rule, [parking](#parked-conflicts), the change request handlers, the participant and its
timeout, [compensation](#compensation), the transaction ids and the [log](#transaction-log), and the commit. An
embedding that calls the function decides rights and duplicates itself, applies an accepted proposal to its state,
reports the changes to its readers, such as a network connection's store listener, and answers the writer. An
embedding that wants all of that without writing scripts uses a host without a Program: it registers the type's
writable source with `WithHandleSource`, or its resolver with `WithHandleResolver` and a participant with
`WithChangeParticipant`, starts the host, submits each request with `SubmitChangeRequest` and pumps the host.

### Leases

> **Since: 0.7.0**

A *lease* says which session works on an entry of a type that has a [lease type](Schemas.md#leases). The leases of one
lease type are one object, `GesLeases` ([PublicApi](PublicApi.md#leases)), which their owner creates with the type, a
[monotonic clock](#delayed-dispatch) and a [policy](#lease-policy). It lives in memory and needs neither a script host nor a
network. A network connection or server end that gets the object [enforces the leases](Network.md#leases) on its clients and opens, suspends,
resumes and closes their sessions, and a script host that gets it [shows them to its scripts and checks the requests it
decides](#leases-in-a-host). Everywhere else a lease is enforced only where the application asks the object.
Entries of the lease type in a document or a store file are ordinary entries, which grant nothing.

Like a host the object is serial and not synchronized. An *entry* is named by a handle of the leased type, of a type
attached to it, whose entries the lease of their root covers, or of the lease type itself, whatever its version; a handle of
any other type, also of one keyed by the leased type, names an entry without a lease. At most one session holds the lease of
an entry.

**Sessions.** A holder is a *session*, the stay of one client at the owner, not its user: two sessions of one user hold
leases against each other. `OpenSession` gives numbers from 1, which are never issued twice. `Suspend` marks a session whose client cannot be
reached and may come back, `Resume` the one that came back, and `Close` ends a session with all its leases. A suspended,
resumed or closed session may be told so again, and an unknown number is ignored. 0 is never a session.

**Deadlines.** A lease ends by itself when its `idle` time has passed since the last action of its holder, and when its
`grace` time has passed since its session was suspended, whichever comes first; without `grace` it ends with the
suspension. The idle time runs on while a session is suspended. A deadline is reached when the clock shows it or more, and a deadline beyond
the clock's range is its last value. Every member first ends the leases whose deadline is reached, so a late call never lets a lease stand longer. `Advance`
does only that, the earliest deadline first and equal ones in the order the leases began, and `NextDeadline` is the moment for the
next call, so that readers hear of an end in time. With nothing due, `Advance`, `Check` and `MayChange` allocate nothing.

**Other ends.** `Release` ends the lease of an entry or those of the holders a condition names, `ReleaseSession` those of one
session, which stays open, and `Removed` those of entries the owner removed from the leased type, so that a new entry of the
same id starts without one. The owner calls `ReleaseSession` when the party values of a session change, since the lease belongs to the
user who took it.

Leases are not stored: after a restart of the owner nobody holds one. No client takes its lease again by itself, also not a
[lease view](Network.md#lease-views); the application asks for it.

#### Lease requests

A client takes, keeps and returns a lease with a [change request](#change-requests) on the lease type, which the owner
gives to `Request` with the sender's session after it checked the sender's rights. The request has exactly one operation, without
field, index and [base](#change-bases):

| Operation | Operand | By the holder | By another session |
| --- | --- | --- | --- |
| `Set` | Nothing, or a time greater than zero, which rounds up to whole microseconds | is an action: the idle time starts again; the operand is ignored | *acquires* the lease when the policy grants it, with the time as its `idle` when that is shorter than the type's |
| `Set` with the request's `Overwrite` | the same | the same | *takes over*: the policy hears that the sender asks for the lease of its holder |
| `Set`, with or without `Overwrite` | the Tag `#acted` | is an action | never begins a lease: `#indexOutOfBounds` for an entry without one, `#leased` for one that a session holds |
| `Remove` | none | *releases* the lease | is applied and changes nothing |

Any other request on the lease type is `#refused`: more than one operation, another verb, a field or base, and another operand.
So is every `Set` of a suspended session that would begin or prolong a lease. An entry whose id the leased type cannot have is
`#indexOutOfBounds`, and a session that holds as many leases as the object allows, 16 by default, gets `#ownerLimit` for a further one;
neither asks the policy. `#leased` and `#indexOutOfBounds` carry an [issue](#answer-issues) for the operation with the
reason's tag, and a refusal the detail of the policy. A request without an operation on the lease type and a session that is not
open are errors of the caller.

A lease that passes to another session ends and begins as two changes, also when both records are equal, so that every
reader learns of it.

#### Lease policy

The application decides whether a lease begins. A `GesLeaseRequest` tells it the entry, the session, the party of the author, the
party values the caller gave, the idle time the lease would have, whether the sender asked to take over and the present holder. The policy is
asked only when a lease would begin. It answers with one of three decisions:

- *Grant*, with the record of the holder, a Record of the lease type's state schema, which gets its defaults and loses its
  computed fields like a state a resolver gives. The grant may shorten the `idle` and `grace` times, never extend them. It is also what takes a lease over: the
  policy may grant an entry whose holder it was told, whether or not the sender asked to overwrite.
- *Leased*: the present holder keeps the entry, and the request is `#leased`.
- *Refuse*, with an optional detail tag: `#refused`.

A policy that throws, decides nothing or grants a record that does not fit the state schema begins no lease: the request is
`#refused`, a present holder stays, and `Failed` gives the application the error, for such a record one with the code
`runtime.invalidHandleState`.

#### Lease readers

The object's `Resolver` is the owned source of the lease type: it gives the record of each leased entry, reports an entry without a
lease as missing and [enumerates](#stores) the leased entries in the order the leases began. Whoever reads an owned type reads the
leases through it. An attached [listener](#store-listeners) hears each lease that begins as a created entry of the lease type
and those that end in one step as removed entries, in the order they ended; a changed entry never occurs.

The policy and the listeners may call the object back with everything but `Request`, which throws an invalid operation and
changes nothing. A listener's call takes effect at once, and its change reaches every listener after the one being reported, so all
hear the changes in one order. Before a granted lease begins and while its beginning is reported, such a call may take its ground
away, by ending the lease, suspending or closing its session or removing its entry: the request is then `#refused`, and no lease stays. What a listener
throws goes to the policy's `Failed`; the change stands and the other listeners hear it.

#### Lease checks

`Check(request, session)` compares a change request on any types with the leases and returns an [issue](#answer-issues) with the
detail `leased` for every operation that changes an entry another session leases: one on an entry of the leased type or of a
type attached to it, a `RemoveAll` of an attached type below a leased root, and a `RemoveAll` of either type as a whole while another
session holds any lease. The owner rejects a request with such an issue as a whole, with the reason `#leased` and these issues,
before it applies anything. Operations on other types and on the lease type itself pass. A request without a session, 0, holds no lease. The check asks only who holds the lease: a
request for an entry nobody leases passes. `MayChange(entry, session)` answers the same for one
entry, for the commands of an application that change entries in another way.

#### Leases in a host

`WithLeases(leases)` (Swift `withLeases(_:)`) registers the leases at a host builder, usually of the host that owns the leased
type. It is the source registration of the lease type: a second source or a change route for the type is an argument error, and
so is a validator or participant for it. A server end or connection may share the object with the host, registered in any order,
and so may several hosts. The application creates the object with the clock both use. A host without leases does nothing of this section.

**Reading.** The lease type is a [read-only source](#sources) whose entries are the leases, for scripts, native handlers and
[deferred sends](Language.md#deferred-sends). Like every external type it has no constructor: a script gets the handle of a lease from a message or from the store,
and the lease of an entry is the one with that root.

```ges
on Open(workflow as @Workflow) {
  let lease be @WorkflowLease[:keys][:first entry where entry.@root = workflow]
  emit Shown(holder: lease.holder)
}
on Start {
  emit on every creation of @WorkflowLease as lease named 'taken' Taken(lease: lease)
  emit on every removal of @WorkflowLease as lease named 'ended' Ended(lease: lease)
}
```

**Time.** The host ends the leases that are due, as `Advance` does, at the start of each frame and between messages, before it applies reports. A read never ends
one, so a handler that runs within one frame sees no lease end by time, and one that pauses meets the leases of the frame it resumes in;
a state it read before stays, as with every native source. A call on the object from outside the pump, such as a client's request, and the removal
of a leased entry take effect at once. Each lease that begins or ends is a [report](#sources) that the next
boundary applies: its watches fire there, a takeover as a removal and then a creation. The deadline of a lease neither keeps the host from being idle nor counts
in `NextMessageDelay`: a server end calls `Advance` in its `poll`, and an application without one at `NextDeadline`. An end it
causes leaves a report, so the host is not idle until its next frame.

**Change requests.** The host compares each request it decides once more with the leases, after the route and before the validators of
[check 2](#change-requests), since a lease may have begun or ended while the request waited. It is the same comparison as [`Check`](#lease-checks), and a request that
fails it is `#leased` with its issues. The request names the sender's session: `WithLeaseSession(type, session)` (Swift
`withLeaseSession(_:for:)`) gives a copy of it with the session in the leases of one lease type, and `LeaseSession(type)` (Swift `leaseSession(for:)`) reads
it. A network connection names the sessions of every request it [passes on](Network.md#lease-checks); an embedding that submits requests itself does the same. Without
a session, 0, and with a closed one a request holds no lease, so every lease stands against it. A request for a lease goes to the
object, not to the host, which answers a request that changes the lease type with `#readOnly`.

**The owner's own writes.** Transaction blocks, native handlers, reports and [store loads](#loading-stores) of the owner pass every
lease and end none by changing an entry. An entry they or a change request remove ends its lease, after the store listeners heard the removal and before
its watches fire; an entry removed and created again in one transaction only changed and keeps it. `Reset` ends every lease on a type in the host's own storage and none when it
keeps the storage or the type has another source. The lease type itself is read-only: a block or load that writes it is `#readOnly`, and a compiler that is told of the [access](Language.md#ownership) reports the block.

**Compensation.** An entry that any session leases is not [compensated](#compensation): the owner leaves it, restores the others and
answers `#conflict`. This also holds for an entry that the sender of the compensation leases itself, which a compensation does not tell.

### Change bases

> **Since: 0.7.0**

An operation may carry a *base*, the value its writer read before it changed the entry or a place in it, so
that the owner can find a concurrent change by another writer. Only `Set`, `RemoveFirst` and `Remove` carry one, and, on a
[path](#change-paths) that goes on below a List element, every verb with a path. A routed block sends them only
on a type declared `conflicts keep` or `without overwrite` ([Schemas](Schemas.md#handles)); operations on every other
type, every operation of a `transaction overwrite` block and every other verb carry none. The owner checks every base it
receives, whatever its type declares ([change requests](#change-requests)). The request's `Overwrite` flag marks an
overwrite block.

The base is the one of the operation's *base path*: its path, cut after the first index.

| Path | Base |
| --- | --- |
| none | the whole entry |
| only records on the way, as `card.bio` | the value there |
| ends at its first index, as `card.tags[2]` | the element |
| goes on below an index, as `steps[3].name` or `steps[3].badges[1]` | the whole element at the first index, `steps[3]` |
| below an optional record the state does not hold, or in an entry read as missing | `Absent` |

Below an element the base covers the whole element, since an index may name another element once somebody inserted or
removed one before it: the base of `steps[3].name` alone could match a step the writer never read.

The base comes from the entry state the running handler invocation read. An operation on an entry
the invocation did not read, or read without seeing it, carries no base; a read that found the entry missing gives the
form *absent*. When the handle reads through a projection, also that of the only [view](#several-views) its owner shares,
and the invocation read no full state of the entry, the base of a path comes from the field of the projection's state that
takes the path's place or the nearest one above it, also under another name. A field taken from inside a record (`icon: look.icon`) that
the projected state lacks gives none, since the record itself may be absent, and neither does a whole entry.

**One base per place.** An operation needs no base, a block sends none and the owner compares none, when an earlier operation of the same
request already replaced its place: a `Set` or `RemoveFirst` at or above its base path, a `Set` without a path or a
`Remove` of the entry, or a `RemoveAll` that covers it. The earlier one carries the base. `Append` and arithmetic
replace nothing. Every other operation carries the base of the state its writer read, not of what the request has changed so
far, since the owner compares it with its committed state.

**The verb says whether insertions may stand side by side.** `Append` without a base is for a List in which every insertion
counts, in whatever order, such as a log. `Set` of the List with its base is for a List whose elements belong together, such
as the steps of a workflow, where a second insertion is a conflict that a person decides. This holds for a List at a nested path through
records alike; below an element of a List (`steps[3].badges`) `Append` carries the base of the element.

**Conflicts follow values.** Writers of different places of one record do not conflict, nor do those of different elements of
a List whose indices stayed. The same place conflicts unless the owner already holds the proposed value, and a record replaced as a whole
conflicts with a write below it only when the value there changed. Two writers below one element always conflict, as does one whose element moved.

A state schema that reaches [added fields](Schemas.md#added-fields) has no encoding, so its bases take the `Hash` form where those of the
plain contract are `Bytes` or the hash of an encoding. A writer and an owner that exchange bases therefore read the same added
fields; with different sets no base other than `Absent` matches. *Since: Unreleased.*

A base is a `GesChangeBase` of one of three forms:

| Form | Value |
| --- | --- |
| `Absent` | the writer read the entry, or the optional record that would hold the place, as missing |
| `Bytes` | the value's canonical encoding, at most 8 bytes |
| `Hash` | the FNV-1a 64 hash of a longer canonical encoding |

The canonical encoding of an entry or a place in it is its [wire encoding](Schemas.md#wire-format) through the type's
state schema bound without parameters, of the state alone or of the place's node on its own, starting at
bit 0 and padded to whole bytes; field rules normalize it, so −0 and 0 or a Quantity in another unit of the same value
encode alike. A state schema that needs parameters to bind, or reaches added fields, encodes nothing: its bases always take the `Hash` form, the
hash of the UTF-8 [value JSON](MessageFormat.md), its numbers written by the
[number writing rule](MessageFormat.md#number-writing), of the state normalized as for comparison (defaults applied, absent
optional and computed fields left out) or of the place's value. A value that cannot be encoded, a name the schema lacks up to
the end of the base path, a computed field, a path through anything but a record or an element, an element beyond the List and
an element of a field that is no List carry no base.
The state that a base comes from is always the whole state: a field the state or a record in it leaves out takes its
default, a sibling default reads the sibling, and a fixed List shorter than its count is filled with its default before
its base or that of an element is taken. In the hashed form a place normalizes on its own as it would within the whole state.

> **Since: 0.7.0** — public base computation

The function is public, so that a writer without a script host computes the same bases as a host: C#
`GesChangeBase.Of(type, state, path)`, Swift `GesChangeBase(of:state:path:)` and TypeScript
`GesChangeBase.of(layout, typeName, state, path)` ([PublicApi](PublicApi.md#change-requests)). It takes the
state the writer read, not its edited copy, and the path of the operation, which it cuts itself, and gives
`Absent` for Nothing and no base where the rules above give none.
A whole-entry base takes the state as the owner holds it, with defaults applied: a Map or Record of the state that lacks
a stored field is an argument error, since the field would take its default and give a base the owner never computes from
its stored value, or Nothing for a required field that takes Nothing, which the owner's state holds; only an optional
field may be left out or hold Nothing, as the owner's state leaves it out. A
whole-entry base of a Record of another type, such as a projection's, is an argument error too, as is a text that is no
[change path](#change-paths) and a type without state; the base of a path in a projection's Record is the base of the full
state at and below every top-level field the projection takes by its bare name
([Schemas](Schemas.md#projections)). Which operations carry a base stays with the caller, which applies the rules above itself. TypeScript binds the state schema from a generation layout that holds the handle type and its state
as a type; a state that reaches no parameter encodes there exactly as without parameters, and one that reaches a
parameter, as its layout's `bindingHashDepends` lists, takes the `Hash` form of its JSON.

### Parked conflicts

> **Since: 0.7.0**

A host *parks* the conflicts of a change request instead of only rejecting it when every conflict the
[bases](#change-requests) leave is on a type declared `conflicts keep` ([Schemas](Schemas.md#handles)) whose source is
not read-only. The request is still rejected with `#conflict` and changes no entry of its types; its transaction instead
writes one entry per conflicting [base path](#change-bases) into the built-in internal store `@Conflict`, and the answer and the log carry
the number of entries. A request with a conflict on any other type, and one whose replay failed, is rejected with
`#conflict` and parks nothing.

An entry is keyed by the owner's transaction id of the request with the part `'<Type>:<id>[/<part>]/<path>'`, the entry
handle without `@` and the base path, so `@Conflict:7/'Target:3/strength'`; it
is empty for the whole entry. Several operations with one base path park one entry, so all that conflict below one element
(`steps[3].name`, `steps[3].due`) park the entry of `steps[3]`, whose values are those of the whole element. Its state is a Record of type `Conflict`:

| Field | Value |
| --- | --- |
| `author` | the request's author party |
| `base` | the value the writer based the operation on, printed; absent when the base is `Absent`, a hash, or decodes to no value |
| `current` | the owner's committed value of the path, printed; absent for a missing one |
| `entry` | the entry handle as Text, for example `@Target:3` |
| `path` | the base path |
| `proposed` | the value the request would have given the path, printed; absent for a removal |
| `transaction` | the author's own transaction id |

Printed values use the [document](Documents.md) form of the value on one line. The request is rejected with
`#ownerLimit` and parks nothing when a part exceeds 65535 UTF-8 bytes, when a printed value exceeds the host's
`WithConflictTextLimit(bytes)` (Swift `withConflictTextLimit(_:)`), 4096 bytes by default, or when a type would then hold
more parked entries than the `max` of its `conflicts keep`, those of earlier requests included.

`@Conflict` belongs to the host, not to a Program: no Program declares it and no source can be registered for it. It
keeps its entries until a [transaction](Language.md#parked-conflicts) removes them, which is the only verb a script may
apply to it, and counts toward the storage limit: a park beyond it rejects the request with `#storageLimit`. `Reset(keepStorage)` keeps or clears it with the other stores;
`PrintStores` and `LoadStores` handle it like an internal type, and `SnapshotStores` lists it while it holds entries.

### Compensation

> **Since: 0.7.0**

A writer's host that settled a routed [change request](#change-requests) `#unreachable` may learn later that the owner
applied it after all. *Compensation* undoes such a request at the owner, so that both sides agree it did not happen.

**Window.** `WithCompensationWindow(microseconds)` (Swift `withCompensationWindow(_:)`), 0 by default, bounds both sides
on the host's clock. An owner keeps the before-images of each change request it decides for that long after the
decision; a writer remembers each request its timeout settled for that long after the timeout. Window 0 keeps nothing,
so no request is compensated.

**Writer.** When `ReceiveChangeAnswer` reports an application of a request the timeout settled, within the window, the
host calls `Compensate(id, type)` on the request's route once, with its own transaction id and the type of the request's
first operation; a rejection, or an answer after the window, needs nothing. The transaction stays `#unreachable`. A
keyed request has one application at the owner, which a later request of the host with the same key, route and type
repeats: while such a retry is pending, an application of the late request waits for its answer. An applied retry keeps
the application, so the late request is forgotten; a rejected or unreachable one leaves it to its compensation, which the
host then sends. The
owner's answer goes to `ReceiveCompensationAnswer(id, reason)` (Swift `receiveCompensationAnswer(_:reason:)`), which
returns whether the host awaited it: `None` sets the transaction's `compensated` field in the [log](#transaction-log),
and another reason reaches the observer's `CompensationFailed(id, 0, reason)`. A route that throws, or no answer within
the [change request timeout](#change-requests), fails the compensation `#unreachable`, also when the answer arrives after
the timeout before a pump noticed it; the host does not send it again,
also not after a lost connection. The host remembers at most `GesRuntimeLimits.MaxCompensationImages` such requests and
forgets the oldest beyond it, which fails an awaited compensation of it `#unreachable`. Waiting late requests keep the host from being idle only while a compensation is
awaited with a timeout. `Reset` forgets them and fails an awaited compensation `#unreachable`.

**Owner.** An embedding or the [network](Network.md#change-requests) submits a compensation with
`CompensateChangeRequest(request, sink)` (Swift `compensateChangeRequest(_:sink:)`), a `GesCompensationRequest` of the
author party, the author's transaction id, the type and, for a [view](Network.md#change-requests) of it, the `Projection`,
which the host does not read. It counts as a queued message for `MaxQueuedMessages`; when the
queue is full the sink receives `#ownerLimit` at once. Otherwise the next frame takes it with the queued change requests,
in submission order, and answers the sink exactly once with `CompensationAnswered(request, reason)`:

| Answer | When |
| --- | --- |
| `None` | the host restored every entry the request wrote, the entries it removed [with their root](#entries-and-their-root) included |
| `#conflict` | a session [leases](#leases-in-a-host) an entry, an entry changed since the request, its inverse breaks a field rule, or restoring it would leave an entry tied to its root without [it](#entries-and-their-root), so a created root with entries written since stays; the other entries are still restored |
| `#expired` | the host keeps no before-images of the request: the window is 0 or passed, the bound dropped them, or the request is unknown |
| `#notFound` | the host rejected or parked the request, so it applied nothing |
| `#notCompensable` | the type's participant applied the request or still decides it, which the host cannot undo |
| `#ownerLimit` | the queue was full |
| `#unreachable` | the host was reset before it took the compensation |

The first answer of a request is kept, and a repeat answers it again; a keyed repeat answers that of the first request.
A `#notCompensable` given while the participant still decides is that first answer too, whatever it decides.
Per entry the host applies the inverse when every operation of the request on it is an exact Int64 `Add` or `Subtract`
of a whole field: the entry must still hold Int64 values of the same unit, and the inverse values must fit the field rules
of the schema, else it is a conflict. Every other entry gets
its before-image back when it is still as the request left it: at the same revision in the host's own storage, with the
same state in a native source; a removed entry is created again and a created one removed. The restored entries commit as
one new transaction with watchers and log entry, exempt from the storage limit; a commit the source or
the [commit writer](#commit-writer) refuses answers `#conflict`, and so does a source that fails to give an entry. The host keeps at most `GesRuntimeLimits.MaxCompensationImages` images, 4096 by default (a nonpositive
value disables the bound), at least one per applied request and one per transaction id of a keyed repeat that shares
its compensation, and drops the oldest requests' images beyond it; a request with more images than the bound keeps none,
so its compensation answers `#expired`, and a repeat for which even that leaves no room shares nothing, so its
compensation answers `#expired` too. `Reset`
clears them and answers queued compensations with `#unreachable`.

## Message Semantics

- Message arguments are ordered `GesMessageArgument` name/value
  pairs. Their order is part of `SignatureId`; neither Core construction nor
  conformance decoding derives it from a map's iteration order.
- Named argument labels must be unique after portable normalization. Repeated
  `_` labels remain valid because they represent distinct positional arguments.
- C# tuple construction is a `CSharpBridge` convenience. Its dictionary adapter
  requires a known `GesMessageSignature` and binds values in that
  signature's declared order.
- `Receive(message)` captures current subscription snapshots and queues the
  message locally. It never invokes the outbound sink.
- **Since: 0.5.0:** Only the host uses the system endpoints `initialization` and
  `undeliverable`. No Message can be constructed with those names and no Program can
  create one, as [Program validation](Bytecode.md) rejects them outside handler entries. An observer
  still sees the host's initialization message, and `Receive` rejects it. Signatures
  and handlers keep the names to subscribe.
- *Since: 0.7.0.* `Wants(name, tags)` (Swift `wants(_:tags:)`) answers whether a
  current registration could take a message of that name and those tags, without building
  or receiving one. It is true exactly when the host is ready, the normalized name is a
  message name (not empty, `initialization` or `undeliverable`), and either some current
  registration of that name accepts the tags by its `matching`, `|` and `without` filters,
  or some current `undeliverable` registration accepts them by its own filters, as dispatch
  falls back to it. Registrations count by name alone: exact-signature handlers whatever
  their labels, message-name handlers, native subscriptions, and the handlers of an instance
  whose later initialization is still pending. Arguments, labels, queue capacity, refs and
  `resolved` arguments are not considered, so a true answer promises nothing; after a false
  answer every `Receive` of a message with that name and those tags is refused until
  `HandlerRevision` changes. Deliveries already captured for a detached instance do not count.
  Name and tags are normalized and checked as message construction does, and malformed ones
  are rejected the same way; tags may be checked tag values or tags as given, with or
  without `#`.
- *Since: 0.7.0.* `HandlerRevision` (Swift `handlerRevision`) starts at 0 and changes,
  by an unspecified amount, on every successful Load, successful detach (including the detaches of a
  failed Start and of a failed later initialization), native subscribe, successful
  unsubscribe, Start that makes the host ready, and Reset. Receive, Emit, Publish, pumping,
  dispatch, timers, watchers and store subscriptions never change it, so `Wants` answers are
  a function of name, tags and `HandlerRevision`.
- `Emit(message)` does the same from a running handler.
- `Publish(message)` first attempts the same local enqueue and then calls the
  host's single synchronous `IGesPublishSink`, if configured.
- `GesPublishResult` reports `LocalAccepted`, `OutboundAttempted`,
  `OutboundAccepted`, `OutboundDeferred`, and derived `AnyAccepted`. Sink rejection or exception
  never rolls back or corrupts local delivery. The observer sees the result.
- Queue limits count logical messages, not handler invocations.
- A send needs a queue slot for an instant message with local recipients and
  for every delayed entry. When it finds `MaxQueuedMessages` reached
  outside initialization, an Emit or Publish statement and a native Emit or
  Publish drop the local message, report the limit to the observer and continue
  the handler. A result-bearing or delayed send instead stops its handler with
  that limit before the send is observed.
- Each queued message owns immutable exact/name subscription snapshots and a
  cursor. Every matching handler finishes in priority/registration order before
  the next logical message starts.
- A detach, unsubscribe, subscribe, or load during dispatch does not modify
  already captured snapshots. It applies when a later message is enqueued.
- `on initialization` is a special per-instance handler, never normal external
  input. The initial Start barrier and subsequent FIFO initialization follow
  [Loading and startup](#loading-and-startup).

## Portable State Machine

> **Since: 0.2.0 — Waiting and delayed-work transitions**

The following pump states apply after successful Start. Initial loading and the
terminal startup-failure state are defined in [Loading and startup](#loading-and-startup).
Here `Ready` means queued work, distinct from the public `IsReady` startup flag.

```mermaid
stateDiagram-v2
    accTitle: Portable host pump states
    accDescr: Runnable snapshots move the idle host to Ready, and pumping starts Dispatching. Native handlers are atomic. Script handlers can pause and resume across frames, then return to Dispatching on completion or failure. After a message completes, the queue determines Ready, Waiting or Idle. Safety-limit stops are described in the transition table.
    direction TB
    Idle --> Ready: Enqueue runnable work
    Idle --> Waiting: Only future work
    Ready --> Dispatching: Pump next snapshot
    Dispatching --> Dispatching: Native handler
    Dispatching --> ScriptRunning: Script handler
    ScriptRunning --> Paused: Frame budget exhausted
    Paused --> ScriptRunning: Resume in a later pump
    ScriptRunning --> Dispatching: Handler completes or fails
    Dispatching --> Ready: More runnable work
    Dispatching --> Waiting: Only future work remains
    Dispatching --> Idle: Queue empty
    Waiting --> Ready: Pump with due or runnable work
```

The diagram is an overview; the transition rules include the following actions
and results. `RuntimeError` and `RuntimeLimitReached` are pump results, not
additional startup/readiness states.

| State / event | Action and next state |
| --- | --- |
| Idle; Receive, Emit, Publish, or Load with late initialization | Enqueue the captured snapshot. Runnable work leads to Ready; only future work leads to Waiting. |
| Ready; pump | Dequeue one logical message and enter Dispatching. |
| Dispatching; next native handler | Reset the per-handler safety budget and invoke atomically; remain Dispatching. |
| Dispatching; next script handler | Reset the per-handler safety budget; bind linked Program, entry and message to the host VM state; enter ScriptRunning. |
| Dispatching; no remaining handler | Complete the logical message. Continue in Ready when runnable work remains, Waiting when only timers remain, or Idle when the queue is empty. |
| Waiting; caller pumps | At or after NextMessageDelay, promote due messages behind runnable FIFO work and enter Ready. Remain Waiting if no work is runnable. Newly enqueued runnable work can be pumped before a future deadline. |
| ScriptRunning; frame budget remains | Execute opcodes synchronously; remain ScriptRunning or return to Dispatching. |
| ScriptRunning; frame budget exhausted outside a transaction block | Enter Paused and retain the VM state. Resume that handler in a later pump. |
| ScriptRunning; frame budget exhausted inside a transaction block | Remain ScriptRunning until the block ends, then enter Paused; see [Frames and transaction blocks](#frames-and-transaction-blocks). |
| ScriptRunning; handler completes | Fully reset VM state and return to Dispatching. |
| ScriptRunning; handler fails | Report the diagnostic, fully reset VM state and continue Dispatching; the pump result is RuntimeError. |
| ScriptRunning; handler safety limit reached | Reset VM state and stop the pump with RuntimeLimitReached. |


`ExecuteFrame(opcodeBudget)` is a caller-thread scheduler slice. Its opcode
budget is independent from safety limits and may pause only script bytecode outside
[transaction blocks](#frames-and-transaction-blocks); native handlers remain atomic. `RunToCompletion()` pumps synchronously until the
host becomes idle, only future work remains, or a runtime limit stops the run. Core code starts no thread
and performs no synchronization. A host is serial but not thread-affine: only
one caller may access it at a time, while later frames may run on another thread
when the embedding environment supplies the required happens-before handoff.

The processed-message limit counts completed logical messages of ordinary pumps, after all of
their captured handlers have finished. After completing the configured number,
the pump reports `RuntimeLimitReached` and one corresponding observer event only
if another logical message remains queued. That next message stays queued and
is not started until a later pump call. If completing the last message drains
the queue exactly at the limit, the pump returns `Completed` without a
processed-message-limit observation, unless an independent error or limit
determines the result. These rules apply to both `ExecuteFrame` and
`RunToCompletion`, to native and script handlers, and to messages enqueued by
handlers during the pump.

### Frames and transaction blocks

> **Since: Unreleased**

A handler never pauses inside a [transaction block](Language.md#transactions), on any host. A block is open from the
instruction that begins it to the one that commits or rejects it.

- **Overrun.** A frame whose budget is used up while a block is open goes on until the block ends, and then ends before the
  next instruction. This includes everything the block runs: the functions, predicates and constructors it calls, its loops and
  the steps that [lazy Records](#lazy-records) charge. The rest of the handler, the message's other handlers and the
  next message wait for the next frame, a second block right behind the first too. A budget that is used up just
  before the block begins pauses there, and one that is used up with the block's last instruction pauses behind it without an
  overrun.
- **Result.** `ExecutedOpcodes` reports what the frame executed, the overrun included, so it may exceed the budget. The host
  carries nothing over: the next frame gets the budget it is given. An embedding that evens out its frames subtracts the
  overrun itself.
- **Limit.** `MaxExecutionSteps` counts the steps of the overrun like all others and stops a handler whose block does not
  end; the block then [writes nothing](#transactions), and the pump result is `RuntimeLimitReached`. So a frame executes at
  most what one handler had left of that limit beyond its budget. A block whose last instruction is the last step
  allowed commits, and the handler stops with the limit behind it. On a host without that limit only the
  other limits stop a block, and a block that never ends never ends the frame.
- **Keyed blocks.** A repeat of a live [key](#idempotency-keys) skips the block and only names its first transaction. It opens no
  block, so the frame may end there.

### Literal parsing limits

Each `parse` and `parse strict` invocation has fixed portable bounds, applied only while executing
`ParseLiteral` or the public literal parsing API: at most 1,048,576 input Unicode scalars (`MaxLiteralInputScalars`),
64 nested List/Map/Dice/Vector/Point containers (`MaxLiteralDepth`), and 65,536
total List items, Map entries, Dice rolls, and explicitly supplied Vector/Point
components across the whole input (`MaxLiteralItems`). A Dice, Vector, or Point
literal consumes one container level, including an empty form; its syntax does
not imply an additional List. Omitted spatial components do not consume items.
Duplicate Map keys
still count as entries. Scalar roots do not consume an item or nesting slot.
Exactly each bound is allowed; the next scalar, nested container, or item
exceeds it. Input length is checked before recognition. Nesting and item bounds
are checked incrementally before creating the next container or reading the
next item; trailing syntax errors do not undo a limit already encountered.

One invocation also materializes at most `MaxRangeItems` Range items into Lists
in total, as in `:List(:Range(...))` forms; each materialization adds its full
Range length before the List is created. The total uses the Host's configured
`MaxRangeItems` and replaces the per-cast Range check inside `parse`: a single
Range longer than the limit already exceeds the total, so it exhausts the
handler like any other literal bound instead of producing an empty List.

Exceeding a bound exhausts the current handler with the existing runtime-limit
mechanism and the corresponding stable limit name and numeric bound. It does
not return original Text as a recognition fallback or emit a partial value.
Previously completed effects remain observable and subsequent queued messages
can run normally. The counters are local to one parse invocation; programs
without `parse` maintain no parsing state or counters. The public literal
parsing API has no handler to exhaust and instead fails with a literal limit
error, as owned by [Text semantics](Semantics/Text.md#recognition-outside-a-program).
[GES documents](Documents.md#limits) apply the same bounds per document.

### Iterator and Generated-Collection Limits

`MaxLoopIterations` counts successful iterator advances across all loops and
iterator-backed selectors in one handler. A present `nothing` item consumes one
iteration, just like any other value. Exhaustion and non-iterable sources consume
no successful-advance iteration. Compound intersection/difference additionally
charge this same counter before visiting each left candidate and before each
right search slot (including already-used slots). Map compound operations charge
each left candidate, each key-list validation item and each key search comparison. Failed searches therefore
cannot perform unlimited work inside one opcode. Exactly the configured number of advances is allowed; attempting
another successful advance stops the handler before its loop body or selector
expression executes. Nested and sequential loops share this counter. Frame
pauses retain it, and starting the next handler resets it.

`MaxGeneratedCollectionItems` bounds each collection incrementally materialized
by generated lists and iterator-backed selectors. The limit applies to retained
items, rather than the number of source items visited or a cumulative total
across separate collections:

- Compound iterator search masks and retained map results are individually
  bounded before growth. Cartesian pair Lists and entry Maps count their own
  retained components when materialized; direct register output creates no such
  collection and does not charge its size. Native Cartesian checks its outer
  product size using overflow-safe arithmetic before allocation.
- List projections, filters, and generated lists count every appended result,
  including `nothing`.
- Map projections count distinct accepted keys. Replacing an existing key's value
  does not grow the map; skipped empty or `nothing` keys do not count.
- Distinct-by projections count retained distinct keys, so discarded duplicates
  do not count again.
- Order-by projections count every buffered source item.
- Group-by projections limit both the number of groups in the result map and
  the number of items in each group's list, independently.

Exactly the configured collection size is allowed. Before an insertion would
exceed it, the runtime rejects that insertion without growing the collection and
stops the handler without returning a partial projection result. Previously
completed effects remain observable. This is an incremental materialization
limit, not a byte-allocation budget or a bound on existing input collections.

Operations that visit the items of a Range inside one opcode charge the same
`MaxLoopIterations` counter for each visited Range item, before visiting it:
`:contains any` and `:contains all` for each candidate of a Range, `HasAny` and
`HasAll` for each item of a binary64 Range, and `starts with` and `ends with`
for each compared pair when both operands are Ranges. Against an iterator,
`:contains any` and `:contains all` visit every Range candidate before the
search, because the iterator is read once. Integer Ranges need no visits where
their bounds decide the result: `HasAny` is true unless the Range is empty or
just `0`, `HasAll` is true unless the Range contains `0` (an empty Range has
all), and `starts with` or `ends with` between two integer Ranges compares the
first or last terms and, beyond one item, the steps. Shuffling a Range
materializes it, so a Range longer than `MaxRangeItems` reports that limit and
shuffles to an empty List, as the List cast does; choosing items at random from
a Range draws positions among the items not chosen yet and does not materialize
it.

For either limit, a nonpositive value disables that limit. An exceeded limit
produces one structured runtime-limit observation for the failing handler and
stops the pump with `RuntimeLimitReached`. Normal handler cleanup restores random
boundaries and clears VM state. Remaining handlers and queued messages stay
available for a later pump call.

### Value nesting

> **Since: 0.5.0**

`MaxValueDepth` (default 64) bounds how deeply a handler nests the values it
constructs. A List, Map, Record or Message is one level deeper than its deepest
item, field or argument; every other value, including Dice, Bytes, Ranges,
Vectors, Points and external values, has depth 0, so a List of numbers has
depth 1 and an empty List also has depth 1. Exactly the configured depth is
allowed. Constructing a deeper value stops the handler with this runtime limit
before its next instruction, without returning the value; previously completed
effects remain. Values a handler receives as arguments, and values native code
builds through the API, are not checked until the handler nests them further.
A nonpositive value disables the limit.

The bound exists because converting, comparing, hashing and releasing a value
walks its nesting recursively in both ports. Without it, a handler that wraps
its accumulator once per step, or a message chain that wraps its argument once
per message, could exhaust the native stack, which neither port can catch. With
the default, every value a script builds converts and compares within the stack
of a 512 KB thread, and also stays within the nesting bounds of `parse` and of
the JSON codec. Each container records its depth when it is built, so the check
costs no walk of its items.

### Lazy records

> **Since: 0.7.0**

A [lazy Record](PublicApi.md#lazy-records) is a Record whose fields its embedding's source reads on demand. Every
instruction of a script handler is one execution step of `MaxExecutionSteps`. Reading a field, testing the type, `type of`,
`[:count]` and a cast to the Record's own type build no map and cost no step beyond their instruction. A use of the whole Record (equality with another Record of its type, hashing, a conversion to Text or Map,
traversal, `[:keys]`, `[:values]`, storing and JSON, among others) builds its full map once; the
Record keeps the map for every later use.

Each lazy Record is charged to the host that last received it, or a lazy Record holding it in a field, as a message
argument, or that last kept it as a [handle state](#model-answers) a handler reads; a lazy Record the host projects from
another one is charged with it. A lazy Record that several lazy Records hold in their fields is charged to the host of
whichever of them that host received, so sharing it never moves its charge to another Record's host. When an instruction of a script handler of that host builds the map, the build costs one execution step per
field the Record's shape declares, absent fields included, charged after the instruction as if that many further
instructions had run; this happens once per lazy Record. If the charge takes the handler beyond `MaxExecutionSteps`, the
handler stops with that limit before its next instruction; exactly the limit is allowed, as for instructions. The charge
also counts against the slice of `ExecuteFrame`. Since the charge follows the Record, a state that the host holds across
handlers and that a handler has built costs later handlers nothing. A projected lazy Record costs the fields of its own
shape. Hashing an answer reads its fields and builds no map. A map the host builds for itself, for checking an answer,
a projection or a filtered projection's rule, costs no step, also during a script instruction; so does a map built while no script handler of that host executes, by
native handlers or the API; so does a map built by another host than the one the Record was
charged to, such as for a lazy Record that only ever reached that host inside a List, Map or eager Record.

Reading the handles a lazy Record holds, as the checks for refs and for internal handles do before a message is
enqueued and as the first state read of a handler does to find the Lists of handles it [batches](#handles), reads only its
handle fields and the fields its shape marks as nested, never its full map.

### Memory

Runtime limits bound the work, the nesting and the collection sizes of one
handler; they are not a memory budget. Concatenating Text, Lists, Dice or Bytes
and converting values to Text produce values whose size can double with each
instruction, so a few dozen instructions can request more memory than a
process has. C# reports a failed allocation as a handler error; Swift
terminates the process. A host that runs untrusted Programs bounds their memory
outside the runtime, for example by running them in a separate process with an
operating-system memory limit. A portable per-value size limit is deferred in
`BACKLOG.md`.

## C# Automatic Runner

Both native bridge runners are optional. They take ownership without implicitly
starting a loading host. Register handlers, load Programs, and call the runner's
synchronous Start; successful Start schedules remaining ordinary work. A runner
wrapping an already ready host schedules its pending work immediately. Both
runners serialize callbacks on a shared background dispatcher and expose readiness,
the last execution result and synchronized instance startup results.

**Since: Unreleased:** `PrepareFunction` of a runner's program registration gives a `GesBridgeFunction`, whose `Call` takes the runner's lock, so any
thread may [call a function](#function-calls-of-a-host) of the host. It waits for a pump that runs. What a completed call sent is pumped
afterwards like an accepted message. A call from a callback of the runner's own pump is `Refused` with `runtime.functionBusy`. A disposed or closed
runner, a detached registration at the preparation and a wrong number of arguments are errors of the application. Raw prepared functions of the host are not for a runner's
clients, as they bypass the lock.

`CSharpBridge.GesBridgeHostRunner` serializes access
to one host with a C# lock and schedules at most one pump job for that host on a
shared dispatcher. Concurrent `Receive`, `Load`, subscribe, detach, and
unsubscribe calls go through the runner: loading and subscribing return a runner-owned registration whose
lifecycle operations take the same lock, never the host's own handles. Creating a runner immediately schedules
one pump when its host is ready and already has pending work, including queued
messages, late initialization, or a paused script handler. No later `Receive` or `Load` is
required to start that work. An idle host waits for later accepted work.

The initial scheduling uses the same serialization gate and outstanding-job
guard as subsequent runner operations. The caller stops accessing the host
directly when transferring ownership; pending callbacks may start before
runner creation returns. Disposing the runner suppresses scheduled pumps that
have not started, while preserving the host's pending work.

Swift, Kotlin, Go, Rust, C++, and Unity provide
their own actor, executor, event-loop, or main-thread policy around the same
synchronous core contract.

## Hot-Path Rules

- Script registrations store `GesProgramInstance + EntryAddress`; no
  per-invocation delegate closure, runner object, or invocation interface exists.
- The queue is a preallocated growing ring of logical message envelopes.
- Dispatch selection walks captured arrays without constructing handler lists.
- Handler registrations prepare their dispatch signature once and reuse it for
  VM entry, observer callbacks, and diagnostics.
- Execution and publish results are value types.
- Program loading prewarms VM register capacity. Later register growth is
  geometric and bounded by `MaxRegisterValues`.
- Synchronous script call graphs are acyclic. A root handler has call-stack depth
  zero; every nested call adds one entry.
- After warmup, queue dispatch, handler selection, frame-result creation, and VM
  resume must not allocate. Message creation, emitted value payloads, extension
  behavior, and Conformance Markdown/YAML decoding are measured separately.
- Random boundary and scope storage is initialized on first use and retained by
  the host. Push, Pop, marker creation, overpush gating, and frame resume allocate
  nothing after that warmup.

## Conformance Porting Contract

Every implementation runs the Conformance Markdown cases through this sequence:

```text
source -> GameEventScriptProgram -> optional .gesb Write/Read -> Host.Load -> Host.Start
YAML step input -> GameEventScriptMessage -> Host.Receive
Host.ExecuteFrame or Host.RunToCompletion -> observed local/outbound messages
```

The same Markdown cases define ordering, tags, initialization, multiple programs,
frame pause/resume, runtime limits, and Emit/Publish/Receive behavior for every
language in the monorepo. Message `args` are always encoded as an ordered YAML
sequence of mappings with `name` and `value` entries, including nested message
values and expected local/outbound messages.

## Send IDs

> **Since: 0.5.0**

Every message the Host queues or processes carries a host-local send ID, a
positive Int64. A Host starts at 1 and assigns the next ID, in order of
occurrence, to each message queued by `Receive` or Emit, each processed Publish,
each delayed send, each arming of a repeating [named timer](#named-timers) and each
queued initialization message. An Emit or `Receive`
that queues nothing, for example without recipients or on a full queue, gets no
ID. Neither does a send rejected before it is processed: by an active
random-scope fault, an invalid or unrepresentable delay, a negative clock reading,
or a queue or named-timer limit that stops a result-bearing or delayed send. Every Publish the
Host processes owns an ID, even without local recipients and independent of the
sink outcome.
This is independent of the Boolean script result of a send: an Emit without
recipients returns true but has no ID. Send IDs therefore depend only on these
sends and are deterministic for identical inputs.

The ID belongs to the send, not to the immutable Message: it is never part of a
Program, a Message value, its JSON form or the outbound sink call, and IDs of
different Hosts are unrelated. Observer callbacks report the ID of the send they
describe: the Emit or Publish itself, its scheduling, and every dispatch of it,
including `undeliverable` fallback dispatch. Send ID 0 reports a send without an
ID. Without an observer, send IDs are unobservable and change no behavior.

A message with an ID that is removed before it is dispatched reports
`MessageDiscarded` with that ID exactly once. On initial-group failure these are
every pending initialization in load order, then every queued message in queue
order, then every delayed entry in deadline order, then every deferred
initialization Publish without a local queue entry in send-ID order. On
later-instance failure they are the failed instance's staged outputs and every
message it left without recipients: queued messages in queue order, then
delayed entries in deadline order, then its deferred Publishes without a local
queue entry in send-ID order. A deferred initialization Publish is never
released by a failed initialization, so its ID can appear only in this
callback; one with a local queue entry is reported once, with that entry. Dispatched and due
messages report no discard; their ordinary callbacks follow.

## Delayed dispatch

> **Since: 0.2.0**

Each Host borrows a monotonic clock reporting nonnegative whole microseconds.
The default clock measures actual elapsed time; an embedding can supply a clock
for deterministic simulation or testing. Clock reads never pump messages.

A positive finite time quantity is converted to microseconds, rounded upward.
Integer seconds are converted with checked integer arithmetic. Binary64 seconds
are multiplied by 1,000,000 using binary64 arithmetic and rounded upward; the
result must be smaller than 2^63. A negative input is invalid even if rounding
would produce zero. The absolute deadline is clock time at acceptance plus the
delay; overflow rejects the send. This is a minimum scheduling delay, not a
real-time execution guarantee.

Delayed entries capture the same recipient snapshot as instant enqueue. Newly
registered recipients do not receive older entries. Ordinary detach retains its
captured-delivery behavior. When deadlines become due, entries are appended to
the runnable FIFO in deadline order; equal deadlines retain enqueue order.
Promotion occurs between complete logical messages, never in the middle of an
active or paused handler. Future entries do not block runnable messages.

> **Since: 0.5.0** — delayed emits without recipients

A delayed emit whose snapshot, including the `undeliverable` fallback, is empty
at acceptance behaves exactly like the instant emit without recipients: it is
not scheduled, is observed as not queued, and its script result is unchanged. A
delayed publish is scheduled without local recipients, because its outbound sink
invocation remains due.

Publish delays both local delivery and the outbound sink invocation. A later sink
rejection or failure cannot change the Boolean already returned to script.
The existing sink diagnostic behavior remains applicable. Emit observations occur
at acceptance; delayed publish observations occur when the publication is released.

> **Since: 0.5.0** — scheduling observation

When an observer is configured, each accepted delayed send reports
`MessageScheduled` once with its send ID, immediately after it enters the delayed
queue and before the `MessageEmitted` of a delayed emit. Its deadline is the
absolute entry deadline in whole microseconds on the Host clock that
`NextMessageDelay` uses, neither a relative delay nor wall-clock time; the
publish flag distinguishes `publish … after` from `emit … after`. A zero delay is
an instant send (see `Language.md`), so it enters no delayed queue and reports
no `MessageScheduled`.

A delayed entry removed before it becomes due reports `MessageDiscarded` as
defined in [Send IDs](#send-ids). An entry that becomes due reports no
scheduling callback; its ordinary publish and dispatch callbacks follow with the
same send ID.

Init computes deadlines when the expression executes but cannot release its
outputs before its initial group or later-instance initialization succeeds.
Already due entries become eligible after that barrier. Initial-group failure
clears all outputs; later-instance failure clears its staged outputs and removes
captured deliveries to the failed instance without canceling independent outbound
publication or other recipients. Accepted sends outlive ordinary sender detach.
Delayed entries count towards the existing logical-message queue limit; promotion
does not reserve a second slot.

`RunToCompletion` and `ExecuteFrame` never wait or advance the clock. `Waiting`
means only future work remains, `Completed` means no work remains, and `Paused`
retains its frame-budget meaning. Errors and limits retain precedence.
`PendingMessageCount` includes delayed entries but excludes the active message;
`IsIdle` is false while delayed entries remain. `NextMessageDelay` reports remaining
whole microseconds, clamped to zero, or no value when there is no delayed entry.
Bridges and command-line adapters own timers and serialize all Host access.

## Wall clock

> **Since: 0.7.0**

Each Host also borrows a wall clock reporting whole milliseconds since 1970-01-01T00:00Z, the system's by default; an
embedding can supply one (C# `IGesWallClock`, Swift `GesWallClock`) for simulation or testing, such as the virtual wall
clock, which is set by hand and may go back. Only `:host.now()` of the
[standard host library](Language.md#standard-host-library) reads it: delays, timers, leases, deadlines and idempotency
windows stay on the monotonic clock.

The host reads the wall clock at most once per logical message, at the first call of `:host.now()`, and every later call in
that message, in each of its handlers, initialization included, gives the same `:Instant`. A message that does not call it
reads nothing. A reading outside the [range](Semantics/Time.md) of `:Instant` gives `nothing`. A reading is an observed input
like the monotonic clock's ([Determinism](Semantics/Determinism.md)), so a replay with the same readings repeats exactly.

## Named timers

> **Since: 0.7.0**

A named send (`emit|publish after|every duration named key`,
[Language](Language.md#named-timers-and-heartbeats)) registers a named timer under
the sending Program instance and the key's text, or the key itself when it is a
[handle](#handles). Each instance has one namespace
for emit and publish; instances never see each other's names. A timer has one
current firing at a time, which is an ordinary delayed entry with its own send ID
and follows [Delayed dispatch](#delayed-dispatch) unless stated here. Only script
handlers send named and cancel; a send without an active instance, during an
active random-scope fault, with a negative clock reading or with an overflowing
deadline yields false and changes nothing.

**Replacement.** A named send whose name is registered removes the old timer's
waiting firing, delayed or promoted but not yet dispatched, and reports it with
`MessageDiscarded`; a firing whose handlers already run only loses its name and is
not re-armed. The new entry gets a new send ID, so it orders after existing entries
with an equal deadline. A one-shot emit without recipients at acceptance is not
scheduled, exactly like an unnamed delayed emit, and leaves the name free after
removing the old timer.

**One-shot timers.** An `after` timer is registered until its firing starts
dispatch, or until a due firing finds no local recipient and is dropped without a
`MessageDiscarded` report, like an unnamed delayed send. A
zero delay is allowed and schedules a firing that is due at once. Recipients are
captured at acceptance as for an unnamed delayed send.

**Repeating timers.** An `every` timer needs a period greater than zero; otherwise
the send yields false and changes nothing. Each firing captures its recipients,
including the `undeliverable` fallback, when it becomes due, not at the send, and
an emit firing reports `MessageEmitted` then. When all handlers of a firing's
logical message complete, the timer re-arms one period after the clock reading at
that completion, under a new send ID. While the firing is promoted, dispatched or
paused across frames, the timer stays registered with that firing's deadline. A
firing without a local recipient reports `MessageDiscarded` for an emit, still
releases a publish to the sink, and re-arms one period after its promotion. Missed
periods are never caught up, and a re-arming deadline that would overflow ends the
timer.

**Cancel.** `cancel key` selects the sending instance's timer of that name,
`cancel named` all its named timers, and `cancel all` additionally its unnamed
delayed entries that are not yet due. Selected waiting firings and entries are
removed, a firing whose handlers already run only loses its name, and the
expression yields true if anything was selected. Removals are reported with
`MessageDiscarded` before anything changes: promoted firings in send-ID order,
then delayed entries in deadline order. A one-shot timer whose handler runs is no
longer registered, so cancelling it from that handler yields false; a repeating
timer cancelled from its own handler yields true and does not re-arm.

**Lifecycle.** Detaching the sending instance ends its repeating timers: a
waiting delayed firing is discarded and reported, while a promoted firing keeps its
captured delivery. One-shot firings outlive the detach like other accepted sends,
but their names are released. Named sends of an initialization are staged as its
outputs; a failed initialization abandons its timers with its other outputs, and a
[reset](#host-reset) clears all timers without individual reports.

**Limits.** Every waiting firing counts towards `MaxQueuedMessages`; a replacement
reuses the slot of the waiting firing it removes. A re-arming needs a slot too: when it finds
`MaxQueuedMessages` reached, the timer ends, its name is released and the limit is
reported to the observer, like a dropped Emit statement. `MaxNamedTimers` (default 0,
unlimited) bounds the registered names of all instances of a host; a replacement
does not count again. A named send that would exceed either limit stops its
handler with that limit before the send is observed, like a delayed send on a full
queue.

**Observation.** `PendingTimers` (Swift `pendingTimers`) is a snapshot of all
registered timers, ordered by deadline and then by send ID, with name (a Text or
handle value), deadline of
the current firing in whole microseconds on the Host clock, period in whole
microseconds (0 for `after`), message name, sending instance and publish flag.
Reading it never pumps. Every arming of a timer reports `MessageScheduled` with
its name and period: the first by its send and each re-arming of a repeating timer.
Unnamed delayed sends report no name and period 0.

## Deferred sends

> **Since: 0.7.0**

A deferred send (`emit|publish on … of`, [Language](Language.md#deferred-sends)) registers a watcher under the sending
Program instance. Only script handlers set one up; a send without an active instance or during an active random-scope
fault yields false and changes nothing, as a named send does. A watcher watches one entry, the parts of one root, a
whole store or one transaction. A watcher needs a type the host [owns](Language.md#ownership): an internal type, an
external type in the host's own storage, or one a writable or authoritative read-only [source](#sources) serves. Its
commits and the batches its source reports fire the watchers. On a type the host does not own (a cache, no source, no
state) the send yields false and registers nothing, because no commit or report would ever reach it; a type the host
caches through a route counts as watchable only while a [subscription](#subscriptions) covers the watch, or while its
route keeps the whole store current with a [static subscription](#subscriptions).

**Firing.** A [commit](#transactions) records which entries it inserted, modified with a changed field, and removed.
When the commit is complete, the host fires the watchers it concerns: watchers in setup order, and for each watcher the
recorded entries in [handle order](#handles). A firing is an ordinary logical message with its own send ID, enqueued
behind the messages already queued; its recipients, including the `undeliverable` fallback, are captured when it is
enqueued. An emit firing reports `MessageEmitted` then; a publish firing reaches the publish sink then and reports
`MessagePublished`. A firing without a local recipient is not queued, still releases a publish to the sink and leaves
an `every` watcher watching. A condition that holds already when the send runs fires at once, before the send yields.
A publish firing whose bound entry is a handle of an internal type is dropped and reported as
`runtime.internalHandleOutbound`.

**Membership.** A watcher through a filtered [projection](Schemas.md#projections) keeps membership: watching one entry,
whether it passed the projection's rules at the last look; watching a store, the set of its members, which the watch
builds from the entries the store's source lists when it starts. A store whose source lists no entries cannot be watched
through a filtered projection, and the send yields false. For each recorded entry the host reads the entry's current
state, as a read of the full state without a party, and applies the rules. The conditions then compare the membership
before and after: a creation enters the view, a removal leaves it or removes a member, a change modifies a member that
stays inside; a recorded entry outside the view before and after fires nothing. A source that hides the entry
(`NotVisible`) or fails leaves the membership unchanged and fires nothing; a failure is also reported as
`runtime.handleResolveFailed`, and a state that breaks the type's rules as `runtime.invalidHandleState`. Within a
handler the report fails that handler; outside one, as when the host applies reported changes or an acceptance, it
reaches the runtime observer, and a store watch whose source fails to list its entries there keeps its members. An entry
a cache evicts is not a removal and keeps its membership; a recorded creation always enters the view, whatever the
membership before. The bound entry is the handle through the projection. As the send runs, an entry watch through a
filtered projection of a type whose store the host keeps holds a creation when the entry is a member and a removal when
it is not; a store watch, and a watch of a type the host caches or resolves, holds nothing, as without a projection.

**Coalescing.** Per watcher, at most one firing per entry waits: an event for an entry whose firing has not yet started
dispatch queues nothing more. An `every` watcher of a store or of a root's parts sends one firing per distinct entry.

**Ending.** A watcher without `every` ends at its firing. An `every` watcher ends when it is cancelled or replaced,
when its instance detaches, at a reset, and watching a single entry also with that entry's removal: `every removal`
after that firing, `every change` without one. A named watcher stays registered under its name while a firing waits,
so `cancel` can still remove that firing; the name is released when its last firing starts dispatch.

**Names and cancel.** Named watchers and [named timers](#named-timers) share one namespace per instance. A named
deferred send replaces a registered timer or watcher of the same name, discarding its waiting firings with
`MessageDiscarded`. `cancel key`, `cancel named` and `cancel all` select watchers as they select timers; `cancel all`
also selects the instance's unnamed watchers. A selected watcher stops watching and its waiting firings are removed and
reported.

**Limits.** Every watching send and every waiting firing counts towards `MaxQueuedMessages`; a firing takes the slot
of the send it ends, and a replacement reuses the slot of the send it removes. A send that would exceed the limit stops
its handler with that limit before it is observed. An `every` firing that finds the limit reached ends its watcher and
reports the limit to the observer, like a re-arming timer. `MaxNamedTimers` counts named watchers and timers together.

**Lifecycle.** Detaching an instance ends its watchers and releases their names; firings already queued keep their
captured delivery. Deferred sends of an initialization are staged as its outputs; a failed initialization abandons
their firings. A [reset](#host-reset) clears all watchers without individual reports, whether or not it keeps the
storage. A commit on a store without watchers asks one counter and records nothing.

## Idle duration observation

> **Since: 0.3.0**

`IdleDurationMicroseconds` (Swift `idleDurationMicroseconds`) is an optional
nonnegative Int64 count of whole microseconds in the current ready, work-free
phase, measured with the Host's monotonic clock. It is absent before successful
Start and during pumping, active or paused handler execution, queued ordinary
messages or initialization, and delayed emits or publications. A deadline passing
alone does not finish work: the delayed entry must still be pumped.

The phase begins when successful Start or a pump returns with no active or
pending work. Accepted queued work ends it immediately; a later work-free
completion starts a new phase. Repeated observations, repeated Start, empty
pumps, subscriptions, loads without initialization and rejected inputs do not
restart an existing phase. A failed initial Start never establishes one. A
runtime error on a ready host does not itself prohibit a new idle phase if the
pump has actually left no active or pending work.

Reading the property never pumps, sleeps or schedules a message. External work
unknown to this Host does not affect the result. Embeddings choose their own
idle timeout and recovery message, such as a bot's `Idle()` event. The existing
`IsIdle` queue-emptiness observation remains unchanged and does not imply readiness.
All raw Host access still requires a single serialized caller. Native automatic
runners expose the duration under their gate and return no value after disposal
or close; they do not introduce an idle timer or automatic recovery messages.
