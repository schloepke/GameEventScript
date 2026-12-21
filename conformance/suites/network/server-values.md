---
formatVersion: 1
suiteId: network.server-values
title: GES network decoded messages
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network decoded messages

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the poll of an untyped server end that decodes its messages
([GES network](../../../specs/Network.md#decoded-messages)). Both connections belong to ends, as in the
[resume suite](resume.md); the `values: true` of `serverEnd` polls the server end with that poll, and the trace line of a
message holds its value as canonical [product JSON](../../../specs/MessageFormat.md) in place of its bytes. Every other
event keeps its line and its place.

---

## Test: A server end decodes a message, a set with parameters and a schema

The messages of `Commands` arrive as Messages, with an absent optional argument and an absent optional field as Nothing; the
message of the set with parameters `Squads` is its envelope with the nested message; a `:World` is a Record. The
messages of a tick come before its `tick` event and a bulk transfer is one message after its progress, as with bytes.

```yaml
gesBlock: case
id: decoded-messages
requires:
  optional: [network-server-end]
networkApi:
  sources: ["schema :Part as { v: :Number integer between 0 and 15, note: :Text max 8 optional }\nwire schema :World as { tick: :Number integer between 0 and 255 }\nwire schema :Level as { data: :Bytes max 4 }\nmessage Move(x: :Number integer between 0 and 15, part: :Part optional)\nmessage Stop()\nwire messages Commands as (Move, Stop)\nwire messages Squads(squad: :Number integer between 0 and 9, call: :Text max 8 optional) as (Move, Stop)\n\nnetwork :Game as {\n  client sends Commands reliable\n  client sends Squads reliable\n  client sends :World reliable\n  client publishes :World latest\n  client sends :Level bulk\n}\n"]
  network: "Game"
  serverEnd: {"subscribeAll": true, "values": true}
  clientEnd: {}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"send": {"side": "client", "route": 0, "payload": "6a02"}}
    - {"send": {"side": "client", "route": 0, "payload": "06"}}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"send": {"side": "client", "route": 1, "payload": "27"}}
    - {"send": {"side": "client", "route": 2, "payload": "2a"}}
    - {"beginTick": "client"}
    - {"publish": {"side": "client", "route": 3, "payload": "07"}}
    - {"send": {"side": "client", "route": 0, "payload": "08"}}
    - {"endTick": "client"}
    - {"send": {"side": "client", "route": 4, "payload": "52dd05"}}
    - {"advance": 2000}
    - {"advance": 3000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "client publish queued"
    - "client send queued"
    - "client endTick queued"
    - "client send queued"
    - "server message 0 {\"value\":{\"type\":\"Message\",\"value\":{\"args\":[{\"name\":\"x\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"name\":\"part\",\"value\":{\"entries\":[{\"key\":\"note\",\"value\":{\"type\":\"Nothing\"}},{\"key\":\"v\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"9\"}}],\"name\":\"Part\",\"type\":\"Record\"}}],\"name\":\"Move\",\"tags\":[]}},\"version\":1}"
    - "server message 0 {\"value\":{\"type\":\"Message\",\"value\":{\"args\":[{\"name\":\"x\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"3\"}},{\"name\":\"part\",\"value\":{\"type\":\"Nothing\"}}],\"name\":\"Move\",\"tags\":[]}},\"version\":1}"
    - "server message 0 {\"value\":{\"type\":\"Message\",\"value\":{\"args\":[],\"name\":\"Stop\",\"tags\":[]}},\"version\":1}"
    - "server message 1 {\"value\":{\"type\":\"Message\",\"value\":{\"args\":[{\"name\":\"squad\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}},{\"name\":\"call\",\"value\":{\"type\":\"Nothing\"}},{\"name\":\"message\",\"value\":{\"type\":\"Message\",\"value\":{\"args\":[],\"name\":\"Stop\",\"tags\":[]}}}],\"name\":\"Squads\",\"tags\":[]}},\"version\":1}"
    - "server message 2 {\"value\":{\"entries\":[{\"key\":\"tick\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"42\"}}],\"name\":\"World\",\"type\":\"Record\"},\"version\":1}"
    - "server message 0 {\"value\":{\"type\":\"Message\",\"value\":{\"args\":[{\"name\":\"x\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"4\"}},{\"name\":\"part\",\"value\":{\"type\":\"Nothing\"}}],\"name\":\"Move\",\"tags\":[]}},\"version\":1}"
    - "server message 3 {\"value\":{\"entries\":[{\"key\":\"tick\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"World\",\"type\":\"Record\"},\"version\":1}"
    - "server tick 0"
    - "server progress 4 0 37/37"
    - "server message 4 {\"value\":{\"entries\":[{\"key\":\"data\",\"value\":{\"base64\":\"qrs=\",\"type\":\"Bytes\"}}],\"name\":\"Level\",\"type\":\"Record\"},\"version\":1}"
  server: {"state": "connected"}
```

---

## Test: An undecodable message closes the client

`ff` names no valid envelope of `Squads`, whose squad ends at 9. The session ends with the set's name, the message reaches
no handler, and neither does the one after it.

```yaml
gesBlock: case
id: undecodable-message
requires:
  optional: [network-server-end]
networkApi:
  sources: ["schema :Part as { v: :Number integer between 0 and 15, note: :Text max 8 optional }\nwire schema :World as { tick: :Number integer between 0 and 255 }\nwire schema :Level as { data: :Bytes max 4 }\nmessage Move(x: :Number integer between 0 and 15, part: :Part optional)\nmessage Stop()\nwire messages Commands as (Move, Stop)\nwire messages Squads(squad: :Number integer between 0 and 9, call: :Text max 8 optional) as (Move, Stop)\n\nnetwork :Game as {\n  client sends Commands reliable\n  client sends Squads reliable\n  client sends :World reliable\n  client publishes :World latest\n  client sends :Level bulk\n}\n"]
  network: "Game"
  serverEnd: {"subscribeAll": true, "values": true}
  clientEnd: {}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"send": {"side": "client", "route": 1, "payload": "ff"}}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"advance": 2000}
    - {"advance": 3000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "server message 0 {\"value\":{\"type\":\"Message\",\"value\":{\"args\":[],\"name\":\"Stop\",\"tags\":[]}},\"version\":1}"
    - "server closed network.closed local \"undecodable Squads\""
    - "client closed network.closed peer \"undecodable Squads\""
  server: {"state": "closed"}
```

---

## Test: An undecodable record closes the client with the name of its schema

The payload of a `:Level` announces two bytes and ends before them. Its transfer itself is
complete, so its progress arrives.

```yaml
gesBlock: case
id: undecodable-schema
requires:
  optional: [network-server-end]
networkApi:
  sources: ["schema :Part as { v: :Number integer between 0 and 15, note: :Text max 8 optional }\nwire schema :World as { tick: :Number integer between 0 and 255 }\nwire schema :Level as { data: :Bytes max 4 }\nmessage Move(x: :Number integer between 0 and 15, part: :Part optional)\nmessage Stop()\nwire messages Commands as (Move, Stop)\nwire messages Squads(squad: :Number integer between 0 and 9, call: :Text max 8 optional) as (Move, Stop)\n\nnetwork :Game as {\n  client sends Commands reliable\n  client sends Squads reliable\n  client sends :World reliable\n  client publishes :World latest\n  client sends :Level bulk\n}\n"]
  network: "Game"
  serverEnd: {"subscribeAll": true, "values": true}
  clientEnd: {}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"send": {"side": "client", "route": 4, "payload": "02aa"}}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"advance": 2000}
    - {"advance": 3000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client send queued"
    - "client send queued"
    - "server message 0 {\"value\":{\"type\":\"Message\",\"value\":{\"args\":[],\"name\":\"Stop\",\"tags\":[]}},\"version\":1}"
    - "server progress 4 0 36/36"
    - "server closed network.closed local \"undecodable :Level\""
    - "client closed network.closed peer \"undecodable :Level\""
  server: {"state": "closed"}
```
