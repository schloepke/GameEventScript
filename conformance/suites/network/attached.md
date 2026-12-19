---
formatVersion: 1
suiteId: network.attached
title: GES network stores of attached types
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network stores of attached types

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the [attached types](../../../specs/Network.md#attached-types) of a block: an `attached` line gives the
type a store with rights of its own, and its entries leave every client with their root. Traces follow the
[view suite](views.md).

---

## Test: An attached line is a store of its own

The party reads `@Account` of itself only, `:AccountPublic` of everybody and, through the rule of the line of `@Personal`,
only its own attached entry: the rule compares the root of the entry. The line of `@Seat` has no rule, so every seat
arrives, although the rule of the full state hides their roots.

### Case description

```yaml
gesBlock: case
id: attached-line-store
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Account as { name: :Text max 16, isOpen: :Boolean }\nschema :Personal as { mail: :Text max 16, score: :Number integer between 0 and 99 }\nschema :Seat as { label: :Text max 16, locked: :Boolean }\nprojection :AccountPublic of :Account as { name }\nhandle @Account of :Account with id :Number integer between 0 and 999 versioned by revision\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 99\nhandle @Badge of :Seat keyed by @Account\nwire schema :Note as { personal: @Personal optional, seat: @Seat optional, badge: @Badge optional }\nnetwork :Desk as {\n  party account: @Account\n  server sends :Note reliable\n  server owns @Account {\n    as @Account visible where self = party.account\n    as :AccountPublic\n    attached @Personal visible where self.@root = party.account\n    attached @Seat\n  }\n  server owns @Badge\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Account", "objects": [{"id": 1, "state": ":Record(\"Account\", [name: \"one\", isOpen: true])", "revision": 1}, {"id": 2, "state": ":Record(\"Account\", [name: \"two\", isOpen: true])", "revision": 1}]}}
    - {"own": {"side": "server", "type": "Personal", "objects": [{"id": 1, "state": ":Record(\"Personal\", [mail: \"a\", score: 1])", "revision": 1}, {"id": 2, "state": ":Record(\"Personal\", [mail: \"b\", score: 1])", "revision": 1}]}}
    - {"own": {"side": "server", "type": "Seat", "objects": [{"id": 1, "part": 3, "state": ":Record(\"Seat\", [label: \"left\", locked: false])", "revision": 1}, {"id": 2, "part": 0, "state": ":Record(\"Seat\", [label: \"right\", locked: false])", "revision": 1}]}}
    - {"setParty": {"side": "server", "values": "account: @Account:1"}}
    - {"storeSubscribe": {"side": "client", "type": "Account"}}
    - {"storeSubscribe": {"side": "client", "type": "Personal"}}
    - {"storeSubscribe": {"side": "client", "type": "Seat"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Account"}}
    - {"read": {"side": "client", "type": "Personal"}}
    - {"read": {"side": "client", "type": "Seat"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e017dd500e89df6e7c7019efb6c7cb6901abc8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server setParty"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client packet 05020000020000000303090100050100000303090200060200000303090300"
    - "server packet 05030000000000000000020000002c2c03010102020000da45cadb92b1be0b7601d89c1cbbbb478e9571d3c7457182d315edafdbfd530004e3cdad2c0201000003030b0100050200002b2b030101020200eb8a85b2d2c9ae2180765297f5c8ce0546a4cd961f13f2a86d3d975b87cd38160003212c000503000003030b0200060400005b5b03020102010600ff6b6e708f0e86c2387c544ae82d4cefb53b46b48e6ff8626dfa6f43cfa90d5f000584adcc8c0e01040100001caf2d2803ec0d0c15dfa02da10acf2d1fef9cb1a54f6c2d69eb938bcd26a6dd0006452eed0c8d0e0605000003030b0300"
    - "client store 0"
    - "client cacheAdded 1"
    - "client store 3"
    - "client cacheAdded 1"
    - "client store 4"
    - "client cacheAdded 1 3"
    - "client cacheAdded 2 0"
    - "client cache Account 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"isOpen\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Account\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Personal 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"mail\",\"value\":{\"type\":\"Text\",\"value\":\"a\"}},{\"key\":\"score\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"name\":\"Personal\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Seat 2"
    - "client entry 1 3 - {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"left\"}},{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}}],\"name\":\"Seat\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 0 - {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"right\"}},{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}}],\"name\":\"Seat\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A party change moves attached entries

The party becomes `2`: the client loses the attached entry of root `1` with the reason `notVisible` and receives that of
root `2`.

### Case description

```yaml
gesBlock: case
id: attached-party-change
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Account as { name: :Text max 16, isOpen: :Boolean }\nschema :Personal as { mail: :Text max 16, score: :Number integer between 0 and 99 }\nschema :Seat as { label: :Text max 16, locked: :Boolean }\nprojection :AccountPublic of :Account as { name }\nhandle @Account of :Account with id :Number integer between 0 and 999 versioned by revision\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 99\nhandle @Badge of :Seat keyed by @Account\nwire schema :Note as { personal: @Personal optional, seat: @Seat optional, badge: @Badge optional }\nnetwork :Desk as {\n  party account: @Account\n  server sends :Note reliable\n  server owns @Account {\n    as @Account visible where self = party.account\n    as :AccountPublic\n    attached @Personal visible where self.@root = party.account\n    attached @Seat\n  }\n  server owns @Badge\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Personal", "objects": [{"id": 1, "state": ":Record(\"Personal\", [mail: \"a\", score: 1])", "revision": 1}, {"id": 2, "state": ":Record(\"Personal\", [mail: \"b\", score: 1])", "revision": 1}]}}
    - {"setParty": {"side": "server", "values": "account: @Account:1"}}
    - {"storeSubscribe": {"side": "client", "type": "Personal"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"setParty": {"side": "server", "values": "account: @Account:2"}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Personal"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e017dd500e89df6e7c7019efb6c7cb6901abc8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server setParty"
    - "client storeSubscribe true"
    - "client packet 05020000050000000303090100"
    - "server packet 05030000000000000000050000002b2b030101020200eb8a85b2d2c9ae2180765297f5c8ce0546a4cd961f13f2a86d3d975b87cd38160003212c000501000003030b0100"
    - "client store 3"
    - "client cacheAdded 1"
    - "server setParty"
    - "server packet 050301000000000000000502000030300c01020102020501040200f860e81f87328e1e8f559a48ccfb2bc72129d951f8e6f7b3496210722c173de50003412c00"
    - "client store 3"
    - "client storeChange removed 1"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "client cacheRemoved 1 notVisible"
    - "client cache Personal 1"
    - "client entry 2 - {\"value\":{\"entries\":[{\"key\":\"mail\",\"value\":{\"type\":\"Text\",\"value\":\"b\"}},{\"key\":\"score\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"name\":\"Personal\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: Removing a root removes its attached entries from every client

The client holds attached entries of two roots and never subscribed to `@Account`. The owner reports the removal of root `1`
and nothing for the attached types, whose resolver still answers. The client drops the attached entries of root `1` with
the same push, the owner asks no resolver for them, and root `2` keeps its entries. The entry of `@Badge`, which is
`keyed by @Account`, stays: it lives on without its root.

### Case description

```yaml
gesBlock: case
id: attached-root-removed
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Account as { name: :Text max 16, isOpen: :Boolean }\nschema :Personal as { mail: :Text max 16, score: :Number integer between 0 and 99 }\nschema :Seat as { label: :Text max 16, locked: :Boolean }\nprojection :AccountPublic of :Account as { name }\nhandle @Account of :Account with id :Number integer between 0 and 999 versioned by revision\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 99\nhandle @Badge of :Seat keyed by @Account\nwire schema :Note as { personal: @Personal optional, seat: @Seat optional, badge: @Badge optional }\nnetwork :Desk as {\n  party account: @Account\n  server sends :Note reliable\n  server owns @Account {\n    as @Account visible where self = party.account\n    as :AccountPublic\n    attached @Personal visible where self.@root = party.account\n    attached @Seat\n  }\n  server owns @Badge\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Account", "objects": [{"id": 1, "state": ":Record(\"Account\", [name: \"one\", isOpen: true])", "revision": 1}, {"id": 2, "state": ":Record(\"Account\", [name: \"two\", isOpen: true])", "revision": 1}], "traceResolve": true}}
    - {"own": {"side": "server", "type": "Personal", "objects": [{"id": 1, "state": ":Record(\"Personal\", [mail: \"a\", score: 1])", "revision": 1}, {"id": 2, "state": ":Record(\"Personal\", [mail: \"b\", score: 1])", "revision": 1}], "traceResolve": true}}
    - {"own": {"side": "server", "type": "Seat", "objects": [{"id": 1, "part": 0, "state": ":Record(\"Seat\", [label: \"left\", locked: false])", "revision": 1}, {"id": 1, "part": 7, "state": ":Record(\"Seat\", [label: \"right\", locked: false])", "revision": 1}, {"id": 2, "part": 0, "state": ":Record(\"Seat\", [label: \"front\", locked: false])", "revision": 1}], "traceResolve": true}}
    - {"own": {"side": "server", "type": "Badge", "objects": [{"id": 1, "state": ":Record(\"Seat\", [label: \"gold\", locked: false])"}]}}
    - {"setParty": {"side": "server", "values": "account: @Account:1"}}
    - {"storeSubscribe": {"side": "client", "type": "Personal"}}
    - {"storeSubscribe": {"side": "client", "type": "Seat"}}
    - {"storeSubscribe": {"side": "client", "type": "Badge"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Account", "remove": [{"id": 1}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Personal"}}
    - {"read": {"side": "client", "type": "Seat"}}
    - {"read": {"side": "client", "type": "Badge"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e017dd500e89df6e7c7019efb6c7cb6901abc8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server setParty"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client packet 05020000050000000303090100060100000303090200040200000303090300"
    - "server resolves 1 full"
    - "server resolves 2 full"
    - "server resolves 1 full"
    - "server resolves 1 full"
    - "server resolves 2 full"
    - "server packet 05030000000000000000050000002b2b030101020200eb8a85b2d2c9ae2180765297f5c8ce0546a4cd961f13f2a86d3d975b87cd38160003212c000501000003030b0100060200008801880103030102010000ff6b6e708f0e86c2387c544ae82d4cefb53b46b48e6ff8626dfa6f43cfa90d5f000584adcc8c0e0102010e001caf2d2803ec0d0c15dfa02da10acf2d1fef9cb1a54f6c2d69eb938bcd26a6dd0006452eed0c8d0e0104010000f5af8815de10460abc9bb398cf9ae9f3434c8039f5342f1ddc169263f496ad8b0006c54ceecd8d0e0603000003030b0200040400002d2d030101020200bc867df3aa94a25b53a6f3ff34b89b2e3ece57a541ccc9e9e59b40fe62ad8add0005e4ec8d8d0c0405000003030b0300"
    - "client store 3"
    - "client cacheAdded 1"
    - "client store 4"
    - "client cacheAdded 1 0"
    - "client cacheAdded 1 7"
    - "client cacheAdded 2 0"
    - "client store 2"
    - "client cacheAdded 1"
    - "server storeChanged"
    - "server packet 050301000000000000000506000007070c010101020204060700000d0d0c010201020100040102010e04"
    - "client store 3"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 4"
    - "client storeChange removed 1 0"
    - "client storeChange removed 1 7"
    - "client cacheRemoved 1 0 missing"
    - "client cacheRemoved 1 7 missing"
    - "client cache Personal 0"
    - "client cache Seat 1"
    - "client entry 2 0 - {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"front\"}},{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}}],\"name\":\"Seat\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Badge 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"gold\"}},{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}}],\"name\":\"Seat\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: Removing a root removes attached entries the client only fetched

Without a subscription the client holds the attached entry because it asked for it once. The removal of the root reaches it
like a subscribed one; a root of which the client holds nothing sends nothing.

### Case description

```yaml
gesBlock: case
id: attached-root-removed-held
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Account as { name: :Text max 16, isOpen: :Boolean }\nschema :Personal as { mail: :Text max 16, score: :Number integer between 0 and 99 }\nschema :Seat as { label: :Text max 16, locked: :Boolean }\nprojection :AccountPublic of :Account as { name }\nhandle @Account of :Account with id :Number integer between 0 and 999 versioned by revision\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 99\nhandle @Badge of :Seat keyed by @Account\nwire schema :Note as { personal: @Personal optional, seat: @Seat optional, badge: @Badge optional }\nnetwork :Desk as {\n  party account: @Account\n  server sends :Note reliable\n  server owns @Account {\n    as @Account visible where self = party.account\n    as :AccountPublic\n    attached @Personal visible where self.@root = party.account\n    attached @Seat\n  }\n  server owns @Badge\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Account", "objects": [{"id": 1, "state": ":Record(\"Account\", [name: \"one\", isOpen: true])", "revision": 1}, {"id": 2, "state": ":Record(\"Account\", [name: \"two\", isOpen: true])", "revision": 1}]}}
    - {"own": {"side": "server", "type": "Seat", "objects": [{"id": 1, "part": 4, "state": ":Record(\"Seat\", [label: \"left\", locked: false])", "revision": 1}, {"id": 2, "part": 4, "state": ":Record(\"Seat\", [label: \"right\", locked: false])", "revision": 1}]}}
    - {"setParty": {"side": "server", "values": "account: @Account:1"}}
    - {"resolve": {"side": "client", "handles": [{"type": "Seat", "id": 1, "part": 4}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Account", "remove": [{"id": 2}]}}
    - {"transmit": "server"}
    - {"storeChanged": {"side": "server", "type": "Account", "remove": [{"id": 1}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Seat"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e017dd500e89df6e7c7019efb6c7cb6901abc8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server setParty"
    - "client resolve queued"
    - "client packet 05020000060000000606020101020108"
    - "server packet 05030000000000000000060000002e2e03010102010800ff6b6e708f0e86c2387c544ae82d4cefb53b46b48e6ff8626dfa6f43cfa90d5f000584adcc8c0e"
    - "client store 4"
    - "client cacheAdded 1 4"
    - "server storeChanged"
    - "server storeChanged"
    - "server packet 050301000000000000000601000008080c01010102010804"
    - "client store 4"
    - "client storeChange removed 1 4"
    - "client cacheRemoved 1 4 missing"
    - "client cache Seat 0"
```

---

## Test: A removed root and its attached entries leave together

The client subscribes to the root and to its attached entries. The removal sends the frame of the root first and then one of
each attached store.

### Case description

```yaml
gesBlock: case
id: attached-root-removed-subscribed
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Account as { name: :Text max 16, isOpen: :Boolean }\nschema :Personal as { mail: :Text max 16, score: :Number integer between 0 and 99 }\nschema :Seat as { label: :Text max 16, locked: :Boolean }\nprojection :AccountPublic of :Account as { name }\nhandle @Account of :Account with id :Number integer between 0 and 999 versioned by revision\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 99\nhandle @Badge of :Seat keyed by @Account\nwire schema :Note as { personal: @Personal optional, seat: @Seat optional, badge: @Badge optional }\nnetwork :Desk as {\n  party account: @Account\n  server sends :Note reliable\n  server owns @Account {\n    as @Account visible where self = party.account\n    as :AccountPublic\n    attached @Personal visible where self.@root = party.account\n    attached @Seat\n  }\n  server owns @Badge\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Account", "objects": [{"id": 1, "state": ":Record(\"Account\", [name: \"one\", isOpen: true])", "revision": 1}]}}
    - {"own": {"side": "server", "type": "Personal", "objects": [{"id": 1, "state": ":Record(\"Personal\", [mail: \"a\", score: 1])", "revision": 1}]}}
    - {"own": {"side": "server", "type": "Seat", "objects": [{"id": 1, "part": 4, "state": ":Record(\"Seat\", [label: \"left\", locked: false])", "revision": 1}]}}
    - {"setParty": {"side": "server", "values": "account: @Account:1"}}
    - {"storeSubscribe": {"side": "client", "type": "Account"}}
    - {"storeSubscribe": {"side": "client", "type": "Personal"}}
    - {"storeSubscribe": {"side": "client", "type": "Seat", "root": 1}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Account", "remove": [{"id": 1}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Account"}}
    - {"read": {"side": "client", "type": "Personal"}}
    - {"read": {"side": "client", "type": "Seat"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e017dd500e89df6e7c7019efb6c7cb6901abc8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server setParty"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client packet 05020000020000000303090100050100000303090200060200000606090301010202"
    - "server packet 05030000000000000000020000002c2c03010102020000da45cadb92b1be0b7601d89c1cbbbb478e9571d3c7457182d315edafdbfd530004e3cdad2c0201000003030b0100050200002b2b030101020200eb8a85b2d2c9ae2180765297f5c8ce0546a4cd961f13f2a86d3d975b87cd38160003212c000503000003030b0200060400002e2e03010102010800ff6b6e708f0e86c2387c544ae82d4cefb53b46b48e6ff8626dfa6f43cfa90d5f000584adcc8c0e0605000003030b0300"
    - "client store 0"
    - "client cacheAdded 1"
    - "client store 3"
    - "client cacheAdded 1"
    - "client store 4"
    - "client cacheAdded 1 4"
    - "server storeChanged"
    - "server packet 050301000000000000000206000007070c0101010202040507000007070c0101010202040608000008080c01010102010804"
    - "client store 0"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 3"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 4"
    - "client storeChange removed 1 4"
    - "client cacheRemoved 1 4 missing"
    - "client cache Account 0"
    - "client cache Personal 0"
    - "client cache Seat 0"
```

---

## Test: Removing a root without a block

On a route without a block the attached type that a message reaches has a store too, and its entries end with their root in
the same way.

### Case description

```yaml
gesBlock: case
id: attached-root-removed-route
networkApi:
  sources: ["schema :Account as { name: :Text max 16, isOpen: :Boolean }\nschema :Personal as { mail: :Text max 16, score: :Number integer between 0 and 99 }\nschema :Seat as { label: :Text max 16, locked: :Boolean }\nprojection :AccountPublic of :Account as { name }\nhandle @Account of :Account with id :Number integer between 0 and 999 versioned by revision\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 99\nhandle @Badge of :Seat keyed by @Account\nwire schema :Note as { personal: @Personal optional, seat: @Seat optional, badge: @Badge optional }\nnetwork :Desk as {\n  server sends :Note reliable\n  server owns @Account\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Account", "objects": [{"id": 1, "state": ":Record(\"Account\", [name: \"one\", isOpen: true])", "revision": 1}, {"id": 2, "state": ":Record(\"Account\", [name: \"two\", isOpen: true])", "revision": 1}]}}
    - {"own": {"side": "server", "type": "Seat", "objects": [{"id": 1, "part": 4, "state": ":Record(\"Seat\", [label: \"left\", locked: false])", "revision": 1}, {"id": 2, "part": 4, "state": ":Record(\"Seat\", [label: \"right\", locked: false])", "revision": 1}]}}
    - {"storeSubscribe": {"side": "client", "type": "Seat"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Account", "remove": [{"id": 1}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Seat"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e012748c26cf85ece13019efb6c7cb6901abc8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client packet 05020000040000000303090100"
    - "server packet 05030000000000000000040000005d5d03020102010800ff6b6e708f0e86c2387c544ae82d4cefb53b46b48e6ff8626dfa6f43cfa90d5f01020584adcc8c0e01040108001caf2d2803ec0d0c15dfa02da10acf2d1fef9cb1a54f6c2d69eb938bcd26a6dd010206452eed0c8d0e0401000003030b0100"
    - "client store 2"
    - "client cacheAdded 1 4"
    - "client cacheAdded 2 4"
    - "server storeChanged"
    - "server packet 050301000000000000000402000008080c01010102010804"
    - "client store 2"
    - "client storeChange removed 1 4"
    - "client cacheRemoved 1 4 missing"
    - "client cache Seat 1"
    - "client entry 2 4 1 {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"right\"}},{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}}],\"name\":\"Seat\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: An attached type without a line in the block is not shared

The block of `@Account` names no attached type. A message may carry a handle of `@Seat`, but every subscription to the type
is refused with `notShared`, whose store index is `-1`, and sends nothing.

### Case description

```yaml
gesBlock: case
id: attached-not-shared
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Account as { name: :Text max 16, isOpen: :Boolean }\nschema :Personal as { mail: :Text max 16, score: :Number integer between 0 and 99 }\nschema :Seat as { label: :Text max 16, locked: :Boolean }\nprojection :AccountPublic of :Account as { name }\nhandle @Account of :Account with id :Number integer between 0 and 999 versioned by revision\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 99\nhandle @Badge of :Seat keyed by @Account\nwire schema :Note as { personal: @Personal optional, seat: @Seat optional, badge: @Badge optional }\nnetwork :Desk as {\n  party account: @Account\n  server sends :Note reliable\n  server owns @Account {\n    as @Account\n    as :AccountPublic\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Account", "objects": [{"id": 1, "state": ":Record(\"Account\", [name: \"one\", isOpen: true])", "revision": 1}]}}
    - {"storeSubscribe": {"side": "client", "type": "Seat"}}
    - {"storeSubscribe": {"side": "client", "type": "Seat", "root": 1}}
    - {"storeSubscribe": {"side": "client", "type": "Seat", "handle": {"id": 1, "part": 4}}}
    - {"transmit": "client"}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e019b0004a41b408e62019efb6c7cb6901abc8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe false"
    - "client subscriptionRefused -1 store Seat notShared"
    - "client storeSubscribe false"
    - "client subscriptionRefused -1 root Seat 1 notShared"
    - "client storeSubscribe false"
    - "client subscriptionRefused -1 entry Seat 1 4 notShared"
```

---

## Test: The rule of a line decides by the root

The party may change the attached entry of its own account. It neither changes that of account `2` nor creates one of
account `3`, and both answers are alike.

### Case description

```yaml
gesBlock: case
id: attached-rights-root
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Account as { name: :Text max 16, isOpen: :Boolean }\nschema :Personal as { mail: :Text max 16, score: :Number integer between 0 and 99 }\nschema :Seat as { label: :Text max 16, locked: :Boolean }\nprojection :AccountPublic of :Account as { name }\nhandle @Account of :Account with id :Number integer between 0 and 999 versioned by revision\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 99\nhandle @Badge of :Seat keyed by @Account\nwire schema :Note as { personal: @Personal optional, seat: @Seat optional, badge: @Badge optional }\nnetwork :Desk as {\n  party account: @Account\n  server sends :Note reliable\n  server owns @Account {\n    as @Account visible where self = party.account\n    as :AccountPublic\n    attached @Personal accepting changes from client where self.@root = party.account visible where self.@root = party.account\n    attached @Seat accepting changes from client where self.@root = party.account and not locked\n  }\n  server owns @Badge\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Personal", "objects": [{"id": 1, "state": ":Record(\"Personal\", [mail: \"a\", score: 1])", "revision": 1}, {"id": 2, "state": ":Record(\"Personal\", [mail: \"b\", score: 1])", "revision": 1}], "party": 2, "decide": "host"}}
    - {"setParty": {"side": "server", "values": "account: @Account:1"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Personal", "entry": {"type": "Personal", "id": 1}, "field": "mail", "operand": "\"x\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Personal", "entry": {"type": "Personal", "id": 2}, "field": "mail", "operand": "\"x\""}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Personal", "entry": {"type": "Personal", "id": 3}, "operand": ":Record(\"Personal\", [mail: \"x\", score: 1])"}]}}
    - {"advance": 9000}
    - {"advance": 10000}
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
    - "server setParty"
    - "client change sent"
    - "server changeRequested 3 2 1 1"
    - "server operation set Personal 1 mail 0 {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"mail\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":\"score\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"name\":\"Personal\",\"type\":\"Record\"},\"version\":1} mail"
    - "client changeAnswered 3 1 applied -"
    - "client change sent"
    - "client changeAnswered 3 2 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 3 3 noRight - issues 0:noRight"
```

---

## Test: A line grants whole entries of its root

The full state of an attached entry is what its line shows, so the party creates and removes seats of its own account. The
rule must hold before and after a change: the party neither creates a seat of account `2`, nor one its rule
forbids, nor removes a locked seat.

### Case description

```yaml
gesBlock: case
id: attached-rights-whole
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Account as { name: :Text max 16, isOpen: :Boolean }\nschema :Personal as { mail: :Text max 16, score: :Number integer between 0 and 99 }\nschema :Seat as { label: :Text max 16, locked: :Boolean }\nprojection :AccountPublic of :Account as { name }\nhandle @Account of :Account with id :Number integer between 0 and 999 versioned by revision\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 99\nhandle @Badge of :Seat keyed by @Account\nwire schema :Note as { personal: @Personal optional, seat: @Seat optional, badge: @Badge optional }\nnetwork :Desk as {\n  party account: @Account\n  server sends :Note reliable\n  server owns @Account {\n    as @Account visible where self = party.account\n    as :AccountPublic\n    attached @Personal accepting changes from client where self.@root = party.account visible where self.@root = party.account\n    attached @Seat accepting changes from client where self.@root = party.account and not locked\n  }\n  server owns @Badge\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Seat", "objects": [{"id": 1, "part": 0, "state": ":Record(\"Seat\", [label: \"left\", locked: false])", "revision": 1}, {"id": 1, "part": 1, "state": ":Record(\"Seat\", [label: \"locked\", locked: true])", "revision": 1}, {"id": 2, "part": 0, "state": ":Record(\"Seat\", [label: \"right\", locked: false])", "revision": 1}], "party": 2, "decide": "host"}}
    - {"setParty": {"side": "server", "values": "account: @Account:1"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Seat", "entry": {"type": "Seat", "id": 1, "part": 5}, "operand": ":Record(\"Seat\", [label: \"new\", locked: false])"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "remove", "type": "Seat", "entry": {"type": "Seat", "id": 1, "part": 0}}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Seat", "entry": {"type": "Seat", "id": 2, "part": 5}, "operand": ":Record(\"Seat\", [label: \"new\", locked: false])"}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Seat", "entry": {"type": "Seat", "id": 1, "part": 5}, "operand": ":Record(\"Seat\", [label: \"locked\", locked: true])"}]}}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"advance": 16000}
    - {"change": {"side": "client", "transaction": 5, "operations": [{"verb": "remove", "type": "Seat", "entry": {"type": "Seat", "id": 1, "part": 1}}]}}
    - {"advance": 17000}
    - {"advance": 18000}
    - {"advance": 19000}
    - {"advance": 20000}
    - {"change": {"side": "client", "transaction": 6, "operations": [{"verb": "remove", "type": "Seat", "entry": {"type": "Seat", "id": 2, "part": 0}}]}}
    - {"advance": 21000}
    - {"advance": 22000}
    - {"advance": 23000}
    - {"advance": 24000}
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
    - "client change sent"
    - "server changeRequested 4 2 1 1"
    - "server operation set Seat 1 5 - 0 {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"new\"}},{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}}],\"name\":\"Seat\",\"type\":\"Record\"},\"version\":1}"
    - "server proposal 1 5 {\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"new\"}},{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}}],\"name\":\"Seat\",\"type\":\"Record\"},\"version\":1} -"
    - "client changeAnswered 4 1 applied -"
    - "client change sent"
    - "server changeRequested 4 2 2 1"
    - "server operation remove Seat 1 0 - 0 {\"value\":{\"type\":\"Nothing\"},\"version\":1}"
    - "server proposal 1 0 {\"value\":{\"type\":\"Nothing\"},\"version\":1} -"
    - "client changeAnswered 4 2 applied -"
    - "client change sent"
    - "client changeAnswered 4 3 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 4 4 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 4 5 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 4 6 noRight - issues 0:noRight"
```

---

## Test: Removing every entry of a root needs the right to each

The party removes the seats of its own account, but neither those of account `2` nor all seats of the store. Once the owner
locks one seat of account `1`, removing its seats is refused as well.

### Case description

```yaml
gesBlock: case
id: attached-rights-remove-all
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Account as { name: :Text max 16, isOpen: :Boolean }\nschema :Personal as { mail: :Text max 16, score: :Number integer between 0 and 99 }\nschema :Seat as { label: :Text max 16, locked: :Boolean }\nprojection :AccountPublic of :Account as { name }\nhandle @Account of :Account with id :Number integer between 0 and 999 versioned by revision\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 99\nhandle @Badge of :Seat keyed by @Account\nwire schema :Note as { personal: @Personal optional, seat: @Seat optional, badge: @Badge optional }\nnetwork :Desk as {\n  party account: @Account\n  server sends :Note reliable\n  server owns @Account {\n    as @Account visible where self = party.account\n    as :AccountPublic\n    attached @Personal accepting changes from client where self.@root = party.account visible where self.@root = party.account\n    attached @Seat accepting changes from client where self.@root = party.account and not locked\n  }\n  server owns @Badge\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Seat", "objects": [{"id": 1, "part": 0, "state": ":Record(\"Seat\", [label: \"left\", locked: false])", "revision": 1}, {"id": 1, "part": 1, "state": ":Record(\"Seat\", [label: \"front\", locked: false])", "revision": 1}, {"id": 2, "part": 0, "state": ":Record(\"Seat\", [label: \"right\", locked: false])", "revision": 1}], "party": 2, "decide": "host"}}
    - {"setParty": {"side": "server", "values": "account: @Account:1"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "removeAll", "type": "Seat", "entry": {"type": "Account", "id": 1}}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "removeAll", "type": "Seat", "entry": {"type": "Account", "id": 2}}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "removeAll", "type": "Seat"}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"storeChanged": {"side": "server", "type": "Seat", "set": [{"id": 1, "part": 1, "state": ":Record(\"Seat\", [label: \"locked\", locked: true])", "revision": 1}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "removeAll", "type": "Seat", "entry": {"type": "Account", "id": 1}}]}}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"advance": 16000}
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
    - "client change sent"
    - "server changeRequested 4 2 1 1"
    - "server operation removeAll Seat 1 - 0 {\"value\":{\"type\":\"Nothing\"},\"version\":1}"
    - "server proposal 1 0 {\"value\":{\"type\":\"Nothing\"},\"version\":1} -"
    - "server proposal 1 1 {\"value\":{\"type\":\"Nothing\"},\"version\":1} -"
    - "client changeAnswered 4 1 applied -"
    - "client change sent"
    - "client changeAnswered 4 2 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 4 3 noRight - issues 0:noRight"
    - "server storeChanged"
    - "client change sent"
    - "client changeAnswered 4 4 noRight - issues 0:noRight"
```
