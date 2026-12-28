<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Portable determinism semantics

> **Since: 0.1.0**

This document defines the language-neutral deterministic behavior that every
Game Event Script compiler and runtime port must reproduce. It complements
[Text semantics](Text.md), [Number semantics](Numbers.md), [Bytecode](../Bytecode.md), and
[Host runtime](../HostRuntime.md).

> **Since: 0.2.0 — monotonic-clock observations for delayed dispatch**

Determinism means that the same validated program, ordered inputs, host
configuration, initial random seed, observed monotonic-clock readings, and runtime limits produce the same visible
messages and values. Wall-clock time, thread scheduling, object identity,
platform hash iteration, and the non-seeded `Create()` random source are not
deterministic inputs. Delayed dispatch is reproducible when clock observations
and pump boundaries are reproduced; see [Host runtime](../HostRuntime.md#delayed-dispatch).

**Since: Unreleased:** the application's calls of [exported functions](../HostRuntime.md#function-calls), with their arguments and their places between
messages and frames, are ordered inputs as well. A call beside a paused handler depends on the instruction at which the frame ended.

This cross-implementation guarantee is subject to the explicitly permitted
numeric variation in [Number semantics](Numbers.md), including math-library
rounding and numeric text spellings. Numeric text output must be repeatable
within a fixed implementation and version, but may differ across ports as
defined by [numeric text output](Numbers.md#numeric-text-output-and-roundtrip).
Text operations still observe the actual spelling exactly. Consequently a
script that compares formatted numbers to fixed strings, uses them as keys,
or branches on their characters can also produce different subsequent results
across ports. The numeric roundtrip guarantee does not make those strings equal.

Native integration is part of the reproduction environment. Replaying a script
that calls application code requires equivalent callback results, failures and
host-visible effects, including observations of application-owned state. A fixed
random seed alone cannot reproduce different external state or native behavior.
External-value field reads must also obey the stability contract in the
[External-type API](../PublicApi.md#external-type-api).

## Compatibility and recompilation

For the same valid compiled Program, a newer runtime in the same major release
line from 1.0 onward must preserve the defined execution behavior, including the
PRNG algorithm, seed derivation and random sampling rules. This requires the same
ordered inputs, configuration, limits, observed clock readings, pump boundaries
and native integration behavior. The explicitly permitted numeric variation
above still applies. Binary acceptance is specified by
[Binary format](../BinaryFormat.md#release-and-format-compatibility).

Recompiling the same source with a different compiler version or optimization
configuration is a different case: random draw count and ordering need not be
preserved. The same seed can therefore produce different returned values, branches
and subsequent messages in the newly compiled Program. Random consumption itself
is not an optimizer-preserved side effect. Observable native calls and sends
remain protected by [source compatibility](../Language.md#source-compatibility-across-releases).

Executed opcode counts are likewise not a source-level compatibility promise.
Optimized code may pause at different frame boundaries or reach a safety limit
differently under the same numeric budget, affecting completion and which outputs
are produced before a stop. No artificial instructions are required to preserve
previous budget consumption. This exemption concerns recompilation; it does not
permit a runtime to reinterpret an existing instruction's specified budget cost.

In the absence of these influences, equivalent inputs and native behavior must
produce the same defined results and message ordering after compatible
recompilation, subject to the explicitly allowed numeric variation. For replay,
retain the compiled artifact as well as its reproduction inputs; source and seed
alone do not identify the execution. No compatibility guarantee spans a major
version change or the unsupported pre-1.0 binaries described in Binary format.

## Seeded random generator

`GesRandomGenerator.FromSeed(Int64)` is a portable seeded stream.
The signed seed is reinterpreted as its two's-complement `UInt64` bit pattern.
All operations in this section use wrapping unsigned 64-bit arithmetic.

The four-word xoshiro state is initialized by four consecutive SplitMix64
outputs. SplitMix64 adds `0x9E3779B97F4A7C15` before every output and applies:

```text
z = (z xor (z >> 30)) * 0xBF58476D1CE4E5B9
z = (z xor (z >> 27)) * 0x94D049BB133111EB
result = z xor (z >> 31)
```

The raw generator is xoshiro256**. For state words `s0..s3`, one output is:

```text
result = rotateLeft(s1 * 5, 7) * 9
t = s1 << 17
s2 = s2 xor s0
s3 = s3 xor s1
s1 = s1 xor s2
s0 = s0 xor s3
s2 = s2 xor t
s3 = rotateLeft(s3, 45)
```

Known raw `UInt64` outputs, in generation order:

| Seed | Outputs |
| ---: | --- |
| `0` | `99EC5F36CB75F2B4`, `BF6E1F784956452A`, `1A5F849D4933E6E0`, `6AA594F1262D2D2C`, `BBA5AD4A1F842E59`, `FFEF8375D9EBCACA`, `6C160DEED2F54C98`, `8920AD648FC30A3F` |
| `1` | `B3F2AF6D0FC710C5`, `853B559647364CEA`, `92F89756082A4514`, `642E1C7BC266A3A7`, `B27A48E29A233673`, `24C123126FFDA722`, `123004EF8DF510E6`, `61954DCC47B1E89D` |
| `-1` | `8F5520D52A7EAD08`, `C476A018CAA1802D`, `81DE31C0D260469E`, `BF658D7E065F3C2F`, `913593FDA1BCA32A`, `BB535E93941BA525`, `5ECDA415C3C6DFDE`, `C487398FC9DE9AE2` |
| `Int64.MinValue` | `D01BFA9B44A998C3`, `797C6B72FF690D62`, `4576AF98398380B1`, `E5CE401830AAA16C`, `A5EECCC1D5D5EE1A`, `CD43606B62171D67`, `4205C135C5E32535`, `6D11E27BBF34F857` |
| `Int64.MaxValue` | `0E1C2B4B82E8C0C5`, `19167A27A6E0D81B`, `7B5F1A55D35896BD`, `0D19F02BF9005C90`, `0EEE111B5F85ACA0`, `BB969C534267CF4F`, `BAEC81932902A56E`, `134E81D9C55B497C` |

Inclusive integer sampling first swaps reversed bounds. Equal bounds return that
value without consuming the stream. Otherwise it computes the inclusive span
modulo `2^64`. A zero span denotes the full `UInt64` range. For a non-zero span
`b`, sampling uses unbiased rejection:

```text
threshold = (0 - b) mod b
repeat raw = nextUInt64 until raw >= threshold
offset = raw mod b
result = minInclusive + offset
```

For seed `0`, eight samples from `[-100, 100]` are:
`16, -95, -9, -45, -76, 43, -62, -21`.

`NextFloat(firstBound, secondBound)` orders its two bounds and derives a unit
value from the upper 53 bits:

```text
unit = (nextUInt64 >> 11) * 2^-53
result = min + (max - min) * unit
```

The seeded unit value lies in `[0, 1)`, but the final binary64 multiplication
and addition can round the result to the upper bound. Consequently the public
method is not named `NextInclusiveFloat` and callers must not infer the source
interval from the possible rounded result values.

Reversed bounds are swapped. Equal bounds return the first bound without
consuming the stream; this also preserves the first bound's signed-zero bit.
A NaN bound returns NaN without consuming the stream. These no-consumption
rules apply to seeded generators and to the `FromSequence` test adapter.

For seed `0`, the first five `NextFloat(0, 1)` result bit patterns are
`3FE33D8BE6D96EBE`, `3FE7EDC3EF092AC8`, `3FBA5F849D4933E0`,
`3FDAA9653C498B4A`, and `3FE774B5A943F085`.

For seed `0`, `NextFloat(1, 1.0000000000000002)` produces the upper-bound
bit pattern `3FF0000000000001` through binary64 rounding even though the unit
sample is less than one.

`Create()` intentionally chooses a non-deterministic seed and therefore has no
cross-platform output contract. `FromSequence` is a test adapter: supplied
values are copied, consumed in order, and clamped to requested non-collapsed
bounds. After exhaustion it continues with its private generator. The public
standalone factory and the seedless host default seed that fallback from the
platform entropy source. Host configuration may provide an explicit fallback
seed; Markdown conformance uses seed `0`, so an exhausted test sequence remains
portable and reproducible.

The portable core has three platform-specific default services: entropy acquisition,
a monotonic clock and a wall clock. Each language port supplies native implementations. Default
entropy never participates in the deterministic contract; Conformance cases pin
an explicit seed, fixed entropy bytes, or a sequence with a deterministic fallback
seed. Time-dependent execution additionally requires identical observed clock
readings, of both clocks, and pump calls for reproduction. Conformance supplies controlled clocks.
The clock and delayed-delivery contract is owned by [HostRuntime](../HostRuntime.md), the wall clock by
[HostRuntime](../HostRuntime.md#wall-clock).

A host never accepts or retains an externally owned mutable generator. Its
builder accepts a seed, entropy bytes, or immutable sequence values and
constructs a private generator for every built host. Two hosts built from one
builder therefore have independent state even when their initial streams are
identical. Every function the application prepares has a stream of its own, derived as
[Host runtime](../HostRuntime.md#random-of-a-function) defines (*Since: Unreleased*); its calls draw nothing from the stream of the host.

### Entropy-to-seed mixing

`SeedFromEntropy` folds a non-empty byte span into a signed 64-bit seed. The
fold is deterministic and endian-neutral: identical input bytes yield an
identical seed on every platform, so a captured entropy blob reproduces a run
across ports. Empty input is rejected. `FromEntropy(bytes)` is exactly
`FromSeed(SeedFromEntropy(bytes))`, and the same seed may configure several
generators or hosts.

Let `mix(x)` be one SplitMix64 step over an unsigned 64-bit `x`: first
`z = x + 0x9E3779B97F4A7C15`, then `z = (z XOR (z >> 30)) * 0xBF58476D1CE4E5B9`,
then `z = (z XOR (z >> 27)) * 0x94D049BB133111EB`, then `z = z XOR (z >> 31)`;
every operation wraps modulo 2^64. Starting from `state = 0x9E3779B97F4A7C15`,
for each entropy byte `b` in order set `state = mix(state XOR b)`. The signed
reinterpretation of the final `state` is the seed.

| Input bytes (hex) | `SeedFromEntropy` (unsigned 64-bit) |
| --- | --- |
| `00` | `0x6E789E6AA1B965F4` |
| `0102030405060708` | `0x1173D7AFB02D3CEC` |
| `47616D654576656E74536372697074` | `0x22BBD271B02CF303` |
| `FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF` | `0xF2AAB36F77725D29` |

## Seeded random scopes

`random with seed` requires the seed to be statically known as a unitless exact
integer or explicitly converted with `as :Number`. A runtime seed value creates
a newly seeded stream only when it is a unitless exact integer in the signed
64-bit range.

Every seeded-random construct first snapshots the complete active random state.
If the runtime seed is valid, the active state is reset from that seed. If it is
invalid, fractional, unit-bearing, or `nothing`, the active state remains an
identical copy of its parent state and no diagnostic is reported. The body may
consume any number of values from that copied state. Leaving the construct
always restores the saved parent state exactly, so an invalid scoped seed can
never advance or otherwise perturb its parent stream.

Scopes may nest and the same snapshot/restore rule applies at every level. The
random-state stack belongs to the host generator rather than the VM, allowing
extensions to observe and explicitly create scopes on the same active stream.
The host marks every native and script handler boundary, and every extension
call adds a nested marker. Handler cleanup unwinds outstanding snapshots if a
runtime limit or diagnostic prevents normal execution of a matching `RandomPop`.
Script handler markers persist across frame pauses and are independent of the
thread that executes a later frame.

`MaxRandomScopeDepth` limits simultaneously active regular scopes. The limit is
exact: an implementation reserves one additional state exclusively as an
overpush gate. The first rejected push saves the last valid stream in that gate,
latches the runtime-limit fault, and makes all subsequent random work disposable
until boundary release. Additional rejected pushes and their pops only maintain
a suppressed nesting count and cannot touch valid parent states. Emit and
Publish are rejected while the gate is active. Bytecode stops immediately;
atomic native and extension callbacks are checked when they return. No exception
is required or observable. Boundary release restores the valid stream, and the
host remains usable for later handlers and messages.

## Equality

The script operators `=` and `<>` use script equality:

- If either operand is `nothing`, the result is `nothing`, the failure of an operand included ([Failures](#failures)).
- Boolean, integer, float, percentage, and dice values have a numeric view.
  Different numeric kinds compare through that view, quantities require the
  same unit, and binary64 comparison follows [Number semantics](Numbers.md).
  Top-level dice compare by the sum of their rolls.
- Text and tag are distinct kinds. Equal character content does not make a text
  equal to a tag.
- All other present cross-kind pairs are unequal. In particular, a map is not
  equal to a record, and records with different declared types are unequal.
- Bytes require the same bytes in the same order.
- Vector and point require the same kind and unit. Handlers require the same
  signature. Series require the same signature and offset. Ranges require the
  same representation and bounds/step. Type values require the same canonical
  text, handler sets the same signatures in the same order (*Since: 0.7.0*).
- Date and time values require the same kind and count, Durations the same months, days and
  milliseconds (*Since: 0.7.0*; [Time](Time.md#comparison)).
- A `:Box`, `:Poly` or `:Disc` equals one of the same kind and unit with exactly the same corners, points, or centre and radius
  (*Since: Unreleased*). Any other external value equals none.
- Lists, maps, records, and message arguments use structural value equality for
  their nested values. Structural equality requires the same value kind and
  unit; it does not apply top-level numeric coercion or the two-ULP tolerance.
  Thus `10 = 1000%` and two dice with the same sum can be true at top level,
  while `[10] = [1000%]` and lists containing different roll sequences are
  false.

Structural value equality is also used by membership, distinct, grouping keys,
set-like collection operators, public value equality, and message argument
equality. Finite Binary64 values compare exactly there; positive and negative
zero are equal, equal-signed infinities are equal, and internal NaN values are
never exposed as ordinary script values. An external value other than a shape is structurally equal only to itself.

### Failures

> **Since: Unreleased**

The reason and the details of a [failure](../Language.md#failures) take part in no comparison and no order. Structural
equality, membership, distinct, grouping, set-like operators, Map values, message argument equality, public value equality
and hashing take a failure as `nothing`, equal to a plain one and to every other failure, and it has the rank of `nothing` below.
An operation that keeps one of several equal values keeps the first, with its reason.

Which failure an operation gives is as defined as any other result: of several operands it is the first in source order,
of the elements of a List the one with the lowest position, and inside a written value the first in canonical order:
elements by position, Map keys and Record fields by [text order](#text-order).

## Ordering and stable sorting

### Text order

> **Since: 0.7.0 — one text order everywhere**

Every order of text in GES is *scalar order*: ascending lexicographic order of
the Unicode scalar values, a text that is a prefix of another first. This is
the rule for text values and map keys, and equally for every order of text
that a format, generated code or a tool defines: store entries by id, store
documents and exports, network items and eviction, schema canonical forms and
hashes, generation layouts, generated file names, compiled Program sections,
and the paths, variables and state of the build tool. Scalar order is the order
of the canonical UTF-8 bytes. It differs from the order of UTF-16 code units
only where a scalar above U+FFFF meets one in U+E000..U+FFFF at the first
difference: U+FF01 orders before U+1F600. Names of the GES
identifier grammars are ASCII, so their order is the same under either rule.
Equality of text stays exact scalar-sequence equality. An implementation may
compare UTF-16 code units and lift the first differing pair when both are
surrogates or in U+E000..U+FFFF; a lookup key with an unpaired surrogate, which
no valid text contains, orders consistently but otherwise unspecified.

### Values

Text and map-key order is [scalar order](#text-order) as defined by
[Text semantics](Text.md). Maps and map-backed records expose keys, values,
entries, iteration, `first`, and `last` in ascending key order, independent of
insertion order or hash-table behavior. Duplicate map construction keys use
last-entry-wins before the final key sort.

`:sort` and `:order by` are stable in both ascending and descending direction.
Items whose comparison keys are equal retain source order. Implementations may
use any sorting algorithm only if it preserves this observable rule.

Comparable numeric values require compatible units. Text and tags use
[scalar order](#text-order). Boolean values order `false` before `true`; vector and point
values use lexicographic `x`, then `y`, then `z` order when their kinds and units
are compatible. Incompatible units or an invalid comparison make the sort
result `nothing`. If both operands have numeric views, numeric comparison takes
precedence over kind rank; this includes booleans and dice sums. Otherwise the
portable heterogeneous rank is:

| Rank | Kinds |
| ---: | --- |
| 1 | integer, float, percentage |
| 2 | text |
| 3 | tag |
| 4 | vector |
| 5 | point |
| 6 | boolean when the other value is not numeric-capable |
| 8 | range, series, custom record, and otherwise unranked supported values |
| 9 | message |
| 10 | handler |
| 11 | list |
| 12 | map |
| 13 | dice when the other value is not numeric-capable |
| 14 | bytes |
| 15 | instant, date-time, date, time, year-week, year-month, duration (*Since: 0.7.0*) |

There is intentionally no rank 7 in the V1 contract. When same-rank supported
values have no finer ordering, their comparison is equal and stable source
order is retained. Bytes order lexicographically by unsigned byte, and a
shorter prefix comes first. **Since: 0.7.0:** handles take rank 8 and order
among themselves by the [handle key order](../Language.md#handles).
**Since: 0.7.0:** [type values](../Language.md#type-values) and
[handler sets](../Language.md#handler-sets) take rank 8 and order among themselves by their
canonical text in Unicode scalar order.

#### Date and time values

> **Since: 0.7.0**

All seven [date and time](Time.md) kinds take rank 15 in `:sort`, `:order by`, `:take highest`, `:take lowest`, `:drop
highest` and `:drop lowest`. Within the rank they order by kind, in the order Instant, DateTime, Date, Time, YearWeek,
YearMonth, Duration, and then by count. Durations order by months, then days, then milliseconds. That is a total order,
and it agrees with the script [comparison](Time.md#comparison) wherever that compares. `[:min]` and `[:max]` use this
order too, while `[:sum]` and `[:average]` of these values give `nothing`. Structural equality and hashing use the kind and every part.
These values are no map keys: `group by` keys them by their `as :Text` form.

### Highest/lowest slicing

`:take highest`, `:take lowest`, `:drop highest`, and `:drop lowest` use the
same selection order for direct collections and iterator pipelines. This order
is distinct from the sort order above. If both values have numeric views,
compare units first in ascending UnitId order (`none`, degrees, meters,
seconds, then the further units by their [UnitId](../Bytecode.md#modifiers)),
then numeric values;
Boolean and Dice participate through their numeric views. Otherwise use:

| Rank | Kinds |
| ---: | --- |
| 0 | nothing |
| 1 | numeric-capable values and tags |
| 2 | text |
| 4 | vector |
| 5 | point |
| 7 | series |
| 8 | range, then type values, then handler sets |
| 9 | message |
| 10 | handler |
| 11 | list |
| 12 | map and custom record/external values |
| 14 | bytes |

Within rank 1, a Tag follows Boolean, Number and Percentage but precedes Dice;
numeric-to-numeric comparison still takes precedence. Within rank 12, a Map
precedes a custom value. Text/Tag pairs of the same kind compare by Unicode
scalars; vectors/points of the same kind compare units first, then coordinates
lexicographically; Bytes compare as in the sort order; type values and handler sets compare by their
canonical text in Unicode scalar order (*Since: 0.7.0*). Other same-rank pairs have no finer ordering.

Equal candidates retain source order. `take highest/lowest` selects successive
extrema in that stable order; `drop highest/lowest` removes those candidates and
retains the original order of the remaining values. Dice results retain their
canonical descending roll representation.

## Iteration and ranges

Iteration order is never inherited from a platform hash container:

- lists retain list order;
- dice retain their stored roll order;
- bytes yield their bytes in order as Int64 numbers;
- text and tags yield Unicode scalars in text order;
- vector and point yield `x`, `y`, then `z`;
- maps and records yield values in ascending key order;
- transformed iterators retain source order unless an explicit ordering or
  random operation changes it.

Ranges are inclusive. A zero step or a step whose direction cannot reach the
end produces an empty range. Integer range length and term calculation must use
overflow-safe unsigned-distance arithmetic; reaching `Int64.MaxValue` or
`Int64.MinValue` must never wrap into additional items. A range iterator emits
exactly its precomputed length and does not decide termination by incrementing
past the final value.

Floating ranges require finite bounds and a finite non-zero step. Their length
is computed with Binary64 operations as
`floor(distance / abs(step)) + 1`, saturated to `Int64.MaxValue`, after the same
direction checks. Iterators emit exactly that precomputed count. This also
prevents an infinite iterator when `current + step == current` at large
magnitudes. Host runtime limits may reject a valid but excessive range before
iteration.

For a floating range, every element is computed from its zero-based index `i`:
convert `i` to Binary64, multiply by `step`, then add `from`. Conversion,
multiplication, and addition each round to nearest, ties to even. Multiplication
and addition are separate operations; neither repeated addition nor a fused
multiply-add defines the sequence. If rounding places the result beyond `to`
in the step direction, clamp it to `to`. The precomputed count remains
authoritative, so every in-range index has an element even at a rounded endpoint.
Different indexes may produce the same value at large magnitudes.

Index access, iteration, materialization, and collection operations on a given
floating range use this same sequence, with ordinary numeric canonicalization.
Selectors that keep a range, such as `:take first`, `:drop last`, `:take highest`,
`:reverse` or `:sort`, give exactly the items the same selector gives for the
materialized List. Their result stays a range only when that range generates
exactly these items: a prefix that keeps `from` and `step` needs only the same
item count, and any other slice or reversal additionally requires that every
term of the source is exact, that is `from` and `step` are integer multiples of
a common power of two, every term stays below 2^53 of those units, and the last
term does not pass `to`. Otherwise the selected items materialize as a List,
which obeys MaxRangeItems like the List cast.
Membership is exact: a unitless Number is contained if and only if its value
equals an element at one of the precomputed indexes. A nearby Binary64 value,
a Quantity, a Percentage, and an Int64 value that only rounds to an element on
conversion to Binary64 do not match. No tolerance or exactly integral division
quotient defines membership. Empty ranges contain no values.

Indexing remains one-based. Index zero, negative indexes, and indexes greater
than the finite item count yield `nothing`. Empty iterator terminals return
`nothing`, except boolean quantifiers: `any` is false and `all` is true for an
empty source.

## Host dispatch order

The host captures an immutable subscription snapshot when a logical message is
enqueued. Every captured handler for that message completes before the next
logical message starts. Matching handlers run by descending priority, then by
ascending registration order. Script handlers are registered in program bind
order when `Load` runs; equally prioritized programs therefore follow host load
order. Native subscriptions participate in the same ordering and have no
special script/native precedence.

Detach, unsubscribe, load, or subscribe during dispatch affects only messages
whose snapshots are captured afterward. These rules are independent of frame
budgeting and asynchronous adapters around the synchronous portable host.

> **Since: 0.2.0 — integral Range normalization**

Integral Range normalization follows [Language](../Language.md#range): endpoints and
step exactly representable as Int64 select integer terms before the binary64 rule
is considered, including ranges constructed through host APIs.
