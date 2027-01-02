---
formatVersion: 1
suiteId: api.stores
title: GES stores
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, documents, handles]
---

# GES stores

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies reading [stores](../../../specs/Documents.md#stores): store files with modules and imports,
references and pins, the entries with their handles, states and origins, and every error with its position. Each case
reads its stores in order from one file table; a later store depends on every earlier one. A store reads one `type` or
several `types` together, from named roots or, [from sources](../../../specs/Documents.md#reading-from-handles), root handles with the paths of their root
files: the table's root is then the root handle's id, and a file answers with its own `version`, else the root handle's,
else `latest`. The expectation holds the entries of the last read, of each of its types in requested order, with the
`sources` of its last type, the errors of the first store that fails, or the `failure` code of a handle read. With
`print`, it may hold only the store document the stores of the last read [print as](../../../specs/Documents.md#creating-and-printing-stores)
without a host; `create` instead lists stores created from handles and states, which print in the given order, or fail
with `printFailure`.

---

## Test: the entries of a store with modules, imports, references and pins

A store reads its root entries, module blocks, a root import whose modules join and an entry import; references read as handles of the named entries, `~` pins them with the content hash, and the entries come sorted by id with their origin and the schema defaults applied.

### Case description

```yaml
gesBlock: case
id: store-entries
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: ":Store(@Hull)\nlight: [name: 'Light', armor: 20]\nheavy: [name: 'Heavy', armor: 80]\n"
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\n// Units of the first campaign.\nimport 'drones/all.gesd'\n\nscout: [name: 'Scout', hull: @Hull:light~, escort: @drone.gnabblo]\nmodule drone {\n  gnabblo: [name: 'Gnabblo', hull: @Hull:heavy~, escort: @scout, cost: 40]\n}\n"
      - root: "content"
        path: "drones/all.gesd"
        text: ":Store(@Unit)\nmodule drone {\n  brakk: import 'brakk.gesd'\n}\nmodule drone.heavy { tank: [name: 'Tank', leader: @drone.brakk~] }\n"
      - root: "content"
        path: "drones/brakk.gesd"
        text: ":Schema(:Composition)\nname: 'Brakk', hull: @Hull:light~, leader: @gnabblo~\n"
    stores:
      - type: "Hull"
        roots:
          - name: "content"
            path: "hulls.gesd"
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "drone.brakk"
        handle: "@Unit:drone.brakk~822b0b62a64a6eea8343fe03ff814525c0114289d95acae21075f4913af48bf1"
        origin:
          root: "content"
          path: "drones/all.gesd"
          line: 3
          column: 3
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "hull"
              value:
                type: ":Handle"
                value: "@Hull:light~ceb617dc154ff63867314365e0b1b213314376f154fccf932aac68e3a3096966"
            - key: "leader"
              value:
                type: ":Handle"
                value: "@Unit:drone.gnabblo~ffa73fcc3130e3a7abb6c1f80cf81fa3f28e8deb43907642871c037126a168ff"
            - key: "name"
              value:
                type: ":Text"
                value: "Brakk"
      - id: "drone.gnabblo"
        handle: "@Unit:drone.gnabblo~ffa73fcc3130e3a7abb6c1f80cf81fa3f28e8deb43907642871c037126a168ff"
        origin:
          root: "content"
          path: "units.gesd"
          line: 7
          column: 3
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "40"
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:scout"
            - key: "hull"
              value:
                type: ":Handle"
                value: "@Hull:heavy~32d3077cc8c29cd23f92b29e7152a189118eb86d22d6efad853e4484c6d79a95"
            - key: "name"
              value:
                type: ":Text"
                value: "Gnabblo"
      - id: "drone.heavy.tank"
        handle: "@Unit:drone.heavy.tank~98c7cf9b2b47cf0cb4473075571ecd9ecc07802d033b4e10dc8f24a3e1a8bc2d"
        origin:
          root: "content"
          path: "drones/all.gesd"
          line: 5
          column: 22
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "leader"
              value:
                type: ":Handle"
                value: "@Unit:drone.brakk~822b0b62a64a6eea8343fe03ff814525c0114289d95acae21075f4913af48bf1"
            - key: "name"
              value:
                type: ":Text"
                value: "Tank"
      - id: "scout"
        handle: "@Unit:scout~1bd852797dd66750007be01e50904c63a8b5d6787d9a99081feef06e58cf7e0f"
        origin:
          root: "content"
          path: "units.gesd"
          line: 5
          column: 1
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:drone.gnabblo"
            - key: "hull"
              value:
                type: ":Handle"
                value: "@Hull:light~ceb617dc154ff63867314365e0b1b213314376f154fccf932aac68e3a3096966"
            - key: "name"
              value:
                type: ":Text"
                value: "Scout"
```

---

## Test: a one-segment reference names the own module or the root

Inside a module `@b` names the entry of that module and `@s` a root entry the module lacks, at the root `@s` names a root entry; a reference as a Map key reads as the handle without a version, and a handle of a type without a store is not checked.

### Case description

```yaml
gesBlock: case
id: store-references-in-module
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nr: [name: 'Root R', escort: @s, tag: @Tag:anything]\ns: [name: 'Root S']\nmodule m {\n  a: [name: 'M A', escort: @b, rivals: [@a: 1, @Unit:s: 2]]\n  b: [name: 'M B', escort: @s]\n}\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "m.a"
        handle: "@Unit:m.a~64009cbcda53278c1372c82c920919b23cefd2f53bbee6ae76df7b20de7a8c2b"
        origin:
          root: "content"
          path: "units.gesd"
          line: 5
          column: 3
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:m.b"
            - key: "name"
              value:
                type: ":Text"
                value: "M A"
            - key: "rivals"
              value:
                type: ":Map"
                entries:
                  - handle: "@Unit:m.a"
                    value:
                      type: ":Number.int64"
                      value: "1"
                  - handle: "@Unit:s"
                    value:
                      type: ":Number.int64"
                      value: "2"
      - id: "m.b"
        handle: "@Unit:m.b~7c20d416621df5a3c33e76fafe8722df44b6cf3a568975a417b4adcffdd740ef"
        origin:
          root: "content"
          path: "units.gesd"
          line: 6
          column: 3
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:s"
            - key: "name"
              value:
                type: ":Text"
                value: "M B"
      - id: "r"
        handle: "@Unit:r~e2ebe64ba7bf0296431a8b88d945b87cb6ed5e84997e20b60fe92e362f7cabf0"
        origin:
          root: "content"
          path: "units.gesd"
          line: 2
          column: 1
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:s"
            - key: "name"
              value:
                type: ":Text"
                value: "Root R"
            - key: "tag"
              value:
                type: ":Handle"
                value: "@Tag:anything"
      - id: "s"
        handle: "@Unit:s~b00360ffa244e3978ffbcca04e28960f1a777e53335eda6ed6694f7a16f54fa4"
        origin:
          root: "content"
          path: "units.gesd"
          line: 3
          column: 1
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "name"
              value:
                type: ":Text"
                value: "Root S"
```

---

## Test: unpinned references may form a cycle

Two entries that refer to each other without `~` read, because the game resolves them.

### Case description

```yaml
gesBlock: case
id: store-unpinned-cycle
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\na: [name: 'A', escort: @b]\nb: [name: 'B', escort: @a]\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "a"
        handle: "@Unit:a~9cee5ba9c1de05699fad9ea5501fd79eee27838aeb241603e1d24b5e995ca2d0"
        origin:
          root: "content"
          path: "units.gesd"
          line: 2
          column: 1
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:b"
            - key: "name"
              value:
                type: ":Text"
                value: "A"
      - id: "b"
        handle: "@Unit:b~69bef3123bb981e7904e51f03781750fb4a09dff73ca94fc90d4ed673b7a50d8"
        origin:
          root: "content"
          path: "units.gesd"
          line: 3
          column: 1
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:a"
            - key: "name"
              value:
                type: ":Text"
                value: "B"
```

---

## Test: several roots, and a file reached twice contributes once

Roots read in the given order; a file imported again on another path adds no entries a second time, and origins name the root of their file.

### Case description

```yaml
gesBlock: case
id: store-roots-and-shared-file
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "base"
        path: "units.gesd"
        text: ":Store(@Unit)\nimport 'shared.gesd'\nimport 'more.gesd'\nscout: [name: 'Scout']\n"
      - root: "base"
        path: "more.gesd"
        text: ":Store(@Unit)\nimport '/shared.gesd'\nmodule extra { one: [name: 'One'] }\n"
      - root: "base"
        path: "shared.gesd"
        text: ":Store(@Unit)\nshared: [name: 'Shared']\n"
      - root: "mod"
        path: "mod.gesd"
        text: ":Store(@Unit)\nmodule mod { }\nmodule mod { two: [name: 'Two', escort: @scout] }\n"
    stores:
      - type: "Unit"
        roots:
          - name: "base"
            path: "units.gesd"
          - name: "mod"
            path: "mod.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "extra.one"
        handle: "@Unit:extra.one~e2f981aa05f671c1e19db3039dcf4839dfd7e28e10d614e05019a7f885f6c334"
        origin:
          root: "base"
          path: "more.gesd"
          line: 3
          column: 16
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "name"
              value:
                type: ":Text"
                value: "One"
      - id: "mod.two"
        handle: "@Unit:mod.two~1ed894930b4137e0564132431a31a4261ae73522b560b42e428c284d0c2f43c5"
        origin:
          root: "mod"
          path: "mod.gesd"
          line: 3
          column: 14
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:scout"
            - key: "name"
              value:
                type: ":Text"
                value: "Two"
      - id: "scout"
        handle: "@Unit:scout~57e7785f280886f1de095e4178244d517c5d7606b9e07af7dc11e69c379de34f"
        origin:
          root: "base"
          path: "units.gesd"
          line: 4
          column: 1
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "name"
              value:
                type: ":Text"
                value: "Scout"
      - id: "shared"
        handle: "@Unit:shared~2078cc7e4422558837c44d5e4caec3dc63ca407d24a9bc39bea83ac2d089c365"
        origin:
          root: "base"
          path: "shared.gesd"
          line: 2
          column: 1
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "name"
              value:
                type: ":Text"
                value: "Shared"
```

---

## Test: a state document read alone names entries of the stores read

A state document of a handle type, read alone against stores, reads its references as handles of their entries: a reference with dots, in a field or as a union alternative of a List element, names the complete id in the own type's store, a one-segment reference a root entry, and a reference to another type is pinned with its content hash.

### Case description

```yaml
gesBlock: case
id: store-state-document
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, parts: :List(composition: @Unit | part: :Part) max 8 optional }\nschema :Part as { use: @Unit, mount: :Tag max 16 optional, parts: :List(composition: @Unit | part: :Part) max 8 depth 2 optional }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: ":Store(@Hull)\nlight: [name: 'Light', armor: 20]\nheavy: [name: 'Heavy', armor: 80]\n"
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nscout: [name: 'Scout']\nmodule chassis.rover {\n  basic: [name: 'Rover']\n}\nmodule drive.wheeled {\n  basic: [name: 'Wheels']\n}\n"
    stores:
      - type: "Hull"
        roots:
          - name: "content"
            path: "hulls.gesd"
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
    state:
      type: "Unit"
      text: ":Schema(:Composition)\nname: 'Rusher'\nhull: @light~\nparts: [\n  [use: @chassis.rover.basic, mount: #front, parts: [@drive.wheeled.basic, [use: @scout]]]\n]\n"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    state:
      type: ":Composition"
      entries:
        - key: "hull"
          value:
            type: ":Handle"
            value: "@Hull:light~ceb617dc154ff63867314365e0b1b213314376f154fccf932aac68e3a3096966"
        - key: "name"
          value:
            type: ":Text"
            value: "Rusher"
        - key: "parts"
          value:
            type: ":List"
            items:
              - type: ":Part"
                entries:
                  - key: "mount"
                    value:
                      type: ":Tag"
                      value: "front"
                  - key: "parts"
                    value:
                      type: ":List"
                      items:
                        - type: ":Handle"
                          value: "@Unit:drive.wheeled.basic"
                        - type: ":Part"
                          entries:
                            - key: "use"
                              value:
                                type: ":Handle"
                                value: "@Unit:scout"
                  - key: "use"
                    value:
                      type: ":Handle"
                      value: "@Unit:chassis.rover.basic"
```

---

## Test: the references of a state document read alone must name entries

A reference to an entry that the store of its type lacks is store.unknownReference with a suggestion, as is a pinned complete handle; a reference to a type without a store read is store.unknownReference too. Errors carry no root or path and come in reading order.

### Case description

```yaml
gesBlock: case
id: store-state-document-errors
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, parts: :List(composition: @Unit | part: :Part) max 8 optional }\nschema :Part as { use: @Unit, mount: :Tag max 16 optional, parts: :List(composition: @Unit | part: :Part) max 8 depth 2 optional }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nscout: [name: 'Scout']\nmodule chassis.rover {\n  basic: [name: 'Rover']\n}\nmodule drive.wheeled {\n  basic: [name: 'Wheels']\n}\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
    state:
      type: "Unit"
      text: ":Schema(:Composition)\nname: 'Broken'\nhull: @light~\nparts: [@drive.wheeled.basik, [use: @scouts], @scout, @Unit:rover~]\n"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.unknownReference"
        location:
          root: ""
          path: ""
          line: 3
          column: 7
      - code: "store.unknownReference"
        location:
          root: ""
          path: ""
          line: 4
          column: 9
        suggestion: "drive.wheeled.basic"
      - code: "store.unknownReference"
        location:
          root: ""
          path: ""
          line: 4
          column: 37
        suggestion: "scout"
      - code: "store.unknownReference"
        location:
          root: ""
          path: ""
          line: 4
          column: 55
```

---

## Test: a state document read alone names its type's state in its header

A document whose header names another schema than the type's state is store.importType, without a position.

### Case description

```yaml
gesBlock: case
id: store-state-document-header
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, parts: :List(composition: @Unit | part: :Part) max 8 optional }\nschema :Part as { use: @Unit, mount: :Tag max 16 optional, parts: :List(composition: @Unit | part: :Part) max 8 depth 2 optional }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: ":Store(@Hull)\nlight: [name: 'Light', armor: 20]\nheavy: [name: 'Heavy', armor: 80]\n"
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nscout: [name: 'Scout']\nmodule chassis.rover {\n  basic: [name: 'Rover']\n}\nmodule drive.wheeled {\n  basic: [name: 'Wheels']\n}\n"
    stores:
      - type: "Hull"
        roots:
          - name: "content"
            path: "hulls.gesd"
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
    state:
      type: "Unit"
      text: ":Schema(:Hull)\nname: 'Light', armor: 20\n"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.importType"
        location:
          root: ""
          path: ""
```

---

## Test: a store without entries

A store file with only its header reads to a store without entries.

### Case description

```yaml
gesBlock: case
id: store-empty
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: "// nothing yet\n:Store(@Unit)\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries: []
```

---

## Test: import errors are all reported at their paths

A missing root has no line, a missing import, an import above the root, an import cycle and imports of the wrong kind and type are each reported at the import path, in reading order.

### Case description

```yaml
gesBlock: case
id: store-import-errors
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: ":Store(@Hull)\nlight: [name: 'Light', armor: 20]\nheavy: [name: 'Heavy', armor: 80]\n"
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nimport 'missing.gesd'\nimport '../outside.gesd'\nimport 'loop.gesd'\nimport 'state.gesd'\nimport 'hulls.gesd'\nmodule m { a: import 'units.gesd', b: import 'hull-state.gesd' }\n"
      - root: "content"
        path: "loop.gesd"
        text: ":Store(@Unit)\nimport 'units.gesd'\n"
      - root: "content"
        path: "state.gesd"
        text: ":Schema(:Composition)\nname: 'State'\n"
      - root: "content"
        path: "hull-state.gesd"
        text: ":Schema(:Hull)\nname: 'H', armor: 1\n"
    stores:
      - type: "Hull"
        roots:
          - name: "content"
            path: "hulls.gesd"
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
          - name: "other"
            path: "none.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.importMissing"
        location:
          root: "content"
          path: "units.gesd"
          line: 2
          column: 8
      - code: "store.importOutsideRoot"
        location:
          root: "content"
          path: "units.gesd"
          line: 3
          column: 8
      - code: "store.importKind"
        location:
          root: "content"
          path: "units.gesd"
          line: 5
          column: 8
      - code: "store.importType"
        location:
          root: "content"
          path: "units.gesd"
          line: 6
          column: 8
      - code: "store.importKind"
        location:
          root: "content"
          path: "units.gesd"
          line: 7
          column: 22
      - code: "store.importType"
        location:
          root: "content"
          path: "units.gesd"
          line: 7
          column: 46
      - code: "store.importCycle"
        location:
          root: "content"
          path: "loop.gesd"
          line: 2
          column: 8
      - code: "store.importMissing"
        location:
          root: "other"
          path: "none.gesd"
```

---

## Test: several types in one store file

A store file of several types holds one section per type; several sections of one type add up, and a section may import a file of its type. A complete handle names an entry of another type read in the same read, pins included.

### Case description

```yaml
gesBlock: case
id: store-several-types
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "all.gesd"
        text: ":Store(@Hull, @Unit)\n@Hull {\n  light: [name: 'Light', armor: 20]\n  import 'hulls/heavy.gesd'\n}\n@Unit {\n  scout: [name: 'Scout', hull: @Hull:light~]\n  module drone { gnabblo: [name: 'Gnabblo', hull: @Hull:heavy~, escort: @scout] }\n}\n@Hull { medium: [name: 'Medium', armor: 50] }\n"
      - root: "content"
        path: "hulls/heavy.gesd"
        text: ":Store(@Hull)\nheavy: [name: 'Heavy', armor: 80]\n"
    stores:
      - types: ["Hull", "Unit"]
        roots:
          - name: "content"
            path: "all.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "heavy"
        handle: "@Hull:heavy~32d3077cc8c29cd23f92b29e7152a189118eb86d22d6efad853e4484c6d79a95"
        origin:
          root: "content"
          path: "hulls/heavy.gesd"
          line: 2
          column: 1
        value:
          type: ":Hull"
          entries:
            - key: "armor"
              value:
                type: ":Number.int64"
                value: "80"
            - key: "name"
              value:
                type: ":Text"
                value: "Heavy"
      - id: "light"
        handle: "@Hull:light~ceb617dc154ff63867314365e0b1b213314376f154fccf932aac68e3a3096966"
        origin:
          root: "content"
          path: "all.gesd"
          line: 3
          column: 3
        value:
          type: ":Hull"
          entries:
            - key: "armor"
              value:
                type: ":Number.int64"
                value: "20"
            - key: "name"
              value:
                type: ":Text"
                value: "Light"
      - id: "medium"
        handle: "@Hull:medium~5757fda233656adf6178f95f1fda97b974fb4d4cd7c977584e7dfcc397b9b544"
        origin:
          root: "content"
          path: "all.gesd"
          line: 10
          column: 9
        value:
          type: ":Hull"
          entries:
            - key: "armor"
              value:
                type: ":Number.int64"
                value: "50"
            - key: "name"
              value:
                type: ":Text"
                value: "Medium"
      - id: "drone.gnabblo"
        handle: "@Unit:drone.gnabblo~b215b15cf644eeaf848eeaee99d0e7cd5a8e6e617db12ec482221378676712aa"
        origin:
          root: "content"
          path: "all.gesd"
          line: 8
          column: 18
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:scout"
            - key: "hull"
              value:
                type: ":Handle"
                value: "@Hull:heavy~32d3077cc8c29cd23f92b29e7152a189118eb86d22d6efad853e4484c6d79a95"
            - key: "name"
              value:
                type: ":Text"
                value: "Gnabblo"
      - id: "scout"
        handle: "@Unit:scout~aa143fe749cd290cd239ef7ae5b19f9eefbfca7c40bb118f987d7afd6b766e88"
        origin:
          root: "content"
          path: "all.gesd"
          line: 7
          column: 3
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "hull"
              value:
                type: ":Handle"
                value: "@Hull:light~ceb617dc154ff63867314365e0b1b213314376f154fccf932aac68e3a3096966"
            - key: "name"
              value:
                type: ":Text"
                value: "Scout"
```

---

## Test: reading some of the types of a store file

Reading a subset parses every section and drops those of the other types; their imports are not fetched and their entries are not checked. A root import of a file of several types needs the imported types within the importer's header.

### Case description

```yaml
gesBlock: case
id: store-type-subset
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "all.gesd"
        text: ":Store(@Hull, @Unit)\nimport 'tags.gesd'\n@Hull {\n  import 'missing.gesd'\n  light: [name: 'Light', armor: 999]\n}\n@Unit { scout: [name: 'Scout'] }\n"
      - root: "content"
        path: "tags.gesd"
        text: ":Store(@Unit, @Hull)\n@Unit { drone: [name: 'Drone', escort: @scout] }\n@Hull { heavy: [name: 'Heavy', armor: 1000] }\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "all.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "drone"
        handle: "@Unit:drone~c12bf4c73536ca84e944c37919283fef2d23c05af2bc5f5694cca47a1d4b5cbc"
        origin:
          root: "content"
          path: "tags.gesd"
          line: 2
          column: 9
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:scout"
            - key: "name"
              value:
                type: ":Text"
                value: "Drone"
      - id: "scout"
        handle: "@Unit:scout~57e7785f280886f1de095e4178244d517c5d7606b9e07af7dc11e69c379de34f"
        origin:
          root: "content"
          path: "all.gesd"
          line: 7
          column: 9
        value:
          type: ":Composition"
          entries:
            - key: "cost"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "name"
              value:
                type: ":Text"
                value: "Scout"
```

---

## Test: sections and imports must match the header

A section of a type the header does not name is reported at the section, once per file. A section's import needs its type in the imported header; a root import needs the imported header within the importer's.

### Case description

```yaml
gesBlock: case
id: store-section-types
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "all.gesd"
        text: ":Store(@Hull, @Unit)\nimport 'wide.gesd'\n@Hull { import 'units.gesd' }\n@Tag { red: [label: 'Red'] }\n@Unit { scout: [name: 'Scout'] }\n"
      - root: "content"
        path: "wide.gesd"
        text: ":Store(@Unit, @Tag)\n"
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\n"
    stores:
      - types: ["Hull", "Unit"]
        roots:
          - name: "content"
            path: "all.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.importType"
        location:
          root: "content"
          path: "all.gesd"
          line: 2
          column: 8
      - code: "store.importType"
        location:
          root: "content"
          path: "all.gesd"
          line: 3
          column: 16
      - code: "store.sectionType"
        location:
          root: "content"
          path: "all.gesd"
          line: 4
          column: 1
```

---

## Test: a requested type that no root file names

Once every root file was read, each requested type that no root file's header names is reported at the header of the first root file.

### Case description

```yaml
gesBlock: case
id: store-type-not-in-header
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: "\n:Store(@Hull)\nlight: [name: 'Light', armor: 20]\n"
    stores:
      - types: ["Hull", "Unit", "Tag"]
        roots:
          - name: "content"
            path: "hulls.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.typeNotInHeader"
        location:
          root: "content"
          path: "hulls.gesd"
          line: 2
          column: 1
      - code: "store.typeNotInHeader"
        location:
          root: "content"
          path: "hulls.gesd"
          line: 2
          column: 1
```

---

## Test: the items a file of several types holds

A file of several types holds sections and root imports only; an entry or a module at its root is a reading error.

### Case description

```yaml
gesBlock: case
id: store-several-types-root-items
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "a"
        path: "entry.gesd"
        text: ":Store(@Hull, @Unit)\nlight: [name: 'Light', armor: 20]\n"
      - root: "b"
        path: "module.gesd"
        text: ":Store(@Hull, @Unit)\nmodule drone { }\n"
      - root: "c"
        path: "nested.gesd"
        text: ":Store(@Hull, @Unit)\n@Hull { @Unit { } }\n"
    stores:
      - types: ["Hull", "Unit"]
        roots:
          - name: "a"
            path: "entry.gesd"
          - name: "b"
            path: "module.gesd"
          - name: "c"
            path: "nested.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "document.unexpectedToken"
        location:
          root: "a"
          path: "entry.gesd"
          line: 2
          column: 1
      - code: "document.unexpectedModule"
        location:
          root: "b"
          path: "module.gesd"
          line: 2
          column: 1
      - code: "document.unexpectedToken"
        location:
          root: "c"
          path: "nested.gesd"
          line: 2
          column: 9
```

---

## Test: a root file must be a store of the read type

A root file that is a state document is `store.importKind` at its start, a store of another type `store.importType` at its header.

### Case description

```yaml
gesBlock: case
id: store-root-kind-and-type
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "a"
        path: "state.gesd"
        text: "\n:Schema(:Composition)\nname: 'State'\n"
      - root: "b"
        path: "hulls.gesd"
        text: "// hulls\n:Store(@Hull)\n"
    stores:
      - type: "Unit"
        roots:
          - name: "a"
            path: "state.gesd"
          - name: "b"
            path: "hulls.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.importKind"
        location:
          root: "a"
          path: "state.gesd"
          line: 2
          column: 1
      - code: "store.importType"
        location:
          root: "b"
          path: "hulls.gesd"
          line: 2
          column: 1
```

---

## Test: the files of a store report all their reading errors beside those of the later steps

Each file reports its document errors with document codes, and the entries that could be read are checked for their ids all the same.

### Case description

```yaml
gesBlock: case
id: store-reading-errors
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nimport 'bad.gesd'\nimport 'bad2.gesd'\nscout: [name: 'Scout', escort: @nowhere]\n"
      - root: "content"
        path: "bad.gesd"
        text: ":Store(@Unit)\nscout: [name: 'Again'] module\nother: [name: 1 2]\n"
      - root: "content"
        path: "bad2.gesd"
        text: ":Store(@Unit)\nmodule m {\n  import 'x.gesd'\n}\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "store.duplicateId", "location": {"root": "content", "path": "units.gesd", "line": 4, "column": 1}, "other": {"root": "content", "path": "bad.gesd", "line": 2, "column": 1}}, {"code": "document.unexpectedToken", "location": {"root": "content", "path": "bad.gesd", "line": 2, "column": 24}}, {"code": "document.unexpectedToken", "location": {"root": "content", "path": "bad.gesd", "line": 3, "column": 17}}, {"code": "document.unexpectedToken", "location": {"root": "content", "path": "bad2.gesd", "line": 3, "column": 3}}]}}
```

---

## Test: ids that are too long or repeat

An id longer than the id max is `store.invalidId` at its key; a repeated id is `store.duplicateId` at the later key and names the first. The entry check runs in the same pass for the entries the id check keeps, so the unknown reference of the first `scout` is reported beside them, in file and position order.

### Case description

```yaml
gesBlock: case
id: store-id-errors
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nscout: [name: 'Scout', escort: @nowhere]\nmodule drone.long { name-x: [name: 'Long'] }\nmodule a { b: [name: 'AB'] }\n"
      - root: "content2"
        path: "units2.gesd"
        text: ":Store(@Unit)\nmodule a {\n  b: [name: 'Again']\n}\nscout: [name: 'Twice']\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
          - name: "content2"
            path: "units2.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.unknownReference"
        location:
          root: "content"
          path: "units.gesd"
          line: 2
          column: 32
      - code: "store.invalidId"
        location:
          root: "content"
          path: "units.gesd"
          line: 3
          column: 21
      - code: "store.duplicateId"
        location:
          root: "content2"
          path: "units2.gesd"
          line: 3
          column: 3
        other:
          root: "content"
          path: "units.gesd"
          line: 4
          column: 12
      - code: "store.duplicateId"
        location:
          root: "content2"
          path: "units2.gesd"
          line: 5
          column: 1
        other:
          root: "content"
          path: "units.gesd"
          line: 2
          column: 1
```

---

## Test: id and schema errors in one pass

A schema error of an entry that the id check keeps is reported beside a repeated id; the entry with the repeated id is not checked against the schema.

### Case description

```yaml
gesBlock: case
id: store-id-and-schema-errors
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nscout: [name: 'Scout']\nscout: [name: 'Twice', cost: 5000]\nheavy: [name: 'Heavy', cost: 5000]\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.duplicateId"
        location:
          root: "content"
          path: "units.gesd"
          line: 3
          column: 1
        other:
          root: "content"
          path: "units.gesd"
          line: 2
          column: 1
      - code: "document.outOfRange"
        location:
          root: "content"
          path: "units.gesd"
          line: 4
          column: 30
        fieldPath: "cost"
```

---

## Test: unknown references carry a suggestion

An unknown reference suggests the first id whose last segment equals the written one, else the closest id within an edit distance of 3, else nothing; a pinned handle of a type with a store is checked as well, while an unpinned complete handle may name a missing entry, as `@Unit:scot` does.

### Case description

```yaml
gesBlock: case
id: store-unknown-references
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: ":Store(@Hull)\nlight: [name: 'Light', armor: 20]\nheavy: [name: 'Heavy', armor: 80]\n"
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nscout: [name: 'Scout', hull: @Hull:hevy~, escort: @scuot]\nmodule drone {\n  gnabblo: [name: 'G', escort: @brakk]\n  x: [name: 'X', escort: @drone.gnablo, rivals: [@zzzzzzzz: 1]]\n}\nmodule heavy { brakk: [name: 'B', escort: @Unit:scot] }\n"
    stores:
      - type: "Hull"
        roots:
          - name: "content"
            path: "hulls.gesd"
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.unknownReference"
        location:
          root: "content"
          path: "units.gesd"
          line: 2
          column: 30
        suggestion: "heavy"
      - code: "store.unknownReference"
        location:
          root: "content"
          path: "units.gesd"
          line: 2
          column: 51
        suggestion: "scout"
      - code: "store.unknownReference"
        location:
          root: "content"
          path: "units.gesd"
          line: 4
          column: 32
        suggestion: "heavy.brakk"
      - code: "store.unknownReference"
        location:
          root: "content"
          path: "units.gesd"
          line: 5
          column: 26
        suggestion: "drone.gnabblo"
      - code: "store.unknownReference"
        location:
          root: "content"
          path: "units.gesd"
          line: 5
          column: 50
        suggestion: null
```

---

## Test: a one-segment reference that names both a module entry and a root entry

When the own module and the root both have the key, the reference is `store.ambiguousReference` at its `@`; the complete id resolves it.

### Case description

```yaml
gesBlock: case
id: store-ambiguous-reference
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nb: [name: 'Root B']\nmodule m {\n  b: [name: 'M B']\n  a: [name: 'M A', escort: @b]\n  c: [name: 'M C', escort: @m.b]\n}\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.ambiguousReference"
        location:
          root: "content"
          path: "units.gesd"
          line: 5
          column: 28
```

---

## Test: pins need content hashes and a known store

Pinning a handle of a type whose version is not a content hash, or of a type without a store, is `store.invalidPin`.

### Case description

```yaml
gesBlock: case
id: store-invalid-pins
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\na: [name: 'A', tag: @Tag:x~]\nb: [name: 'B', hull: @Hull:light~]\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.invalidPin"
        location:
          root: "content"
          path: "units.gesd"
          line: 2
          column: 21
      - code: "store.invalidPin"
        location:
          root: "content"
          path: "units.gesd"
          line: 3
          column: 22
```

---

## Test: pinned references that form a cycle

Pinned references from a to b and back are `store.dependencyCycle` at the reference that closes the cycle; a self-pin is a cycle as well.

### Case description

```yaml
gesBlock: case
id: store-dependency-cycle
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\na: [name: 'A', leader: @b~]\nb: [name: 'B', leader: @a~]\nc: [name: 'C', leader: @c~]\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.dependencyCycle"
        location:
          root: "content"
          path: "units.gesd"
          line: 3
          column: 24
      - code: "store.dependencyCycle"
        location:
          root: "content"
          path: "units.gesd"
          line: 4
          column: 24
```

---

## Test: entries are checked against the state schema

Each entry reports its schema errors with their field paths; an unpinned handle in a pinned field fails the check.

### Case description

```yaml
gesBlock: case
id: store-schema-errors
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: ":Store(@Hull)\nlight: [name: 'Light', armor: 20]\nheavy: [name: 'Heavy', armor: 80]\n"
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\na: [name: 'A', cost: 5000]\nb: [name: 'B', hull: @Hull:light, armor: 1]\nc: [cost: 1]\n"
    stores:
      - type: "Hull"
        roots:
          - name: "content"
            path: "hulls.gesd"
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.outOfRange", "location": {"root": "content", "path": "units.gesd", "line": 2, "column": 22}, "fieldPath": "cost"}, {"code": "document.fieldType", "location": {"root": "content", "path": "units.gesd", "line": 3, "column": 22}, "fieldPath": "hull"}, {"code": "document.unknownField", "location": {"root": "content", "path": "units.gesd", "line": 3, "column": 35}, "fieldPath": "armor"}, {"code": "document.missingField", "location": {"root": "content", "path": "units.gesd", "line": 4, "column": 4}, "fieldPath": "name"}]}}
```

---

## Test: a named type as the type of a store entry's value

A `:Type` field of a store entry takes a named type of the set, and `value of` checks the value with the named type's constraints. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: store-named-type-value
schemaApi:
  sources: ["type :Username as :Text max 24\nschema :Draft as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nmodel(ui) schema :Form as { state: :List(:Draft) max 8 }\nhandle @Form of :Form with id :Text max 32\n"]
  store:
    files:
      - root: "content"
        path: "forms.gesd"
        text: ":Store(@Form)\nlogin: [state: [[name: #user, type: :Username, initial: \"ab\"]]]\n"
    stores:
      - type: "Form"
        roots:
          - name: "content"
            path: "forms.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "login"
        handle: "@Form:login"
        origin:
          root: "content"
          path: "forms.gesd"
          line: 2
          column: 1
        value:
          type: ":Form"
          entries:
            - key: "state"
              value:
                type: ":List"
                items:
                  - type: ":Draft"
                    entries:
                      - key: "initial"
                        value:
                          type: ":Text"
                          value: "ab"
                      - key: "name"
                        value:
                          type: ":Tag"
                          value: "user"
                      - key: "type"
                        value:
                          type: ":Type"
                          value: ":Username"
```

---

## Test: a value beyond the named type of a store entry

A text longer than the named type allows is reported at its field path, as for the field written in place.

### Case description

```yaml
gesBlock: case
id: store-named-type-value-too-long
schemaApi:
  sources: ["type :Username as :Text max 24\nschema :Draft as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nmodel(ui) schema :Form as { state: :List(:Draft) max 8 }\nhandle @Form of :Form with id :Text max 32\n"]
  store:
    files:
      - root: "content"
        path: "forms.gesd"
        text: ":Store(@Form)\nlogin: [state: [[name: #user, type: :Username, initial: \"abcdefghijklmnopqrstuvwxyz\"]]]\n"
    stores:
      - type: "Form"
        roots:
          - name: "content"
            path: "forms.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "document.outOfRange"
        location:
          root: "content"
          path: "forms.gesd"
          line: 2
          column: 57
        fieldPath: "state[].initial"
```

---

## Test: an entry value that is no Map

An entry whose value is no Map literal is `document.unexpectedToken` at its start.

### Case description

```yaml
gesBlock: case
id: store-not-a-map
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, escort: @Unit optional, leader: @Unit~ optional, cost: :Number integer between 0 and 1000 default 10, tag: @Tag optional, rivals: :Map(@Unit → :Number integer between 0 and 9) max 4 optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\na: 5\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "document.unexpectedToken"
        location:
          root: "content"
          path: "units.gesd"
          line: 2
          column: 4
```

## Test: a store read from sources

Each source is a root handle of a type without state with the path of its root file: a root without a version is pinned by the version of its first answer, a root with one is asked at it, imports ask the root at the root-relative path, origins name the root handle as given, and the sources are the root handles with their versions.

### Case description

```yaml
gesBlock: case
id: store-handle-roots
schemaApi:
  sources: ["schema :Composition as { name: :Text max 16, escort: @Unit optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Repository with id :Text max 16 versioned by revision max 1000\n"]
  store:
    latest: 3
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nimport 'more.gesd'\nscout: [name: 'Scout']\n"
      - root: "content"
        path: "more.gesd"
        text: ":Store(@Unit)\nmodule extra { one: [name: 'One', escort: @scout] }\n"
      - root: "mod"
        path: "mod.gesd"
        text: ":Store(@Unit)\nmodule mod { two: [name: 'Two'] }\n"
    stores:
      - type: "Unit"
        sources:
          - handle: "@Repository:content~7"
            path: "units.gesd"
          - handle: "@Repository:mod"
            path: "mod.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "extra.one"
        handle: "@Unit:extra.one~15f58b6f29c8314325163aa044b637271a45efc8d04e367764b82f7677d74698"
        origin:
          root: "@Repository:content~7"
          path: "more.gesd"
          line: 2
          column: 16
        value:
          type: ":Composition"
          entries:
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:scout"
            - key: "name"
              value:
                type: ":Text"
                value: "One"
      - id: "mod.two"
        handle: "@Unit:mod.two~40f5efd57837aed432a64836d7c09be3103ae42b5f5e3eb1a0412d2969460088"
        origin:
          root: "@Repository:mod"
          path: "mod.gesd"
          line: 2
          column: 14
        value:
          type: ":Composition"
          entries:
            - key: "name"
              value:
                type: ":Text"
                value: "Two"
      - id: "scout"
        handle: "@Unit:scout~dc20cbd6764a0396a056b91678b026841cc3629021959ba35a0d3ddd376873bc"
        origin:
          root: "@Repository:content~7"
          path: "units.gesd"
          line: 3
          column: 1
        value:
          type: ":Composition"
          entries:
            - key: "name"
              value:
                type: ":Text"
                value: "Scout"
    sources:
      - "@Repository:content~7"
      - "@Repository:mod~3"
```

## Test: a root answers with one version

A root without a version is pinned by its first answer; a later file of that root answered with another version fails the read with `runtime.handleVersionMismatch`.

### Case description

```yaml
gesBlock: case
id: store-handle-version-mismatch
schemaApi:
  sources: ["schema :Composition as { name: :Text max 16, escort: @Unit optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Repository with id :Text max 16 versioned by revision max 1000\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nimport 'more.gesd'\nscout: [name: 'Scout']\n"
        version: 4
      - root: "content"
        path: "more.gesd"
        text: ":Store(@Unit)\none: [name: 'One']\n"
        version: 5
    stores:
      - type: "Unit"
        sources:
          - handle: "@Repository:content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    failure: "runtime.handleVersionMismatch"
```

## Test: a missing root file and a path beyond 256 bytes

A root file the source does not have is `store.importMissing` for its root file; an import whose path is longer than 256 UTF-8 bytes is `store.importMissing` at its path without a request.

### Case description

```yaml
gesBlock: case
id: store-handle-missing
schemaApi:
  sources: ["schema :Composition as { name: :Text max 16, escort: @Unit optional }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Repository with id :Text max 16 versioned by revision max 1000\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nimport 'd/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/all.gesd'\nscout: [name: 'Scout']\n"
      - root: "content"
        path: "d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/d/all.gesd"
        text: ":Store(@Unit)\none: [name: 'One']\n"
    stores:
      - type: "Unit"
        sources:
          - handle: "@Repository:content"
            path: "units.gesd"
          - handle: "@Repository:gone"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.importMissing"
        location:
          root: "@Repository:content"
          path: "units.gesd"
          line: 2
          column: 8
      - code: "store.importMissing"
        location:
          root: "@Repository:gone"
          path: "units.gesd"
```

---

## Test: the handles of a store through its projections

The index of a projection holds every entry's handle in id order with the projection's version: for a `:ContentHash` type the content hash of the projected state, which differs from the entry's own hash and is equal for entries that differ only outside the projection; for a revision type the entry's version.

### Case description

```yaml
gesBlock: case
id: store-projection-index
schemaApi:
  sources: ["schema :Composition as { name: :Text max 32, icon: :Text max 16, mass: :Number integer between 0 and 1000 }\nprojection :UnitDisplay of :Composition as { name, icon }\nprojection :UnitLabel of :UnitDisplay as { name }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nmodule ruin {\n  radarTower: [name: 'Radar tower', icon: 'radar', mass: 400]\n  heavyTower: [name: 'Radar tower', icon: 'radar', mass: 900]\n}\nscout: [name: 'Scout', icon: 'eye', mass: 10]\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
    index: ["UnitDisplay", "UnitLabel"]
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "ruin.heavyTower"
        handle: "@Unit:ruin.heavyTower~8149ccc400a67787dc97f9d73e2a2d2bd7884381384cf89aeb3dbc5abafb8966"
        origin:
          root: "content"
          path: "units.gesd"
          line: 4
          column: 3
        value:
          type: ":Composition"
          entries:
            - key: "icon"
              value:
                type: ":Text"
                value: "radar"
            - key: "mass"
              value:
                type: ":Number.int64"
                value: "900"
            - key: "name"
              value:
                type: ":Text"
                value: "Radar tower"
      - id: "ruin.radarTower"
        handle: "@Unit:ruin.radarTower~fcc4c210fc5a34e5fac5c7e7063e23c205fc62bd7d585dc946672f91e7ade22c"
        origin:
          root: "content"
          path: "units.gesd"
          line: 3
          column: 3
        value:
          type: ":Composition"
          entries:
            - key: "icon"
              value:
                type: ":Text"
                value: "radar"
            - key: "mass"
              value:
                type: ":Number.int64"
                value: "400"
            - key: "name"
              value:
                type: ":Text"
                value: "Radar tower"
      - id: "scout"
        handle: "@Unit:scout~f78e40e502db85826ec924bc948de7ff64499f64570ac1c08ceaed101eaa0566"
        origin:
          root: "content"
          path: "units.gesd"
          line: 6
          column: 1
        value:
          type: ":Composition"
          entries:
            - key: "icon"
              value:
                type: ":Text"
                value: "eye"
            - key: "mass"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "name"
              value:
                type: ":Text"
                value: "Scout"
    indexes:
      UnitDisplay:
        - "@Unit:ruin.heavyTower~b4a10c1306cc17f26ac5ed5c8c6204d81349ab8c8b9fbf0f50d1966f299fc4b9"
        - "@Unit:ruin.radarTower~b4a10c1306cc17f26ac5ed5c8c6204d81349ab8c8b9fbf0f50d1966f299fc4b9"
        - "@Unit:scout~88fab1c785f11db20cd7f36b8e20598801ac315e0ff36cc3e7e38c0f81ba4575"
      UnitLabel:
        - "@Unit:ruin.heavyTower~6c9d6c51351fb59d0556187800d9c4275b78dbbd323f668a6ebf50e740026e0f"
        - "@Unit:ruin.radarTower~6c9d6c51351fb59d0556187800d9c4275b78dbbd323f668a6ebf50e740026e0f"
        - "@Unit:scout~c0d40774333ae807ae8f77b6526787ab7c06a92b301e82d7368b2142a1e0c811"
```

---

## Test: index versions over defaults, absent fields, nested paths, Lists and handles

The version of an entry in a projection's index is the content hash of the projected state normalized against the
projection, so every port computes the same version: a default the entry leaves out counts as written, an absent
optional field as absent, a nested path as the Record it builds, and a reference as its handle without a version.

### Case description

```yaml
gesBlock: case
id: store-index-versions
schemaApi:
  sources: ["schema :Look as { icon: :Text max 16, scale: :Number between 0 and 4 step 0.25 default 1 }\nschema :Composition as { name: :Text max 32, look: :Look, tags: :List(:Text max 8) max 4 default [], escort: @Unit optional, mass: :Number integer between 0 and 1000 }\nprojection :UnitCard of :Composition as { name, icon: look.icon, scale: look.scale, tags, escort }\nhandle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nscout: [name: 'Scout', look: [icon: 'eye'], mass: 10]\nscoutHeavy: [name: 'Scout', look: [icon: 'eye', scale: 1], tags: [], mass: 900]\nguard: [name: 'Guard', look: [icon: 'shield', scale: 2.5], tags: ['front', 'slow'], escort: @scout, mass: 300]\n"
    stores:
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
    index: ["UnitCard"]
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "guard"
        handle: "@Unit:guard~21cdc93df90066542ad6c7e7b7a23a3f64e4eaff459bd100b769ea29ed24bd09"
        origin:
          root: "content"
          path: "units.gesd"
          line: 4
          column: 1
        value:
          type: ":Composition"
          entries:
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:scout"
            - key: "look"
              value:
                type: ":Look"
                entries:
                  - key: "icon"
                    value:
                      type: ":Text"
                      value: "shield"
                  - key: "scale"
                    value:
                      type: ":Number.binary64"
                      value: "2.5"
            - key: "mass"
              value:
                type: ":Number.int64"
                value: "300"
            - key: "name"
              value:
                type: ":Text"
                value: "Guard"
            - key: "tags"
              value:
                type: ":List"
                items:
                  - type: ":Text"
                    value: "front"
                  - type: ":Text"
                    value: "slow"
      - id: "scout"
        handle: "@Unit:scout~9adb1ffc45e56118bb8c6c4020ba076eefce3fd87cc3418b45fc447e72cdd496"
        origin:
          root: "content"
          path: "units.gesd"
          line: 2
          column: 1
        value:
          type: ":Composition"
          entries:
            - key: "look"
              value:
                type: ":Look"
                entries:
                  - key: "icon"
                    value:
                      type: ":Text"
                      value: "eye"
                  - key: "scale"
                    value:
                      type: ":Number.int64"
                      value: "1"
            - key: "mass"
              value:
                type: ":Number.int64"
                value: "10"
            - key: "name"
              value:
                type: ":Text"
                value: "Scout"
            - key: "tags"
              value:
                type: ":List"
                items: []
      - id: "scoutHeavy"
        handle: "@Unit:scoutHeavy~726d0b1a0c36b703adadf3fab9020af4af16dc0d4420371083a325f354fbea51"
        origin:
          root: "content"
          path: "units.gesd"
          line: 3
          column: 1
        value:
          type: ":Composition"
          entries:
            - key: "look"
              value:
                type: ":Look"
                entries:
                  - key: "icon"
                    value:
                      type: ":Text"
                      value: "eye"
                  - key: "scale"
                    value:
                      type: ":Number.int64"
                      value: "1"
            - key: "mass"
              value:
                type: ":Number.int64"
                value: "900"
            - key: "name"
              value:
                type: ":Text"
                value: "Scout"
            - key: "tags"
              value:
                type: ":List"
                items: []
    indexes:
      UnitCard:
        - "@Unit:guard~7b5cc499b99051280d15a910d580d20b7f88d3d114968638fd56895115173d64"
        - "@Unit:scout~42f205ca1fe5cee769f8a6310e8818528228559d902f2d4ce8ba43226ec5dbff"
        - "@Unit:scoutHeavy~42f205ca1fe5cee769f8a6310e8818528228559d902f2d4ce8ba43226ec5dbff"
```

---

## Test: ids of every form

A Number id is an integer key; a type with a root takes its root's id form and, when it declares one, a part after `/`; quoted keys hold any Text. The id of an entry of such a type is its handle text without type and version, and its root must be an entry of the root type's store.

### Case description

```yaml
gesBlock: case
id: store-id-forms
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, unit: @Unit~ optional }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Fleet as { name: :Text max 32, hull: @Hull optional, flagship: @Hull~ optional, escort: @Unit optional, crew: :List(@Unit) max 4 optional, ranks: :Map(@Unit → :Number integer between 0 and 9) max 4 optional, either: @Hull | @Unit optional, target: @Target optional, tag: @Tag optional }\nhandle @Unit of :Fleet with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between -100 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\nhandle @Note of :Contact attached to @Tag\nhandle @Cell of :Contact keyed by @Tag with part :Text max 8 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "all.gesd"
        text: ":Store(@Tag, @Target, @Slot, @Note, @Cell)\n@Tag { alpha: [label: 'A'], 'b c': [label: 'B'] }\n@Target { 7: [label: 'Seven'], -3: [label: 'Minus'] }\n@Slot { alpha/3: [label: 'S3'], 'b c'/0: [label: 'S0'] }\n@Note { alpha: [label: 'N'] }\n@Cell { alpha/north: [label: 'C'], 'b c'/'x y': [label: 'D'] }\n"
    stores:
      - types: ["Tag", "Target", "Slot", "Note", "Cell"]
        roots:
          - name: "content"
            path: "all.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "alpha"
        handle: "@Tag:alpha"
        origin:
          root: "content"
          path: "all.gesd"
          line: 2
          column: 8
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "A"
      - id: "b c"
        handle: "@Tag:'b c'"
        origin:
          root: "content"
          path: "all.gesd"
          line: 2
          column: 29
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "B"
      - id: "-3"
        handle: "@Target:-3"
        origin:
          root: "content"
          path: "all.gesd"
          line: 3
          column: 32
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "Minus"
      - id: "7"
        handle: "@Target:7"
        origin:
          root: "content"
          path: "all.gesd"
          line: 3
          column: 11
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "Seven"
      - id: "'b c'/0"
        handle: "@Slot:'b c'/0"
        origin:
          root: "content"
          path: "all.gesd"
          line: 4
          column: 33
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "S0"
      - id: "alpha/3"
        handle: "@Slot:alpha/3"
        origin:
          root: "content"
          path: "all.gesd"
          line: 4
          column: 9
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "S3"
      - id: "alpha"
        handle: "@Note:alpha"
        origin:
          root: "content"
          path: "all.gesd"
          line: 5
          column: 9
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "N"
      - id: "'b c'/'x y'"
        handle: "@Cell:'b c'/'x y'~c9b09b1fb674b0ca3af7fb8b5c32ad5c22e8940127f45dad1ebd117990499c74"
        origin:
          root: "content"
          path: "all.gesd"
          line: 6
          column: 36
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "D"
      - id: "alpha/north"
        handle: "@Cell:alpha/north~58c17cbe23bcac1601bba8582d4056a0423e348acbc157c169f1622a4b9f3731"
        origin:
          root: "content"
          path: "all.gesd"
          line: 6
          column: 9
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "C"
```

---

## Test: keys that do not fit the id form

A key that is no integer within the range of a Number id, a missing or extra part, or a part of the wrong form is `store.invalidId` at the key; a module of a type without a Text id or with a root is `store.unexpectedModule` at its name.

### Case description

```yaml
gesBlock: case
id: store-id-form-errors
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, unit: @Unit~ optional }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Fleet as { name: :Text max 32, hull: @Hull optional, flagship: @Hull~ optional, escort: @Unit optional, crew: :List(@Unit) max 4 optional, ranks: :Map(@Unit → :Number integer between 0 and 9) max 4 optional, either: @Hull | @Unit optional, target: @Target optional, tag: @Tag optional }\nhandle @Unit of :Fleet with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between -100 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\nhandle @Note of :Contact attached to @Tag\nhandle @Cell of :Contact keyed by @Tag with part :Text max 8 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "all.gesd"
        text: ":Store(@Tag, @Target, @Slot, @Note)\n@Tag { alpha: [label: 'A'] }\n@Target { 07: [label: 'a'], 1.0: [label: 'b'], 70000: [label: 'c'], '5': [label: 'd'], x: [label: 'e'] }\n@Target { module m { 1: [label: 'f'] } }\n@Slot { alpha: [label: 'g'], alpha/16: [label: 'h'], alpha/x: [label: 'i'] }\n@Note { alpha/1: [label: 'j'] }\n"
    stores:
      - types: ["Tag", "Target", "Slot", "Note"]
        roots:
          - name: "content"
            path: "all.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.invalidId"
        location:
          root: "content"
          path: "all.gesd"
          line: 3
          column: 11
      - code: "store.invalidId"
        location:
          root: "content"
          path: "all.gesd"
          line: 3
          column: 29
      - code: "store.invalidId"
        location:
          root: "content"
          path: "all.gesd"
          line: 3
          column: 48
      - code: "store.invalidId"
        location:
          root: "content"
          path: "all.gesd"
          line: 3
          column: 69
      - code: "store.invalidId"
        location:
          root: "content"
          path: "all.gesd"
          line: 3
          column: 88
      - code: "store.unexpectedModule"
        location:
          root: "content"
          path: "all.gesd"
          line: 4
          column: 18
      - code: "store.invalidId"
        location:
          root: "content"
          path: "all.gesd"
          line: 5
          column: 9
      - code: "store.invalidId"
        location:
          root: "content"
          path: "all.gesd"
          line: 5
          column: 30
      - code: "store.invalidId"
        location:
          root: "content"
          path: "all.gesd"
          line: 5
          column: 54
      - code: "store.invalidId"
        location:
          root: "content"
          path: "all.gesd"
          line: 6
          column: 9
```

---

## Test: the root of an entry must exist

The root of an entry of a type with a root must be an entry of the root type's store, read in the same read or passed as a dependency; otherwise it is `store.unknownReference` at the key.

### Case description

```yaml
gesBlock: case
id: store-missing-root
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, unit: @Unit~ optional }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Fleet as { name: :Text max 32, hull: @Hull optional, flagship: @Hull~ optional, escort: @Unit optional, crew: :List(@Unit) max 4 optional, ranks: :Map(@Unit → :Number integer between 0 and 9) max 4 optional, either: @Hull | @Unit optional, target: @Target optional, tag: @Tag optional }\nhandle @Unit of :Fleet with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between -100 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\nhandle @Note of :Contact attached to @Tag\nhandle @Cell of :Contact keyed by @Tag with part :Text max 8 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "tags.gesd"
        text: ":Store(@Tag)\nalpha: [label: 'A']\n"
      - root: "content"
        path: "slots.gesd"
        text: ":Store(@Slot, @Cell)\n@Slot { alpha/1: [label: 'S'], zeta/2: [label: 'Z'] }\n@Cell { alpha/n: [label: 'C'] }\n"
    stores:
      - type: "Tag"
        roots:
          - name: "content"
            path: "tags.gesd"
      - types: ["Slot", "Cell"]
        roots:
          - name: "content"
            path: "slots.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.unknownReference"
        location:
          root: "content"
          path: "slots.gesd"
          line: 2
          column: 32
```

---

## Test: short references through the field's handle type

A short reference names an entry of the handle type its field declares: a field, a List element, a handle Map key, pins and integer ids included; a field without a declared handle type names the own type.

### Case description

```yaml
gesBlock: case
id: store-typed-references
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, unit: @Unit~ optional }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Fleet as { name: :Text max 32, hull: @Hull optional, flagship: @Hull~ optional, escort: @Unit optional, crew: :List(@Unit) max 4 optional, ranks: :Map(@Unit → :Number integer between 0 and 9) max 4 optional, either: @Hull | @Unit optional, target: @Target optional, tag: @Tag optional }\nhandle @Unit of :Fleet with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between -100 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\nhandle @Note of :Contact attached to @Tag\nhandle @Cell of :Contact keyed by @Tag with part :Text max 8 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "all.gesd"
        text: ":Store(@Hull, @Unit, @Target)\n@Hull { light: [name: 'Light'], heavy: [name: 'Heavy'] }\n@Target { -3: [label: 'T'] }\n@Unit {\n  scout: [name: 'Scout', hull: @light, flagship: @heavy~, crew: [@guard], ranks: [@guard: 2], target: @-3]\n  guard: [name: 'Guard', escort: @scout]\n}\n"
    stores:
      - types: ["Hull", "Unit", "Target"]
        roots:
          - name: "content"
            path: "all.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "heavy"
        handle: "@Hull:heavy~3434a8093bd70fc42e88119cf6e7bc4728ba5190c80eb2e31fdf5d9d8fced28c"
        origin:
          root: "content"
          path: "all.gesd"
          line: 2
          column: 33
        value:
          type: ":Hull"
          entries:
            - key: "name"
              value:
                type: ":Text"
                value: "Heavy"
      - id: "light"
        handle: "@Hull:light~e0d1cfb1b8a662bee0f432489e5601df8264e8ddec0a9e82356687293a89a75d"
        origin:
          root: "content"
          path: "all.gesd"
          line: 2
          column: 9
        value:
          type: ":Hull"
          entries:
            - key: "name"
              value:
                type: ":Text"
                value: "Light"
      - id: "guard"
        handle: "@Unit:guard~57b4c8d4d4b620e92d50b96f49bcae9ad43080a373a17797d461298c9e57eae3"
        origin:
          root: "content"
          path: "all.gesd"
          line: 6
          column: 3
        value:
          type: ":Fleet"
          entries:
            - key: "escort"
              value:
                type: ":Handle"
                value: "@Unit:scout"
            - key: "name"
              value:
                type: ":Text"
                value: "Guard"
      - id: "scout"
        handle: "@Unit:scout~07a6745ae846df3c39d6fe19c68028b83e07c62a98d49889b2dd9a4b7648557b"
        origin:
          root: "content"
          path: "all.gesd"
          line: 5
          column: 3
        value:
          type: ":Fleet"
          entries:
            - key: "crew"
              value:
                type: ":List"
                items:
                  - type: ":Handle"
                    value: "@Unit:guard"
            - key: "flagship"
              value:
                type: ":Handle"
                value: "@Hull:heavy~3434a8093bd70fc42e88119cf6e7bc4728ba5190c80eb2e31fdf5d9d8fced28c"
            - key: "hull"
              value:
                type: ":Handle"
                value: "@Hull:light"
            - key: "name"
              value:
                type: ":Text"
                value: "Scout"
            - key: "ranks"
              value:
                type: ":Map"
                entries:
                  - handle: "@Unit:guard"
                    value:
                      type: ":Number.int64"
                      value: "2"
            - key: "target"
              value:
                type: ":Handle"
                value: "@Target:-3"
      - id: "-3"
        handle: "@Target:-3"
        origin:
          root: "content"
          path: "all.gesd"
          line: 3
          column: 11
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "T"
```

---

## Test: short references into a dependency

A short reference to another type resolves in that type's store passed as a dependency, pins included.

### Case description

```yaml
gesBlock: case
id: store-typed-references-dependency
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, unit: @Unit~ optional }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Fleet as { name: :Text max 32, hull: @Hull optional, flagship: @Hull~ optional, escort: @Unit optional, crew: :List(@Unit) max 4 optional, ranks: :Map(@Unit → :Number integer between 0 and 9) max 4 optional, either: @Hull | @Unit optional, target: @Target optional, tag: @Tag optional }\nhandle @Unit of :Fleet with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between -100 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\nhandle @Note of :Contact attached to @Tag\nhandle @Cell of :Contact keyed by @Tag with part :Text max 8 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: ":Store(@Hull)\nlight: [name: 'Light']\n"
      - root: "content"
        path: "units.gesd"
        text: ":Store(@Unit)\nscout: [name: 'Scout', hull: @light, flagship: @light~]\n"
    stores:
      - type: "Hull"
        roots:
          - name: "content"
            path: "hulls.gesd"
      - type: "Unit"
        roots:
          - name: "content"
            path: "units.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "scout"
        handle: "@Unit:scout~48ad8a3b06d23bbbf3754078ff1e2247075f1acb510ffa8cacde5a33d3b40f3e"
        origin:
          root: "content"
          path: "units.gesd"
          line: 2
          column: 1
        value:
          type: ":Fleet"
          entries:
            - key: "flagship"
              value:
                type: ":Handle"
                value: "@Hull:light~e0d1cfb1b8a662bee0f432489e5601df8264e8ddec0a9e82356687293a89a75d"
            - key: "hull"
              value:
                type: ":Handle"
                value: "@Hull:light"
            - key: "name"
              value:
                type: ":Text"
                value: "Scout"
```

---

## Test: short references that a field does not decide

A short reference in a union of several handle types is `store.ambiguousReference`; one that names no entry of its field's type is `store.unknownReference` with a suggestion, as is one whose type has no known store.

### Case description

```yaml
gesBlock: case
id: store-typed-reference-errors
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, unit: @Unit~ optional }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Fleet as { name: :Text max 32, hull: @Hull optional, flagship: @Hull~ optional, escort: @Unit optional, crew: :List(@Unit) max 4 optional, ranks: :Map(@Unit → :Number integer between 0 and 9) max 4 optional, either: @Hull | @Unit optional, target: @Target optional, tag: @Tag optional }\nhandle @Unit of :Fleet with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between -100 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\nhandle @Note of :Contact attached to @Tag\nhandle @Cell of :Contact keyed by @Tag with part :Text max 8 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "all.gesd"
        text: ":Store(@Hull, @Unit)\n@Hull { light: [name: 'Light'] }\n@Unit {\n  a: [name: 'A', either: @light]\n  b: [name: 'B', hull: @lihgt]\n  c: [name: 'C', tag: @x]\n}\n"
    stores:
      - types: ["Hull", "Unit"]
        roots:
          - name: "content"
            path: "all.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.ambiguousReference"
        location:
          root: "content"
          path: "all.gesd"
          line: 4
          column: 26
      - code: "store.unknownReference"
        location:
          root: "content"
          path: "all.gesd"
          line: 5
          column: 24
        suggestion: "light"
      - code: "store.unknownReference"
        location:
          root: "content"
          path: "all.gesd"
          line: 6
          column: 23
```

---

## Test: pinned references that form a cycle across types

Pinned references between the types of one read form no cycle; the reference that closes one is `store.dependencyCycle`.

### Case description

```yaml
gesBlock: case
id: store-dependency-cycle-types
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, unit: @Unit~ optional }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Fleet as { name: :Text max 32, hull: @Hull optional, flagship: @Hull~ optional, escort: @Unit optional, crew: :List(@Unit) max 4 optional, ranks: :Map(@Unit → :Number integer between 0 and 9) max 4 optional, either: @Hull | @Unit optional, target: @Target optional, tag: @Tag optional }\nhandle @Unit of :Fleet with id :Text max 16 versioned by hash(#ges)\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between -100 and 65535\nhandle @Tag of :Contact with id :Text max 16\nhandle @Slot of :Contact attached to @Tag with part :Number integer between 0 and 15\nhandle @Note of :Contact attached to @Tag\nhandle @Cell of :Contact keyed by @Tag with part :Text max 8 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "all.gesd"
        text: ":Store(@Hull, @Unit)\n@Hull { light: [name: 'Light', unit: @scout~] }\n@Unit { scout: [name: 'Scout', flagship: @light~] }\n"
    stores:
      - types: ["Hull", "Unit"]
        roots:
          - name: "content"
            path: "all.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.dependencyCycle"
        location:
          root: "content"
          path: "all.gesd"
          line: 3
          column: 42
```

---

## Test: entries write types, handlers, message sets and paths by their bare names

Entries are checked against the state schema, so a field that reads a name takes it bare, as in a state document, also in
an imported state document; `@Generator` names the type where only a `:Type` fits and stays a reference to an entry
elsewhere. A nested record that comes before the field its paths start at is checked after it.

### Case description

```yaml
gesBlock: case
id: store-bare-names
schemaApi:
  sources: ["schema :GeneratorState as { level: :Percentage, mode: :Tag(#eco, #boost) }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\nmessage SetLevel(level: :Percentage)\nmessage Stop()\nmessages GeneratorActions as (SetLevel, Stop)\nschema :ViewState as { source: :Type handle, actions: :HandlerSet optional, label: :Text max 32 optional, body: :Node optional, next: @View optional }\nschema :Node as { path: :Text max 64 path in source optional, send: :Handler in actions optional }\nhandle @View of :ViewState with id :Text max 32\n"]
  store:
    files:
      - root: "content"
        path: "views.gesd"
        text: ":Store(@View)\nmain: [body: [path: level, send: SetLevel(level)], source: @Generator, actions: GeneratorActions, next: @Generator]\nGenerator: [source: :Type(@Generator), label: 'mode']\nthird: import 'third.gesd'\n"
      - root: "content"
        path: "third.gesd"
        text: ":Schema(:ViewState)\nsource: @View\nbody: [path: next]\n"
    stores:
      - type: "View"
        roots:
          - name: "content"
            path: "views.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "Generator"
        handle: "@View:Generator"
        origin:
          root: "content"
          path: "views.gesd"
          line: 3
          column: 1
        value:
          type: ":ViewState"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "mode"
            - key: "source"
              value:
                type: ":Type"
                value: "@Generator"
      - id: "main"
        handle: "@View:main"
        origin:
          root: "content"
          path: "views.gesd"
          line: 2
          column: 1
        value:
          type: ":ViewState"
          entries:
            - key: "actions"
              value:
                type: ":HandlerSet"
                value: ":HandlerSet(SetLevel(level), Stop())"
            - key: "body"
              value:
                type: ":Node"
                entries:
                  - key: "path"
                    value:
                      type: ":Text"
                      value: "level"
                  - key: "send"
                    value:
                      type: ":Handler"
                      value: ":Handler(SetLevel(level))"
            - key: "next"
              value:
                type: ":Handle"
                value: "@View:Generator"
            - key: "source"
              value:
                type: ":Type"
                value: "@Generator"
      - id: "third"
        handle: "@View:third"
        origin:
          root: "content"
          path: "views.gesd"
          line: 4
          column: 1
        value:
          type: ":ViewState"
          entries:
            - key: "body"
              value:
                type: ":Node"
                entries:
                  - key: "path"
                    value:
                      type: ":Text"
                      value: "next"
            - key: "source"
              value:
                type: ":Type"
                value: "@View"
```

---

## Test: bare names in entries that the state schema does not read

A name the schema set does not declare, a path that names no field and a bare name where the field reads none each fail
their entry at the name; a pinned reference stays a reference, which pins only an entry of a hashed type.

### Case description

```yaml
gesBlock: case
id: store-bare-name-errors
schemaApi:
  sources: ["schema :GeneratorState as { level: :Percentage, mode: :Tag(#eco, #boost) }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\nmessage SetLevel(level: :Percentage)\nmessage Stop()\nmessages GeneratorActions as (SetLevel, Stop)\nschema :ViewState as { source: :Type handle, actions: :HandlerSet optional, label: :Text max 32 optional, body: :Node optional, next: @View optional }\nschema :Node as { path: :Text max 64 path in source optional, send: :Handler in actions optional }\nhandle @View of :ViewState with id :Text max 32\n"]
  store:
    files:
      - root: "content"
        path: "views.gesd"
        text: ":Store(@View)\na: [source: @Missing]\nb: [source: @Generator, body: [path: levels]]\nc: [source: @Generator, label: level]\nd: [source: @Generator, next: Stop]\ne: [source: @e~]\n"
    stores:
      - type: "View"
        roots:
          - name: "content"
            path: "views.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "document.unknownName"
        location:
          root: "content"
          path: "views.gesd"
          line: 2
          column: 13
        fieldPath: "source"
      - code: "document.unknownName"
        location:
          root: "content"
          path: "views.gesd"
          line: 3
          column: 38
        fieldPath: "body.path"
      - code: "document.unquotedText"
        location:
          root: "content"
          path: "views.gesd"
          line: 4
          column: 32
        fieldPath: "label"
      - code: "document.unquotedText"
        location:
          root: "content"
          path: "views.gesd"
          line: 5
          column: 31
        fieldPath: "next"
      - code: "store.invalidPin"
        location:
          root: "content"
          path: "views.gesd"
          line: 6
          column: 13
```

---

## Test: stores print as one document without a host

The stores of one read print as the store document a host that owned their entries would print: the header names the
types in read order, each type with entries has a section, entries follow in key order without fields equal to their
default, references keep their pins and nested records are Maps. Reading the printed document gives the same entries.

### Case description

```yaml
gesBlock: case
id: store-print
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 default 10 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Crew as { pilot: :Text max 16, size: :Number integer between 1 and 9 default 1 }\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, crew: :Crew optional, cost: :Number integer between 0 and 1000 default 10 }\nhandle @Unit of :Composition with id :Text max 16\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  store:
    files:
      - root: "content"
        path: "all.gesd"
        text: ":Store(@Hull, @Unit, @Target)\n@Unit {\n  scout: [name: 'Scout', hull: @Hull:light~, crew: [pilot: 'Ada', size: 1], cost: 10]\n  module drone { gnabblo: [name: 'Gnabblo', crew: [pilot: 'Bo', size: 3], cost: 40] }\n}\n@Hull {\n  light: [name: 'Light']\n  heavy: [name: 'Heavy', armor: 80]\n}\n"
    stores:
      - types: ["Unit", "Hull", "Target"]
        roots:
          - name: "content"
            path: "all.gesd"
    print: true
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    printed: ":Store(@Unit, @Hull, @Target)\n@Unit {\n  drone.gnabblo: [cost: 40, crew: [pilot: \"Bo\", size: 3], name: \"Gnabblo\"]\n  scout: [\n    crew: [pilot: \"Ada\", size: 1]\n    hull: @Hull:light~7d948be165bc8421231544583ea72157a0be314af7905469fff4b39d0e026b04\n    name: \"Scout\"\n  ]\n}\n@Hull {\n  heavy: [armor: 80, name: \"Heavy\"]\n  light: [name: \"Light\"]\n}\n"
```

---

## Test: printed stores read back to the same entries

A document printed without a host reads back to the entries it was printed from.

### Case description

```yaml
gesBlock: case
id: store-print-reads-back
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 default 10 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Crew as { pilot: :Text max 16, size: :Number integer between 1 and 9 default 1 }\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, crew: :Crew optional, cost: :Number integer between 0 and 1000 default 10 }\nhandle @Unit of :Composition with id :Text max 16\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  store:
    files:
      - root: "content"
        path: "all.gesd"
        text: ":Store(@Unit, @Hull, @Target)\n@Unit {\n  drone.gnabblo: [cost: 40, crew: [pilot: \"Bo\", size: 3], name: \"Gnabblo\"]\n  scout: [\n    crew: [pilot: \"Ada\", size: 1]\n    hull: @Hull:light~7d948be165bc8421231544583ea72157a0be314af7905469fff4b39d0e026b04\n    name: \"Scout\"\n  ]\n}\n@Hull {\n  heavy: [armor: 80, name: \"Heavy\"]\n  light: [name: \"Light\"]\n}\n"
    stores:
      - types: ["Unit", "Hull", "Target"]
        roots:
          - name: "content"
            path: "all.gesd"
    print: true
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    printed: ":Store(@Unit, @Hull, @Target)\n@Unit {\n  drone.gnabblo: [cost: 40, crew: [pilot: \"Bo\", size: 3], name: \"Gnabblo\"]\n  scout: [\n    crew: [pilot: \"Ada\", size: 1]\n    hull: @Hull:light~7d948be165bc8421231544583ea72157a0be314af7905469fff4b39d0e026b04\n    name: \"Scout\"\n  ]\n}\n@Hull {\n  heavy: [armor: 80, name: \"Heavy\"]\n  light: [name: \"Light\"]\n}\n"
```

---

## Test: entries take the text defaults of the fields they leave out

A store entry that leaves out a Text field with a text default holds the default, and its content hash counts it as
written. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: store-text-default
schemaApi:
  sources: ["schema :Task as { name: :Text max 32, dueTime: :Text max 5 default \"17:00\", info: :Text max 512 default \"\" }\nhandle @Task of :Task with id :Text max 16 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "tasks.gesd"
        text: ":Store(@Task)\nreport: [name: 'Report']\nlate: [name: 'Late', dueTime: '22:30', info: 'Call first.']\nsame: [name: 'Same', dueTime: '17:00', info: '']\n"
    stores:
      - type: "Task"
        roots:
          - name: "content"
            path: "tasks.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "late"
        handle: "@Task:late~f5ad29734d1628f4e6e935969438340577e70138aef076b98887660955bd63ae"
        origin:
          root: "content"
          path: "tasks.gesd"
          line: 3
          column: 1
        value:
          type: ":Task"
          entries:
            - key: "dueTime"
              value:
                type: ":Text"
                value: "22:30"
            - key: "info"
              value:
                type: ":Text"
                value: "Call first."
            - key: "name"
              value:
                type: ":Text"
                value: "Late"
      - id: "report"
        handle: "@Task:report~1a8fc4982b6e3e69bce11490e4facf4db0d3311733d813da9e786a5174ba627f"
        origin:
          root: "content"
          path: "tasks.gesd"
          line: 2
          column: 1
        value:
          type: ":Task"
          entries:
            - key: "dueTime"
              value:
                type: ":Text"
                value: "17:00"
            - key: "info"
              value:
                type: ":Text"
                value: ""
            - key: "name"
              value:
                type: ":Text"
                value: "Report"
      - id: "same"
        handle: "@Task:same~a8c0dd510ed2fa2adb7ea41f83017efb5cc15aeebf81bde22f99063b9ce6bbff"
        origin:
          root: "content"
          path: "tasks.gesd"
          line: 4
          column: 1
        value:
          type: ":Task"
          entries:
            - key: "dueTime"
              value:
                type: ":Text"
                value: "17:00"
            - key: "info"
              value:
                type: ":Text"
                value: ""
            - key: "name"
              value:
                type: ":Text"
                value: "Same"
```

---

## Test: printed stores leave out text defaults

A field equal to its text default is left out of the printed entry, as a field equal to any other default is.
*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: store-print-text-default
schemaApi:
  sources: ["schema :Task as { name: :Text max 32, dueTime: :Text max 5 default \"17:00\", info: :Text max 512 default \"\" }\nhandle @Task of :Task with id :Text max 16 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "tasks.gesd"
        text: ":Store(@Task)\nreport: [name: 'Report']\nlate: [name: 'Late', dueTime: '22:30', info: 'Call first.']\nsame: [name: 'Same', dueTime: '17:00', info: '']\n"
    stores:
      - type: "Task"
        roots:
          - name: "content"
            path: "tasks.gesd"
    print: true
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    printed: ":Store(@Task)\nlate: [dueTime: \"22:30\", info: \"Call first.\", name: \"Late\"]\nreport: [name: \"Report\"]\nsame: [name: \"Same\"]\n"
```

---

## Test: stores write tag sets and List types as bare type values

An entry's `:Type` field takes a tag set and a List type bare, as a state document does; it prints them bare in canonical
form. A List type of handle types is written explicitly in a store, where `:List(@Generator)` would read as the List form
of a reference, and prints so. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: store-type-values-print
schemaApi:
  sources: ["tags :Mode as (#eco, #boost)\nschema :GeneratorState as { level: :Percentage }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\nschema :ViewState as { type: :Type, initial: value of type optional }\nhandle @View of :ViewState with id :Text max 32 versioned by hash(#ges)\n"]
  store:
    files:
      - root: "content"
        path: "views.gesd"
        text: ":Store(@View)\nmode: [type: :Mode, initial: #eco]\nmodes: [type: :List( :Mode )  max 2, initial: [#boost]]\nfleet: [type: :Type(:List(@Generator) max 2)]\ngrid: [type: :List(:List(:GeneratorState) exactly 1)]\n"
    stores:
      - type: "View"
        roots:
          - name: "content"
            path: "views.gesd"
    print: true
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    printed: ":Store(@View)\nfleet: [type: :Type(:List(@Generator) max 2)]\ngrid: [type: :List(:List(:GeneratorState) exactly 1)]\nmode: [initial: #eco, type: :Mode]\nmodes: [initial: [#boost], type: :List(:Mode) max 2]\n"
```

---

## Test: stores created from handles and states print without a host

Stores created from handles and their states, in any order, print as the host prints the same entries: a single type
writes its entries at the root, several types one section each and a type without entries none, Number ids in numeric
order.

### Case description

```yaml
gesBlock: case
id: store-print-created
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 default 10 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Crew as { pilot: :Text max 16, size: :Number integer between 1 and 9 default 1 }\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, crew: :Crew optional, cost: :Number integer between 0 and 1000 default 10 }\nhandle @Unit of :Composition with id :Text max 16\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  store:
    files: []
    stores: []
    create:
      - type: "Target"
        entries:
          - handle: "@Target:10"
            state:
              type: ":Contact"
              entries:
                - key: "label"
                  value:
                    type: ":Text"
                    value: "Ten"
          - handle: "@Target:9"
            state:
              type: ":Contact"
              entries:
                - key: "label"
                  value:
                    type: ":Text"
                    value: "Nine"
      - type: "Hull"
        entries: []
      - type: "Unit"
        entries:
          - handle: "@Unit:scout"
            state:
              type: ":Composition"
              entries:
                - key: "crew"
                  value:
                    type: ":Crew"
                    entries:
                      - key: "pilot"
                        value:
                          type: ":Text"
                          value: "Ada"
                - key: "hull"
                  value:
                    type: ":Handle"
                    value: "@Hull:light~ceb617dc154ff63867314365e0b1b213314376f154fccf932aac68e3a3096966"
                - key: "name"
                  value:
                    type: ":Text"
                    value: "Scout"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    printed: ":Store(@Target, @Hull, @Unit)\n@Target {\n  9: [label: \"Nine\"]\n  10: [label: \"Ten\"]\n}\n@Unit {\n  scout: [\n    crew: [pilot: \"Ada\", size: 1]\n    hull: @Hull:light~ceb617dc154ff63867314365e0b1b213314376f154fccf932aac68e3a3096966\n    name: \"Scout\"\n  ]\n}\n"
```

---

## Test: created entries must fit their type

A handle of another type, an id outside the type's id form, the same identity twice or a state that does not fit the
state schema is an argument error, and nothing is printed.

### Case description

```yaml
gesBlock: case
id: store-print-created-invalid
schemaApi:
  sources: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 default 10 }\nhandle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\nschema :Crew as { pilot: :Text max 16, size: :Number integer between 1 and 9 default 1 }\nschema :Composition as { name: :Text max 64, hull: @Hull~ optional, crew: :Crew optional, cost: :Number integer between 0 and 1000 default 10 }\nhandle @Unit of :Composition with id :Text max 16\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  store:
    files: []
    stores: []
    create:
      - type: "Target"
        entries:
          - handle: "@Target:7"
            state:
              type: ":Contact"
              entries:
                - key: "label"
                  value:
                    type: ":Text"
                    value: "a label longer than sixteen bytes"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    printFailure: "invalidArgument"
```

---

## Test: a name in a keyed List from inside an element of that List in a store

A store entry checks a `name in vars` value inside an element of `vars` against the names of `vars`, a later entry's
and its own included; a name no entry declares fails its store entry with `document.unknownName` at the name.
*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: store-name-in-own-list
schemaApi:
  sources: ["type :VarName as :Tag max 32 name in vars\nhandle @Form of :Form with id :Text max 16\nschema :Form as {\n  vars: :List(:Var) max 8\n  uses: :List(:VarName) max 8\n}\nschema :Var as {\n  name: :Tag max 32 key\n  follows: :VarName optional\n}\n"]
  store:
    files:
      - root: "content"
        path: "forms.gesd"
        text: ":Store(@Form)\nf: [vars: [[name: #a, follows: b], [name: #b, follows: b]], uses: [a]]\ng: [vars: [[name: #a, follows: z]], uses: [a]]\n"
    stores:
      - type: "Form"
        roots:
          - name: "content"
            path: "forms.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "document.unknownName"
        location:
          root: "content"
          path: "forms.gesd"
          line: 3
          column: 32
        fieldPath: "vars[].follows"
```

---

## Test: a store path relative to an absent optional sibling

A store entry whose optional sibling `path` is absent reads `sections: party` in the view's `source`, as a plain path does; a
name that is no field of the source fails its entry with `document.unknownName` at the path. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: store-relative-to-absent-sibling
schemaApi:
  sources: ["handle @Actor of :Actor with id :Text max 16\nschema :Party as { title: :Text max 16 }\nschema :Actor as {\n  name: :Text max 32\n  party: :Party\n}\nhandle @View of :View with id :Text max 16\nschema :View as {\n  source: :Type handle\n  list: :Collection\n}\nschema :Collection as {\n  path: :Text max 64 path in source optional\n  sections: :Text max 64 path in source relative to path optional\n}\n"]
  store:
    files:
      - root: "content"
        path: "views.gesd"
        text: ":Store(@View)\nall: [source: @Actor, list: [sections: party]]\nbad: [source: @Actor, list: [sections: title]]\n"
    stores:
      - type: "View"
        roots:
          - name: "content"
            path: "views.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "document.unknownName"
        location:
          root: "content"
          path: "views.gesd"
          line: 3
          column: 40
        fieldPath: "list.sections"
```

---

## Test: entries order by the scalar value of their ids

> **Since: 0.7.0**

Entries come sorted by id in [scalar order](../../../specs/Semantics/Determinism.md#text-order), not in UTF-16 code unit
order: an id with U+FF01 orders before one with U+1F600 at the same position, also behind a shared prefix.

### Case description

```yaml
gesBlock: case
id: store-scalar-order
schemaApi:
  sources: ["schema :Contact as { label: :Text max 16 }\nhandle @Tag of :Contact with id :Text max 16\n"]
  store:
    files:
      - root: "content"
        path: "tags.gesd"
        text: ":Store(@Tag)\n'😀': [label: 'grin']\nz: [label: 'zed']\n'！': [label: 'bang']\n'a😀': [label: 'a grin']\n'a！': [label: 'a bang']\n"
    stores:
      - type: "Tag"
        roots:
          - name: "content"
            path: "tags.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "a！"
        handle: "@Tag:'a！'"
        origin:
          root: "content"
          path: "tags.gesd"
          line: 6
          column: 1
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "a bang"
      - id: "a😀"
        handle: "@Tag:'a😀'"
        origin:
          root: "content"
          path: "tags.gesd"
          line: 5
          column: 1
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "a grin"
      - id: "z"
        handle: "@Tag:z"
        origin:
          root: "content"
          path: "tags.gesd"
          line: 3
          column: 1
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "zed"
      - id: "！"
        handle: "@Tag:'！'"
        origin:
          root: "content"
          path: "tags.gesd"
          line: 4
          column: 1
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "bang"
      - id: "😀"
        handle: "@Tag:'😀'"
        origin:
          root: "content"
          path: "tags.gesd"
          line: 2
          column: 1
        value:
          type: ":Contact"
          entries:
            - key: "label"
              value:
                type: ":Text"
                value: "grin"
```

---

## Test: printed entries order by the scalar value of their ids

> **Since: 0.7.0**

A printed store writes its entries in [scalar order](../../../specs/Semantics/Determinism.md#text-order) of their ids.

### Case description

```yaml
gesBlock: case
id: store-scalar-order-print
schemaApi:
  sources: ["schema :Contact as { label: :Text max 16 }\nhandle @Tag of :Contact with id :Text max 16\n"]
  store:
    files:
      - root: "content"
        path: "tags.gesd"
        text: ":Store(@Tag)\n'😀': [label: 'grin']\nz: [label: 'zed']\n'！': [label: 'bang']\n'a😀': [label: 'a grin']\n'a！': [label: 'a bang']\n"
    stores:
      - type: "Tag"
        roots:
          - name: "content"
            path: "tags.gesd"
    print: true
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    printed: ":Store(@Tag)\n'a！': [label: \"a bang\"]\n'a😀': [label: \"a grin\"]\nz: [label: \"zed\"]\n'！': [label: \"bang\"]\n'😀': [label: \"grin\"]\n"
```

---

## Test: created entries order by the scalar value of their ids

> **Since: 0.7.0**

A store created from handles sorts its entries as a read does, in
[scalar order](../../../specs/Semantics/Determinism.md#text-order) of their ids.

### Case description

```yaml
gesBlock: case
id: store-scalar-order-created
schemaApi:
  sources: ["schema :Contact as { label: :Text max 16 }\nhandle @Tag of :Contact with id :Text max 16\n"]
  store:
    files: []
    stores: []
    create:
      - type: "Tag"
        entries:
          - handle: "@Tag:'😀'"
            state:
              type: ":Contact"
              entries:
                - key: "label"
                  value:
                    type: ":Text"
                    value: "grin"
          - handle: "@Tag:'a！'"
            state:
              type: ":Contact"
              entries:
                - key: "label"
                  value:
                    type: ":Text"
                    value: "a bang"
          - handle: "@Tag:'！'"
            state:
              type: ":Contact"
              entries:
                - key: "label"
                  value:
                    type: ":Text"
                    value: "bang"
          - handle: "@Tag:'a😀'"
            state:
              type: ":Contact"
              entries:
                - key: "label"
                  value:
                    type: ":Text"
                    value: "a grin"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    printed: ":Store(@Tag)\n'a！': [label: \"a bang\"]\n'a😀': [label: \"a grin\"]\n'！': [label: \"bang\"]\n'😀': [label: \"grin\"]\n"
```

---

## Test: a document that is too long is no store file

A text without a `:Store` header is no store file, however long it is: a state document over the 1,048,576 scalars read alone is `document.limitExceeded` at the start of its text, like any other document.

### Case description

```yaml
gesBlock: case
id: store-state-document-too-long
schemaApi:
  sources: ["schema :Item as { n: :Number integer between 0 and 9 default 0, next: @Item optional }\nhandle @Item of :Item with id :Text max 16\n"]
  store:
    files:
      - root: "content"
        path: "items.gesd"
        text: ":Store(@Item)\na: [n: 1]\n"
    stores:
      - type: "Item"
        roots:
          - name: "content"
            path: "items.gesd"
    state:
      type: "Item"
      text: { prefix: ":Schema(:Item)\nn: 1", repeat: " ", count: 1048576 }
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "document.limitExceeded"
        location:
          root: ""
          path: ""
          line: 1
          column: 1
```

---

## Test: an imported state document and a store file that are too long

A state document over the limit that an entry imports is `document.limitExceeded` at its own start, and so is an imported store file.

### Case description

```yaml
gesBlock: case
id: store-import-too-long
schemaApi:
  sources: ["schema :Item as { n: :Number integer between 0 and 9 default 0, next: @Item optional }\nhandle @Item of :Item with id :Text max 16\n"]
  store:
    files:
      - root: "content"
        path: "items.gesd"
        text: ":Store(@Item)\na: import 'state.gesd'\nimport 'more.gesd'\n"
      - root: "content"
        path: "state.gesd"
        text: { prefix: ":Schema(:Item)\nn: 1", repeat: " ", count: 1048576 }
      - root: "content"
        path: "more.gesd"
        text: { prefix: "// more\n:Store(@Item)\nb: [n: 1]", repeat: " ", count: 1048576 }
    stores:
      - type: "Item"
        roots:
          - name: "content"
            path: "items.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "document.limitExceeded"
        location:
          root: "content"
          path: "state.gesd"
          line: 1
          column: 1
      - code: "document.limitExceeded"
        location:
          root: "content"
          path: "more.gesd"
          line: 1
          column: 1
```

---

## Test: the limits of a read hold for each of its files

The limits belong to one text: three files with nine items and more scalars together read within a limit of four items, the count of `more.gesd`, and of the scalars of the longest file. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: store-limits-per-file
schemaApi:
  sources: ["schema :Item as { n: :Number integer between 0 and 9 default 0, next: @Item optional }\nhandle @Item of :Item with id :Text max 16\n"]
  store:
    files:
      - root: "content"
        path: "items.gesd"
        text: ":Store(@Item)\nimport 'more.gesd'\na: import 'state.gesd'\n"
      - root: "content"
        path: "more.gesd"
        text: ":Store(@Item)\nb: [n: 2]\nc: [n: 3]\n"
      - root: "content"
        path: "state.gesd"
        text: ":Schema(:Item)\nn: 1, next: @b\n"
    stores:
      - type: "Item"
        roots:
          - name: "content"
            path: "items.gesd"
    limits: { scalars: 56, items: 4 }
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "a"
        handle: "@Item:a"
        origin:
          root: "content"
          path: "items.gesd"
          line: 3
          column: 1
        value:
          type: ":Item"
          entries:
            - key: "n"
              value:
                type: ":Number.int64"
                value: "1"
            - key: "next"
              value:
                type: ":Handle"
                value: "@Item:b"
      - id: "b"
        handle: "@Item:b"
        origin:
          root: "content"
          path: "more.gesd"
          line: 2
          column: 1
        value:
          type: ":Item"
          entries:
            - key: "n"
              value:
                type: ":Number.int64"
                value: "2"
      - id: "c"
        handle: "@Item:c"
        origin:
          root: "content"
          path: "more.gesd"
          line: 3
          column: 1
        value:
          type: ":Item"
          entries:
            - key: "n"
              value:
                type: ":Number.int64"
                value: "3"
    sources: []
```

---

## Test: a read refuses each file over its limits

With one item less than `more.gesd` has, that file is `document.limitExceeded` at the item beyond, while the other files keep within it. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: store-limits-refuse-file
schemaApi:
  sources: ["schema :Item as { n: :Number integer between 0 and 9 default 0, next: @Item optional }\nhandle @Item of :Item with id :Text max 16\n"]
  store:
    files:
      - root: "content"
        path: "items.gesd"
        text: ":Store(@Item)\nimport 'more.gesd'\na: import 'state.gesd'\n"
      - root: "content"
        path: "more.gesd"
        text: ":Store(@Item)\nb: [n: 2]\nc: [n: 3]\n"
      - root: "content"
        path: "state.gesd"
        text: ":Schema(:Item)\nn: 1, next: @b\n"
    stores:
      - type: "Item"
        roots:
          - name: "content"
            path: "items.gesd"
    limits: { items: 3 }
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "document.limitExceeded"
        location:
          root: "content"
          path: "more.gesd"
          line: 3
          column: 5
```

---

## Test: a state document read alone keeps to the limits

The limits of the files are given for the state document too, whose text is longer than each of them. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: store-limits-state-document
schemaApi:
  sources: ["schema :Item as { n: :Number integer between 0 and 9 default 0, next: @Item optional }\nhandle @Item of :Item with id :Text max 16\n"]
  store:
    files:
      - root: "content"
        path: "items.gesd"
        text: ":Store(@Item)\nimport 'more.gesd'\na: import 'state.gesd'\n"
      - root: "content"
        path: "more.gesd"
        text: ":Store(@Item)\nb: [n: 2]\nc: [n: 3]\n"
      - root: "content"
        path: "state.gesd"
        text: ":Schema(:Item)\nn: 1, next: @b\n"
    stores:
      - type: "Item"
        roots:
          - name: "content"
            path: "items.gesd"
    state:
      type: "Item"
      text: { prefix: ":Schema(:Item)\nn: 1", repeat: " ", count: 56 }
    limits: { scalars: 56 }
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "document.limitExceeded"
        location:
          root: ""
          path: ""
          line: 1
          column: 1
```

---

## Test: positions far into a long file

Every error stands at the line and column of its own place in a file of a hundred entries, most of them on one line: characters of several code units count as one column, a CRLF, CR or LF as one line break and a byte order mark not at all.

### Case description

```yaml
gesBlock: case
id: store-far-positions
schemaApi:
  sources: ["schema :Item as { n: :Number integer between 0 and 9 default 0, next: @Item optional }\nhandle @Item of :Item with id :Text max 16\n"]
  store:
    files:
      - root: "content"
        path: "items.gesd"
        text: "﻿:Store(@Item)\r\n'€0😀': [n: 0], '€1😀': [n: 1], '€2😀': [n: 2], '€3😀': [n: 3], '€4😀': [n: 4], '€5😀': [n: 5], '€6😀': [n: 6], '€7😀': [n: 7], '€8😀': [n: 8], '€9😀': [n: 9], '€10😀': [n: 0], '€11😀': [n: 1], '€12😀': [n: 2], '€13😀': [n: 3], '€14😀': [n: 4], '€15😀': [n: 5], '€16😀': [n: 6], '€17😀': [n: 7], '€18😀': [n: 8], '€19😀': [n: 9], '€20😀': [n: 0], '€21😀': [n: 1], '€22😀': [n: 2], '€23😀': [n: 3], '€24😀': [n: 4], '€25😀': [n: 5], '€26😀': [n: 6], '€27😀': [n: 7], '€28😀': [n: 8], '€29😀': [n: 9], '€30😀': [n: 0], '€31😀': [n: 1], '€32😀': [n: 2], '€33😀': [n: 3], '€34😀': [n: 4], '€35😀': [n: 5], '€36😀': [n: 6], '€37😀': [n: 7], '€38😀': [n: 8], '€39😀': [n: 9], '€40😀': [n: 0], '€41😀': [n: 1], '€42😀': [n: 2], '€43😀': [n: 3], '€44😀': [n: 4], '€45😀': [n: 5], '€46😀': [n: 6], '€47😀': [n: 7], '€48😀': [n: 8], '€49😀': [n: 9], '€50😀': [n: 0], '€51😀': [n: 1], '€52😀': [n: 2], '€53😀': [n: 3], '€54😀': [n: 4], '€55😀': [n: 5], '€56😀': [n: 6], '€57😀': [n: 7], '€58😀': [n: 8], '€59😀': [n: 9], '€3😀': [n: 1], far: [next: @gone], deep: [n: 12] // 😀\re0: [n: 1]\ne1: [n: 1]\ne2: [n: 1]\ne3: [n: 1]\ne4: [n: 1]\ne5: [n: 1]\ne6: [n: 1]\ne7: [n: 1]\ne8: [n: 1]\ne9: [n: 1]\ne10: [n: 1]\ne11: [n: 1]\ne12: [n: 1]\ne13: [n: 1]\ne14: [n: 1]\ne15: [n: 1]\ne16: [n: 1]\ne17: [n: 1]\ne18: [n: 1]\ne19: [n: 1]\ne20: [n: 1]\ne21: [n: 1]\ne22: [n: 1]\ne23: [n: 1]\ne24: [n: 1]\ne25: [n: 1]\ne26: [n: 1]\ne27: [n: 1]\ne28: [n: 1]\ne29: [n: 1]\ne30: [n: 1]\ne31: [n: 1]\ne32: [n: 1]\ne33: [n: 1]\ne34: [n: 1]\ne35: [n: 1]\ne36: [n: 1]\ne37: [n: 1]\ne38: [n: 1]\ne39: [n: 1]\r\n\r\ne7: [:]\r\nlast: [m: 1]\n"
    stores:
      - type: "Item"
        roots:
          - name: "content"
            path: "items.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - code: "store.duplicateId"
        location:
          root: "content"
          path: "items.gesd"
          line: 2
          column: 951
        other:
          root: "content"
          path: "items.gesd"
          line: 2
          column: 46
      - code: "store.unknownReference"
        location:
          root: "content"
          path: "items.gesd"
          line: 2
          column: 978
      - code: "document.outOfRange"
        location:
          root: "content"
          path: "items.gesd"
          line: 2
          column: 996
        fieldPath: "n"
      - code: "store.duplicateId"
        location:
          root: "content"
          path: "items.gesd"
          line: 44
          column: 1
        other:
          root: "content"
          path: "items.gesd"
          line: 10
          column: 1
      - code: "document.unknownField"
        location:
          root: "content"
          path: "items.gesd"
          line: 45
          column: 8
        fieldPath: "m"
```

---

## Test: only the first hundred unknown references carry a suggestion

The first 100 unknown references of one read, over all its files and types and in the order in which the errors are reported, search for a suggestion. The errors of `nodes.gesd` stand before those of the document it imports, although the entry `doc` is read first. `@gone` names a type without a store, so it searches nothing and does not count; `@zzzzzzzz` counts without a close id. The 98 references of `doc.gesd` leave the last one without a suggestion.

### Case description

```yaml
gesBlock: case
id: store-suggestion-limit
schemaApi:
  sources: ["schema :Node as { next: @Node optional, part: @Part optional, lost: @Lost optional, links: :List(@Node) max 128 optional }\nhandle @Node of :Node with id :Text max 16\nschema :Part as { n: :Number integer between 0 and 9 default 0 }\nhandle @Part of :Part with id :Text max 16\nhandle @Lost of :Part with id :Text max 16\n"]
  store:
    files:
      - root: "content"
        path: "nodes.gesd"
        text: ":Store(@Node, @Part)\n@Node {\n  doc: import 'doc.gesd'\n  node: [next: @nod]\n  far: [lost: @gone, part: @weel, next: @zzzzzzzz]\n}\n@Part { wheel: [n: 1] }\n"
      - root: "content"
        path: "doc.gesd"
        text: { prefix: ":Schema(:Node)\nlinks: [", repeat: "@nodd, ", count: 97, suffix: "@nodd]\n" }
    stores:
      - types: ["Node", "Part"]
        roots:
          - name: "content"
            path: "nodes.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - { code: "store.unknownReference", location: { root: "content", path: "nodes.gesd", line: 4, column: 16 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "nodes.gesd", line: 5, column: 15 }, suggestion: null }
      - { code: "store.unknownReference", location: { root: "content", path: "nodes.gesd", line: 5, column: 28 }, suggestion: "wheel" }
      - { code: "store.unknownReference", location: { root: "content", path: "nodes.gesd", line: 5, column: 41 }, suggestion: null }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 9 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 16 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 23 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 30 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 37 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 44 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 51 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 58 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 65 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 72 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 79 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 86 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 93 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 100 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 107 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 114 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 121 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 128 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 135 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 142 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 149 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 156 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 163 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 170 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 177 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 184 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 191 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 198 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 205 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 212 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 219 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 226 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 233 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 240 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 247 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 254 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 261 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 268 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 275 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 282 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 289 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 296 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 303 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 310 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 317 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 324 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 331 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 338 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 345 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 352 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 359 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 366 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 373 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 380 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 387 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 394 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 401 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 408 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 415 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 422 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 429 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 436 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 443 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 450 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 457 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 464 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 471 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 478 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 485 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 492 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 499 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 506 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 513 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 520 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 527 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 534 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 541 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 548 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 555 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 562 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 569 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 576 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 583 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 590 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 597 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 604 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 611 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 618 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 625 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 632 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 639 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 646 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 653 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 660 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 667 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 674 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 681 }, suggestion: "node" }
      - { code: "store.unknownReference", location: { root: "content", path: "doc.gesd", line: 2, column: 688 }, suggestion: null }
```
