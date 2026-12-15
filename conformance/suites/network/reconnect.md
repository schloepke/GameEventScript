---
formatVersion: 1
suiteId: network.reconnect
title: GES network reconnecting
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network reconnecting

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies how a client end with a reconnect policy connects again after its session lost the transport
([GES network](../../../specs/Network.md#reconnecting)). In each case the client connection belongs to a client end
(`clientEnd`), polled after each step, which serves the client's send, publish and close steps. Its first attempt gets
the case's server connection; each later attempt a new server connection created at the time of the attempt, with a new
link over it. `dropTransport` ends the transport between both sides at once: the packets on their way are lost and both
connections see its end.

Traces follow the [session suite](sessions.md); a store adds the lines of the [store suite](stores.md). The client end adds
`client reconnecting <attempt> <delay> <code> <peer|local> "<detail>"` when it schedules an attempt and
`client reconnected <new|resumed> <security>` when the session is established again.

---

## Test: A dropped transport reconnects with a new session

The transport ends under an established session. The client end reports the drop with its first attempt after 1 ms, connects again to a new server connection and reports `reconnected new`; the send made while it reconnected waited in the suspended connection and the new session dropped it, while sends afterwards arrive.

### Case description

```yaml
gesBlock: case
id: drop-reconnects
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"send": {"side": "client", "route": 0, "payload": "02"}}
    - {"advance": 1500}
    - {"advance": 2000}
    - {"advance": 2000}
    - {"accept": true}
    - {"advance": 2000}
    - {"send": {"side": "client", "route": 0, "payload": "03"}}
    - {"advance": 3000}
    - {"advance": 20000}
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
    - "server message 0 01"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "client send queued"
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
    - "client send queued"
    - "server message 0 03"
  client: {"state": "connected", "queuedSendBytes": 0}
```

---

## Test: Sends wait while the end reconnects

While the client end reconnects its connection is `suspended`: a send is queued within the connected limits and counts toward the queued bytes until a new session drops it.

### Case description

```yaml
gesBlock: case
id: suspended-sends-wait
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"dropTransport": true}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"advance": 500}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "client send queued"
  client: {"state": "suspended", "queuedSendBytes": 1}
```

---

## Test: A restarting server reconnects its client

The server closes with `reconnect`, which sends `network.restarting`. The client end reconnects with the code and detail of the peer's close.

### Case description

```yaml
gesBlock: case
id: restarting
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"close": {"side": "server", "detail": "update", "reconnect": true}}
    - {"advance": 0}
    - {"advance": 1000}
    - {"advance": 1000}
    - {"accept": true}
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
    - "server closed network.restarting local \"update\""
    - "client reconnecting 1 1000 network.restarting peer \"update\""
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
```

---

## Test: Every other close is final

A server that closes without `reconnect` sends `network.closed`, which ends the client end's session for good: no attempt follows.

### Case description

```yaml
gesBlock: case
id: closed-is-final
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"close": {"side": "server", "detail": "bye"}}
    - {"advance": 0}
    - {"advance": 50000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server closed network.closed local \"bye\""
    - "client closed network.closed peer \"bye\""
  client: {"state": "closed"}
```

---

## Test: A timeout reconnects

Neither side sends keepalives, so both time out. The client end reconnects after `network.timeout` of its own.

### Case description

```yaml
gesBlock: case
id: timeout
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "timeoutMicroseconds": 5000, "keepaliveMicroseconds": 0}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 7000}
    - {"accept": true}
    - {"advance": 7000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client reconnecting 1 1000 network.timeout local \"\""
    - "server closed network.timeout local \"\""
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
```

---

## Test: The delay grows with each attempt and restarts after a session

Each attempt that fails waits longer: 1 ms, 3 ms, then the largest delay of 5 ms. A reconnected session starts the next drop again with the first delay.

### Case description

```yaml
gesBlock: case
id: backoff
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 300, "maxDelayMicroseconds": 5000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"dropTransport": true}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"advance": 4000}
    - {"dropTransport": true}
    - {"advance": 9000}
    - {"advance": 9000}
    - {"accept": true}
    - {"advance": 9000}
    - {"dropTransport": true}
    - {"advance": 10000}
    - {"advance": 10000}
    - {"accept": true}
    - {"advance": 10000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "client reconnecting 2 3000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "client reconnecting 3 5000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
```

---

## Test: The end gives up after its last attempt

With at most two attempts the end closes after the second one fails, with the code of that drop.

### Case description

```yaml
gesBlock: case
id: gives-up
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "maxAttempts": 2, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"dropTransport": true}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"advance": 3000}
    - {"dropTransport": true}
    - {"advance": 50000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "client reconnecting 2 2000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "client closed network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
  client: {"state": "closed"}
```

---

## Test: Closing stops reconnecting

A client close while the end waits for its attempt ends the connection at once without a packet; no attempt follows.

### Case description

```yaml
gesBlock: case
id: close-stops
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"dropTransport": true}
    - {"close": {"side": "client", "detail": "done"}}
    - {"advance": 50000}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "client closed network.closed local \"done\""
    - "client send notConnected"
```

---

## Test: Without a policy a drop closes

A client end without a reconnect policy closes with `network.transportClosed`.

### Case description

```yaml
gesBlock: case
id: without-policy
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientEnd: {}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"dropTransport": true}
    - {"advance": 50000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client closed network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
```

---

## Test: A session that never connected does not reconnect

The transport ends before the welcome: only an established session reconnects, so the client end closes.

### Case description

```yaml
gesBlock: case
id: never-connected
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"dropTransport": true}
    - {"advance": 50000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "client closed network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
```

---

## Test: An invalid policy fails the setup

A factor below 100 % is out of range.

### Case description

```yaml
gesBlock: case
id: invalid-policy
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientEnd: {"reconnect": {"factorPercent": 50}}
  steps:
    - {"advance": 0}
```

### Expectation

```yaml
gesBlock: expect
network:
  error: {"code": "invalidArgument"}
```

---

## Test: A new session empties the caches and subscribes again

The client holds `fleet.alpha` and `fleet.beta` through a subscription of the whole store. A new session after the reconnect removes both from the cache with reason `reset` and sends the subscription again under its number, whose initial state fills the cache from the new server connection.

### Case description

```yaml
gesBlock: case
id: cache-reset
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "Unit"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"dropTransport": true}
    - {"advance": 3000}
    - {"advance": 3000}
    - {"accept": true}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"gamma\"])"}]}}
    - {"advance": 3000}
    - {"advance": 4000}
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
    - "client store 0"
    - "client cacheAdded fleet.alpha"
    - "client cacheAdded fleet.beta"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
    - "client store 0"
    - "client cacheRemoved fleet.alpha reset"
    - "client cacheRemoved fleet.beta reset"
    - "client store 0"
    - "client cacheAdded fleet.alpha"
    - "client cache Unit 1"
    - "client entry fleet.alpha 140adaef96bfb5eb60c1f58d718fb3e21f7ea67fe3e7cd309f0bc634c33bb0b9 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"gamma\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: Open change requests are unreachable after a new session

The client sends a change request that the server never answers. The new session after the reconnect cannot answer it either, so the client reports it answered `unreachable` right after `reconnected`.

### Case description

```yaml
gesBlock: case
id: unreachable-changes
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"change": {"side": "client", "transaction": 7, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "field": "name", "operand": "\"bravo\""}]}}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"change": {"side": "client", "transaction": 8, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "field": "name", "operand": "\"delta\""}]}}
    - {"advance": 2000}
    - {"advance": 2000}
    - {"accept": true}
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
    - "server changeRequested 0 2 7 1"
    - "server operation set Unit fleet.alpha name 0 {\"value\":{\"type\":\"Text\",\"value\":\"bravo\"},\"version\":1}"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "client change sent"
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
    - "client changeAnswered 0 7 unreachable -"
    - "client changeAnswered 0 8 unreachable -"
```

---

## Test: A dropped stream reconnects

The case of the message transport over the stream transport.

### Case description

```yaml
gesBlock: case
id: drop-reconnects-stream
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "stream"}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"send": {"side": "client", "route": 0, "payload": "02"}}
    - {"advance": 1500}
    - {"advance": 2000}
    - {"advance": 2000}
    - {"accept": true}
    - {"advance": 2000}
    - {"send": {"side": "client", "route": 0, "payload": "03"}}
    - {"advance": 3000}
    - {"advance": 20000}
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
    - "server message 0 01"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "client send queued"
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
    - "client send queued"
    - "server message 0 03"
  client: {"state": "connected", "queuedSendBytes": 0}
```

---

## Test: A dropped datagram session reconnects

The case of the message transport over the datagram transport.

### Case description

```yaml
gesBlock: case
id: drop-reconnects-datagram
requires:
  optional: [network-datagram]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "datagram"}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"send": {"side": "client", "route": 0, "payload": "02"}}
    - {"advance": 1500}
    - {"advance": 2000}
    - {"advance": 2000}
    - {"accept": true}
    - {"advance": 2000}
    - {"send": {"side": "client", "route": 0, "payload": "03"}}
    - {"advance": 3000}
    - {"advance": 20000}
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
    - "server message 0 01"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "client send queued"
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
    - "client send queued"
    - "server message 0 03"
  client: {"state": "connected", "queuedSendBytes": 0}
```

---

## Test: A test seed draws the jitter

With `testKeySeed` the jitter of each delay is a deterministic draw (specs/Network.md#reconnecting): seed 7 adds 65681 µs
to the first delay of 500 ms and 70138 µs to the second of 1 s, within 20 % of each.

### Case description

```yaml
gesBlock: case
id: jitter-seeded
requires:
  optional: [network-encryption]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  clientOptions: {"transport": "message", "testKeySeed": 7}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 500000, "factorPercent": 200, "maxDelayMicroseconds": 30000000, "jitterPercent": 20}}
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"dropTransport": true}
    - {"advance": 565681}
    - {"dropTransport": true}
    - {"advance": 2000000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client reconnecting 1 565681 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
    - "client reconnecting 2 1070138 network.transportClosed local \"\""
    - "server closed network.transportClosed local \"\""
```
