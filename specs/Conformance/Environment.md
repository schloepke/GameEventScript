<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Conformance environment specification

This document defines the small, deterministic set of extensions and external types used by portable
Conformance Markdown cases. It is test infrastructure, not an extension bundle
that a product Host must install. Every language port advertising the relevant
capability must provide equivalent definitions and behavior to its conformance
runner without Reflection or arbitrary code embedded in a test document.

## Declarations for the compiler

> **Since: Unreleased**

`conformance/fixtures/Environment/environment.gess` declares the external types and extensions of this document in the
[module](../Schemas.md#schema-modules) `conformance.environment`. The compiler gets

- for a case without `handles`, `schemas`, `imports` and `open`: the set of this one source, everything open, and the
  [standard imports](../Language.md#imports-of-the-host) `conformance.environment`, `ges.geometry` and `ges.host`;
- for a case with `handles`: the set of its schemas, everything open, and as standard imports every handle type of it, `ges.geometry` and `ges.host`;
- for a case with `schemas`, `imports` or `open`: just what these say ([import setup](MarkdownFormat.md#import-setup)).

An adapter adds no other declaration. The file and the registry of an adapter agree, except that

- the declarations know no variable number of arguments and leave out `:math.max`; the union `:Environment_Value` stands there for every value;
- the declarations under the comment that says so have no registered extension, so that cases can call an extension the compiler knows and the
  registry does not, or that a case registers itself.

## Extension operations

The fixed V1 extension registry contains:

| Reference | Arguments | Result |
| --- | --- | --- |
| `:math.floor _` | one numeric value | Binary64 floor with the input unit; otherwise `nothing` |
| `:math.max _...` | one or more unlabeled numeric values | maximum as Binary64; no values produce `nothing` |
| `:nav.shortestTurn from: _ to: _` | two numeric angles | `((to - from + 540) mod 360) - 180` in degrees |
| `value is :nav.isNorth` / `:nav.isNorth value` | one numeric angle | true when the angle wrapped to `[0,360)` is at most 45 or at least 315 |
| `:test.vectorSum _` | one vector | `x + y + z` as Binary64 with the vector unit; otherwise `nothing` |
| `:test.failing(_, _)` | a Text and a value | a [failure](../Language.md#failures) with the Text as its tag and the value, a Map, a Record or `nothing`, as its details |
| `:test.nested.echo _`, `` :test.`if`.`empty` _ ``, `:test.length.distance _`, `:count.echo _`, `:zip.echo _`, `:split.echo _`, `:shuffle.nested.echo _` | exactly one value | as `:test.echo` |
| `:test.nested.deep.truth()` | no values | as `:test.truth()` |
| `:nav.core.shortestTurn from: _ to: _` | two numeric angles | as `:nav.shortestTurn` |
| `value is :nav.core.isNorth` / `value is :count.isNorth` | one numeric angle | as `:nav.isNorth` |
| `:test.toJson _` | exactly one value | invokes the product value-envelope writer; stable codec failures become declared faults with the same code |
| `:test.fromJson _` | exactly one Text value | invokes the product value-envelope reader; non-Text yields Nothing and stable codec failures become declared faults |
| `:test.echo _` | exactly one value | the same value and value kind without conversion; otherwise `nothing` |
| `:test.notify _` | exactly one value | emits `Effect(value: _)` locally and returns the same value without conversion |
| `:test.truth()` | no values | `true` |
| `:test.fail()` | no values | throws an unanticipated native failure for short-circuit and diagnostic tests |
| `:test.declaredFault()` | no values | deliberately reports a defined runtime fault with stable code `test.declaredFault` |
| `:test.failWithRandomScope()` | no values | opens a random scope with seed `7`, draws one inclusive integer from `1` to `100`, then throws an unanticipated native failure without closing the scope |
| `:test.declaredFaultWithRandomScope()` | no values | opens the same scope and draws as `test.failWithRandomScope`, then deliberately reports `test.declaredFault` without closing the scope |

Names, labels and arity are exact. References the registry does not have do not link. Integer
inputs accepted through numeric access follow the ordinary runtime numeric
conversion contract. `test.fail` exists only to prove that an expression was or
was not evaluated, or that an unanticipated extension exception is reported with
the stable `runtime.extensionCallFailed` code; its platform exception text is
nonnormative. `test.declaredFault` proves that a deliberately reported extension
fault keeps its own stable code and phase instead of that generic code.
The variants with an open random scope verify that boundary cleanup preserves
the original diagnostic and restores the parent random stream.

## External type `Aim`

`Aim` has this constructor:

```text
Aim(bearing: Float<Degree>, range: Float<Meter>,
    steps: Float<Meter>, direction: Vector<Meter>)
```

Its fields, in declaration order, are:

```text
bearing: Float<Degree>
range: Float<Meter>
steps: Float<Meter>
direction: Vector<Meter>
checksum: Float<UnitNone>
```

The runtime constructor retains the four converted arguments and sets
`checksum` to the Binary64 representation of the Int64 truncation of
`bearing + range + steps`. Field lookup by any other name returns no value.
The runtime value exposes only `IGesExternalValue`; the portable
case must not depend on a language-specific backing object.

## External type `ReadProbe`

The environment also declares `ReadProbe(failOther: Boolean)` with
fields `failOther: Boolean`, `count: Float<UnitNone>` and `other: Float<UnitNone>` in
that order, so a case can observe which getters run. `failOther` retains the
constructor input. Every read of `count` returns one more than the read before it,
starting at 1. Reading `other` raises an unanticipated platform failure when
`failOther` is true and otherwise returns 0.

## External type `NumberProbe`

> **Since: 0.5.0**

The environment also declares `NumberProbe(value: Float<UnitNone>)` with fields
`value: Float<UnitNone>` and `stored: Float<UnitNone>` in that order. `value` retains the converted
constructor input; `stored` returns the Integer quantity `3m`, so a case can observe that a Number
declaration without a unit keeps a Quantity's unit and makes the value binary64.

## External type `CallbackProbe`

The environment also declares
`CallbackProbe(failure: Text, context: Text)` with fields `failure: Text`,
`context: Text`, and `value: Float<UnitNone>` in that order. The first two fields
retain the constructor inputs. The fixture provides controlled callback failures
for the portable diagnostic contract.

| `failure` | Behavior |
| --- | --- |
| `constructorUnexpected` | Construction raises an unanticipated platform failure. |
| `constructorDeclared` | Construction reports the deliberate diagnostic below with symbol `CallbackProbe`. |
| `fieldUnexpected` | Construction succeeds; reading `value` raises an unanticipated platform failure. |
| `fieldDeclared` | Construction succeeds; reading `value` reports the deliberate diagnostic below with symbol `CallbackProbe.value`. |

Deliberate diagnostics have phase `runtime` and code `test.callbackFault`.
`context` controls the context supplied by the fixture before Host/VM enrichment:

| `context` | `programName` | `handlerName` |
| --- | --- | --- |
| `none` | absent | absent |
| `program` | `reported.program` | absent |
| `handler` | absent | `Reported()` |
| `both` | `reported.program` | `Reported()` |

Unexpected failures supply no diagnostic context of their own. Unknown `failure`
or `context` values make construction return `nothing`; unknown field names return
no value. Exception types and technical details are platform-specific and must
not decide these cases. Each port implements its own failure transport; C# uses
`GesExtensionFaultException` or the trusted fatal-runtime base when
supplying explicit context. No Reflection or host-bound CLR object is required.

## External type `SpatialProbe`

The environment declares `SpatialProbe(vector: Vector, point: Point)` with
four fields, in order: `vector: Vector`, `point: Point`, `storedVector: Vector`,
and `storedPoint: Point`. None of these declarations or constructor parameters
specifies a unit constraint. The constructor retains the converted arguments
as `vector` and `point`. Independently of those arguments, `storedVector` returns
`:Vector(1m, 2m, 3m)` and `storedPoint` returns `:Point(4s, 5s, 6s)`.
Unknown field names return no value. Direct field access and Map materialization
must preserve the units as required by the external-type API contract.

## External type `OptionalProbe`

The environment declares
`OptionalProbe(mount: Tag, label: Text, armed: Boolean, share: Percentage, power: Float<Watt>)`
with six fields, in order: the five constructor parameters with the same
declarations, followed by `stall: Tag`. The constructor retains the converted
arguments as the first five fields. Independently of those arguments, `stall`
returns the value Nothing rather than no value. Unknown field names return no
value. The fixture covers how declared types treat Nothing and Tag values.

## External type `DeclaredProbe`

The environment declares `DeclaredProbe(name: Text)` with seven fields, in
order: `name: Text`, `power: Float<Watt>`, `heading: Vector<Meter>`,
`ratio: Percentage`, `label: Text`, `kind: Tag` and `ready: Boolean`. The
constructor retains the converted argument as `name`. The other fields return
values that differ from their declarations: the integer `3`, `:Vector(1s, 2s, 3s)`,
the Number `0.5`, the Tag `#gun`, the Text `'turret'` and the integer `1`.
Unknown field names return no value. The fixture covers how field reads follow
their declared types.

## Geometry library

> **Since: 0.5.0**

The host of every case includes the standard [geometry library](../PublicApi.md#geometry-library): its registries resolve the
constructors of `:Box`, `:Poly` and `:Disc` and the functions `:geometry.*` in front of the fixture registries. The compiler knows
them by the import of `ges.geometry`, which cases with an import setup write themselves.

## Declarative Host environment

Native handlers, publish sinks and Host lifecycle actions use the closed forms
specified in [Markdown format](MarkdownFormat.md). A runner must not resolve a class name,
method name, script fragment, assembly, reflection target or platform callback
from test metadata. Adding another portable operation requires a named,
versioned addition to this document and matching conformance coverage.
