---
formatVersion: 1
suiteId: network.id-values
title: GES network stores with ids of several values
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network stores with ids of several values

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

This suite verifies stores of handle types whose id is a List or a record
([Ids of several values](../../../specs/Schemas.md#ids-of-several-values)). A step may give the id of a handle as a value,
which the type turns into its canonical text. Traces follow the [store suite](stores.md) and the
[subscription suite](subscriptions.md).

---

## Test: Both orders of a List name one entry

The owner holds the entry of `Draft` and `Partner`. The receiver resolves the List in the other order, with a repeat, and gets that entry; resolving the first order afterwards finds the entry held and unchanged. A subscription in the other order covers it, and a change the owner reports in that order reaches it.

### Case description

```yaml
gesBlock: case
id: set-orders
requires:
  optional: [network-id-values]
networkApi:
  sources: ["schema :State as { n: :Number integer between 0 and 9 }\ntype :TagName as :Text max 24\nhandle @WorkflowList of :State with id :List(:TagName) max 8 versioned by hash(#ges)\nhandle @Note of :State keyed by @WorkflowList with part :Number integer between 0 and 9\nwire schema :Open as { list: @WorkflowList }\nnetwork :Game as {\n  client sends :Open reliable\n  server owns @WorkflowList\n  server owns @Note\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "WorkflowList", "objects": [{"id": {"type": ":List", "items": [{"type": ":Text", "value": "Draft"}, {"type": ":Text", "value": "Partner"}]}, "state": ":Record(\"State\", [n: 1])"}, {"id": {"type": ":List", "items": []}, "state": ":Record(\"State\", [n: 2])"}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "WorkflowList", "id": {"type": ":List", "items": [{"type": ":Text", "value": "Partner"}, {"type": ":Text", "value": "Draft"}, {"type": ":Text", "value": "Partner"}]}}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"resolve": {"side": "client", "handles": [{"type": "WorkflowList", "id": {"type": ":List", "items": [{"type": ":Text", "value": "Draft"}, {"type": ":Text", "value": "Partner"}]}}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowList", "handle": {"id": {"type": ":List", "items": [{"type": ":Text", "value": "Partner"}, {"type": ":Text", "value": "Draft"}, {"type": ":Text", "value": "Partner"}]}}}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "WorkflowList", "set": [{"id": {"type": ":List", "items": [{"type": ":Text", "value": "Partner"}, {"type": ":Text", "value": "Draft"}, {"type": ":Text", "value": "Partner"}]}, "state": ":Record(\"State\", [n: 5])"}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "WorkflowList"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e019d0ff1ff7f62b2a701bbee7059a0498cdb8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client resolve queued"
    - "client packet 05020000030000001818020100135b224472616674222c22506172746e6572225d02"
    - "server packet 05030000000000000000030000005d5d030100135b224472616674222c22506172746e6572225d02004bf5122f344554c53bde2ebb8cd2b7e3d1600ad631c385a5d7cce23c7785459a0220816b96b142ae454bccf9656aae8691edf71525de477f98ea0fd894fcd0a079430101"
    - "client store 1"
    - "client cacheAdded [\"Draft\",\"Partner\"]"
    - "client resolve queued"
    - "client packet 05030100000000000000030100001818020100135b224472616674222c22506172746e6572225d02"
    - "server packet 05030100010001000000030100001919030100135b224472616674222c22506172746e6572225d0202"
    - "client storeSubscribe true"
    - "client packet 0503020001000100000003020000191909010200135b224472616674222c22506172746e6572225d02"
    - "server packet 05030200020003000000030200001919030100135b224472616674222c22506172746e6572225d02020303000003030b0100"
    - "server storeChanged"
    - "server packet 05030300020003000000030400005e5e0c010100135b224472616674222c22506172746e6572225d0200e77b9a9ae9e30b0dbdb6f510a264ef9de781501d7b6b92ae89eb059c5ab743db022071850961c3ab78275be6bf1d342dc8bd18deac6dfc0b9e27d00246f0d934b9200105"
    - "client store 1"
    - "client storeChange changed [\"Draft\",\"Partner\"]"
    - "client cacheChanged [\"Draft\",\"Partner\"]"
    - "client cache WorkflowList 1"
    - "client entry [\"Draft\",\"Partner\"] 71850961c3ab78275be6bf1d342dc8bd18deac6dfc0b9e27d00246f0d934b920 {\"value\":{\"entries\":[{\"key\":\"n\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}}],\"name\":\"State\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: Another spelling is no entry

A handle whose Text spells the List in the other order is no id of the type: resolving it and subscribing to it asks the owner for nothing.

### Case description

```yaml
gesBlock: case
id: other-spelling
requires:
  optional: [network-id-values, network-id-spelling]
networkApi:
  sources: ["schema :State as { n: :Number integer between 0 and 9 }\ntype :TagName as :Text max 24\nhandle @WorkflowList of :State with id :List(:TagName) max 8 versioned by hash(#ges)\nhandle @Note of :State keyed by @WorkflowList with part :Number integer between 0 and 9\nwire schema :Open as { list: @WorkflowList }\nnetwork :Game as {\n  client sends :Open reliable\n  server owns @WorkflowList\n  server owns @Note\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "WorkflowList", "objects": [{"id": {"type": ":List", "items": [{"type": ":Text", "value": "Draft"}, {"type": ":Text", "value": "Partner"}]}, "state": ":Record(\"State\", [n: 1])"}, {"id": {"type": ":List", "items": []}, "state": ":Record(\"State\", [n: 2])"}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "WorkflowList", "id": "[\"Partner\",\"Draft\"]"}]}}
    - {"transmit": "client"}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowList", "handle": {"id": "[\"Partner\",\"Draft\"]"}}}
    - {"transmit": "client"}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e019d0ff1ff7f62b2a701bbee7059a0498cdb8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client resolve queued"
    - "client storeSubscribe false"
```

---

## Test: The parts of a root named in either order

A keyed type takes the value of its root's id, so a subscription to the parts of the root in the other order covers them.

### Case description

```yaml
gesBlock: case
id: root-of-parts
requires:
  optional: [network-id-values]
networkApi:
  sources: ["schema :State as { n: :Number integer between 0 and 9 }\ntype :TagName as :Text max 24\nhandle @WorkflowList of :State with id :List(:TagName) max 8 versioned by hash(#ges)\nhandle @Note of :State keyed by @WorkflowList with part :Number integer between 0 and 9\nwire schema :Open as { list: @WorkflowList }\nnetwork :Game as {\n  client sends :Open reliable\n  server owns @WorkflowList\n  server owns @Note\n}\n"]
  network: "Game"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Note", "objects": [{"id": {"type": ":List", "items": [{"type": ":Text", "value": "Draft"}, {"type": ":Text", "value": "Partner"}]}, "part": 1, "state": ":Record(\"State\", [n: 1])"}, {"id": {"type": ":List", "items": [{"type": ":Text", "value": "Draft"}, {"type": ":Text", "value": "Partner"}]}, "part": 2, "state": ":Record(\"State\", [n: 2])"}, {"id": {"type": ":List", "items": []}, "part": 1, "state": ":Record(\"State\", [n: 3])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Note", "root": {"type": ":List", "items": [{"type": ":Text", "value": "Partner"}, {"type": ":Text", "value": "Draft"}, {"type": ":Text", "value": "Partner"}]}}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Note"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e019d0ff1ff7f62b2a701bbee7059a0498cdb8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client packet 0502000002000000191909010100135b224472616674222c22506172746e6572225d02"
    - "server packet 05030000000000000000020000007878030200135b224472616674222c22506172746e6572225d0102004bf5122f344554c53bde2ebb8cd2b7e3d1600ad631c385a5d7cce23c7785459a00010100135b224472616674222c22506172746e6572225d010400dbc1b4c900ffe48d575b5da5c638040125f65db0fe3e24494b76ea986457d9860001020201000003030b0100"
    - "client store 0"
    - "client cacheAdded [\"Draft\",\"Partner\"] 1"
    - "client cacheAdded [\"Draft\",\"Partner\"] 2"
    - "client cache Note 2"
    - "client entry [\"Draft\",\"Partner\"] 1 - {\"value\":{\"entries\":[{\"key\":\"n\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"name\":\"State\",\"type\":\"Record\"},\"version\":1}"
    - "client entry [\"Draft\",\"Partner\"] 2 - {\"value\":{\"entries\":[{\"key\":\"n\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}}],\"name\":\"State\",\"type\":\"Record\"},\"version\":1}"
```
