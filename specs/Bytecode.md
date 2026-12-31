<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Bytecode specification

> **Since: 0.1.0**

This document defines the portable bytecode shape for the
`GameEventScriptProgram` container.
The goal is a compact, portable, high-level bytecode for the GameEventScript DSL
that is naturally executable by a linear program-counter VM.

The public bytecode model is **operand-stack-free**. Normal expression
evaluation reads from and writes to explicit local registers. A portable call stack
is still part of the VM target state for calls, return addresses, frame
metadata, scoped locals, and resumable execution. A native implementation call stack is not part
of script control flow.

The public artifact exposes one global linear instruction segment, static
per-handler/program resource requirements, entry addresses for handlers,
callables, and type-field helpers, plus normalized
tables for strings, ushort lists, external references, debug metadata, and
pipelines. High-level language constructs lower either to normal linear
instructions or to explicit opcodes that reference normalized tables. Function
and predicate calls use public callable entry addresses in VM-owned frames.
Helper expressions run through linear entry addresses and isolate their
temporary registers from handler locals with temporary frame extensions. Predicate
calls use `Call` or `CallExternal` with
the NormalizeResultAsPredicate flag (`0x20`) set in their
[Modifiers](#modifiers). Local calls use direct `Call` instructions with target entry
addresses and contiguous staged argument sequences. Extension calls use direct
`CallExternal` instructions with argument register lists.
Extrema reduce operators, type constructors, local builders, message literals,
handler binding, casts, type checks, member access, and seeded-random
expressions are layout-free direct instructions.

## Goals

- Represent executable script code as one linear instruction memory.
- Make every executable position addressable by a stable instruction address.
- Use labels only as debug/dump symbols that point at instruction addresses.
- Use register-style instructions: every value-producing instruction writes
  to a destination register and reads operands from source registers or pools.
- Compile control flow such as `if`, loops, guarded choices, predicates, and
  functions into jumps and calls.
- Keep domain-heavy collection operations high-level when that is faster or
  simpler than expanding them into many tiny instructions.
- Preserve iterating and short-circuit behavior where the language requires it.
- Keep the public artifact portable: no VM execution state, executable delegates, no
  bound extension functions, no AST nodes, and no runtime value constants.

## Non-Goals

- No public exposure of bytecode runtime implementation types.
- No requirement that the debug dump format matches the binary `.gesb`
  encoding.
- No requirement to split every DSL operation into primitive opcodes.
- No operand stack for expression evaluation.
- No native implementation call-stack dependency for normal script control flow.

## Top-Level Artifact

The portable in-memory artifact is `GameEventScriptProgram`. The normative
`.gesb` V1 framing, segment registry, payload encodings, retention modes,
reader limits, canonical writer rules, and debug/source formats are specified
in [Binary format](BinaryFormat.md).

The five required runtime segments are ProgramMetadataSegment,
StringConstantSegment, UInt16IndexListSegment, BindingSegment, and CodeSegment.
DebugSymbolsSegment, SourceMapSegment, SourceArchiveSegment, and
BuildMetadataSegment are independently optional. `FileSize` is encoded by the
writer and is not kept as program state. Known sections are structured program
data, never retained raw bytes.

`OutboundMessage` bind entries list statically shaped `emit`/`publish` messages.
Their name and argument-name fields are the outbound message signature, allowing
loaders to construct outbound message-signature lookups without scanning the
instruction table.

Imports leave `EntryAddress` at `0xFFFF`. They are linked by table index from
instructions or side tables; extension and external-type implementation code is
not serialized into the script binary. Export bind kinds occupy `0x10` through
`0x1F`; import bind kinds occupy `0x20` through `0x2F`. Extension-call import
names are stored as `extension.function`; external-type import names
are stored as the type name. **Since: Unreleased:** the namespace of an extension
may have several segments, as in `navigation.core.distance`; the last dot
separates the function. Such a name has two or more segments joined by single
dots, each a lowercase ASCII letter followed by ASCII letters or digits;
anything else is an invalid Program. Readers of earlier versions reject a Program
with a longer name with `decode.invalidProgram`; names of two segments are unchanged.

**Since: 0.7.0:** every [handle type](Language.md#handles) a Program names is a
`HandleType` import (`0x22`) whose name is the handle type name without `@`. Its argument-name
list holds the type's 64-bit [link hash](Schemas.md#canonical-form) as four `u16`
elements, least significant first. Its `EntryAddress` is the first instruction that reads the
type's state, a `MemberAccess` of a key without `@` or a
`CastCustom` to its state schema, or (**Since: 0.7.0**) a `MemberAccess` of `@id` or `@rootId` of a handle statically
of a type whose id, or whose root's id, holds [several values](Schemas.md#ids-of-several-values), and `0xFFFF` when the
Program reads none. Handle type names
are unique among these imports. Instructions name handle types by text: `CheckCustomType` and
`CastCustom` take `@Name` or `@Name~`, whose name must have a `HandleType` import; a
`CastCustom` to `@Name` checks without converting and writes `nothing` on a mismatch.
<a id="projected-handle-operands"></a>`@Name(:P)` and `@Name(:P)~` name the [projection](Language.md#projections) `P` of
the state, a type name (**Since: 0.7.0**): a `CastCustom` to one gives a matching handle that view, narrowing a wider
one, and `nothing` for a handle whose view `P` does not narrow; `CheckCustomType` tests the same without converting. A
`HandleStateRead` of a handle reads its view's state. A `CastCustom` to a projection's schema name `:P` converts a
Record of a schema in `P`'s source chain to `P`, reading `P` from the host's registered handle types. A `CastCustom`
counts as a state read for an `EntryAddress` only when the compiler knows its operand statically as a handle of that
type; a conversion of any other value reads no state. The view is no part of the Program's
other data and needs no import of its own. On a
handle, `MemberAccess` reads the [meta members](Language.md#handle-meta-members) under keys that start with `@`
(*Since: 0.7.0*): `@version`, `@part`, `@cached`, `@resolved` and `@missing` read as their source members; `@id`
reads the identity as a Map with `root` and `part` for a handle with a part, as a Map with `root` alone for a handle
whose host type has a root, and otherwise as the plain id; `@rootId` (the compiler emits it for `h.@id` of a type with a
root and without a part) reads the identity as a Map with `root` and `part` or with `root` alone; an id of several
values of a type the host registered, also a root's, reads as its value and a Text that is not its canonical text as
`nothing` (**Since: 0.7.0**); `@Root` (the root
type's name with `@`, which needs a `HandleType` import) reads the root handle, without a version, of a type attached
to or keyed by that root; `@root` reads the root handle of the type the host knows for the handle, otherwise `nothing`.
Another key with `@` and a lowercase letter gives `nothing`, on a handle and on every other value. Every key without
`@` reads a field of the resolved state.

Existing string and compact list pools remain important. Constants that fit the
linear instruction shape are encoded directly in typed load instructions:
booleans and `nothing` have dedicated opcodes; integer and float payloads use
raw 64-bit bits split over `A`/`B`; text, tags, and handler message names point
into `StringPool`.

After physical register allocation, every message-handler bind stores its static
resource requirements, and so does every exported function (*Since: Unreleased*). `RequiredRegisterCount` is the maximum number of VM values
simultaneously retained while that handler runs. It includes the active frame,
staged values, and all live caller frames on the deepest synchronous call path.
`RequiredCallStackDepth` counts nested calls below the root handler, so a handler
that calls nothing has depth `0`. The program-level fields are the maxima across
all these entries and allow a host to reject or pre-warm a program at load
time without executing it.

These declarations are conservative upper bounds, not trusted evidence of the
code's requirements. Complete Program validation independently derives the
reachable frame, staging, and call requirements and rejects any handler whose
declared bound is smaller. A larger declaration is valid; the program-level
fields must still equal the maxima of the handler declarations. An unused
function, predicate, record constructor, or helper does not increase these
handler bounds; a Program without handlers declares zero for both fields.
Register operands are checked against their owning routine's frame, not the
Program's handler maximum. All retained routines are validated, including those
unreachable from handlers; unreachable instructions within a routine must still
fit that routine's maximum frame. Code outside any routine has no registers.

For this analysis, routine entries are executable binding addresses and direct
`Call` targets. A routine extends up to the next entry, or the end of the Code
segment. Its initial frame contains its arguments; a message-name handler has
one implicit Message argument. Bindings and calls to the same entry must agree
on the argument count. Direct call targets without a binding derive that count
from their callers' staged arguments.

Validation follows both successors of conditional branches and iterators.
Branches and fallthrough stay inside their routine; only calls and returns cross
routine boundaries. Each reachable instruction has one consistent incoming
frame length and staged-value count across all paths. `RegisterLocals` applies
its signed adjustment to that frame, and every register operand, including
register-list elements, must address the active frame. Frame lengths cannot be
negative or exceed the V1 register limit. Balanced local allocation/release in
loops is valid; a loop that repeatedly grows its frame is invalid. Staged
arguments follow the contiguous staging rule below and are cleared by their
consumer. Calls and record creation must stage exactly the callee's arguments.

The register bound is the maximum of the active frame plus staging and, at each
call site, the live caller frame plus the callee's register bound. Staged call
arguments become the callee's initial frame and are not counted twice. Call
depth is one plus the callee's depth, or zero for a routine without calls.
`CreateRecord` and the possible record-constructor call of `CastCustom` count as
synchronous calls. Requirements are propagated through the acyclic call graph,
including all branches regardless of runtime input. Requirements exceeding the
V1 field limits or inconsistent frame/staging states are invalid resource
metadata. Underdeclared resources are rejected at the Compiler, Reader, Writer,
and `Host.Load` validation boundaries before execution.

Internal iterator and builder values may only be used in their designated
operand roles. They must not be copied with `Move`, returned, staged, placed in
argument/tag lists or stored as ordinary collection elements. Builders may only
be read by the matching builder family; iterators may be consumed by the
iterator-aware collection operations. Complete Program validation follows each
reachable internal producer through control flow until its register is
overwritten or released, rejecting escapes with `InvalidOperand`. Ordinary
values and register reuse after an overwrite remain valid. This applies to
all Programs regardless of which compiler or assembler produced them.

The synchronous call graph must be acyclic. Direct and indirect recursion are
compile errors, and a loader must validate the same invariant for deserialized
programs before accepting them. Loops and bounded collection operations are the
portable repetition mechanisms.

## Portable Constants

The linear bytecode has no object-shaped constant pool. Constants that fit the
instruction word are encoded by typed load opcodes:

- `LoadNothing`, `LoadTrue`, and `LoadFalse` have no payload.
- `LoadInteger` stores a signed 64-bit integer in the numeric `I64` payload view,
  plus an optional numeric unit in the unit field of its [Modifiers](#modifiers).
- `LoadFloat` stores IEEE 754 double bits in the numeric `F64` payload view, plus
  optional numeric unit in the unit field of its Modifiers. `NaN`, `Infinity`, and `-Infinity`
  are represented by their IEEE bit patterns. `NaN` may still exist internally
  as a failed mathematical result, but the DSL surface normalizes it to
  `nothing`: presence checks treat it as empty and type checks treat it as
  DSL `nothing`.
- `LoadPercentage` stores a percentage ratio in `F64` and has no unit field.
  Percentage is a dedicated value kind, not a bytecode unit.
- `LoadText` and `LoadTag` store a `StringPool` index in the primary `X`
  operand.
- `LoadHandler` stores a `UShortListPool` message-shape index in `A`. The shape
  list is `[messageNameStringIndex, argumentNameStringIndex...]`.
- `LoadType` stores a `StringPool` index in the primary `X` operand; the string is
  the canonical text of a [type value](Language.md#type-values), such as
  `:Quantity(m/s)` or `@Drone(:View)` (*Since: 0.7.0*). The validator rejects
  any other text, also a List type such as `:List(:Actor) max 3`, which only data
  holds.

Constants are concrete. For example `1`, `1.0`, `1m`, and `1s` remain distinct
loads. Runtime operations and explicit `:Number` casts may normalize finite
integral results to integer values. Aggregate values are created by their
current constructors and collection operations rather than an object constant
pool.

String payloads are strict UTF-8 in `.gesb`. Runtime text length, indexing, and
iteration use Unicode scalar values, while SourceMap locations use UTF-8 byte
offsets. Names and tags referenced by bindings or typed operands must satisfy
the ASCII grammars in [Text semantics](Semantics/Text.md); the
shared program validator enforces this for compiler output and loaded binaries.

## Parameter Type Hints

Handlers, predicates, and functions may declare optional parameter type hints
using the same `as :type` language as value coercion:

```eventscript
on DamageTaken(unit as :Unit, amount as :Number) {
    publish DamageApplied(unit: unit, amount: amount)
}

predicate wounded(_ unit as :Unit) be unit.hp < unit.maxHp

function livingUnits(_ units as :List) be
    units[:filter unit where not (unit is wounded)]
```

Parameter type hints are not part of message or callable identity.

Predicates:

- `DamageTaken(unit,amount)` remains the signature id, regardless of parameter
  type hints.
- Callable signatures still use names, labels, and positions, not types.
- There is no overload resolution by type.
- Functions or predicates of one kind may overload a name only through distinct
  ordered external-label signatures. Function and predicate names may never
  overlap, even when their signatures differ.
- A parameter type hint means "coerce this bound value as the entry starts".
- Coercion is lenient and uses the same conversion predicates as
  `value as :type`.
- After entry coercion, the compiler and VM may treat the local register as
  normalized to that type for optimization.

The portable metadata carries the hint:

```text
HandlerParameterEntry
  ExternalLabel
  LocalName
  Register
  TypeName?
```

The executable code should contain explicit coercion instructions so the program
counter and dump show where normalization happens:

```text
@0000 RegisterLocals locals+=localCount
@0001 Cast dst=r0 src=r0 kind=Custom type=:Unit
@0002 Cast dst=r1 src=r1 kind=Integer
```

Handler arguments are preloaded into registers `0..n-1` before the entry starts.
Untyped handler parameters therefore emit no binding instruction. Callable
parameters use the same register/type metadata externally; the call ABI stages
arguments before `Call`, and the callee starts with those values already
assigned to registers `0..n-1`.

## Instruction Addresses

An instruction address is the zero-based index into `Code`.

```text
@0000 LoadInteger dst=r3 value=3
@0001 Add dst=r4 left=r1 right=r2
@0002 JumpIfNotTrue cond=r4 target=@0010
```

Predicates:

- Runtime instructions store numeric addresses, not label strings.
- Labels are optional debug symbols: `L_if_else = @0010`.
- All handler, callable, type-field, and helper entry points are addresses in
  the same global `Code` array.
- Address `-1` means "none" only in metadata fields where an optional address is
  explicitly allowed.
- A dump may group addresses by handler or callable, but address numbers are
  global and never restart inside a block.

## Instruction Shape

The portable instruction is compact and allocation-free to execute. Its encoded form is exactly 16 bytes: an opcode byte, a Modifiers byte, three `u16` words, and one `u64` payload. In-memory representations need not mirror this byte layout.

```text
Instruction
  OpCode
  Modifiers
  DestinationRegister
  XRegister, YRegister
  ConditionRegister, TargetAddress, EntryAddress
  StringIndex, ListIndex, SecondaryListIndex, BindId, TypeOperand
  Count
  ImmediateX, ImmediateY, Index
  AU, BU, CU, DU
  AS, BS, CS, DS
  I64, Payload, F64
```

Operands are interpreted by opcode:

- `Modifiers`: the opcode-defined flags, mode or unit field of the second byte, see [Modifiers](#modifiers).
- `DestinationRegister`: destination register for value-producing instructions.
- `XRegister`, `YRegister`: primary-word register operands.
- `ConditionRegister`, `TargetAddress`, `EntryAddress`: primary-word control-flow aliases.
- `StringIndex`, `ListIndex`, `SecondaryListIndex`, `BindId`, `TypeOperand`:
  primary-word pool/table or type operands.
- `ImmediateX`, `ImmediateY`: compact signed immediates in the primary word.
- `Index`: compact unsigned 1-based index in the primary word for `IndexAccess`.
- `Count`: signed local register delta alias over `ImmediateX`.
- `AU`, `BU`, `CU`, `DU`, plus signed `AS`, `BS`, `CS`, `DS` views:
  payload-word 16-bit views for wider opcodes.
- `I64`, `Payload`, `F64`: aligned payload-word literal views for signed
  integer payloads, raw unsigned payload bits, and double/float loads.
- Branch opcodes use the primary fields documented by their opcode shape.
- Iterator and pipeline terminal opcodes document their own register, immediate, and
  helper-entry fields explicitly. They do not use sentinel operands for absent
  parameters.
- Pool-backed opcodes use the documented `StringPool` or `UShortListPool`
  indices directly through aliases such as `StringIndex`, `ListIndex`,
  `SecondaryListIndex`, `AU`, or `BU`.
- `RegisterLocals Count` is the required prolog instruction for every executable
  entry address. Entry prologs use a non-negative signed count and add local
  registers beyond the arguments already present in the frame. Negative counts are
  only valid for normal scope exits. The bind/export tables do not carry this
  internal execution value.

Word and payload fields an opcode does not use are ignored unless its operand rules
require them to be zero. The Modifiers byte is never ignored: every bit an opcode does
not define must be zero, see [Modifiers](#modifiers). The instruction word does
not use sentinel operands for optional operands. Optional forms are represented
by distinct opcodes such as `ReturnVoid` and
`EmitMessageWithTags`, or by concrete empty pool entries. Side-table metadata may
still define its own optional `-1` fields where the table schema explicitly
allows them.

Opcode values are grouped in aligned operation-family blocks. Every family
starts at a `0x_0` boundary, and larger families may span multiple 16-value
pages. The VM still dispatches directly on the full opcode byte; the high nibble
is a portable layout convention and may be used by validators, dumpers, or
decoders. Each group owns at most one reserved tail range at the end of
the group, and Group 1 has none left; reserved opcode pages are not modeled as separate groups. The defined
groups are:

```text
0x00 Group 1: no-op, frame registers, jumps, calls, returns, emit operations
0x10 Group 1 continuation: emit/publish operations, casts, checks, move, access, handler binding
0x20 Group 1 type checks, loads, argument staging, value creation
0x30 Group 1 argument staging and value creation continuation
0x40 Group 1 record/external type construction, presence helpers, store reads, type values
0x50 Group 2: boolean algebra, comparison, math
0x60 Group 2 math/random/series continuation and numeric intrinsics
0x70 Group 2 numeric/degree intrinsics and trigonometry
0x80 Group 2 navigation/vector math intrinsics
0x90 Group 2 navigation/vector math continuation, reserved tail 0x98..0x9F
0xA0 Group 3: collection slicing, text/collection operators, map projections
0xB0 Group 3 membership, collection algebra, map projections, element terminals
0xC0 Group 3 iterators, aggregations, weighted terminals, collect terminals
0xD0 Group 3 generated collection/order/group/distinct builders, pattern operators, literal parsing, result-bearing sends, Cartesian, named timers, transactions, deferred sends, subscriptions, signature checks, nested transaction paths, failures, reserved tail 0xF5..0xFF
```

The exhaustive [canonical opcode field map](#canonical-opcode-field-map) in this document lists every defined opcode as its own row, and every group with an unused tail range ends with one `reserved` row for it.

### Experimental opcode reservation

> **Since: 0.4.0**

`0xF8..0xFF` (eight values) is reserved exclusively for local experimental
opcodes, within the reserved tail of Group 3. It must not be allocated to
permanent standard opcodes. `0xF5..0xF7` remains available for future standard
allocations.

This reservation defines no executable instructions or operand layouts.
Standard compilers never emit experimental opcodes, and standard Program
validators reject all eight values as `InvalidOpcode`, including when reading
or loading a `.gesb` file. Inline assembly does not bypass this validation.

An experimental build may implement individual values with explicit operand
validation, execution semantics and symbolic ASM support. The value's meaning
is local to that experiment: neither another experiment nor another build is
required to interpret it identically. Experimental Programs and `.gesb` files
are not portable distribution artifacts. There is no standard host switch to
accept these values and no change to the binary format version or instruction
encoding solely because this range is reserved.

If an experiment becomes a standard instruction, assign it an available
non-experimental opcode value and complete the normal specification,
implementation and Conformance requirements. Recompile experimental Programs;
the experimental value becomes available for reuse without a compatibility
mapping.

Large structured metadata belongs in tables and pools, not nested instruction
objects. Examples: `UShortListPool` message shapes/register lists, `StringPool`
names, bind tables, and optional debug layouts.

An instruction that produces a `nothing` value writes it to `DestinationRegister`. Returning
without a value uses `ReturnVoid`; returning a register value uses
`ReturnValue XRegister`. A routine may contain any number of returns. There is no implicit push. There are no operand-stack `Pop` or
`Duplicate` instructions in the portable target model.

### Modifiers

> **Since: 0.7.0** — per-opcode Modifiers

`Modifiers` is the second byte of every instruction. Its meaning is defined per opcode: each opcode lists the fields of
its byte in the Modifiers column of the [canonical opcode field map](#canonical-opcode-field-map), and every bit an
opcode does not define must be `0`. There are no global flags. `-` in that column means the opcode defines no field, so
its byte is `0`. An opcode defines its byte from these fields:

| Field | Bits | Opcodes | Valid values |
| --- | --- | --- | --- |
| unit | 0..5 | `LoadInteger`, `LoadFloat`, `StageInteger`, `StageFloat`, `CastUnit`, `CheckUnit` | a defined UnitId of the table below; `0` is no unit |
| NormalizeResultAsPredicate | `0x20` | `Call`, `CallExternal` | normalizes the result to a Boolean or `nothing`, as a predicate result; a [failure](#failures) stays one (*Since: Unreleased*) |
| Numeric | `0x40` | `Move`, `Add`, `Subtract`, `Multiply`, `Divide`, `Power`, `IntegerDivide`, `Modulo`, `Remainder`, `Min`, `Max`, `Negate`, `Abs`, `Clamp` | the strict numeric view, see [Numeric arithmetic mode](#numeric-arithmetic-mode) |
| Strict | `0x40` | `ParseLiteral` | `parse strict` |
| KeepFailure | `0x20` | `Cast` | the cast of a declared type: a failure in `X` is written as it is (*Since: Unreleased*) |
| Iterate | `0x20` | `KeysOfStore`, `ValuesOfStore`, `EntriesOfStore`, `KeysOfParts`, `ValuesOfParts`, `EntriesOfParts` | writes an iterator over the read |
| mode | 5..7 | `IteratorCreate`, `IteratorCreateOrJump` | the modes `0` to `6` of [Compound iterator operand encoding](#compound-iterator-operand-encoding); `7` is invalid |
| Components | `0x20` | `IteratorNext` | component output |
| Repeat | `0x20` | `EmitNamed`, `PublishNamed`, `EmitOn`, `PublishOn` | a repeating named or watching send |
| WithTags, Indirect | `0x40`, `0x80` | the [result-bearing sends](#result-bearing-send-instructions), named and watching sends | a tag register list; a Message register instead of a binding |
| Overwrite, Keyed | `0x20`, `0x40` | `TransactionBegin` | see [Transactions](#transactions) |
| Element | `0x20` | `TransactionArithmetic`, `TransactionStore`, `MakeHandle` | see [Transactions](#transactions) |
| CheckedCast | `0x40` | `TransactionStore` | see [Transactions](#transactions) |
| WithHandle | `0x20` | `TransactionCommit` | see [Transactions](#transactions) |

A set bit outside an opcode's fields, a unit field with a reserved UnitId and an iterator mode `7` are
`InvalidOperand`. Several opcodes may give the same bit different names; a name has meaning only for the opcodes that
define it. The Iterate flag makes the result register hold an internal iterator over the read, or `nothing` where the
List would be `nothing`, which only `IteratorNext`, `IteratorClose`, `JumpIfNothing` and the iterator-consuming selector
operands may read. Opcode-specific rules for combinations of a field with other operands stay with each opcode.

The unit field holds a UnitId. The UnitId map keeps the defined ids stable and reserves
room for likely game-domain units:

> **Since: 0.5.0** — UnitIds 4 to 18

> **Since: 0.6.0** — UnitIds 21 to 30

| UnitId | Unit | Portable name | Intended use |
| --- | --- | --- | --- |
| `0` | none | | Unitless scalar. |
| `1` | degree | `degree` | Angles, headings, rotations. |
| `2` | meter | `meter` | Positions, distances, ranges, radii. |
| `3` | second | `second` | Durations, cooldowns, tick time. |
| `4` | meter per second | `meterPerSecond` | Speed and velocity magnitude. |
| `5` | meter per second squared | `meterPerSecondSquared` | Acceleration. |
| `6` | kilogram | `kilogram` | Mass, load, inertia. |
| `7` | newton | `newton` | Force, thrust, recoil. |
| `8` | joule | `joule` | Energy, battery charge, heat energy. |
| `9` | watt | `watt` | Power, generator output, energy consumption over time. |
| `10` | volt | `volt` | Voltage for electrotechnical systems. |
| `11` | ampere | `ampere` | Current, charge flow, overload/thermal balancing. |
| `12` | hertz | `hertz` | Frequency, fire rate, polling, radio cadence. |
| `13` | square meter | `squareMeter` | Areas: hull surfaces, apertures, cross sections. |
| `14` | cubic meter | `cubicMeter` | Volumes: tanks, hulls, cargo. |
| `15` | watt per square meter | `wattPerSquareMeter` | Flux or intensity at a sensor, sensor sensitivity, background noise. |
| `16` | kelvin | `kelvin` | Temperature. |
| `17` | degree per second | `degreePerSecond` | Angular speed, turn rate. |
| `18` | decibel | `decibel` | Levels on a logarithmic scale: gains, attenuation, signal-to-noise. |
| `19` | watt per kelvin | `wattPerKelvin` | Thermal conductance: radiators, hull coupling, cooling. |
| `20` | joule per kelvin | `joulePerKelvin` | Heat capacity: hulls, tanks, heat sinks. |
| `21` | pascal | `pascal` | Pressure: tanks, atmospheres, hull stress. |
| `22` | kilogram per cubic meter | `kilogramPerCubicMeter` | Density: materials, fluids, atmospheres. |
| `23` | joule per kilogram | `joulePerKilogram` | Specific energy: fuels, latent heat. |
| `24` | joule per kilogram kelvin | `joulePerKilogramKelvin` | Specific heat capacity of materials. |
| `25` | newton meter | `newtonMeter` | Torque: motors, joints, reaction wheels. |
| `26` | kilogram square meter | `kilogramSquareMeter` | Moment of inertia. |
| `27` | degree per second squared | `degreePerSecondSquared` | Angular acceleration. |
| `28` | kilogram per second | `kilogramPerSecond` | Mass flow: fuel consumption, pumps, mining. |
| `29` | ohm | `ohm` | Electrical resistance. |
| `30` | coulomb | `coulomb` | Electrical charge, battery capacity. |
| `31` | byte | `byte` | Amounts of data: downloads, save files, memory budgets. |
| `32` | byte per second | `bytePerSecond` | Data rates: bandwidth, streaming, link capacity. |
| `33` | display point | `displayPoint` | Logical user-interface lengths: layout, spacing, hit areas. |
| `34` | em | `em` | User-interface lengths as multiples of the theme text size. |
| `35` | newton second | `newtonSecond` | Impulse and momentum: hits, kicks, thruster bursts. |
| `36` | newton per meter | `newtonPerMeter` | Spring stiffness: suspensions, joints, cloth. |
| `37` | newton second per meter | `newtonSecondPerMeter` | Damping: shock absorbers, drag coefficients. |
| `38` | cubic meter per second | `cubicMeterPerSecond` | Volume flow: pumps, pipes, ventilation. |
| `39` | kilogram per square meter | `kilogramPerSquareMeter` | Area density: armor plating, sheets, snow load. |
| `40` | decibel per meter | `decibelPerMeter` | Attenuation over distance: sound, radio, fog. |
| `41` | farad | `farad` | Capacitance: capacitors, energy storage circuits. |
| `42` | lux | `lux` | Illuminance: light levels on surfaces, sensors. |
| `43` | lumen | `lumen` | Luminous flux: lamps, light sources. |
| `44` | tesla | `tesla` | Magnetic flux density: magnets, fields, scanners. |
| `45` | watt per meter kelvin | `wattPerMeterKelvin` | Thermal conductivity of materials. |
| `46` | joule per square meter | `joulePerSquareMeter` | Energy per area: radiant exposure, fluence, armor energy. |
| `47` | henry | `henry` | Inductance: coils, electrotechnical systems. |
| `48` | sievert | `sievert` | Radiation dose. |
| `49` | character | `character` | User-interface lengths as multiples of the advance width of the digit zero in the current font (CSS `ch`). |
| `50` | meter per watt | `meterPerWatt` | Range per power: how far a radar, lamp or transmitter reaches per watt. |
| `51`–`63` | reserved | | Additional built-in or domain units. |

> **Since: 0.7.0** — UnitIds 31 to 50

The six-bit unit field holds UnitIds 0 to 63. Programs may encode only the defined UnitIds 0 to 50;
validation rejects the reserved ids 51 to 63. Unit arithmetic, symbols and literal spellings are
defined in [Language quantities](Language.md#quantities). The reserved ids keep additional units
representable without reshaping the instruction word.

## Execution Model

A host-owned reusable VM state contains only the active resumable handler:

```text
pc
frames[]
callStack[]
scopeStack[]
randomStack[]
activeHighLevelOperationState
activeLinkedProgram
activeMessage
```

Each frame owns a local register array or a frame slice in a shared register memory:

```text
Frame
  EntryKind
  EntryIndex
  ReturnAddress
  ReturnDestinationRegister
  FrameBase
  RegisterCount
  ScopeMark
  RandomMark
```

The VM executor itself is stateless. One host has at most one VM state and cannot
run two handlers concurrently. The state is rebound to a linked program and
entry address for each handler, retained only while a frame is paused, and fully
reset after completion or error. Program string pools, bind tables, resolved
extensions, and resolved external types live in the immutable host-linked
program structure instead of this mutable state.

The native implementation stack is not part of script control flow. `Call` pushes a portable frame
record onto `callStack`; `ReturnValue` restores the next `pc` and writes the returned
value to the caller's destination register.

Manual stepping pauses after the instruction budget is consumed, but never between a `TransactionBegin` that opened a block and the
end of that block ([HostRuntime](HostRuntime.md#frames-and-transaction-blocks)). The active
`pc` points the dump/debugger at the active instruction. If execution is inside
a high-level operation such as a pipeline, the VM may also expose
operation-local debug state such as selector index or item index.

## Entry Tables

Handlers and callables are metadata over the shared code segment. Their
`EntryAddress` points at a `RegisterLocals` prolog instruction. The instruction
immediately after the prolog is the first executable body instruction. Handler
and callable arguments are already present in registers `0..n-1` when their frame
starts.

```text
HandlerEntry
  MessageName
  SignatureId
  Parameters: ParameterEntry[]
  SignatureLabels
  RequiredTags[]
  RequiredTagAlternatives[][]
  ExcludedTags[]
  EntryAddress
  DeclarationOrder

CallableEntry
  Name
  Kind: Predicate | Function | ExportedFunction
  Parameters: ParameterEntry[]
  SignatureLabels
  SignatureId
  EntryAddress
  ReturnRegister
```

The local register count is intentionally not part of the bind/export metadata. It
is encoded as non-negative `RegisterLocals Count` at the entry address because it is
a VM execution detail needed equally by exported handlers/callables and private
helper entries.

`MessageHandler` entries subscribe by `SignatureId`. `MessageNameHandler`
entries subscribe by `MessageName` and tag filters only; the runtime invokes
them with a single direct `:Message` argument. Message-name handlers count as
normal delivery and therefore prevent `undeliverable` fallback when their tag
filters match. For `MessageNameHandler` entries, `SignatureId` still records the
synthetic message parameter signature `Damage(message)`, but it is metadata
and not the dispatch key. The label is always `message`; the name a source
handler binds the message to, such as `incoming_1` in `on Damage as incoming_1`,
is a local variable and is not encoded in the binding.

System endpoint entries use reserved lowercase names outside normal message
casing. Only handler entries may use them: an `OutboundMessage` entry and the
message shape of `LoadHandler` and `LoadMessage` with such a name are invalid
(**Since: 0.5.0**). The defined endpoints are:

```text
initialization
undeliverable as message
```

`initialization` is encoded as a `MessageHandler` entry without
arguments. It is not normal external dispatch input; the host queues all loaded
initialization handlers as instance-specific snapshots. Their Start barrier and
later FIFO execution are defined in [HostRuntime](HostRuntime.md#loading-and-startup).

`undeliverable` is encoded as a `MessageNameHandler` entry with message name
`undeliverable`. It receives the original `:Message` when no `MessageHandler`
or `MessageNameHandler` could be queued for the original message after
signature/name and tag filters were applied. System endpoints still use normal
handler metadata, priority, and declaration order.
`undeliverable` also supports tag filters; `initialization` is parameterless and
does not use tag filters.

**Since: 0.7.0:** a [change request handler](Language.md#change-requests) is a
`ChangeRequestHandler` entry (`0x14`) whose name is the handle type name without `@`, with
the single argument label `request`, ID `0xFFFF` and no tag filters; a Program has at most one
per type. The host invokes it like a constructor with the request Record; `accept` returns
`true`, `reject` returns `false` and `reject #detail` returns the tag. A handler that collected
issues with `refuse` returns instead a List of its issues followed by the decision's detail (a Tag, or
Nothing for `accept` and a plain `reject`), which rejects with `#refused`. Each issue is a List of the
entry operand, the place as Text in the `[]` template spelling of `TransactionPath` (`steps[].name`; Nothing
for the whole entry), the detail Tag or Nothing, and one Integer index per `[]` of the template, in order.
The compiler collects the issues with the list builder opcodes and creates the builder at the first
`refuse`, in a register that holds Nothing from the handler's start and that no other value uses; a handler without `refuse` compiles as before. The host treats any other List as `#undecided`.
No routine reachable
from its entry through local calls may contain a store write (`0xE4..0xEA`, `0xED`, `0xF3`), a send
or cancel (`0x0C..0x13`, `0xDA..0xDD`, `0xE1..0xE3`, `0xEE`, `0xEF`), a subscription (`0xF0`, `0xF1`) or a random draw
(`0x36`, `0x68`, `0x6A..0x6E`, `0xA8..0xAB`, `0xC6`); such a Program fails validation with
`InvalidProgram`.

**Since: Unreleased:** no routine reachable through local calls from the entry of a `Function`, `Predicate` or `Record` may
contain one of these store writes, sends, cancels or subscriptions, because [they have no
effects](Language.md#functions-and-predicates); random draws stay allowed. Such a Program fails validation with
`InvalidProgram` too, so a Program compiled by an earlier version from a source with such an effect no longer loads.

**Since: Unreleased:** an [exported function](Language.md#exported-functions) is an `ExportedFunction` entry (`0x15`), with the fields of a
`Function` entry and, as the application enters there, with resource requirements like a handler's. It is entered with
its arguments in registers `0..n-1` and returns its result with `ReturnValue` or `ReturnVoid`. It may reach every effect a handler may, so the rule above
does not hold for it. No `Call` may name its entry address; such a Program fails validation with `InvalidProgram`. It
shares its names and signatures with the `Function` and `Predicate` entries: a repeated signature and a predicate of its name
fail validation like those of two functions.

Type definitions may reference code addresses for computed fields and clamps:

```text
TypeDefinitionEntry
  TypeName
  Fields[]

TypeFieldEntry
  Name
  TypeName
  MinimumAddress?
  MaximumAddress?
  ComputedAddress?
  ReturnRegister
```

These addresses point at expression code that writes one value into the declared
return register. During record construction, computed-field and clamp helpers run in
helper frames whose visible registers contain the already materialized field values.
Temporary registers for these helpers must start after the source field registers so a
helper cannot overwrite its own inputs.

## Opcode Families

The opcode set should be high-level enough for GameEventScript, but flat enough
for `pc`-based execution.

### Registers and Coercion

- `LoadNothing dst`
- `LoadTrue dst`
- `LoadFalse dst`
- `LoadInteger dst i64 unit`
- `LoadFloat dst f64 unit`
- `LoadPercentage dst f64`
- `LoadText dst stringIndex`
- `LoadTag dst stringIndex`
- `LoadHandler dst messageNameIndex namedArgumentLayoutIndex`
- `LoadType dst referenceStringIndex`
- `Move dst src`
- `StageRegister src`
- `StageNothing`/`StageTrue`/`StageFalse`
- `StageInteger i64 unit`
- `StageFloat f64 unit`
- `StagePercentage f64`
- `StageText stringIndex`
- `StageTag stringIndex`
- `Cast dst src typeKind`
- `CastCustom dst src typeNameIndex`
- `CastUnit dst src unit`
- `CastNumeric dst src`
- `CheckType dst src typeKind`
- `CheckCustomType dst src typeNameIndex`
- `CheckUnit dst src unit`
- `CheckNumeric dst src`
- `CheckInteger dst src`
- `CheckFractional dst src`
- `TypeOf dst src`
- `CheckSignature dst src messageShapeIndex`

*Since: Unreleased:* `Cast` to Boolean, Text, List, Map or Dice gives a value for Nothing, such as `false`. A compiler sets
KeepFailure on such a cast when it applies a [declared type](Language.md#declared-types-and-failures): of a parameter, a Record field or an element
of a `:List(T)`. The instruction then writes a [failure](#failures) in `X` unchanged and casts everything else as without the flag, a plain Nothing
included. A cast written with `as`, that of a transaction verb and that of a List with fill elements have no flag. Every other
type kind and cast instruction keeps a failure anyway, so the flag with another kind is `InvalidOperand`.

`Cast` and `CheckType` use `TypeOperand` as `GesBytecodeTypeKind`. Bytes are
kind `0x0B`; `Cast :Bytes` converts as [Bytes](Language.md#bytes) defines.
Handles are kind `0x12` (*Since: 0.7.0*); it is no `Cast` or `CheckType` operand, because
handle types are checked by name with `CheckCustomType`.
Type values are kind `0x13` (*Since: 0.7.0*); `Cast :Type` keeps a type value and
writes `nothing` for every other value, and `CheckType :Type` tests the kind.
Handler sets are kind `0x14` (*Since: 0.7.0*), with `Cast` and `CheckType` alike.
`ConstructData` with the type name `handlerSet` builds a [handler set](Language.md#handler-sets)
from any number of unlabeled arguments (`_` labels), so this form alone is not bound by
the eight-parameter maximum of the other forms; `Contains`, `Count` and `IteratorCreate`
accept a handler set.
*Since: 0.7.0:* the [date and time](Semantics/Time.md) types are kinds `0x40` `Instant`,
`0x41` `DateTime`, `0x42` `Date`, `0x43` `Time`, `0x44` `YearWeek`, `0x45` `YearMonth` and
`0x46` `Duration`, valid as `Cast` and `CheckType` operands, as `TypeOf` results and as field
types of external type declarations; `0x47` and above are undefined. `ConstructData` accepts the
type names `instant`, `dateTime`, `date`, `time`, `yearWeek`, `yearMonth` and `duration` with the
[constructor shapes](Semantics/Time.md#constructors), whose eight parameters (`:DateTime` seven
positional parts plus `offset`, `:Duration` eight labels) set the maximum of every form except
`handlerSet`. `CastUnit` to `s` and the delay register of the delayed and named send instructions
accept an exact Duration. No opcode, operand field, section or format version changes, and
`MemberAccess`, `PropertyAccess`, the arithmetic, `Min`, `Max`, `Clamp` and the comparison opcodes
gain the cases of [Time](Semantics/Time.md#arithmetic).
`TypeOf` writes the [runtime type](Language.md#type-values) of `X`: a type value, the
signature of a Message as a Handler, or `nothing` for `nothing`. `CheckSignature`
writes whether `X` is a Message or a Handler whose name and ordered labels equal the
message shape, with `_` for an unlabeled position.
Built-in types are direct kind operands. Custom/external record types use
`CastCustom`/`CheckCustomType` with `TypeOperand` as the type-name `StringPool` index.
Units are not declared type kinds: unit casts and checks use
`CastUnit`/`CheckUnit` with the target unit in the unit field of their Modifiers.
`:Number` lowers to `CastNumeric`; numeric casts keep integral values as
integers and use floats only when the value does not fit the integer
representation. `CastNumeric` parses numeric text; invalid text writes
`nothing`. `Cast :Percentage` also accepts numeric text and interprets numeric
input as a ratio according to
[Percentage conversion](Semantics/Numbers.md#conversion-to-percentage).
Text grammar, suffix interpretation, and exact rounding are owned by
[Number semantics](Semantics/Numbers.md#text-and-number-conversion).
`CastNumeric` also accepts series by casting the first
term. `is numeric`, `is integer`, and `is fractional` are source-level check
constructs that lower to `CheckNumeric`, `CheckInteger`, and `CheckFractional`;
they do not parse text and do not treat series as numeric. `CheckNumeric` is
true exactly for values with a runtime numeric view: integer and float numbers,
percentages, booleans (`false` = `0`, `true` = `1`), and dice through the sum
of their rolls. Text and tags are not numeric here. `CheckInteger` is true when that numeric
view is finite and exactly integral; booleans and dice are therefore integer.
`CheckFractional` is true when the numeric view is finite and non-integral.
`Nothing`, text, list, map, range, vector, point, message, handler, series,
custom values, and non-numeric tags have no numeric view for these checks.
`CheckType :Number` still checks the actual runtime kind. `numeric`, `integer`,
and `fractional` are not declared type kinds or `:` tags. VM-level `AsNumeric`
is valid exactly for values where `CheckNumeric` would be true; `CastNumeric` is
broader only in that it may explicitly parse text or first-term-cast series
before producing a numeric value or `nothing`.

`Cast :Tag` is a validating cast. The target tag name must match source tag
syntax: first character lowercase letter, remaining characters ASCII letters or digits.
The empty string, numbers, quantities, percentages, formatted containers,
formatted vector/point values, whitespace, punctuation, brackets, colons inside
the value, and underscores are invalid and write `nothing`. Existing valid tags
remain unchanged. Boolean sources write `#true` or `#false`; text sources write a
tag only when the raw text is a valid tag name. Text values `true`, `True`,
`false`, and `False` are accepted and normalized to `#true` and `#false`.

`Cast :Text` is the formatting cast and does not validate the formatted text as
a tag. Its numeric spellings and roundtrip guarantees follow
[Number semantics](Semantics/Numbers.md#numeric-text-output-and-roundtrip).
`Cast :Vector` and `Cast :Point` are structural conversions: vector to
point and point to vector copy the three components and optional unit directly.
These conversions are casts, not affine vector/point arithmetic.

`let` lowers to expression code that writes into a temporary or final register,
followed by an optional direct cast and `Move` into the declared local register.
Handler and callable parameter type hints lower to optional direct casts over
the preloaded argument registers.

### Scopes

- `RegisterLocals Count`

Scopes are explicit signed local register deltas. `RegisterLocals Count` extends the
same frame by `Count` registers when `Count > 0`, and clears/releases `-Count`
registers when `Count < 0`. Register addresses stay absolute in the current frame, so
reserving two locals from active registers `r0..r3` exposes `r0..r5`. Existing
parent registers remain visible and are not rolled back by scope exit. The compiler
must emit matching deltas for normal exits; `ReturnValue` and `ReturnVoid`
discard the whole active frame, so no negative `RegisterLocals` is needed
immediately before a return.

### Arithmetic and Logic

Binary operations read source registers and write `DestinationRegister`:

```text
Add dst=r3 left=r1 right=r2
Equal dst=r4 left=r3 right=r0
```

Required operations:

- `Add`, `Subtract`, `Multiply`, `Divide`
- `Power`, `IntegerDivide`, `Modulo`, `Remainder`
- `Equal`, `NotEqual`
- `Less`, `Greater`, `LessOrEqual`, `GreaterOrEqual`
- `And`, `Or`, `Xor`, `Implies`
- `Default`
- `Contains`, `ContainsValue`
- `StartsWith`, `EndsWith`
- `Union`, `Intersect`, `Zip`
- `Min`, `Max`
- direct unary opcodes such as `Negate`, `Not`, `Count`,
  `Abs`, `LogN`, `Exp`, `Sin`, `Cos`, `Tan`, `Asin`, `Acos`, and `Atan`
- `Clamp`

Text and tag values are text-compatible for `Count`, `Contains`, `StartsWith`,
and `EndsWith`: comparisons use exact scalar sequences over raw text without
the `#` tag prefix, and `Count` counts Unicode scalar values. Other operand
shapes follow their collection or invalid-operation semantics.

`Contains left, right` writes membership of `left` in `right`. For text/tag
right operands, `left` must also be text/tag and the operation performs an
ordinal raw-text substring check. For `List`, it checks item equality. For
`Dice`, `left` must be a unitless integer roll. For `Range`, `left` must be
numeric and equal to one range term. For `Map`/record/custom values, `left`
must be text/tag and is checked as a key. For `Vector` and `Point`,
`left` must be numeric and is compared with the three components. `right`
`Nothing` writes `Nothing`; unsupported shapes write boolean `false`.

`ContainsAny left, right` and `ContainsAll left, right` use the same container
membership rules as `Contains`, but interpret `left` as a list-like sequence of
needles. Lists, dice, text/tags, and ranges expand to their items; unsupported
needle shapes behave as an empty needle sequence. `ContainsAny` over an empty
needle sequence writes `false`; `ContainsAll` over an empty needle sequence
writes `true`. If `right` is an iterator, it is consumed until `ContainsAny` finds
a match, until `ContainsAll` has matched every needle, or until the iterator is
exhausted. `right` `Nothing` writes `Nothing`.

`ContainsValue left, right` writes value membership of map-like `right`.
It is defined for `Map`, record/custom/external map-like values, `Vector`, and
`Point`. Map-like values compare all stored values. Vectors and points compare
their `x`, `y`, and `z` components. `right` `Nothing` writes
`Nothing`; lists, dice, ranges, text, tags, and scalar values write boolean
`false`.

`HasAny source` and `HasAll source` evaluate boolean truthiness over sequence
items. They are defined for list, dice, range, map/custom values, text/tag
characters, vector/point components, and iterators. `HasAny` writes `true` on the
first truthy item and `false` for an empty sequence. `HasAll` writes `false` on
the first non-truthy item and `true` for an empty sequence. Source `Nothing`
writes `Nothing`; unsupported scalar sources write boolean `false`. Iterator
sources are consumed until the terminal result is known or until exhaustion.

`StartsWith left, right` and `EndsWith left, right` write boundary checks.
Text/tag operands compare raw text with ordinal rules. Sequence operands are
limited to `List`, `Dice`, and `Range`; both operands must be one of those
sequence shapes. The right sequence is matched as a prefix or suffix of the
left sequence. An empty right sequence matches, and a right sequence longer
than the left sequence writes boolean `false`. A `Nothing` left operand writes
`Nothing`; unsupported shapes write boolean `false`.

`Add` is primarily numeric, but has a collection fallback for single-value
insertion. `List + any` appends exactly one value and `any + List` prepends
exactly one value, so `List + List` nests the right list as one item. Dice values
preserve dice semantics only for unitless positive integers:
`Dice + Integer` and `Integer + Dice` insert one roll and write sorted dice.
Other dice/scalar additions write `nothing`. When either operand is text, `Add`
performs text concatenation before numeric or collection handling. The non-text
operand is formatted with the same representation used by `as :Text`.

`Subtract` is primarily numeric, but also removes from selected collection
shapes. `List - scalar` removes one matching item, and `List - List` removes
matching items with multiset semantics. `List - Dice` writes a list. `Dice -
Integer` removes one roll and writes dice, `Dice - Dice` performs multiset
subtraction and writes dice, and `Dice - List` writes a list. `scalar - List`
and `List - Map` write `nothing`. `Map - Map` removes entries whose keys are
present in the right map. `Map - Tag`, `Map - Text`, and `Map - List` of only
tags/text remove matching keys. A map key-removal list containing any
non-tag/non-text item writes `nothing`.

`Union` is the bytecode form of source `|`. `List | List` combines both lists.
`List | Dice` and `Dice | List` write a list. `Dice | Dice` writes sorted dice.
`Map | Map` merges keys and values with right-hand keys replacing left-hand
keys. `Map | List` treats the right operand as a key list and adds missing keys
as boolean `true` flags while preserving existing values. Key lists must contain
only tag/text values; invalid key lists and other operand shapes write
`nothing`.

`Intersect` is the bytecode form of source `&`. `List & List`, `List & Dice`,
and `Dice & List` use multiset semantics and write a list. `Dice & Dice` writes
sorted dice. `Map & Map` keeps keys present in both maps and preserves values
from the left map. `Map & List` keeps only listed keys. Key lists must contain
only tag/text values; invalid key lists write `nothing`. `Dice & Integer` and
`Integer & Dice` are not defined and write `nothing`.

`Zip` is defined only for list operands. It writes a list whose length is the
shorter operand length. Each item is a map with `left` and `right` entries
containing the paired values. Other operand combinations write `nothing`.

`Equal` and `NotEqual` preserve the same absent-value rule as
other Group 2 operations: if either direct operand is `Nothing`, or an internal
numeric `NaN` observed as `Nothing`, the result register receives `Nothing`.
For present operands, `Equal` first tries numeric comparison. Integers, floats,
percentages, booleans, and dice sums compare by numeric value when both
operands have a numeric view. Quantity units must both be absent
or exactly equal; integer fast paths must obey the same unit equality rule, so
`10 = 10m` is `false` and `10 <> 10m` is `true`. Numeric infinities compare
equal only when they have the same sign; numeric `NaN` values are never equal.
When either numeric side is represented as a double precision value, finite
values compare equal when their IEEE 754 values are within two ULPs. There is no
separate approximate-equality opcode or source operator.
`NotEqual` is the boolean negation of `Equal` after this `Nothing` propagation.

When numeric comparison does not apply, exact equality requires the same value
kind and uses kind-specific value equality:

| Kind | Exact equality rule |
| --- | --- |
| `Nothing` | Not reached by the opcode because `Nothing` propagates. |
| `Tag` | Exact Unicode-scalar tag text. Numeric tag constants use numeric comparison when the other operand is also numeric-capable. |
| `Text` | Exact Unicode-scalar text. Text is not implicitly numeric. |
| `Percentage` | Numeric ratio, including comparison with other numeric-capable operands. |
| `Number` | Numeric value and matching quantity unit, including integer/float cross-representation. |
| `Boolean` | Numeric value `0` or `1` in top-level equality. |
| `Dice` | Numeric sum in top-level equality. Dice roll sequence equality applies only inside structural value equality, such as dice values nested in lists or maps. |
| `Vector` | Same kind, same unit, and exact `x`, `y`, `z` components. |
| `Point` | Same kind, same unit, and exact `x`, `y`, `z` components. |
| `Range` | Exact `from`, `to`, and `step`. |
| `Series` | Same series signature id and offset. |
| `Message` | Same signature id, recursively equal arguments, and same tag sequence. |
| `Handler` | Same handler signature id. |
| `List` | Same length and ordered recursively equal items. |
| `Map`/record/custom map-like | Same runtime kind, same key set, and structurally equal values. Records additionally require the same declared type. |

Numeric operations must preserve the language distinction between absent input
and invalid mathematics. For arithmetic, numeric unary operations, `Clamp`, and
numeric random-range evaluation, any source operand that is `nothing` produces
`nothing`. If all source operands are present but the operation cannot be
computed as valid mathematics, the internal result may be numeric `NaN`; at the
DSL boundary it is observed as the failure `#invalidMath`
([Reasons of GES](Language.md#reasons-of-ges), *Since: Unreleased*).

Invalid numeric results include non-numeric operands in numeric operations,
incompatible quantity units, invalid vector/point arithmetic, and `mod`/`rem`
by zero. Scalar `Divide` follows IEEE floating-point behavior, so zero
denominators may produce `Infinity`, `-Infinity`, or `NaN` instead of
`nothing`.

Vector/point bytecode arithmetic follows the source affine model. Vectors may
add/subtract compatible vectors, multiply with a scalar on either side, and
divide by a scalar. Points may add/subtract compatible vectors, and
`point - point` yields a vector. Point scaling and scalar-over-point division
are invalid mathematics: `point * scalar`, `scalar * point`, `point / scalar`,
`scalar / point`, and any point operand in `IntegerDivide`, `Modulo`, or
`Remainder` write numeric `NaN` unless a direct source operand is `nothing`.
`Negate` negates vector components, but point negation is invalid
mathematics and writes numeric `NaN`.

`Power` with quantity units is valid only for a unitless numeric exponent of
`0` or `1`; boolean exponents use the standard numeric coercion (`false` = `0`,
`true` = `1`). Exponent `1` preserves the left quantity unit, exponent `0`
produces a unitless result, and all other quantity powers write numeric `NaN`
unless a direct source operand is `nothing`.

Numeric opcodes preserve value families where the source language does:
the portable overflow, conversion, binary64, rounding, division/modulo, and ULP
rules are normative in [Number semantics](Semantics/Numbers.md).
`Abs` keeps percentages as `Percentage`, keeps quantity units on numeric
quantities, and finite exactly integral numeric results are represented as
integer values when they fit signed 64-bit.
Percentage multiplication with a non-percentage scalar or quantity treats the
percentage as its stored ratio and writes a numeric result in the other
operand's value family, for example `10% * 10` and `10 * 10%` both write
numeric `1`, while `10% * 10m` and `10m * 10%` both write `1m`.

Math intrinsics are normal opcodes, not standard extension calls. Unary
intrinsics accept both source forms `op x` and `op(x)`. `ln` lowers to `LogN`,
`exp` lowers to `Exp`, and `abs` lowers to `Abs`. `sin`, `cos`, and `tan`
accept unitless radians or `degree` quantities and always write a unitless
numeric result. `asin` and `acos` accept only unitless numeric input in
`[-1, 1]`; outside that domain they write the failure `#invalidMath`. `atan` accepts unitless
numeric input. `atan2(y, x)` accepts two unitless or same-unit numeric operands,
writes unitless radians, and defines `atan2(0, 0)` as `0`.

Integer-style math intrinsics lower to direct opcodes. `floor`, `ceil`,
`truncate`, `round half even`, `round half up`, and `round half down` accept
unitless numeric input and write integer results. `rad(x)` converts degrees to
unitless radians, `deg(x)` converts unitless radians to a `degree` quantity, and
`wrap degree x` normalizes a degree or unitless numeric value into `[0, 360)`
degrees.

Navigation/vector intrinsics with scalar coordinate arguments require
parentheses and use arity to select 2D or 3D opcodes. Existing `Vector` and
`Point` values are always treated as 3D because their runtime representation
always carries `x`, `y`, and `z`. `hypot(x, y)` and `hypot(x, y, z)` accept
unitless or same-unit numeric operands and preserve matching units in the
result. `distance(a, b)` accepts scalar numeric values or compatible 3D
vector/point values; `distance(x1, y1, x2, y2)` and
`distance(x1, y1, z1, x2, y2, z2)` use 2D and 3D coordinate forms. Distance
results preserve matching units.

`distance squared(...)` and `length squared(...)` follow the same arity rules as
their non-squared counterparts but always write unitless numeric results because
the VM has no square-unit representation. `normalize(...)` writes a unitless
vector and writes the failure `#invalidMath` for zero-length inputs. `dot(...)` and `cross(...)`
accept compatible units and strip units from the result; object/3D `cross`
writes a unitless vector, while 2D `cross(x1, y1, x2, y2)` writes the scalar z
component. `angle between(...)` writes unitless radians and writes the failure `#invalidMath`
when either vector length is zero.

Logical operations use three-valued truth tables with `nothing` as unknown.
Runtime truth tests and false tests both fail for `nothing`.

Short-circuiting source constructs must compile to jumps when preserving lazy
behavior matters:

```text
; dst = a and b
@0100 JumpIfFalse cond=rA target=@0105
@0101 ... evaluate b into rB ...
@0102 And dst=rDst left=rA right=rB
@0103 Jump @0106
@0105 LoadFalse dst=rDst
@0106 ...
```

The exact lowering may differ, but the right-hand expression of `and`, `or`, and
`->` must be skipped when the language's short-circuit rule decides the result.
Implication is right-associative at source level and uses the truth table for
`not a or b`: false antecedent yields `true`; unknown participates as
`nothing` unless the consequent resolves the result to `true`.

The VM executes `and` and `or` laziness from the linear branch sequence; there
are no dedicated `and`/`or` short-circuit opcodes in portable bytecode.
`Implies` can be emitted as the binary implication combine inside that branch
sequence.

### Control Flow

- `Jump target`
- `JumpIfTrue cond target`
- `JumpIfFalse cond target`
- `JumpIfNotTrue cond target`
- `JumpIfNothing cond target`
- `CreateRangeIterator dst from to`
- `CreateRangeIteratorWithStep dst from to step`
- `CreateRangeIteratorShort dst fromI16 toI16 stepI16`
- `IteratorCreate dst collection`
- `IteratorCreateOrJump dst collection notIterableTarget`
- `IteratorNext dst iterator noMoreTarget`
- `IteratorClose iterator`
- `Call dst entryAddress`
- `ReturnValue src`
- `ReturnVoid`

`if` and guarded choices compile to condition code plus jumps. `else` runs when
the condition is not true, so normal `if` lowering should use `JumpIfNotTrue`,
not an implicit `as :Boolean` conversion.

Example:

```text
@0100 Move dst=r10 src=r0
@0101 LoadInteger dst=r11 value=0
@0102 Greater dst=r12 left=r10 right=r11
@0103 JumpIfNotTrue cond=r12 target=@0108
@0104 LoadInteger dst=r1 value=1
@0105 Jump @0110
@0108 LoadInteger dst=r1 value=2
@0110 ...
```

Guarded expressions lower to explicit condition jumps and value writes to a
shared destination register. Conditions are evaluated in order via `JumpIfNotTrue`;
only the first true branch value is evaluated, and otherwise code runs when no
condition is true. The public bytecode has no `GuardedChoice` layout.

`for` statements lower to normal linear iterator control flow. The source is
evaluated once, an iterator is stored in a temporary register, `IteratorNext` writes
each item into an item register and jumps to the close block when exhausted, and the
body runs inside an iteration scope. Literal I16 ranges should use
`CreateRangeIteratorShort`; dynamic ranges and collection sources use the register-based
iterator opcodes. Generated collections use the same iterator opcodes plus
VM-internal collection builder opcodes. Every successful `IteratorNext` consumes
one loop iteration, including an item whose value is `nothing`; the exhaustion
jump does not. The limit is checked before executing the following loop body,
as defined in [Host runtime](HostRuntime.md#iterator-and-generated-collection-limits).

### Calls and Returns

Predicates and functions are normal callable entries. A call instruction
transfers control to the callable entry and returns to the next instruction.
Predicate calls use the same frame mechanism with
`NormalizeResultAsPredicate`, normalize the result to `boolean | nothing`, and
read their arguments from the stage sequence immediately before the call. The
call instruction does not store an argument count; the VM uses the contiguous
`Stage*` sequence immediately before the call and validates it against callable
metadata. A stage sequence may contain only `Stage*` instructions and must be
followed by a stage consumer (`Call`, `CreateVector`, `CreatePoint`,
`CreateList`, `CreateMap`, `CreateRecord`, or `CreateExternalType`). The
callee frame receives arguments in registers `0..n-1`.
The `x is predicate` syntax is unary sugar that lowers to one staged argument
plus `Call` with `NormalizeResultAsPredicate`.

```text
@0500 StageRegister src=r0
@0501 Call dst=r3 callable=wounded stagedArgs=1
@0502 JumpIfNotTrue cond=r3 target=@0510
@0520 StageRegister src=r2
@0521 Call dst=r4 predicate=@0900 flags=NormalizeResultAsPredicate stagedArgs=1
```

Type constructors, variadic operators, collection builders, maps,
message literals, handler binding, local calls, and predicate calls
reference bind ids, entry addresses, `StringPool`, or `UShortListPool` directly
from the instruction word. Record constructor code addresses are stored on
`Record` bind entries so host linking can resolve them centrally.

Call frame state:

```text
ReturnAddress
CallableIndex
CallerFrameBase
ReturnDestinationRegister
ScopeMark
RandomMark
```

Predicate bodies must compile as `:Boolean` or DSL `nothing`; an explicit
`as :Boolean` marks intentional boolean coercion. Predicate calls preserve
`nothing` so missing information remains "no statement" instead of becoming
`false`. Functions preserve the expression result.

### Loops

Loops should be compiled to explicit loop control instructions and jumps.

Range loop shape:

```text
@0200 RegisterLocals locals+=loopLocalCount
@0201 CreateRangeIteratorShort dst=rIterator from=1 to=20 step=1
@0202 IteratorNext dst=rItem iterator=rIterator noMore=@0210
@0203 RegisterLocals locals+=iterationLocalCount
@0204 Move dst=rIdentifier src=rItem
@0205 ...
@0208 RegisterLocals locals-=iterationLocalCount
@0209 Jump @0202
@0210 IteratorClose iterator=rIterator
@0211 RegisterLocals locals-=loopLocalCount
```

Collection loop shape:

```text
@0300 RegisterLocals locals+=loopLocalCount
@0301 IteratorCreate dst=rIterator source=rValues
@0302 IteratorNext dst=rItem iterator=rIterator noMore=@0310
@0303 RegisterLocals locals+=iterationLocalCount
@0304 ...
@0308 RegisterLocals locals-=iterationLocalCount
@0309 Jump @0302
@0310 IteratorClose iterator=rIterator
@0311 RegisterLocals locals-=loopLocalCount
```

Loop runtime state is stored in the VM-internal iterator value held by the
compiler-assigned iterator register.

### Values and Containers

- `LoadMessage dst messageShapeIndex argumentRegisterListIndex`
- `BindHandler dst handlerRegister argumentRegisterListIndex`
- `MemberAccess dst nameIndex objectRegister`
- `IndexAccess dst immediateIndex objectRegister`
- `PropertyAccess dst selectorRegister objectRegister`
- `CreateDice dst count sides`
- `CreateVector dst immediateX`
- `CreatePoint dst immediateX`
- `CreateList dst` consumes the contiguous staged value sequence immediately
  before the opcode as list items.
- `CreateMap dst keyNameListIndex` consumes the contiguous staged value sequence
  immediately before the opcode as map values; keys remain in `keyNameListIndex`
  in V1. If the key count differs from the staged value count, it writes
  `nothing` to `dst` and execution continues. In either case the complete staged
  sequence is consumed; mismatched counts must never read beyond that sequence.
- `CreateRange dst fromRegister toRegister`

`IndexAccess` is reserved for non-negative literal selectors that fit the
unsigned 16-bit `Index` operand. Negative literal selectors and larger numeric
selectors lower through `PropertyAccess`, so they keep the normal runtime
selector semantics. A constant Text selector lowers to `MemberAccess`, except one that starts with `@` and a
character other than a lowercase ASCII letter, such as `"@Drone:2"`: `MemberAccess` of `@Root` reads a handle's root
and needs a `HandleType` import, so such a selector lowers through `PropertyAccess` too.
- `CreateRangeWithStep dst fromRegister toRegister stepRegister`
- `RandomTake dst fromRegister toRegister`
- `RandomTakeFloat dst fromRegister toRegister`
- `RandomPush seedRegister`
- `RandomPushConstant seedI64`
- `RandomPop`
- `CreateRecord dst recordBindId` consumes the contiguous staged value sequence
  immediately before the opcode as constructor values. The bind entry supplies
  the record type name, constructor parameter labels, and constructor entry
  address. Computed record fields are not constructor parameters; the
  constructor routine derives them. The constructor returns a custom record value
  directly.
- `CreateRecordValue dst mapRegister recordTypeNameIndex` creates the concrete
  custom record value from a constructor-produced field map. This opcode is
  intended for record-constructor routines; normal record construction uses
  `CreateRecord`.
- `CreateExternalType dst externalTypeConstructorReferenceIndex argumentNameListIndex`
  consumes the contiguous staged value sequence immediately before the opcode
  as constructor values.

Dice, vector, point, list, map, and range creation opcodes live in Group 1 with
other value-loading and construction instructions. `CreateRecord` and
`CreateExternalType` are kept at the end of the value-creation block because they construct
script records and host-bound external values. `CreateRecordValue` is the internal
record-constructor value materialization step.
These remain high-level because they map directly to public value semantics.
List indexes reference `UShortListPool`; name lists and message shapes contain
`StringPool` indexes, while register lists contain frame register indexes. Record
constructors reference `Record` bind ids; external type, list, map, vector, and
point constructors consume staged values instead of argument register lists.
Vector and point constructors are fixed built-ins. Their source arguments are
lowered into staged component values in canonical `x, y, z` order; `immediateX`
stores the start form listed in the opcode table, so leading missing components
do not need explicit zero stages.
Seeded random uses no side table or helper expression opcode. The lowerer emits
`RandomPush*`, the inline body instructions, and `RandomPop`.
Constant seeds are unitless signed `Int64`, so negative seeds such as `-145`
are valid source literals. A non-literal seed has already been established as
an inferred unitless integer or explicitly converted with `as :Number` by the
source program; the lowerer emits its value directly to `RandomPush`.

Both random push opcodes first save the complete active generator state.
`RandomPushConstant` then resets it to its immediate seed. `RandomPush` resets
it only when the register contains a unitless exact signed-64 integer; otherwise
it leaves the copied state active without raising a diagnostic. `RandomPop`
always restores the saved state. Thus even an invalid dynamic seed has a real,
balanced scope and cannot consume its parent stream.

A return does not restore random scopes. A [`return`](Language.md#return) inside `random with` therefore computes its result,
emits one `RandomPop` for each scope its routine has open there, and then returns (**Since: Unreleased**).

Required portable value families:

- primitives: DSL `nothing`, `:Tag`, `:Text`, `:Boolean`
- numeric: `:Number`, `:Percentage`
- numeric quantities: `:Quantity(degree)`/`:Quantity(°)`, `:Quantity(m)`, `:Quantity(s)`
- vectors: `:Vector`
- points: `:Point`
- containers: `:Series`, `:Range`, `:List`, `:Map`, `:Dice`
- runtime values: `:Message`, `:Handler`
- custom record and external types

Series values are repeatable mathematical series. `[:term n]` reads the
zero-based term and is valid only for series; all non-series sources evaluate to
`nothing`. `[:take first n]` materializes the first terms as a list, and
`[:drop first n]` returns a shifted series. Because series are not finite,
`[:take last n]` and `[:drop last n]` evaluate to `nothing`.

Finite sequence values support direct slicing without pipeline materialization:
lists, dice, ranges, and iterators support `:take first`, `:drop first`,
`:take last`, `:drop last`, `:take highest`, `:take lowest`,
`:drop highest`, and `:drop lowest`. List slices return lists, dice slices
return dice, range slices return ranges, and iterator slices consume the iterator
and return materialized lists.

Message values are map-backed runtime values. The bytecode model exposes the
read-only members `name`, `signature`, `arguments`, and `tags` through normal
member/index access. The `signature` member contains the stable signature
string, for example `Damage(amount,kind)`.

### Emit, Publish, and Tags

The language distinguishes local/current-space emission from outward/shared-space
publishing:

```eventscript
emit LocalEvent(value) with #internal
publish BusEvent(value) with #radio, dynamicTags

on BusEvent(value) matching #radio without #blocked {
}
```

`Emit` enqueues only in the current Host. `Publish` first performs the same local
enqueue and then invokes the configured outbound sink exactly once when one is
present. Without a sink, its outbound attempt is absent while the local enqueue
is unchanged. The embedding may connect the sink to a bus, broadcaster, parent
dispatcher, or transport adapter.

`with` attaches delivery tags to the message. Tags are not part of
`SignatureId`, not part of handler parameter binding, and are normalized to a
unique ordered tag list while preserving first-seen order. A tag expression may
evaluate to a single tag or to a list of tags.

Handlers may declare static tag filters:

- `matching #a, #b`: all required tags must be present.
- `matching #a | #b, #c | #d`: each alternative group needs at least one of
  its tags present, in addition to all required tags.
- `without #x, #y`: none of the excluded tags may be present.
- no filter: any tag list matches as long as the message signature matches, or
  the message name matches for `MessageNameHandler` entries.

Publishing and emitting are distinct opcodes. Static message literals are
registered as `OutboundMessage` bind entries. Direct
`EmitMessage*`/`PublishMessage*` opcodes store the outbound message bind id in
`MessageDestination`, the argument register-list in `ListIndex`, and tagged forms
store the tag register-list in `SecondaryListIndex`. Dynamic message values use the
message register in `XRegister`; tagged dynamic forms store their concrete tag register-list
index in `ListIndex`. Static outbound message signatures are not duplicated as
message-shape entries in `UShortListPool`; only the argument and tag register-lists
remain there. Zero-argument messages use a concrete empty argument-list entry in
`UShortListPool`.

Arguments and tags are evaluated by preceding code into registers:

```text
@0400 Move dst=r20 src=rDamage
@0401 Move dst=r21 src=rTarget
@0402 LoadTag dst=r22 tag=#radio
@0403 PublishMessageWithTags outbound=#0 args=#1 tags=#2
```

Publishing or emitting a first-class message value uses `PublishMessageValue`
or `EmitMessageValue`. Tagged dynamic values use
`PublishMessageValueWithTags messageRegister tagRegisterList` or
`EmitMessageValueWithTags messageRegister tagRegisterList`.

### Extensions, Intrinsics, Series, and External Types

- `CallExternal dst externalReferenceIndex argumentRegisterListIndex`
- `CreateSeries dst seriesKind`

Predicate extension calls use the same opcode with
`NormalizeResultAsPredicate` set in its Modifiers.

External references are collected at compile time and dynamically bound by the
host when loading the compiled artifact. Runtime extension binding is not
serialized into portable bytecode.

Core language intrinsics are non-overridable and do not appear in
`ExternalReferences`. Math, navigation, collection, and iterator terminals lower
to direct opcodes. Series creation is also a direct opcode. All extension call
arguments, including zero-argument calls, are represented by a concrete argument
register-list entry in `UShortListPool`.

External type constructors are emitted as `ExternalType` imports in the binding
segment and dynamically bound against the host's external type runtime registry.
The compiler validates source against the declarations of imported
[schemas](Schemas.md#external-types); neither these nor executable bindings are stored in the program.
Arguments are staged and named in source order. Constructors of one type with the same
labels in another order share one import, which has the order written first.
Record constructors and external constructors share the same source syntax but
remain distinguishable through their binding kind.

### Collection DSL

Collection operations stay high-level enough to avoid exploding code size and
losing optimized paths. Pipeline selectors use ordinary instructions rather
than public metadata pools. Prefix selectors and selector expressions are lowered into
ordinary bytecode loops so every expression participates in normal slice
execution and opcode budgeting.

Core iterating shape:

```text
IteratorCreate source -> iterator
Count dst source
OneWeighted dst items weights
TakeWeighted dst items count weights
Distinct dst source
SortAscending dst source
SortDescending dst source
Reverse dst source
Shuffle dst source
OneRandom dst source
TakeRandom dst source count
First/Last/Single dst source
HasAny/HasAll dst source
ListBuilderCreate builder
ListBuilderAdd builder item
ListBuilderFinish dst builder
MapBuilderCreate builder
MapBuilderAdd builder key value
MapBuilderFinish dst builder
DistinctBuilderCreate builder
DistinctBuilderAdd builder key value
DistinctBuilderFinish dst builder
GroupBuilderCreate builder
GroupBuilderAdd builder key value
GroupBuilderFinish dst builder
OrderBuilderCreate builder
OrderBuilderAdd builder key value
OrderBuilderFinishAscending dst builder
OrderBuilderFinishDescending dst builder
```

`SortAscending` and `SortDescending` accept lists, dice, ranges, and iterators.
Lists and iterators materialize sorted lists. Dice materialize lists even when
descending order matches dice's natural order. Ranges stay ranges by preserving
or reversing their bounds and step. Direct maps, scalars, and `nothing` produce
`nothing`.

`order by` selectors accept iterable sources and lower to ordinary
`IteratorCreateOrJump` loops with `OrderBuilder*` opcodes. They materialize the
original items ordered by the projected key. Direct non-iterable sources
produce `nothing`.

`Reverse` accepts lists, dice, ranges, and iterators. Lists materialize reversed
lists, dice materialize lists so dice ordering is not normalized, ranges stay
ranges by swapping bounds and negating the step, and iterators materialize lists.
Maps, scalars, and `nothing` sources produce `nothing`.

`Shuffle` accepts lists, dice, ranges, and iterators. It always materializes a
list. Direct maps, scalars, and `nothing` sources produce `nothing`.

`Distinct` accepts lists, dice, and iterators. `distinct by` selectors lower to
ordinary `IteratorCreateOrJump` loops with `DistinctBuilder*` opcodes, so every
iterable source follows normal iterator semantics; non-iterable sources
produce `nothing`.

`group by` selectors lower to ordinary `IteratorCreateOrJump` loops with
`GroupBuilder*` opcodes. The result is a map from projected key text to lists
of matching source items. Every iterable source follows normal iterator
semantics; non-iterable sources produce `nothing`.

`KeysOfMap`, `ValuesOfMap`, and `EntriesOfMap` are strict map/custom-type
projection opcodes. They are not general enumerable materializers. Map-backed
custom type values follow the same rules as maps. Successful projections use
stable ordinal key order. If the operand is `nothing`, the result is
`nothing`; any other non-map operand also yields `nothing`.

`First`, `Last`, and `Single` are direct collection/iterator element terminals.
They accept lists, dice, ranges, maps, custom map-backed values, text, tags, and
VM iterators. Maps and custom values use stable ordinal value order. Empty,
invalid, or unsupported sources yield `nothing`; `Single` also yields `nothing`
when the source has more than one element. The DSL `:draw 1` selector lowers to
`First`; `:draw n` with `n > 1` lowers to `TakeFirst`. Deterministic
`:choose 1` also lowers to `First`, and deterministic `:choose n` with
`n > 1` lowers to `TakeFirst`. Random choice uses `OneRandom` for
`:choose 1 at random` and `TakeRandom` for `:choose n at random`.
`TakeRandom` chooses without replacement. Lists stay lists, dice stay dice,
and ranges or iterators materialize as lists. Predicated choices lower to explicit
filter loops before applying the deterministic or random terminal. Weighted
choice uses iterator loops so the predicate and weight expression execute as
normal bytecode for every candidate. The generated loop materializes two lists: candidate items and
their positive finite weights. `:choose 1 weighted by ...` then lowers to
`OneWeighted` and returns one item or `nothing`; `:choose n weighted by ...`
lowers to `TakeWeighted` and returns a list with up to `n` items. Only positive
finite weights participate.

`Count` is a fixed finite aggregation terminal over finite collection-like
sources or already-created iterators. It returns `0` for an empty finite source
and `nothing` for series sources because they would otherwise require unbounded
consumption. DSL `:sum` and `:average` selectors are lowered to explicit
bytecode loops so they can account for normal step budgets and avoid hidden
iterator consumption inside a single opcode.

DSL `:min` and `:max` selectors are lowered to explicit bytecode loops. The
generated loop keeps the first source item as the initial winner, evaluates the
projection inline for each item, compares projected values with normal
less/greater semantics, and returns the winning source item. Ties keep the
earlier source item. Empty finite iterators and series sources return `nothing`.

Fixed terminal opcodes cover materializers and operations that need full
collection semantics: map, distinct, group/order/sort/reverse, weighted
choose/shuffle, dice/card patterns, object matches, and series term/take/drop
operations. Pattern operations use `HasPattern` or `TakePattern` with `AU`
holding a `GesBytecodePatternKind` value. `CountAny` and
`CountFace` use `ImmediateY` as the required count; `CountFace` additionally
uses `BU` as the already-evaluated face register. These opcodes reference only
source or iterator registers, immediate counts, pattern ids, face registers, and
binding registers; there are no pipeline selector, pattern, or object-pattern pools.

Iterator/materialization contract:

- `:Range` and `:Series` sources must not be blindly materialized
  before iterable terminal selectors.
- Iterable/short-circuit terminal selectors include `:any`, `:all`, and
  `:first`. `:any` and `:all` lower to the normal `HasAny` and `HasAll`
  opcodes over projected predicate values; when their source operand is a
  iterator, they consume the iterator only as far as needed. Direct `:contains x`,
  `:contains any xs`, and `:contains all xs` lower to the normal `Contains`,
  `ContainsAny`, and `ContainsAll` opcodes; when their container operand is a
  iterator, they consume the iterator only as far as needed.
- Prefix selectors are applied lazily on the iterating path.
- Selectors that require full collection semantics may materialize after runtime
  budgets such as `MaxRangeItems` are checked.
- Non-range list-like sources should keep an indexed hot path for selectors such
  as `:sum`, `:average`, `:count`, and edge selectors.

### Generated Collections

Generated collection expressions lower to normal linear iterator control flow:

```text
ListBuilderCreate builder
RegisterLocals locals+=collectionLocalCount
CreateRangeIterator* / IteratorCreate iterator
loop:
  IteratorNext item iterator noMore
  RegisterLocals locals+=iterationLocalCount
  Move identifier item
  optional predicate + JumpIfNotTrue skipProjection
  projection expression
  ListBuilderAdd builder projected
  RegisterLocals locals-=iterationLocalCount
  Jump loop
noMore:
IteratorClose iterator
RegisterLocals locals-=collectionLocalCount
ListBuilderFinish dst builder
```

Direct ranges after `in` remain invalid at source level. Range iteration should
use explicit range-source syntax.

At runtime, collection builders are VM-internal values and are not visible as DSL
values. `ListBuilderAdd`, `MapBuilderAdd`, `DistinctBuilderAdd`, `GroupBuilderAdd`,
and `OrderBuilderAdd` enforce `MaxGeneratedCollectionItems` before growing their
result collections, according to the counting and failure rules in
[Host runtime](HostRuntime.md#iterator-and-generated-collection-limits).
Map projections use VM-internal map builders in the same linear loop shape;
`MapBuilderAdd` skips empty or `nothing` keys and overwrites duplicate keys with
the later value.

## Format Invariants

- Incompatible instruction encoding/layout changes require a new `FormatVersion`;
  additive opcode extensions and support for older binaries follow
  [Binary format compatibility](BinaryFormat.md#release-and-format-compatibility).
- Bytecode dumps are debug tooling output and are not a stable wire format.
- Public bytecode must remain deterministic for the same script/options.
- Host dynamic linking remains separate from compilation.
- Runtime extension binding is not serialized into portable bytecode.
- Runtime execution must be resumable without relying on the native implementation call stack.
- The portable model must preserve source-level short-circuit and tri-state
  truth semantics.

## Canonical opcode field map

Opcode values are split into operation-family blocks. Larger families may span
multiple 16-value pages. The VM dispatches on the complete byte value; the high
nibble is a format convention, not a second runtime dispatch step.

### Group 1 - Control, Calls, Messages, Types, Values

| Hex | Opcode | Modifiers | DestinationRegister | X | Y | Payload | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 0x00 | `Nop` | - | - | - | - | - | No operation. |
| 0x01 | `RegisterLocals` | - | - | `Count` | - | - | Adds `Count > 0` active local registers or releases `-Count` registers when `Count < 0`. Entry prologs reserve only locals beyond preloaded arguments. |
| 0x02 | `Jump` | - | - | - | `TargetAddress` | - | Unconditional branch. |
| 0x03 | `JumpIfTrue` | - | - | `ConditionRegister` | `TargetAddress` | - | Branches when `X.IsTrue()`. |
| 0x04 | `JumpIfFalse` | - | - | `ConditionRegister` | `TargetAddress` | - | Branches when `X.IsFalse()`. |
| 0x05 | `JumpIfNotTrue` | - | - | `ConditionRegister` | `TargetAddress` | - | Branches when `!X.IsTrue()`, including `nothing`. |
| 0x06 | `JumpIfNothing` | - | - | `ConditionRegister` | `TargetAddress` | - | Branches when `X.Kind` is `Nothing`. |
| 0x07 | `Call` | NormalizeResultAsPredicate 0x20 | result register | - | `EntryAddress`=callable/predicate | - | Enters a VM-owned local call frame at a known code address. Arguments are the contiguous staged sequence immediately before the call. With `NormalizeResultAsPredicate`, the returned value is normalized to boolean or `nothing`. |
| 0x08 | `CreateSeries` | - | result register | - | `TypeOperand`=series kind | - | Creates a built-in mathematical series. Supported kinds are `Fibonacci` and `Factorial`. |
| 0x09 | `CallExternal` | NormalizeResultAsPredicate 0x20 | result register | `BindId` | `ListIndex`=argument register-list index | - | Calls a dynamically bound host extension. With `NormalizeResultAsPredicate`, the result is normalized to boolean or `nothing`. |
| 0x0A | `ReturnVoid` | - | - | - | - | - | Returns no value from the current frame; normal calls map this to DSL `nothing`. |
| 0x0B | `ReturnValue` | - | - | `XRegister`=return | - | - | Returns the value in `X` from the current frame. |
| 0x0C | `EmitMessage` | - | `MessageDestination`=outbound message bind id | - | `ListIndex`=argument register-list index | - | Emits a statically shaped message without tags. |
| 0x0D | `EmitMessageWithTags` | - | `MessageDestination`=outbound message bind id | `SecondaryListIndex`=tag register-list index | `ListIndex`=argument register-list index | - | Emits a statically shaped message with tags. |
| 0x0E | `EmitMessageValue` | - | - | `XRegister`=message | - | - | Emits a dynamic message value without tags. |
| 0x0F | `EmitMessageValueWithTags` | - | - | `XRegister`=message | `ListIndex`=tag register-list index | - | Emits a dynamic message value with tags. |
| 0x10 | `PublishMessage` | - | `MessageDestination`=outbound message bind id | - | `ListIndex`=argument register-list index | - | Publishes a statically shaped message without tags. |
| 0x11 | `PublishMessageWithTags` | - | `MessageDestination`=outbound message bind id | `SecondaryListIndex`=tag register-list index | `ListIndex`=argument register-list index | - | Publishes a statically shaped message with tags. |
| 0x12 | `PublishMessageValue` | - | - | `XRegister`=message | - | - | Publishes a dynamic message value without tags. |
| 0x13 | `PublishMessageValueWithTags` | - | - | `XRegister`=message | `ListIndex`=tag register-list index | - | Publishes a dynamic message value with tags. |
| 0x14 | `Cast` | KeepFailure 0x20 | result register | `XRegister`=source | `TypeOperand`=type kind | - | Converts `X` to the declared built-in type. Custom/record types use `CastCustom`. `Cast :Tag` validates tag syntax; invalid tag text writes `nothing`. `Cast :Vector`/`:Point` structurally convert between vectors and points by copying components and unit. |
| 0x15 | `CastCustom` | - | result register | `XRegister`=source | `TypeOperand`=custom type string | - | Converts `X` to a custom/record type identified by `Y`. |
| 0x16 | `CastUnit` | unit | result register | `XRegister`=source | - | - | Converts `X` to the numeric unit carried in `Modifiers`. Units are not represented as declared type kinds. |
| 0x17 | `CastNumeric` | - | result register | `XRegister`=source | - | - | Coerces `X` through the source-level `:Number` type, including explicit numeric text parsing; invalid text writes `nothing`. Integral values stay integer; otherwise the result is float. |
| 0x18 | `CheckType` | - | result register | `XRegister`=source | `TypeOperand`=type kind | - | Writes whether `X` has the declared built-in type. Custom/record types use `CheckCustomType`. |
| 0x19 | `CheckCustomType` | - | result register | `XRegister`=source | `TypeOperand`=custom type string | - | Writes whether `X` has the custom/record type identified by `Y`. |
| 0x1A | `CheckUnit` | unit | result register | `XRegister`=source | - | - | Writes whether `X` has the numeric unit carried in `Modifiers`. Units are not represented as declared type kinds. |
| 0x1B | `CheckNumeric` | - | result register | `XRegister`=source | - | - | Writes whether `X` has a runtime numeric view. Numbers, percentages, booleans (`false` = `0`, `true` = `1`), and dice sums are numeric. Text and tags are not parsed here. |
| 0x1C | `CheckInteger` | - | result register | `XRegister`=source | - | - | Writes whether `X` has a finite integral numeric view. Booleans and dice are integer. Text is not parsed here. |
| 0x1D | `CheckFractional` | - | result register | `XRegister`=source | - | - | Writes whether `X` has a finite non-integral numeric view. Text is not parsed here. |
| 0x1E | `Move` | Numeric 0x40 | result register | `XRegister`=source | - | - | Copies a register value/reference; the source register remains unchanged. |
| 0x1F | `MemberAccess` | - | result register | `StringIndex`=member name | `YRegister`=object | - | Reads a named member. |
| 0x20 | `IndexAccess` | - | result register | `Index`=1-based index | `YRegister`=object | - | Reads a statically known positional element. |
| 0x21 | `PropertyAccess` | - | result register | `XRegister`=property/index selector | `YRegister`=object | - | Reads a dynamic property: integer selectors use index semantics; text/tag selectors use member semantics, but `@Name` with an uppercase letter reads no root and gives `nothing`. |
| 0x22 | `BindHandler` | - | result register | `XRegister`=handler/signature register | `ListIndex`=argument register-list index | - | Binds ordered argument values to a handler signature. Argument names come from the signature. |
| 0x23 | `LoadNothing` | - | result register | - | - | - | Loads `nothing`. |
| 0x24 | `LoadTrue` | - | result register | - | - | - | Loads boolean `true`. |
| 0x25 | `LoadFalse` | - | result register | - | - | - | Loads boolean `false`. |
| 0x26 | `LoadInteger` | unit | result register | - | - | `I64`=signed integer | Loads an inline signed `Int64`. |
| 0x27 | `LoadFloat` | unit | result register | - | - | `F64`=float | Loads an inline IEEE-754 `Float64`. |
| 0x28 | `LoadPercentage` | - | result register | - | - | `F64`=ratio | Loads an inline percentage ratio as the dedicated percentage value kind. |
| 0x29 | `LoadText` | - | result register | `StringIndex` | - | - | Loads a text literal. |
| 0x2A | `LoadTag` | - | result register | `StringIndex` | - | - | Loads a tag literal. |
| 0x2B | `LoadHandler` | - | result register | - | `ListIndex`=message shape | - | Loads a handler literal. The shape list is `[messageNameStringIndex, argumentNameStringIndex...]`. |
| 0x2C | `LoadMessage` | - | result register | `SecondaryListIndex`=message shape | `ListIndex`=argument register-list index | - | Loads a statically shaped message value. Shape is `[messageNameStringIndex, argumentNameStringIndex...]`. |
| 0x2D | `StageRegister` | - | - | `XRegister`=source | - | - | Stages a register value for the next stage-consuming instruction. |
| 0x2E | `StageNothing` | - | - | - | - | - | Stages DSL `nothing` for the next stage-consuming instruction. |
| 0x2F | `StageTrue` | - | - | - | - | - | Stages `true` for the next stage-consuming instruction. |
| 0x30 | `StageFalse` | - | - | - | - | - | Stages `false` for the next stage-consuming instruction. |
| 0x31 | `StageInteger` | unit | - | - | - | `I64`=integer payload | Stages an inline integer value. |
| 0x32 | `StageFloat` | unit | - | - | - | `F64`=float payload | Stages an inline float value. |
| 0x33 | `StageText` | - | - | `StringIndex` | - | - | Stages a text literal from `StringPool`. |
| 0x34 | `StageTag` | - | - | `StringIndex` | - | - | Stages a tag literal from `StringPool`. |
| 0x35 | `StagePercentage` | - | - | - | - | `F64`=ratio | Stages an inline percentage ratio value. |
| 0x36 | `CreateDice` | - | result register | `Count`=dice count | `ImmediateY`=side count | - | Creates a dice value; `X` and `Y` are not registers. |
| 0x37 | `CreateVector` | - | result register | `ImmediateX`=start form | - | - | Creates a vector from the staged component sequence. `ImmediateX` is `0` for the positional form starting at x, whose first component may be a Vector or Point to lift, `1` for labeled y, `2` for labeled z, or `3` for labeled x, which never lifts; missing components become `0`. Other values are `InvalidOperand`. |
| 0x38 | `CreatePoint` | - | result register | `ImmediateX`=start form | - | - | Creates a point from the staged component sequence. `ImmediateX` is `0` for the positional form starting at x, whose first component may be a Vector or Point to lift, `1` for labeled y, `2` for labeled z, or `3` for labeled x, which never lifts; missing components become `0`. Other values are `InvalidOperand`. |
| 0x39 | `CreateList` | - | result register | - | - | - | Creates a list from the contiguous staged value sequence immediately before the opcode. |
| 0x3A | `CreateMap` | - | result register | `SecondaryListIndex`=key names | - | - | Creates a map from key names and the contiguous staged value sequence immediately before the opcode. |
| 0x3B | `CreateRange` | - | result register | `XRegister`=from | `YRegister`=to | - | Creates a range value with implicit step `1`. |
| 0x3C | `CreateRangeWithStep` | - | result register | `XRegister`=from | `YRegister`=to | `AU`=step register | Creates a range value with explicit step. |
| 0x3D | `CreateRangeIterator` | - | iterator register | `XRegister`=from | `YRegister`=to | - | Creates a VM-internal range iterator with default step `+1`. |
| 0x3E | `CreateRangeIteratorWithStep` | - | iterator register | `XRegister`=from | `YRegister`=to | `AU`=step register | Creates a VM-internal range iterator with an explicit step. |
| 0x3F | `CreateRangeIteratorShort` | - | iterator register | `ImmediateX`=from | `ImmediateY`=to | `AS`=step | Creates a compact literal range iterator. |
| 0x40 | `CreateRecord` | - | result register | `BindId`=record bind id | - | - | Calls the record constructor bind with staged constructor-parameter values; computed fields are derived inside the constructor. |
| 0x41 | `CreateRecordValue` | - | result register | `XRegister`=map | `TypeOperand`=record type string | - | Creates the concrete custom record value from the constructor-produced field map. |
| 0x42 | `CreateExternalType` | - | result register | `BindId`=external type constructor reference | `ListIndex`=argument names | - | Constructs a host-bound external type value from named staged argument values. |
| 0x43 | `HasValue` | - | result register | `XRegister`=operand | - | - | Semantic value check; exact complement of `IsEmpty`. |
| 0x44 | `IsEmpty` | - | result register | `XRegister`=operand | - | - | Semantic emptiness check; true for `nothing`, `NaN`, and empty text/collections. |
| 0x45 | `Default` | - | result register | `XRegister`=left | `YRegister`=right | - | Presence/default operator. |
| 0x46 | `CountStore` | - | result register | `TypeOperand`=handle type string `@X` or `@X(:P)` | - | - | Store read `@X[:count]`: the number of objects of the type, `nothing` if its resolver does not enumerate ([Host runtime](HostRuntime.md#stores)). |
| 0x47 | `KeysOfStore` | Iterate 0x20 | result register | `TypeOperand`=handle type string `@X` or `@X(:P)` | - | - | Store read `@X[:keys]`: the List of handles of every object of the type in key order, `nothing` if its resolver does not enumerate ([Host runtime](HostRuntime.md#stores)). |
| 0x48 | `ValuesOfStore` | Iterate 0x20 | result register | `TypeOperand`=handle type string `@X` or `@X(:P)` | - | - | Store read `@X[:values]`: the List of states of every object of the type in key order, `nothing` if its resolver does not enumerate ([Host runtime](HostRuntime.md#stores)). |
| 0x49 | `EntriesOfStore` | Iterate 0x20 | result register | `TypeOperand`=handle type string `@X` or `@X(:P)` | - | - | Store read `@X[:entries]`: the List of `{key, value}` Maps of every object of the type in key order, `nothing` if its resolver does not enumerate ([Host runtime](HostRuntime.md#stores)). |
| 0x4A | `CountParts` | - | result register | `XRegister`=root | `TypeOperand`=handle type string with a root and a part | - | Store read `@X(root)[:count]`: the number of parts of one root, `nothing` if the root is no handle of the root type or the resolver does not enumerate. |
| 0x4B | `KeysOfParts` | Iterate 0x20 | result register | `XRegister`=root | `TypeOperand`=handle type string with a root and a part | - | Store read `@X(root)[:keys]`: the List of part handles of one root in key order, `nothing` if the root is no handle of the root type or the resolver does not enumerate. |
| 0x4C | `ValuesOfParts` | Iterate 0x20 | result register | `XRegister`=root | `TypeOperand`=handle type string with a root and a part | - | Store read `@X(root)[:values]`: the List of part states of one root in key order, `nothing` if the root is no handle of the root type or the resolver does not enumerate. |
| 0x4D | `EntriesOfParts` | Iterate 0x20 | result register | `XRegister`=root | `TypeOperand`=handle type string with a root and a part | - | Store read `@X(root)[:entries]`: the List of `{key, value}` Maps of one root in key order, `nothing` if the root is no handle of the root type or the resolver does not enumerate. |
| 0x4E | `LoadType` | - | result register | `StringIndex`=canonical type reference | - | - | Loads a type value, such as `:Type(:Quantity(m))`. *Since: 0.7.0.* |
| 0x4F | `TypeOf` | - | result register | `XRegister`=source | - | - | Writes the runtime type of `X`: a type value, a Message's signature as a Handler, `nothing` for `nothing`. *Since: 0.7.0.* |

### Group 2 - Boolean Algebra, Comparison, Math And Random

Group 2 numeric operations treat `nothing` as absent input: if any direct
numeric source operand is `nothing`, the result register receives `nothing`.
Otherwise, a present but non-computable numeric operation has numeric `NaN` as its
result, which the result register holds as the failure `#invalidMath`. Scalar `Divide` keeps IEEE floating-point behavior for zero
denominators; `Modulo` and `Remainder` by zero write `NaN`.
Text is not implicitly numeric in Group 2. `Add` is the exception: when either
operand is text it concatenates text before numeric or collection handling.
Vector arithmetic supports compatible vector addition/subtraction, scalar
multiplication from either side, and vector-by-scalar division. Point arithmetic
supports only affine operations: point plus/minus vector and point minus point.
Point scaling, scalar divided by point, and point operands in integer division,
modulo, or remainder write numeric `NaN` unless a direct operand is `nothing`.
Unary negation of a vector negates its components; unary negation of a point
writes numeric `NaN`. `Power` preserves a left quantity unit only for a
unitless exponent of `1`, including `true` after numeric coercion; unit exponent
`0`, including `false`, produces a unitless result. Other quantity powers write
numeric `NaN`.
`Abs` preserves percentage values as percentages and preserves quantity
units on numeric quantities. Finite exactly integral numeric results are stored
as integer values when they fit signed 64-bit.
Percentage multiplication with a non-percentage scalar or quantity treats the
percentage as its stored ratio and writes a numeric result in the other
operand's value family, so `10% * 10` and `10 * 10%` both write numeric `1`.
`Equal` and `NotEqual` propagate `Nothing` when either operand
is absent. Exact equality first compares the numeric view for numeric-capable
operands (numbers, percentages, booleans, and dice sums), requiring identical
quantity units or no unit on both operands; this
also applies to integer fast paths. If numeric comparison does not apply, exact
equality requires the same value kind and kind-specific structural equality.
When either numeric side is represented as double precision, finite values
compare equal when their IEEE 754 values are within two ULPs. There is no
separate approximate-equality opcode.

| Hex | Opcode | Modifiers | DestinationRegister | X | Y | Payload | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 0x50 | `Or` | - | result register | `XRegister`=left | `YRegister`=right | - | Tri-state boolean combine. |
| 0x51 | `And` | - | result register | `XRegister`=left | `YRegister`=right | - | Tri-state boolean combine. |
| 0x52 | `Xor` | - | result register | `XRegister`=left | `YRegister`=right | - | Tri-state boolean combine. |
| 0x53 | `Implies` | - | result register | `XRegister`=antecedent | `YRegister`=consequent | - | Binary implication combine. |
| 0x54 | `Not` | - | result register | `XRegister`=operand | - | - | Logical negation. |
| 0x55 | `Equal` | - | result register | `XRegister`=left | `YRegister`=right | - | Binary comparison. |
| 0x56 | `NotEqual` | - | result register | `XRegister`=left | `YRegister`=right | - | Binary comparison. |
| 0x57 | `Less` | - | result register | `XRegister`=left | `YRegister`=right | - | Binary comparison. |
| 0x58 | `Greater` | - | result register | `XRegister`=left | `YRegister`=right | - | Binary comparison. |
| 0x59 | `LessOrEqual` | - | result register | `XRegister`=left | `YRegister`=right | - | Binary comparison. |
| 0x5A | `GreaterOrEqual` | - | result register | `XRegister`=left | `YRegister`=right | - | Binary comparison. |
| 0x5B | `Add` | Numeric 0x40 | result register | `XRegister`=left | `YRegister`=right | - | Binary numeric operation. |
| 0x5C | `Subtract` | Numeric 0x40 | result register | `XRegister`=left | `YRegister`=right | - | Binary numeric operation. |
| 0x5D | `Multiply` | Numeric 0x40 | result register | `XRegister`=left | `YRegister`=right | - | Binary numeric operation. |
| 0x5E | `Divide` | Numeric 0x40 | result register | `XRegister`=left | `YRegister`=right | - | Binary numeric operation. |
| 0x5F | `Power` | Numeric 0x40 | result register | `XRegister`=left | `YRegister`=right | - | Binary numeric operation. |
| 0x60 | `IntegerDivide` | Numeric 0x40 | result register | `XRegister`=left | `YRegister`=right | - | Floor-like integer division operation. |
| 0x61 | `Modulo` | Numeric 0x40 | result register | `XRegister`=left | `YRegister`=right | - | Numeric modulo operation. |
| 0x62 | `Remainder` | Numeric 0x40 | result register | `XRegister`=left | `YRegister`=right | - | Numeric remainder operation. |
| 0x63 | `Min` | Numeric 0x40 | result register | `XRegister`=left | `YRegister`=right | - | Binary extrema reduce step. |
| 0x64 | `Max` | Numeric 0x40 | result register | `XRegister`=left | `YRegister`=right | - | Binary extrema reduce step. |
| 0x65 | `Negate` | Numeric 0x40 | result register | `XRegister`=operand | - | - | Numeric negation. |
| 0x66 | `Abs` | Numeric 0x40 | result register | `XRegister`=operand | - | - | Absolute value. |
| 0x67 | `LogN` | - | result register | `XRegister`=operand | - | - | Natural logarithm. |
| 0x68 | `Chance` | - | result register | `XRegister`=operand | - | - | Chance evaluation. |
| 0x69 | `Clamp` | Numeric 0x40 | result register | `XRegister`=value | `YRegister`=minimum | `AU`=maximum register | The only opcode with three direct source registers. |
| 0x6A | `RandomTake` | - | result register | `XRegister`=from | `YRegister`=to | - | Takes an integer random value from integer bounds using the current random scope. |
| 0x6B | `RandomTakeFloat` | - | result register | `XRegister`=from | `YRegister`=to | - | Takes a float random value from numeric bounds using the current random scope. |
| 0x6C | `RandomPush` | - | - | `XRegister`=seed | - | - | Saves the active random state and resets it from a valid dynamic unitless integer seed; an invalid seed retains the copied state. |
| 0x6D | `RandomPushConstant` | - | - | - | - | `I64`=signed seed | Saves the active random state and resets it from an inline signed `Int64`. |
| 0x6E | `RandomPop` | - | - | - | - | - | Restores the previous random scope. |
| 0x6F | `Term` | - | result register | `XRegister`=series | `YRegister`=index | - | Reads a zero-based mathematical series term; non-series sources yield `nothing`. |
| 0x70 | `Exp` | - | result register | `XRegister`=operand | - | - | Natural exponential. Unitless numeric input only; overflow to `+Infinity` is valid. |
| 0x71 | `Floor` | - | result register | `XRegister`=operand | - | - | Floors a numeric value and writes an integer with the operand's quantity unit. |
| 0x72 | `Ceil` | - | result register | `XRegister`=operand | - | - | Ceils a numeric value and writes an integer with the operand's quantity unit. |
| 0x73 | `Truncate` | - | result register | `XRegister`=operand | - | - | Truncates a numeric value toward zero and writes an integer with the operand's quantity unit. |
| 0x74 | `RoundHalfEven` | - | result register | `XRegister`=operand | - | - | Rounds a numeric value using midpoint-to-even and writes an integer with the operand's quantity unit. |
| 0x75 | `RoundHalfUp` | - | result register | `XRegister`=operand | - | - | Rounds midpoint values away from zero and writes an integer with the operand's quantity unit. |
| 0x76 | `RoundHalfDown` | - | result register | `XRegister`=operand | - | - | Rounds midpoint values toward zero and writes an integer with the operand's quantity unit. |
| 0x77 | `DegreeToRadians` | - | result register | `XRegister`=operand | - | - | Converts degrees to unitless radians. |
| 0x78 | `DegreeFromRadians` | - | result register | `XRegister`=operand | - | - | Converts unitless radians to a degree quantity. |
| 0x79 | `WrapDegree` | - | result register | `XRegister`=operand | - | - | Normalizes a degree or unitless numeric value into `[0, 360)` degrees. |
| 0x7A | `Sin` | - | result register | `XRegister`=operand | - | - | Sine. Unitless input is radians; degree input is converted to radians; result is unitless. |
| 0x7B | `Cos` | - | result register | `XRegister`=operand | - | - | Cosine. Unitless input is radians; degree input is converted to radians; result is unitless. |
| 0x7C | `Tan` | - | result register | `XRegister`=operand | - | - | Tangent. Unitless input is radians; degree input is converted to radians; result is unitless. |
| 0x7D | `Asin` | - | result register | `XRegister`=operand | - | - | Inverse sine for unitless numeric input in `[-1, 1]`; result is radians. |
| 0x7E | `Acos` | - | result register | `XRegister`=operand | - | - | Inverse cosine for unitless numeric input in `[-1, 1]`; result is radians. |
| 0x7F | `Atan` | - | result register | `XRegister`=operand | - | - | Inverse tangent for unitless numeric input; result is radians. |
| 0x80 | `Atan2` | - | result register | `XRegister`=y | `YRegister`=x | - | `atan2(y, x)` with matching units; result is radians. `(0, 0)` yields `0`. |
| 0x81 | `Hypot2D` | - | result register | `XRegister`=x | `YRegister`=y | - | 2D hypotenuse; matching units are retained in the result. |
| 0x82 | `Hypot3D` | - | result register | `XRegister`=x | `YRegister`=y | `AU`=z | 3D hypotenuse; matching units are retained in the result. |
| 0x83 | `Distance` | - | result register | `XRegister`=left | `YRegister`=right | - | Scalar distance or 3D vector/point distance; matching units are retained. |
| 0x84 | `Distance2D` | - | result register | `XRegister`=x1 | `YRegister`=y1 | `AU`=x2, `BU`=y2 | 2D coordinate distance; matching units are retained. |
| 0x85 | `Distance3D` | - | result register | `XRegister`=x1 | `YRegister`=y1 | `AU`=z1, `BU`=x2, `CU`=y2, `DU`=z2 | 3D coordinate distance; matching units are retained. |
| 0x86 | `DistanceSquared` | - | result register | `XRegister`=left | `YRegister`=right | - | Scalar or 3D vector/point squared distance; result is unitless. |
| 0x87 | `DistanceSquared2D` | - | result register | `XRegister`=x1 | `YRegister`=y1 | `AU`=x2, `BU`=y2 | 2D squared coordinate distance; result is unitless. |
| 0x88 | `DistanceSquared3D` | - | result register | `XRegister`=x1 | `YRegister`=y1 | `AU`=z1, `BU`=x2, `CU`=y2, `DU`=z2 | 3D squared coordinate distance; result is unitless. |
| 0x89 | `LengthSquared` | - | result register | `XRegister`=operand | - | - | Scalar square or vector/point squared length; result is unitless. |
| 0x8A | `LengthSquared2D` | - | result register | `XRegister`=x | `YRegister`=y | - | 2D squared length; result is unitless. |
| 0x8B | `LengthSquared3D` | - | result register | `XRegister`=x | `YRegister`=y | `AU`=z | 3D squared length; result is unitless. |
| 0x8C | `Normalize` | - | result register | `XRegister`=operand | - | - | Normalizes a 3D vector/point and returns a unitless vector; zero length yields `nothing`. |
| 0x8D | `Normalize2D` | - | result register | `XRegister`=x | `YRegister`=y | - | Normalizes 2D coordinates and returns a unitless vector with `z=0`; zero length yields `nothing`. |
| 0x8E | `Normalize3D` | - | result register | `XRegister`=x | `YRegister`=y | `AU`=z | Normalizes 3D coordinates and returns a unitless vector; zero length yields `nothing`. |
| 0x8F | `Dot` | - | result register | `XRegister`=left | `YRegister`=right | - | 3D vector/point dot product with matching units; result is unitless. |
| 0x90 | `Dot2D` | - | result register | `XRegister`=x1 | `YRegister`=y1 | `AU`=x2, `BU`=y2 | 2D coordinate dot product; result is unitless. |
| 0x91 | `Dot3D` | - | result register | `XRegister`=x1 | `YRegister`=y1 | `AU`=z1, `BU`=x2, `CU`=y2, `DU`=z2 | 3D coordinate dot product; result is unitless. |
| 0x92 | `Cross` | - | result register | `XRegister`=left | `YRegister`=right | - | 3D vector/point cross product with matching units; result is a unitless vector. |
| 0x93 | `Cross2D` | - | result register | `XRegister`=x1 | `YRegister`=y1 | `AU`=x2, `BU`=y2 | 2D coordinate cross product; result is the scalar z component, unitless. |
| 0x94 | `Cross3D` | - | result register | `XRegister`=x1 | `YRegister`=y1 | `AU`=z1, `BU`=x2, `CU`=y2, `DU`=z2 | 3D coordinate cross product; result is a unitless vector. |
| 0x95 | `AngleBetween` | - | result register | `XRegister`=left | `YRegister`=right | - | 3D vector/point angle in radians; zero length yields `nothing`. |
| 0x96 | `AngleBetween2D` | - | result register | `XRegister`=x1 | `YRegister`=y1 | `AU`=x2, `BU`=y2 | 2D coordinate angle in radians; zero length yields `nothing`. |
| 0x97 | `AngleBetween3D` | - | result register | `XRegister`=x1 | `YRegister`=y1 | `AU`=z1, `BU`=x2, `CU`=y2, `DU`=z2 | 3D coordinate angle in radians; zero length yields `nothing`. |
| 0x98..0x9F | reserved | - | - | - | - | - | Reserved tail of Group 2 after math/navigation expansion. |

### Group 3 - Text, Collections, Iterators

`ParseLiteral dst src` implements the `parse` expression described by
[Text semantics](Semantics/Text.md#literal-recognition-from-text). Non-Text input
writes `nothing`. It reads `XRegister` before writing the destination; source
and destination may alias. `YRegister` and the payload words are zero.

> **Since: 0.5.0** — strict literal parsing

Its only Modifiers field is Strict (`0x40`), which implements `parse strict`:
recognition failure writes `nothing` instead of the original Text.

> **Since: 0.2.0 — Record construction through ParseLiteral**

Recognition may start known Record constructors on the ordinary VM call stack.
Their side effects must be preserved when the result is unused. Parsing limits
remain protection limits, not additional optimizer-observable effects.

| Hex | Opcode | Modifiers | DestinationRegister | X | Y | Payload | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 0xA0 | `TakeFirst` | - | result register | `XRegister`=source | `ImmediateY`=count | - | Takes the first `Y` values from a series, list, dice, range, or iterator source. |
| 0xA1 | `DropFirst` | - | result register | `XRegister`=source | `ImmediateY`=count | - | Drops the first `Y` values from a series, list, dice, range, or iterator source. |
| 0xA2 | `TakeLast` | - | result register | `XRegister`=source | `ImmediateY`=count | - | Takes the last `Y` values from a finite list, dice, range, or iterator source; series yields `nothing`. |
| 0xA3 | `DropLast` | - | result register | `XRegister`=source | `ImmediateY`=count | - | Drops the last `Y` values from a finite list, dice, range, or iterator source; series yields `nothing`. |
| 0xA4 | `TakeHighest` | - | result register | `XRegister`=source | `ImmediateY`=count | - | Takes the highest `Y` values from a finite list, dice, range, or iterator source; series yields `nothing`. |
| 0xA5 | `TakeLowest` | - | result register | `XRegister`=source | `ImmediateY`=count | - | Takes the lowest `Y` values from a finite list, dice, range, or iterator source; series yields `nothing`. |
| 0xA6 | `DropHighest` | - | result register | `XRegister`=source | `ImmediateY`=count | - | Drops the highest `Y` values from a finite list, dice, range, or iterator source; series yields `nothing`. |
| 0xA7 | `DropLowest` | - | result register | `XRegister`=source | `ImmediateY`=count | - | Drops the lowest `Y` values from a finite list, dice, range, or iterator source; series yields `nothing`. |
| 0xA8 | `OneRandom` | - | result register | `XRegister`=source | - | - | Chooses one random element from a finite list, dice, range, or iterator source; empty/invalid/series sources yield `nothing`. |
| 0xA9 | `TakeRandom` | - | result register | `XRegister`=source | `ImmediateY`=count | - | Chooses up to `Y` random elements without replacement. Lists stay lists, dice stay dice, ranges and iterators materialize as lists. |
| 0xAA | `OneWeighted` | - | result register | `XRegister`=items list | `YRegister`=weights list | - | Selects one item using positive finite weights. Empty/no-positive-weight lists -> `nothing`. |
| 0xAB | `TakeWeighted` | - | result register | `XRegister`=items list | `ImmediateY`=count | `AU`=weights list register | Selects up to `Y` items without replacement using positive finite weights. Result is a list. |
| 0xAC | `Count` | - | result register | `XRegister`=source | - | - | Counts collection/string/range/map items or consumes an iterator to count. |
| 0xAD | `StartsWith` | - | result register | `XRegister`=left | `YRegister`=right | - | Text/tag raw-text prefix check or list/dice/range sequence prefix check. |
| 0xAE | `EndsWith` | - | result register | `XRegister`=left | `YRegister`=right | - | Text/tag raw-text suffix check or list/dice/range sequence suffix check. |
| 0xAF | `Contains` | - | result register | `XRegister`=needle | `YRegister`=container | - | Text/tag substring, map key, list/dice/range membership, or vector/point component membership. |
| 0xB0 | `ContainsAny` | - | result register | `XRegister`=needles | `YRegister`=container | - | Tests whether the container contains any value from the needle sequence. Iterators are consumed until the first match or exhaustion. |
| 0xB1 | `ContainsAll` | - | result register | `XRegister`=needles | `YRegister`=container | - | Tests whether the container contains every value from the needle sequence. Iterators are consumed until all needles match or exhaustion. |
| 0xB2 | `HasAny` | - | result register | `XRegister`=source | - | - | Truthiness `any` over list/dice/range/map values/text/tag/vector/point or iterator sources. Empty -> `false`; `nothing` -> `nothing`. |
| 0xB3 | `HasAll` | - | result register | `XRegister`=source | - | - | Truthiness `all` over list/dice/range/map values/text/tag/vector/point or iterator sources. Empty -> `true`; `nothing` -> `nothing`. |
| 0xB4 | `ContainsValue` | - | result register | `XRegister`=needle | `YRegister`=container | - | Value membership for map-like containers, vectors, and points. |
| 0xB5 | `Union` | - | result register | `XRegister`=left | `YRegister`=right | - | Collection union/merge for list, dice, and map shapes; invalid shapes -> `nothing`. |
| 0xB6 | `Intersect` | - | result register | `XRegister`=left | `YRegister`=right | - | Map key intersection or list/dice multiset intersection; invalid shapes -> `nothing`. |
| 0xB7 | `Zip` | - | result register | `XRegister`=left | `YRegister`=right | - | List zip into `{ left, right }` maps up to the shorter length; invalid shapes -> `nothing`. |
| 0xB8 | `KeysOfMap` | - | result register | `XRegister`=operand | - | - | Map/custom-type keys projection; `nothing` and non-map operands produce `nothing`. |
| 0xB9 | `ValuesOfMap` | - | result register | `XRegister`=operand | - | - | Map/custom-type values projection; `nothing` and non-map operands produce `nothing`. |
| 0xBA | `EntriesOfMap` | - | result register | `XRegister`=operand | - | - | Map/custom-type entries projection; `nothing` and non-map operands produce `nothing`. |
| 0xBB | `First` | - | result register | `XRegister`=source | - | - | Returns the first element from list, dice, range, map/custom values, text/tag, or iterator; invalid/empty sources -> `nothing`. |
| 0xBC | `Last` | - | result register | `XRegister`=source | - | - | Returns the last element from list, dice, range, map/custom values, text/tag, or iterator; invalid/empty sources -> `nothing`. |
| 0xBD | `Single` | - | result register | `XRegister`=source | - | - | Returns the only element from list, dice, range, map/custom values, text/tag, or iterator; invalid/empty/multiple-element sources -> `nothing`. |
| 0xBE | `IteratorCreate` | mode (bits 5..7) | iterator register | source register (modes 0, 6), source-register-list index otherwise | zero | zero | Creates an internal iterator, or Nothing for invalid input. |
| 0xBF | `IteratorCreateOrJump` | mode (bits 5..7) | iterator register | source register (modes 0, 6), source-register-list index otherwise | not-iterable target | zero | Same as IteratorCreate; jumps on invalid input. |
| 0xC0 | `IteratorNext` | Components 0x20 | item register or target-register-list index | iterator register | exhausted target | zero | Writes the next item/components; exhaustion clears destinations and jumps. |
| 0xC1 | `IteratorClose` | - | - | `XRegister`=iterator | - | - | Disposes/closes a VM-internal iterator. |
| 0xC2 | `Distinct` | - | result register | `XRegister`=source | - | - | Materializes distinct source items in source order. Supports direct collection fast paths and iterators. |
| 0xC3 | `SortAscending` | - | result register | `XRegister`=source | - | - | Sorts source items ascending. Supports direct list, dice, range, and iterator sources. |
| 0xC4 | `SortDescending` | - | result register | `XRegister`=source | - | - | Sorts source items descending. Supports direct list, dice, range, and iterator sources. |
| 0xC5 | `Reverse` | - | result register | `XRegister`=source | - | - | Reverses list, dice, range, or iterator sources. Dice and iterators materialize lists; ranges stay ranges. |
| 0xC6 | `Shuffle` | - | result register | `XRegister`=source | - | - | Shuffles list, dice, range, or iterator sources. Result is a list. |
| 0xC7 | `ListBuilderCreate` | - | builder register | - | - | - | Creates a VM-internal list builder for generated collections. |
| 0xC8 | `ListBuilderAdd` | - | - | `XRegister`=builder | `YRegister`=item | - | Checks `MaxGeneratedCollectionItems` before adding an item. |
| 0xC9 | `ListBuilderFinish` | - | result register | `XRegister`=builder | - | - | Materializes the list builder as a list. |
| 0xCA | `MapBuilderCreate` | - | builder register | - | - | - | Creates a VM-internal map builder for generated map projections. |
| 0xCB | `MapBuilderAdd` | - | - | `XRegister`=builder | `YRegister`=key | `AU`=value register | Adds or overwrites a map entry; empty/nothing keys are skipped. |
| 0xCC | `MapBuilderFinish` | - | result register | `XRegister`=builder | - | - | Materializes the map builder as a map. |
| 0xCD | `DistinctBuilderCreate` | - | builder register | - | - | - | Creates a VM-internal builder for `distinct by` loop lowering. |
| 0xCE | `DistinctBuilderAdd` | - | - | `XRegister`=builder | `YRegister`=key | `AU`=value register | Adds the value only when the key was not seen before. |
| 0xCF | `DistinctBuilderFinish` | - | result register | `XRegister`=builder | - | - | Materializes the distinct-by builder as a list. |
| 0xD0 | `GroupBuilderCreate` | - | builder register | - | - | - | Creates a VM-internal builder for `group by` loop lowering. |
| 0xD1 | `GroupBuilderAdd` | - | - | `XRegister`=builder | `YRegister`=key | `AU`=value register | Adds the value to the group identified by the key text. |
| 0xD2 | `GroupBuilderFinish` | - | result register | `XRegister`=builder | - | - | Materializes the group builder as a map from keys to grouped lists. |
| 0xD3 | `OrderBuilderCreate` | - | builder register | - | - | - | Creates a VM-internal builder for `order by` loop lowering. |
| 0xD4 | `OrderBuilderAdd` | - | - | `XRegister`=builder | `YRegister`=key | `AU`=value register | Adds a key/value pair preserving source order for stable ordering. |
| 0xD5 | `OrderBuilderFinishAscending` | - | result register | `XRegister`=builder | - | - | Sorts by stored keys ascending and materializes the ordered values as a list. |
| 0xD6 | `OrderBuilderFinishDescending` | - | result register | `XRegister`=builder | - | - | Sorts by stored keys descending and materializes the ordered values as a list. |
| 0xD7 | `HasPattern` | - | result register | `XRegister`=source/iterator | `ImmediateY`=count for count patterns | `AU`=pattern kind, `BU`=face register for `CountFace` | Tests a dice/card pattern and returns boolean. |
| 0xD8 | `TakePattern` | - | result register | `XRegister`=source/iterator | `ImmediateY`=count for count patterns | `AU`=pattern kind, `BU`=face register for `CountFace` | Takes items matching a dice/card pattern. Dice sources produce dice; list sources produce lists. |
| 0xD9 | `ParseLiteral` | Strict 0x40 | result register | `XRegister`=Text input | - | - | Recognizes one complete data literal, preserving original Text on recognition failure or writing `nothing` when Strict. |
| 0xDA | `EmitInstant` | WithTags 0x40, Indirect 0x80 | Boolean result | binding ID or Message register | argument-register list, or zero if indirect | `AU`=tags if flagged | Accepts immediate dispatch; see result-bearing sends below. |
| 0xDB | `EmitAfter` | WithTags 0x40, Indirect 0x80 | Boolean result | binding ID or Message register | argument-register list, or zero if indirect | `AU`=tags if flagged, `BU`=duration register | Accepts delayed dispatch; see result-bearing sends below. |
| 0xDC | `PublishInstant` | WithTags 0x40, Indirect 0x80 | Boolean result | binding ID or Message register | argument-register list, or zero if indirect | `AU`=tags if flagged | Accepts immediate dispatch; see result-bearing sends below. |
| 0xDD | `PublishAfter` | WithTags 0x40, Indirect 0x80 | Boolean result | binding ID or Message register | argument-register list, or zero if indirect | `AU`=tags if flagged, `BU`=duration register | Accepts delayed dispatch; see result-bearing sends below. |
| 0xDE | `ConstructData` | - | result register | type-name Text index | argument-register list | `AU`=argument-label Text list | Constructs explicit built-in data. |
| 0xDF | `SplitText` | - | result register | input register | delimiter register, zero in whitespace mode | `AU`=mode: 0 explicit separator, 1 whitespace | Produces a Text/Nothing List. |
| 0xE0 | `Cartesian` | - | result register | left List register | right List register | zero | Binary materialized Cartesian product; non-List operands produce Nothing. |
| 0xE1 | `EmitNamed` | Repeat 0x20, WithTags 0x40, Indirect 0x80 | Boolean result | binding ID or Message register | argument-register list, or zero if indirect | `AU`=tags if flagged, `BU`=duration register, `CU`=timer-name register | Schedules or replaces a named timer; see named-timer instructions below. |
| 0xE2 | `PublishNamed` | Repeat 0x20, WithTags 0x40, Indirect 0x80 | Boolean result | binding ID or Message register | argument-register list, or zero if indirect | `AU`=tags if flagged, `BU`=duration register, `CU`=timer-name register | Schedules or replaces a named timer; see named-timer instructions below. |
| 0xE3 | `CancelTimers` | - | Boolean result | timer-name register in mode 0, else zero | zero | `AU`=mode: 0 name, 1 all named, 2 all | Cancels timers of the executing instance; see named-timer instructions below. |
| 0xE4 | `TransactionBegin` | Overwrite 0x20, Keyed 0x40 | zero | key or zero | commit or zero | zero | Begins a transaction block; see transaction instructions below. |
| 0xE5 | `TransactionArithmetic` | Element 0x20 | zero | store type name | handle register | `AU`=value register, `BU`=element index register with Element, `CU`=field, `DU`=operator | Stages an arithmetic verb on a field or list element. |
| 0xE6 | `TransactionStore` | Element 0x20, CheckedCast 0x40 | zero | store type name | handle register | `AU`=value register, `BU`=element index register with Element, `CU`=field or `0xFFFF` for the entry, `DU`=uncast value register with CheckedCast | Stages a value for an entry, field or list element. |
| 0xE7 | `TransactionVerb` | - | zero | store type name, or zero for Reject | handle register, or zero | `AU`=value register, `BU`=List bound, `CU`=field or reason, `DU`=verb kind | Stages a list verb, a removal, the store's defaults or a rejection. |
| 0xE8 | `TransactionNext` | - | record register | store type name | exhausted target | zero | Reads the pending record of the next changed entry of the store, or jumps when none is left. |
| 0xE9 | `TransactionReplace` | - | zero | store type name | normalized record register | zero | Replaces the pending record `TransactionNext` read. |
| 0xEA | `TransactionCommit` | WithHandle 0x20 | `@Transaction` register with WithHandle, else zero | zero | zero | zero | Commits or rejects the running block. |
| 0xEB | `MakeHandle` | Element 0x20 | result register | store type name | id or root register | `AU`=part register with Element | Makes the handle of an internal store's entry; a key out of range gives `nothing`. |
| 0xEC | `StoreBytes` | - | result register | store type name | zero | zero | Reads the logical bytes an internal store uses. |
| 0xED | `TransactionDefaults` | - | zero | store type name | skip target | zero | Jumps when the running block already holds the store's default record. |
| 0xEE | `EmitOn` | Repeat 0x20, WithTags 0x40, Indirect 0x80 | Boolean result | binding ID or Message register | argument-register list, or zero if indirect | `AU`=tags if flagged, `BU`=watched register, `CU`=name register if named, `DU`=watch word | Sets up a deferred emit; see deferred-send instructions below. |
| 0xEF | `PublishOn` | Repeat 0x20, WithTags 0x40, Indirect 0x80 | Boolean result | binding ID or Message register | argument-register list, or zero if indirect | `AU`=tags if flagged, `BU`=watched register, `CU`=name register if named, `DU`=watch word | Sets up a deferred publish; see deferred-send instructions below. |
| 0xF0 | `Subscribe` | - | Boolean result | target register | root register in mode 2, else zero | `AU`=mode | Subscribes the running instance; see subscription instructions below. |
| 0xF1 | `Unsubscribe` | - | Boolean result | target register | root register in mode 2, else zero | `AU`=mode | Ends a subscription of the running instance; see subscription instructions below. |
| 0xF2 | `CheckSignature` | - | Boolean result | `XRegister`=source | `ListIndex`=message shape | - | Writes whether `X` is a Message or Handler of exactly the signature `[messageNameStringIndex, argumentNameStringIndex...]`. *Since: 0.7.0.* |
| 0xF3 | `TransactionPath` | CheckedCast 0x40 | zero | store type name | handle | `AU`=value, `BU`=`ListIndex` of index registers, `CU`=path `StringPool` index, `DU`=verb | Stages a verb at a place inside a field of an entry; see transaction instructions below. *Since: 0.7.0.* |
| 0xF4 | `Failure` | - | result register | tag or value register | details register in mode 1, else zero | `AU`=mode | Makes a [failure](#failures) or reads one. *Since: Unreleased.* |
| 0xF5..0xFF | reserved | - | - | - | - | - | Reserved tail of Group 3: 0xF5..0xF7 for future standard opcodes; 0xF8..0xFF exclusively for local experiments. |

## Side-Table Summary

| Pool / table | Used by |
| --- | --- |
| `StringPool` | `LoadText`, `LoadTag`, `LoadType`, `MemberAccess`; indirectly through message/name lists in `UShortListPool` |
| `UShortListPool` | `LoadHandler`, `CheckSignature`, `EmitMessage*`, `PublishMessage*`, `CreateExternalType`, `CreateMap`, `BindHandler`, `CallExternal*` |
| `OutboundMessageSignatures` / binary `OutboundMessage` binds | Statically shaped `emit`/`publish` message signatures, used by loaders without scanning code |

Local calls, predicate calls, construction, extension calls, and collection/message
builder opcodes reference bind ids, entry addresses, or `StringPool`/`UShortListPool`
directly from the instruction word. Record constructor code addresses live in
`Record` bind entries, not in `CreateRecord` instructions.
Pipeline selectors are lowered into linear helper entries and fixed iterator or
terminal opcodes; there are no pipeline selector or pattern pools.

## Result-bearing send instructions

> **Since: 0.2.0**

V1 adds `EmitInstant` (0xDA), `EmitAfter` (0xDB), `PublishInstant` (0xDC), and
`PublishAfter` (0xDD). The existing eight send instructions retain their encoding
and behavior. Unsupported opcode values must be rejected before execution.

Only these four instructions, the [named sends](#named-timer-instructions) and the
[deferred sends](#deferred-send-instructions) define `WithTags` (0x40) and `Indirect` (0x80). Destination
is the Boolean result register. X is an outbound binding ID or, with Indirect,
a Message register. Y is the argument-register list for static sends and zero
for indirect sends. AU is the additional tag-register list with WithTags and
zero otherwise. BU is the time-value register for After and zero for Instant.
CU and DU must be zero. All active operands undergo ordinary frame/list/binding
validation. Tags already contained in a Message are retained without WithTags.

After validates and converts its time register according to Language and
HostRuntime. Instant requires no zero-time temporary register. Each send counts
as one opcode, independently of scheduler work. Result storage occurs after
callbacks return and must not retain a mutable register reference across them.

Fold/reduce lower to ordinary iterator loops and accumulator registers. Their
step expressions run in the normal VM execution stream and can pause/resume.
No fold/reduce opcode or implicit per-element budget surcharge is introduced.

### Named-timer instructions

> **Since: 0.7.0**

`EmitNamed` (0xE1) and `PublishNamed` (0xE2) are result-bearing sends with the
operand layout of `EmitAfter`/`PublishAfter`, plus `CU` as the timer-name
register. They accept `Repeat` (0x20), `WithTags` (0x40) and `Indirect` (0x80);
Repeat selects `every`, its absence a named `after`. `DU` must be
zero. The VM reads the duration register, then the name register; a name that
is neither Text, Tag nor handle, an invalid duration, or a zero period with Repeat
yields `false` without sending.

`CancelTimers` (0xE3) writes its Boolean result to the destination register. `AU`
selects the mode: 0 cancels the timer named by the Text or Tag in `XRegister`,
1 cancels all named timers of the executing instance, and 2 additionally
cancels its unnamed delayed sends. Modes 1 and 2 require a zero `XRegister`;
`AU` above 2 and nonzero `YRegister`, `BU`, `CU` or `DU` are
invalid. A mode 0 key that is neither Text, Tag nor handle yields `false`. Timer
semantics are owned by [HostRuntime](HostRuntime.md#named-timers).

### Deferred-send instructions

> **Since: 0.7.0**

`EmitOn` (0xEE) and `PublishOn` (0xEF) are result-bearing sends with the message, argument and tag operands of
`EmitNamed`/`PublishNamed`. `BU` is the watched register and `DU` the watch word:

| Bits | Meaning |
| --- | --- |
| 0..3 | condition: 0 Change, 1 Creation, 2 Removal, 3 Success, 4 Failure, 5 Conflict, 6 Result (`GesWatchCondition`) |
| 4 | Named (0x10): `CU` is the name register; without it `CU` must be zero |
| 5 | Store (0x20): `BU` holds the Text name of a whole store, without `@`, or `X(:P)` for the store through the projection `:P` |
| 6..7 | zero |
| 8..15 | bound argument: zero for none, else the index of the message argument plus one, so only the first 255 arguments can take the entry; a later one is `validate.numericLimitExceeded` |

Conditions above 6 are invalid. Repeat requires Named and a condition up to Removal; Store requires such a condition. A
bound argument requires such a condition, a message literal (no Indirect) and an index inside its argument list. The VM reads the watched register, then the name register; a name that is neither Text, Tag nor
handle, or a watched value that does not fit the condition, yields `false` without effect. Without Store the watched
value is a handle: an `@Transaction` for conditions from Success, an entry or a partless root handle otherwise. The
argument register at the bound index is evaluated like the others (the compiler fills it with `nothing`) and is
replaced by the firing entry's handle at every firing. Watching semantics are owned by
[HostRuntime](HostRuntime.md#deferred-sends).

### Subscriptions

> **Since: 0.7.0**

`Subscribe` (0xF0) and `Unsubscribe` (0xF1) implement [subscriptions](Language.md#subscriptions) and write a Boolean
to the destination register. `AU` selects the mode:

| `AU` | Target |
| --- | --- |
| 0 | `X` holds an entry or root handle |
| 1 | `X` holds the Text type name of a whole store, without `@`, as `Name` or, through a projection, `Name(:P)` |
| 2 | `X` holds the Text type name of a type with a part and `Y` the handle of one of its roots: the parts of that root |

Modes above 2, a nonzero `Y` outside mode 2, `BU`, `CU` and `DU` are `InvalidOperand`. A register
that does not hold the value its mode needs, an empty or malformed type name, a projection the type's state does not have or a root handle with a part yields `false` without
effect. The result and its effect on the host are owned by [HostRuntime](HostRuntime.md#subscriptions). No routine
reachable from a change request handler may contain either opcode.

### Transactions

> **Since: 0.7.0**

Opcodes `0xE4..0xED` and `0xF3` implement [transaction blocks](Language.md#transactions) on the
host's [internal stores](HostRuntime.md#storage) and on the stores of external handle
types ([ownership](Language.md#ownership)). Every instruction except
`TransactionBegin`, `TransactionCommit` and a Reject `TransactionVerb` names its store
in `XRegister` as a string index of the type name without `@`; that name must have a
`StoreType` or, for an external type, a `HandleType` binding
([BinaryFormat](BinaryFormat.md#required-payloads)), otherwise the instruction is
`InvalidOperand`. Their [Modifiers](#modifiers) fields are Overwrite (`0x20`) and Keyed (`0x40`) for
`TransactionBegin`, Element (`0x20`) for `TransactionArithmetic` and `MakeHandle`, WithHandle (`0x20`) for
`TransactionCommit`, Element (`0x20`) and CheckedCast (`0x40`) for `TransactionStore`, CheckedCast (`0x40`) for `TransactionPath`, and none for the others. A field operand
`CU` is the field's position in the state record's canonical (sorted) field order;
`0xFFFF` names the whole entry. For an external type it counts only the fields its state schema declares, which the
[link hash](Schemas.md#canonical-form) makes equal for Program and host; a field an [`extend schema`](Schemas.md#added-fields) block
adds has no position, and `TransactionPath` names it. *Since: Unreleased — added fields.* A handle register holds a handle of the named store.

| Opcode | Operand rules |
| --- | --- |
| `TransactionBegin` | Destination and payload are zero, and X and Y too without Keyed. Opens a block whose staged rows reads do not see. Overwrite is recorded only and has no runtime effect. With Keyed, `XRegister` holds the [key](Language.md#transaction-keys) and Y is the index of the block's `TransactionCommit`, after this instruction; a value that is no key raises `runtime.invalidTransactionKey` before the block opens, and a key whose first result the host still keeps opens no block and jumps to that commit, which then binds the first transaction instead of committing. |
| `TransactionArithmetic` | Destination zero; `CU` names a field, not `0xFFFF`; `BU` is zero without Element; `DU` is the operator: 0 Add, 1 Subtract, 2 Scale, 3 Raise, 4 Lower. |
| `TransactionStore` | Destination zero; with Element `CU` names a field, without it `BU` is zero; `DU` is zero without CheckedCast. With CheckedCast, a `nothing` in the uncast register `DU` resets the field to its default whatever the cast gave (an element rejects it as a type mismatch), and a `nothing` value whose uncast register was not `nothing` is a type mismatch; without it `nothing` resets the field to its default. |
| `TransactionVerb` | Destination zero; `BU` is zero except for Append. `DU` is the verb kind: 0 Append (`CU` a field, `BU` the nonzero List bound), 1 RemoveFirst (`AU` zero, `CU` a field), 2 RemoveEntry and 3 RemoveParts (`AU` and `CU` zero), 4 RemoveStore (Y, `AU` and `CU` zero), 5 Reject (X, Y and `AU` zero, `CU` the reason 1..5), 6 SetDefaults (`AU` and `CU` zero, Y the default record). |
| `TransactionPath` | Destination zero. `CU` is the string index of a [change path](HostRuntime.md#change-paths), spelled with `[]` in place of each index, such as `steps[].card.tags[]`; `BU` is the list of the registers that hold the indexes, one for each `[]` in path order, the empty list without any; `AU` is the value register. `DU` is the verb: 0 Set, 1 Add, 2 Subtract, 3 Scale, 4 Raise, 5 Lower, 6 Append, 7 RemoveFirst (`AU` zero); the path of Append and RemoveFirst ends with a name. The path names the fields of the state, also where the program writes through a projection. With CheckedCast, which only Set has, the list holds the register of the uncast value behind the indexes, and the value reads as for `TransactionStore`. For an external type the host converts the value and checks the place, so a type without a state is a type mismatch; for an internal store the program casts the value and records what the place needs first: 8 Defaults (`AU` and `BU` zero) jumps to `YRegister` when the store knows the path, else falls through to code that builds the default records and records them with 9 SetDefaults (Y zero, `BU` the list of the registers that hold one default record for each record on the path, which are one fewer than its names; both need at least two names, from the outside in, `AU` the bound of the List at its end or zero without one). A verb at a path the internal store does not know or whose records it does not hold is a type mismatch. A path of one name is a whole field or one of its elements; the compiler writes it only for an added field of an external type and uses the opcodes above for every other. A field the host does not know rejects the block with FieldRule. |
| `TransactionNext` | Payload zero. Writes the pending record of the store's next changed entry to the destination and remembers that row, or jumps to `YRegister` when none is left or the block is rejected. |
| `TransactionReplace` | Destination and payload zero. Writes the record in `YRegister`, built by the state's constructor, back to the row `TransactionNext` read; a record that does not fit, or that turns a field with a value into `nothing`, rejects the block with FieldRule. |
| `TransactionDefaults` | Destination and payload zero. Jumps to `YRegister` when the store already holds its default record, else falls through to code that builds it and records it with SetDefaults. |
| `TransactionCommit` | X, Y and payload zero; destination zero without WithHandle. Commits or rejects the block; with WithHandle it writes the block's `@Transaction` handle. |
| `MakeHandle` | `BU`, `CU` and `DU` zero; `AU` is zero without Element. Makes a handle from the id in `YRegister`, or from the root handle in `YRegister` and with Element the part in `AU`; a key outside its range, an id of another form or a wrong root gives `nothing`. An integer key accepts an integral unitless Float. |
| `StoreBytes` | Y and payload zero. Writes the store's logical bytes as an Integer, 0 when the host holds no such store. |

The validator does not require that a staging instruction lies between a `TransactionBegin` and its `TransactionCommit`:
outside of a block it changes no store, and the next `TransactionBegin` drops what it staged.

Reasons are 0 None, 1 StorageLimit, 2 IndexOutOfBounds, 3 TypeMismatch, 4 FieldRule
and 5 NotOwned (`GesTransactionReason`). After a rejection the remaining staging
instructions of the block do nothing. The verbs' semantics are owned by
[Language](Language.md#transactions), commits, limits and the log by
[HostRuntime](HostRuntime.md#transaction-log).

The built-in handle type `Transaction`, the host's transaction log, needs no
`HandleType` or `StoreType` binding: `CastCustom`, `CheckCustomType` and the store
reads may name `@Transaction` without one. The name of a `StoreType` binding also
serves as a handle type name for casts, checks, store reads and root members. A store
read names its type as `@X` or, read through a projection, `@X(:P)`; never with `~`.
A projection the linked type does not declare reads `nothing`.

### Failures

> **Since: Unreleased**

`Failure` (0xF4) makes and reads [failures](Language.md#failures). `AU` selects the mode:

| `AU` | Mode | Destination |
| --- | --- | --- |
| 0 | `Create` | the failure with the tag in `X`, without details |
| 1 | `CreateWithDetails` | the failure with the tag in `X` and the details in `Y` |
| 2 | `Test` | a Boolean: whether `X` holds a failure |
| 3 | `Tag` | the Tag of the failure in `X`, Nothing for any other value |
| 4 | `Details` | the details of the failure in `X`, Nothing without any and for any other value |

Modes 0 and 1 follow [`fail`](Language.md#fail): a failure in `X` is written as it is, any other value but a Tag gives
`#invalidFailure`, and details that are neither a Map nor a Record are left out. The instruction ends nothing; `fail` compiles
to it, one `RandomPop` for each scope its routine has open, and `ReturnValue`. A mode above 4, a nonzero `Y` outside mode 1 and nonzero
`BU`, `CU` or `DU` are `InvalidOperand`.

A failure is a Nothing for every instruction that tests for one, `JumpIfNothing` among them. An instruction that writes Nothing because
an operand is Nothing writes that operand, by the rule of [Language](Language.md#passing-failures-on): the first failure in
the order in which the source writes the operands. Staged registers, List elements and arguments count in their order.

An instruction whose operands are present and that has no result writes a plain Nothing or one of the
[reasons of GES](Language.md#reasons-of-ges), which are failures without details:

| Instructions | Reason |
| --- | --- |
| the arithmetic, rounding, transcendental, navigation, `Clamp`, `Min`, `Max` and `Chance` instructions of Group 2, also over dates and times; `CreateRange`, `CreateRangeWithStep` and their iterators over present operands that are no finite numbers of one unit | `#invalidMath` |
| the casts to Number, Quantity, Percentage, Vector, Point, Tag, Bytes, a date or time type and a custom type, and `CastValue` | `#invalidText` for a Text read as Number, Percentage, Tag, Bytes or a date or time, else `#invalidCast` |
| `ConstructData`, `CreateVector`, `CreatePoint`, `CreateRecordValue` and `CreateExternalType` | as the cast for one unlabeled argument, else `#invalidCast` |
| `ParseLiteral` with the flag Strict | `#invalidText` for a Text it does not recognize |
| `CheckCustomType` in a chain of checks of one register whose end writes Nothing to that register | `#invalidCast` when no check of the chain takes the value |

`CastCustom` of a handle whose state is absent, not visible or not resolvable writes a plain Nothing, and so does every other instruction.
An instruction in [Numeric mode](#numeric-arithmetic-mode) writes a plain Nothing for an operand that is not numeric. A compiler does
not fold an operation whose result is a reason of GES.

<a id="failures-of-invalid-sources"></a>**Failures of invalid sources.** Compilers lower a selector over a source it cannot take, and a declared
List or handle type over a value it does not hold, to a jump to a `LoadNothing` of the result. So that a failure passes
there without other code, a VM takes the failure in place of that `LoadNothing` and goes on behind it:

- An *invalid result* is a `LoadNothing` directly behind a `Jump` that leads behind it, or to where a `Jump` directly behind it leads.
- `IteratorCreateOrJump` that finds a failure and leads to an invalid result writes the failure to the register of that
  `LoadNothing` and continues behind it. When it leads instead to the instruction that follows a `LoadTrue` behind it, the seed of a fold
  over combined sources, and only loads, stages and container instructions stand before a `JumpIfNotTrue` of that register to an
  invalid result, the same holds for that result.
- `JumpIfNothing` of a failure does so for an invalid result it leads to, directly or through an `IteratorClose`, which it runs first.
- `CheckType` of a failure does so when the checks behind it lead to the same invalid result as the iterator or the
  operation of combined sources that follows them; `CheckType` with Nothing does so directly behind such an operation.
- `CheckCustomType` of a failure in a chain of checks of one register, whose end writes Nothing to that register, skips that write.

These rules change only which Nothing is written. A Program compiled before failures existed passes them on alike.

### Explicit data instruction validation

> **Since: 0.2.0**

`ConstructData` uses a lowercase built-in type name, ordered argument registers,
and a same-length label list (`_` for positional arguments). Type/arity/label
validation follows the explicit constructor contract; unknown names, `vector`,
`point` (see `CreateVector` and `CreatePoint`) or invalid shapes are InvalidOperand. Label lists may not duplicate named labels. BU, CU
and DU must be zero. Arguments are copied before assigning the
result, so destination/source aliasing is valid. It never invokes a user Record
constructor; `ParseLiteral` manages those calls after full recognition.

`SplitText` reserves BU/CU/DU. AU is 0 or 1; mode 1 requires
Y=0 and ignores that register. Its GESA final immediate displays AU. Mode 0
requires a nonempty Text delimiter; Nothing is not a whitespace request.
Neither instruction charges synthetic opcode work per item.

### Compound iterator operand encoding

> **Since: 0.4.0** — compound iterator transport

Iterator creation modes are Normal=0, Union=1, Intersect=2, Difference=3,
Lockstep=4, Cartesian=5, Entries=6. Mode 7 is invalid. The mode is encoded as
`mode << 5` in the [Modifiers](#modifiers); the payload is zero. IteratorCreate also
requires zero Y. Modes 0 and 6 read X as one register; modes 1..5 read X
as a UInt16IndexLists index containing at least two source registers.

IteratorNext defines only the Components flag (0x20). Without it destination is a register;
with it destination indexes a nonempty UInt16IndexLists list of distinct
output registers. No output may alias the iterator in X. Every output is a
write operand, not a read, including on exhaustion (Nothing is written).
All source and output register indices must fit the active frame. Mutable
internal resources cannot be passed through source lists as ordinary values.

The Cartesian instruction uses 0xE0, writes destination, reads X and Y, and
requires a zero payload. The instruction size and section
encoding are unchanged. Source/target lists use the existing immutable pool.

Compound iterator execution advances the last Cartesian source fastest and
lockstep stops at the shortest source. Sources are captured by immutable value;
restarting a Cartesian inner iterator never reevaluates a script expression.
Entries reads Map keys in scalar order and yields key/value Maps for ordinary
Next, or their two components for component Next. Normal component output
decomposes Lists by position, Maps by sorted values and scalars into a first
component; absent components are Nothing. One normal Next preserves the whole
item. Cartesian/lockstep normal output yields a List of all source components.
Union/intersect/difference preserve the existing binary operator semantics
from left to right; Map results iterate values, and Dice order is preserved.

### Numeric arithmetic mode

> **Since: 0.4.0**

`Move`, `Add`, `Subtract`, `Multiply`, `Divide`, `Power`, `IntegerDivide`, `Modulo`,
`Remainder`, `Min`, `Max`, `Negate`, `Abs` and `Clamp` define the Modifiers flag `0x40` as
`Numeric`. With the bit clear their existing
overloaded behavior is unchanged. With the bit set every source operand must satisfy
`CheckNumeric`: Integer, Float (including quantities), Percentage, Boolean or Dice.
Otherwise the instruction writes a plain Nothing; numeric operands without a result give `#invalidMath`. Boolean is evaluated as integer 0/1;
Dice is evaluated as its exact Int64 roll sum, including zero for empty Dice.
These numeric views bypass collection overloads. Integer/Float and Percentage
retain their existing exact-integer, binary64, unit, percentage, overflow and
nonfinite-result rules. Text, tags, lists, maps, vectors and points are rejected.
Nothing propagates.
The payload is reserved zero
except for Clamp, whose low 16 bits hold its third source register; its upper
48 bits remain zero.
Destination/source aliasing is supported. This does not add a zero-unit exception.

`Move mode=Numeric` copies the numeric view: Number/Quantity/Percentage retain
their kind and unit, Boolean and Dice become an exact Int64 Number, and other
values produce Nothing. It never parses text. Source/destination may be identical.
Compilers lower numeric aggregates using this mode and use Numeric Move for the
first projected value. An invalid aggregate does not suppress later projections.
