---
formatVersion: 1
suiteId: compile.external-types
title: "External types from schemas"
kind: compileError
level: atomic
categories: [conformance, compiler]
tags: [external-types, imports, schemas]
requires:
  core: [external-types]
---

# External types from schemas

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify that an [import](../../../specs/Language.md#imports) brings the [external types](../../../specs/Schemas.md#external-types) of schemas and of the
[modules that GES ships](../../../specs/Schemas.md#modules-of-ges) into a compilation, and what the compiler then knows about them.

---

## Test: a type brings what its fields and constructors reach

`:Route` brings `:Waypoint` and the schema `:Mark`: a predicate may be a field that is known to be a Boolean. A field with several alternatives is not known, `:Depot` is not reached, and a type brings no handle type.

### Case description

```yaml
gesBlock: case
id: type-reaches
sources:
  - name: type-reaches.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
```

### Source code under test

```ges
module main
import :Route
predicate routeOpen(route as :Route) be route.open
predicate pointOpen(point as :Waypoint) be point.open
predicate shown(mark as :Mark) be mark.shown
predicate either(route as :Route) be route.either
predicate long(route as :Route) be route.length
predicate full(depot as :Depot) be depot.full
predicate placeShown(place as @Place) be place.shown
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "either", "line": 6, "column": 38}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "long", "line": 7, "column": 36}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Depot", "line": 8, "column": 16}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "full", "line": 8, "column": 36}
  - {"phase": "validate", "code": "validate.unknownHandleType", "symbol": "@Place", "line": 9, "column": 22}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "placeShown", "line": 9, "column": 42}
```

---

## Test: a type of a named module

`from` limits the search to one module.

### Case description

```yaml
gesBlock: case
id: type-from-module
sources:
  - name: type-from-module.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
```

### Source code under test

```ges
module main
import :Route from game.navigation
predicate routeOpen(route as :Route) be route.open
predicate pointOpen(point as :Waypoint) be point.open
predicate shown(mark as :Mark) be mark.shown
predicate either(route as :Route) be route.either
predicate long(route as :Route) be route.length
predicate full(depot as :Depot) be depot.full
predicate placeShown(place as @Place) be place.shown
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "either", "line": 6, "column": 38}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "long", "line": 7, "column": 36}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Depot", "line": 8, "column": 16}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "full", "line": 8, "column": 36}
  - {"phase": "validate", "code": "validate.unknownHandleType", "symbol": "@Place", "line": 9, "column": 22}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "placeShown", "line": 9, "column": 42}
```

---

## Test: a module brings its external types

The module also brings `:Depot` and `@Place`.

### Case description

```yaml
gesBlock: case
id: module
sources:
  - name: module.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
```

### Source code under test

```ges
module main
import game.navigation
predicate routeOpen(route as :Route) be route.open
predicate pointOpen(point as :Waypoint) be point.open
predicate shown(mark as :Mark) be mark.shown
predicate either(route as :Route) be route.either
predicate long(route as :Route) be route.length
predicate full(depot as :Depot) be depot.full
predicate placeShown(place as @Place) be place.shown
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "either", "line": 6, "column": 38}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "long", "line": 7, "column": 36}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "placeShown", "line": 9, "column": 42}
```

---

## Test: an extension namespace brings no types

`:routes` names `:Waypoint` and `:Route` in its signatures, but a script imports the types it names.

### Case description

```yaml
gesBlock: case
id: namespace
sources:
  - name: namespace.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
```

### Source code under test

```ges
module main
import :routes
predicate routeOpen(route as :Route) be route.open
predicate pointOpen(point as :Waypoint) be point.open
predicate shown(mark as :Mark) be mark.shown
predicate either(route as :Route) be route.either
predicate long(route as :Route) be route.length
predicate full(depot as :Depot) be depot.full
predicate placeShown(place as @Place) be place.shown
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Route", "line": 3, "column": 21}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "routeOpen", "line": 3, "column": 41}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Waypoint", "line": 4, "column": 21}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "pointOpen", "line": 4, "column": 44}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Mark", "line": 5, "column": 17}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "shown", "line": 5, "column": 35}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Route", "line": 6, "column": 18}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "either", "line": 6, "column": 38}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Route", "line": 7, "column": 16}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "long", "line": 7, "column": 36}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Depot", "line": 8, "column": 16}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "full", "line": 8, "column": 36}
  - {"phase": "validate", "code": "validate.unknownHandleType", "symbol": "@Place", "line": 9, "column": 22}
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "placeShown", "line": 9, "column": 42}
```

---

## Test: external types that are not open

A closed type is as unknown as one that does not exist, also in the list.

### Case description

```yaml
gesBlock: case
id: closed
sources:
  - name: closed.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
open: [":Depot"]
```

### Source code under test

```ges
module main
import :Route, :Waypoint, :Depot, :Nowhere
on Go(route as :Route, depot as :Depot) { emit Out(a: :Route(stops: []), b: route is :Waypoint) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.importNotOpen", "symbol": ":Route", "line": 2, "column": 8}
  - {"phase": "validate", "code": "validate.importNotOpen", "symbol": ":Waypoint", "line": 2, "column": 16}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": ":Nowhere", "line": 2, "column": 35}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Route", "line": 3, "column": 7}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Route", "line": 3, "column": 55}
```

---

## Test: constructors of an imported type

`:Route` has `(stops)` and `(length, goal)`, `:Waypoint` none. The order of arguments is free.

### Case description

```yaml
gesBlock: case
id: constructors
sources:
  - name: constructors.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
```

### Source code under test

```ges
module main
import game.navigation
record :Trip as { route: :Route default :Route(stop: 1), other: :Route default :Route(stops: []) }
on Go(p) {
  let good be [:Route(stops: p), :Route(goal: p, length: 1m), :Route(length: 1m, goal: p)]
  let bad be [:Route(), :Route(length: 1m), :Route(stops: p, goal: p), :Route(p), :Route(stops: p, stops: p)]
  let point be :Waypoint(at: p)
  let built be asm { CreateExternalType built, :Route(goal: p) }
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.duplicatePublishArgument", "symbol": "Route", "line": 6, "column": 100}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Route", "line": 3, "column": 41}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Route", "line": 6, "column": 15}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Route", "line": 6, "column": 25}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Route", "line": 6, "column": 45}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Route", "line": 6, "column": 72}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Waypoint", "line": 7, "column": 16}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Route", "line": 8, "column": 48}
```

---

## Test: a record with the name of an imported type

The record is reported, as beside a schema type.

### Case description

```yaml
gesBlock: case
id: record-clash
sources:
  - name: record-clash.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
```

### Source code under test

```ges
module main
import :Route
record :Waypoint as { at: :Point }
record :Depot as { stock: :Number }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.duplicateType", "symbol": "Waypoint", "line": 3, "column": 1}
```

---

## Test: the Program with an import of the type

Only the type names and the labels of the used constructor enter the Program.

### Case description

```yaml
gesBlock: case
id: bytes-type
kind: bytecodeSnapshot
sources:
  - name: bytes-type.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
compile: {debugInfo: []}
```

### Source code under test

```ges
module main
import :Route
on Go(p, q as :Route) {
  let route be :Route(goal: p, length: 2m)
  emit Out(route: route, same: q is :Route, cast: p as :Waypoint, length: q.length, mark: q.goal)
}
record :Trip as { route: :Route, mark: :Mark }
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_p:				.text "p"
T_q:				.text "q"
T_Go:				.text "Go"
T_route:			.text "route"
T_mark:				.text "mark"
T_Trip:				.text "Trip"
T_same:				.text "same"
T_cast:				.text "cast"
T_length:			.text "length"
T_Out:				.text "Out"
T_goal:				.text "goal"
T_Route:			.text "Route"
T_Waypoint:			.text "Waypoint"
T_Mark:				.text "Mark"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1]
U16_1:				.u16 []
Keys_2:				.texts [T_route, T_mark] // "route", "mark"
U16_3:				.u16 [3, 6, 7, 8, 4]
Names_4:			.texts [T_goal, T_length] // "goal", "length"
Args_5:				.registers [r2, r3, r4, r5, r6]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_p, T_q] entry=Go // "Go(p, q)"
Record_Trip:		.bind Record id=0 name=T_Trip args=[T_route, T_mark] entry=record_Trip // "Trip(route, mark)"
Outbound_Out:		.bind OutboundMessage id=0 name=T_Out args=[T_route, T_same, T_cast, T_length, T_mark] // "Out(route, same, cast, length, mark)"
ExternalType_Route:	.bind ExternalType id=0 name=T_Route args=[T_goal, T_length] // "Route(goal, length)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(p, q)
					RegisterLocals #5
					CastCustom r1, r1, T_Route // "Route"
					StageRegister r0
					StageInteger #2, unit:meter
					CreateExternalType r2, ExternalType_Route, Names_4 // "Route(goal, length)", "goal", "length"
					CheckCustomType r3, r1, T_Route // "Route"
					CastCustom r4, r0, T_Waypoint // "Waypoint"
					MemberAccess r5, T_length, r1 // "length"
					MemberAccess r6, T_goal, r1 // "goal"
					EmitMessage Outbound_Out, Args_5 // "Out(route, same, cast, length, mark)"
					ReturnVoid

record_Trip:		 // record Trip(route, mark)
					RegisterLocals #2
					CastCustom r0, r0, T_Route // "Route"
					CastCustom r1, r1, T_Mark // "Mark"
					StageRegister r0
					StageRegister r1
					CreateMap r2, Keys_2 // "route", "mark"
					CreateRecordValue r3, r2, T_Trip // "Trip"
					ReturnValue r3

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: the same Program with an import of the module

The Program is the one of the case before.

### Case description

```yaml
gesBlock: case
id: bytes-module
kind: bytecodeSnapshot
sources:
  - name: bytes-module.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
compile: {debugInfo: []}
```

### Source code under test

```ges
module main
import game.navigation
on Go(p, q as :Route) {
  let route be :Route(goal: p, length: 2m)
  emit Out(route: route, same: q is :Route, cast: p as :Waypoint, length: q.length, mark: q.goal)
}
record :Trip as { route: :Route, mark: :Mark }
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_p:				.text "p"
T_q:				.text "q"
T_Go:				.text "Go"
T_route:			.text "route"
T_mark:				.text "mark"
T_Trip:				.text "Trip"
T_same:				.text "same"
T_cast:				.text "cast"
T_length:			.text "length"
T_Out:				.text "Out"
T_goal:				.text "goal"
T_Route:			.text "Route"
T_Waypoint:			.text "Waypoint"
T_Mark:				.text "Mark"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1]
U16_1:				.u16 []
Keys_2:				.texts [T_route, T_mark] // "route", "mark"
U16_3:				.u16 [3, 6, 7, 8, 4]
Names_4:			.texts [T_goal, T_length] // "goal", "length"
Args_5:				.registers [r2, r3, r4, r5, r6]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_p, T_q] entry=Go // "Go(p, q)"
Record_Trip:		.bind Record id=0 name=T_Trip args=[T_route, T_mark] entry=record_Trip // "Trip(route, mark)"
Outbound_Out:		.bind OutboundMessage id=0 name=T_Out args=[T_route, T_same, T_cast, T_length, T_mark] // "Out(route, same, cast, length, mark)"
ExternalType_Route:	.bind ExternalType id=0 name=T_Route args=[T_goal, T_length] // "Route(goal, length)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(p, q)
					RegisterLocals #5
					CastCustom r1, r1, T_Route // "Route"
					StageRegister r0
					StageInteger #2, unit:meter
					CreateExternalType r2, ExternalType_Route, Names_4 // "Route(goal, length)", "goal", "length"
					CheckCustomType r3, r1, T_Route // "Route"
					CastCustom r4, r0, T_Waypoint // "Waypoint"
					MemberAccess r5, T_length, r1 // "length"
					MemberAccess r6, T_goal, r1 // "goal"
					EmitMessage Outbound_Out, Args_5 // "Out(route, same, cast, length, mark)"
					ReturnVoid

record_Trip:		 // record Trip(route, mark)
					RegisterLocals #2
					CastCustom r0, r0, T_Route // "Route"
					CastCustom r1, r1, T_Mark // "Mark"
					StageRegister r0
					StageRegister r1
					CreateMap r2, Keys_2 // "route", "mark"
					CreateRecordValue r3, r2, T_Trip // "Trip"
					ReturnValue r3

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: the same Program with a standard import

The Program is again the same.

### Case description

```yaml
gesBlock: case
id: bytes-by-host
kind: bytecodeSnapshot
sources:
  - name: bytes-by-host.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
imports: [":Depot", "game.navigation"]
compile: {debugInfo: []}
```

### Source code under test

```ges
module main
on Go(p, q as :Route) {
  let route be :Route(goal: p, length: 2m)
  emit Out(route: route, same: q is :Route, cast: p as :Waypoint, length: q.length, mark: q.goal)
}
record :Trip as { route: :Route, mark: :Mark }
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_p:				.text "p"
T_q:				.text "q"
T_Go:				.text "Go"
T_route:			.text "route"
T_mark:				.text "mark"
T_Trip:				.text "Trip"
T_same:				.text "same"
T_cast:				.text "cast"
T_length:			.text "length"
T_Out:				.text "Out"
T_goal:				.text "goal"
T_Route:			.text "Route"
T_Waypoint:			.text "Waypoint"
T_Mark:				.text "Mark"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1]
U16_1:				.u16 []
Keys_2:				.texts [T_route, T_mark] // "route", "mark"
U16_3:				.u16 [3, 6, 7, 8, 4]
Names_4:			.texts [T_goal, T_length] // "goal", "length"
Args_5:				.registers [r2, r3, r4, r5, r6]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_p, T_q] entry=Go // "Go(p, q)"
Record_Trip:		.bind Record id=0 name=T_Trip args=[T_route, T_mark] entry=record_Trip // "Trip(route, mark)"
Outbound_Out:		.bind OutboundMessage id=0 name=T_Out args=[T_route, T_same, T_cast, T_length, T_mark] // "Out(route, same, cast, length, mark)"
ExternalType_Route:	.bind ExternalType id=0 name=T_Route args=[T_goal, T_length] // "Route(goal, length)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(p, q)
					RegisterLocals #5
					CastCustom r1, r1, T_Route // "Route"
					StageRegister r0
					StageInteger #2, unit:meter
					CreateExternalType r2, ExternalType_Route, Names_4 // "Route(goal, length)", "goal", "length"
					CheckCustomType r3, r1, T_Route // "Route"
					CastCustom r4, r0, T_Waypoint // "Waypoint"
					MemberAccess r5, T_length, r1 // "length"
					MemberAccess r6, T_goal, r1 // "goal"
					EmitMessage Outbound_Out, Args_5 // "Out(route, same, cast, length, mark)"
					ReturnVoid

record_Trip:		 // record Trip(route, mark)
					RegisterLocals #2
					CastCustom r0, r0, T_Route // "Route"
					CastCustom r1, r1, T_Mark // "Mark"
					StageRegister r0
					StageRegister r1
					CreateMap r2, Keys_2 // "route", "mark"
					CreateRecordValue r3, r2, T_Trip // "Trip"
					ReturnValue r3

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: the geometry library by its module

`ges.geometry` needs no schemas.

### Case description

```yaml
gesBlock: case
id: geometry-module
kind: bytecodeSnapshot
sources:
  - name: geometry-module.ges
    program: main
imports: []
compile: {debugInfo: []}
```

### Source code under test

```ges
module main
import ges.geometry
on Go(p, q) {
  emit Out(size: :geometry.size(:Box(upper: q, lower: p)), round: q is :Disc, low: (q as :Box).lower)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_p:				.text "p"
T_q:				.text "q"
T_Go:				.text "Go"
T_size:				.text "size"
T_round:			.text "round"
T_low:				.text "low"
T_Out:				.text "Out"
T_7:				.text "_"
T_geometry_size:	.text "geometry.size"
T_upper:			.text "upper"
T_lower:			.text "lower"
T_Box:				.text "Box"
T_Disc:				.text "Disc"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1]
U16_1:				.u16 []
U16_2:				.u16 [3, 4, 5]
U16_3:				.u16 [7]
Names_4:			.texts [T_upper, T_lower] // "upper", "lower"
Args_5:				.registers [r2]
Args_6:				.registers [r3, r2, r5]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_p, T_q] entry=Go // "Go(p, q)"
Outbound_Out:		.bind OutboundMessage id=0 name=T_Out args=[T_size, T_round, T_low] // "Out(size, round, low)"
Extension_geometry_size:	.bind ExtensionCall id=0 name=T_geometry_size args=[T_7] // "geometry.size(_)"
ExternalType_Box:	.bind ExternalType id=0 name=T_Box args=[T_upper, T_lower] // "Box(upper, lower)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(p, q)
					RegisterLocals #4
					StageRegister r1
					StageRegister r0
					CreateExternalType r2, ExternalType_Box, Names_4 // "Box(upper, lower)", "upper", "lower"
					CallExternal r3, Extension_geometry_size, Args_5 // "geometry.size(_)"
					CheckCustomType r2, r1, T_Disc // "Disc"
					CastCustom r4, r1, T_Box // "Box"
					MemberAccess r5, T_lower, r4 // "lower"
					EmitMessage Outbound_Out, Args_6 // "Out(size, round, low)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: the geometry library by its types and namespace

The namespace brings the functions, the types stand beside it. The Program is the same.

### Case description

```yaml
gesBlock: case
id: geometry-items
kind: bytecodeSnapshot
sources:
  - name: geometry-items.ges
    program: main
imports: []
compile: {debugInfo: []}
```

### Source code under test

```ges
module main
import :Box, :Disc, :geometry from ges.geometry
on Go(p, q) {
  emit Out(size: :geometry.size(:Box(upper: q, lower: p)), round: q is :Disc, low: (q as :Box).lower)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_p:				.text "p"
T_q:				.text "q"
T_Go:				.text "Go"
T_size:				.text "size"
T_round:			.text "round"
T_low:				.text "low"
T_Out:				.text "Out"
T_7:				.text "_"
T_geometry_size:	.text "geometry.size"
T_upper:			.text "upper"
T_lower:			.text "lower"
T_Box:				.text "Box"
T_Disc:				.text "Disc"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1]
U16_1:				.u16 []
U16_2:				.u16 [3, 4, 5]
U16_3:				.u16 [7]
Names_4:			.texts [T_upper, T_lower] // "upper", "lower"
Args_5:				.registers [r2]
Args_6:				.registers [r3, r2, r5]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_p, T_q] entry=Go // "Go(p, q)"
Outbound_Out:		.bind OutboundMessage id=0 name=T_Out args=[T_size, T_round, T_low] // "Out(size, round, low)"
Extension_geometry_size:	.bind ExtensionCall id=0 name=T_geometry_size args=[T_7] // "geometry.size(_)"
ExternalType_Box:	.bind ExternalType id=0 name=T_Box args=[T_upper, T_lower] // "Box(upper, lower)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(p, q)
					RegisterLocals #4
					StageRegister r1
					StageRegister r0
					CreateExternalType r2, ExternalType_Box, Names_4 // "Box(upper, lower)", "upper", "lower"
					CallExternal r3, Extension_geometry_size, Args_5 // "geometry.size(_)"
					CheckCustomType r2, r1, T_Disc // "Disc"
					CastCustom r4, r1, T_Box // "Box"
					MemberAccess r5, T_lower, r4 // "lower"
					EmitMessage Outbound_Out, Args_6 // "Out(size, round, low)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: the geometry library as a standard import

The Program is the same.

### Case description

```yaml
gesBlock: case
id: geometry-by-host
kind: bytecodeSnapshot
sources:
  - name: geometry-by-host.ges
    program: main
imports: ["ges.geometry"]
compile: {debugInfo: []}
```

### Source code under test

```ges
module main
on Go(p, q) {
  emit Out(size: :geometry.size(:Box(upper: q, lower: p)), round: q is :Disc, low: (q as :Box).lower)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_p:				.text "p"
T_q:				.text "q"
T_Go:				.text "Go"
T_size:				.text "size"
T_round:			.text "round"
T_low:				.text "low"
T_Out:				.text "Out"
T_7:				.text "_"
T_geometry_size:	.text "geometry.size"
T_upper:			.text "upper"
T_lower:			.text "lower"
T_Box:				.text "Box"
T_Disc:				.text "Disc"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1]
U16_1:				.u16 []
U16_2:				.u16 [3, 4, 5]
U16_3:				.u16 [7]
Names_4:			.texts [T_upper, T_lower] // "upper", "lower"
Args_5:				.registers [r2]
Args_6:				.registers [r3, r2, r5]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_p, T_q] entry=Go // "Go(p, q)"
Outbound_Out:		.bind OutboundMessage id=0 name=T_Out args=[T_size, T_round, T_low] // "Out(size, round, low)"
Extension_geometry_size:	.bind ExtensionCall id=0 name=T_geometry_size args=[T_7] // "geometry.size(_)"
ExternalType_Box:	.bind ExternalType id=0 name=T_Box args=[T_upper, T_lower] // "Box(upper, lower)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(p, q)
					RegisterLocals #4
					StageRegister r1
					StageRegister r0
					CreateExternalType r2, ExternalType_Box, Names_4 // "Box(upper, lower)", "upper", "lower"
					CallExternal r3, Extension_geometry_size, Args_5 // "geometry.size(_)"
					CheckCustomType r2, r1, T_Disc // "Disc"
					CastCustom r4, r1, T_Box // "Box"
					MemberAccess r5, T_lower, r4 // "lower"
					EmitMessage Outbound_Out, Args_6 // "Out(size, round, low)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: the shipped types are unknown without an import

Neither the geometry library nor `:HostStorage` is there, and no function of the namespace `:host`.

### Case description

```yaml
gesBlock: case
id: shipped-not-imported
sources:
  - name: shipped-not-imported.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
```

### Source code under test

```ges
module main
on Go(p) { emit Out(a: :Box(lower: p, upper: p), b: :host.now(), c: :host.storage()) }
record :Room as { shape: :Disc, storage: :HostStorage }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Disc", "line": 3, "column": 19}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "HostStorage", "line": 3, "column": 33}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 2, "column": 24}
  - {"phase": "validate", "code": "validate.undeclaredExtension", "symbol": "host.now()", "line": 2, "column": 53}
  - {"phase": "validate", "code": "validate.undeclaredExtension", "symbol": "host.storage()", "line": 2, "column": 69}
```

---

## Test: what one import brings of the shipped modules

`:HostStorage` alone brings no functions, and `:geometry` no types.

### Case description

```yaml
gesBlock: case
id: shipped-parts
sources:
  - name: shipped-parts.ges
    program: main
imports: []
```

### Source code under test

```ges
module main
import :HostStorage, :geometry
predicate free(storage as :HostStorage) be storage.bytes
on Go(p) { emit Out(a: :Box(lower: p, upper: p), b: :geometry.size(p), c: :host.now()) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "free", "line": 3, "column": 44}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 4, "column": 24}
  - {"phase": "validate", "code": "validate.undeclaredExtension", "symbol": "host.now()", "line": 4, "column": 75}
```

---

## Test: the host library by its namespace

`:host` brings the functions; the type `:HostStorage` stays unknown.

### Case description

```yaml
gesBlock: case
id: host-namespace
sources:
  - name: host-namespace.ges
    program: main
imports: []
```

### Source code under test

```ges
module main
import :host
on Go(p) { emit Out(a: :host.now(), b: :host.storage().free, c: :host.later()) }
on Look(storage as :HostStorage) { emit Out(a: storage) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "HostStorage", "line": 4, "column": 9}
  - {"phase": "validate", "code": "validate.undeclaredExtension", "symbol": "host.later()", "line": 3, "column": 65}
```

---

## Test: the shipped modules obey the host

`open` limits them like every other module.

### Case description

```yaml
gesBlock: case
id: shipped-closed
sources:
  - name: shipped-closed.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
open: [":Disc", "game.navigation"]
```

### Source code under test

```ges
module main
import ges.host
import ges.geometry
import :Disc
on Go(p) { emit Out(a: :Disc(radius: 1), b: :Box(lower: p, upper: p), c: :host.now()) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.importNotOpen", "symbol": "ges.host", "line": 2, "column": 8}
  - {"phase": "validate", "code": "validate.importNotOpen", "symbol": "ges.geometry", "line": 3, "column": 8}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 5, "column": 45}
  - {"phase": "validate", "code": "validate.undeclaredExtension", "symbol": "host.now()", "line": 5, "column": 74}
```

---

## Test: unknown names in the shipped modules

A name is searched in the shipped modules after the schemas.

### Case description

```yaml
gesBlock: case
id: shipped-unknown
sources:
  - name: shipped-unknown.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
```

### Source code under test

```ges
module main
import :Boxes from ges.geometry
import :Box from ges.host
import :Box, :Route from ges.geometri
import ges
import @Box
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": ":Boxes", "line": 2, "column": 8}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": ":Box", "line": 3, "column": 8}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": "ges.geometri", "line": 4, "column": 26}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": "ges", "line": 5, "column": 8}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": "@Box", "line": 6, "column": 8}
```

---

## Test: a type of the schemas and of a shipped module

A project may have a type named like a shipped one, but not import both: the import of the shipped one is reported.

### Case description

```yaml
gesBlock: case
id: shipped-clash
sources:
  - name: shipped-clash.ges
    program: main
schemas: ["module game.crates\nexternal :HostStorage as { busy: :Boolean }\n"]
```

### Source code under test

```ges
module main
import :HostStorage
import ges.host
import :HostStorage from ges.host
predicate busy(storage as :HostStorage) be storage.busy
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.duplicateType", "symbol": "HostStorage", "line": 3, "column": 8}
```

---

## Test: the type of the project comes first

`:HostStorage` without `from` names the one of the schemas.

### Case description

```yaml
gesBlock: case
id: project-first
sources:
  - name: project-first.ges
    program: main
schemas: ["module game.crates\nexternal :HostStorage as { busy: :Boolean }\n"]
```

### Source code under test

```ges
module main
import :HostStorage
predicate busy(storage as :HostStorage) be storage.busy
predicate free(storage as :HostStorage) be storage.free
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "free", "line": 4, "column": 44}
```

---

## Test: a declared constructor the registry lacks

Compiling needs no registry, so a constructor nobody registered fails when the Program is loaded.

### Case description

```yaml
gesBlock: case
id: load-missing
kind: loadError
sources:
  - name: load-missing.ges
    program: main
schemas: ["module game.navigation\nschema :Mark as { name: :Text max 8, shown: :Boolean }\nexternal :Waypoint as { at: :Point(m), mark: :Mark optional, open: :Boolean }\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Waypoint)\n  goal: :Point(m) | :Waypoint optional\n  open: :Boolean\n  either: :Boolean | :Number\n  constructor (stops)\n  constructor (length, goal)\n}\nexternal :Depot as { full: :Boolean }\nhandle @Place of :Mark with id :Number integer between 1 and 9\nextension :routes { function shortest(_ to: :Waypoint) -> :Route optional }\n"]
```

### Source code under test

```ges
module main
import :Route
on Go(p) { emit Out(route: :Route(stops: p)) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "link", "code": "link.missingExternalTypeConstructor", "symbol": "Route(stops)", "line": 3, "column": 28}
```

---

## Test: an external type of schemas runs

The declaration orders fields and constructor arguments as it likes; the labels decide. The host's registry has `:Aim` of the environment.

### Case description

```yaml
gesBlock: case
id: run-declared
kind: scriptApi
sources:
  - name: run-declared.ges
    program: main
schemas: ["module game.aiming\nexternal :Aim as {\n  direction: :Vector(m)\n  bearing: :Quantity(deg)\n  constructor (direction, bearing, range, steps)\n  range: :Quantity(m)\n  steps: :Quantity(m)\n}\n"]
```

### Source code under test

```ges
module main
import :Aim
on Start() {
  let aim be :Aim(steps: 4m, range: 12m, bearing: 90°, direction: :Vector(1m, 2m, 3m))
  emit Done(bearing: aim.bearing, range: aim.range, direction: aim.direction, same: aim is :Aim)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "bearing", "value": {"type": ":Quantity.int64", "value": "90", "unit": ":degree"}}, {"name": "range", "value": {"type": ":Quantity.int64", "value": "12", "unit": ":meter"}}, {"name": "direction", "value": {"type": ":Vector", "x": "1", "y": "2", "z": "3", "unit": ":meter"}}, {"name": "same", "value": {"type": ":Boolean", "value": "true"}}]}
    diagnostics: []
```

---

## Test: the shipped modules run without schemas

Both libraries are found by name.

### Case description

```yaml
gesBlock: case
id: run-shipped
kind: scriptApi
sources:
  - name: run-shipped.ges
    program: main
imports: []
```

### Source code under test

```ges
module main
import ges.geometry
import :host
on Start() {
  let disc be :Disc(radius: 2m)
  let box be :geometry.bounds(disc)
  emit Done(lower: box.lower, inside: :geometry.contains(box, disc.center), free: :host.storage().free)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "lower", "value": {"type": ":Point", "x": "-2", "y": "-2", "z": "0", "unit": ":meter"}}, {"name": "inside", "value": {"type": ":Boolean", "value": "true"}}, {"name": "free", "value": {"type": ":Nothing"}}]}
    diagnostics: []
```
