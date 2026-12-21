---
formatVersion: 1
suiteId: network.views
title: GES network stores of several views
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network stores of several views

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies handle types that a network owns through [several views](../../../specs/Network.md#owns-blocks), each a
store of its own over the [store frames](../../../specs/Network.md#store-frames). Traces follow the
[subscription suite](subscriptions.md). A step names its view with `projection`, and a trace line shows a named view behind
the type as `<type>(:<view>)`. The frame numbers of stores follow the views: the full state first, then the projections by
name.

---

## Test: A filtered view keeps its selection out of 500 entries

The client subscribes to `:Archived`, which 10 of 500 entries pass, and receives exactly those 10. A commit of an entry
outside the selection sends nothing, neither does one of a field the view does not show.

### Case description

```yaml
gesBlock: case
id: views-selection
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :Archived\n    as :Shared\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 0, "count": 10, "state": ":Record(\"Flow\", [title: \"old\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 1}, {"id": 10, "count": 490, "state": ":Record(\"Flow\", [title: \"open\", secret: \"classified\", owner: 1, archived: false, shared: false])", "revision": 1}]}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 100, "state": ":Record(\"Flow\", [title: \"renamed\", secret: \"classified\", owner: 1, archived: false, shared: false])", "revision": 2}]}}
    - {"transmit": "server"}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 3, "state": ":Record(\"Flow\", [title: \"old\", secret: \"changed\", owner: 1, archived: true, shared: false])", "revision": 2}]}}
    - {"transmit": "server"}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01f98d4dfe637d09d8011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client packet 05020000030000000303090100"
    - "server packet 0503000000000000000003000000b003b003030a01000200930398fc9a4a65a733e1326b632755d12eebb5daad0404878aca2fbb18a2eaf00005e38d8d2c0001020200930398fc9a4a65a733e1326b632755d12eebb5daad0404878aca2fbb18a2eaf00005e38d8d2c0001040200930398fc9a4a65a733e1326b632755d12eebb5daad0404878aca2fbb18a2eaf00005e38d8d2c0001060200930398fc9a4a65a733e1326b632755d12eebb5daad0404878aca2fbb18a2eaf00005e38d8d2c0001080200930398fc9a4a65a733e1326b632755d12eebb5daad0404878aca2fbb18a2eaf00005e38d8d2c00010a0200930398fc9a4a65a733e1326b632755d12eebb5daad0404878aca2fbb18a2eaf00005e38d8d2c00010c0200930398fc9a4a65a733e1326b632755d12eebb5daad0404878aca2fbb18a2eaf00005e38d8d2c00010e0200930398fc9a4a65a733e1326b632755d12eebb5daad0404878aca2fbb18a2eaf00005e38d8d2c0001100200930398fc9a4a65a733e1326b632755d12eebb5daad0404878aca2fbb18a2eaf00005e38d8d2c0001120200930398fc9a4a65a733e1326b632755d12eebb5daad0404878aca2fbb18a2eaf00005e38d8d2c000301000003030b0100"
    - "client store 1"
    - "client cacheAdded 0"
    - "client cacheAdded 1"
    - "client cacheAdded 2"
    - "client cacheAdded 3"
    - "client cacheAdded 4"
    - "client cacheAdded 5"
    - "client cacheAdded 6"
    - "client cacheAdded 7"
    - "client cacheAdded 8"
    - "client cacheAdded 9"
    - "server storeChanged"
    - "server storeChanged"
    - "client cache Flow(:Archived) 10"
    - "client entry 0 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"old\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"old\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"old\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 3 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"old\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 4 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"old\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 5 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"old\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 6 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"old\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 7 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"old\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 8 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"old\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 9 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"old\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: An entry enters a filtered view in full, changes as a delta and leaves it

The client subscribes to `:Archived`, which shows no entry yet. Archiving the entry sends it in full, a new title as a
delta with the changed field, and taking it out of the archive removes it with the reason `notVisible`. Removing it
afterwards sends nothing, because the client no longer holds it.

### Case description

```yaml
gesBlock: case
id: views-enter-change-leave
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :Archived\n    as :Shared\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: false, shared: false])", "revision": 1}]}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 2}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"uno\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 3}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"uno\", secret: \"classified\", owner: 1, archived: false, shared: false])", "revision": 4}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"storeChanged": {"side": "server", "type": "Flow", "remove": [{"id": 1}]}}
    - {"transmit": "server"}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01f98d4dfe637d09d8011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client packet 05020000030000000303090100"
    - "server packet 050300000000000000000300000003030b0100"
    - "server storeChanged"
    - "server packet 05030100000000000000030100002e2e0c010101020200ac25150320f0910009213b96632f036dbb43aa8ac951322e7b6669c214b4f0190005e3cdad2c00"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "server storeChanged"
    - "server packet 05030200000000000000030200002d2d0c010101020201c9afc5af39b44f9d53d768c269f1e9ca58f2f7ea650dd0d786da7657de8fea5600048d3ab737"
    - "client store 1"
    - "client storeChange changed 1"
    - "client cacheChanged 1"
    - "client cache Flow(:Archived) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"uno\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "server storeChanged"
    - "server packet 050303000000000000000303000007070c010101020205"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 notVisible"
    - "client cache Flow(:Archived) 0"
    - "server storeChanged"
```

---

## Test: Two selections and the full state of one entry live side by side

The client subscribes to `:Archived`, to `:Shared` and to the full state of entry `1`. One commit archives and shares
the entry: the resolver is asked once, for the full state and without a held version, and one frame per view arrives in view
order. After the end of the subscription to `:Shared` the next commit reaches only the other two views, while the cache of
`:Shared` keeps what it holds.

### Case description

```yaml
gesBlock: case
id: views-several
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :Archived\n    as :Shared\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: false, shared: false])", "revision": 1}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", owner: 1, archived: false, shared: true])", "revision": 1}], "traceResolve": true}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Shared"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "handle": {"id": 1}}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: true, shared: true])", "revision": 2}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeUnsubscribe": {"side": "client", "type": "Flow", "projection": "Shared"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"uno\", secret: \"classified\", owner: 1, archived: true, shared: true])", "revision": 3}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Shared"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01f98d4dfe637d09d8011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client packet 05020000030000000303090100040100000303090200020200000606090302010202"
    - "server resolves 1 full"
    - "server resolves 2 full"
    - "server resolves 1 full"
    - "server resolves 2 full"
    - "server resolves 1 full"
    - "server packet 050300000000000000000300000003030b0100040100002c2c030101040200f0f02a1459e8f5f586062b3704a3397d3ca733ea4dfc4180e00fd28c18943b83000483eeee0d0402000003030b020002030000393903010102020028aea36459a3180c81116d60b5c8cc29a0cfe8c96b3a5cd709dd3e35538c58ee010210e3cdad4c8db185cdcda599a5959105000204000003030b0300"
    - "client store 2"
    - "client cacheAdded 2"
    - "client store 0"
    - "client cacheAdded 1"
    - "server storeChanged"
    - "server resolves 1 full"
    - "server packet 05030100000000000000020500002b2b0c010101020201e2fe32d0280ee3a1baf8c3a44a78ba439e3577d8801e36fca002d4003429e56001040118030600002e2e0c010101020200ac25150320f0910009213b96632f036dbb43aa8ac951322e7b6669c214b4f0190005e3cdad2c00040700002d2d0c01010102020075ed444d34e4976c50e436e64c0d6492bf1ef2bb4eda8cb5f704611fbddce7750004e3cdad0c"
    - "client store 0"
    - "client storeChange changed 1"
    - "client cacheChanged 1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client storeUnsubscribe"
    - "client packet 050301000100010000000403000002020a02"
    - "server storeChanged"
    - "server resolves 1 full"
    - "server packet 05030200010001000000020800002f2f0c01010102020109b0974c074fb2199f5dd7bc986db2eabe4e82f90005684d2e0f2e732c8a5f0c01060561d4b9bd01030900002d2d0c010101020201c9afc5af39b44f9d53d768c269f1e9ca58f2f7ea650dd0d786da7657de8fea5600048d3ab737"
    - "client store 0"
    - "client storeChange changed 1"
    - "client cacheChanged 1"
    - "client store 1"
    - "client storeChange changed 1"
    - "client cacheChanged 1"
    - "client cache Flow 1"
    - "client entry 1 3 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"uno\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:Archived) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"uno\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:Shared) 2"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Shared\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"two\"}}],\"name\":\"Shared\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A commit that moves an entry between two views sends one frame per view

The entry leaves `:Shared` and enters `:Archived` in one commit. The client receives the frame of `:Archived` and then
that of `:Shared`, in the order of the views, so for a moment it holds the entry in both.

### Case description

```yaml
gesBlock: case
id: views-moving-entry
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :Archived\n    as :Shared\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: false, shared: true])", "revision": 1}]}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Shared"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 2}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Shared"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01f98d4dfe637d09d8011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client packet 05020000030000000303090100040100000303090200"
    - "server packet 050300000000000000000300000003030b0100040100002c2c03010102020075ed444d34e4976c50e436e64c0d6492bf1ef2bb4eda8cb5f704611fbddce7750004e3cdad0c0402000003030b0200"
    - "client store 2"
    - "client cacheAdded 1"
    - "server storeChanged"
    - "server packet 05030100000000000000030300002e2e0c010101020200ac25150320f0910009213b96632f036dbb43aa8ac951322e7b6669c214b4f0190005e3cdad2c000404000007070c010101020205"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client store 2"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 notVisible"
    - "client cache Flow(:Archived) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:Shared) 0"
```

---

## Test: An entry that passes the selection but not the rule stays hidden until it does

`:Archived` is `visible where owner = party.user`. An archived entry of user 2 passes the selection but not the rule for
user 1, so the subscription sends nothing. A commit that hands it to user 1 sends it in full, and one that hands it back
removes it with `notVisible`.

### Case description

```yaml
gesBlock: case
id: views-rule-after-selection
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow visible where owner = party.user\n    as :Archived visible where owner = party.user\n    as :FlowPublic visible where party.isPartner\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 2, archived: true, shared: false])", "revision": 1}]}}
    - {"setParty": {"side": "server", "values": "user: 1"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 2}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 2, archived: true, shared: false])", "revision": 3}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01c26c4bebb7f7540d011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server setParty"
    - "client storeSubscribe true"
    - "client packet 05020000030000000303090100"
    - "server packet 050300000000000000000300000003030b0100"
    - "server storeChanged"
    - "server packet 05030100000000000000030100002e2e0c010101020200ac25150320f0910009213b96632f036dbb43aa8ac951322e7b6669c214b4f0190005e3cdad2c00"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "server storeChanged"
    - "server packet 050302000000000000000302000007070c010101020205"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 notVisible"
    - "client cache Flow(:Archived) 0"
```

---

## Test: A party value change re-tests every view with one resolve per entry

The client subscribes to the full state, to `:Archived` and to `:FlowPublic` without any party values and sees nothing.
Values for user 1 show its entries in the full state and the archived one in `:Archived`; a partner of user 3 instead loses
those and gains the public view of all. Each `setParty` asks the resolver once per entry for all three views.

### Case description

```yaml
gesBlock: case
id: views-party-change
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow visible where owner = party.user\n    as :Archived visible where owner = party.user\n    as :FlowPublic visible where party.isPartner\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 1}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", owner: 2, archived: false, shared: false])", "revision": 1}], "traceResolve": true}}
    - {"storeSubscribe": {"side": "client", "type": "Flow"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"setParty": {"side": "server", "values": "user: 1"}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
    - {"setParty": {"side": "server", "values": "user: 3\nisPartner: true"}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01c26c4bebb7f7540d011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client packet 05020000020000000303090100030100000303090200040200000303090300"
    - "server resolves 1 full"
    - "server resolves 2 full"
    - "server resolves 1 full"
    - "server resolves 2 full"
    - "server resolves 1 full"
    - "server resolves 2 full"
    - "server packet 050300000000000000000200000003030b01000301000003030b02000402000003030b0300"
    - "server setParty"
    - "server resolves 1 full"
    - "server resolves 2 full"
    - "server packet 05030100000000000000020300003a3a0c01010102020019d6ba34b451a76251287ce1105b5b77e87f391a9da42c0f547628ccee5b1c15010210e3cdad4c8db185cdcda599a595910502030400002e2e0c010101020200ac25150320f0910009213b96632f036dbb43aa8ac951322e7b6669c214b4f0190005e3cdad2c00"
    - "client store 0"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client cache Flow 1"
    - "client entry 1 1 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:Archived) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:FlowPublic) 0"
    - "server setParty"
    - "server resolves 1 full"
    - "server resolves 2 full"
    - "server packet 050302000000000000000205000007070c0101010202050306000007070c0101010202050407000057570c01020102020075ed444d34e4976c50e436e64c0d6492bf1ef2bb4eda8cb5f704611fbddce7750004e3cdad0c01040200f0f02a1459e8f5f586062b3704a3397d3ca733ea4dfc4180e00fd28c18943b83000483eeee0d"
    - "client store 0"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 notVisible"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 notVisible"
    - "client store 2"
    - "client storeChange created 1"
    - "client storeChange created 2"
    - "client cacheAdded 1"
    - "client cacheAdded 2"
    - "client cache Flow 0"
    - "client cache Flow(:Archived) 0"
    - "client cache Flow(:FlowPublic) 2"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"two\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A partner reads the public view and an unlisted view is refused locally

A partner subscribes to `:FlowPublic` and receives the title alone; `secret` and every other field outside the view are
not in the packet. The network does not list `:Shared`: the client's own connection refuses that subscription with
`notShared`, whose store index is `-1`, and sends nothing.

### Case description

```yaml
gesBlock: case
id: views-public-only
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow visible where owner = party.user\n    as :Archived visible where owner = party.user\n    as :FlowPublic visible where party.isPartner\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: false, shared: false])", "revision": 1}]}}
    - {"setParty": {"side": "server", "values": "isPartner: true"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Shared"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Shared", "handle": {"id": 1}}}
    - {"transmit": "client"}
    - {"read": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01c26c4bebb7f7540d011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server setParty"
    - "client storeSubscribe true"
    - "client storeSubscribe false"
    - "client subscriptionRefused -1 store Flow(:Shared) notShared"
    - "client packet 05020000040000000303090100"
    - "server packet 05030000000000000000040000002c2c03010102020075ed444d34e4976c50e436e64c0d6492bf1ef2bb4eda8cb5f704611fbddce7750004e3cdad0c0401000003030b0100"
    - "client store 2"
    - "client cacheAdded 1"
    - "client storeSubscribe false"
    - "client subscriptionRefused -1 entry Flow(:Shared) 1 notShared"
    - "client cache Flow(:FlowPublic) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A block without the full state needs the name of the view

The network lists only `:Archived` and `:FlowPublic`. A subscription that names no view is refused with `notShared`, as
is one to the full state by its name. One `own` serves both views: the static subscription to `:Archived` at once, and a
fetch and a resolve of `:FlowPublic` later.

### Case description

```yaml
gesBlock: case
id: views-without-full-state
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as :Archived\n    as :FlowPublic\n  }\n  client subscribes @Flow(:Archived)\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 1}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", owner: 1, archived: false, shared: false])", "revision": 1}]}}
    - {"storeSubscribe": {"side": "client", "type": "Flow"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Flow"}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"fetch": {"side": "client", "type": "Flow", "projection": "FlowPublic", "module": ""}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 1}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Flow", "id": 3}], "projection": "FlowPublic"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01d35536c24c29d76c011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe false"
    - "client subscriptionRefused -1 store Flow notShared"
    - "client storeSubscribe false"
    - "client subscriptionRefused -1 store Flow(:Flow) notShared"
    - "server packet 05020000020000002d2d030101020200ac25150320f0910009213b96632f036dbb43aa8ac951322e7b6669c214b4f0190005e3cdad2c000201000003030b0000"
    - "client store 0"
    - "client cacheAdded 1"
    - "client fetch queued"
    - "client packet 050300000000000000000300000002020000"
    - "server packet 05030100000000000000030200004a4a0100010201020275ed444d34e4976c50e436e64c0d6492bf1ef2bb4eda8cb5f704611fbddce775010402f0f02a1459e8f5f586062b3704a3397d3ca733ea4dfc4180e00fd28c18943b83"
    - "client packet 050301000100010000000301000008080202010202010402"
    - "server packet 0503020001000100000003030000565603020102020075ed444d34e4976c50e436e64c0d6492bf1ef2bb4eda8cb5f704611fbddce7750004e3cdad0c01040200f0f02a1459e8f5f586062b3704a3397d3ca733ea4dfc4180e00fd28c18943b83000483eeee0d"
    - "client store 1"
    - "client cacheAdded 1"
    - "client cacheAdded 2"
    - "client cache Flow(:Archived) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:FlowPublic) 2"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"two\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
    - "server storeChanged"
    - "server packet 050303000100010000000204000030300c0101010602002528ca0ef9b7229c8dee33999a8211ed5cf7799f32c4f29f08839a21c1ccd2ed0007850e4daeac2c00"
    - "client store 0"
    - "client storeChange created 3"
    - "client cacheAdded 3"
    - "client resolve queued"
    - "client packet 050302000300070000000302000005050201010602"
    - "server packet 05030400020003000000030500002e2e030101060200aa180818e3f358a95bc5b31d60c41d3f5ba5a2df88ab59cb7332afe1e7c1a6da0006850e4daeac0c"
    - "client store 1"
    - "client cacheAdded 3"
    - "client cache Flow(:FlowPublic) 3"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"two\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 3 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"three\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A projected view of a revision type carries no version

The client holds the entry in full and in `:Archived`. The full state carries revision 7; the entry of `:Archived` writes no
version and reads without one. A commit that changes only `secret` sends the new revision with the full state and nothing to
`:Archived`.

### Case description

```yaml
gesBlock: case
id: views-hidden-revision
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :Archived\n    as :Shared\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 7}]}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "handle": {"id": 1}}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Archived", "handle": {"id": 1}}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"new\", owner: 1, archived: true, shared: false])", "revision": 9}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01f98d4dfe637d09d8011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client packet 05020000020000000606090102010202030100000606090202010202"
    - "server packet 0503000000000000000002000000393903010102020019d6ba34b451a76251287ce1105b5b77e87f391a9da42c0f547628ccee5b1c15010e10e3cdad4c8db185cdcda599a5959105020201000003030b0100030200002d2d030101020200ac25150320f0910009213b96632f036dbb43aa8ac951322e7b6669c214b4f0190005e3cdad2c000303000003030b0200"
    - "client store 0"
    - "client cacheAdded 1"
    - "client store 1"
    - "client cacheAdded 1"
    - "client cache Flow 1"
    - "client entry 1 7 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:Archived) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "server storeChanged"
    - "server packet 05030100000000000000020400002f2f0c010101020201fad6ebac6aa2424f28946a8ad5dc712f3cf53f0c97b37cdbefa896e0c29ba4cd01120562b895dd01"
    - "client store 0"
    - "client storeChange changed 1"
    - "client cacheChanged 1"
    - "client cache Flow 1"
    - "client entry 1 9 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"new\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:Archived) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: An entry with a version in a view that hides it is malformed

The server's packet carries the entry of `:Archived` with revision 1, which a conforming owner never writes for that
view. The client closes the connection.

### Case description

```yaml
gesBlock: case
id: views-version-rejected
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :Archived\n    as :Shared\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"transmit": "client"}
    - {"receive": {"side": "client", "bytes": "05030000000000000000030000002e2e030101020200ac25150320f0910009213b96632f036dbb43aa8ac951322e7b6669c214b4f019010205e3cdad2c00"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01f98d4dfe637d09d8011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client packet 05020000030000000303090100"
    - "client closed network.malformed local \"wire.missingVersion at ''\""
```

---

## Test: A projected view of a content hash type keeps its own hash

A `hash(#ges)` covers only the fields of its view, so `:FlowPublic` carries the hash of its own state beside the full
state's.

### Case description

```yaml
gesBlock: case
id: views-hash-version
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by hash(#ges)\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :FlowPublic\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: false, shared: false])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Flow"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"new\", owner: 1, archived: false, shared: false])"}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0130551e9b4f7560f5011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client packet 05020000020000000303090100030100000303090200"
    - "server packet 0503000000000000000002000000595903010102020028aea36459a3180c81116d60b5c8cc29a0cfe8c96b3a5cd709dd3e35538c58ee0220291b4b4cf41b7faa569edbc6e0d19d0a9201e465ba08910a955f54769a8f92a610e3cdad4c8db185cdcda599a5959105000201000003030b0100030200004d4d03010102020075ed444d34e4976c50e436e64c0d6492bf1ef2bb4eda8cb5f704611fbddce7750220aa4083a5b0d40aa7ee66da2970989cc6d4aa4156af9a145bc95bfda6c08ae87104e3cdad0c0303000003030b0200"
    - "client store 0"
    - "client cacheAdded 1"
    - "client store 1"
    - "client cacheAdded 1"
    - "client cache Flow 1"
    - "client entry 1 291b4b4cf41b7faa569edbc6e0d19d0a9201e465ba08910a955f54769a8f92a6 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:FlowPublic) 1"
    - "client entry 1 aa4083a5b0d40aa7ee66da2970989cc6d4aa4156af9a145bc95bfda6c08ae871 {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
    - "server storeChanged"
    - "server packet 05030100000000000000020400004f4f0c0101010202013ab5389d87e022bbfc432d7b8ca7273734caf071f0c5e514f0b0adf4841c7bf70220d89eb87a31b373e45f9a8c6a72ac15482f14b763d19726f5c39c3bc379d4d07b0562b895dd01"
    - "client store 0"
    - "client storeChange changed 1"
    - "client cacheChanged 1"
    - "client cache Flow(:FlowPublic) 1"
    - "client entry 1 aa4083a5b0d40aa7ee66da2970989cc6d4aa4156af9a145bc95bfda6c08ae871 {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: Static subscriptions of several views start with one resolver

The client subscribes statically to the full state and to `:Archived`. `own` is called once, after the handshake, and serves
both subscriptions in view order.

### Case description

```yaml
gesBlock: case
id: views-static-subscriptions
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :Archived\n    as :Shared\n  }\n  client subscribes @Flow\n  client subscribes @Flow(:Archived)\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 1}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", owner: 1, archived: false, shared: false])", "revision": 1}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 2}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01e741e029ccd6b875011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server packet 0502000002000000707003020102020019d6ba34b451a76251287ce1105b5b77e87f391a9da42c0f547628ccee5b1c15010210e3cdad4c8db185cdcda599a59591050201040200168a883d415cff7e416953ce07ceaf8ad56fdb5d24fddd67628edd83cabdf17e01021083eeee4d8db185cdcda599a5959105000201000003030b0000030200002d2d030101020200ac25150320f0910009213b96632f036dbb43aa8ac951322e7b6669c214b4f0190005e3cdad2c000303000003030b0000"
    - "client store 0"
    - "client cacheAdded 1"
    - "client cacheAdded 2"
    - "client store 1"
    - "client cacheAdded 1"
    - "client cache Flow 2"
    - "client entry 1 1 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 1 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"two\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:Archived) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "server storeChanged"
    - "server packet 05020100020400002b2b0c010101040201ed30e228716406219dcd40430f671d506864d07e253c0d1f17c23a23a946430401040108030500002e2e0c010101040200404fda7aa3bd3c9a93db488f6d9837c4421ebd3cec3ef00f4cfb7f0ecccd6eeb000583eeee2d00"
    - "client store 0"
    - "client storeChange changed 2"
    - "client cacheChanged 2"
    - "client store 1"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "client cache Flow(:Archived) 2"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"two\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: Each sent handle carries the state of the view it reads

The message names entry 1 through `:Archived` and entry 2 through `:FlowPublic`. Both lines send state, so each entry
arrives in its own view before the message.

### Case description

```yaml
gesBlock: case
id: views-sending-state
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nwire schema :Look as { old: @Flow(:Archived), open: @Flow(:FlowPublic) }\nnetwork :Desk as {\n  server sends :Look reliable\n  server owns @Flow {\n    as :Archived sending state\n    as :FlowPublic sending state\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 1}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", owner: 1, archived: false, shared: false])", "revision": 1}]}}
    - {"send": {"side": "server", "route": 0, "payload": "010800"}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01f61d8257b11611a60148a4ee8815d5867f8080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server send queued"
    - "server packet 05020000020000002d2d030101020200ac25150320f0910009213b96632f036dbb43aa8ac951322e7b6669c214b4f0190005e3cdad2c00030100002c2c030101040200f0f02a1459e8f5f586062b3704a3397d3ca733ea4dfc4180e00fd28c18943b83000483eeee0d010200000303010800"
    - "client store 0"
    - "client cacheAdded 1"
    - "client store 1"
    - "client cacheAdded 2"
    - "client message 0 010800"
    - "client cache Flow(:Archived) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:FlowPublic) 1"
    - "client entry 2 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"two\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: The subscriptions of all views count against one limit

The owner accepts one subscription per connection. The second one, to another view of the same type, is refused with
`limit`.

### Case description

```yaml
gesBlock: case
id: views-limit
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :Archived\n    as :Shared\n  }\n}\n"]
  network: "Desk"
  options: {"maxSubscriptions": 1}
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: true, shared: true])", "revision": 1}]}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Shared"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Shared"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01f98d4dfe637d09d8011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client packet 05020000030000000303090100040100000303090200"
    - "server packet 05030000000000000000030000002d2d030101020200ac25150320f0910009213b96632f036dbb43aa8ac951322e7b6669c214b4f0190005e3cdad2c000301000003030b01000402000003030b0201"
    - "client store 1"
    - "client cacheAdded 1"
    - "client subscriptionRefused 2 store Flow(:Shared) limit"
    - "client cache Flow(:Archived) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:Shared) 0"
```

---

## Test: A full cache forgets entries of one view without touching the others

The client's cache holds two entries. It reads entry 1 in `:Archived` and in `:Shared` and then entry 2 in `:Shared`, which
evicts the least recently used entry, that of `:Archived`. The forget frame names only that view, so the next commit of entry
1 reaches the cache of `:Shared` as a delta.

### Case description

```yaml
gesBlock: case
id: views-eviction
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 80, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :Archived\n    as :Shared\n  }\n}\n"]
  network: "Desk"
  clientOptions: {"maxStoreBytes": 150}
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\", secret: \"classified\", owner: 1, archived: true, shared: true])", "revision": 1}, {"id": 2, "state": ":Record(\"Flow\", [title: \"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\", secret: \"classified\", owner: 1, archived: false, shared: true])", "revision": 1}]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Flow", "id": 1}], "projection": "Archived"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Shared", "handle": {"id": 1}}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"resolve": {"side": "client", "handles": [{"type": "Flow", "id": 2}], "projection": "Shared"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"uno\", secret: \"classified\", owner: 1, archived: true, shared: true])", "revision": 2}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Shared"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e017e736e3fb8356c4a011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client resolve queued"
    - "client packet 050200000300000005050201010202"
    - "server packet 05030000000000000000030000005c5c0301010202009eb210901ec19a25873896167383a8206b265a6f39bcc1429d94a3ffb77aca9a0034b2b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b000"
    - "client store 1"
    - "client cacheAdded 1"
    - "client storeSubscribe true"
    - "client packet 05030100000000000000040100000606090102010202"
    - "server packet 05030100010001000000040100005b5b0301010202002c4689cea36da1cfaf0cc9437d5879598ca714535db5d02c63f9dbea6e078bfb0033b2b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0300402000003030b0100"
    - "client store 2"
    - "client cacheAdded 1"
    - "client resolve queued"
    - "client packet 050302000100010000000402000005050201010402"
    - "server packet 05030200020003000000040300005b5b0301010402000b1077fbda182a174e2c2e8c7f67d52651bf60d934d05189a4f6ea00cfe5a4470033323131313131313131313131313131313131313131313131313131313131313131313131313131313131313131313131313131"
    - "client store 1"
    - "client cacheEvicted 1"
    - "client store 2"
    - "client cacheAdded 2"
    - "client packet 050303000200030000000303000005050401010202"
    - "server storeChanged"
    - "server packet 05030300030007000000040400002d2d0c010101020200ba9ac3f75a569ad42f85ce946a1a9eb865b1cdcf9259f0893b840f2cd10feabf0004833ab737"
    - "client store 2"
    - "client storeChange changed 1"
    - "client cacheChanged 1"
    - "client cache Flow(:Archived) 0"
    - "client cache Flow(:Shared) 2"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"uno\"}}],\"name\":\"Shared\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 - {\"value\":{\"entries\":[{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\"}}],\"name\":\"Shared\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A new session subscribes to every view again

The client holds the full state and `:Archived` through two subscriptions. A new session after a reconnect empties both
caches with the reason `reset` and sends both subscriptions again, each for its view.

### Case description

```yaml
gesBlock: case
id: views-reconnect
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :Archived\n    as :Shared\n  }\n}\n"]
  network: "Desk"
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  options: {"transport": "message"}
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 1}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", owner: 1, archived: false, shared: false])", "revision": 1}]}}
    - {"storeSubscribe": {"side": "client", "type": "Flow"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"dropTransport": true}
    - {"advance": 3000}
    - {"advance": 3000}
    - {"accept": true}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"uno\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 2}]}}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"read": {"side": "client", "type": "Flow"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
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
    - "client store 0"
    - "client cacheAdded 1"
    - "client cacheAdded 2"
    - "client store 1"
    - "client cacheAdded 1"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
    - "client store 0"
    - "client cacheRemoved 1 reset"
    - "client cacheRemoved 2 reset"
    - "client store 1"
    - "client cacheRemoved 1 reset"
    - "client store 0"
    - "client cacheAdded 1"
    - "client store 1"
    - "client cacheAdded 1"
    - "client cache Flow 1"
    - "client entry 1 2 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"uno\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:Archived) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"uno\"}}],\"name\":\"Archived\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A resumed session keeps what each view holds

The owner commits while its client is suspended: entry 1 leaves `:Archived`. After the resumption the full state arrives
as a delta and `:Archived` loses the entry, without a new subscription.

### Case description

```yaml
gesBlock: case
id: views-resume
requires:
  optional: [network-resume, network-server-end, network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, secret: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title }\nprojection :Archived of :Flow as { title, owner } where archived\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isPartner: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :Archived\n    as :Shared\n  }\n}\n"]
  network: "Desk"
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000}
  token: ""
  steps:
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: true, shared: false])", "revision": 1}]}}
    - {"advance": 1000}
    - {"storeSubscribe": {"side": "client", "type": "Flow"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Archived"}}
    - {"advance": 2000}
    - {"dropTransport": true}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", owner: 1, archived: false, shared: false])", "revision": 2}]}}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"read": {"side": "client", "type": "Flow"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Archived"}}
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
    - "client store 0"
    - "client cacheAdded 1"
    - "client store 1"
    - "client cacheAdded 1"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "server storeChanged"
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "client store 0"
    - "client storeChange changed 1"
    - "client cacheChanged 1"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 notVisible"
    - "server resumed none"
    - "client cache Flow 1"
    - "client entry 1 2 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:Archived) 0"
```

---

## Test: A handle through an unlisted projection reads the nearest wider view

The message names entry 1 through `:Label`, which the network does not list. It selects its fields from `:FlowPublic`
without a filter, so the handle reads that view and carries its state, not the full state's. Subscribing to `:Label` by
name is still refused, because a named view is exact.

### Case description

```yaml
gesBlock: case
id: views-wider-read
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, owner: :Number integer between 0 and 99, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title, owner }\nprojection :Label of :FlowPublic as { title }\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nwire schema :Look as { flow: @Flow(:Label) }\nnetwork :Desk as {\n  server sends :Look reliable\n  server owns @Flow {\n    as @Flow\n    as :FlowPublic sending state\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", owner: 7, shared: false])", "revision": 1}]}}
    - {"send": {"side": "server", "route": 0, "payload": "0100"}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
    - {"read": {"side": "client", "type": "Flow"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Label"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e013dab97a9494da0620157e1f44a80f1a9d08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server send queued"
    - "server packet 05020000030000002d2d0301010202000c2ca701a7052598bdbd1a214266b08c81aaaf1dc3741af7d739eb1e77a2d6f10005e3cdadec000101000002020100"
    - "client store 1"
    - "client cacheAdded 1"
    - "client message 0 0100"
    - "client cache Flow(:FlowPublic) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow 0"
    - "client storeSubscribe false"
    - "client subscriptionRefused -1 store Flow(:Label) notShared"
```

---

## Test: Ending one subscription leaves the other views, and a removed entry leaves them all

The client subscribes to the full state, `:FlowPublic` and `:Shared`, and then ends the subscription of `:FlowPublic`.
The next commit arrives in the two views left. When the owner removes the entry, both lose it with the reason `missing`,
and the cache of `:FlowPublic` keeps what it last held.

### Case description

```yaml
gesBlock: case
id: views-unsubscribe-remove
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16, owner: :Number integer between 0 and 99, shared: :Boolean }\nprojection :FlowPublic of :Flow as { title, owner }\nprojection :Label of :FlowPublic as { title }\nprojection :Shared of :Flow as { title } where shared\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow\n    as :FlowPublic\n    as :Shared\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", owner: 7, shared: true])", "revision": 1}]}}
    - {"storeSubscribe": {"side": "client", "type": "Flow"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Shared"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeUnsubscribe": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"uno\", owner: 7, shared: true])", "revision": 2}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Flow", "remove": [{"id": 1}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Flow"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "FlowPublic"}}
    - {"read": {"side": "client", "type": "Flow", "projection": "Shared"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0106b52d39888d9656011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client packet 05020000020000000303090100030100000303090200040200000303090300"
    - "server packet 05030000000000000000020000002e2e03010102020052b60009057f2ef81bc72566a402cbb93536ba9c868188f078a63b811537403f010205e3cdadec100201000003030b0100030200002d2d0301010202000c2ca701a7052598bdbd1a214266b08c81aaaf1dc3741af7d739eb1e77a2d6f10005e3cdadec000303000003030b0200040400002c2c03010102020075ed444d34e4976c50e436e64c0d6492bf1ef2bb4eda8cb5f704611fbddce7750004e3cdad0c0405000003030b0300"
    - "client store 0"
    - "client cacheAdded 1"
    - "client store 1"
    - "client cacheAdded 1"
    - "client store 2"
    - "client cacheAdded 1"
    - "client storeUnsubscribe"
    - "client packet 050301000000000000000303000002020a02"
    - "server storeChanged"
    - "server packet 05030100010001000000020600002e2e0c0101010202019d76f735f77015852df9ba6b5bf7b24d4187bcf8a2e82f6960c35fe66cddf78801040419756e6f040700002d2d0c01010102020028ca735ae7853bc4d8d5e85a6ca89629d873f514bfd0e0ce7fbfb035c1da3b890004a3ceed0d"
    - "client store 0"
    - "client storeChange changed 1"
    - "client cacheChanged 1"
    - "client store 2"
    - "client storeChange changed 1"
    - "client cacheChanged 1"
    - "server storeChanged"
    - "server packet 050302000100010000000208000007070c0101010202040409000007070c010101020204"
    - "client store 0"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 2"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client cache Flow 0"
    - "client cache Flow(:FlowPublic) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"FlowPublic\",\"type\":\"Record\"},\"version\":1}"
    - "client cache Flow(:Shared) 0"
```

---

## Test: A root target covers the parts its view shows

The client subscribes to the open steps of flow 1. It receives the open one of its two steps and nothing of flow 2. A step
that opens enters, one of flow 2 sends nothing, and the subscription of a single step through the same view, which closed
meanwhile, starts with a `notVisible` removal.

### Case description

```yaml
gesBlock: case
id: views-root-target
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Flow as { title: :Text max 16 }\nschema :Step as { text: :Text max 16, open: :Boolean }\nprojection :OpenStep of :Step as { text } where open\nhandle @Flow of :Flow with id :Number integer between 0 and 99\nhandle @Step of :Step keyed by @Flow with part :Number integer between 0 and 9\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  server sends :Note reliable\n  server owns @Step {\n    as @Step\n    as :OpenStep\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Step", "objects": [{"id": 1, "part": 1, "state": ":Record(\"Step\", [text: \"draft\", open: true])"}, {"id": 1, "part": 2, "state": ":Record(\"Step\", [text: \"check\", open: false])"}, {"id": 2, "part": 1, "state": ":Record(\"Step\", [text: \"other\", open: true])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Step", "projection": "OpenStep", "root": 1}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Step", "set": [{"id": 1, "part": 2, "state": ":Record(\"Step\", [text: \"check\", open: true])"}, {"id": 2, "part": 1, "state": ":Record(\"Step\", [text: \"changed\", open: true])"}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Step", "set": [{"id": 1, "part": 1, "state": ":Record(\"Step\", [text: \"draft\", open: false])"}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeSubscribe": {"side": "client", "type": "Step", "projection": "OpenStep", "handle": {"id": 1, "part": 1}}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"read": {"side": "client", "type": "Step", "projection": "OpenStep"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01e6447db420913845011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client packet 05020000030000000606090101010202"
    - "server packet 05030000000000000000030000002f2f03010102010200ed3cd4ce54551cde5d3dce1b2c4a5616e4129fded8f633f47f62f0804c0674920006854c2ecc8c0e0301000003030b0100"
    - "client store 1"
    - "client cacheAdded 1 1"
    - "server storeChanged"
    - "server packet 050301000000000000000302000030300c010101020104005e7b135a04ea7be03ebfe9ff887c5a740c44297098c746814efefc1e9bdedd5b0006650cad6c6c0d"
    - "client store 1"
    - "client storeChange created 1 2"
    - "client cacheAdded 1 2"
    - "server storeChanged"
    - "server packet 050302000000000000000303000008080c01010102010205"
    - "client store 1"
    - "client storeChange removed 1 1"
    - "client cacheRemoved 1 1 notVisible"
    - "client storeSubscribe true"
    - "client packet 0503010002000300000003010000070709020201020102"
    - "server packet 05030300010001000000030400000707030101020102050305000003030b0200"
    - "client store 1"
    - "client cacheRemoved 1 1 notVisible"
    - "client cache Step(:OpenStep) 1"
    - "client entry 1 2 - {\"value\":{\"entries\":[{\"key\":\"text\",\"value\":{\"type\":\"Text\",\"value\":\"check\"}}],\"name\":\"OpenStep\",\"type\":\"Record\"},\"version\":1}"
```
