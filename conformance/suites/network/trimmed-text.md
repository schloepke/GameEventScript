---
formatVersion: 1
suiteId: network.trimmed-text
title: GES network trimmed Text
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network trimmed Text

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies what the server of a network with the line
[`trim text from client`](../../../specs/Network.md#trimmed-text) receives: messages, topics and transfers without the white space
at both ends of their Texts, and change requests whose operands are trimmed before anything checks them. Traces follow the
[session suite](sessions.md), the [decoded messages](server-values.md) and the [rights suite](change-rights.md). The payloads of
`:Line` start with the byte count of its Text and end with its number `07`. *Since: Unreleased.*

---

## Test: Each Text of a message is trimmed where its type says so

The messages carry Texts with white space at their ends: in a message and a set with parameters, in a nested record, the
alternatives of a union, a List, the values of a Map and a recursive List. An `optional` Text of spaces only stays present and
empty. An `untrimmed` Text, the id of a handle, also as the key of a Map, a Tag and Bytes `2020` arrive as they were sent; so
does the Text inside one ("Iron  Wolf").

### Case description

```yaml
gesBlock: case
id: decoded-texts
requires:
  optional: [network-server-end]
networkApi:
  sources: ["handle @Unit with id :Text max 8\nschema :Card as { name: :Text max 15, raw: :Text max 15 untrimmed, note: :Text max 15 optional }\nschema :Node as { label: :Text max 7, children: :List(:Node) max 3 depth 3 }\nwire schema :Form as {\n  card: :Card\n  unit: @Unit\n  tag: :Tag max 8\n  data: :Bytes max 4\n  choice: :Card | :Text max 7\n  words: :List(:Text max 7) max 3\n  names: :Map(@Unit → :Text max 7) max 3\n  tree: :Node\n  count: :Number integer between 0 and 99\n}\nmessage Say(text: :Text max 15, to: :Text max 15 optional) tags (#loud)\nmessage Rename(_ name: :Text max 15, raw: :Text max 15 untrimmed)\nwire messages Commands as (Say, Rename)\nwire messages Squads(call: :Text max 15, own: :Text max 15 untrimmed) as (Say, Rename)\nnetwork :Game as {\n  trim text from client\n  client sends Commands reliable\n  client sends Squads reliable\n  client sends :Form reliable\n}\n"]
  network: "Game"
  serverEnd: {"subscribeAll": true, "values": true}
  clientEnd: {}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"send": {"side": "client", "route": 0, "payload": "3e01e98d8d0c840ead0c842dcdad0ca4808004"}}
    - {"send": {"side": "client", "route": 0, "payload": "08e98d8d0c"}}
    - {"send": {"side": "client", "route": 0, "payload": "0de4ea8dcd0cc440aeded8cc4000"}}
    - {"send": {"side": "client", "route": 1, "payload": "0522574606522072656420e6ec0d04"}}
    - {"send": {"side": "client", "route": 2, "payload": "0c9224f7e6060272f5c666a65020726177200724016440c24046ae8c4c2020040f44f2402c90308981042401111bc8184841e4dedee82a5b5998190807"}}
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
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "server message 0 {\"value\":{\"type\":\"Message\",\"value\":{\"args\":[{\"name\":\"text\",\"value\":{\"type\":\"Text\",\"value\":\"Hold the line\"}},{\"name\":\"to\",\"value\":{\"type\":\"Text\",\"value\":\"\"}}],\"name\":\"Say\",\"tags\":[\"loud\"]}},\"version\":1}"
    - "server message 0 {\"value\":{\"type\":\"Message\",\"value\":{\"args\":[{\"name\":\"text\",\"value\":{\"type\":\"Text\",\"value\":\"Hold\"}},{\"name\":\"to\",\"value\":{\"type\":\"Nothing\"}}],\"name\":\"Say\",\"tags\":[]}},\"version\":1}"
    - "server message 0 {\"value\":{\"type\":\"Message\",\"value\":{\"args\":[{\"name\":\"_\",\"value\":{\"type\":\"Text\",\"value\":\"Wolf\"}},{\"name\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" Wolf \"}}],\"name\":\"Rename\",\"tags\":[]}},\"version\":1}"
    - "server message 1 {\"value\":{\"type\":\"Message\",\"value\":{\"args\":[{\"name\":\"call\",\"value\":{\"type\":\"Text\",\"value\":\"red\"}},{\"name\":\"own\",\"value\":{\"type\":\"Text\",\"value\":\" red \"}},{\"name\":\"message\",\"value\":{\"type\":\"Message\",\"value\":{\"args\":[{\"name\":\"text\",\"value\":{\"type\":\"Text\",\"value\":\"go\"}},{\"name\":\"to\",\"value\":{\"type\":\"Nothing\"}}],\"name\":\"Say\",\"tags\":[]}}}],\"name\":\"Squads\",\"tags\":[]}},\"version\":1}"
    - "server message 2 {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"Iron  Wolf\"}},{\"key\":\"note\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" raw \"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"choice\",\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":\"note\",\"value\":{\"type\":\"Nothing\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"y \"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"count\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}},{\"key\":\"data\",\"value\":{\"base64\":\"ICA=\",\"type\":\"Bytes\"}},{\"key\":\"names\",\"value\":{\"entries\":[{\"key\":{\"id\":{\"type\":\"Text\",\"value\":\" b\"},\"name\":\"Unit\",\"type\":\"Handle\"},\"value\":{\"type\":\"Text\",\"value\":\"c\"}}],\"type\":\"Map\"}},{\"key\":\"tag\",\"value\":{\"type\":\"Tag\",\"value\":\"red\"}},{\"key\":\"tree\",\"value\":{\"entries\":[{\"key\":\"children\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"children\",\"value\":{\"items\":[],\"type\":\"List\"}},{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"leaf\"}}],\"name\":\"Node\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"root\"}}],\"name\":\"Node\",\"type\":\"Record\"}},{\"key\":\"unit\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\" a \"},\"name\":\"Unit\",\"type\":\"Handle\"}},{\"key\":\"words\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"b\"},{\"type\":\"Text\",\"value\":\"\"}],\"type\":\"List\"}}],\"name\":\"Form\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: The white space that is trimmed

Every scalar of the list of [`TrimText`](../../../specs/Schemas.md#untrimmed-text) goes at the start, at the end and alone; all
of them together leave the letters and what stands between them. U+180E, U+200B, U+200D, U+2060 and U+FEFF are none, and a
scalar whose UTF-8 bytes end like one of them stays.

### Case description

```yaml
gesBlock: case
id: white-space
requires:
  optional: [network-server-end]
networkApi:
  sources: ["wire schema :Words as { words: :List(:Text max 31) max 127 }\nnetwork :Game as {\n  trim text from client\n  client sends :Words reliable\n}\n"]
  network: "Game"
  serverEnd: {"subscribeAll": true, "values": true}
  clientEnd: {}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"send": {"side": "client", "route": 0, "payload": "4b911026c2124282500813610a41412c8489b085b02018c244184360100d6122ac213408903011061240867061d808132e14c2854318346c8409830a615012ae091846c2c2350147b826201107040c2361e28080431c109088030686913071c0c0210e1848c40105c3489838a0e010071424e2808361244c1c707088030e127140c23012260e4838c4010989386061180913072c1ce28085441cd0308c8489031a0e714043220e781846c2c4010f8738e0211107440c2361e28088431c109188032686913071c0c4210e9848c40115c3489838a0e210075424e280a861244c1c10758803a21271c0d43012260e983ac401538938e06b180913077c1de280af443cf0338c8489077e0ef1c04f320e081846c2c60101c7382020"}}
    - {"send": {"side": "client", "route": 0, "payload": "189ea0b0c0d000225c280c1aae09180622260e08280e18280e28280e38b81a1440c2c60101c5401a144e38a8635838a8e311075c0c13075c3ce2808d61e2808d473c10344c3c10f4bceffe86bdeffe96e1d4b0e1d4320c1a360c5a8801c388018f382068983820e819070c0c1b070c4cf09f90ba61f09f90ba05241cd411a48088032e82141071c0469002221e080a5240de777f4108c8702a08011906052120c4802005441c1014a4808c0306821810f84f485d10"}}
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
    - "client send queued"
    - "client send queued"
    - "server message 0 {\"value\":{\"entries\":[{\"key\":\"words\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"\"}],\"type\":\"List\"}}],\"name\":\"Words\",\"type\":\"Record\"},\"version\":1}"
    - "server message 0 {\"value\":{\"entries\":[{\"key\":\"words\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\"a b\"},{\"type\":\"Text\",\"value\":\"a\u3000b\"},{\"type\":\"Text\",\"value\":\"\u180ea\u180e\"},{\"type\":\"Text\",\"value\":\"\u200ba\u200b\"},{\"type\":\"Text\",\"value\":\"\u200da\u200d\"},{\"type\":\"Text\",\"value\":\"\u2060a\u2060\"},{\"type\":\"Text\",\"value\":\"\ufeffa\ufeff\"},{\"type\":\"Text\",\"value\":\"\u00e9a\u00e9\"},{\"type\":\"Text\",\"value\":\"\u00e0a\u00e0\"},{\"type\":\"Text\",\"value\":\"\u0100a\u0100\"},{\"type\":\"Text\",\"value\":\"\u2020a\u2020\"},{\"type\":\"Text\",\"value\":\"\u3001a\u3001\"},{\"type\":\"Text\",\"value\":\"\ud83d\udc3aa\ud83d\udc3a\"},{\"type\":\"Text\",\"value\":\"\u180e\"},{\"type\":\"Text\",\"value\":\"\u200b\"},{\"type\":\"Text\",\"value\":\"\u200d\"},{\"type\":\"Text\",\"value\":\"\u2060\"},{\"type\":\"Text\",\"value\":\"\ufeff\"},{\"type\":\"Text\",\"value\":\"\u00e9\"},{\"type\":\"Text\",\"value\":\"\u00e0\"},{\"type\":\"Text\",\"value\":\"\u0100\"},{\"type\":\"Text\",\"value\":\"\u2020\"},{\"type\":\"Text\",\"value\":\"\u3001\"},{\"type\":\"Text\",\"value\":\"\ud83d\udc3a\"}],\"type\":\"List\"}}],\"name\":\"Words\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: The payload of a message event is the trimmed one

A poll without decoding gives the shorter record: the count of the Text, its bytes and the field after it. Without white space at
an end the payload is the one that was sent, and bytes after the record stay behind it.

### Case description

```yaml
gesBlock: case
id: payload-bytes
networkApi:
  sources: ["wire schema :Line as { text: :Text max 255, count: :Number integer between 0 and 255 }\nnetwork :Game as {\n  trim text from client\n  client sends :Line reliable\n}\n"]
  network: "Game"
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"send": {"side": "client", "route": 0, "payload": "042048690a07"}}
    - {"send": {"side": "client", "route": 0, "payload": "02486907"}}
    - {"send": {"side": "client", "route": 0, "payload": "02202007"}}
    - {"send": {"side": "client", "route": 0, "payload": "0007"}}
    - {"send": {"side": "client", "route": 0, "payload": "032048690720"}}
    - {"send": {"side": "client", "route": 0, "payload": "07c2a0c3a9e2808307"}}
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
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "server message 0 02486907"
    - "server message 0 02486907"
    - "server message 0 0007"
    - "server message 0 0007"
    - "server message 0 0248690720"
    - "server message 0 02c3a907"
```

---

## Test: A payload that does not decode arrives as it was sent

Invalid UTF-8, a count above the end of the data and a Text without the field after it are no valid records. The connection
passes them on unchanged, and the application that decodes them closes the client.

### Case description

```yaml
gesBlock: case
id: broken-payloads
networkApi:
  sources: ["wire schema :Line as { text: :Text max 255, count: :Number integer between 0 and 255 }\nnetwork :Game as {\n  trim text from client\n  client sends :Line reliable\n}\n"]
  network: "Game"
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"send": {"side": "client", "route": 0, "payload": "0320ff2007"}}
    - {"send": {"side": "client", "route": 0, "payload": "ff2048"}}
    - {"send": {"side": "client", "route": 0, "payload": "03204820"}}
    - {"send": {"side": "client", "route": 0, "payload": "0420e28007"}}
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
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "client send queued"
    - "server message 0 0320ff2007"
    - "server message 0 ff2048"
    - "server message 0 03204820"
    - "server message 0 0420e28007"
```

---

## Test: Without the line nothing is trimmed

The same messages and the same change request as above reach the server with their white space.

### Case description

```yaml
gesBlock: case
id: no-line
networkApi:
  sources: ["schema :Flow as { title: :Text max 8 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\nwire schema :Line as { text: :Text max 255, count: :Number integer between 0 and 255 }\nnetwork :Game as {\n  client sends :Line reliable\n  server owns @Flow accepting changes from client\n}\n"]
  network: "Game"
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "objects": []}}
    - {"send": {"side": "client", "route": 0, "payload": "042048690a07"}}
    - {"send": {"side": "client", "route": 0, "payload": "02202007"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\" a \""}]}}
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
    - "client send queued"
    - "client send queued"
    - "client change sent"
    - "server message 0 042048690a07"
    - "server message 0 02202007"
    - "server changeRequested 0 2 1 1"
    - "server operation set Flow 1 title {\"value\":{\"type\":\"Text\",\"value\":\" a \"},\"version\":1}"
```

---

## Test: Only what the client sends is trimmed

Client and server send the same record. The server receives it trimmed, the client as it was sent.

### Case description

```yaml
gesBlock: case
id: both-directions
networkApi:
  sources: ["wire schema :Line as { text: :Text max 255, count: :Number integer between 0 and 255 }\nnetwork :Game as {\n  trim text from client\n  client sends :Line reliable\n  server sends :Line reliable\n}\n"]
  network: "Game"
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"send": {"side": "client", "route": 0, "payload": "042048692007"}}
    - {"send": {"side": "server", "route": 1, "payload": "042048692007"}}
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
    - "client send queued"
    - "server send queued"
    - "client message 1 042048692007"
    - "server message 0 02486907"
```

---

## Test: Deltas build on the states as they were sent

The second state of the client's topic differs from the confirmed first one only in its number, so it travels as a delta that
does not carry the Text. Both events have the trimmed Text: the server keeps the state with its white space.

### Case description

```yaml
gesBlock: case
id: topic-states
networkApi:
  sources: ["wire schema :Line as { text: :Text max 255, count: :Number integer between 0 and 255 }\nnetwork :Game as {\n  trim text from client\n  client publishes :Line latest\n}\n"]
  network: "Game"
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"publish": {"side": "client", "route": 0, "payload": "11207468652066697273742064726166740a01"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"advance": 20000}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"publish": {"side": "client", "route": 0, "payload": "11207468652066697273742064726166740a02"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"advance": 40000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0138a7f480991803960131351b6f8c316e098080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client publish queued"
    - "client packet 050200000100000014140011207468652066697273742064726166740a01"
    - "server message 0 0f74686520666972737420647261667401"
    - "server packet 05010000000000000000"
    - "client publish queued"
    - "client packet 05030100000000000000010100000303010a00"
    - "server message 0 0f74686520666972737420647261667402"
```

---

## Test: A reliable topic is trimmed

Each state of a reliable topic arrives trimmed.

### Case description

```yaml
gesBlock: case
id: reliable-topic
networkApi:
  sources: ["wire schema :Line as { text: :Text max 255, count: :Number integer between 0 and 255 }\nnetwork :Game as {\n  trim text from client\n  client publishes :Line reliable\n}\n"]
  network: "Game"
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"publish": {"side": "client", "route": 0, "payload": "152061206c6f6e6720656e6f756768207469746c652001"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 30000}
    - {"publish": {"side": "client", "route": 0, "payload": "152061206c6f6e6720656e6f756768207469746c652002"}}
    - {"advance": 31000}
    - {"advance": 32000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client publish queued"
    - "server message 0 1361206c6f6e6720656e6f756768207469746c6501"
    - "client publish queued"
    - "server message 0 1361206c6f6e6720656e6f756768207469746c6502"
```

---

## Test: The members of a tick are trimmed

The state, which waits for its tick, and the message beside it arrive trimmed.

### Case description

```yaml
gesBlock: case
id: tick-members
networkApi:
  sources: ["wire schema :Line as { text: :Text max 255, count: :Number integer between 0 and 255 }\nnetwork :Game as {\n  trim text from client\n  client publishes :Line latest\n  client sends :Line reliable\n}\n"]
  network: "Game"
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"beginTick": "client"}
    - {"publish": {"side": "client", "route": 0, "payload": "0320612007"}}
    - {"send": {"side": "client", "route": 1, "payload": "0320622007"}}
    - {"endTick": "client"}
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
    - "client publish queued"
    - "client send queued"
    - "client endTick queued"
    - "server message 1 016207"
    - "server message 0 016107"
    - "server tick 0"
```

---

## Test: Transfers are trimmed after their hash was checked

The first transfer travels uncompressed, the second compressed. The progress counts the bytes that were sent; each message
carries the trimmed record.

### Case description

```yaml
gesBlock: case
id: bulk-transfers
networkApi:
  sources: ["wire schema :Line as { text: :Text max 255, count: :Number integer between 0 and 255 }\nnetwork :Game as {\n  trim text from client\n  client sends :Line bulk\n}\n"]
  network: "Game"
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"send": {"side": "client", "route": 0, "payload": "042048690a07"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"send": {"side": "client", "route": 0, "payload": "2b2020616261626162616261626162616261626162616261626162616261626162616261626162616261620907"}}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"send": {"side": "client", "route": 0, "payload": "02486907"}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 30000}
    - {"advance": 31000}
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
    - "server progress 0 0 40/40"
    - "server message 0 02486907"
    - "client send queued"
    - "server progress 0 1 45/45"
    - "server message 0 42:5e735eae1c409058"
    - "client send queued"
    - "server progress 0 2 38/38"
    - "server message 0 02486907"
    - "client progress 0 0 40/40"
    - "client progress 0 1 45/45"
    - "client progress 0 2 38/38"
```

---

## Test: The operands of a change request are trimmed

Each Text of an operand is trimmed as the type of the state at its place says: a field, also one that a view renames, an element, a
nested place, a List, a record as Record and as Map, the alternatives of a union and a whole entry. An
`untrimmed` Text stays, and so do the id of an entry and an operand without a place or type that fits.

### Case description

```yaml
gesBlock: case
id: change-operands
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Step as { name: :Text max 8, raw: :Text max 8 untrimmed, tags: :List(:Text max 8) max 4 }\nschema :Card as { avatar: :Text max 8, bio: :Text max 16 }\nschema :Flow as {\n  title: :Text max 8\n  raw: :Text max 8 untrimmed\n  size: :Number integer between 0 and 9\n  card: :Card\n  steps: :List(:Step) max 4\n  tags: :List(:Text max 8) max 4\n  any: :Step | :Card | :Text max 8 | :Number integer between 0 and 9\n  names: :Map(@Flow → :Text max 8) max 2\n}\nprojection :Board of :Flow as { label: title, card, steps }\nhandle @Flow of :Flow with id :Text max 8\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  trim text from client\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client\n    as :Board accepting changes from client\n  }\n}\n"]
  network: "Game"
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "objects": [{"id": "a", "state": ":Record(\"Flow\", [title: \"One\", raw: \" r \", size: 1, card: :Record(\"Card\", [avatar: \"wolf\", bio: \"Hi\n\"]), steps: [:Record(\"Step\", [name: \"first \", raw: \"\", tags: []]), :Record(\"Step\", [name: \"second \", raw: \"\", tags: []])], tags: [\" a \"], any: 1, names: [:]])"}]}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "title", "operand": "\" a b\n\""}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "title", "operand": "\"  \""}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "title", "operand": "\" One \"", "projection": "Board"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "card.bio", "operand": "\" Hi \"", "projection": "Board"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "tags[1]", "operand": "\" t \""}, {"verb": "append", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "tags", "operand": "\" t \""}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "steps[2].name", "operand": "\" n \""}, {"verb": "append", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "steps[1].tags", "operand": "\" t \""}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "steps[2].tags[1]", "operand": "\" t \""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "tags", "operand": "[\" a\", \"b \", \"c\"]"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "card", "operand": ":Record(\"Card\", [avatar: \" w\", bio: \"b \"])"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "card", "operand": "[avatar: \" w\", bio: \"b \"]"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "steps[1]", "operand": ":Record(\"Step\", [name: \" s \", raw: \" s \", tags: [\" t \"]])"}, {"verb": "append", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "steps", "operand": ":Record(\"Step\", [name: \" s \", raw: \" s \", tags: [\" t \"]])"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "any", "operand": "\" x \""}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "any", "operand": "[avatar: \" w\", bio: \"b \"]"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "any", "operand": ":Record(\"Step\", [name: \" s \", raw: \" s \", tags: [\" t \"]])"}]}}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": " b "}, "operand": ":Record(\"Flow\", [title: \" One \", raw: \" r \", size: 1, card: :Record(\"Card\", [avatar: \"wolf\", bio: \"Hi\n\"]), steps: [:Record(\"Step\", [name: \"first \", raw: \"\", tags: []]), :Record(\"Step\", [name: \"second \", raw: \"\", tags: []])], tags: [\" a \"], any: 1, names: [:]])"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "operand": "[title: \" One \", raw: \" r \", size: 1, card: [avatar: \" w\", bio: \"b \"], steps: [], tags: [], any: \" x \", names: [:]]"}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "raw", "operand": "\" r \""}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "steps[1].raw", "operand": "\" r \""}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "size", "operand": "2"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "title", "operand": "3"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "nothing", "operand": "\" x \""}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "title.more", "operand": "\" x \""}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "any", "operand": ":Record(\"Other\", [bio: \" x \"])"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "any", "operand": "[bio: \" x \", more: 1]"}, {"verb": "add", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "size", "operand": "1"}, {"verb": "removeFirst", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "tags"}, {"verb": "remove", "type": "Flow", "entry": {"type": "Flow", "id": "a"}}]}}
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
    - "server changeRequested 0 2 1 9"
    - "server operation set Flow a title {\"value\":{\"type\":\"Text\",\"value\":\"a b\"},\"version\":1}"
    - "server operation set Flow a title {\"value\":{\"type\":\"Text\",\"value\":\"\"},\"version\":1}"
    - "server operation set Flow(:Board) a title {\"value\":{\"type\":\"Text\",\"value\":\"One\"},\"version\":1}"
    - "server operation set Flow(:Board) a card.bio {\"value\":{\"type\":\"Text\",\"value\":\"Hi\"},\"version\":1}"
    - "server operation set Flow a tags[1] {\"value\":{\"type\":\"Text\",\"value\":\"t\"},\"version\":1}"
    - "server operation append Flow a tags {\"value\":{\"type\":\"Text\",\"value\":\"t\"},\"version\":1}"
    - "server operation set Flow a steps[2].name {\"value\":{\"type\":\"Text\",\"value\":\"n\"},\"version\":1}"
    - "server operation append Flow a steps[1].tags {\"value\":{\"type\":\"Text\",\"value\":\"t\"},\"version\":1}"
    - "server operation set Flow a steps[2].tags[1] {\"value\":{\"type\":\"Text\",\"value\":\"t\"},\"version\":1}"
    - "client change sent"
    - "server changeRequested 0 2 2 8"
    - "server operation set Flow a tags {\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\"a\"},{\"type\":\"Text\",\"value\":\"b\"},{\"type\":\"Text\",\"value\":\"c\"}],\"type\":\"List\"},\"version\":1}"
    - "server operation set Flow a card {\"value\":{\"entries\":[{\"key\":\"avatar\",\"value\":{\"type\":\"Text\",\"value\":\"w\"}},{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"b\"}}],\"name\":\"Card\",\"type\":\"Record\"},\"version\":1}"
    - "server operation set Flow a card {\"value\":{\"entries\":[{\"key\":\"avatar\",\"value\":{\"type\":\"Text\",\"value\":\"w\"}},{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"b\"}}],\"type\":\"Map\"},\"version\":1}"
    - "server operation set Flow a steps[1] {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"s\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" s \"}},{\"key\":\"tags\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\"t\"}],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"},\"version\":1}"
    - "server operation append Flow a steps {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"s\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" s \"}},{\"key\":\"tags\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\"t\"}],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"},\"version\":1}"
    - "server operation set Flow a any {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1}"
    - "server operation set Flow a any {\"value\":{\"entries\":[{\"key\":\"avatar\",\"value\":{\"type\":\"Text\",\"value\":\"w\"}},{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"b\"}}],\"type\":\"Map\"},\"version\":1}"
    - "server operation set Flow a any {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"s\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" s \"}},{\"key\":\"tags\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\"t\"}],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"},\"version\":1}"
    - "client change sent"
    - "server changeRequested 0 2 3 2"
    - "server operation set Flow  b  - {\"value\":{\"entries\":[{\"key\":\"any\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"avatar\",\"value\":{\"type\":\"Text\",\"value\":\"wolf\"}},{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"Hi\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"names\",\"value\":{\"entries\":[],\"type\":\"Map\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" r \"}},{\"key\":\"size\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"first\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"},{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"second\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"tags\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\"a\"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"One\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "server operation set Flow a - {\"value\":{\"entries\":[{\"key\":\"any\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"avatar\",\"value\":{\"type\":\"Text\",\"value\":\"w\"}},{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"b\"}}],\"type\":\"Map\"}},{\"key\":\"names\",\"value\":{\"entries\":[],\"type\":\"Map\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" r \"}},{\"key\":\"size\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"steps\",\"value\":{\"items\":[],\"type\":\"List\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"One\"}}],\"type\":\"Map\"},\"version\":1}"
    - "client change sent"
    - "server changeRequested 0 2 4 11"
    - "server operation set Flow a raw {\"value\":{\"type\":\"Text\",\"value\":\" r \"},\"version\":1}"
    - "server operation set Flow a steps[1].raw {\"value\":{\"type\":\"Text\",\"value\":\" r \"},\"version\":1}"
    - "server operation set Flow a size {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"},\"version\":1}"
    - "server operation set Flow a title {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"3\"},\"version\":1}"
    - "server operation set Flow a nothing {\"value\":{\"type\":\"Text\",\"value\":\" x \"},\"version\":1}"
    - "server operation set Flow a title.more {\"value\":{\"type\":\"Text\",\"value\":\" x \"},\"version\":1}"
    - "server operation set Flow a any {\"value\":{\"entries\":[{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\" x \"}}],\"name\":\"Other\",\"type\":\"Record\"},\"version\":1}"
    - "server operation set Flow a any {\"value\":{\"entries\":[{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\" x \"}},{\"key\":\"more\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"type\":\"Map\"},\"version\":1}"
    - "server operation add Flow a size {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},\"version\":1}"
    - "server operation removeFirst Flow a tags {\"value\":{\"type\":\"Nothing\"},\"version\":1}"
    - "server operation remove Flow a - {\"value\":{\"type\":\"Nothing\"},\"version\":1}"
```

---

## Test: Rules and bases see the trimmed operand

The stored biography ends with a line break. A Text that is too long only because of its white space passes, one that is too
long without it breaks the rule. A new avatar leaves the biography alone; the whole card with the biography as it was read matches its
base and stores it trimmed, and so does the biography alone. An appended Text is trimmed, the elements beside it stay. A
proposal that equals the stored title is merged away though its base is stale; below a List element a stale base is a
conflict.

### Case description

```yaml
gesBlock: case
id: change-decided
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Step as { name: :Text max 8, raw: :Text max 8 untrimmed, tags: :List(:Text max 8) max 4 }\nschema :Card as { avatar: :Text max 8, bio: :Text max 16 }\nschema :Flow as {\n  title: :Text max 8\n  raw: :Text max 8 untrimmed\n  size: :Number integer between 0 and 9\n  card: :Card\n  steps: :List(:Step) max 4\n  tags: :List(:Text max 8) max 4\n  any: :Step | :Card | :Text max 8 | :Number integer between 0 and 9\n  names: :Map(@Flow → :Text max 8) max 2\n}\nprojection :Board of :Flow as { label: title, card, steps }\nhandle @Flow of :Flow with id :Text max 8\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  trim text from client\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client\n    as :Board accepting changes from client\n  }\n}\n"]
  network: "Game"
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "objects": [{"id": "a", "state": ":Record(\"Flow\", [title: \"One\", raw: \" r \", size: 1, card: :Record(\"Card\", [avatar: \"wolf\", bio: \"Hi\n\"]), steps: [:Record(\"Step\", [name: \"first \", raw: \"\", tags: []]), :Record(\"Step\", [name: \"second \", raw: \"\", tags: []])], tags: [\" a \"], any: 1, names: [:]])"}], "decide": "host"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "title", "operand": "\"  12345678  \""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "title", "operand": "\" 123456789 \""}]}}
    - {"advance": 4000}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "card.avatar", "operand": "\"fox \""}]}}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"advance": 9000}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "card", "operand": ":Record(\"Card\", [avatar: \"fox\", bio: \"Hi\n\"])", "base": "hash:46428b03de83eca0"}]}}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"change": {"side": "client", "transaction": 5, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "card.bio", "operand": "\"Hi\n\""}]}}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"change": {"side": "client", "transaction": 6, "operations": [{"verb": "append", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "tags", "operand": "\" b \""}]}}
    - {"advance": 16000}
    - {"advance": 17000}
    - {"advance": 18000}
    - {"change": {"side": "client", "transaction": 7, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "title", "operand": "\" One \"", "base": "bytes:f3c44606"}]}}
    - {"advance": 19000}
    - {"advance": 20000}
    - {"advance": 21000}
    - {"change": {"side": "client", "transaction": 8, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "steps[2].name", "operand": "\"second \"", "base": "bytes:f5c64656260700"}]}}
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
    - "client change sent"
    - "server changeRequested 0 2 1 1"
    - "server operation set Flow a title {\"value\":{\"type\":\"Text\",\"value\":\"12345678\"},\"version\":1}"
    - "server proposal a {\"value\":{\"entries\":[{\"key\":\"any\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"avatar\",\"value\":{\"type\":\"Text\",\"value\":\"wolf\"}},{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"Hi\\u000a\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"names\",\"value\":{\"entries\":[],\"type\":\"Map\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" r \"}},{\"key\":\"size\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"first \"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"},{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"second \"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"tags\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\" a \"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"12345678\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} title"
    - "client changeAnswered 0 1 applied -"
    - "client change sent"
    - "server changeRequested 0 2 2 1"
    - "server operation set Flow a title {\"value\":{\"type\":\"Text\",\"value\":\"123456789\"},\"version\":1}"
    - "client changeAnswered 0 2 fieldRule - issues 0:fieldRule"
    - "client change sent"
    - "server changeRequested 0 2 3 1"
    - "server operation set Flow a card.avatar {\"value\":{\"type\":\"Text\",\"value\":\"fox\"},\"version\":1}"
    - "server proposal a {\"value\":{\"entries\":[{\"key\":\"any\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"avatar\",\"value\":{\"type\":\"Text\",\"value\":\"fox\"}},{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"Hi\\u000a\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"names\",\"value\":{\"entries\":[],\"type\":\"Map\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" r \"}},{\"key\":\"size\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"first \"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"},{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"second \"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"tags\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\" a \"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"One\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} card.avatar"
    - "client changeAnswered 0 3 applied -"
    - "client change sent"
    - "server changeRequested 0 2 4 1"
    - "server operation set Flow a card {\"value\":{\"entries\":[{\"key\":\"avatar\",\"value\":{\"type\":\"Text\",\"value\":\"fox\"}},{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"Hi\"}}],\"name\":\"Card\",\"type\":\"Record\"},\"version\":1} hash:46428b03de83eca0"
    - "server proposal a {\"value\":{\"entries\":[{\"key\":\"any\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"avatar\",\"value\":{\"type\":\"Text\",\"value\":\"fox\"}},{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"Hi\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"names\",\"value\":{\"entries\":[],\"type\":\"Map\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" r \"}},{\"key\":\"size\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"first \"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"},{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"second \"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"tags\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\" a \"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"One\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} card"
    - "client changeAnswered 0 4 applied -"
    - "client change sent"
    - "server changeRequested 0 2 5 1"
    - "server operation set Flow a card.bio {\"value\":{\"type\":\"Text\",\"value\":\"Hi\"},\"version\":1}"
    - "server proposal a {\"value\":{\"entries\":[{\"key\":\"any\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"avatar\",\"value\":{\"type\":\"Text\",\"value\":\"wolf\"}},{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"Hi\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"names\",\"value\":{\"entries\":[],\"type\":\"Map\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" r \"}},{\"key\":\"size\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"first \"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"},{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"second \"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"tags\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\" a \"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"One\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} card.bio"
    - "client changeAnswered 0 5 applied -"
    - "client change sent"
    - "server changeRequested 0 2 6 1"
    - "server operation append Flow a tags {\"value\":{\"type\":\"Text\",\"value\":\"b\"},\"version\":1}"
    - "server proposal a {\"value\":{\"entries\":[{\"key\":\"any\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"avatar\",\"value\":{\"type\":\"Text\",\"value\":\"wolf\"}},{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"Hi\\u000a\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"names\",\"value\":{\"entries\":[],\"type\":\"Map\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" r \"}},{\"key\":\"size\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"first \"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"},{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"second \"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"tags\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\" a \"},{\"type\":\"Text\",\"value\":\"b\"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"One\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} tags"
    - "client changeAnswered 0 6 applied -"
    - "client change sent"
    - "server changeRequested 0 2 7 1"
    - "server operation set Flow a title {\"value\":{\"type\":\"Text\",\"value\":\"One\"},\"version\":1} bytes:f3c44606"
    - "client changeAnswered 0 7 applied -"
    - "client change sent"
    - "server changeRequested 0 2 8 1"
    - "server operation set Flow a steps[2].name {\"value\":{\"type\":\"Text\",\"value\":\"second\"},\"version\":1} bytes:f5c64656260700"
    - "client changeAnswered 0 8 conflict - issues 0:conflict"
```

---

## Test: A repeat with other white space is the same repeat

The owner recognizes the second request by its key and answers it like the first.

### Case description

```yaml
gesBlock: case
id: change-repeat
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Step as { name: :Text max 8, raw: :Text max 8 untrimmed, tags: :List(:Text max 8) max 4 }\nschema :Card as { avatar: :Text max 8, bio: :Text max 16 }\nschema :Flow as {\n  title: :Text max 8\n  raw: :Text max 8 untrimmed\n  size: :Number integer between 0 and 9\n  card: :Card\n  steps: :List(:Step) max 4\n  tags: :List(:Text max 8) max 4\n  any: :Step | :Card | :Text max 8 | :Number integer between 0 and 9\n  names: :Map(@Flow → :Text max 8) max 2\n}\nprojection :Board of :Flow as { label: title, card, steps }\nhandle @Flow of :Flow with id :Text max 8\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  trim text from client\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client\n    as :Board accepting changes from client\n  }\n}\n"]
  network: "Game"
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "objects": [{"id": "a", "state": ":Record(\"Flow\", [title: \"One\", raw: \" r \", size: 1, card: :Record(\"Card\", [avatar: \"wolf\", bio: \"Hi\n\"]), steps: [:Record(\"Step\", [name: \"first \", raw: \"\", tags: []]), :Record(\"Step\", [name: \"second \", raw: \"\", tags: []])], tags: [\" a \"], any: 1, names: [:]])"}], "decide": "host"}}
    - {"change": {"side": "client", "transaction": 1, "key": "\" k \"", "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "title", "operand": "\"a \""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"change": {"side": "client", "transaction": 2, "key": "\" k \"", "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": "a"}, "path": "title", "operand": "\" a\""}]}}
    - {"advance": 4000}
    - {"advance": 5000}
    - {"advance": 6000}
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
    - "server changeRequested 0 2 1 1 key  k "
    - "server operation set Flow a title {\"value\":{\"type\":\"Text\",\"value\":\"a\"},\"version\":1}"
    - "server proposal a {\"value\":{\"entries\":[{\"key\":\"any\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"avatar\",\"value\":{\"type\":\"Text\",\"value\":\"wolf\"}},{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"Hi\\u000a\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"names\",\"value\":{\"entries\":[],\"type\":\"Map\"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\" r \"}},{\"key\":\"size\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"first \"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"},{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"second \"}},{\"key\":\"raw\",\"value\":{\"type\":\"Text\",\"value\":\"\"}},{\"key\":\"tags\",\"value\":{\"items\":[],\"type\":\"List\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"tags\",\"value\":{\"items\":[{\"type\":\"Text\",\"value\":\" a \"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"a\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} title"
    - "client changeAnswered 0 1 applied -"
    - "client change sent"
    - "server changeRequested 0 2 2 1 key  k "
    - "server operation set Flow a title {\"value\":{\"type\":\"Text\",\"value\":\"a\"},\"version\":1}"
    - "client changeAnswered 0 2 applied -"
```

---

## Test: An entry that a request creates is trimmed

The rules are tested on the entry as it will be stored, which the host then creates. Its id keeps its white space.

### Case description

```yaml
gesBlock: case
id: change-created
networkApi:
  sources: ["schema :Flow as { title: :Text max 8, owner: :Number integer between 0 and 99 }\nhandle @Flow of :Flow with id :Text max 8\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  trim text from client\n  party user: :Number integer between 0 and 99\n  server sends :Note reliable\n  server owns @Flow accepting changes from client where owner = party.user visible where owner = party.user\n}\n"]
  network: "Game"
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "decide": "host", "objects": []}}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": " a "}, "operand": ":Record(\"Flow\", [title: \" new \", owner: 7])"}]}}
    - {"advance": 1000}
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
    - "server setParty"
    - "client change sent"
    - "server changeRequested 0 2 1 1"
    - "server operation set Flow  a  - {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"new\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "server proposal  a  {\"value\":{\"entries\":[{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"new\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} -"
    - "client changeAnswered 0 1 applied -"
```

---

## Test: A change request of the server is not trimmed

The client owns the store, so the request comes from the server and stays as it is.

### Case description

```yaml
gesBlock: case
id: change-client-owner
requires:
  optional: [network-client-stores]
networkApi:
  sources: ["schema :Flow as { title: :Text max 8 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  trim text from client\n  server sends :Note reliable\n  client owns @Flow accepting changes from server\n}\n"]
  network: "Game"
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "client", "type": "Flow", "party": 1, "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"a\"])"}]}}
    - {"change": {"side": "server", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\" b \""}]}}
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
    - "server change sent"
    - "client changeRequested 0 1 1 1"
    - "client operation set Flow 1 title {\"value\":{\"type\":\"Text\",\"value\":\" b \"},\"version\":1}"
```
