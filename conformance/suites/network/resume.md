---
formatVersion: 1
suiteId: network.resume
title: GES network resuming
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network resuming

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies how a server with a resume window keeps the session of a client whose transport ended, and how a
client end with a reconnect policy resumes it ([GES network](../../../specs/Network.md#resuming)). In each case both
connections belong to ends: the client connection to a client end (`clientEnd`) as in the [reconnect suite](reconnect.md),
the server connection to a server end (`serverEnd`), polled after each step, which accepts every client. With `resume` the
server end's handler resumes every connecting client whose hello presented a resume key; `maxSuspended` bounds the
suspended clients it keeps. The link moves the packets; `dropTransport` ends the transport between both sides at once.

Traces follow the [reconnect suite](reconnect.md). The server end adds `server connecting <token> previous <client>` when
the hello presented the resume key of a client, `server suspended <code> <peer|local> "<detail>"` when a client's
transport ended and its session waits, and `server resumed <security>` when the client's first data packet committed the
resumption.

---

## Test: A resumed session delivers what the drop lost exactly once

Messages in both directions are on their way when the transport ends, and more are sent while both sides are suspended. The client end presents its resume key, the server's host resumes the suspended client, and every message arrives exactly once and in order: what the drop lost is sent again from the retained copies, what arrived before is not.

### Case description

```yaml
gesBlock: case
id: replay-message
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000}
  link: {"seed": 1, "latencyMicroseconds": 2000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 5000}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"send": {"side": "server", "route": 1, "payload": "0a"}}
    - {"advance": 10000}
    - {"send": {"side": "client", "route": 0, "payload": "02"}}
    - {"send": {"side": "server", "route": 1, "payload": "0b"}}
    - {"advance": 11000}
    - {"dropTransport": true}
    - {"send": {"side": "client", "route": 0, "payload": "03"}}
    - {"send": {"side": "server", "route": 1, "payload": "0c"}}
    - {"advance": 11500}
    - {"advance": 12500}
    - {"advance": 20000}
    - {"advance": 30000}
    - {"advance": 40000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client send queued"
    - "server send queued"
    - "client connected"
    - "client message 1 0a"
    - "client send queued"
    - "server send queued"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "client send queued"
    - "server send queued"
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "client message 1 0b"
    - "client message 1 0c"
    - "server resumed none"
    - "server message 0 01"
    - "server message 0 02"
    - "server message 0 03"
  client: {"state": "connected", "queuedSendBytes": 0}
  server: {"state": "connected", "queuedSendBytes": 0}
```

---

## Test: A resumed stream session delivers what the drop lost exactly once

As on a message transport: the stream's retained messages are written again from their first byte after the resuming welcome.

### Case description

```yaml
gesBlock: case
id: replay-stream
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "stream", "resumeWindowMicroseconds": 10000000}
  link: {"seed": 1, "latencyMicroseconds": 2000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 5000}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"send": {"side": "server", "route": 1, "payload": "0a"}}
    - {"advance": 10000}
    - {"send": {"side": "client", "route": 0, "payload": "02"}}
    - {"send": {"side": "server", "route": 1, "payload": "0b"}}
    - {"advance": 11000}
    - {"dropTransport": true}
    - {"send": {"side": "client", "route": 0, "payload": "03"}}
    - {"send": {"side": "server", "route": 1, "payload": "0c"}}
    - {"advance": 11500}
    - {"advance": 12500}
    - {"advance": 20000}
    - {"advance": 30000}
    - {"advance": 40000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client send queued"
    - "server send queued"
    - "client connected"
    - "client message 1 0a"
    - "client send queued"
    - "server send queued"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "client send queued"
    - "server send queued"
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "client message 1 0b"
    - "client message 1 0c"
    - "server resumed none"
    - "server message 0 01"
    - "server message 0 02"
    - "server message 0 03"
  client: {"state": "connected", "queuedSendBytes": 0}
  server: {"state": "connected", "queuedSendBytes": 0}
```

---

## Test: A resumed datagram session delivers what the drop lost exactly once

As on a message transport: the datagram records restart, and the unacknowledged messages are sent again.

### Case description

```yaml
gesBlock: case
id: replay-datagram
requires:
  optional: [network-datagram, network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "datagram", "resumeWindowMicroseconds": 10000000}
  link: {"seed": 1, "latencyMicroseconds": 2000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 5000}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"send": {"side": "server", "route": 1, "payload": "0a"}}
    - {"advance": 10000}
    - {"send": {"side": "client", "route": 0, "payload": "02"}}
    - {"send": {"side": "server", "route": 1, "payload": "0b"}}
    - {"advance": 11000}
    - {"dropTransport": true}
    - {"send": {"side": "client", "route": 0, "payload": "03"}}
    - {"send": {"side": "server", "route": 1, "payload": "0c"}}
    - {"advance": 11500}
    - {"advance": 12500}
    - {"advance": 20000}
    - {"advance": 30000}
    - {"advance": 40000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client send queued"
    - "server send queued"
    - "client connected"
    - "client message 1 0a"
    - "client send queued"
    - "server send queued"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "client send queued"
    - "server send queued"
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "client message 1 0b"
    - "client message 1 0c"
    - "server resumed none"
    - "server message 0 01"
    - "server message 0 02"
    - "server message 0 03"
  client: {"state": "connected", "queuedSendBytes": 0}
  server: {"state": "connected", "queuedSendBytes": 0}
```

---

## Test: An encrypted session resumes with its key sealed

The hello seals the resume key and the received counts with the token, the welcome seals the new key and the server's counts; the resumed session is encrypted again.

### Case description

```yaml
gesBlock: case
id: replay-encrypted
requires:
  optional: [network-encryption, network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000, "serverSecurity": "key", "key": "0102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f20", "testKeySeed": 7}
  clientOptions: {"transport": "message", "clientSecurity": "pinned", "serverPublicKey": "07a37cbc142093c8b755dc1b10e86cb426374ad16aa853ed0bdfc0b2b86d1c7c", "testKeySeed": 7}
  link: {"seed": 1, "latencyMicroseconds": 2000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 5000}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"send": {"side": "server", "route": 1, "payload": "0a"}}
    - {"advance": 10000}
    - {"send": {"side": "client", "route": 0, "payload": "02"}}
    - {"send": {"side": "server", "route": 1, "payload": "0b"}}
    - {"advance": 11000}
    - {"dropTransport": true}
    - {"send": {"side": "client", "route": 0, "payload": "03"}}
    - {"send": {"side": "server", "route": 1, "payload": "0c"}}
    - {"advance": 11500}
    - {"advance": 12500}
    - {"advance": 20000}
    - {"advance": 30000}
    - {"advance": 40000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client send queued"
    - "server send queued"
    - "client connected"
    - "client message 1 0a"
    - "client send queued"
    - "server send queued"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "client send queued"
    - "server send queued"
    - "server connecting - previous 0"
    - "client reconnected resumed verified"
    - "client message 1 0b"
    - "client message 1 0c"
    - "server resumed encrypted"
    - "server message 0 01"
    - "server message 0 02"
    - "server message 0 03"
  client: {"state": "connected", "security": "verified"}
  server: {"state": "connected", "security": "encrypted"}
```

---

## Test: A transfer the drop interrupted restarts and arrives once

The packets move by steps. A bulk transfer is partly received when the transport ends. The resumed session drops the partial transfer on the receiver and sends it again from offset 0 under the same id; it completes exactly once.

### Case description

```yaml
gesBlock: case
id: replay-transfer
requires:
  optional: [network-encryption, network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000, "deflateTransfers": false, "maxPacketBytes": 1200, "testKeySeed": 5}
  link: "none"
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"send": {"side": "server", "route": 3, "payload": {"length": 5900, "seed": 3}}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0, 1]}}
    - {"dropTransport": true}
    - {"advance": 1000}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0, 1, 2, 3, 4, 5]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0166c53b960403735304a1a6879dd34d23b7d28acffa5b3c6dc56f93184d6c347b7742157d68bb79cfb5b0098080048080802000000000"
    - "server connecting -"
    - "server connected"
    - "server packet 0301b00980800480808020000130e0d3f440cd75ae355087736974a7ba"
    - "client connected"
    - "server send queued"
    - "server packet 1200:ef8e2d0fb8748b55"
    - "server packet 1200:297ea5e35c7f6eb2"
    - "server packet 1200:12a55ea3eff81ec7"
    - "server packet 1200:294bab8a141aeb54"
    - "server packet 1199:aa7cce1d8d1043c7"
    - "client progress 3 0 2375/5935"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "client packet 014745534e0166c53b960403735304a1a6879dd34d23b7d28acffa5b3c6dc56f93184d6c347b7742157d68bb79cfb5b009808004808080200000030030e0d3f440cd75ae355087736974a7ba00000000000000000000000000000000"
    - "server connecting - previous 0"
    - "server packet 0301b009808004808080200002cb1ff0e2479be9fb8614cc6bcaf9320700000000000000000000000000000000"
    - "server packet 1200:ef8e2d0fb8748b55"
    - "server packet 1200:297ea5e35c7f6eb2"
    - "server packet 1200:12a55ea3eff81ec7"
    - "server packet 1200:294bab8a141aeb54"
    - "server packet 1199:aa7cce1d8d1043c7"
    - "client reconnected resumed none"
    - "client progress 3 0 5935/5935"
    - "client message 3 5900:6dc95324c96660c4"
    - "client packet 0501000004000f000000"
    - "server resumed none"
    - "server progress 3 0 5935/5935"
  client: {"state": "connected"}
  server: {"state": "connected", "queuedSendBytes": 0}
```

---

## Test: A latest state the drop lost travels again

A latest topic keeps only its newest state, which the drop catches on its way. The resumed session sends the newest state of each latest route again in full under a restarted numbering, so the client receives it.

### Case description

```yaml
gesBlock: case
id: replay-latest
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000}
  link: {"seed": 1, "latencyMicroseconds": 2000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 5000}
    - {"advance": 10000}
    - {"publish": {"side": "server", "route": 2, "payload": "0102"}}
    - {"advance": 11000}
    - {"dropTransport": true}
    - {"advance": 12000}
    - {"advance": 13000}
    - {"advance": 20000}
    - {"advance": 30000}
    - {"advance": 40000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server publish queued"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "client message 2 0102"
    - "server resumed none"
  client: {"state": "connected"}
  server: {"state": "connected"}
```

---

## Test: A host that does not resume starts a new session

The hello presents the key of the suspended client, but the host neither resumes nor refuses it: the end accepts the client as a new session, and the suspended client ends with `network.notResumed`, its key consumed. The client end reports `reconnected new` and drops what waited.

### Case description

```yaml
gesBlock: case
id: host-starts-new-session
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000}
  serverEnd: {"subscribeAll": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"send": {"side": "client", "route": 0, "payload": "03"}}
    - {"advance": 1500}
    - {"advance": 2500}
    - {"advance": 3000}
    - {"advance": 3500}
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
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "client send queued"
    - "server connecting - previous 0"
    - "server connected"
    - "server closed network.notResumed local \"\""
    - "client reconnected new none"
  client: {"state": "connected", "queuedSendBytes": 0}
```

---

## Test: The resume window ends a suspended client

A suspended client that does not come back within the window ends with `network.notResumed`; a later attempt presents a key no client holds and starts a new session.

### Case description

```yaml
gesBlock: case
id: window-expires
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 3000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 5000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"advance": 1000}
    - {"advance": 3999}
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
    - "client reconnecting 1 5000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "server closed network.notResumed local \"\""
  client: {"state": "suspended"}
  server: {"state": "closed"}
```

---

## Test: A key presented after the window starts a new session

The window passes before the attempt: the hello's key names no client, so the connecting event has no previous client and the session is new.

### Case description

```yaml
gesBlock: case
id: window-expires-reconnect
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 3000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 5000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"advance": 1000}
    - {"advance": 4000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"advance": 9000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client reconnecting 1 5000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "server closed network.notResumed local \"\""
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
```

---

## Test: A server without a resume window closes a dropped client

The window is 0, the default: the welcome carries no key, the dropped client closes on the server and the client end's attempt starts a new session.

### Case description

```yaml
gesBlock: case
id: without-window
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message"}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"advance": 5000}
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
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
```

---

## Test: A policy without resume starts a new session

The client end's policy does not resume: its hello presents no key, the connecting event names no previous client and the suspended one waits for its window.

### Case description

```yaml
gesBlock: case
id: policy-without-resume
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0, "resume": false}}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"advance": 5000}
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
    - "server suspended network.transportClosed local \"\""
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
```

---

## Test: Beyond the bound the oldest suspended client ends

With `maxSuspended` 0 the end keeps no suspended client: the dropped client ends at once with `network.notResumed`.

### Case description

```yaml
gesBlock: case
id: max-suspended
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000}
  serverEnd: {"subscribeAll": true, "resume": true, "maxSuspended": 0}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"advance": 5000}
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
    - "server suspended network.transportClosed local \"\""
    - "server closed network.notResumed local \"\""
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
  client: {"state": "connected"}
```

---

## Test: Sends to a suspended client queue within its limits

While the client is suspended the server's sends queue as for a connected client: a send that no longer fits the send queue reports `queueFull`, and the resumed session delivers the queued one.

### Case description

```yaml
gesBlock: case
id: queue-full-suspended
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000, "maxSendQueueBytes": 4}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"dropTransport": true}
    - {"advance": 1000}
    - {"send": {"side": "server", "route": 1, "payload": "01020304"}}
    - {"send": {"side": "server", "route": 1, "payload": "05"}}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"advance": 5000}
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
    - "server suspended network.transportClosed local \"\""
    - "server send queued"
    - "server send queueFull"
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "client message 1 01020304"
    - "server resumed none"
```

---

## Test: A drop between welcome and the first data packet keeps the session suspended

The transport ends right after the server sent its resuming welcome: the resumption is not committed, the client stays suspended on the server under the old key and resumes with the next attempt.

### Case description

```yaml
gesBlock: case
id: drop-before-first-packet
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000}
  link: {"seed": 1, "latencyMicroseconds": 300}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"dropTransport": true}
    - {"send": {"side": "client", "route": 0, "payload": "03"}}
    - {"send": {"side": "server", "route": 1, "payload": "0c"}}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"advance": 4500}
    - {"dropTransport": true}
    - {"advance": 5500}
    - {"advance": 6500}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"advance": 9000}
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
    - "server suspended network.transportClosed local \"\""
    - "client send queued"
    - "server send queued"
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "client message 1 0c"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "server resumed none"
    - "server message 0 03"
```

---

## Test: Store pushes queue while the client is suspended

The owner commits while its client is suspended: the push queues like a send and arrives after the resumption as the delta against what the client holds. The client's cache keeps its entries, without reset removals.

### Case description

```yaml
gesBlock: case
id: store-deltas-suspended
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  token: ""
  steps:
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}]}}
    - {"advance": 1000}
    - {"storeSubscribe": {"side": "client", "type": "Unit"}}
    - {"advance": 2000}
    - {"dropTransport": true}
    - {"storeChanged": {"side": "server", "type": "Unit", "set": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"gamma\"])"}], "remove": [{"id": "fleet.beta"}]}}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"advance": 5000}
    - {"advance": 6000}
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
    - "server suspended network.transportClosed local \"\""
    - "server storeChanged"
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "client store 0"
    - "client storeChange changed fleet.alpha"
    - "client storeChange removed fleet.beta"
    - "client cacheChanged fleet.alpha"
    - "client cacheRemoved fleet.beta missing"
    - "server resumed none"
    - "client cache Unit 1"
    - "client entry fleet.alpha 140adaef96bfb5eb60c1f58d718fb3e21f7ea67fe3e7cd309f0bc634c33bb0b9 {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"gamma\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: An entry hidden while the client is suspended leaves its cache as not visible

The owner's commit hides an entry by its visibility rule while the client is suspended; after the resumption the client's cache removes it with reason `notVisible`.

### Case description

```yaml
gesBlock: case
id: not-visible-suspended
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, open: :Boolean default true }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit visible where open\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  token: ""
  steps:
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}, {"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\"])"}]}}
    - {"advance": 1000}
    - {"storeSubscribe": {"side": "client", "type": "Unit"}}
    - {"advance": 2000}
    - {"dropTransport": true}
    - {"storeChanged": {"side": "server", "type": "Unit", "set": [{"id": "fleet.beta", "state": ":Record(\"Composition\", [name: \"beta\", open: false])"}]}}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"advance": 5000}
    - {"advance": 6000}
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
    - "server suspended network.transportClosed local \"\""
    - "server storeChanged"
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "client store 0"
    - "client storeChange removed fleet.beta"
    - "client cacheRemoved fleet.beta notVisible"
    - "server resumed none"
    - "client cache Unit 1"
    - "client entry fleet.alpha 1d9cdea4835406b09f9b8acdd38a4339baf32145f191e51cf944ec22eabdf55f {\"value\":{\"entries\":[{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}},{\"key\":\"open\",\"value\":{\"type\":\"Boolean\",\"value\":true}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A change request on its way when the transport ends is decided once

The client sends a change request with an idempotency key that the drop catches on its way. The resumed session sends it again from the retained copy: the owner decides it exactly once, and its answer reaches the client without `unreachable`.

### Case description

```yaml
gesBlock: case
id: change-across-resume
requires:
  optional: [network-resume, network-server-end]
networkApi:
  sources: ["schema :Composition as { name: :Text max 16, mass: :Number integer between 0 and 999 default 5 }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @Unit accepting changes from client\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000}
  link: {"seed": 1, "latencyMicroseconds": 2000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  token: ""
  steps:
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Unit", "party": 2, "decide": "host", "objects": [{"id": "fleet.alpha", "state": ":Record(\"Composition\", [name: \"alpha\"])"}]}}
    - {"advance": 5000}
    - {"advance": 10000}
    - {"change": {"side": "client", "transaction": 7, "key": "\"order-1\"", "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": "fleet.alpha"}, "field": "mass", "operand": "9"}]}}
    - {"advance": 11000}
    - {"dropTransport": true}
    - {"advance": 12000}
    - {"advance": 13000}
    - {"advance": 20000}
    - {"advance": 30000}
    - {"advance": 40000}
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
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "server resumed none"
    - "server changeRequested 0 2 7 1 key order-1"
    - "server operation set Unit fleet.alpha mass 0 {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"9\"},\"version\":1}"
    - "server proposal fleet.alpha {\"value\":{\"entries\":[{\"key\":\"mass\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"9\"}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"alpha\"}}],\"name\":\"Composition\",\"type\":\"Record\"},\"version\":1} mass"
    - "client changeAnswered 0 7 applied -"
  client: {"state": "connected", "queuedSendBytes": 0}
```

---

## Test: The resume key and the received counts on the wire

The packets move by steps. With a resume window the welcome ends with the resume field 1 and the new session's 16-byte key. The reconnect attempt's hello has the security byte 3: after the token come the key and the client's received reliable and transfer counts, 8 bytes each, little endian. The resuming welcome ends with the field 2, the next key and the server's counts; the client's first data packet commits the resumption.

### Case description

```yaml
gesBlock: case
id: resume-wire
requires:
  optional: [network-encryption, network-resume, network-server-end]
networkApi:
  sources: ["wire schema :World as { tick: :Number integer between 0 and 65535 }\nwire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }\nwire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\n\nnetwork :Game as {\n  client sends Commands reliable\n  server sends :Blob reliable\n  server publishes :World latest at most every 50ms\n  server sends :Pack bulk\n}\n"]
  network: "Game"
  options: {"transport": "message", "resumeWindowMicroseconds": 10000000, "testKeySeed": 5}
  link: "none"
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000, "factorPercent": 200, "maxDelayMicroseconds": 8000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"send": {"side": "client", "route": 0, "payload": "01"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"send": {"side": "server", "route": 1, "payload": "0a"}}
    - {"transmit": "server"}
    - {"dropTransport": true}
    - {"advance": 1000}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e0166c53b960403735304a1a6879dd34d23b7d28acffa5b3c6dc56f93184d6c347b7742157d68bb79cfb58080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 030180800180800480808020010130e0d3f440cd75ae355087736974a7ba"
    - "client connected"
    - "client send queued"
    - "client packet 0502000001000000010101"
    - "server message 0 01"
    - "server send queued"
    - "server packet 050300000000000000000200000001010a"
    - "client reconnecting 1 1000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "client packet 014745534e0166c53b960403735304a1a6879dd34d23b7d28acffa5b3c6dc56f93184d6c347b7742157d68bb79cfb5808001808004808080200100030030e0d3f440cd75ae355087736974a7ba00000000000000000000000000000000"
    - "server connecting - previous 0"
    - "server packet 0301808001808004808080200102cb1ff0e2479be9fb8614cc6bcaf9320701000000000000000000000000000000"
    - "server packet 050200000200000001010a"
    - "client reconnected resumed none"
    - "client packet 05000000"
    - "server resumed none"
```
