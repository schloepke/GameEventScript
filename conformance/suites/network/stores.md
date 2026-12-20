---
formatVersion: 1
suiteId: network.stores
title: GES network stores
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network stores

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies [stores](../../../specs/Network.md#stores), [sending state](../../../specs/Network.md#sending-state)
and [store frames](../../../specs/Network.md#store-frames) with the [entry deltas](../../../specs/Schemas.md#entry-deltas)
they carry. Traces follow the [session suite](sessions.md); a store adds `<side> store <index>` for an updated store,
followed by `<side> storeChange changed <id>[ <part>]` per entry a fill changed (see the
[subscription suite](subscriptions.md)) and by the [cache view](../../../specs/Network.md#cache-updates) as
`<side> cacheAdded|cacheChanged|cacheRemoved|cacheEvicted <id>[ <part>]`, one line per entry in that order of lists, a
`cacheRemoved` line followed by the entry's [removal reason](../../../specs/Network.md#removal-reasons),
`<side> fetch <status>` and `<side> resolve <status>` for the calls, and for a read step `<side> cache <type> <count>`
followed by `<side> entry <id>[ <part>] <version> <value JSON>` per entry, where the version is the native version or `-`.
[Change requests](../../../specs/Network.md#change-requests) add `<side> change sent` for a sent request,
`<side> changeRequested <index> <author> <transaction> <count>[ overwrite]` followed by
`<side> operation <verb> <type> <id>[ <part>]|- <field>|- <index> <operand JSON>[ <base>]` per operation for a received
one, where a base is `absent`, `bytes:<hex>` or `hash:<16 hex digits>`,
`<side> proposal <id>[ <part>] <proposed value JSON> <field paths joined by ,>|-` for each entry an owner host without a
Program (an `own` step with `decide: host`) proposes to its accepting participant, `<side> answer <status>` for an answer and `<side> changeAnswered <index> <transaction> applied|<reason> <detail>|-[ <conflicts>][ issues <operation>:<detail>|-,...]`
for a received answer, with the number of parked conflicts and the [issues](../../../specs/HostRuntime.md#answer-issues)
when there are any. An `answer` step may name `issues`, each `{ operation, detail }` with an optional detail, which the side's
`AnswerChange` takes.
[Compensations](../../../specs/Network.md#change-requests) add `<side> compensation sent` for a sent compensation,
`<side> compensationRequested <index> <author> <transaction> <type>` for a received one,
`<side> compensation answered` for an answer and `<side> compensationAnswered <index> <transaction> compensated|<reason>`
for a received answer.
[Party values](../../../specs/Network.md#party-values) add `<side> setParty` for values set on the side's connection, and
an owner that traces them adds `<side> partyValues <id> <value JSON>` for each resolve call after the step; the
[visibility rules](../../../specs/Network.md#visibility-rules) of its stores decide what the other side sees.

---

## Test: A fetch syncs the index and loads the entries of one module

The receiver asks for the index of module `fleet`; the owner answers with identity and content hash of `fleet.alpha` and `fleet.beta` and leaves out `home.gamma`. The receiver requests both entries and its cache holds the projection `:UnitPublic`. A second fetch after a change of `fleet.beta` loads that entry alone.

### Case description

```yaml
gesBlock: case
id: fetch-module
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\", mass: 10])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}, {"id": "home.gamma", "state": ":Record(\"Composition\", [name: \"gamma\"])"}]}}
    - {"fetch": {"side": "client", "type": "Unit", "module": "fleet"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Unit"}}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\", mass: 11])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"bravo\"])"}, {"id": "home.gamma", "state": ":Record(\"Composition\", [name: \"gamma\"])"}]}}
    - {"fetch": {"side": "client", "type": "Unit", "module": "fleet"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Unit"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client fetch queued"
    - "client store 4"
    - "client cacheAdded fleet.alpha"
    - "client cacheAdded fleet.beta"
    - "client cache Unit 2"
    - "client entry fleet.alpha 711ee0a1ee95cc4dd290d4d8e5629853eca0d2e26033ab5d1fc4ff87c82fd47a {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client entry fleet.beta e1a443788de3d6d91b6a6d7aa58e7df8f793246c02638fabf8a088daf6db921f {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"beta\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client fetch queued"
    - "client store 4"
    - "client storeChange changed fleet.beta"
    - "client cacheChanged fleet.beta"
    - "client cache Unit 2"
    - "client entry fleet.alpha 711ee0a1ee95cc4dd290d4d8e5629853eca0d2e26033ab5d1fc4ff87c82fd47a {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client entry fleet.beta 8957f3d71b74cff6ba74a55921cd42aa55d7ccfc607941c1b07d3c4f752a2b7f {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"bravo\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A resolve reports missing and invisible objects

The receiver resolves three identities in one batch: one the owner has, one it does not know and one the receiving party may not see. The cache holds only the first.

### Case description

```yaml
gesBlock: case
id: resolve-missing
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.hidden", "state": ":Record(\"Composition\", [name: \"hidden\"])", "visible": false}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.alpha"}, {"type": "Unit", "id": "fleet.none"}, {"type": "Unit", "id": "fleet.hidden"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Unit"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client resolve queued"
    - "client store 4"
    - "client cacheAdded fleet.alpha"
    - "client cache Unit 1"
    - "client entry fleet.alpha 711ee0a1ee95cc4dd290d4d8e5629853eca0d2e26033ab5d1fc4ff87c82fd47a {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A removed entry carries its reason

The receiver fetches four entries of module `fleet`. The owner then drops `fleet.beta` and hides `fleet.gamma`; a resolve
of both removes them with the owner's answers `missing` and `notVisible`. After the owner also drops `fleet.delta`, a
second fetch removes it as `unlisted`, since an index does not tell why it leaves an entry out.

### Case description

```yaml
gesBlock: case
id: removal-reasons
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}, {"id": "fleet.delta", "state": ":Record(\"Composition\", [name: \"delta\"])"}, {"id": "fleet.gamma", "state": ":Record(\"Composition\", [name: \"gamma\"])"}]}}
    - {"fetch": {"side": "client", "type": "Unit", "module": "fleet"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.delta", "state": ":Record(\"Composition\", [name: \"delta\"])"}, {"id": "fleet.gamma", "state": ":Record(\"Composition\", [name: \"gamma\"])", "visible": false}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.beta"}, {"type": "Unit", "id": "fleet.gamma"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"fetch": {"side": "client", "type": "Unit", "module": "fleet"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Unit"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client fetch queued"
    - "client store 4"
    - "client cacheAdded fleet.alpha"
    - "client cacheAdded fleet.beta"
    - "client cacheAdded fleet.delta"
    - "client cacheAdded fleet.gamma"
    - "client resolve queued"
    - "client store 4"
    - "client cacheRemoved fleet.beta missing"
    - "client cacheRemoved fleet.gamma notVisible"
    - "client fetch queued"
    - "client store 4"
    - "client cacheRemoved fleet.delta unlisted"
    - "client cache Unit 1"
    - "client entry fleet.alpha 711ee0a1ee95cc4dd290d4d8e5629853eca0d2e26033ab5d1fc4ff87c82fd47a {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: An entry form removed carries the reason removed

The owner answers a resolve of an entry it dropped with `missing`; the receiver receives the same packet with the entry
form `removed` instead and removes the entry with that reason.

### Case description

```yaml
gesBlock: case
id: removal-reason-removed
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.alpha"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "objects": []}}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.alpha"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"receive": {"side": "client", "bytes": "050301000100010000000801000011110301000b666c6565742e616c7068610203"}}
    - {"read": {"side": "client", "type": "Unit"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01c013ec76c44d3ce4034dc1715d6b328ef81d5985cdfa78aa3135c95c14c9292ff28080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client resolve queued"
    - "client packet 050200000800000010100201000b666c6565742e616c70686102"
    - "server packet 05030000000000000000080000005a5a0301000b666c6565742e616c7068610200074731db278e4ed852c633bab256a65520949992e0477fd3eba4e808b361c4a20220711ee0a1ee95cc4dd290d4d8e5629853eca0d2e26033ab5d1fc4ff87c82fd47a06258c0d0e2d0c"
    - "client store 4"
    - "client cacheAdded fleet.alpha"
    - "client resolve queued"
    - "client packet 050301000000000000000801000010100201000b666c6565742e616c70686102"
    - "server packet 050301000100010000000801000011110301000b666c6565742e616c7068610204"
    - "client store 4"
    - "client cacheRemoved fleet.alpha removed"
    - "client cache Unit 0"
```

---

## Test: Sending state sends what the receiver lacks before the message

A message naming `@Drone` 1 and 2 brings both entries first; the same message again sends no entry; after a new revision of drone 2 only its entry travels again, as a delta.

### Case description

```yaml
gesBlock: case
id: sending-state
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\", mass: 1])", "revision": 1}, {"id": 2, "state": ":Record(\"Composition\", [name: \"two\", mass: 2])", "revision": 1}]}}
    - {"send": {"side": "server", "route": 0, "payload": "0604"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Drone"}}
    - {"send": {"side": "server", "route": 0, "payload": "0604"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\", mass: 1])", "revision": 1}, {"id": 2, "state": ":Record(\"Composition\", [name: \"two\", mass: 22])", "revision": 2}]}}
    - {"send": {"side": "server", "route": 0, "payload": "0604"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Drone"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server send queued"
    - "client store 0"
    - "client cacheAdded 1"
    - "client cacheAdded 2"
    - "client message 0 0604"
    - "client cache Drone 2"
    - "client entry 1 1 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 1 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"two\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
    - "server send queued"
    - "client message 0 0604"
    - "server send queued"
    - "client store 0"
    - "client storeChange changed 2"
    - "client cacheChanged 2"
    - "client message 0 0604"
    - "client cache Drone 2"
    - "client entry 1 1 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 2 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"22\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"two\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A refused send sends no state

With `maxSendQueueBytes` 1 the message naming `@Drone` 1 and 2 does not fit; `send` reports `queueFull` and the entries stay unsent.

### Case description

```yaml
gesBlock: case
id: sending-state-refused
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  options: {"maxSendQueueBytes": 1}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\", mass: 1])", "revision": 1}, {"id": 2, "state": ":Record(\"Composition\", [name: \"two\", mass: 2])", "revision": 1}]}}
    - {"send": {"side": "server", "route": 0, "payload": "0604"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Drone"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server send queueFull"
    - "client cache Drone 0"
```

---

## Test: Store frames that do not fit refuse the send

With `maxSendQueueBytes` 2 the message naming `@Drone` 1 and 2 fits but its entries do not; `send` reports `queueFull` and neither the entries nor the message travel.

### Case description

```yaml
gesBlock: case
id: sending-state-frames-refused
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  options: {"maxSendQueueBytes": 2}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\", mass: 1])", "revision": 1}, {"id": 2, "state": ":Record(\"Composition\", [name: \"two\", mass: 2])", "revision": 1}]}}
    - {"send": {"side": "server", "route": 0, "payload": "0604"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Drone"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server send queueFull"
    - "client cache Drone 0"
```

---

## Test: Every handle form travels

A message with a projected `@Unit`, an attached `@Body` without part, an attached `@Slot` with part, a keyed `@Stats` with part and a keyed `@Mind` without part sends the states of `@Unit` and `@Stats`. Attached types have no store of their own, so `@Body` and `@Slot` send no state, and `@Mind` does not send state.

### Case description

```yaml
gesBlock: case
id: handle-forms
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\"])", "revision": 4}]}}
    - {"own": {"side": "server", "type": "Stats", "objects": [{"id": 4, "part": 1, "state": ":Record(\"Brain\", [level: 6])", "revision": 2}]}}
    - {"own": {"side": "server", "type": "Mind", "objects": [{"id": 4, "state": ":Record(\"Brain\", [level: 1])"}]}}
    - {"send": {"side": "server", "route": 1, "payload": "8b195b59199d4b181b1c5a586031632b2ba373096383430b130280200000"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Unit"}}
    - {"read": {"side": "client", "type": "Drone"}}
    - {"read": {"side": "client", "type": "Stats"}}
    - {"read": {"side": "client", "type": "Mind"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server send queued"
    - "client store 2"
    - "client cacheAdded 4 1"
    - "client store 4"
    - "client cacheAdded fleet.alpha"
    - "client message 1 8b195b59199d4b181b1c5a586031632b2ba373096383430b130280200000"
    - "client cache Unit 1"
    - "client entry fleet.alpha 711ee0a1ee95cc4dd290d4d8e5629853eca0d2e26033ab5d1fc4ff87c82fd47a {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Drone 0"
    - "client cache Stats 1"
    - "client entry 4 1 2 {\"value\":{\"entries\":[{\"key\":\"level\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"6\"}}],\"name\":\"Brain\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Mind 0"
```

---

## Test: A Map keyed by handles sends the state of its keys

The `keys` field of `:Mixed` is a Map keyed by `@Drone`; a message with drone 1 as its key brings the entry of drone 1 first.

### Case description

```yaml
gesBlock: case
id: handle-map-keys
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nwire schema :Inner as { drone: @Drone }\nwire schema :Mixed as { keys: :Map(@Drone → :Number integer between 0 and 9) max 2, values: :Map(@Target → @Unit(:UnitPublic)) max 2, either: @Drone | :Nothing, maybe: @Unit(:UnitPublic) optional, inner: :Inner optional }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server sends :Mixed reliable\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\"])", "revision": 4}]}}
    - {"send": {"side": "server", "route": 3, "payload": "058600"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Unit"}}
    - {"read": {"side": "client", "type": "Drone"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server send queued"
    - "client store 0"
    - "client cacheAdded 1"
    - "client message 3 058600"
    - "client cache Unit 0"
    - "client cache Drone 1"
    - "client entry 1 4 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: Handles as Map values send their state

The `values` field maps `@Target` 2, which the client owns, to `@Unit` `fleet.alpha`; only the entry of the unit travels.

### Case description

```yaml
gesBlock: case
id: handle-map-values
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nwire schema :Inner as { drone: @Drone }\nwire schema :Mixed as { keys: :Map(@Drone → :Number integer between 0 and 9) max 2, values: :Map(@Target → @Unit(:UnitPublic)) max 2, either: @Drone | :Nothing, maybe: @Unit(:UnitPublic) optional, inner: :Inner optional }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server sends :Mixed reliable\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\"])", "revision": 4}]}}
    - {"send": {"side": "server", "route": 3, "payload": "2400b098b19595d1b984b1c1a18505"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Unit"}}
    - {"read": {"side": "client", "type": "Drone"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server send queued"
    - "client store 4"
    - "client cacheAdded fleet.alpha"
    - "client message 3 2400b098b19595d1b984b1c1a18505"
    - "client cache Unit 1"
    - "client entry fleet.alpha 711ee0a1ee95cc4dd290d4d8e5629853eca0d2e26033ab5d1fc4ff87c82fd47a {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Drone 0"
```

---

## Test: A handle in a union sends its state

The `either` field holds `@Drone` 1 instead of `:Nothing`; the entry of drone 1 travels first.

### Case description

```yaml
gesBlock: case
id: handle-union
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nwire schema :Inner as { drone: @Drone }\nwire schema :Mixed as { keys: :Map(@Drone → :Number integer between 0 and 9) max 2, values: :Map(@Target → @Unit(:UnitPublic)) max 2, either: @Drone | :Nothing, maybe: @Unit(:UnitPublic) optional, inner: :Inner optional }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server sends :Mixed reliable\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\"])", "revision": 4}]}}
    - {"send": {"side": "server", "route": 3, "payload": "2000"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Unit"}}
    - {"read": {"side": "client", "type": "Drone"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server send queued"
    - "client store 0"
    - "client cacheAdded 1"
    - "client message 3 2000"
    - "client cache Unit 0"
    - "client cache Drone 1"
    - "client entry 1 4 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A handle in an optional field sends its state

The optional `maybe` field holds `@Unit` `fleet.alpha`; the entry of the unit travels first.

### Case description

```yaml
gesBlock: case
id: handle-optional
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nwire schema :Inner as { drone: @Drone }\nwire schema :Mixed as { keys: :Map(@Drone → :Number integer between 0 and 9) max 2, values: :Map(@Target → @Unit(:UnitPublic)) max 2, either: @Drone | :Nothing, maybe: @Unit(:UnitPublic) optional, inner: :Inner optional }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server sends :Mixed reliable\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\"])", "revision": 4}]}}
    - {"send": {"side": "server", "route": 3, "payload": "f062c6565646e712c606871606"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Unit"}}
    - {"read": {"side": "client", "type": "Drone"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server send queued"
    - "client store 4"
    - "client cacheAdded fleet.alpha"
    - "client message 3 f062c6565646e712c606871606"
    - "client cache Unit 1"
    - "client entry fleet.alpha 711ee0a1ee95cc4dd290d4d8e5629853eca0d2e26033ab5d1fc4ff87c82fd47a {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Drone 0"
```

---

## Test: A handle in a nested record sends its state

The optional `inner` field holds an `:Inner` record whose `drone` is `@Drone` 1; the entry of drone 1 travels first.

### Case description

```yaml
gesBlock: case
id: handle-nested-record
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nwire schema :Inner as { drone: @Drone }\nwire schema :Mixed as { keys: :Map(@Drone → :Number integer between 0 and 9) max 2, values: :Map(@Target → @Unit(:UnitPublic)) max 2, either: @Drone | :Nothing, maybe: @Unit(:UnitPublic) optional, inner: :Inner optional }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server sends :Mixed reliable\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\"])", "revision": 4}]}}
    - {"send": {"side": "server", "route": 3, "payload": "d000"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Unit"}}
    - {"read": {"side": "client", "type": "Drone"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server send queued"
    - "client store 0"
    - "client cacheAdded 1"
    - "client message 3 d000"
    - "client cache Unit 0"
    - "client cache Drone 1"
    - "client entry 1 4 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A latest message waits for earlier store frames

A latest publication right after a reliable message that sends state arrives after the store entries it may name.

### Case description

```yaml
gesBlock: case
id: latest-waits
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\"])", "revision": 1}]}}
    - {"subscribe": {"side": "server", "route": 2}}
    - {"send": {"side": "server", "route": 0, "payload": "0500"}}
    - {"publish": {"side": "server", "route": 2, "payload": "01"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server send queued"
    - "server publish queued"
    - "client store 0"
    - "client cacheAdded 1"
    - "client message 0 0500"
    - "client message 2 01"
```

---

## Test: A state outside the store's schema fails the store

An owner resolver that answers a state the view cannot encode closes the connection with `network.storeFailed`; the detail names the handle type, and the owner's closed event carries the error as its local cause.

### Case description

```yaml
gesBlock: case
id: store-failed
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": "1"}]}}
    - {"fetch": {"side": "client", "type": "Unit", "module": ""}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client fetch queued"
    - "client closed network.storeFailed peer \"Unit\""
    - "server closed network.storeFailed local \"Unit\" cause"
```

---

## Test: A resolver that throws fails the store and keeps its cause local

The owner's resolver answers `@Mind`, a type without `versioned by`, with a revision: the call rejects the version as an invalid argument and the resolver lets the error escape. The owner closes with `network.storeFailed`; the peer receives only the type name as detail, while the owner's own closed event carries the error as its cause, which the trace marks with `cause`.

### Case description

```yaml
gesBlock: case
id: store-resolver-throws
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Mind", "objects": [{"id": 4, "state": ":Record(\"Brain\", [level: 1])", "revision": 1}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Mind", "id": 4}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client resolve queued"
    - "client closed network.storeFailed peer \"Mind\""
    - "server closed network.storeFailed local \"Mind\" cause"
```

---

## Test: A receiver store beyond its limit closes the connection

With `maxStoreBytes` 8 the receiver's cache cannot hold the entry and closes with `network.queueFull`.

### Case description

```yaml
gesBlock: case
id: store-limit
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  clientOptions: {"maxStoreBytes": 8}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"fetch": {"side": "client", "type": "Unit", "module": ""}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client fetch queued"
    - "client closed network.queueFull local \"\""
    - "server closed network.queueFull peer \"\""
```

---

## Test: Unfinished indexes of several stores share the store limit

With `maxStoreBytes` 60 the receiver holds a first unfinished index page of 40 bytes for `@Unit`; a second one of 40
bytes for `@Drone` exceeds the limit of the connection and closes it with `network.queueFull`.

### Case description

```yaml
gesBlock: case
id: store-limit-across-stores
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  clientOptions: {"maxStoreBytes": 60}
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"fetch": {"side": "client", "type": "Unit", "module": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}}
    - {"fetch": {"side": "client", "type": "Drone", "module": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}}
    - {"receive": {"side": "client", "bytes": "0502000008000000282801246161616161616161616161616161616161616161616161616161616161616161616161610000"}}
    - {"receive": {"side": "client", "bytes": "0502010004010000282801246161616161616161616161616161616161616161616161616161616161616161616161610000"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01c013ec76c44d3ce4034dc1715d6b328ef81d5985cdfa78aa3135c95c14c9292ff28080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client fetch queued"
    - "client fetch queued"
    - "client closed network.queueFull local \"\""
```

---

## Test: A cache lists the keyed entries of a Text root

The client resolves two crew members of the ship `alpha` and one of `beta`. Listing the cache by the root `@Ship:alpha`
compares the root's Text id with the entries' ids and lists only the two of `alpha`.

### Case description

```yaml
gesBlock: case
id: list-text-root
networkApi:
  sources: ["schema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nhandle @Ship of :Contact with id :Text max 16\nhandle @Crew of :Brain keyed by @Ship with part :Number integer between 0 and 9\nwire schema :Hail as { crew: @Crew }\nnetwork :Fleet as {\n  server sends :Hail reliable\n  server owns @Crew\n}\n"]
  network: "Fleet"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Crew", "objects": [{"id": "alpha", "part": 1, "state": ":Record(\"Brain\", [level: 3])"}, {"id": "alpha", "part": 2, "state": ":Record(\"Brain\", [level: 4])"}, {"id": "beta", "part": 1, "state": ":Record(\"Brain\", [level: 5])"}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Crew", "id": "alpha", "part": 1}, {"type": "Crew", "id": "alpha", "part": 2}, {"type": "Crew", "id": "beta", "part": 1}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"list": {"side": "client", "type": "Crew", "root": {"type": "Ship", "id": "alpha"}}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client resolve queued"
    - "client store 0"
    - "client cacheAdded alpha 1"
    - "client cacheAdded alpha 2"
    - "client cacheAdded beta 1"
    - "client list 2"
    - "client listed alpha 1"
    - "client listed alpha 2"
```

---

## Test: Store calls of the wrong side are invalid

Only the owner registers objects and only the receiver fetches and resolves.

### Case description

```yaml
gesBlock: case
id: wrong-side
requires:
  optional: [network-client-stores]
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "client", "type": "Unit", "objects": []}}
    - {"fetch": {"side": "server", "type": "Unit", "module": ""}}
    - {"resolve": {"side": "server", "handles": [{"type": "Unit", "id": "x"}]}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client error invalidArgument"
    - "server error invalidArgument"
    - "server error invalidArgument"
```

---

## Test: The store frames on the wire

A fetch sends an index request on channel 8, the route count plus the store index plus one; the owner answers with the index, the receiver requests the entry and the owner sends it in full with its content hash. All of them are reliable frames.

### Case description

```yaml
gesBlock: case
id: store-frames
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"fetch": {"side": "client", "type": "Unit", "module": ""}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01c013ec76c44d3ce4034dc1715d6b328ef81d5985cdfa78aa3135c95c14c9292ff28080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client fetch queued"
    - "client packet 050200000800000002020000"
    - "server packet 0503000000000000000008000000323201000101000b666c6565742e616c70686102074731db278e4ed852c633bab256a65520949992e0477fd3eba4e808b361c4a2"
    - "client packet 050301000000000000000801000010100201000b666c6565742e616c70686102"
    - "server packet 05030100010001000000080100005a5a0301000b666c6565742e616c7068610200074731db278e4ed852c633bab256a65520949992e0477fd3eba4e808b361c4a20220711ee0a1ee95cc4dd290d4d8e5629853eca0d2e26033ab5d1fc4ff87c82fd47a06258c0d0e2d0c"
    - "client store 4"
    - "client cacheAdded fleet.alpha"
```

---

## Test: A state between steps travels rounded under the hash of its encoding

The owner answers `level: 12.34`, between the steps `12.3` and `12.4` of its schema, for a type versioned by revision
and one versioned by `hash(#ges)`. The entry hash is SHA-256 over the full record the owner encodes, which rounds to the
step, so the receiver accepts what it rebuilds and decodes `12.3`. The `hash(#ges)` entry carries as its native version the
content hash of that rounded state, which the receiver answers as the handle's version. The packets carry the entry
hashes: SHA-256 of the 2-byte record `7b00` in both entries, and the `hash(#ges)` entry its content hash with tag `2`.

### Case description

```yaml
gesBlock: case
id: store-rounded-state
networkApi:
  sources: ["schema :Gauge as { level: :Number between 0 and 100 step 0.1 }\nhandle @Meter of :Gauge with id :Text max 16 versioned by revision\nhandle @Dial of :Gauge with id :Text max 16 versioned by hash(#ges)\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Meter\n  server owns @Dial\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Meter", "objects": [{"id": "a", "state": ":Record(\"Gauge\", [level: 12.34])", "revision": 7}]}}
    - {"own": {"side": "server", "type": "Dial", "objects": [{"id": "a", "state": ":Record(\"Gauge\", [level: 12.34])"}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Meter", "id": "a"}, {"type": "Dial", "id": "a"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Meter"}}
    - {"read": {"side": "client", "type": "Dial"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01ccd4b58d141f49db011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client resolve queued"
    - "client packet 05020000020000000606020100016102030100000606020100016102"
    - "server packet 05030000000000000000020000004c4c030100016102004d74440c32c4fad5c28ebb6cf407a7d3433fbd7ae90cff66354d9353b200b5b70220584792b202f3d9cb8522e27daca1eded726d002468f574dd797e3833b547984e027b00030100002c2c030100016102004d74440c32c4fad5c28ebb6cf407a7d3433fbd7ae90cff66354d9353b200b5b7010e027b00"
    - "client store 0"
    - "client cacheAdded a"
    - "client store 1"
    - "client cacheAdded a"
    - "client cache Meter 1"
    - "client entry a 7 {\"value\":{\"entries\":[{\"key\":\"level\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"12.3\"}}],\"name\":\"Gauge\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Dial 1"
    - "client entry a 584792b202f3d9cb8522e27daca1eded726d002468f574dd797e3833b547984e {\"value\":{\"entries\":[{\"key\":\"level\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"12.3\"}}],\"name\":\"Gauge\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A full cache forgets the least recently used entry

With `maxStoreBytes` 10 the receiver's cache holds one `@Unit` entry. Resolving a second evicts the first, and the
receiver sends a forget frame of kind 4 on the store's channel: the count `1` and the identity `fleet.alpha`. The owner
then sends the forgotten entry in full again when it is resolved.

### Case description

```yaml
gesBlock: case
id: store-forget
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  clientOptions: {"maxStoreBytes": 10}
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.alpha"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.beta"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"read": {"side": "client", "type": "Unit"}}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.alpha"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01c013ec76c44d3ce4034dc1715d6b328ef81d5985cdfa78aa3135c95c14c9292ff28080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client resolve queued"
    - "client packet 050200000800000010100201000b666c6565742e616c70686102"
    - "server packet 05030000000000000000080000005a5a0301000b666c6565742e616c7068610200074731db278e4ed852c633bab256a65520949992e0477fd3eba4e808b361c4a20220711ee0a1ee95cc4dd290d4d8e5629853eca0d2e26033ab5d1fc4ff87c82fd47a06258c0d0e2d0c"
    - "client store 4"
    - "client cacheAdded fleet.alpha"
    - "client resolve queued"
    - "client packet 05030100000000000000080100000f0f0201000a666c6565742e6265746102"
    - "server packet 050301000100010000000801000058580301000a666c6565742e6265746102002d71f37f16dcf8090d405def41f1e86d646735ec34aad1b47766e09ef4ad4c5e0220e1a443788de3d6d91b6a6d7aa58e7df8f793246c02638fabf8a088daf6db921f0544ac8c2e0c"
    - "client store 4"
    - "client cacheAdded fleet.beta"
    - "client cacheEvicted fleet.alpha"
    - "client packet 050302000100010000000802000010100401000b666c6565742e616c70686102"
    - "client cache Unit 1"
    - "client entry fleet.beta e1a443788de3d6d91b6a6d7aa58e7df8f793246c02638fabf8a088daf6db921f {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"beta\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client resolve queued"
    - "client packet 050303000100010000000803000010100201000b666c6565742e616c70686102"
    - "server packet 05030200030007000000080200005a5a0301000b666c6565742e616c7068610200074731db278e4ed852c633bab256a65520949992e0477fd3eba4e808b361c4a20220711ee0a1ee95cc4dd290d4d8e5629853eca0d2e26033ab5d1fc4ff87c82fd47a06258c0d0e2d0c"
    - "client store 4"
    - "client cacheAdded fleet.alpha"
    - "client cacheEvicted fleet.beta"
```

---

## Test: An owner answers unchanged entries without resolving them

> **Since: Unreleased**

The owner passes the version its resolver answered for each entry the receiver holds as the held version
(specs/Network.md#stores). Its resolver answers `unchanged` while that is the object's revision: a second resolve of
both drones answers both unchanged, and the receiver's cache does not change. After `@Drone:2` moves to revision 2 only
`@Drone:1` is unchanged, and the receiver gets the new state of `@Drone:2`.

### Case description

```yaml
gesBlock: case
id: store-owner-unchanged
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Drone", "unchanged": true, "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\"])", "revision": 1}, {"id": 2, "state": ":Record(\"Composition\", [name: \"two\"])", "revision": 1}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Drone", "id": 1}, {"type": "Drone", "id": 2}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"resolve": {"side": "client", "handles": [{"type": "Drone", "id": 1}, {"type": "Drone", "id": 2}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"own": {"side": "server", "type": "Drone", "unchanged": true, "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\"])", "revision": 1}, {"id": 2, "state": ":Record(\"Composition\", [name: \"deux\"])", "revision": 2}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Drone", "id": 1}, {"type": "Drone", "id": 2}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Drone"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client resolve queued"
    - "client store 0"
    - "client cacheAdded 1"
    - "client cacheAdded 2"
    - "client resolve queued"
    - "server unchanged 1"
    - "server unchanged 2"
    - "client resolve queued"
    - "server unchanged 1"
    - "client store 0"
    - "client storeChange changed 2"
    - "client cacheChanged 2"
    - "client cache Drone 2"
    - "client entry 1 1 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 2 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"deux\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A store frame of an unknown kind is malformed

The index request of the previous case with kind 13 instead of 0 is `network.malformed`.

### Case description

```yaml
gesBlock: case
id: malformed-store-frame
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"fetch": {"side": "client", "type": "Unit", "module": ""}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "050200000800000002020d00"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01c013ec76c44d3ce4034dc1715d6b328ef81d5985cdfa78aa3135c95c14c9292ff28080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client fetch queued"
    - "client packet 050200000800000002020000"
    - "server closed network.malformed local \"\""
```


---

## Test: A resolve request without a required part is malformed

The client asks for `@Stats` of target 4 without the part the type requires: an identity of key `1` and zigzag `8`
and then the missing-part tag `2` on the channel of `@Stats`, the store at position 2. The server closes with
`network.malformed`.

### Case description

```yaml
gesBlock: case
id: identity-without-part
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"receive": {"side": "server", "bytes": "050200000600000005050201010802"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01c013ec76c44d3ce4034dc1715d6b328ef81d5985cdfa78aa3135c95c14c9292ff28080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server closed network.malformed local \"wire.typeMismatch at 'part'\""
```

---

## Test: A change request reaches the owner and its answer the writer

The client sends two operations of one block on `@Unit`, which the server owns accepting changes from the client. The server reports the request with the party it registered as author; its answer reaches the client with the transaction id.

### Case description

```yaml
gesBlock: case
id: change-request-applied
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :Look as { unit: @Unit, drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n  server owns @Drone\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 7, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"bravo\""}, {"verb": "add", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "3"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"answer": {"side": "server", "reason": "applied"}}
    - {"advance": 3000}
    - {"advance": 4000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client change sent"
    - "server changeRequested 1 2 7 2"
    - "server operation set Unit fleet.alpha name {\"value\":{\"type\":\"Text\",\"value\":\"bravo\"},\"version\":1}"
    - "server operation add Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"3\"},\"version\":1}"
    - "server answer queued"
    - "client changeAnswered 1 7 applied -"
```

---

## Test: An owner host without a Program decides change requests

The server decides the requests its connection reports with a host that holds no Program: the host owns `@Unit` behind
the same read-only resolver as the connection and proposes each checked request to its participant
(specs/HostRuntime.md#change-checks). A request whose base the owner's state no longer matches is answered `conflict`
without a proposal; one whose base matches reaches the participant with the proposed state and changed fields, and its
acceptance reaches the client as applied. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-owner-host
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "decide": "host", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 7, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "6", "base": "bytes:0700"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 8, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "6", "base": "bytes:0500"}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client change sent"
    - "server changeRequested 0 2 7 1"
    - "server operation set Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"6\"},\"version\":1} bytes:0700"
    - "client changeAnswered 0 7 conflict - issues 0:conflict"
    - "client change sent"
    - "server changeRequested 0 2 8 1"
    - "server operation set Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"6\"},\"version\":1} bytes:0500"
    - "server proposal fleet.alpha {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"6\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1} mass"
    - "client changeAnswered 0 8 applied -"
```

---

## Test: A change request carries its bases and the overwrite flag

Each base form crosses the connection unchanged, an operation without a base stays without one, and the overwrite flag
of the block reaches the owner. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-bases
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :Look as { unit: @Unit, drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n  server owns @Drone\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 9, "overwrite": true, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"bravo\"", "base": "bytes:2a0b"}, {"verb": "add", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "3"}, {"verb": "remove", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.beta"}, "base": "hash:c78c9e1549f60040"}, {"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.gamma"}, "path": "mass", "operand": "1", "base": "absent"}, {"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.delta"}, "path": "mass", "operand": "2", "base": "bytes:"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client change sent"
    - "server changeRequested 1 2 9 5 overwrite"
    - "server operation set Unit fleet.alpha name {\"value\":{\"type\":\"Text\",\"value\":\"bravo\"},\"version\":1} bytes:2a0b"
    - "server operation add Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"3\"},\"version\":1}"
    - "server operation remove Unit fleet.beta - {\"value\":{\"type\":\"Nothing\"},\"version\":1} hash:c78c9e1549f60040"
    - "server operation set Unit fleet.gamma mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},\"version\":1} absent"
    - "server operation set Unit fleet.delta mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"},\"version\":1} bytes:"
```

---

## Test: A change request crosses ports as pinned bytes

The client's request with the overwrite flag and every base form is pinned as its packet, and the owner reads exactly
those bytes: each port writes the same frame and reads the other's. The hash bases are those a parameterised `keep`
state hashes from its JSON. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-pinned-bases
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 9, "overwrite": true, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"bravo\"", "base": "hash:fa710cfbf691d390"}, {"verb": "add", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "3"}, {"verb": "remove", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.beta"}, "base": "hash:a376206ed6b739c8"}, {"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.gamma"}, "path": "mass", "operand": "1", "base": "absent"}, {"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.delta"}, "path": "mass", "operand": "2", "base": "bytes:2a0b"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "05020000020000009e039e0305090105000001000b666c6565742e616c70686102046e616d65357b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a22627261766f227d2c2276657273696f6e223a317d0390d391f6fb0c71fa000101000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2233227d2c2276657273696f6e223a317d00000801000a666c6565742e626574610200287b2276616c7565223a7b2274797065223a224e6f7468696e67227d2c2276657273696f6e223a317d03c839b7d66e2076a3000001000b666c6565742e67616d6d6102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d01000001000b666c6565742e64656c746102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2232227d2c2276657273696f6e223a317d02022a0b"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000009e039e0305090105000001000b666c6565742e616c70686102046e616d65357b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a22627261766f227d2c2276657273696f6e223a317d0390d391f6fb0c71fa000101000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2233227d2c2276657273696f6e223a317d00000801000a666c6565742e626574610200287b2276616c7565223a7b2274797065223a224e6f7468696e67227d2c2276657273696f6e223a317d03c839b7d66e2076a3000001000b666c6565742e67616d6d6102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d01000001000b666c6565742e64656c746102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2232227d2c2276657273696f6e223a317d02022a0b"
    - "server changeRequested 0 2 9 5 overwrite"
    - "server operation set Unit fleet.alpha name {\"value\":{\"type\":\"Text\",\"value\":\"bravo\"},\"version\":1} hash:fa710cfbf691d390"
    - "server operation add Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"3\"},\"version\":1}"
    - "server operation remove Unit fleet.beta - {\"value\":{\"type\":\"Nothing\"},\"version\":1} hash:a376206ed6b739c8"
    - "server operation set Unit fleet.gamma mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},\"version\":1} absent"
    - "server operation set Unit fleet.delta mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"},\"version\":1} bytes:2a0b"
```

---

## Test: A change request carries paths as one text

Each operation writes its [change path](../../../specs/HostRuntime.md#change-paths) as one text: a field of a record, an
element below an element and a List below an element, where every verb carries a base. A connection checks only the
spelling: `crew` and `steps` are no fields of the state. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-pinned-paths
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 9, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "crew.captain", "operand": "\"Ann\"", "base": "absent"}, {"verb": "add", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "steps[3].badges[12]", "operand": "1", "base": "hash:fa710cfbf691d390"}, {"verb": "append", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "steps[3].tags", "operand": "\"x\"", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "05020000020000009702970205090003000001000b666c6565742e616c706861020c637265772e6361707461696e337b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a22416e6e227d2c2276657273696f6e223a317d01000101000b666c6565742e616c706861021373746570735b335d2e6261646765735b31325d3d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d0390d391f6fb0c71fa000601000b666c6565742e616c706861020d73746570735b335d2e74616773317b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a2278227d2c2276657273696f6e223a317d02012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000009702970205090003000001000b666c6565742e616c706861020c637265772e6361707461696e337b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a22416e6e227d2c2276657273696f6e223a317d01000101000b666c6565742e616c706861021373746570735b335d2e6261646765735b31325d3d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d0390d391f6fb0c71fa000601000b666c6565742e616c706861020d73746570735b335d2e74616773317b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a2278227d2c2276657273696f6e223a317d02012a"
    - "server changeRequested 0 2 9 3"
    - "server operation set Unit fleet.alpha crew.captain {\"value\":{\"type\":\"Text\",\"value\":\"Ann\"},\"version\":1} absent"
    - "server operation add Unit fleet.alpha steps[3].badges[12] {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},\"version\":1} hash:fa710cfbf691d390"
    - "server operation append Unit fleet.alpha steps[3].tags {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1} bytes:2a"
```

---

## Test: A change request carries its Text or Number key

A keyed request sets flag bit 2 and writes the key after the flags byte: kind 0 with the UTF-8 length and bytes of a
Text key, kind 1 with the length 8 and the Int64 little endian of a Number key. The owner reads the author's key back.
*Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-keys
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "key": "'ab'", "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"change": {"side": "client", "transaction": 5, "key": "-2", "overwrite": true, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "2"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005d5d0504020002616201000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d00"
    - "server changeRequested 0 2 4 1 key ab"
    - "server operation set Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},\"version\":1}"
    - "client change sent"
    - "client packet 050201000201000063630505030108feffffffffffffff01000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2232227d2c2276657273696f6e223a317d00"
    - "server changeRequested 0 2 5 1 overwrite key -2"
    - "server operation set Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"},\"version\":1}"
```

---

## Test: An unknown base form is malformed

The client's request with one operation and the base `bytes:2a`, as the client's last packet shows, reaches the owner with the base
form 4 instead of 2; the owner closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-malformed-base
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d04012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"
    - "server closed network.malformed local \"wire.typeMismatch at 'base'\""
```

---

## Test: A path of 17 parts in a change request is malformed

The client's request, as its last packet shows, reaches the owner with the path `a.b.c.d.e.f.g.h.i.j.k.l.m.n.o.p.q`, which is no
[change path](../../../specs/HostRuntime.md#change-paths); the owner closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-malformed-path-seventeen-parts
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "0502000002000000787805040001000001000b666c6565742e616c7068610221612e622e632e642e652e662e672e682e692e6a2e6b2e6c2e6d2e6e2e6f2e702e713d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"
    - "server closed network.malformed local \"\""
```

---

## Test: An element 0 in a change request is malformed

The client's request, as its last packet shows, reaches the owner with the path `mass[0]`, which is no
[change path](../../../specs/HostRuntime.md#change-paths); the owner closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-malformed-path-zero-index
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "05020000020000005e5e05040001000001000b666c6565742e616c70686102076d6173735b305d3d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"
    - "server closed network.malformed local \"\""
```

---

## Test: An index with a leading zero in a change request is malformed

The client's request, as its last packet shows, reaches the owner with the path `mass[01]`, which is no
[change path](../../../specs/HostRuntime.md#change-paths); the owner closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-malformed-path-leading-zero
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "05020000020000005f5f05040001000001000b666c6565742e616c70686102086d6173735b30315d3d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"
    - "server closed network.malformed local \"\""
```

---

## Test: An index without an end in a change request is malformed

The client's request, as its last packet shows, reaches the owner with the path `mass[`, which is no
[change path](../../../specs/HostRuntime.md#change-paths); the owner closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-malformed-path-open-bracket
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "05020000020000005c5c05040001000001000b666c6565742e616c70686102056d6173735b3d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"
    - "server closed network.malformed local \"\""
```

---

## Test: An empty name in a change request is malformed

The client's request, as its last packet shows, reaches the owner with the path `mass..name`, which is no
[change path](../../../specs/HostRuntime.md#change-paths); the owner closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-malformed-path-empty-name
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "0502000002000000616105040001000001000b666c6565742e616c706861020a6d6173732e2e6e616d653d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"
    - "server closed network.malformed local \"\""
```

---

## Test: An index without a name in a change request is malformed

The client's request, as its last packet shows, reaches the owner with the path `[1]`, which is no
[change path](../../../specs/HostRuntime.md#change-paths); the owner closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-malformed-path-no-name
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "05020000020000005a5a05040001000001000b666c6565742e616c70686102035b315d3d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"
    - "server closed network.malformed local \"\""
```

---

## Test: An element of an element in a change request is malformed

The client's request, as its last packet shows, reaches the owner with the path `mass[1][2]`, which is no
[change path](../../../specs/HostRuntime.md#change-paths); the owner closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-malformed-path-double-index
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "0502000002000000616105040001000001000b666c6565742e616c706861020a6d6173735b315d5b325d3d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"
    - "server closed network.malformed local \"\""
```

---

## Test: A trailing dot in a change request is malformed

The client's request, as its last packet shows, reaches the owner with the path `mass.`, which is no
[change path](../../../specs/HostRuntime.md#change-paths); the owner closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-malformed-path-trailing-dot
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "05020000020000005c5c05040001000001000b666c6565742e616c70686102056d6173732e3d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"
    - "server closed network.malformed local \"\""
```

---

## Test: An index above 2³¹−1 in a change request is malformed

The client's request, as its last packet shows, reaches the owner with the path `mass[2147483648]`, which is no
[change path](../../../specs/HostRuntime.md#change-paths); the owner closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-malformed-path-index-too-large
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "0502000002000000676705040001000001000b666c6565742e616c70686102106d6173735b323134373438333634385d3d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"
    - "server closed network.malformed local \"\""
```

---

## Test: An unknown change request flag is malformed

The same request reaches the owner with the flags byte 4 instead of 0; only bit 1, overwrite, and bit 2, key, are
defined, so the owner closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-malformed-flags
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "05020000020000005b5b05040401000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"
    - "server closed network.malformed local \"\""
```

---

## Test: A Number key of the wrong length is malformed

The same request reaches the owner with the flags byte 2, a key, instead of 0, so the operation count 1 reads as the
kind of a Number key and the next byte 0 as its length; a Number key has 8 bytes, so the owner closes the connection with
`network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-request-malformed-key
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1", "base": "bytes:2a"}]}}
    - {"transmit": "client"}
    - {"receive": {"side": "server", "bytes": "05020000020000005c5c05040201000001000b666c6565742e616c70686102046d617373003d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 05020000020000005b5b05040001000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d02012a"
    - "server closed network.malformed local \"wire.typeMismatch at 'key'\""
```

---

## Test: A rejection carries its reason and detail

The owner refuses the request with the detail `#busy`; the writer reports both.

### Case description

```yaml
gesBlock: case
id: change-request-refused
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :Look as { unit: @Unit, drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n  server owns @Drone\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"bravo\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"answer": {"side": "server", "reason": "refused", "detail": "busy"}}
    - {"advance": 3000}
    - {"advance": 4000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client change sent"
    - "server changeRequested 1 2 3 1"
    - "server operation set Unit fleet.alpha name {\"value\":{\"type\":\"Text\",\"value\":\"bravo\"},\"version\":1}"
    - "server answer queued"
    - "client changeAnswered 1 3 refused busy"
```

---

## Test: A conflict answer carries the number of parked conflicts

The owner answers `#conflict` with two parked conflicts; the receiver reports both the reason and the count.

### Case description

```yaml
gesBlock: case
id: change-answer-parked-conflicts
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :Look as { unit: @Unit, drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n  server owns @Drone\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"bravo\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"answer": {"side": "server", "reason": "conflict", "conflicts": 2}}
    - {"advance": 3000}
    - {"advance": 4000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client change sent"
    - "server changeRequested 1 2 3 1"
    - "server operation set Unit fleet.alpha name {\"value\":{\"type\":\"Text\",\"value\":\"bravo\"},\"version\":1}"
    - "server answer queued"
    - "client changeAnswered 1 3 conflict - 2"
```

---

## Test: A rejection carries the issues of its operations

The owner refuses a request of two operations with the detail `#invalid` and an [issue](../../../specs/HostRuntime.md#answer-issues)
for each, the first with the detail `#nameEmpty`, the second without one. After the conflict count the answer writes the
issue count 2, then operation 0 with the Text `nameEmpty` and operation 1 with the empty Text; the writer reports them in
order. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-answer-issues
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"\""}, {"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"answer": {"side": "server", "reason": "refused", "detail": "invalid", "issues": [{"operation": 0, "detail": "nameEmpty"}, {"operation": 1}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 0502000002000000a101a10105040002000001000b666c6565742e616c70686102046e616d65307b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a22227d2c2276657273696f6e223a317d00000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d00"
    - "server changeRequested 0 2 4 2"
    - "server operation set Unit fleet.alpha name {\"value\":{\"type\":\"Text\",\"value\":\"\"},\"version\":1}"
    - "server operation set Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},\"version\":1}"
    - "server answer queued"
    - "server packet 050300000000000000000200000021210604077265667573656407696e76616c6964000200096e616d65456d7074790100"
    - "client changeAnswered 0 4 refused invalid issues 0:nameEmpty,1:-"

```

---

## Test: Answer issues must fit the request

An answer takes issues only with a rejection, in ascending operation order, for operations the request has, with a detail
tag or none; the owner refuses every other answer as an invalid argument and keeps the request unanswered.
*Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-answer-invalid-issues
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"\""}, {"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"answer": {"side": "server", "reason": "applied", "issues": [{"operation": 0}]}}
    - {"answer": {"side": "server", "reason": "refused", "issues": [{"operation": 1}, {"operation": 0}]}}
    - {"answer": {"side": "server", "reason": "refused", "issues": [{"operation": 2}]}}
    - {"answer": {"side": "server", "reason": "refused", "issues": [{"operation": 0}, {"operation": 0}]}}
    - {"answer": {"side": "server", "reason": "refused", "issues": [{"operation": 1, "detail": "Bad"}]}}
    - {"answer": {"side": "server", "reason": "refused", "issues": [{"operation": 1, "detail": "late"}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 0502000002000000a101a10105040002000001000b666c6565742e616c70686102046e616d65307b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a22227d2c2276657273696f6e223a317d00000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d00"
    - "server changeRequested 0 2 4 2"
    - "server operation set Unit fleet.alpha name {\"value\":{\"type\":\"Text\",\"value\":\"\"},\"version\":1}"
    - "server operation set Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},\"version\":1}"
    - "server error invalidArgument"
    - "server error invalidArgument"
    - "server error invalidArgument"
    - "server error invalidArgument"
    - "server error invalidArgument"
    - "server answer queued"
    - "server packet 050300000000000000000200000013130604077265667573656400000101046c617465"
    - "client changeAnswered 0 4 refused - issues 1:late"

```

---

## Test: An applied answer with issues is malformed

The answer of the previous case reaches the writer with the reason `applied` instead of `refused`, of the same length, and still one issue; only a rejection carries issues, so the writer closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-answer-malformed-applied-issues
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"\""}, {"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"receive": {"side": "client", "bytes": "050300000000000000000200000013130604076170706c69656400000101046c617465"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 0502000002000000a101a10105040002000001000b666c6565742e616c70686102046e616d65307b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a22227d2c2276657273696f6e223a317d00000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d00"
    - "server changeRequested 0 2 4 2"
    - "server operation set Unit fleet.alpha name {\"value\":{\"type\":\"Text\",\"value\":\"\"},\"version\":1}"
    - "server operation set Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},\"version\":1}"
    - "client closed network.malformed local \"\""
```

---

## Test: Issues out of operation order are malformed

The answer with two issues reaches the writer with the second issue naming operation 0 again; issues name strictly ascending operations, so the writer closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-answer-malformed-issue-order
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"\""}, {"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"receive": {"side": "client", "bytes": "050300000000000000000200000021210604077265667573656407696e76616c6964000200096e616d65456d7074790000"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 0502000002000000a101a10105040002000001000b666c6565742e616c70686102046e616d65307b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a22227d2c2276657273696f6e223a317d00000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d00"
    - "server changeRequested 0 2 4 2"
    - "server operation set Unit fleet.alpha name {\"value\":{\"type\":\"Text\",\"value\":\"\"},\"version\":1}"
    - "server operation set Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},\"version\":1}"
    - "client closed network.malformed local \"\""
```

---

## Test: An issue detail that is no tag is malformed

The answer with two issues reaches the writer with the first detail `NameEmpty`, which starts with an uppercase letter and is no tag, so the writer closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-answer-malformed-issue-detail
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"\""}, {"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"receive": {"side": "client", "bytes": "050300000000000000000200000021210604077265667573656407696e76616c6964000200094e616d65456d7074790100"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 0502000002000000a101a10105040002000001000b666c6565742e616c70686102046e616d65307b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a22227d2c2276657273696f6e223a317d00000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d00"
    - "server changeRequested 0 2 4 2"
    - "server operation set Unit fleet.alpha name {\"value\":{\"type\":\"Text\",\"value\":\"\"},\"version\":1}"
    - "server operation set Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},\"version\":1}"
    - "client closed network.malformed local \"\""
```

---

## Test: An issue count beyond the frame is malformed

The answer with two issues reaches the writer with the issue count 3; the frame ends after two, so the writer closes the connection with `network.malformed`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: change-answer-malformed-issue-count
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Look as { unit: @Unit }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"\""}, {"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "mass", "operand": "1"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"receive": {"side": "client", "bytes": "050300000000000000000200000021210604077265667573656407696e76616c6964000300096e616d65456d7074790100"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0158c58327d5630d7a0145c807af9068592c8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client change sent"
    - "client packet 0502000002000000a101a10105040002000001000b666c6565742e616c70686102046e616d65307b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a22227d2c2276657273696f6e223a317d00000001000b666c6565742e616c70686102046d6173733d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2231227d2c2276657273696f6e223a317d00"
    - "server changeRequested 0 2 4 2"
    - "server operation set Unit fleet.alpha name {\"value\":{\"type\":\"Text\",\"value\":\"\"},\"version\":1}"
    - "server operation set Unit fleet.alpha mass {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},\"version\":1}"
    - "client closed network.malformed local \"wire.truncated at ''\""
```

---

## Test: A store without accepting answers noRight at once

`@Drone` does not accept changes: the owner answers `#noRight` with the operation as its issue and does not report the request.

### Case description

```yaml
gesBlock: case
id: change-request-no-right
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :Look as { unit: @Unit, drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n  server owns @Drone\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"change": {"side": "client", "transaction": 5, "operations": [{"verb": "set", "type": "Drone", "entry": {"type": "Drone", "id": 4}, "path": "name", "operand": "\"x\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client change sent"
    - "client changeAnswered 0 5 noRight - issues 0:noRight"
```

---

## Test: An unregistered owner answers notOwned at once

The server has not registered a resolver for `@Unit`, so it answers `#notOwned`.

### Case description

```yaml
gesBlock: case
id: change-request-not-owned
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :Look as { unit: @Unit, drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n  server owns @Drone\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"bravo\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client change sent"
    - "client changeAnswered 1 2 notOwned -"
```

---

## Test: A compensation reaches the owner and its answer returns

The writer compensates request 3 on the channel of `@Unit`; the owner reports the author, the transaction and the type,
and its answers return to the writer: compensated, then `#conflict` for a second compensation.

### Case description

```yaml
gesBlock: case
id: compensation-roundtrip
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :Look as { unit: @Unit, drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n  server owns @Drone\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"bravo\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"answer": {"side": "server", "reason": "applied"}}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"compensate": {"side": "client", "transaction": 3, "type": "Unit"}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"compensationAnswer": {"side": "server", "reason": "compensated"}}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"compensate": {"side": "client", "transaction": 3, "type": "Unit"}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"compensationAnswer": {"side": "server", "reason": "conflict"}}
    - {"advance": 11000}
    - {"advance": 12000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client change sent"
    - "server changeRequested 1 2 3 1"
    - "server operation set Unit fleet.alpha name {\"value\":{\"type\":\"Text\",\"value\":\"bravo\"},\"version\":1}"
    - "server answer queued"
    - "client changeAnswered 1 3 applied -"
    - "client compensation sent"
    - "server compensationRequested 1 2 3 Unit"
    - "server compensation answered"
    - "client compensationAnswered 1 3 compensated"
    - "client compensation sent"
    - "server compensationRequested 1 2 3 Unit"
    - "server compensation answered"
    - "client compensationAnswered 1 3 conflict"
```

---

## Test: A store that applied no request answers notFound at once

`@Drone` does not accept changes and the server binds no `@Unit`: neither store applied a request, so the owner
answers both compensations `#notFound` without reporting them.

### Case description

```yaml
gesBlock: case
id: compensation-not-found
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :Look as { unit: @Unit, drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n  server owns @Drone\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"compensate": {"side": "client", "transaction": 5, "type": "Drone"}}
    - {"compensate": {"side": "client", "transaction": 6, "type": "Unit"}}
    - {"advance": 1000}
    - {"advance": 2000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client compensation sent"
    - "client compensation sent"
    - "client compensationAnswered 0 5 notFound"
    - "client compensationAnswered 1 6 notFound"
```

---

## Test: Change calls of the wrong side are invalid

A store that accepts changes needs a party of at least 1, only the receiver sends requests, a request needs a transaction id, and an answer needs a received request.

### Case description

```yaml
gesBlock: case
id: change-wrong-side
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :Look as { unit: @Unit, drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Unit accepting changes from client\n  server owns @Drone\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": []}}
    - {"change": {"side": "server", "transaction": 1, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"bravo\""}]}}
    - {"change": {"side": "client", "transaction": 0, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "path": "name", "operand": "\"bravo\""}]}}
    - {"answer": {"side": "server", "reason": "applied"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server error invalidArgument"
    - "server error invalidArgument"
    - "client error invalidArgument"
    - "server error invalidArgument"
```

---

## Test: A filtered owner lists only the entries that pass its rule

The owner sends `@Drone` as `:Heavy`, the drones with a mass above 10. Its index holds drone 1 alone, so a fetch loads only that entry.

### Case description

```yaml
gesBlock: case
id: filtered-fetch
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nprojection :Heavy of :Composition where mass > 10\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :Look as { drones: :List(@Drone(:Heavy)) max 2 }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Drone as :Heavy sending state\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\", mass: 20])", "revision": 1}, {"id": 2, "state": ":Record(\"Composition\", [name: \"two\", mass: 5])", "revision": 1}]}}
    - {"fetch": {"side": "client", "type": "Drone", "module": ""}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Drone"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client fetch queued"
    - "client store 0"
    - "client cacheAdded 1"
    - "client cache Drone 1"
    - "client entry 1 1 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"20\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Heavy\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A filtered owner answers notVisible for an entry outside its rule

Resolving drone 2, whose mass of 5 fails the rule of `:Heavy`, brings the marker `05` (`notVisible`) in the entries frame, not `04` (`missing`): the object exists but is not part of the view. The cache stays empty.

### Case description

```yaml
gesBlock: case
id: filtered-resolve-frames
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nprojection :Heavy of :Composition where mass > 10\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :Look as { drones: :List(@Drone(:Heavy)) max 2 }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Drone as :Heavy sending state\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\", mass: 20])", "revision": 1}, {"id": 2, "state": ":Record(\"Composition\", [name: \"two\", mass: 5])", "revision": 1}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Drone", "id": 2}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Drone"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0161f2eaa06bcfe21401f56fee8669854be28080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client resolve queued"
    - "client packet 050200000200000005050201010402"
    - "server packet 05030000000000000000020000000606030101040205"
    - "client store 0"
    - "client cache Drone 0"
```

---

## Test: Sending state follows entries into and out of a filtered projection

A message naming drones 1 and 2 brings drone 1 alone in full, since only it passes the rule of `:Heavy`. When drone 1 falls below the rule and drone 2 rises above it, the entries frame before the next message holds the marker `05` (`notVisible`) for drone 1, which drops it from the cache, and drone 2 in full (`00`). When drone 1 enters again, it arrives in full, not as a delta against the entry the receiver dropped.

### Case description

```yaml
gesBlock: case
id: filtered-sending-state
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nprojection :Heavy of :Composition where mass > 10\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nwire schema :Look as { drones: :List(@Drone(:Heavy)) max 2 }\nnetwork :Game as {\n  server sends :Look reliable\n  server owns @Drone as :Heavy sending state\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\", mass: 20])", "revision": 1}, {"id": 2, "state": ":Record(\"Composition\", [name: \"two\", mass: 5])", "revision": 1}]}}
    - {"send": {"side": "server", "route": 0, "payload": "0604"}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Drone"}}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\", mass: 5])", "revision": 2}, {"id": 2, "state": ":Record(\"Composition\", [name: \"two\", mass: 30])", "revision": 2}]}}
    - {"send": {"side": "server", "route": 0, "payload": "0604"}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Drone"}}
    - {"own": {"side": "server", "type": "Drone", "objects": [{"id": 1, "state": ":Record(\"Composition\", [name: \"one\", mass: 40])", "revision": 3}, {"id": 2, "state": ":Record(\"Composition\", [name: \"two\", mass: 30])", "revision": 2}]}}
    - {"send": {"side": "server", "route": 0, "payload": "0604"}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Drone"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0161f2eaa06bcfe21401f56fee8669854be28080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server send queued"
    - "server packet 05020000020000002e2e030101020200ed3dda13303e6e203e60ba676a8808cc32197ed79befd12829777f00631ceaa7010205e3cdad8c020101000002020604"
    - "client store 0"
    - "client cacheAdded 1"
    - "client message 0 0604"
    - "client cache Drone 1"
    - "client entry 1 1 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"20\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Heavy\",\"type\":\"Record\"},\"version\":1}"
    - "server send queued"
    - "server packet 050201000202000032320302010202050104020085916e69515b9d8bd20901c295dcbe1b9803ca303b53893213450b719d5b21ad01040583eeeecd030103000002020604"
    - "client store 0"
    - "client cacheAdded 2"
    - "client cacheRemoved 1 notVisible"
    - "client message 0 0604"
    - "client cache Drone 1"
    - "client entry 2 2 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"30\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"two\"}}],\"name\":\"Heavy\",\"type\":\"Record\"},\"version\":1}"
    - "server send queued"
    - "server packet 05020200020400002e2e03010102020020fcd789dcb0de84ca8384ceec93cd354092335f679fccd653df6a77447f4a5f010605e3cdad0c050105000002020604"
    - "client store 0"
    - "client cacheAdded 1"
    - "client message 0 0604"
    - "client cache Drone 2"
    - "client entry 1 3 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"40\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Heavy\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 2 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"30\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"two\"}}],\"name\":\"Heavy\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A visibility rule leaves invisible entries out of the index

The rule `card.isPublic or self = party.viewer` shows the public `bob` to a party whose viewer is not set, since `true or nothing` is true, and hides the private `ann`: the index lists only `bob`. Once the viewer is `ann`, a new index lists both.

### Case description

```yaml
gesBlock: case
id: visibility-index
networkApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard }\nschema :Banner as { team: :Tag(#red, #blue) }\nhandle @Profile of :Profile with id :Text max 32\nhandle @Banner of :Banner with id :Text max 32\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Account as {\n  party viewer: @Profile\n  party team: :Tag(#red, #blue)\n  party level: :Number integer between 0 and 99\n  server sends :Note reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n  server owns @Banner visible where team = party.team\n}\n"]
  network: "Account"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Profile", "objects": [{"id": "ann", "state": ":Record(\"Profile\", [name: \"ann\", card: :Record(\"ProfileCard\", [isPublic: false, team: #red])])"}, {"id": "bob", "state": ":Record(\"Profile\", [name: \"bob\", card: :Record(\"ProfileCard\", [isPublic: true, team: #blue])])"}]}}
    - {"fetch": {"side": "client", "type": "Profile", "module": ""}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Profile"}}
    - {"setParty": {"side": "server", "values": "viewer: @Profile:ann"}}
    - {"fetch": {"side": "client", "type": "Profile", "module": ""}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Profile"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client fetch queued"
    - "client store 1"
    - "client cacheAdded bob"
    - "client cache Profile 1"
    - "client entry bob - {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"isPublic\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"team\",\"value\":{\"type\":\"Tag\",\"value\":\"blue\"}}],\"name\":\"ProfileCard\",\"type\":\"Record\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"bob\"}}],\"name\":\"Profile\",\"type\":\"Record\"},\"version\":1}"
    - "server setParty"
    - "client fetch queued"
    - "client store 1"
    - "client cacheAdded ann"
    - "client cache Profile 2"
    - "client entry ann - {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"isPublic\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"team\",\"value\":{\"type\":\"Tag\",\"value\":\"red\"}}],\"name\":\"ProfileCard\",\"type\":\"Record\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"ann\"}}],\"name\":\"Profile\",\"type\":\"Record\"},\"version\":1}"
    - "client entry bob - {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"isPublic\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"team\",\"value\":{\"type\":\"Tag\",\"value\":\"blue\"}}],\"name\":\"ProfileCard\",\"type\":\"Record\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"bob\"}}],\"name\":\"Profile\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A visibility rule answers a resolve notVisible

Resolving the private `ann` without a viewer answers `notVisible`, which the cache, holding no entry, does not report; the public `bob` arrives in full.

### Case description

```yaml
gesBlock: case
id: visibility-resolve
networkApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard }\nschema :Banner as { team: :Tag(#red, #blue) }\nhandle @Profile of :Profile with id :Text max 32\nhandle @Banner of :Banner with id :Text max 32\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Account as {\n  party viewer: @Profile\n  party team: :Tag(#red, #blue)\n  party level: :Number integer between 0 and 99\n  server sends :Note reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n  server owns @Banner visible where team = party.team\n}\n"]
  network: "Account"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Profile", "objects": [{"id": "ann", "state": ":Record(\"Profile\", [name: \"ann\", card: :Record(\"ProfileCard\", [isPublic: false, team: #red])])"}, {"id": "bob", "state": ":Record(\"Profile\", [name: \"bob\", card: :Record(\"ProfileCard\", [isPublic: true, team: #blue])])"}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Profile", "id": "ann"}, {"type": "Profile", "id": "bob"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Profile"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client resolve queued"
    - "client store 1"
    - "client cacheAdded bob"
    - "client cache Profile 1"
    - "client entry bob - {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"isPublic\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"team\",\"value\":{\"type\":\"Tag\",\"value\":\"blue\"}}],\"name\":\"ProfileCard\",\"type\":\"Record\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"bob\"}}],\"name\":\"Profile\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A visibility rule shows the entries of a root to its party

`self.@root = party.account and self.@part < 5` hides every entry while the account is not set. Once it is `@Account:ann`, the index lists `ann/1` alone: part 7 fails the second condition and `bob/1` has another root.

### Case description

```yaml
gesBlock: case
id: visibility-root
networkApi:
  sources: ["schema :Profile as { name: :Text max 16 }\nschema :Loadout as { label: :Text max 16 }\nhandle @Account of :Profile with id :Text max 32\nhandle @Loadout of :Loadout keyed by @Account with part :Number integer between 0 and 9\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  party account: @Account\n  server sends :Note reliable\n  server owns @Loadout visible where self.@root = party.account and self.@part < 5\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Loadout", "objects": [{"id": "ann", "part": 1, "state": ":Record(\"Loadout\", [label: \"one\"])"}, {"id": "ann", "part": 7, "state": ":Record(\"Loadout\", [label: \"spare\"])"}, {"id": "bob", "part": 1, "state": ":Record(\"Loadout\", [label: \"other\"])"}]}}
    - {"fetch": {"side": "client", "type": "Loadout", "module": ""}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Loadout"}}
    - {"setParty": {"side": "server", "values": "account: @Account:ann"}}
    - {"fetch": {"side": "client", "type": "Loadout", "module": ""}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Loadout"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client fetch queued"
    - "client store 0"
    - "client cache Loadout 0"
    - "server setParty"
    - "client fetch queued"
    - "client store 0"
    - "client cacheAdded ann 1"
    - "client cache Loadout 1"
    - "client entry ann 1 - {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Loadout\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A resolver's notVisible stands against a visibility rule

The stricter answer wins: with the viewer `ann` the rule shows `ann`, but the resolver answers it `notVisible`, and the receiver gets no entry; `cid`, which the resolver shows and the rule hides, is not visible either.

### Case description

```yaml
gesBlock: case
id: visibility-resolver-stricter
networkApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard }\nschema :Banner as { team: :Tag(#red, #blue) }\nhandle @Profile of :Profile with id :Text max 32\nhandle @Banner of :Banner with id :Text max 32\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Account as {\n  party viewer: @Profile\n  party team: :Tag(#red, #blue)\n  party level: :Number integer between 0 and 99\n  server sends :Note reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n  server owns @Banner visible where team = party.team\n}\n"]
  network: "Account"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"setParty": {"side": "server", "values": "viewer: @Profile:ann"}}
    - {"own": {"side": "server", "type": "Profile", "objects": [{"id": "ann", "state": ":Record(\"Profile\", [name: \"ann\", card: :Record(\"ProfileCard\", [isPublic: false, team: #red])])", "visible": false}, {"id": "cid", "state": ":Record(\"Profile\", [name: \"cid\", card: :Record(\"ProfileCard\", [isPublic: false, team: #red])])"}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Profile", "id": "ann"}, {"type": "Profile", "id": "cid"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Profile"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server setParty"
    - "client resolve queued"
    - "client store 1"
    - "client cache Profile 0"
```

---

## Test: A resolver reads the connection's party values

Every resolve call passes the party values of the connection: an empty Map before `setParty`, then the set values, the handle without its version.

### Case description

```yaml
gesBlock: case
id: visibility-resolver-party-values
networkApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard }\nschema :Banner as { team: :Tag(#red, #blue) }\nhandle @Profile of :Profile with id :Text max 32\nhandle @Banner of :Banner with id :Text max 32\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Account as {\n  party viewer: @Profile\n  party team: :Tag(#red, #blue)\n  party level: :Number integer between 0 and 99\n  server sends :Note reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n  server owns @Banner visible where team = party.team\n}\n"]
  network: "Account"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Profile", "objects": [{"id": "bob", "state": ":Record(\"Profile\", [name: \"bob\", card: :Record(\"ProfileCard\", [isPublic: true, team: #blue])])"}], "traceParty": true}}
    - {"resolve": {"side": "client", "handles": [{"type": "Profile", "id": "bob"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"setParty": {"side": "server", "values": "viewer: @Profile:ann~4\nlevel: 3"}}
    - {"resolve": {"side": "client", "handles": [{"type": "Profile", "id": "cid"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client resolve queued"
    - "server partyValues bob {\"value\":{\"entries\":[],\"type\":\"Map\"},\"version\":1}"
    - "client store 1"
    - "client cacheAdded bob"
    - "server setParty"
    - "server partyValues bob {\"value\":{\"entries\":[{\"key\":\"level\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"3\"}},{\"key\":\"viewer\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"ann\"},\"name\":\"Profile\",\"type\":\"Handle\"}}],\"type\":\"Map\"},\"version\":1}"
    - "client resolve queued"
    - "server partyValues cid {\"value\":{\"entries\":[{\"key\":\"level\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"3\"}},{\"key\":\"viewer\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"ann\"},\"name\":\"Profile\",\"type\":\"Handle\"}}],\"type\":\"Map\"},\"version\":1}"
    - "client store 1"
```

---

## Test: Party values must fit their declared types

`setParty` rejects a name the network does not declare, a handle of another type, a value of another kind, a tag outside the closed set, a fractional value of an integer and a number outside the range, and changes nothing; valid values are taken.

### Case description

```yaml
gesBlock: case
id: visibility-set-party-errors
networkApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard }\nschema :Banner as { team: :Tag(#red, #blue) }\nhandle @Profile of :Profile with id :Text max 32\nhandle @Banner of :Banner with id :Text max 32\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Account as {\n  party viewer: @Profile\n  party team: :Tag(#red, #blue)\n  party level: :Number integer between 0 and 99\n  server sends :Note reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n  server owns @Banner visible where team = party.team\n}\n"]
  network: "Account"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"setParty": {"side": "server", "values": "guest: true"}}
    - {"setParty": {"side": "server", "values": "viewer: @Banner:red"}}
    - {"setParty": {"side": "server", "values": "viewer: true"}}
    - {"setParty": {"side": "server", "values": "team: #green"}}
    - {"setParty": {"side": "server", "values": "level: 2.5"}}
    - {"setParty": {"side": "server", "values": "level: 100"}}
    - {"setParty": {"side": "server", "values": "viewer: @Profile:ann\nteam: #red\nlevel: 99"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server error invalidArgument"
    - "server error invalidArgument"
    - "server error invalidArgument"
    - "server error invalidArgument"
    - "server error invalidArgument"
    - "server error invalidArgument"
    - "server setParty"
```

---

## Test: A visibility rule reads the full state, not the view

The rule of `owns @Profile as :ProfileView` reads `card.isPublic`, which the view does not share: the public `bob` arrives as a `ProfileView` and the private `cid` stays hidden. A resolver that answers `ann` with the view's Record gives no full state to test, which closes the connection with `network.storeFailed`.

### Case description

```yaml
gesBlock: case
id: visibility-view-full-state
networkApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard }\nschema :Banner as { team: :Tag(#red, #blue) }\nprojection :ProfileView of :Profile as { name }\nhandle @Profile of :Profile with id :Text max 32\nhandle @Banner of :Banner with id :Text max 32\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Account as {\n  party viewer: @Profile\n  party team: :Tag(#red, #blue)\n  party level: :Number integer between 0 and 99\n  server sends :Note reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n  server owns @Banner visible where team = party.team\n}\nnetwork :Lobby as {\n  server sends :Note reliable\n  server owns @Profile as :ProfileView visible where card.isPublic\n}\n"]
  network: "Lobby"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Profile", "objects": [{"id": "ann", "state": ":Record(\"ProfileView\", [name: \"ann\"])"}, {"id": "bob", "state": ":Record(\"Profile\", [name: \"bob\", card: :Record(\"ProfileCard\", [isPublic: true, team: #blue])])"}, {"id": "cid", "state": ":Record(\"Profile\", [name: \"cid\", card: :Record(\"ProfileCard\", [isPublic: false, team: #red])])"}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Profile", "id": "bob"}, {"type": "Profile", "id": "cid"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Profile"}}
    - {"resolve": {"side": "client", "handles": [{"type": "Profile", "id": "ann"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client resolve queued"
    - "client store 0"
    - "client cacheAdded bob"
    - "client cache Profile 1"
    - "client entry bob - {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"bob\"}}],\"name\":\"ProfileView\",\"type\":\"Record\"},\"version\":1}"
    - "client resolve queued"
    - "client closed network.storeFailed peer \"Profile\""
    - "server closed network.storeFailed local \"Profile\" cause"
```

---

## Test: A receiver's cache orders its entries by the scalar value of their ids

> **Since: Unreleased**

The receiver's cache keeps its entries sorted by id in
[scalar order](../../../specs/Semantics/Determinism.md#text-order): an id with U+FF01 before one with U+1F600, which
UTF-16 code units would put first.

### Case description

```yaml
gesBlock: case
id: store-cache-scalar-order
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Brain as { level: :Number integer between 0 and 9 }\nprojection :UnitPublic of :Composition as { name }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Body of :Contact attached to @Drone\nhandle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15\nhandle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision\nhandle @Mind of :Brain keyed by @Target\nwire schema :Look as { drones: :List(@Drone) max 2 }\nwire schema :Forms as { unit: @Unit(:UnitPublic), body: @Body, slot: @Slot, stats: @Stats, mind: @Mind }\nwire schema :Tick as { drone: @Drone }\nnetwork :Game as {\n  server sends :Look reliable\n  server sends :Forms reliable\n  server publishes :Tick latest\n  server owns @Unit as :UnitPublic sending state\n  server owns @Drone sending state\n  server owns @Stats sending state\n  server owns @Mind\n  client owns @Target\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "😀", "state": ":Record(\"Composition\", [name: \"grin\"])"}, {"id": "z", "state": ":Record(\"Composition\", [name: \"zed\"])"}, {"id": "！", "state": ":Record(\"Composition\", [name: \"bang\"])"}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "😀"}, {"type": "Unit", "id": "z"}, {"type": "Unit", "id": "！"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Unit"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client resolve queued"
    - "client store 4"
    - "client cacheAdded z"
    - "client cacheAdded ！"
    - "client cacheAdded 😀"
    - "client cache Unit 3"
    - "client entry ！ 25fc96510c9c4c5f4b193d9c073bbf7c03c7860ab0b093619cd169fd3fb71978 {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"bang\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 😀 5b3dc6222dfe27d613420776233895ec767d0ec5ddad3a95c895e9e95c5866d0 {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"grin\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client entry z f5eacc73d81be36554380086fc1666730d2439bc1a38a30aa9c41c2d2ae56580 {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"zed\"}}],\"name\":\"UnitPublic\",\"type\":\"Record\"},\"version\":1}"
```
