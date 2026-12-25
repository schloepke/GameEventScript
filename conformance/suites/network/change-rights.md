---
formatVersion: 1
suiteId: network.change-rights
title: GES network rights to change
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network rights to change

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies which operations of a change request the owner lets through to its host
([rights to change](../../../specs/Network.md#rights-to-change)). Traces follow the [view suite](views.md); an operation
names its view with `projection`. Entry 1 belongs to user 7, 2 to user 8 and is shared, 3 to user 8, and 4 to user 7 and is
archived.

---

## Test: A projection grants the fields it shows

The party changes its own entry through `:Board`. An operation names the field of the state: `title`, which the view shows
as `label`, and `owner`, also when the new value takes the entry out of the view. The owner reports no request that writes
`secret`, which the view does not show, `look`, of which it takes only a part, or `label`, the view's
name of a field; each answer names its operation.

### Case description

```yaml
gesBlock: case
id: rights-shown-fields
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client where not archived visible where party.isAdmin\n    as :Board accepting changes from client where owner = party.user visible where shared or owner = party.user\n    as :Names\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\"uno\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "owner", "operand": "9"}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "secret", "operand": "\"x\""}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "look", "operand": ":Record(\"Look\", [icon: \"x\", tone: \"y\"])"}]}}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"advance": 16000}
    - {"change": {"side": "client", "transaction": 5, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "label", "operand": "\"x\""}]}}
    - {"advance": 17000}
    - {"advance": 18000}
    - {"advance": 19000}
    - {"advance": 20000}
    - {"change": {"side": "client", "transaction": 6, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "nick", "operand": "\"x\""}]}}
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
    - "server changeRequested 1 2 1 1"
    - "server operation set Flow(:Board) 1 title {\"value\":{\"type\":\"Text\",\"value\":\"uno\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"leaf\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"red\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"nick\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"uno\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} title"
    - "client changeAnswered 1 1 applied -"
    - "client change sent"
    - "server changeRequested 1 2 2 1"
    - "server operation set Flow(:Board) 1 owner {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"9\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"leaf\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"red\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"nick\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"9\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} owner"
    - "client changeAnswered 1 2 applied -"
    - "client change sent"
    - "client changeAnswered 1 3 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 1 4 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 1 5 noRight - issues 0:noRight"
    - "client change sent"
    - "server changeRequested 1 2 6 1"
    - "server operation set Flow(:Board) 1 nick {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"leaf\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"red\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} nick"
    - "client changeAnswered 1 6 applied -"
```

---

## Test: A projection grants no whole entry

Through a projection the party neither replaces, removes nor creates an entry, also not its own: each operation would
write fields the view does not show. Entry 5 does not exist.

### Case description

```yaml
gesBlock: case
id: rights-no-whole-entry
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client where not archived visible where party.isAdmin\n    as :Board accepting changes from client where owner = party.user visible where shared or owner = party.user\n    as :Names\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "operand": ":Record(\"Flow\", [title: \"uno\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "remove", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}}, {"verb": "removeAll", "type": "Flow", "projection": "Board"}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 5}, "operand": ":Record(\"Flow\", [title: \"five\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])"}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 5}, "path": "title", "operand": "\"five\""}]}}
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
    - "client changeAnswered 1 1 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 1 2 noRight - issues 0:noRight,1:noRight"
    - "client change sent"
    - "client changeAnswered 1 3 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 1 4 noRight - issues 0:noRight"
```

---

## Test: A refusal does not tell why

Entry 1 is the party's own. It sees entry 2 but may not change it, its rule hides entry 3, the view's `where` the archived
entry 4, and entry 5 does not exist. The owner rejects the whole request and names the four operations in the same way.

### Case description

```yaml
gesBlock: case
id: rights-hidden-entries
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client where not archived visible where party.isAdmin\n    as :Board accepting changes from client where owner = party.user visible where shared or owner = party.user\n    as :Names\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\"x\""}, {"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 2}, "path": "title", "operand": "\"x\""}, {"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 3}, "path": "title", "operand": "\"x\""}, {"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 4}, "path": "title", "operand": "\"x\""}, {"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 5}, "path": "title", "operand": "\"x\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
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
    - "server setParty"
    - "client change sent"
    - "client changeAnswered 1 1 noRight - issues 1:noRight,2:noRight,3:noRight,4:noRight"
```

---

## Test: The rights of several views do not add up

A request may name several views, and each operation needs the right through its own. `:Names` shows the title but accepts no
changes, and the full state belongs to the admin. Through the full state the admin changes `secret`, but no
archived entry, and nothing through `:Board`, whose rules ask for the user.

### Case description

```yaml
gesBlock: case
id: rights-one-view
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client where not archived visible where party.isAdmin\n    as :Board accepting changes from client where owner = party.user visible where shared or owner = party.user\n    as :Names\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\"x\""}, {"verb": "set", "type": "Flow", "projection": "Names", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\"x\""}, {"verb": "set", "type": "Flow", "projection": "Flow", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\"x\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"setParty": {"side": "server", "values": "isAdmin: true"}}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 3}, "path": "secret", "operand": "\"x\""}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 4}, "path": "archived", "operand": "false"}, {"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\"x\""}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 1}, "path": "secret", "operand": "\"x\""}]}}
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
    - "client changeAnswered 1 1 noRight - issues 1:noRight,2:noRight"
    - "server setParty"
    - "client change sent"
    - "server changeRequested 0 2 2 1"
    - "server operation set Flow 3 secret {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1}"
    - "server proposal 3 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"leaf\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"red\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"nick\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"8\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"three\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} secret"
    - "client changeAnswered 0 2 applied -"
    - "client change sent"
    - "client changeAnswered 0 3 noRight - issues 0:noRight,1:noRight"
```

---

## Test: A repeat of a known key keeps its answer

The admin archives entry 1, which takes away the right to change it. The repeat of the request with the same key receives
the first answer: the owner's host knows the key and proposes nothing again. The same change with another key or without one is
rejected.

### Case description

```yaml
gesBlock: case
id: rights-repeat
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client where not archived visible where party.isAdmin\n    as :Board accepting changes from client where owner = party.user visible where shared or owner = party.user\n    as :Names\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "isAdmin: true"}}
    - {"change": {"side": "client", "transaction": 1, "key": "\"archive-1\"", "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 1}, "path": "archived", "operand": "true"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 45}]}}
    - {"change": {"side": "client", "transaction": 2, "key": "\"archive-1\"", "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 1}, "path": "archived", "operand": "true"}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 3, "key": "\"archive-2\"", "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 1}, "path": "archived", "operand": "true"}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 1}, "path": "archived", "operand": "true"}]}}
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
    - "server changeRequested 0 2 1 1 key archive-1"
    - "server operation set Flow 1 archived {\"value\":{\"type\":\"Boolean\",\"value\":true},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"leaf\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"red\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"nick\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"one\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} archived"
    - "client changeAnswered 0 1 applied -"
    - "server storeChanged"
    - "client change sent"
    - "server changeRequested 0 2 2 1 key archive-1"
    - "server operation set Flow 1 archived {\"value\":{\"type\":\"Boolean\",\"value\":true},\"version\":1}"
    - "client changeAnswered 0 2 applied -"
    - "client change sent"
    - "client changeAnswered 0 3 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 0 4 noRight - issues 0:noRight"
```

---

## Test: Without a host every request is checked

The application answers the requests itself, so the connection knows no keys: the repeat is checked as any request and
rejected.

### Case description

```yaml
gesBlock: case
id: rights-repeat-without-host
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client where not archived visible where party.isAdmin\n    as :Board accepting changes from client where owner = party.user visible where shared or owner = party.user\n    as :Names\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "isAdmin: true"}}
    - {"change": {"side": "client", "transaction": 1, "key": "\"archive-1\"", "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 1}, "path": "archived", "operand": "true"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"answer": {"side": "server", "reason": "applied"}}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"storeChanged": {"side": "server", "type": "Flow", "set": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 45}]}}
    - {"change": {"side": "client", "transaction": 2, "key": "\"archive-1\"", "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 1}, "path": "archived", "operand": "true"}]}}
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
    - "server setParty"
    - "client change sent"
    - "server changeRequested 0 2 1 1 key archive-1"
    - "server operation set Flow 1 archived {\"value\":{\"type\":\"Boolean\",\"value\":true},\"version\":1}"
    - "server answer queued"
    - "client changeAnswered 0 1 applied -"
    - "server storeChanged"
    - "client change sent"
    - "client changeAnswered 0 2 noRight - issues 0:noRight"
```

---

## Test: A created entry must pass the rules

On a route without a block the rules are tested on the state a request gives an entry that does not exist yet. The party
creates an entry of its own, also when a later operation of the request makes it its own, and none of another owner. A
field of an entry that does not exist gives no valid state, which the host's checks reject.

### Case description

```yaml
gesBlock: case
id: rights-create
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow accepting changes from client where owner = party.user visible where shared or owner = party.user\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 5}, "operand": ":Record(\"Flow\", [title: \"five\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 6}, "operand": ":Record(\"Flow\", [title: \"six\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])"}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 6}, "operand": ":Record(\"Flow\", [title: \"six\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 6}, "path": "owner", "operand": "7"}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 6}, "operand": ":Record(\"Flow\", [title: \"six\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])"}, {"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 6}, "path": "owner", "operand": "8"}]}}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"advance": 16000}
    - {"change": {"side": "client", "transaction": 5, "operations": [{"verb": "set", "type": "Flow", "entry": {"type": "Flow", "id": 5}, "path": "title", "operand": "\"five\""}]}}
    - {"advance": 17000}
    - {"advance": 18000}
    - {"advance": 19000}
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
    - "server setParty"
    - "client change sent"
    - "server changeRequested 0 2 1 1"
    - "server operation set Flow 5 - {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"leaf\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"red\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"nick\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"five\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "server proposal 5 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"leaf\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"red\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"nick\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"five\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} -"
    - "client changeAnswered 0 1 applied -"
    - "client change sent"
    - "client changeAnswered 0 2 noRight - issues 0:noRight"
    - "client change sent"
    - "server changeRequested 0 2 3 2"
    - "server operation set Flow 6 - {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"leaf\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"red\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"nick\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"8\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"six\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1}"
    - "server operation set Flow 6 owner {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"},\"version\":1}"
    - "server proposal 6 {\"value\":{\"entries\":[{\"key\":\"archived\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"leaf\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"red\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"nick\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"classified\"}},{\"key\":\"shared\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"six\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} owner"
    - "client changeAnswered 0 3 applied -"
    - "client change sent"
    - "client changeAnswered 0 4 noRight - issues 0:noRight,1:noRight"
    - "client change sent"
    - "server changeRequested 0 2 5 1"
    - "server operation set Flow 5 title {\"value\":{\"type\":\"Text\",\"value\":\"five\"},\"version\":1}"
    - "client changeAnswered 0 5 fieldRule - issues 0:fieldRule"
```

---

## Test: Removing all entries needs the right to each

The party removes its own entry 1 but not all entries, because others are not its own. Once only entries of its own are left
it may remove them all.

### Case description

```yaml
gesBlock: case
id: rights-remove-all
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow accepting changes from client where owner = party.user visible where shared or owner = party.user\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "remove", "type": "Flow", "entry": {"type": "Flow", "id": 1}}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "removeAll", "type": "Flow"}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"storeChanged": {"side": "server", "type": "Flow", "remove": [{"id": 2}, {"id": 3}]}}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "removeAll", "type": "Flow"}]}}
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
    - "server changeRequested 0 2 1 1"
    - "server operation remove Flow 1 - {\"value\":{\"type\":\"Nothing\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"type\":\"Nothing\"},\"version\":1} -"
    - "client changeAnswered 0 1 applied -"
    - "client change sent"
    - "client changeAnswered 0 2 noRight - issues 0:noRight"
    - "server storeChanged"
    - "client change sent"
    - "server changeRequested 0 2 3 1"
    - "server operation removeAll Flow - - {\"value\":{\"type\":\"Nothing\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"type\":\"Nothing\"},\"version\":1} -"
    - "server proposal 4 {\"value\":{\"type\":\"Nothing\"},\"version\":1} -"
    - "client changeAnswered 0 3 applied -"
```

---

## Test: Entries the owner cannot list are not removed

The resolver cannot list its entries, so the owner cannot test the right to each and rejects `removeAll`.

### Case description

```yaml
gesBlock: case
id: rights-remove-all-unlisted
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow accepting changes from client where owner = party.user visible where shared or owner = party.user\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "decide": "host", "enumerable": false, "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "removeAll", "type": "Flow"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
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
    - "server setParty"
    - "client change sent"
    - "client changeAnswered 0 1 noRight - issues 0:noRight"
```

---

## Test: Stores without a resolver own nothing

The server binds no `@Flow`. A request on views that accept changes is answered `#notOwned`, and one that also names a view
that accepts none `#noRight` for that operation alone.

### Case description

```yaml
gesBlock: case
id: rights-not-owned
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client where not archived visible where party.isAdmin\n    as :Board accepting changes from client where owner = party.user visible where shared or owner = party.user\n    as :Names\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "secret", "operand": "\"x\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\"x\""}, {"verb": "set", "type": "Flow", "projection": "Names", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\"x\""}]}}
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
    - "client changeAnswered 1 1 notOwned -"
    - "client change sent"
    - "client changeAnswered 1 2 noRight - issues 1:noRight"
```

---

## Test: A view carries the answers of its requests

The request names `:Board`, and its answer arrives on the channel of that store. A compensation goes to the first view of the
type that accepts changes.

### Case description

```yaml
gesBlock: case
id: rights-compensation
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client where not archived visible where party.isAdmin\n    as :Board accepting changes from client where owner = party.user visible where shared or owner = party.user\n    as :Names\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\"uno\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"answer": {"side": "server", "reason": "refused", "detail": "later", "issues": [{"operation": 0, "detail": "title"}]}}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"compensate": {"side": "client", "transaction": 1, "type": "Flow"}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"compensationAnswer": {"side": "server", "reason": "notCompensable"}}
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
    - "server setParty"
    - "client change sent"
    - "server changeRequested 1 2 1 1"
    - "server operation set Flow(:Board) 1 title {\"value\":{\"type\":\"Text\",\"value\":\"uno\"},\"version\":1}"
    - "server answer queued"
    - "client changeAnswered 1 1 refused later issues 0:title"
    - "client compensation sent"
    - "server compensationRequested 0 2 1 Flow"
    - "server compensation answered"
    - "client compensationAnswered 0 1 notCompensable"
```

---

## Test: An owner answers that an entry is leased

An owner that finds the lease of another session in the way answers `#leased` with the operations concerned
([Leases](../../../specs/HostRuntime.md#lease-checks)), and the writer receives both. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: rights-leased
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client where not archived visible where party.isAdmin\n    as :Board accepting changes from client where owner = party.user visible where shared or owner = party.user\n    as :Names\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\"uno\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"answer": {"side": "server", "reason": "leased", "issues": [{"operation": 0, "detail": "leased"}]}}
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
    - "server setParty"
    - "client change sent"
    - "server changeRequested 1 2 1 1"
    - "server operation set Flow(:Board) 1 title {\"value\":{\"type\":\"Text\",\"value\":\"uno\"},\"version\":1}"
    - "server answer queued"
    - "client changeAnswered 1 1 leased - issues 0:leased"
```

---

## Test: An owner answers that its document would be too long

An owner whose commit writer could not print a document that the host could load again answers `#documentLimit`
([Store document limits](../../../specs/HostRuntime.md#store-document-limits)), and the writer receives it. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: rights-document-limit
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client where not archived visible where party.isAdmin\n    as :Board accepting changes from client where owner = party.user visible where shared or owner = party.user\n    as :Names\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\"uno\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"answer": {"side": "server", "reason": "documentLimit"}}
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
    - "server setParty"
    - "client change sent"
    - "server changeRequested 1 2 1 1"
    - "server operation set Flow(:Board) 1 title {\"value\":{\"type\":\"Text\",\"value\":\"uno\"},\"version\":1}"
    - "server answer queued"
    - "client changeAnswered 1 1 documentLimit -"
```

---

## Test: An answer carries no version and no state

The party subscribes to `:Board`, whose entries carry no revision. A request whose base no longer matches is answered
`#conflict` and one without the right `#noRight`: both frames hold the transaction id, the reason and the operation, and
neither a revision nor a state.

### Case description

```yaml
gesBlock: case
id: rights-answer-bytes
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Flow as { title: :Text max 16, secret: :Text max 16, nick: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean, shared: :Boolean, look: :Look }\nprojection :Board of :Flow as { label: title, nick, owner, icon: look.icon } where not archived\nprojection :Names of :Flow as { title }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party isAdmin: :Boolean\n  server sends :Note reliable\n  server owns @Flow {\n    as @Flow accepting changes from client where not archived visible where party.isAdmin\n    as :Board accepting changes from client where owner = party.user visible where shared or owner = party.user\n    as :Names\n  }\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"one\", secret: \"classified\", nick: \"nick\", owner: 7, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"two\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: true, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 42}, {"id": 3, "state": ":Record(\"Flow\", [title: \"three\", secret: \"classified\", nick: \"nick\", owner: 8, archived: false, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 43}, {"id": 4, "state": ":Record(\"Flow\", [title: \"four\", secret: \"classified\", nick: \"nick\", owner: 7, archived: true, shared: false, look: :Record(\"Look\", [icon: \"leaf\", tone: \"red\"])])", "revision": 44}]}}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"storeSubscribe": {"side": "client", "type": "Flow", "projection": "Board"}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "owner", "operand": "8", "base": "bytes:0900"}]}}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "secret", "operand": "\"x\""}, {"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 3}, "path": "title", "operand": "\"x\""}]}}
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
    - "client packet 014745534e01e8d54470b33f6d53011e18ffd98d4da9a08080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "server setParty"
    - "client storeSubscribe true"
    - "client packet 05020000030000000303090100"
    - "server packet 05030000000000000000030000006a6a030201020200a760e7508464ac156093b21b221e9b5a90108a5d06f6799fcb88452f21f19a1e000ee3cdad8cb8a58dad1d88ad2ccc0c0104020051c2b0293a7601db8499d015ae51347ab73f17557bc34d130e309f08ab747bad000e83eeee8db8a58dad2188ad2ccc0c0301000003030b0100"
    - "client store 1"
    - "client cacheAdded 1"
    - "client cacheAdded 2"
    - "client change sent"
    - "client packet 0503010000000000000003010000525205010001010001010202056f776e65723d7b2276616c7565223a7b2274797065223a224e756d626572222c22756e6974223a22222c2276616c7565223a2238227d2c2276657273696f6e223a317d02020900"
    - "server changeRequested 1 2 1 1"
    - "server operation set Flow(:Board) 1 owner {\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"8\"},\"version\":1} bytes:0900"
    - "server packet 05030100010001000000030200001818060108636f6e666c6963740000010008636f6e666c696374"
    - "client changeAnswered 1 1 conflict - issues 0:conflict"
    - "client change sent"
    - "client packet 0503020001000100000003020000830183010502000201000101020206736563726574317b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a2278227d2c2276657273696f6e223a317d00010001010602057469746c65317b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a2278227d2c2276657273696f6e223a317d00"
    - "server packet 05030200020003000000030300001f1f0602076e6f526967687400000200076e6f526967687401076e6f5269676874"
    - "client changeAnswered 1 2 noRight - issues 0:noRight,1:noRight"
```

---

## Test: A client that owns nothing refuses for its stores

The client owns both types and binds neither. It answers `#notOwned` for `@Unit`, which accepts changes, and names the
operation on `@Drone`, which accepts none, with `#noRight`.

### Case description

```yaml
gesBlock: case
id: rights-client-owner
networkApi:
  sources: ["schema :Body as { name: :Text max 16 }\nhandle @Drone of :Body with id :Number integer between 0 and 99\nhandle @Unit of :Body with id :Number integer between 0 and 99\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  server sends :Note reliable\n  client owns @Drone\n  client owns @Unit accepting changes from server\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"change": {"side": "server", "transaction": 1, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": 1}, "path": "name", "operand": "\"x\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "server", "transaction": 2, "operations": [{"verb": "set", "type": "Unit", "entry": {"type": "Unit", "id": 1}, "path": "name", "operand": "\"x\""}, {"verb": "set", "type": "Drone", "entry": {"type": "Drone", "id": 1}, "path": "name", "operand": "\"x\""}]}}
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
    - "server change sent"
    - "server changeAnswered 1 1 notOwned -"
    - "server change sent"
    - "server changeAnswered 1 2 noRight - issues 1:noRight"
```

---

## Test: A projection grants the places it shows

A path is granted when it is at or below a place the view takes from the state, through every projection between them,
always in the names of the state. `:Board` takes `icon` from inside `look`, so it grants `look.icon` but neither `look` nor
`look.tone`; `:Slim` narrows `:Board` and grants only what both show. Entry 2 has no `look`: writing its icon would create a
record without its tone, which is an ordinary broken rule.

> **Since: 0.7.0**

### Case description

```yaml
gesBlock: case
id: rights-nested-places
requires:
  optional: [network-store-views]
networkApi:
  sources: ["schema :Look as { icon: :Text max 8, tone: :Text max 8 }\nschema :Card as { bio: :Text max 8, nick: :Text max 8 }\nschema :Step as { name: :Text max 8, locked: :Boolean }\nschema :Flow as { title: :Text max 8, secret: :Text max 8, card: :Card, look: :Look optional, steps: :List(:Step) max 4 }\nprojection :Board of :Flow as { label: title, card, icon: look.icon, steps }\nprojection :Slim of :Board as { heading: label, words: card.bio, icon }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision\nwire schema :Note as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  server sends :Note reliable\n  server owns @Flow {\n    as :Board accepting changes from client\n    as :Slim accepting changes from client\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Flow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Flow\", [title: \"t\", secret: \"s\", card: :Record(\"Card\", [bio: \"b\", nick: \"n\"]), look: :Record(\"Look\", [icon: \"i\", tone: \"o\"]), steps: [:Record(\"Step\", [name: \"A\", locked: false])]])", "revision": 41}, {"id": 2, "state": ":Record(\"Flow\", [title: \"t\", secret: \"s\", card: :Record(\"Card\", [bio: \"b\", nick: \"n\"]), steps: [:Record(\"Step\", [name: \"A\", locked: false])]])", "revision": 42}]}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "card.bio", "operand": "\"x\""}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "card", "operand": ":Record(\"Card\", [bio: \"x\", nick: \"y\"])"}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "look.icon", "operand": "\"x\""}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "look", "operand": ":Record(\"Look\", [icon: \"x\", tone: \"y\"])"}]}}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"advance": 16000}
    - {"change": {"side": "client", "transaction": 5, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "look.tone", "operand": "\"x\""}]}}
    - {"advance": 17000}
    - {"advance": 18000}
    - {"advance": 19000}
    - {"advance": 20000}
    - {"change": {"side": "client", "transaction": 6, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "steps[1].name", "operand": "\"x\""}]}}
    - {"advance": 21000}
    - {"advance": 22000}
    - {"advance": 23000}
    - {"advance": 24000}
    - {"change": {"side": "client", "transaction": 7, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "steps[1]", "operand": ":Record(\"Step\", [name: \"x\", locked: true])"}]}}
    - {"advance": 25000}
    - {"advance": 26000}
    - {"advance": 27000}
    - {"advance": 28000}
    - {"change": {"side": "client", "transaction": 8, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 1}, "path": "secret", "operand": "\"x\""}]}}
    - {"advance": 29000}
    - {"advance": 30000}
    - {"advance": 31000}
    - {"advance": 32000}
    - {"change": {"side": "client", "transaction": 9, "operations": [{"verb": "set", "type": "Flow", "projection": "Slim", "entry": {"type": "Flow", "id": 1}, "path": "title", "operand": "\"x\""}]}}
    - {"advance": 33000}
    - {"advance": 34000}
    - {"advance": 35000}
    - {"advance": 36000}
    - {"change": {"side": "client", "transaction": 10, "operations": [{"verb": "set", "type": "Flow", "projection": "Slim", "entry": {"type": "Flow", "id": 1}, "path": "card.bio", "operand": "\"x\""}]}}
    - {"advance": 37000}
    - {"advance": 38000}
    - {"advance": 39000}
    - {"advance": 40000}
    - {"change": {"side": "client", "transaction": 11, "operations": [{"verb": "set", "type": "Flow", "projection": "Slim", "entry": {"type": "Flow", "id": 1}, "path": "card.nick", "operand": "\"x\""}]}}
    - {"advance": 41000}
    - {"advance": 42000}
    - {"advance": 43000}
    - {"advance": 44000}
    - {"change": {"side": "client", "transaction": 12, "operations": [{"verb": "set", "type": "Flow", "projection": "Slim", "entry": {"type": "Flow", "id": 1}, "path": "card", "operand": ":Record(\"Card\", [bio: \"x\", nick: \"y\"])"}]}}
    - {"advance": 45000}
    - {"advance": 46000}
    - {"advance": 47000}
    - {"advance": 48000}
    - {"change": {"side": "client", "transaction": 13, "operations": [{"verb": "set", "type": "Flow", "projection": "Slim", "entry": {"type": "Flow", "id": 1}, "path": "look.icon", "operand": "\"x\""}]}}
    - {"advance": 49000}
    - {"advance": 50000}
    - {"advance": 51000}
    - {"advance": 52000}
    - {"change": {"side": "client", "transaction": 14, "operations": [{"verb": "set", "type": "Flow", "projection": "Slim", "entry": {"type": "Flow", "id": 1}, "path": "look.tone", "operand": "\"x\""}]}}
    - {"advance": 53000}
    - {"advance": 54000}
    - {"advance": 55000}
    - {"advance": 56000}
    - {"change": {"side": "client", "transaction": 15, "operations": [{"verb": "set", "type": "Flow", "projection": "Slim", "entry": {"type": "Flow", "id": 1}, "path": "steps[1].name", "operand": "\"x\""}]}}
    - {"advance": 57000}
    - {"advance": 58000}
    - {"advance": 59000}
    - {"advance": 60000}
    - {"change": {"side": "client", "transaction": 16, "operations": [{"verb": "set", "type": "Flow", "projection": "Board", "entry": {"type": "Flow", "id": 2}, "path": "look.icon", "operand": "\"x\""}]}}
    - {"advance": 61000}
    - {"advance": 62000}
    - {"advance": 63000}
    - {"advance": 64000}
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
    - "server operation set Flow(:Board) 1 card.bio {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"n\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"i\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"o\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"s\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"A\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"t\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} card.bio"
    - "client changeAnswered 0 1 applied -"
    - "client change sent"
    - "server changeRequested 0 2 2 1"
    - "server operation set Flow(:Board) 1 card {\"value\":{\"entries\":[{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"y\"}}],\"name\":\"Card\",\"type\":\"Record\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"y\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"i\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"o\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"s\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"A\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"t\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} card"
    - "client changeAnswered 0 2 applied -"
    - "client change sent"
    - "server changeRequested 0 2 3 1"
    - "server operation set Flow(:Board) 1 look.icon {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"b\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"n\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"o\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"s\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"A\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"t\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} look.icon"
    - "client changeAnswered 0 3 applied -"
    - "client change sent"
    - "client changeAnswered 0 4 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 0 5 noRight - issues 0:noRight"
    - "client change sent"
    - "server changeRequested 0 2 6 1"
    - "server operation set Flow(:Board) 1 steps[1].name {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"b\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"n\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"i\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"o\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"s\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"t\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} steps[1].name"
    - "client changeAnswered 0 6 applied -"
    - "client change sent"
    - "server changeRequested 0 2 7 1"
    - "server operation set Flow(:Board) 1 steps[1] {\"value\":{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}}],\"name\":\"Step\",\"type\":\"Record\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"b\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"n\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"i\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"o\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"s\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":true}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"t\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} steps[1]"
    - "client changeAnswered 0 7 applied -"
    - "client change sent"
    - "client changeAnswered 0 8 noRight - issues 0:noRight"
    - "client change sent"
    - "server changeRequested 1 2 9 1"
    - "server operation set Flow(:Slim) 1 title {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"b\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"n\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"i\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"o\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"s\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"A\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} title"
    - "client changeAnswered 1 9 applied -"
    - "client change sent"
    - "server changeRequested 1 2 10 1"
    - "server operation set Flow(:Slim) 1 card.bio {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"n\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"i\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"o\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"s\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"A\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"t\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} card.bio"
    - "client changeAnswered 1 10 applied -"
    - "client change sent"
    - "client changeAnswered 1 11 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 1 12 noRight - issues 0:noRight"
    - "client change sent"
    - "server changeRequested 1 2 13 1"
    - "server operation set Flow(:Slim) 1 look.icon {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"card\",\"value\":{\"entries\":[{\"key\":\"bio\",\"value\":{\"type\":\"Text\",\"value\":\"b\"}},{\"key\":\"nick\",\"value\":{\"type\":\"Text\",\"value\":\"n\"}}],\"name\":\"Card\",\"type\":\"Record\"}},{\"key\":\"look\",\"value\":{\"entries\":[{\"key\":\"icon\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":\"tone\",\"value\":{\"type\":\"Text\",\"value\":\"o\"}}],\"name\":\"Look\",\"type\":\"Record\"}},{\"key\":\"secret\",\"value\":{\"type\":\"Text\",\"value\":\"s\"}},{\"key\":\"steps\",\"value\":{\"items\":[{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"A\"}}],\"name\":\"Step\",\"type\":\"Record\"}],\"type\":\"List\"}},{\"key\":\"title\",\"value\":{\"type\":\"Text\",\"value\":\"t\"}}],\"name\":\"Flow\",\"type\":\"Record\"},\"version\":1} look.icon"
    - "client changeAnswered 1 13 applied -"
    - "client change sent"
    - "client changeAnswered 1 14 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 1 15 noRight - issues 0:noRight"
    - "client change sent"
    - "server changeRequested 0 2 16 1"
    - "server operation set Flow(:Board) 2 look.icon {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1}"
    - "client changeAnswered 0 16 fieldRule - issues 0:fieldRule"
```
