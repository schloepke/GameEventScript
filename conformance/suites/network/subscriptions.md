---
formatVersion: 1
suiteId: network.subscriptions
title: GES network store subscriptions
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network store subscriptions

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies [store subscriptions](../../../specs/Network.md#store-subscriptions) over the
[store frames](../../../specs/Network.md#store-frames). Traces follow the [store suite](stores.md); a subscription adds
`<side> storeSubscribe true|false` for a subscribe call through the change route, `<side> storeUnsubscribe` for an
unsubscribe call and `<side> storeChanged` for a commit reported to the owner's store listener. A store update lists the
changes its cache watchers hear as `<side> storeChange created|changed|removed <id>[ <part>]`, followed by its cache view as
in the store suite, and a refused subscription
adds `<side> subscriptionRefused <store index> store <type>|root <type> <id>|entry <type> <id>[ <part>] limit|missing|notEnumerable|notShared`.

---

## Test: A store subscription sends the initial state and answers accepted

The receiver holds `fleet.alpha` from a resolve and subscribes to the whole store. On the store's channel the subscribe frame of kind 9 carries the number `1` and the store target `0`. The owner sends `fleet.alpha` as unchanged against what the receiver holds and `fleet.beta` in full in one entries frame, then the answer frame of kind 11 with the number `1` and `0` for accepted. The initial state is a fill, so the receiver's watchers hear no change.

### Case description

```yaml
gesBlock: case
id: subscribe-store
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  link: "none"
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
    - {"storeSubscribe": {"side": "client", "type": "Unit"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Unit"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01cc923d8cf65a11df011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client resolve queued"
    - "client packet 050200000300000010100201000b666c6565742e616c70686102"
    - "server packet 05030000000000000000030000005b5b0301000b666c6565742e616c7068610200bdeb2304d4eaca896affa017cd2d36038642bafca5838b5e5d7ecf3dc6706bc50220d16c73ef9413685807249baa5432fa6a5a19d4f46f3d459a7588883323c8371b07258c0d0e2dac00"
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "client storeSubscribe true"
    - "client packet 05030100000000000000030100000303090100"
    - "server packet 050301000100010000000301000068680302000b666c6565742e616c7068610202000a666c6565742e6265746102006b86be2b6b080ac89c9d2feeb19c6f231009dfc300f8771ea8a05327f31e7ee60220b8db5896a6622b62202da4e3732f4d392533b9ec83f289ef4735acf5387eda670644ac8c2eac000302000003030b0100"
    - "client store 1"
    - "client cacheAdded fleet.beta"
    - "client cache Unit 2"
    - "client entry fleet.alpha d16c73ef9413685807249baa5432fa6a5a19d4f46f3d459a7588883323c8371b {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
    - "client entry fleet.beta b8db5896a6622b62202da4e3732f4d392533b9ec83f289ef4735acf5387eda67 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"beta\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: One pushed frame per commit creates, changes and removes entries

After the store subscription a commit sets `fleet.beta` anew, creates `fleet.gamma` and removes `fleet.alpha`. The owner pushes one frame of kind 12 and the receiver applies it as one state: one store update with the three changes.

### Case description

```yaml
gesBlock: case
id: subscribe-push
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Unit"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Unit", "set": [{"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"bravo\"])"}, {"id": "fleet.gamma", "state": ":Record(\"Composition\", [name: \"gamma\"])"}], "remove": [{"id": "fleet.alpha"}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Unit"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01cc923d8cf65a11df011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client packet 05020000030000000303090100"
    - "server packet 0503000000000000000003000000b201b2010302000b666c6565742e616c7068610200bdeb2304d4eaca896affa017cd2d36038642bafca5838b5e5d7ecf3dc6706bc50220d16c73ef9413685807249baa5432fa6a5a19d4f46f3d459a7588883323c8371b07258c0d0e2dac00000a666c6565742e6265746102006b86be2b6b080ac89c9d2feeb19c6f231009dfc300f8771ea8a05327f31e7ee60220b8db5896a6622b62202da4e3732f4d392533b9ec83f289ef4735acf5387eda670644ac8c2eac000301000003030b0100"
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "client cacheAdded fleet.beta"
    - "server storeChanged"
    - "server packet 0503010000000000000003020000c201c2010c0103000b666c6565742e616c7068610204000a666c6565742e62657461020180d3b6c65e07de92f992c3b73151c3b1f5d4d93d9de022af6e207539aa3d22590220855c036caaad838cf96f19718633cf27286f85a96e7e3f3bb1a9b901804ff7ec061531b930bb37000b666c6565742e67616d6d610200e9130fb3f316acf26b18a03dbff3a63e3caade40c698bce8f0e81edb8a17846c0220140adaef96bfb5eb60c1f58d718fb3e21f7ea67fe3e7cd309f0bc634c33bb0b907e52cacad2dac00"
    - "client store 1"
    - "client storeChange removed fleet.alpha"
    - "client storeChange changed fleet.beta"
    - "client storeChange created fleet.gamma"
    - "client cacheAdded fleet.gamma"
    - "client cacheChanged fleet.beta"
    - "client cacheRemoved fleet.alpha missing"
    - "client cache Unit 2"
    - "client entry fleet.beta 855c036caaad838cf96f19718633cf27286f85a96e7e3f3bb1a9b901804ff7ec {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"bravo\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
    - "client entry fleet.gamma 140adaef96bfb5eb60c1f58d718fb3e21f7ea67fe3e7cd309f0bc634c33bb0b9 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"gamma\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A commit that rounds to the held state pushes nothing

The receiver subscribes to a store whose entry `a` holds `level: 12.34`, which travels as `12.3`. A commit to `12.31`
encodes to the record the receiver holds, so its entry hash is the held one and nothing is pushed: the receiver keeps
revision 1. A later commit to `12.36` rounds to `12.4` and is pushed as a change with revision 3.

### Case description

```yaml
gesBlock: case
id: subscribe-push-rounded
networkApi:
  sources: ["schema :Gauge as { level: :Number between 0 and 100 step 0.1 }\nhandle @Meter of :Gauge with id :Text max 16 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Meter\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Meter", "objects": [{"id": "a", "state": ":Record(\"Gauge\", [level: 12.34])", "revision": 1}]}}
    - {"storeSubscribe": {"side": "client", "type": "Meter"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"storeChanged": {"side": "server", "type": "Meter", "set": [{"id": "a", "state": ":Record(\"Gauge\", [level: 12.31])", "revision": 2}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Meter"}}
    - {"storeChanged": {"side": "server", "type": "Meter", "set": [{"id": "a", "state": ":Record(\"Gauge\", [level: 12.36])", "revision": 3}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Meter"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client storeSubscribe true"
    - "client store 0"
    - "client cacheAdded a"
    - "server storeChanged"
    - "client cache Meter 1"
    - "client entry a 1 {\"value\":{\"entries\":[{\"key\":\"level\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"12.3\"}}],\"name\":\"Gauge\",\"type\":\"Record\"},\"version\":1}"
    - "server storeChanged"
    - "client store 0"
    - "client storeChange changed a"
    - "client cacheChanged a"
    - "client cache Meter 1"
    - "client entry a 3 {\"value\":{\"entries\":[{\"key\":\"level\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"12.4\"}}],\"name\":\"Gauge\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A pushed frame arrives before a later message

A commit pushed right before a reliable message reaches the receiver's store before the message.

### Case description

```yaml
gesBlock: case
id: subscribe-push-order
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Unit"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"storeChanged": {"side": "server", "type": "Unit", "set": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"bravo\"])"}]}}
    - {"send": {"side": "server", "route": 0, "payload": "05"}}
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
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "server storeChanged"
    - "server send queued"
    - "client store 1"
    - "client storeChange changed fleet.alpha"
    - "client cacheChanged fleet.alpha"
    - "client message 0 05"
```

---

## Test: An entry the receiver may not see is accepted with notVisible

A subscription to an invisible entry is accepted with a `notVisible` marker as its initial state: the receiver lists the entry it never held as removed with that reason. Losing visibility of a subscribed entry removes it, and the invisible entry arrives in full once it becomes visible.

### Case description

```yaml
gesBlock: case
id: subscribe-entry-visibility
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.hidden", "state": ":Record(\"Composition\", [name: \"hidden\"])", "visible": false}]}}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.hidden"}}}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.alpha"}}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"storeChanged": {"side": "server", "type": "Unit", "set": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])", "visible": false}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Unit"}}
    - {"storeChanged": {"side": "server", "type": "Unit", "set": [{"id": "fleet.hidden", "state": ":Record(\"Composition\", [name: \"hidden\"])"}]}}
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
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheRemoved fleet.hidden notVisible"
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "server storeChanged"
    - "client store 1"
    - "client storeChange removed fleet.alpha"
    - "client cacheRemoved fleet.alpha notVisible"
    - "client cache Unit 0"
    - "server storeChanged"
    - "client store 1"
    - "client storeChange created fleet.hidden"
    - "client cacheAdded fleet.hidden"
    - "client cache Unit 1"
    - "client entry fleet.hidden 4d60cb72cef5e864daf9bf6050aca1ec7215bdae728e2377882d107a728a419a {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"hidden\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A missing entry is refused with missing

A subscription to an entry the owner has no object for is refused with `missing`. When the receiver holds the entry, a `missing` marker removes it first.

### Case description

```yaml
gesBlock: case
id: subscribe-entry-missing
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.hidden", "state": ":Record(\"Composition\", [name: \"hidden\"])", "visible": false}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.alpha"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"storeChanged": {"side": "server", "type": "Unit", "remove": [{"id": "fleet.alpha"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.alpha"}}}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.ghost"}}}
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
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "server storeChanged"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheRemoved fleet.alpha missing"
    - "client subscriptionRefused 1 entry Unit fleet.alpha missing"
    - "client subscriptionRefused 1 entry Unit fleet.ghost missing"
    - "client cache Unit 0"
```

---

## Test: A not-visible entry counts toward the subscription limit

With a subscription limit of 1 the accepted subscription to an invisible entry takes the only place, so the next subscription is refused with `limit`.

### Case description

```yaml
gesBlock: case
id: subscribe-entry-not-visible-limit
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  options: {"maxSubscriptions": 1}
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.hidden", "state": ":Record(\"Composition\", [name: \"hidden\"])", "visible": false}]}}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.hidden"}}}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.alpha"}}}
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
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheRemoved fleet.hidden notVisible"
    - "client subscriptionRefused 1 entry Unit fleet.alpha limit"
```

---

## Test: An owner that cannot list refuses store and root targets with notEnumerable

An owner whose resolver lists no handles refuses a store subscription and a root subscription with `notEnumerable` and accepts an entry subscription.

### Case description

```yaml
gesBlock: case
id: subscribe-not-enumerable
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Slot", "objects": [{"id": "fleet.alpha", "part": 1, "state": ":Record(\"Contact\", [label: \"one\"])"}], "enumerable": false}}
    - {"storeSubscribe": {"side": "client", "type": "Slot"}}
    - {"storeSubscribe": {"side": "client", "type": "Slot", "root": "fleet.alpha"}}
    - {"storeSubscribe": {"side": "client", "type": "Slot", "handle": {"id": "fleet.alpha", "part": 1}}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Slot"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client subscriptionRefused 0 store Slot notEnumerable"
    - "client subscriptionRefused 0 root Slot fleet.alpha notEnumerable"
    - "client store 0"
    - "client cacheAdded fleet.alpha 1"
    - "client cache Slot 1"
    - "client entry fleet.alpha 1 - {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Contact\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A root subscription covers the root's parts

A root subscription sends the parts of `fleet.alpha` and not those of `fleet.beta`; a later commit pushes only the covered part.

### Case description

```yaml
gesBlock: case
id: subscribe-root
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Slot", "objects": [{"id": "fleet.alpha", "part": 1, "state": ":Record(\"Contact\", [label: \"one\"])"}, {"id": "fleet.alpha", "part": 2, "state": ":Record(\"Contact\", [label: \"two\"])"}, {"id": "fleet.beta", "part": 1, "state": ":Record(\"Contact\", [label: \"other\"])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Slot", "root": "fleet.alpha"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"storeChanged": {"side": "server", "type": "Slot", "set": [{"id": "fleet.alpha", "part": 3, "state": ":Record(\"Contact\", [label: \"three\"])"}, {"id": "fleet.beta", "part": 2, "state": ":Record(\"Contact\", [label: \"skip\"])"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Slot"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client storeSubscribe true"
    - "client store 0"
    - "client cacheAdded fleet.alpha 1"
    - "client cacheAdded fleet.alpha 2"
    - "server storeChanged"
    - "client store 0"
    - "client storeChange created fleet.alpha 3"
    - "client cacheAdded fleet.alpha 3"
    - "client cache Slot 3"
    - "client entry fleet.alpha 1 - {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Contact\",\"type\":\"Record\"},\"version\":1}"
    - "client entry fleet.alpha 2 - {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"two\"}}],\"name\":\"Contact\",\"type\":\"Record\"},\"version\":1}"
    - "client entry fleet.alpha 3 - {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"three\"}}],\"name\":\"Contact\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: The owner refuses a subscription beyond its count

With `maxSubscriptions` 1 on the owner the second subscription is refused with `limit`; an unsubscribe frees the place for a third.

### Case description

```yaml
gesBlock: case
id: subscribe-owner-count-limit
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  options: {"maxSubscriptions": 1}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.alpha"}}}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.beta"}}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"storeUnsubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.alpha"}}}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.beta"}}}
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
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "client subscriptionRefused 1 entry Unit fleet.beta limit"
    - "client storeUnsubscribe"
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheAdded fleet.beta"
```

---

## Test: The owner refuses a subscription beyond its bytes

With `maxSubscribedBytes` 12 on the owner a store subscription of two entries is refused with `limit` and one of a single entry accepted; later growth is not refused.

### Case description

```yaml
gesBlock: case
id: subscribe-owner-bytes-limit
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  options: {"maxSubscribedBytes": 12}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Unit"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.alpha"}}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"storeChanged": {"side": "server", "type": "Unit", "set": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha and more\"])"}]}}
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
    - "client storeSubscribe true"
    - "client subscriptionRefused 1 store Unit limit"
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "server storeChanged"
    - "client store 1"
    - "client storeChange changed fleet.alpha"
    - "client cacheChanged fleet.alpha"
```

---

## Test: A cache that can only free subscribed entries refuses the newest subscription

With `maxStoreBytes` 10 the receiver's cache holds one entry. It subscribes to `fleet.alpha` and then resolves `fleet.beta`: only the subscribed entry could free the bytes, so the receiver refuses its subscription with `limit`, unsubscribes it at the owner and evicts the entry.

### Case description

```yaml
gesBlock: case
id: subscribe-receiver-limit
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  clientOptions: {"maxStoreBytes": 10}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.alpha"}}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.beta"}]}}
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
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "client resolve queued"
    - "client subscriptionRefused 1 entry Unit fleet.alpha limit"
    - "client store 1"
    - "client cacheAdded fleet.beta"
    - "client cacheEvicted fleet.alpha"
    - "client cache Unit 1"
    - "client entry fleet.beta b8db5896a6622b62202da4e3732f4d392533b9ec83f289ef4735acf5387eda67 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"beta\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A pushed frame beyond the cache bytes refuses the newest subscription

With `maxStoreBytes` 96 the receiver's cache holds the subscribed `fleet.alpha` when the owner pushes the new `fleet.gamma`. The pages of the pushed frame count toward the store bytes and only the subscribed entry could free them, so the receiver refuses its store subscription with `limit`, evicts `fleet.alpha` and applies the pushed frame instead of closing.

### Case description

```yaml
gesBlock: case
id: subscribe-receiver-pushed-limit
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  clientOptions: {"maxStoreBytes": 96}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Unit"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"storeChanged": {"side": "server", "type": "Unit", "set": [{"id": "fleet.gamma", "state": ":Record(\"Composition\", [name: \"gamma\"])"}]}}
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
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "server storeChanged"
    - "client subscriptionRefused 1 store Unit limit"
    - "client store 1"
    - "client cacheEvicted fleet.alpha"
    - "client store 1"
    - "client storeChange created fleet.gamma"
    - "client cacheAdded fleet.gamma"
    - "client cache Unit 1"
    - "client entry fleet.gamma 140adaef96bfb5eb60c1f58d718fb3e21f7ea67fe3e7cd309f0bc634c33bb0b9 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"gamma\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: Eviction keeps subscribed entries

With `maxStoreBytes` 20 the receiver's cache holds two entries. The subscribed `fleet.alpha` is the least recently used, yet resolving `fleet.gamma` evicts `fleet.beta` instead.

### Case description

```yaml
gesBlock: case
id: subscribe-eviction-exempt
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  clientOptions: {"maxStoreBytes": 14}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}, {"id": "fleet.gamma", "state": ":Record(\"Composition\", [name: \"gamma\"])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.alpha"}}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.beta"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.gamma"}]}}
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
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "client resolve queued"
    - "client store 1"
    - "client cacheAdded fleet.beta"
    - "client resolve queued"
    - "client store 1"
    - "client cacheAdded fleet.gamma"
    - "client cacheEvicted fleet.beta"
    - "client cache Unit 2"
    - "client entry fleet.alpha d16c73ef9413685807249baa5432fa6a5a19d4f46f3d459a7588883323c8371b {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
    - "client entry fleet.gamma 140adaef96bfb5eb60c1f58d718fb3e21f7ea67fe3e7cd309f0bc634c33bb0b9 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"gamma\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: Fills report changed entries, never created ones

Without a subscription a resolve fill reports no change of a new entry; a second fill after the owner changed the entry reports it changed, and a fill with the same content hash reports nothing.

### Case description

```yaml
gesBlock: case
id: subscribe-fill-changes
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.alpha"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"bravo\"])"}]}}
    - {"fetch": {"side": "client", "type": "Unit", "module": "fleet"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"fetch": {"side": "client", "type": "Unit", "module": "fleet"}}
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
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "client fetch queued"
    - "client store 1"
    - "client storeChange changed fleet.alpha"
    - "client cacheChanged fleet.alpha"
    - "client fetch queued"
    - "client store 1"
```

---

## Test: The initial state of a subscription reports no change of a held entry

The receiver holds `fleet.alpha` from a resolve when the owner changes it, then subscribes to the entry. The initial state brings the new content hash; the cache view lists the entry as changed, but the receiver's watchers hear no change, because the acceptance takes their membership from the initial state.

### Case description

```yaml
gesBlock: case
id: subscribe-initial-state-no-change
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Unit", "id": "fleet.alpha"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"bravo\"])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Unit", "handle": {"id": "fleet.alpha"}}}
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
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheChanged fleet.alpha"
```

---

## Test: The owner cannot subscribe to its own store

A subscribe call on the side that owns the store returns false and sends nothing.

### Case description

```yaml
gesBlock: case
id: subscribe-wrong-side
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"storeSubscribe": {"side": "server", "type": "Unit"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server storeSubscribe false"
```


---

## Test: A static subscription sends the initial state before a later message

With `client subscribes @Unit` the owner serves the whole store at the handshake under the reserved number `0`. Its initial state reaches the receiver before a message the owner sends after the handshake, and the receiver's host counts no subscription.

### Case description

```yaml
gesBlock: case
id: static-initial-state
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n  client subscribes @Unit\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}]}}
    - {"accept": true}
    - {"send": {"side": "server", "route": 0, "payload": "05"}}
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
    - "server send queued"
    - "client connected"
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "client cacheAdded fleet.beta"
    - "client message 0 05"
    - "client cache Unit 2"
    - "client entry fleet.alpha d16c73ef9413685807249baa5432fa6a5a19d4f46f3d459a7588883323c8371b {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
    - "client entry fleet.beta b8db5896a6622b62202da4e3732f4d392533b9ec83f289ef4735acf5387eda67 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"beta\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A static subscription waits for the owner's resolver

The owner names its resolver only after the handshake. The static subscription waits for it instead of refusing, and its initial state still arrives before the following message.

### Case description

```yaml
gesBlock: case
id: static-own-later
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n  client subscribes @Unit\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"send": {"side": "server", "route": 0, "payload": "05"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"storeChanged": {"side": "server", "type": "Unit", "set": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"bravo\"])"}]}}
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
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "client message 0 05"
    - "server storeChanged"
    - "client store 1"
    - "client storeChange changed fleet.alpha"
    - "client cacheChanged fleet.alpha"
```

---

## Test: A subscription before the owner's resolver waits for it

The receiver subscribes to the whole store before the owner names its resolver. The subscription waits for `own` instead of being refused with `notVisible`, and `own` serves its initial state and later pushes.

### Case description

```yaml
gesBlock: case
id: subscribe-own-later
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"storeSubscribe": {"side": "client", "type": "Unit"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"storeChanged": {"side": "server", "type": "Unit", "set": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"bravo\"])"}]}}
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
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "server storeChanged"
    - "client store 1"
    - "client storeChange changed fleet.alpha"
    - "client cacheChanged fleet.alpha"
```

---

## Test: The owner refuses a static subscription beyond its bytes

With `maxSubscribedBytes` 12 on the owner the static subscription of two entries is refused with `limit` once and never retried; later commits push nothing.

### Case description

```yaml
gesBlock: case
id: static-owner-limit
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n  client subscribes @Unit\n}\n"]
  network: "Game"
  token: ""
  options: {"maxSubscribedBytes": 12}
  steps:
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}]}}
    - {"accept": true}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"storeChanged": {"side": "server", "type": "Unit", "set": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"bravo\"])"}]}}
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
    - "client subscriptionRefused 1 store Unit limit"
    - "server storeChanged"
```

---

## Test: A cache that can only free statically subscribed entries refuses the static subscription

With `maxStoreBytes` 10 the receiver's cache holds one entry, `fleet.alpha` from the static subscription's initial state. Resolving a `@Slot` entry could only free that subscribed entry, so the receiver refuses the static subscription with `limit` and evicts `fleet.alpha`.

### Case description

```yaml
gesBlock: case
id: static-receiver-limit
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nschema :Contact as { label: :Text max 16 }\nschema :Ping as { value: :Number integer between 0 and 9 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nhandle @Crew of :Contact with id :Text max 32\nhandle @Slot of :Contact keyed by @Crew with part :Number integer between 0 and 15\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit sending state\n  server owns @Slot\n  client subscribes @Unit\n}\n"]
  network: "Game"
  token: ""
  clientOptions: {"maxStoreBytes": 10}
  steps:
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"own": {"side": "server", "type": "Slot", "objects": [{"id": "fleet.alpha", "part": 1, "state": ":Record(\"Contact\", [label: \"one\"])"}]}}
    - {"accept": true}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"resolve": {"side": "client", "handles": [{"type": "Slot", "id": "fleet.alpha", "part": 1}]}}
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
    - "client store 1"
    - "client cacheAdded fleet.alpha"
    - "client resolve queued"
    - "client subscriptionRefused 1 store Unit limit"
    - "client store 1"
    - "client cacheEvicted fleet.alpha"
    - "client store 0"
    - "client cacheAdded fleet.alpha 1"
    - "client cache Unit 0"
```

---

## Test: A server subscribes to a store the client owns

With `server subscribes @Crew` the client serves its store to the server after the handshake, before its later message.

### Case description

```yaml
gesBlock: case
id: static-server-side
requires:
  optional: [network-client-stores]
networkApi:
  sources: ["schema :Contact as { label: :Text max 16 }\nhandle @Crew of :Contact with id :Text max 32\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  client sends :Note reliable\n  client owns @Crew\n  server subscribes @Crew\n}\n"]
  network: "Game"
  token: ""
  steps:
    - {"advance": 0}
    - {"own": {"side": "client", "type": "Crew", "objects": [{"id": "crew.one", "state": ":Record(\"Contact\", [label: \"one\"])"}]}}
    - {"accept": true}
    - {"advance": 0}
    - {"send": {"side": "client", "route": 0, "payload": "05"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "server", "type": "Crew"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server store 0"
    - "server cacheAdded crew.one"
    - "client send queued"
    - "server message 0 05"
    - "server cache Crew 1"
    - "server entry crew.one - {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Contact\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A login pushes a private entry before a later message and a logout hides it again

The entry subscription to the private `ann` is accepted with `notVisible`. Setting the viewer to `ann` re-tests the entry and queues a pushed frame with its full state before the message sent after the call; clearing the party values at logout pushes the `notVisible` marker.

### Case description

```yaml
gesBlock: case
id: visibility-login-push
networkApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard }\nschema :Banner as { team: :Tag(#red, #blue) }\nhandle @Profile of :Profile with id :Text max 32\nhandle @Banner of :Banner with id :Text max 32\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Account as {\n  party viewer: @Profile\n  party team: :Tag(#red, #blue)\n  party level: :Number integer between 0 and 99\n  server sends :Note reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n  server owns @Banner visible where team = party.team\n}\n"]
  network: "Account"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Profile", "objects": [{"id": "ann", "state": ":Record(\"Profile\", [name: \"ann\", card: :Record(\"ProfileCard\", [isPublic: false, team: #red])])"}, {"id": "bob", "state": ":Record(\"Profile\", [name: \"bob\", card: :Record(\"ProfileCard\", [isPublic: true, team: #blue])])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Profile", "handle": {"id": "ann"}}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"setParty": {"side": "server", "values": "viewer: @Profile:ann"}}
    - {"send": {"side": "server", "route": 0, "payload": "02"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Profile"}}
    - {"setParty": {"side": "server"}}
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
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheRemoved ann notVisible"
    - "server setParty"
    - "server send queued"
    - "client store 1"
    - "client storeChange created ann"
    - "client cacheAdded ann"
    - "client message 0 02"
    - "client cache Profile 1"
    - "client entry ann - {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"isPublic\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"team\",\"value\":{\"type\":\"Tag\",\"value\":\"red\"}}],\"name\":\"ProfileCard\",\"type\":\"Record\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"ann\"}}],\"name\":\"Profile\",\"type\":\"Record\"},\"version\":1}"
    - "server setParty"
    - "client store 1"
    - "client storeChange removed ann"
    - "client cacheRemoved ann notVisible"
    - "client cache Profile 0"
```

---

## Test: A logout hides a fetched entry that no subscription covers

The receiver fetched `ann` while the viewer was `ann` and holds it without a subscription. Clearing the party values pushes a `notVisible` marker for it, while the public `bob` stays.

### Case description

```yaml
gesBlock: case
id: visibility-logout-fetched
networkApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard }\nschema :Banner as { team: :Tag(#red, #blue) }\nhandle @Profile of :Profile with id :Text max 32\nhandle @Banner of :Banner with id :Text max 32\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Account as {\n  party viewer: @Profile\n  party team: :Tag(#red, #blue)\n  party level: :Number integer between 0 and 99\n  server sends :Note reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n  server owns @Banner visible where team = party.team\n}\n"]
  network: "Account"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Profile", "objects": [{"id": "ann", "state": ":Record(\"Profile\", [name: \"ann\", card: :Record(\"ProfileCard\", [isPublic: false, team: #red])])"}, {"id": "bob", "state": ":Record(\"Profile\", [name: \"bob\", card: :Record(\"ProfileCard\", [isPublic: true, team: #blue])])"}]}}
    - {"setParty": {"side": "server", "values": "viewer: @Profile:ann"}}
    - {"resolve": {"side": "client", "handles": [{"type": "Profile", "id": "ann"}, {"type": "Profile", "id": "bob"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"setParty": {"side": "server"}}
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
    - "client cacheAdded ann"
    - "client cacheAdded bob"
    - "server setParty"
    - "client store 1"
    - "client storeChange removed ann"
    - "client cacheRemoved ann notVisible"
    - "client cache Profile 1"
    - "client entry bob - {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"isPublic\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"team\",\"value\":{\"type\":\"Tag\",\"value\":\"blue\"}}],\"name\":\"ProfileCard\",\"type\":\"Record\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"bob\"}}],\"name\":\"Profile\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: Equal party values and unchanged answers push nothing

Setting the viewer the connection holds already does nothing. A change of `level`, which no rule reads, re-tests every entry the client holds, because a resolver may read it; no answer changes, so no pushed frame arrives.

### Case description

```yaml
gesBlock: case
id: visibility-unchanged-party
networkApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard }\nschema :Banner as { team: :Tag(#red, #blue) }\nhandle @Profile of :Profile with id :Text max 32\nhandle @Banner of :Banner with id :Text max 32\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Account as {\n  party viewer: @Profile\n  party team: :Tag(#red, #blue)\n  party level: :Number integer between 0 and 99\n  server sends :Note reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n  server owns @Banner visible where team = party.team\n}\n"]
  network: "Account"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Profile", "objects": [{"id": "ann", "state": ":Record(\"Profile\", [name: \"ann\", card: :Record(\"ProfileCard\", [isPublic: false, team: #red])])"}, {"id": "bob", "state": ":Record(\"Profile\", [name: \"bob\", card: :Record(\"ProfileCard\", [isPublic: true, team: #blue])])"}]}}
    - {"setParty": {"side": "server", "values": "viewer: @Profile:ann"}}
    - {"storeSubscribe": {"side": "client", "type": "Profile"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"setParty": {"side": "server", "values": "viewer: @Profile:ann"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"setParty": {"side": "server", "values": "viewer: @Profile:ann\nlevel: 5"}}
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
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheAdded ann"
    - "client cacheAdded bob"
    - "server setParty"
    - "server setParty"
    - "client cache Profile 2"
    - "client entry ann - {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"isPublic\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"team\",\"value\":{\"type\":\"Tag\",\"value\":\"red\"}}],\"name\":\"ProfileCard\",\"type\":\"Record\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"ann\"}}],\"name\":\"Profile\",\"type\":\"Record\"},\"version\":1}"
    - "client entry bob - {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"isPublic\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"team\",\"value\":{\"type\":\"Tag\",\"value\":\"blue\"}}],\"name\":\"ProfileCard\",\"type\":\"Record\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"bob\"}}],\"name\":\"Profile\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A party change re-tests a store without a rule whose resolver hides by party values

The store of `@Secret` has no visibility rule, but its resolver answers `plan` `notVisible` unless the party value `admin` is `true`. Revoking `admin` pushes `plan` `notVisible`; granting it again pushes `plan` in full. `memo`, which the resolver always shows, travels in neither push.

### Case description

```yaml
gesBlock: case
id: visibility-resolver-party-push
networkApi:
  sources: ["schema :Secret as { name: :Text max 16 }\nhandle @Secret of :Secret with id :Text max 32\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Vault as {\n  party admin: :Boolean\n  server sends :Note reliable\n  server owns @Secret\n}\n"]
  network: "Vault"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Secret", "objects": [{"id": "memo", "state": ":Record(\"Secret\", [name: \"memo\"])"}, {"id": "plan", "state": ":Record(\"Secret\", [name: \"plan\"])", "visibleIf": "admin"}]}}
    - {"setParty": {"side": "server", "values": "admin: true"}}
    - {"storeSubscribe": {"side": "client", "type": "Secret"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"setParty": {"side": "server", "values": "admin: false"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Secret"}}
    - {"setParty": {"side": "server", "values": "admin: true"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Secret"}}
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
    - "client storeSubscribe true"
    - "client store 0"
    - "client cacheAdded memo"
    - "client cacheAdded plan"
    - "server setParty"
    - "client store 0"
    - "client storeChange removed plan"
    - "client cacheRemoved plan notVisible"
    - "client cache Secret 1"
    - "client entry memo - {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"memo\"}}],\"name\":\"Secret\",\"type\":\"Record\"},\"version\":1}"
    - "server setParty"
    - "client store 0"
    - "client storeChange created plan"
    - "client cacheAdded plan"
    - "client cache Secret 2"
    - "client entry memo - {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"memo\"}}],\"name\":\"Secret\",\"type\":\"Record\"},\"version\":1}"
    - "client entry plan - {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"plan\"}}],\"name\":\"Secret\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A tag rule over a store subscription follows the party's team

The rule `team = party.team` hides every banner while the team is not set, so the initial state of the store subscription is empty. Setting the team `red` pushes the red banner; switching to `blue` pushes the red one `notVisible` and the blue one in full, in one frame; a commit that turns the blue banner red pushes it `notVisible`.

### Case description

```yaml
gesBlock: case
id: visibility-store-target-tag
networkApi:
  sources: ["schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }\nschema :Profile as { name: :Text max 16, card: :ProfileCard }\nschema :Banner as { team: :Tag(#red, #blue) }\nhandle @Profile of :Profile with id :Text max 32\nhandle @Banner of :Banner with id :Text max 32\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Account as {\n  party viewer: @Profile\n  party team: :Tag(#red, #blue)\n  party level: :Number integer between 0 and 99\n  server sends :Note reliable\n  server owns @Profile visible where card.isPublic or self = party.viewer\n  server owns @Banner visible where team = party.team\n}\n"]
  network: "Account"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Banner", "objects": [{"id": "north", "state": ":Record(\"Banner\", [team: #red])"}, {"id": "south", "state": ":Record(\"Banner\", [team: #blue])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Banner"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"setParty": {"side": "server", "values": "team: #red"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"setParty": {"side": "server", "values": "team: #blue"}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Banner"}}
    - {"storeChanged": {"side": "server", "type": "Banner", "set": [{"id": "south", "state": ":Record(\"Banner\", [team: #red])"}]}}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"read": {"side": "client", "type": "Banner"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client storeSubscribe true"
    - "server setParty"
    - "client store 0"
    - "client storeChange created north"
    - "client cacheAdded north"
    - "server setParty"
    - "client store 0"
    - "client storeChange removed north"
    - "client storeChange created south"
    - "client cacheAdded south"
    - "client cacheRemoved north notVisible"
    - "client cache Banner 1"
    - "client entry south - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Tag\",\"value\":\"blue\"}}],\"name\":\"Banner\",\"type\":\"Record\"},\"version\":1}"
    - "server storeChanged"
    - "client store 0"
    - "client storeChange removed south"
    - "client cacheRemoved south notVisible"
    - "client cache Banner 0"
```
