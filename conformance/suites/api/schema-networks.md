---
formatVersion: 1
suiteId: api.schema-networks
title: GES network declarations
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas, network]
---

# GES network declarations

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies `network` declarations in `.gess` sources: reading, route rules, rates, the canonical form and the
network hash ([GES network](../../../specs/Network.md#declaration)).

---

## Test: the canonical form and hash

Each route line names side, verb, root, class, rate in microseconds and the root's binding hash; a route's position is its index.

### Case description

```yaml
gesBlock: case
id: network-canonical
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  client sends Commands reliable\n  server publishes :World latest at most every 50ms\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute client sends Commands reliable 0 7f45f3e117777670\nroute server publishes World latest 50000 777b346c4d18936f\n", "hash": "f8fa17ba7d5cebcc"}}
```

---

## Test: route order changes the hash

The same routes in another order give another canonical form and hash.

### Case description

```yaml
gesBlock: case
id: network-order
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  server publishes :World latest at most every 50ms\n  client sends Commands reliable\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute server publishes World latest 50000 777b346c4d18936f\nroute client sends Commands reliable 0 7f45f3e117777670\n", "hash": "9b2c4a133121f1fc"}}
```

---

## Test: commas separate routes

Routes may share a line separated by commas; repeated and trailing separators are allowed.

### Case description

```yaml
gesBlock: case
id: network-separators
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as { client sends Commands reliable,, server publishes :World reliable, }\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute client sends Commands reliable 0 7f45f3e117777670\nroute server publishes World reliable 0 777b346c4d18936f\n", "hash": "1186b072829f3182"}}
```

---

## Test: a rate rounds up to microseconds

33.3333ms is 33333.3 microseconds and rounds up to 33334.

### Case description

```yaml
gesBlock: case
id: network-rate-rounding
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  server publishes :World latest at most every 33.3333ms\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute server publishes World latest 33334 777b346c4d18936f\n", "hash": "966e9fd17169fe3b"}}
```

---

## Test: a rate may be a constant

A file constant with a time value gives the rate; seconds and milliseconds give the same microseconds.

### Case description

```yaml
gesBlock: case
id: network-rate-constant
schemaApi:
  sources: ["constant $tick be 0.25s\nwire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  server publishes :World latest at most every $tick\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute server publishes World latest 250000 777b346c4d18936f\n", "hash": "3b41f3168fbeb4ac"}}
```

---

## Test: the largest rate

3600s is the largest rate.

### Case description

```yaml
gesBlock: case
id: network-rate-maximum
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  server publishes :World latest at most every 3600s\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute server publishes World latest 3600000000 777b346c4d18936f\n", "hash": "a99484724b46d860"}}
```

---

## Test: parameter values change the hash

Every root binds with the same parameter values; they enter the network hash through the binding hash.

### Case description

```yaml
gesBlock: case
id: network-parameters
schemaApi:
  sources: ["parameter top: :Number\nwire schema :World as {\n  tick: :Number integer between 0 and top\n}\nnetwork :Game as {\n  server publishes :World latest\n}\n"]
  parameters:
    top: "255"
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute server publishes World latest 0 33a0441c35b8375e\n", "hash": "754c5e918b47ad2a"}}
```

---

## Test: a network names roots of other sources

Names are shared across all sources.

### Case description

```yaml
gesBlock: case
id: network-sources
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\n", "network :Game as {\n  client sends Commands bulk\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute client sends Commands bulk 0 7f45f3e117777670\n", "hash": "6b8524a6d44fc3d5"}}
```

---

## Test: an unknown root

### Case description

```yaml
gesBlock: case
id: network-unknown-root
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  client sends :Missing reliable\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 7, "column": 16}}
```

---

## Test: a root without a wire role

### Case description

```yaml
gesBlock: case
id: network-no-wire-role
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nschema :Plain as { a: :Boolean }\nnetwork :Game as {\n  server publishes :Plain latest\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 8, "column": 20}}
```

---

## Test: only a schema is published

### Case description

```yaml
gesBlock: case
id: network-publishes-messages
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  server publishes Commands reliable\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 7, "column": 20}}
```

---

## Test: a topic is not bulk

### Case description

```yaml
gesBlock: case
id: network-publishes-bulk
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  server publishes :World bulk\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 7, "column": 27}}
```

---

## Test: a sent root is not latest

### Case description

```yaml
gesBlock: case
id: network-sends-latest
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  client sends Commands latest\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 7, "column": 25}}
```

---

## Test: only a topic has a rate

### Case description

```yaml
gesBlock: case
id: network-rate-on-sends
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  client sends Commands reliable at most every 1s\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 7, "column": 48}}
```

---

## Test: a rate is greater than zero

### Case description

```yaml
gesBlock: case
id: network-rate-zero
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  server publishes :World latest at most every 0s\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 7, "column": 48}}
```

---

## Test: a rate is at most 3600s

### Case description

```yaml
gesBlock: case
id: network-rate-too-large
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  server publishes :World latest at most every 3600.000001s\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 7, "column": 48}}
```

---

## Test: a rate is a time

### Case description

```yaml
gesBlock: case
id: network-rate-not-time
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  server publishes :World latest at most every 5m\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 7, "column": 48}}
```

---

## Test: a rate is no name

### Case description

```yaml
gesBlock: case
id: network-rate-name
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  server publishes :World latest at most every tick\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 7, "column": 48}}
```

---

## Test: a side names a root once per verb

### Case description

```yaml
gesBlock: case
id: network-duplicate-route
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  client sends Commands reliable\n  client sends Commands bulk\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateRoute", "line": 8, "column": 3}}
```

---

## Test: a network shares the namespace

### Case description

```yaml
gesBlock: case
id: network-duplicate-name
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :World as {\n  client sends Commands reliable\n}\n"]
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 6, "column": 1}}
```

---

## Test: a network takes no role

### Case description

```yaml
gesBlock: case
id: network-role
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nwire network :Game as {\n  client sends Commands reliable\n}\n"]
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRole", "line": 6, "column": 1}}
```

---

## Test: a network has a route

### Case description

```yaml
gesBlock: case
id: network-empty
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n}\n"]
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 7, "column": 1}}
```

---

## Test: a network has at most 64 routes

### Case description

```yaml
gesBlock: case
id: network-too-many
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n  client sends Commands reliable\n}\n"]
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.tooLarge", "line": 71, "column": 3}}
```

---

## Test: an unknown class

### Case description

```yaml
gesBlock: case
id: network-bad-class
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  client sends Commands fast\n}\n"]
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 7, "column": 25}}
```

---

## Test: a field cannot name a network

### Case description

```yaml
gesBlock: case
id: network-field-names-network
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  client sends Commands reliable\n}\nschema :Holder as { g: :Game }\n"]
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 9, "column": 24}}
```

---

## Test: an unknown network

### Case description

```yaml
gesBlock: case
id: network-unknown-network
schemaApi:
  sources: ["wire schema :World as {\n  tick: :Number integer between 0 and 65535\n}\nwire messages Commands as (Move)\nmessage Move()\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 0, "column": 0}}
```

---

## Test: a route that names a message

`client sends Name` names a message.

### Case description

```yaml
gesBlock: case
id: network-message-route
schemaApi:
  sources: ["wire schema :Shield as { strength: :Number integer between 0 and 100 }\nwire message Shield(level: :Number integer between 0 and 10)\nnetwork :Game as {\n  client sends Shield reliable\n  server sends :Shield reliable\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute client sends Shield reliable 0 9521a6a2e5eb94fb\nroute server sends Shield reliable 0 d40bdebbb3de923b\n", "hash": "1cb688722ef75d4f"}}
```

---

## Test: a route with a colon that names only a message

`:Name` routes a schema or set.

### Case description

```yaml
gesBlock: case
id: network-colon-message-route
schemaApi:
  sources: ["wire message Move(x: :Number integer between 0 and 255)\nnetwork :Game as {\n  client sends :Move reliable\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 3, "column": 16}}
```

---

## Test: a route that names an unknown message

The message must be declared.

### Case description

```yaml
gesBlock: case
id: network-unknown-message-route
schemaApi:
  sources: ["wire message Move(x: :Number integer between 0 and 255)\nnetwork :Game as {\n  client sends Missing reliable\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 3, "column": 16}}
```


---

## Test: owns routes after the routes

Each `owns` route writes one line after the routes, in ascending order of the handle type, with the side, the handle type's hash and its state schema's hash; it has no index.

### Case description

```yaml
gesBlock: case
id: network-owns
schemaApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nschema :Contact as { label: :Text max 16 }\nschema :Composition as { name: :Text max 64 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Unit\n  client owns @Target\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute server publishes World latest 0 777b346c4d18936f\nowns client Target a804d14c26ff9903 5d824ec98db00017\nowns server Unit c937254224118591 a40cb19f52bc920b\nstore Target client Contact 534e5f9c8c947dcf\nstore Unit server Composition 7e58af6d17025c20\n", "hash": "8e4483369f1a3fa8"}}
```

---

## Test: the state schema is part of the network hash

Another state schema changes the `owns` line and the network hash; compare the previous case.

### Case description

```yaml
gesBlock: case
id: network-owns-state
schemaApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nschema :Contact as { label: :Text max 32 }\nschema :Composition as { name: :Text max 64 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Unit\n  client owns @Target\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute server publishes World latest 0 777b346c4d18936f\nowns client Target a804d14c26ff9903 6f41f8c997dc4e29\nowns server Unit c937254224118591 a40cb19f52bc920b\nstore Target client Contact 05d6dade24b9da3f\nstore Unit server Composition 7e58af6d17025c20\n", "hash": "09808345c47e209a"}}
```

---

## Test: a composite has no owner of its own

An `owns` route of a composite type is `schema.invalidHandle`.

### Case description

```yaml
gesBlock: case
id: network-owns-composite
schemaApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nschema :Contact as { label: :Text max 16 }\nschema :Composition as { name: :Text max 64 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15\nnetwork :Game as {\n  server publishes :World latest\n  server owns @UnitSlot\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 9, "column": 15}}
```

---

## Test: a type owned twice

A second `owns` of the same type is `schema.duplicateRoute`, even from the other side.

### Case description

```yaml
gesBlock: case
id: network-owns-twice
schemaApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nschema :Contact as { label: :Text max 16 }\nschema :Composition as { name: :Text max 64 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Target\n  client owns @Target\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateRoute", "line": 10, "column": 3}}
```

---

## Test: an owned type that is not declared

The handle type must be declared.

### Case description

```yaml
gesBlock: case
id: network-owns-unknown
schemaApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nschema :Contact as { label: :Text max 16 }\nschema :Composition as { name: :Text max 64 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Missing\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 9, "column": 15}}
```

---

## Test: a network of owns routes alone

A network needs at least one route that sends or publishes.

### Case description

```yaml
gesBlock: case
id: network-owns-only
schemaApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nschema :Contact as { label: :Text max 16 }\nschema :Composition as { name: :Text max 64 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15\nnetwork :Game as {\n  server owns @Target\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 7, "column": 1}}
```

---

## Test: owns routes with a projection and sending state

`as :P` and `sending state` extend the `owns` line with the projection's name and schema hash and `sending`. Handles the owner sends read the projection or one that narrows it; a route towards the owner may carry the full view.

### Case description

```yaml
gesBlock: case
id: network-owns-projection
schemaApi:
  sources: ["schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 }\nschema :Contact as { label: :Text max 16 }\nprojection :UnitPublic of :Composition as { name }\nprojection :UnitName of :UnitPublic as { name }\nprojection :ContactLabel of :Contact as { label }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :World as { units: :List(@Unit(:UnitPublic)) max 8, names: :List(@Unit(:UnitName)) max 8, drone: @Drone(:UnitPublic) }\nwire schema :Order as { unit: @Unit, drone: @Drone~ }\nnetwork :Game as {\n  server publishes :World latest\n  client sends :Order reliable\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone as :UnitPublic\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute server publishes World latest 0 a478bbe4ccbfc0ce\nroute client sends Order reliable 0 3b4a5c1d4ee24fa1\nowns server Drone c515315f47a1ab52 c72fa4103594b877 as UnitPublic c4809d16c5c44c68\nowns server Unit c937254224118591 c72fa4103594b877 as UnitPublic c4809d16c5c44c68 sending\nstore Drone server UnitPublic e8b6d967343eb9f6\nstore Unit server UnitPublic e8b6d967343eb9f6 sending\n", "hash": "c4a6a6a7f6df4ff9"}}
```

---

## Test: the projection is part of the network hash

Without `as` and `sending state` the `owns` line keeps its earlier form; compare the previous case.

### Case description

```yaml
gesBlock: case
id: network-owns-projection-hash
schemaApi:
  sources: ["schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 }\nschema :Contact as { label: :Text max 16 }\nprojection :UnitPublic of :Composition as { name }\nprojection :UnitName of :UnitPublic as { name }\nprojection :ContactLabel of :Contact as { label }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :World as { units: :List(@Unit(:UnitPublic)) max 8, names: :List(@Unit(:UnitName)) max 8, drone: @Drone(:UnitPublic) }\nwire schema :Order as { unit: @Unit, drone: @Drone~ }\nnetwork :Game as {\n  server publishes :World latest\n  client sends :Order reliable\n  server owns @Unit\n  server owns @Drone\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute server publishes World latest 0 a478bbe4ccbfc0ce\nroute client sends Order reliable 0 3b4a5c1d4ee24fa1\nowns server Drone c515315f47a1ab52 c72fa4103594b877\nowns server Unit c937254224118591 c72fa4103594b877\nstore Drone server Composition 57cf50e545c6fc70\nstore Unit server Composition 57cf50e545c6fc70\n", "hash": "637962534d66c743"}}
```

---

## Test: owns routes accepting changes

`accepting changes from` the other side adds `accepting` to the `owns` line and to the line of its store.

### Case description

```yaml
gesBlock: case
id: network-owns-accepting-changes
schemaApi:
  sources: ["schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target with id :Number integer between 0 and 99\nwire schema :Order as { unit: @Unit, drone: @Drone, target: @Target }\nnetwork :Game as {\n  client sends :Order reliable\n  server owns @Unit as :UnitPublic sending state accepting changes from client\n  server owns @Drone\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute client sends Order reliable 0 ab04ee750ca3c1f0\nowns server Drone c515315f47a1ab52 c72fa4103594b877\nowns server Unit c937254224118591 c72fa4103594b877 as UnitPublic c4809d16c5c44c68 sending accepting\nstore Drone server Composition 57cf50e545c6fc70\nstore Unit server UnitPublic e8b6d967343eb9f6 sending accepting\n", "hash": "fc0043b6fbc0d160"}}
```

---

## Test: an owner does not accept changes from its own side

The owner changes its type itself; `accepting changes from` its own side is `schema.invalidRoute` at the side.

### Case description

```yaml
gesBlock: case
id: network-owns-accepting-own-side
schemaApi:
  sources: ["schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target with id :Number integer between 0 and 99\nwire schema :Order as { unit: @Unit, drone: @Drone, target: @Target }\nnetwork :Game as {\n  client sends :Order reliable\n  server owns @Unit accepting changes from server\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 9, "column": 44}}
```

---

## Test: a stateless type accepts no changes

A handle type without a state has nothing to change; `accepting changes from` on it is `schema.invalidHandle` at the type.

### Case description

```yaml
gesBlock: case
id: network-owns-accepting-stateless
schemaApi:
  sources: ["schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target with id :Number integer between 0 and 99\nwire schema :Order as { unit: @Unit, drone: @Drone, target: @Target }\nnetwork :Game as {\n  client sends :Order reliable\n  server owns @Target accepting changes from client\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 9, "column": 15}}
```

---

## Test: accepting changes names a side

`accepting changes from` is followed by `client` or `server`; another word is `schema.syntax` there.

### Case description

```yaml
gesBlock: case
id: network-owns-accepting-side-syntax
schemaApi:
  sources: ["schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target with id :Number integer between 0 and 99\nwire schema :Order as { unit: @Unit, drone: @Drone, target: @Target }\nnetwork :Game as {\n  client sends :Order reliable\n  server owns @Unit accepting changes from everyone\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 9, "column": 44}}
```

---

## Test: subscribes routes mark their stores

A `subscribes` route adds `subscribed` to the line of the store the other side owns, also of an attached type whose root it owns, which the route adds as a store; the `owns` lines and a network without `subscribes` keep their form.

### Case description

```yaml
gesBlock: case
id: network-subscribes
schemaApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nschema :Contact as { label: :Text max 16 }\nschema :Composition as { name: :Text max 64 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Ping with id :Number integer between 0 and 99\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Unit\n  client owns @Target\n  client subscribes @Unit\n  client subscribes @UnitSlot\n  server subscribes @Target\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute server publishes World latest 0 777b346c4d18936f\nowns client Target a804d14c26ff9903 5d824ec98db00017\nowns server Unit c937254224118591 a40cb19f52bc920b\nstore Target client Contact 534e5f9c8c947dcf subscribed\nstore Unit server Composition 7e58af6d17025c20 subscribed\nstore UnitSlot server Contact 534e5f9c8c947dcf subscribed\n", "hash": "ad44d77850d150c4"}}
```

---

## Test: a side subscribes only to the other side's store

A `subscribes` route of the side that owns the type is `schema.invalidRoute`.

### Case description

```yaml
gesBlock: case
id: network-subscribes-own-side
schemaApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nschema :Contact as { label: :Text max 16 }\nschema :Composition as { name: :Text max 64 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Ping with id :Number integer between 0 and 99\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Unit\n  server subscribes @Unit\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 11, "column": 21}}
```

---

## Test: a side subscribes only to an owned store

A `subscribes` route of a type no side owns is `schema.invalidRoute`.

### Case description

```yaml
gesBlock: case
id: network-subscribes-unowned
schemaApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nschema :Contact as { label: :Text max 16 }\nschema :Composition as { name: :Text max 64 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Ping with id :Number integer between 0 and 99\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Unit\n  client subscribes @Target\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 11, "column": 21}}
```

---

## Test: a stateless type has no store to subscribe to

A `subscribes` route of a type without state is `schema.invalidHandle`.

### Case description

```yaml
gesBlock: case
id: network-subscribes-stateless
schemaApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nschema :Contact as { label: :Text max 16 }\nschema :Composition as { name: :Text max 64 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Ping with id :Number integer between 0 and 99\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Ping\n  client subscribes @Ping\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 11, "column": 21}}
```

---

## Test: a type subscribed twice

A second `subscribes` of the same type is `schema.duplicateRoute`.

### Case description

```yaml
gesBlock: case
id: network-subscribes-twice
schemaApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nschema :Contact as { label: :Text max 16 }\nschema :Composition as { name: :Text max 64 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Ping with id :Number integer between 0 and 99\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Unit\n  client subscribes @Unit\n  client subscribes @Unit\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateRoute", "line": 12, "column": 3}}
```

---

## Test: the owner sends a full view to a projected side

A handle of the owned type in a route from its owner that reads more than the other side's projection is `schema.invalidProjection` at the route's root, also inside a List.

### Case description

```yaml
gesBlock: case
id: network-owns-projection-full-view
schemaApi:
  sources: ["schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 }\nschema :Contact as { label: :Text max 16 }\nprojection :UnitPublic of :Composition as { name }\nprojection :UnitName of :UnitPublic as { name }\nprojection :ContactLabel of :Contact as { label }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :World as { units: :List(@Unit) max 8 }\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Unit as :UnitPublic\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidProjection", "line": 10, "column": 20}}
```

---

## Test: the owner sends another projection

A projection the other side's projection does not narrow is `schema.invalidProjection`, even when it narrows the state.

### Case description

```yaml
gesBlock: case
id: network-owns-projection-other-view
schemaApi:
  sources: ["schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 }\nschema :Contact as { label: :Text max 16 }\nprojection :UnitPublic of :Composition as { name }\nprojection :UnitName of :UnitPublic as { name }\nprojection :ContactLabel of :Contact as { label }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :World as { unit: @Unit(:UnitPublic) }\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Unit as :UnitName\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidProjection", "line": 10, "column": 20}}
```

---

## Test: a projection of another schema

The projection of an `owns` route narrows the state of the handle type; otherwise it is `schema.invalidProjection` at the projection.

### Case description

```yaml
gesBlock: case
id: network-owns-projection-foreign
schemaApi:
  sources: ["schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 }\nschema :Contact as { label: :Text max 16 }\nprojection :UnitPublic of :Composition as { name }\nprojection :UnitName of :UnitPublic as { name }\nprojection :ContactLabel of :Contact as { label }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :World as { tick: :Number integer between 0 and 65535 }\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Unit as :ContactLabel\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidProjection", "line": 11, "column": 24}}
```

---

## Test: a projection that is not declared

The projection must be declared.

### Case description

```yaml
gesBlock: case
id: network-owns-projection-unknown
schemaApi:
  sources: ["schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 }\nschema :Contact as { label: :Text max 16 }\nprojection :UnitPublic of :Composition as { name }\nprojection :UnitName of :UnitPublic as { name }\nprojection :ContactLabel of :Contact as { label }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :World as { tick: :Number integer between 0 and 65535 }\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Unit as :Missing\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 11, "column": 24}}
```

---

## Test: a pinned revision towards a projected side

A projected side has no revision of the owned type, so a pinned `@Drone(:UnitPublic)~` of a revision type in a route from its owner is `schema.invalidHandle`; without `~` it is accepted.

### Case description

```yaml
gesBlock: case
id: network-owns-projection-pinned-revision
schemaApi:
  sources: ["schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 }\nschema :Contact as { label: :Text max 16 }\nprojection :UnitPublic of :Composition as { name }\nprojection :UnitName of :UnitPublic as { name }\nprojection :ContactLabel of :Contact as { label }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :World as { drone: @Drone(:UnitPublic)~ }\nnetwork :Game as {\n  server publishes :World latest\n  server owns @Drone as :UnitPublic\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 10, "column": 20}}
```

---

## Test: party values and a visibility rule in the network hash

Each party value writes a `party` line with its name and canonical type after the routes and before the `owns` lines; the `owns` line ends with ` visible` and the rule's prefix form, in which `self` is `(self)` and a party read `(party name)`. A party read needs no guard although the value may be absent.

### Case description

```yaml
gesBlock: case
id: network-visibility
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  server publishes :Lobby reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Account\nroute server publishes Lobby reliable 0 2588d3a9ed271c60\nparty viewer @Profile\nowns server Profile 42354fc5df388e0f 6e5a9a6cfc4b1bdd visible (or (field card isPublic) (equal (self) (party viewer)))\nstore Profile server Profile 67ca02a5439a1931\n", "hash": "06463ccc3d40623a"}}
```

---

## Test: a rule continues across lines

The rule is the last clause of its route and may continue after an operator, a keyword or a comma; parties and routes may share lines separated by commas. The canonical form and hash equal those of `network-visibility`.

### Case description

```yaml
gesBlock: case
id: network-visibility-lines
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile, server publishes :Lobby reliable\n  server owns @Profile visible where card.isPublic or\n    // the owner sees a private profile\n    self =\n      party.viewer\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Account\nroute server publishes Lobby reliable 0 2588d3a9ed271c60\nparty viewer @Profile\nowns server Profile 42354fc5df388e0f 6e5a9a6cfc4b1bdd visible (or (field card isPublic) (equal (self) (party viewer)))\nstore Profile server Profile 67ca02a5439a1931\n", "hash": "06463ccc3d40623a"}}
```

---

## Test: party values of every allowed type

A handle type, a Boolean, a closed Tag written in place or as a tag set, a Number with `integer` and a range, a Quantity and a Percentage; each `party` line keeps the declared order. A rule may stand beside a projection, `sending state` and `accepting changes`.

### Case description

```yaml
gesBlock: case
id: network-visibility-types
schemaApi:
  sources: ["tags :Rank as (#guest, #member, #admin)\nschema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nprojection :ProfileName of :Profile as { name }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  party admin: :Boolean\n  party team: :Tag(#red, #blue, #green)\n  party rank: :Rank\n  party level: :Number integer between 0 and 99\n  party reach: :Quantity(m) between 0m and 100m\n  party share: :Percentage\n  server publishes :Lobby reliable\n  server owns @Profile as :ProfileName sending state accepting changes from client visible where party.admin or card.team = party.team and level >= party.level or party.rank = #admin\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Account\nroute server publishes Lobby reliable 0 2588d3a9ed271c60\nparty viewer @Profile\nparty admin Boolean\nparty team Tag(#red #blue #green)\nparty rank Tag(#guest #member #admin)\nparty level Number integer between 0e0 99e0\nparty reach Quantity(meter) between 0e0 1e2\nparty share Percentage\nowns server Profile 42354fc5df388e0f 6e5a9a6cfc4b1bdd as ProfileName 1b17b43da0ef40f4 sending accepting visible (or (or (party admin) (and (equal (field card team) (party team)) (greaterOrEqual (field level) (party level)))) (equal (party rank) (tag admin)))\nstore Profile server ProfileName f069c2dd6432546f sending accepting\n", "hash": "0546fceb46a734e7"}}
```

---

## Test: a network without party values and rules keeps its hash

The same network without the party value and the rule writes no `party` line and an `owns` line without `visible`.

### Case description

```yaml
gesBlock: case
id: network-visibility-without
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  server publishes :Lobby reliable\n  server owns @Profile\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Account\nroute server publishes Lobby reliable 0 2588d3a9ed271c60\nowns server Profile 42354fc5df388e0f 6e5a9a6cfc4b1bdd\nstore Profile server Profile 67ca02a5439a1931\n", "hash": "d82a84703c0e8e42"}}
```

---

## Test: a public entry is visible without party values

`card.isPublic or self = party.viewer` is true for a public card although the viewer is absent: `true or nothing` is true.

### Case description

```yaml
gesBlock: case
id: network-visibility-public-unset
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  server publishes :Lobby reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n}\n"]
  network: "Account"
  visible: {"store": "Profile", "state": {"type": ":Profile", "entries": [{"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "isPublic", "value": {"type": ":Boolean", "value": true}}, {"key": "team", "value": {"type": ":Tag", "value": "red"}}]}}, {"key": "level", "value": {"type": ":Number.int64", "value": "12"}}, {"key": "name", "value": {"type": ":Text", "value": "ada"}}]}, "self": {"type": ":Handle", "value": "@Profile:4"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: a private entry is hidden without party values

For a private card the rule gives `false or nothing`, which is nothing, so the entry is hidden.

### Case description

```yaml
gesBlock: case
id: network-visibility-private-unset
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  server publishes :Lobby reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n}\n"]
  network: "Account"
  visible: {"store": "Profile", "state": {"type": ":Profile", "entries": [{"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "isPublic", "value": {"type": ":Boolean", "value": false}}, {"key": "team", "value": {"type": ":Tag", "value": "red"}}]}}, {"key": "level", "value": {"type": ":Number.int64", "value": "12"}}, {"key": "name", "value": {"type": ":Text", "value": "ada"}}]}, "self": {"type": ":Handle", "value": "@Profile:4"}, "party": {"type": ":Map", "entries": []}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": false}
```

---

## Test: a private entry is visible to its owner

The viewer is the entry's own handle, so the rule is true.

### Case description

```yaml
gesBlock: case
id: network-visibility-private-owner
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  server publishes :Lobby reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n}\n"]
  network: "Account"
  visible: {"store": "Profile", "state": {"type": ":Profile", "entries": [{"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "isPublic", "value": {"type": ":Boolean", "value": false}}, {"key": "team", "value": {"type": ":Tag", "value": "red"}}]}}, {"key": "level", "value": {"type": ":Number.int64", "value": "12"}}, {"key": "name", "value": {"type": ":Text", "value": "ada"}}]}, "self": {"type": ":Handle", "value": "@Profile:4"}, "party": {"type": ":Map", "entries": [{"key": "viewer", "value": {"type": ":Handle", "value": "@Profile:4"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: handle equality ignores the version

A viewer `@Profile:4~9` equals the entry `@Profile:4`, as GES handle equality ignores the version.

### Case description

```yaml
gesBlock: case
id: network-visibility-private-owner-version
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  server publishes :Lobby reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n}\n"]
  network: "Account"
  visible: {"store": "Profile", "state": {"type": ":Profile", "entries": [{"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "isPublic", "value": {"type": ":Boolean", "value": false}}, {"key": "team", "value": {"type": ":Tag", "value": "red"}}]}}, {"key": "level", "value": {"type": ":Number.int64", "value": "12"}}, {"key": "name", "value": {"type": ":Text", "value": "ada"}}]}, "self": {"type": ":Handle", "value": "@Profile:4"}, "party": {"type": ":Map", "entries": [{"key": "viewer", "value": {"type": ":Handle", "value": "@Profile:4~9"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: a private entry is hidden from another party

The viewer `@Profile:5` is another profile, so the rule is false.

### Case description

```yaml
gesBlock: case
id: network-visibility-private-stranger
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  server publishes :Lobby reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n}\n"]
  network: "Account"
  visible: {"store": "Profile", "state": {"type": ":Profile", "entries": [{"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "isPublic", "value": {"type": ":Boolean", "value": false}}, {"key": "team", "value": {"type": ":Tag", "value": "red"}}]}}, {"key": "level", "value": {"type": ":Number.int64", "value": "12"}}, {"key": "name", "value": {"type": ":Text", "value": "ada"}}]}, "self": {"type": ":Handle", "value": "@Profile:4"}, "party": {"type": ":Map", "entries": [{"key": "viewer", "value": {"type": ":Handle", "value": "@Profile:5"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": false}
```

---

## Test: a negated comparison hides everything while unset

`not (self = party.viewer)` is nothing while the viewer is absent, which hides even a public entry.

### Case description

```yaml
gesBlock: case
id: network-visibility-negated-unset
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  server publishes :Lobby reliable\n  server owns @Profile visible where not (self = party.viewer)\n}\n"]
  network: "Account"
  visible: {"store": "Profile", "state": {"type": ":Profile", "entries": [{"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "isPublic", "value": {"type": ":Boolean", "value": true}}, {"key": "team", "value": {"type": ":Tag", "value": "red"}}]}}, {"key": "level", "value": {"type": ":Number.int64", "value": "12"}}, {"key": "name", "value": {"type": ":Text", "value": "ada"}}]}, "self": {"type": ":Handle", "value": "@Profile:4"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": false}
```

---

## Test: a negated comparison with a set viewer

With another viewer `not (self = party.viewer)` is true.

### Case description

```yaml
gesBlock: case
id: network-visibility-negated-stranger
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  server publishes :Lobby reliable\n  server owns @Profile visible where not (self = party.viewer)\n}\n"]
  network: "Account"
  visible: {"store": "Profile", "state": {"type": ":Profile", "entries": [{"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "isPublic", "value": {"type": ":Boolean", "value": true}}, {"key": "team", "value": {"type": ":Tag", "value": "red"}}]}}, {"key": "level", "value": {"type": ":Number.int64", "value": "12"}}, {"key": "name", "value": {"type": ":Text", "value": "ada"}}]}, "self": {"type": ":Handle", "value": "@Profile:4"}, "party": {"type": ":Map", "entries": [{"key": "viewer", "value": {"type": ":Handle", "value": "@Profile:5"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: tag and number party values

A red profile of level 12 is visible to a red party of level 20.

### Case description

```yaml
gesBlock: case
id: network-visibility-tag-number
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party team: :Tag(#red, #blue)\n  party level: :Number integer between 0 and 99\n  server publishes :Lobby reliable\n  server owns @Profile visible where card.team = party.team and level <= party.level\n}\n"]
  network: "Account"
  visible: {"store": "Profile", "state": {"type": ":Profile", "entries": [{"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "isPublic", "value": {"type": ":Boolean", "value": true}}, {"key": "team", "value": {"type": ":Tag", "value": "red"}}]}}, {"key": "level", "value": {"type": ":Number.int64", "value": "12"}}, {"key": "name", "value": {"type": ":Text", "value": "ada"}}]}, "self": {"type": ":Handle", "value": "@Profile:4"}, "party": {"type": ":Map", "entries": [{"key": "team", "value": {"type": ":Tag", "value": "red"}}, {"key": "level", "value": {"type": ":Number.int64", "value": "20"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: another tag hides the entry

A red profile is hidden from a blue party.

### Case description

```yaml
gesBlock: case
id: network-visibility-tag-other
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party team: :Tag(#red, #blue)\n  party level: :Number integer between 0 and 99\n  server publishes :Lobby reliable\n  server owns @Profile visible where card.team = party.team and level <= party.level\n}\n"]
  network: "Account"
  visible: {"store": "Profile", "state": {"type": ":Profile", "entries": [{"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "isPublic", "value": {"type": ":Boolean", "value": true}}, {"key": "team", "value": {"type": ":Tag", "value": "red"}}]}}, {"key": "level", "value": {"type": ":Number.int64", "value": "12"}}, {"key": "name", "value": {"type": ":Text", "value": "ada"}}]}, "self": {"type": ":Handle", "value": "@Profile:4"}, "party": {"type": ":Map", "entries": [{"key": "team", "value": {"type": ":Tag", "value": "blue"}}, {"key": "level", "value": {"type": ":Number.int64", "value": "20"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": false}
```

---

## Test: a rule reads the full state

The rule reads the computed field `senior` and the stored field `self`, written in backticks, which the view `:ProfileName` does not share; the computed field is derived from the state.

### Case description

```yaml
gesBlock: case
id: network-visibility-full-state
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nprojection :ProfileName of :Profile as { name }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99, senior: :Boolean computed by level >= 10, self: :Boolean }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  server publishes :Lobby reliable\n  server owns @Profile as :ProfileName visible where senior and `self`\n}\n"]
  network: "Account"
  visible: {"store": "Profile", "state": {"type": ":Profile", "entries": [{"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "isPublic", "value": {"type": ":Boolean", "value": true}}, {"key": "team", "value": {"type": ":Tag", "value": "red"}}]}}, {"key": "level", "value": {"type": ":Number.int64", "value": "12"}}, {"key": "name", "value": {"type": ":Text", "value": "ada"}}, {"key": "self", "value": {"type": ":Boolean", "value": true}}]}, "self": {"type": ":Handle", "value": "@Profile:4"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: visible takes where

`visible` without `where` is `schema.syntax`.

### Case description

```yaml
gesBlock: case
id: network-visibility-without-where
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  server publishes :Lobby reliable\n  server owns @Profile visible card.isPublic\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 7, "column": 32}}
```

---

## Test: a party value has a type

`party viewer` without `:` and a type is `schema.syntax`.

### Case description

```yaml
gesBlock: case
id: network-party-without-type
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer\n  server publishes :Lobby reliable\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 6, "column": 15}}
```

---

## Test: a party value takes no marker

A party value is absent until it is set, so `optional` after its type is `schema.syntax`.

### Case description

```yaml
gesBlock: case
id: network-party-optional
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile optional\n  server publishes :Lobby reliable\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 6, "column": 26}}
```

---

## Test: a party value takes no default

`default` after a party value's type is `schema.syntax`.

### Case description

```yaml
gesBlock: case
id: network-party-default
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party admin: :Boolean default false\n  server publishes :Lobby reliable\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 6, "column": 25}}
```

---

## Test: party reads a party value with a name

A bare `party` is `schema.invalidExpression`; a field named `party` is written in backticks.

### Case description

```yaml
gesBlock: case
id: network-party-bare
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  server publishes :Lobby reliable\n  server owns @Profile visible where party\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 7, "column": 38}}
```

---

## Test: only an owns route has a rule

`visible where` after a `sends` route is `schema.invalidRoute`.

### Case description

```yaml
gesBlock: case
id: network-visibility-on-sends
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  server publishes :Lobby reliable visible where true\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 6, "column": 36}}
```

---

## Test: a subscribes route has no rule

`visible where` after a `subscribes` route is `schema.invalidRoute`.

### Case description

```yaml
gesBlock: case
id: network-visibility-on-subscribes
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  server publishes :Lobby reliable\n  server owns @Profile\n  client subscribes @Profile visible where card.isPublic\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 8, "column": 30}}
```

---

## Test: a rule needs state

A rule on an owned type without state is `schema.invalidRoute` at `visible`.

### Case description

```yaml
gesBlock: case
id: network-visibility-stateless
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nhandle @Seat with id :Number integer between 0 and 9\nnetwork :Account as {\n  server publishes :Lobby reliable\n  server owns @Seat visible where true\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 8, "column": 21}}
```

---

## Test: a rule over a type with an attached store

A type with a rule whose attached type has a store in the network is `schema.invalidRoute` at `visible`.

### Case description

```yaml
gesBlock: case
id: network-visibility-attached
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nschema :Badge as { label: :Text max 8 }\nhandle @ProfileBadge of :Badge attached to @Profile with part :Number integer between 0 and 3\nnetwork :Account as {\n  server publishes :Lobby reliable\n  server owns @Profile visible where card.isPublic\n  client subscribes @ProfileBadge\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 9, "column": 24}}
```

---

## Test: a party value is no Text

A party value of type `:Text` is `schema.invalidRoute` at the type.

### Case description

```yaml
gesBlock: case
id: network-party-text
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party name: :Text max 16\n  server publishes :Lobby reliable\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 6, "column": 15}}
```

---

## Test: a party handle has no version

`@Profile~` as a party value's type is `schema.invalidRoute`.

### Case description

```yaml
gesBlock: case
id: network-party-pinned
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile~\n  server publishes :Lobby reliable\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 6, "column": 17}}
```

---

## Test: a party tag is closed

An open `:Tag max 8` is `schema.invalidRoute`.

### Case description

```yaml
gesBlock: case
id: network-party-open-tag
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party team: :Tag max 8\n  server publishes :Lobby reliable\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 6, "column": 15}}
```

---

## Test: a party number has no step

A party number with `step` is `schema.invalidRoute`.

### Case description

```yaml
gesBlock: case
id: network-party-step
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party level: :Number between 0 and 99 step 0.5\n  server publishes :Lobby reliable\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 6, "column": 16}}
```

---

## Test: a party value is no List

A List of handles is `schema.invalidRoute`.

### Case description

```yaml
gesBlock: case
id: network-party-list
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party squad: :List(@Profile) max 4\n  server publishes :Lobby reliable\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 6, "column": 16}}
```

---

## Test: a party value is named once

Two party values `viewer` are `schema.duplicateName` at the second.

### Case description

```yaml
gesBlock: case
id: network-party-duplicate
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  party viewer: :Boolean\n  server publishes :Lobby reliable\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 7, "column": 9}}
```

---

## Test: a party handle type is declared

A party value of an undeclared handle type is `schema.unknownName`.

### Case description

```yaml
gesBlock: case
id: network-party-unknown-handle
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Player\n  server publishes :Lobby reliable\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 6, "column": 17}}
```

---

## Test: a rule reads declared party values

`party.owner` names no party value, `schema.unknownName`.

### Case description

```yaml
gesBlock: case
id: network-party-unknown
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  server publishes :Lobby reliable\n  server owns @Profile visible where self = party.owner\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 8, "column": 45}}
```

---

## Test: a rule names state fields

`hidden` is no field of the state, `schema.unknownName`.

### Case description

```yaml
gesBlock: case
id: network-visibility-view-field
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  server publishes :Lobby reliable\n  server owns @Profile visible where hidden\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 7, "column": 38}}
```

---

## Test: a rule is a Boolean

A rule that gives a Number is `schema.invalidExpression`.

### Case description

```yaml
gesBlock: case
id: network-visibility-number
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  server publishes :Lobby reliable\n  server owns @Profile visible where level + 1\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 7, "column": 38}}
```

---

## Test: self compares with handles of its type

`self = party.seat` compares `@Profile` with `@Seat`, `schema.invalidExpression`.

### Case description

```yaml
gesBlock: case
id: network-visibility-handle-types
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nhandle @Seat with id :Number integer between 0 and 9\nnetwork :Account as {\n  party seat: @Seat\n  server publishes :Lobby reliable\n  server owns @Profile visible where self = party.seat\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 9, "column": 45}}
```

---

## Test: party handles take no order

`party.viewer < self` orders handles, `schema.invalidExpression`.

### Case description

```yaml
gesBlock: case
id: network-visibility-party-order
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  server publishes :Lobby reliable\n  server owns @Profile visible where party.viewer < self\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 8, "column": 38}}
```

---

## Test: a rule reads meta members of handles

A meta member writes `(meta name value)` around the prefix form of its handle: `self`, a party value or a handle field, and `@root` of any of them again a handle with meta members of its own.

### Case description

```yaml
gesBlock: case
id: network-visibility-meta
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@root = party.guild or self.@part < 5 and self.@root.@id > party.banner.@root.@id or party.banner.@part = self.@part or backup.@root has value and backup.@root <> party.account\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute server publishes Lobby reliable 0 2588d3a9ed271c60\nparty account @Account\nparty guild @Guild\nparty banner @Banner\nparty level Number integer between 0e0 999e0\nowns server Vault c46454e9364ffb2e 07919de3cca4e0ff visible (or (or (or (equal (meta root (self)) (party guild)) (and (less (meta part (self)) (number 5e0)) (greater (meta id (meta root (self))) (meta id (meta root (party banner)))))) (equal (meta part (party banner)) (meta part (self)))) (and (hasValue (meta root (field backup))) (notEqual (meta root (field backup)) (party account))))\nstore Vault server Slots d37f729e35192ed9\n", "hash": "104f81f3c5e486ae"}}
```

---

## Test: a root is equal to its handle

The party account is the root of the entry, so the rule is true.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-owner
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Loadout visible where self.@root = party.account\n}\n"]
  network: "Game"
  visible: {"store": "Loadout", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Loadout:ann"}, "party": {"type": ":Map", "entries": [{"key": "account", "value": {"type": ":Handle", "value": "@Account:ann"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: a root differs from another handle of its type

The party account is another root, so the rule is false.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-stranger
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Loadout visible where self.@root = party.account\n}\n"]
  network: "Game"
  visible: {"store": "Loadout", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Loadout:ann"}, "party": {"type": ":Map", "entries": [{"key": "account", "value": {"type": ":Handle", "value": "@Account:bob"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": false}
```

---

## Test: a root compares with nothing while the party value is unset

Without an account the comparison gives nothing, which hides the entry.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-unset
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Loadout visible where self.@root = party.account\n}\n"]
  network: "Game"
  visible: {"store": "Loadout", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Loadout:ann"}, "party": {"type": ":Map", "entries": []}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": false}
```

---

## Test: a negated root comparison hides while the party value is unset

`not` of nothing is nothing, so the entry stays hidden until the account is set.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-negated-unset
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Loadout visible where not (self.@root = party.account)\n}\n"]
  network: "Game"
  visible: {"store": "Loadout", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Loadout:ann"}, "party": {"type": ":Map", "entries": []}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": false}
```

---

## Test: a negated root comparison shows to another party

`not` of false is true.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-negated-stranger
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Loadout visible where self.@root <> party.account\n}\n"]
  network: "Game"
  visible: {"store": "Loadout", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Loadout:ann"}, "party": {"type": ":Map", "entries": [{"key": "account", "value": {"type": ":Handle", "value": "@Account:bob"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: a root of a type with a part leaves the part out

`@Vault:7/3` and `@Vault:7/4` share the root `@Guild:7`.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-part
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@root = party.guild\n}\n"]
  network: "Game"
  visible: {"store": "Vault", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Vault:7/3"}, "party": {"type": ":Map", "entries": [{"key": "guild", "value": {"type": ":Handle", "value": "@Guild:7"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: two roots compare

The roots of a keyed handle and of an attached one are handles of one type, whatever their parts.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-root
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@root = party.banner.@root\n}\n"]
  network: "Game"
  visible: {"store": "Vault", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Vault:7/3"}, "party": {"type": ":Map", "entries": [{"key": "banner", "value": {"type": ":Handle", "value": "@Banner:7/9"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: the id of a root is a Number

`self.@root.@id` of `@Vault:7/3` is 7.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-id
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@root.@id < party.level\n}\n"]
  network: "Game"
  visible: {"store": "Vault", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Vault:7/3"}, "party": {"type": ":Map", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "8"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: the id of a party value is a Number

`party.guild.@id` is 7, which is not below itself.

### Case description

```yaml
gesBlock: case
id: network-visibility-party-id
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where party.guild.@id < self.@root.@id\n}\n"]
  network: "Game"
  visible: {"store": "Vault", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Vault:7/3"}, "party": {"type": ":Map", "entries": [{"key": "guild", "value": {"type": ":Handle", "value": "@Guild:7"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": false}
```

---

## Test: a part is a Number

`self.@part` of `@Vault:7/3` is 3.

### Case description

```yaml
gesBlock: case
id: network-visibility-part
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@part + 1 = party.banner.@part\n}\n"]
  network: "Game"
  visible: {"store": "Vault", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Vault:7/3"}, "party": {"type": ":Map", "entries": [{"key": "banner", "value": {"type": ":Handle", "value": "@Banner:1/4"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: a part of an unset party value is nothing

The comparison gives nothing and hides the entry.

### Case description

```yaml
gesBlock: case
id: network-visibility-part-unset
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@part <> party.banner.@part\n}\n"]
  network: "Game"
  visible: {"store": "Vault", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Vault:7/3"}, "party": {"type": ":Map", "entries": []}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": false}
```

---

## Test: a meta member of an unset party value takes a fallback

`default` replaces the nothing of `party.banner.@part` by 3.

### Case description

```yaml
gesBlock: case
id: network-visibility-part-default
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@part = (party.banner.@part default 3)\n}\n"]
  network: "Game"
  visible: {"store": "Vault", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Vault:7/3"}, "party": {"type": ":Map", "entries": []}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: the root of a handle field

A handle field allows the same members; the guard proves the optional field present.

### Case description

```yaml
gesBlock: case
id: network-visibility-field-root
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where backup has value and backup.@root = party.account\n}\n"]
  network: "Game"
  visible: {"store": "Vault", "state": {"type": ":Slots", "entries": [{"key": "backup", "value": {"type": ":Handle", "value": "@Loadout:ann~5"}}, {"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Vault:7/3"}, "party": {"type": ":Map", "entries": [{"key": "account", "value": {"type": ":Handle", "value": "@Account:ann"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: the root of an absent handle field

The guard is false, which hides the entry.

### Case description

```yaml
gesBlock: case
id: network-visibility-field-root-absent
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where backup has value and backup.@root = party.account\n}\n"]
  network: "Game"
  visible: {"store": "Vault", "state": {"type": ":Slots", "entries": [{"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Vault:7/3"}, "party": {"type": ":Map", "entries": [{"key": "account", "value": {"type": ":Handle", "value": "@Account:ann"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": false}
```

---

## Test: has value of a root proves its handle

`backup.@root has value` guards `backup` as `backup has value` does.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-has-value
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where backup.@root has value and backup.@root = party.account\n}\n"]
  network: "Game"
  visible: {"store": "Vault", "state": {"type": ":Slots", "entries": [{"key": "backup", "value": {"type": ":Handle", "value": "@Loadout:ann"}}, {"key": "shared", "value": {"type": ":Boolean", "value": false}}]}, "self": {"type": ":Handle", "value": "@Vault:7/3"}, "party": {"type": ":Map", "entries": [{"key": "account", "value": {"type": ":Handle", "value": "@Account:ann"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"visible": true}
```

---

## Test: the root of an optional handle field needs a guard

An unguarded optional handle field may be absent, `schema.computedMayBeAbsent`.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-unguarded
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where backup.@root = party.account\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.computedMayBeAbsent", "line": 15, "column": 44}}
```

---

## Test: a root compares with handles of its type only

The root of `@Vault` is a `@Guild`, not an `@Account`.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-other-type
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@root = party.account\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 15, "column": 49}}
```

---

## Test: a handle is not its root

`self` is a `@Vault`, its root a `@Guild`.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-self
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@root = self\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 15, "column": 49}}
```

---

## Test: a type without a root has no @root

`@Guild` is a root itself.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-missing
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where party.guild.@root = party.guild\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 15, "column": 49}}
```

---

## Test: a root has no root

A root never has a root of its own.

### Case description

```yaml
gesBlock: case
id: network-visibility-root-twice
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@root.@root = party.guild\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 15, "column": 48}}
```

---

## Test: a Text id is not read

No expression reads a Text, so `@id` of an `@Account` is an error; the handles compare instead.

### Case description

```yaml
gesBlock: case
id: network-visibility-id-text
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Loadout visible where self.@root.@id = party.account.@id\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 15, "column": 50}}
```

---

## Test: a type with a root has no id of its own

The id of `@Vault` is its root’s, read as `self.@root.@id`.

### Case description

```yaml
gesBlock: case
id: network-visibility-id-rooted
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@id = 7\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 15, "column": 42}}
```

---

## Test: a Text part is not read

The part of `@Chest` is a Text.

### Case description

```yaml
gesBlock: case
id: network-visibility-part-text
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Chest visible where self.@part = 1\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 15, "column": 42}}
```

---

## Test: a type without a part has no @part

`@Loadout` is one per account.

### Case description

```yaml
gesBlock: case
id: network-visibility-part-missing
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Loadout visible where self.@part = 1\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 15, "column": 44}}
```

---

## Test: a rule reads no other meta member

`@version` needs the entry’s state, which a rule tests as a whole.

### Case description

```yaml
gesBlock: case
id: network-visibility-meta-version
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@version = 1\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 15, "column": 42}}
```

---

## Test: a meta member belongs to a handle

`party.level` is a Number.

### Case description

```yaml
gesBlock: case
id: network-visibility-meta-number
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where party.level.@id = 1\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 15, "column": 49}}
```

---

## Test: a meta member stands directly after its point

`.@` without a lowercase name is `schema.syntax`.

### Case description

```yaml
gesBlock: case
id: network-visibility-meta-name
schemaApi:
  sources: ["schema :Slots as { shared: :Boolean, backup: @Loadout optional }\nhandle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout of :Slots keyed by @Account versioned by revision max 100\nhandle @Vault of :Slots keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest of :Slots keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Game as {\n  party account: @Account\n  party guild: @Guild\n  party banner: @Banner\n  party level: :Number integer between 0 and 999\n  server publishes :Lobby reliable\n  server owns @Vault visible where self.@Root = party.guild\n}\n"]
  network: "Game"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 15, "column": 40}}
```

---

## Test: meta members belong to visibility rules

A computed field reads no meta member of a handle field, as it reads no `self`.

### Case description

```yaml
gesBlock: case
id: network-meta-in-computed
schemaApi:
  sources: ["handle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout keyed by @Account versioned by revision max 100\nhandle @Vault keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nschema :Card as { vault: @Vault, guild: @Guild, mine: :Boolean computed by vault.@root = guild }\n"]
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 7, "column": 83}}
```

---

## Test: meta members belong to visibility rules, not to projections

The rule of a filtered projection reads no meta member.

### Case description

```yaml
gesBlock: case
id: network-meta-in-filter
schemaApi:
  sources: ["handle @Account with id :Text max 32\nhandle @Guild with id :Number integer between 0 and 999\nhandle @Loadout keyed by @Account versioned by revision max 100\nhandle @Vault keyed by @Guild with part :Number integer between 0 and 9\nhandle @Chest keyed by @Account with part :Text max 8\nhandle @Banner attached to @Guild with part :Number integer between 0 and 9\nschema :Card as { vault: @Vault, level: :Number }\nprojection :Low of :Card as { level } where vault.@part < 5\n"]
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 8, "column": 52}}
```

---

## Test: self belongs to visibility rules

`self` in a computed field is `schema.invalidExpression`.

### Case description

```yaml
gesBlock: case
id: network-self-in-computed
schemaApi:
  sources: ["schema :Card as { open: :Boolean, mine: :Boolean computed by self = self }\n"]
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 62}}
```

---

## Test: party belongs to visibility rules

`party.viewer` in a computed field is `schema.invalidExpression`.

### Case description

```yaml
gesBlock: case
id: network-party-in-computed
schemaApi:
  sources: ["schema :Card as { open: :Boolean, mine: :Boolean computed by open or party.admin }\n"]
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 70}}
```

---

## Test: party belongs to visibility rules, not to projections

`party.admin` in a filtered projection's rule is `schema.invalidExpression`.

### Case description

```yaml
gesBlock: case
id: network-party-in-filter
schemaApi:
  sources: ["schema :Card as { open: :Boolean }\nprojection :OpenCard of :Card where open or party.admin\n"]
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 2, "column": 45}}
```

---

## Test: state reads keep their guard

An optional state field read without a guard is `schema.computedMayBeAbsent`, unlike a party read.

### Case description

```yaml
gesBlock: case
id: network-visibility-may-be-absent
schemaApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard, level: :Number integer between 0 and 99, hidden: :Boolean optional }\nhandle @Profile of :Profile with id :Number integer between 0 and 999 versioned by revision max 100\nwire schema :Lobby as { count: :Number integer between 0 and 99 }\nnetwork :Account as {\n  party viewer: @Profile\n  server publishes :Lobby reliable\n  server owns @Profile visible where hidden or self = party.viewer\n}\n"]
  network: "Account"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.computedMayBeAbsent", "line": 8, "column": 38}}
```
