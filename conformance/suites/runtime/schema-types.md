---
formatVersion: 1
suiteId: runtime.schema-types
title: Schema types in scripts
kind: scriptApi
level: scenario
categories: [conformance]
tags: [handles, schemas]
---

# Schema types in scripts

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the [schema types in scripts](../../../specs/Schemas.md#schema-types-in-scripts) at run time: as
parameter hints, casts and tests they behave as script records do. Each case declares its handle types in a `handles`
block ([Markdown format](../../../specs/Conformance/MarkdownFormat.md#handle-setup)).

---

## Test: a hint reached only through a field passes its Records

`:SensorContact` is reached only as a List element of `:Radar`, a field of `:Ship`. As a hint it passes a Record of
its type and turns another schema's Record or a Number into `nothing`.

### Case description

```yaml
gesBlock: case
id: hint
sources:
  - name: hint.ges
    program: main
handles:
  schemas: ["schema :SensorContact as { range: :Quantity(m) between 0m and 1000m step 1cm, hostile: :Boolean }\nschema :Radar as { contacts: :List(:SensorContact) max 8 }\nschema :Escort as { leader: @Ship, scout: @Ship(:ShipView), wingmen: :List(@Ship) max 4 }\nschema :Ship as { speed: :Number integer between 0 and 100, radar: :Radar, escorts: :Map(@Ship -> :Escort) max 2, fast: :Boolean computed by speed > 50 }\nprojection :ShipView of :Ship as { speed }\nschema :Lonely as { value: :Number integer between 0 and 9 }\nhandle @Ship of :Ship with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
on Seen(contact as :SensorContact) {
  if contact is :SensorContact { emit Out(value: contact.range as :Text) } else { emit Out(value: "nothing") }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| contact | Seen | completion | |
| radar | Seen | completion | |
| number | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  contact:
    input:
      args:
        - name: contact
          value: { type: ":SensorContact", entries: [{ key: range, value: { type: ":Quantity.binary64", value: "12.5", unit: ":meter" } }, { key: hostile, value: { type: ":Boolean", value: true } }] }
    local:
      - name: Out
        args:
          - name: value
            value: { type: ":Text", value: "12.5m" }
  radar:
    input:
      args:
        - name: contact
          value: { type: ":Radar", entries: [{ key: contacts, value: { type: ":List", items: [] } }] }
    local:
      - name: Out
        args:
          - name: value
            value: { type: ":Text", value: "nothing" }
  number:
    input:
      args:
        - name: contact
          value: { type: ":Number.int64", value: "3" }
    local:
      - name: Out
        args:
          - name: value
            value: { type: ":Text", value: "nothing" }
```

---

## Test: casts and tests work as for script records

`as` keeps a Record of the schema type and turns any other value into `nothing`; `is` tests the Record's type.

### Case description

```yaml
gesBlock: case
id: cast-and-test
sources:
  - name: cast-and-test.ges
    program: main
handles:
  schemas: ["schema :SensorContact as { range: :Quantity(m) between 0m and 1000m step 1cm, hostile: :Boolean }\nschema :Radar as { contacts: :List(:SensorContact) max 8 }\nschema :Escort as { leader: @Ship, scout: @Ship(:ShipView), wingmen: :List(@Ship) max 4 }\nschema :Ship as { speed: :Number integer between 0 and 100, radar: :Radar, escorts: :Map(@Ship -> :Escort) max 2, fast: :Boolean computed by speed > 50 }\nprojection :ShipView of :Ship as { speed }\nschema :Lonely as { value: :Number integer between 0 and 9 }\nhandle @Ship of :Ship with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
on Probe(value) {
  let contact be value as :SensorContact
  emit Out(value: value is :SensorContact)
  emit Out(value: contact is :SensorContact)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| contact | Probe | completion | |
| number | Probe | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  contact:
    input:
      args:
        - name: value
          value: { type: ":SensorContact", entries: [{ key: range, value: { type: ":Quantity.binary64", value: "12.5", unit: ":meter" } }, { key: hostile, value: { type: ":Boolean", value: true } }] }
    local:
      - name: Out
        args:
          - name: value
            value: { type: ":Boolean", value: true }
      - name: Out
        args:
          - name: value
            value: { type: ":Boolean", value: true }
  number:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "3" }
    local:
      - name: Out
        args:
          - name: value
            value: { type: ":Boolean", value: false }
      - name: Out
        args:
          - name: value
            value: { type: ":Boolean", value: false }
```

---

## Test: fields of every reached schema type are known

A computed field reads with its result type, a projection with its fields, a handle field as its handle type with
its identity members, and a schema type reached only as a Map value is known.

### Case description

```yaml
gesBlock: case
id: known-fields
sources:
  - name: known-fields.ges
    program: main
handles:
  schemas: ["schema :SensorContact as { range: :Quantity(m) between 0m and 1000m step 1cm, hostile: :Boolean }\nschema :Radar as { contacts: :List(:SensorContact) max 8 }\nschema :Escort as { leader: @Ship, scout: @Ship(:ShipView), wingmen: :List(@Ship) max 4 }\nschema :Ship as { speed: :Number integer between 0 and 100, radar: :Radar, escorts: :Map(@Ship -> :Escort) max 2, fast: :Boolean computed by speed > 50 }\nprojection :ShipView of :Ship as { speed }\nschema :Lonely as { value: :Number integer between 0 and 9 }\nhandle @Ship of :Ship with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
predicate fast(ship as :Ship) be ship.fast
predicate hostile(contact as :SensorContact) be contact.hostile
on Escorted(escort as :Escort) { emit Out(value: escort.scout.speed + escort.leader.@id) }
on Viewed(view as :ShipView) { if view is :ShipView { emit Out(value: view.speed) } }
on Probe(contact as :SensorContact) { emit Out(value: contact is hostile) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| probe | Probe | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  probe:
    input:
      args:
        - name: contact
          value: { type: ":SensorContact", entries: [{ key: range, value: { type: ":Quantity.binary64", value: "12.5", unit: ":meter" } }, { key: hostile, value: { type: ":Boolean", value: true } }] }
    local:
      - name: Out
        args:
          - name: value
            value: { type: ":Boolean", value: true }
```

---

## Test: an internal store counts a schema type field by its fields

A record of an internal store may have a field of a schema type. `[:entryBytes]` counts that field's fields as for a
script record: 8 for the Quantity, 1 for the Boolean and 4 + 5 for the full List. With 8 for the entry and 8 for the
Number id, one entry is 34 bytes.

### Case description

```yaml
gesBlock: case
id: store-entry-bytes
sources:
  - name: store-entry-bytes.ges
    program: main
handles:
  schemas: ["schema :Contact as { range: :Quantity(m) between 0m and 1000m step 1cm, hostile: :Boolean, marks: :List(:Boolean) max 5 }\nschema :Ship as { contact: :Contact }\nhandle @Ship of :Ship with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
record :Slot as { contact: :Contact }
handle @Slot of :Slot with id :Number integer between 0 and 9
on Go {
  emit Out(entry: @Slot[:entryBytes])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    input:
      args: []
    local:
      - name: Out
        args:
          - name: entry
            value: { type: ":Number.int64", value: "34" }
```
