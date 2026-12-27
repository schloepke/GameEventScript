// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// Writes TypeScript ES modules for strict compilers: an exported class per schema, message and message set with properties in
// wire order and write and read over the runtime's bit primitives, constants inlined as literals. Integers are `number`s where
// their range lies within ±(2^53 − 1) and `bigint`s otherwise, handle ids and parts always; fractional numbers are `number`s.
// Nested declarations of a record stand at file level as `<Record>_<Name>`, since ES modules have no nested types. Records
// are classes throughout: a read reuses nested records and allocates new Lists, Points, Boxes and Discs, which are immutable.
final class GesTypeScriptEmitter {
    typealias Code = GesSchemaPlanner.Code

    // Reserved words of ECMAScript and TypeScript, which no namespace component of a file name may take.
    static let keywords: Set<String> = [
        "await", "break", "case", "catch", "class", "const", "continue", "debugger", "default", "delete", "do", "else", "enum", "export", "extends",
        "false", "finally", "for", "function", "if", "implements", "import", "in", "instanceof", "interface", "let", "new", "null", "package",
        "private", "protected", "public", "return", "static", "super", "switch", "this", "throw", "true", "try", "typeof", "var", "void", "while",
        "with", "yield",
    ]

    // Members of every generated record; a field of such a name collides.
    static let reserved = [
        "schemaHash", "bindingHash", "maxByteCount", "write", "read", "readKey", "encoded", "encodedByteCount", "writeDelta", "deltaEncoded", "deltaEncodedByteCount",
        "readDelta", "wireEquals", "copyFrom", "quantize", "constructor",
    ]

    // Static members that every class has; a schema constant of such a name collides.
    static let staticReserved = ["name", "length", "prototype", "caller", "arguments"]

    // The largest integer a binary64 holds exactly, together with every smaller one.
    static let maxSafe: Int64 = 9_007_199_254_740_991

    // The global objects and types that generated code names, which a declaration of the module would hide.
    static let globals = [
        "Array", "BigInt", "Boolean", "Error", "Infinity", "Map", "NaN", "Number", "Object", "ReadonlyArray", "ReturnType", "Set", "String", "Symbol",
        "Uint8Array", "globalThis", "undefined",
    ]

    let layout: GesSchemaLayout

    // The handle parts whose integers are bigints whatever their range: ids, parts and revisions. The values are created for
    // each handle and kept here, so that no later value, such as the count of a date and time type, reuses an identifier.
    var big: [ObjectIdentifier: GesPlanValue] = [:]

    // The file-level names declared so far, with their origin, against which every new one is checked.
    var declared: [String: String] = [:]

    // The class whose members the code being written belongs to.
    var owner = ""

    // The translator of computed fields, set where the layout has any.
    var computed: GesComputedEmitter?

    // The helper of computed fields, which a generation declares once.
    static let computedHelper = "GesComputed"

    init(_ layout: GesSchemaLayout) { self.layout = layout }
}

extension GesTypeScriptEmitter {
    typealias Names = [(name: String, origin: String)]

    // Options that TypeScript wire code does not support in this version.
    static func checkWireOptions(_ options: GesSchemaGenerateOptions) throws(GesGeneratorError) {
        if options.values { throw GesGeneratorError(GesGeneratorError.usage, "TypeScript wire code converts to GES values through its models; generate them with --model.") }
        if options.models != nil { throw GesGeneratorError(GesGeneratorError.usage, "TypeScript wire code declares its own types; --models concerns C# and Swift.") }
        if options.schemaSet != nil || options.useSchemaSet != nil {
            throw GesGeneratorError(GesGeneratorError.usage, "TypeScript code embeds no schema sources; schema sets concern C# and Swift.")
        }
        if !options.imports.isEmpty { throw GesGeneratorError(GesGeneratorError.usage, "--import concerns Swift; TypeScript files import what they use.") }
        if options.checkedExclusivity { throw GesGeneratorError(GesGeneratorError.usage, "Checked exclusivity concerns Swift classes.") }
    }

    static func emit(_ layout: GesSchemaLayout, _ types: [GesPlanType], _ options: GesSchemaGenerateOptions, _ networkLayout: String? = nil) throws(GesGeneratorError) -> GesCodeDocument {
        let emitter = GesTypeScriptEmitter(layout)
        // Visibility rules use the helper of computed fields as computed fields do.
        let rules = GesRulePlan.all(layout, types)
        let computed = layout.types.contains { !$0.computed.isEmpty } || !rules.isEmpty
        if computed { emitter.computed = GesSchemaPlanner.computedTypeScript(types, computedHelper, emitter.isBig) }
        var document = GesCodeDocument()
        document.header = GesSchemaPlanner.header(layout)
        document.space = try GesSchemaPlanner.namespace(options.namespace, keywords)
        document.typeScript = true
        document.holds = "schema"
        document.parameters = !layout.parameters.isEmpty
        let handles = layout.handles.map(\.model)
        for handle in layout.handles {
            document.units.append(
                GesCodeUnit(owner: GesModelPlanner.handleName(handle.name), write: { code in try GesTypeScriptHandles.handle(&code, handles, handle.model, emitter.declare) }, handle: handle.name)
            )
        }
        for type in types {
            document.units.append(
                GesCodeUnit(owner: type.name) { code in
                    if type.kind == .messages { try emitter.messageSet(&code, type) } else { try emitter.record(&code, type, type.name) }
                }
            )
        }
        let sets = GesSchemaPlanner.tagSets(types, "")
        for set in sets {
            document.units.append(GesCodeUnit(owner: set.name) { code in try emitter.tagSet(&code, set.name, set.tags, "the tag set :\(set.name)", "The tag set `:" + set.name + "`") })
        }
        for network in layout.networks {
            document.units.append(GesCodeUnit(owner: network.name) { code in try emitter.network(&code, network, types, networkLayout!) })
        }
        var topLevel = GesSchemaPlanner.topLevel(types, sets, layout.networks)
        for handle in layout.handles { topLevel.insert(GesModelPlanner.handleName(handle.name)) }
        if computed {
            var values = emitter.computed!.needsValues(types.filter { !$0.isItem }.map { ($0.name, $0.layout.computed) })
            for network in layout.networks {
                for (_, rule) in emitter.rules(network, types) where emitter.computed!.isDynamic(rule) { values = true }
            }
            let expressions = types.map(\.layout.computed) + [rules.map(\.rule)]
            document.units.append(
                GesCodeUnit(owner: "") { code in
                    try emitter.declare(computedHelper, "the helper of computed fields")
                    if values { try emitter.declare(computedHelper + "Value", "the values of computed fields") }
                    GesComputedLibrary.writeTypeScript(
                        &code,
                        computedHelper,
                        values,
                        GesComputedEmitter.usesMath(expressions),
                        GesComputedEmitter.usesSpatial(expressions),
                        GesComputedEmitter.usesIntegers(expressions),
                        temporal: GesComputedEmitter.usesTemporal(expressions)
                    )
                }
            )
        }
        try checkTopLevel(topLevel)
        return document
    }

    // The names beside the records must not hide what generated code imports or the global objects it names.
    static func checkTopLevel(_ names: Set<String>) throws(GesGeneratorError) {
        try GesSchemaPlanner.checkTopLevel(names, swift: false)
        let imported = GesCodeFiles.typeScriptImported()
        for name in names.sorted(by: GesText.scalarLess) {
            if globals.contains(name) {
                throw GesGeneratorError(GesGeneratorError.nameCollision, "The type '\(name)' takes the name of a JavaScript global that generated code uses.")
            }
            if imported.contains(name) {
                throw GesGeneratorError(GesGeneratorError.nameCollision, "The type '\(name)' takes a name of the runtime types that generated code imports.")
            }
        }
    }

    // Declares a file-level name, failing when another declaration has it.
    func declare(_ name: String, _ origin: String) throws(GesGeneratorError) {
        if let first = declared[name] {
            throw GesGeneratorError(GesGeneratorError.nameCollision, "\(Self.capital(first)) and \(origin) are both generated as the TypeScript declaration '\(name)'.")
        }
        declared[name] = origin
    }

    static func capital(_ text: String) -> String { text.isEmpty ? text : text.prefix(1).uppercased() + text.dropFirst() }

    static func member(_ pascal: String) -> String { GesSchemaPlanner.camel(pascal) }

    static func kind(_ type: GesPlanType) -> String { type.kind == .message ? "message" : "schema" }

    // A message name stands without the colon that marks schemas.
    static func written(_ type: GesPlanType) -> String { type.kind == .message ? type.layout.declared : ":" + type.layout.declared }

    // A record: its constants, its paths, its fields, its methods and, after it, its nested declarations at file level.
    func record(_ code: inout Code, _ type: GesPlanType, _ name: String) throws(GesGeneratorError) {
        var names: Names = []
        if !type.isItem {
            for reserved in Self.reserved { names.append((reserved, "the generated member " + reserved)) }
        } else {
            names.append(("constructor", "the generated member constructor"))
        }
        Self.fieldNames(type, &names)
        for (tag, tagName, _) in type.tags { names.append((GesSchemaPlanner.camel(tagName), "the tag #" + tag)) }
        if !type.isItem { GesComputedEmitter.names(type.layout.computed, type.name, swift: true, &names) }
        try GesSchemaPlanner.unique(name, names)
        if !type.isItem {
            var statics: Names = [("schemaHash", "the schema hash"), ("bindingHash", "the binding hash"), ("maxByteCount", "the largest encoding"), ("readKey", "the generated member readKey")]
            for constant in type.layout.constants {
                if Self.staticReserved.contains(constant.name) {
                    throw GesGeneratorError(GesGeneratorError.nameCollision, "In '\(name)', the let \(constant.name) takes the name of a member that every TypeScript class has.")
                }
                statics.append((constant.name, "the let " + constant.name))
            }
            try GesSchemaPlanner.unique(name, statics)
        }
        try declare(name, type.isItem ? type.isFailure ? "the failures in '\(owner)'" : "the elements of a list in '\(owner)'" : "the \(Self.kind(type)) \(Self.written(type))")
        let outer = owner
        owner = name
        code.line(type.isItem ? type.isFailure ? "/** A failure: its reason and what it says about it. */" : "/** An element of the list. */" : "/** The \(Self.kind(type)) `\(Self.written(type))`, written and read over the bit primitives. */")
        code.open("export class \(name) {")
        if !type.isItem {
            Self.constants(&code, type.layout)
            Self.paths(&code, type)
        }
        for field in type.fields { members(&code, field) }
        for (tag, tagName, _) in type.tags {
            code.line("/** Whether the tag `#\(tag)` is set. */")
            code.line("\(Self.member(tagName)): boolean = false;")
        }
        if !type.isItem && !type.layout.computed.isEmpty { computed!.members(&code, type.name, type.layout.computed, "") }
        try methods(&code, type)
        let deltas = type.kind == .schema && !type.isItem
        try extras(&code, type, deltas)
        code.close()
        for field in type.fields { try declarations(&code, field.value) }
        owner = outer
    }

    // The paths of a type's nodes in node order, which errors name.
    static func paths(_ code: inout Code, _ type: GesPlanType) {
        code.line("/** @internal The paths of the nodes, which errors name. */")
        if type.paths.isEmpty {
            code.line("static readonly __paths: readonly string[] = [];")
            return
        }
        code.line("static readonly __paths: readonly string[] = [")
        for path in type.paths { code.line("    " + quote(path) + ",") }
        code.line("];")
    }

    // The members that a type's fields declare, for the collision check.
    static func fieldNames(_ type: GesPlanType, _ names: inout Names) {
        for field in type.fields {
            names.append((GesSchemaPlanner.camel(field.base), "the field " + field.layout.name))
            if field.value.encoding.kind == .list && field.value.encoding.poly {
                names.append((GesSchemaPlanner.camel(field.base) + "Poly", "the polygon view of " + field.layout.name))
            }
            if field.value.encoding.kind != .union { continue }
            for alternative in field.value.alternatives where alternative.encoding.kind != .nothing {
                names.append((GesSchemaPlanner.camel(alternative.base), "the alternative \(alternative.label) of \(field.layout.name)"))
            }
        }
    }

    static func constants(_ code: inout Code, _ layout: GesLayoutType) {
        code.line("/** The schema hash, independent of parameter values. */")
        code.line("static readonly schemaHash: bigint = \(hex64(layout.hash));")
        code.line("/** The hash over the schema hash and the parameter values this code was generated with. */")
        code.line("static readonly bindingHash: bigint = \(hex64(layout.bindingHash));")
        code.line("/** The size of the largest encoding in bytes. */")
        code.line("static readonly maxByteCount: number = \(layout.maxByteCount);")
        lets(&code, layout.constants)
    }

    // The lets of a schema, in base units; a Percentage holds its ratio, and an integer beyond 2^53 is a bigint.
    static func lets(_ code: inout Code, _ constants: [GesLayoutConstant]) {
        for constant in constants {
            code.line("/** `\(GesSchemaPlanner.constantSource(constant))` */")
            let value = GesSchemaPlanner.constantValue(constant)
            let big = constant.integer && isBeyondSafe(value)
            // A class body admits a static field of this name only as a computed key.
            let name = constant.name == "constructor" ? "[\"constructor\"]" : constant.name
            code.line("static readonly \(name): \(big ? "bigint" : "number") = \(value)\(big ? "n" : "");")
        }
    }

    func members(_ code: inout Code, _ field: GesPlanField) {
        let value = field.value
        let type = typeName(value)
        let description = Self.valueDescription(value)
        if field.optional {
            code.line("/** The field `\(field.layout.name)`\(description); undefined when absent. */")
            code.line("\(Self.member(field.base)): \(type) | undefined = undefined;")
        } else {
            code.line("/** The field `\(field.layout.name)`\(description). */")
            code.line("\(Self.member(field.base)): \(type) = \(zero(value));")
        }
        if value.encoding.kind == .list && value.encoding.poly {
            let points = "this." + Self.member(field.base)
            code.line("/** The field `\(field.layout.name)` as a polygon\(field.optional ? ", undefined when absent" : ""); reading it allocates. */")
            code.line(
                field.optional
                    ? "get \(Self.member(field.base + "Poly"))(): GesPoly | undefined { return \(points) === undefined ? undefined : new GesPoly(\(points)); }"
                    : "get \(Self.member(field.base + "Poly"))(): GesPoly { return new GesPoly(\(points)); }"
            )
        }
        if value.encoding.kind != .union { return }
        for alternative in value.alternatives where alternative.encoding.kind != .nothing {
            code.line("/** The value of `\(field.layout.name)` when its alternative is `\(alternative.label)`\(Self.valueDescription(alternative)). */")
            code.line("\(Self.member(alternative.base)): \(typeName(alternative)) = \(zero(alternative));")
        }
    }

    static func valueDescription(_ value: GesPlanValue) -> String {
        let encoding = value.encoding
        switch encoding.kind {
        case .quantized where encoding.unit != "none", .float where encoding.unit != "none", .integer where encoding.unit != "none": return ", in \(encoding.unit)"
        case .point where encoding.unit != "none", .vector where encoding.unit != "none", .box where encoding.unit != "none", .disc where encoding.unit != "none":
            return ", in \(encoding.unit)"
        case .list where encoding.poly: return ", the points of a polygon\(encoding.unit != "none" ? " in " + encoding.unit : ""), at most \(encoding.maxCount)"
        case .union: return ", the selected alternative"
        case .list: return ", \(encoding.fixed ? "exactly" : "at most") \(encoding.maxCount) elements"
        case .text where encoding.tagName: return ", a tag name without #"
        default: return ""
        }
    }

    // The name of a nested declaration of the current record: a Tag, Flags or a union's alternatives.
    func nestedName(_ value: GesPlanValue) -> String {
        switch value.encoding.kind {
        case .tag: !value.tagType.isEmpty ? value.tagType : owner + "_" + value.base + "Tag"
        case .flags: owner + "_" + value.base + "Flag"
        case .union: owner + "_" + value.base + "Alternative"
        default: ""
        }
    }

    // Whether an integer is a bigint: without a range, beyond ±(2^53 − 1), or a handle's id, part or revision.
    func isBig(_ value: GesPlanValue) -> Bool {
        let encoding = value.encoding
        if encoding.kind != .integer { return false }
        if big[ObjectIdentifier(value)] != nil || !encoding.range { return true }
        return encoding.lower < -Self.maxSafe || Self.isBeyondSafe(Self.bigSum(encoding.lower, encoding.maxIndex))
    }

    // Whether the index of an integer needs a bigint: that of a bigint, or one of a number beyond 2^53 − 1.
    func bigIndex(_ value: GesPlanValue) -> Bool { isBig(value) || (value.encoding.kind == .integer && value.encoding.maxIndex > UInt64(Self.maxSafe)) }

    func typeName(_ value: GesPlanValue) -> String {
        switch value.encoding.kind {
        case .boolean: "boolean"
        case .integer: isBig(value) ? "bigint" : "number"
        case .quantized, .float: "number"
        case .schema: value.item.map { owner + "_" + $0.name } ?? value.encoding.schema
        case .text: "string"
        case .bytes: "Uint8Array"
        case .point: "GesPoint"
        case .vector: "GesVector"
        case .box: "GesBox"
        case .disc: "GesDisc"
        case .temporal: GesTemporalPlan.typeName(value.encoding.temporalKind)
        case .list: elementName(value) + "[]"
        case .handle: value.handleType
        case .flags: "Set<\(nestedName(value))>"
        default: nestedName(value)
        }
    }

    func elementName(_ list: GesPlanValue) -> String { list.item != nil ? owner + "_" + list.item!.name : typeName(list.element!) }

    func zero(_ value: GesPlanValue) -> String {
        switch value.encoding.kind {
        case .boolean: return "false"
        case .integer: return isBig(value) ? "0n" : "0"
        case .quantized, .float: return "0"
        case .text: return "\"\""
        case .bytes: return "new Uint8Array(0)"
        case .tag: return Self.quote(value.encoding.tags[0])
        case .union: return Self.quote(Self.member(value.alternatives[0].label))
        case .list: return "[]"
        case .flags: return "new Set()"
        case .box: return "new GesBox()"
        case .disc: return "new GesDisc()"
        case .handle where value.handleRoot != nil:
            return "new \(value.handleType)(\(Self.keyZero(value.handleRoot!.model, GesCSharpEmitter.handleRootType(value))), \(Self.keyZero(value.handle!.model.part!)))"
        case .handle: return Self.keyZero(value.handle!.model, value.handleType)
        default: return "new \(typeName(value))()"
        }
    }

    // The smallest key of a handle: an empty Text or the minimum, so the placeholder of a new record is a valid handle.
    static func keyZero(_ key: GesHandleKey) -> String { key.isText ? "\"\"" : bigLiteral(key.minimum) }

    // The handle of the smallest id; for an id of several values the empty set, whose canonical text it is, or an empty text.
    static func keyZero(_ handle: GesModelHandle, _ type: String) -> String {
        if let ids = handle.idValues { return "\(type).__unchecked(\(ids.isSet ? "\"[]\"" : "\"\""))" }
        return "new \(type)(\(keyZero(handle.id!)))"
    }

    func methods(_ code: inout Code, _ type: GesPlanType) throws(GesGeneratorError) {
        if !type.isItem {
            Self.publicMethods(&code, type.name, ["this.__writeFields(writer, \(type.name).__paths, 0);"], ["this.__readFields(reader, \(type.name).__paths, 0);"], "record")
            let key = !type.fields.isEmpty && type.fields[0].key ? type.fields[0] : nil
            if let key {
                code.blank()
                code.line("/**")
                code.line(" * Reads the key, which comes first, before a caller chooses a baseline.")
                code.line(" * @throws {@link GesWireError} when the data ends before the key does or holds an invalid key.")
                code.line(" */")
                Self.function(&code, "static readKey", "data: Uint8Array", ": " + typeName(key.value)) { inner in
                    inner.line("const reader = new GesBitReader(data);")
                    inner.line("const paths = \(type.name).__paths;")
                    inner.line("const at = 0;")
                    inner.line("let key: \(typeName(key.value)) = \(zero(key.value));")
                    read(&inner, key.value, "key")
                    inner.line("return key;")
                }
            }
        }
        fieldMethods(&code, type)
    }

    // Writes and reads a type's fields in wire order, at the paths that start at `at`.
    func fieldMethods(_ code: inout Code, _ type: GesPlanType) {
        code.blank()
        code.line("/** @internal */")
        Self.function(&code, "__writeFields", "writer: GesBitWriter, paths: readonly string[], at: number" + Self.levelParameter(type), ": void") { inner in
            for field in type.fields {
                let target = "this." + Self.member(field.base)
                if !field.optional {
                    write(&inner, field.value, target)
                    continue
                }
                let local = "value" + Self.n(field.value.node)
                inner.line("const \(local) = \(target);")
                inner.open("if (\(local) !== undefined) {")
                inner.line("writer.write(1, 1);")
                write(&inner, field.value, local)
                inner.close("} else {")
                inner.line("    writer.write(0, 1);")
                inner.line("}")
            }
            for (_, name, _) in type.tags { inner.line("writer.write(this.\(Self.member(name)) ? 1 : 0, 1);") }
        }
        code.blank()
        code.line("/** @internal */")
        Self.function(&code, "__readFields", "reader: GesBitReader, paths: readonly string[], at: number" + Self.levelParameter(type), ": void") { inner in
            for field in type.fields {
                let target = "this." + Self.member(field.base)
                if !field.optional {
                    read(&inner, field.value, target)
                    continue
                }
                let local = "value" + Self.n(field.value.node)
                inner.open("if (reader.read(1, \(Self.path(field.value))) !== 0) {")
                inner.line("let \(local): \(typeName(field.value)) = \(target) ?? \(zero(field.value));")
                read(&inner, field.value, local)
                inner.line("\(target) = \(local);")
                inner.close("} else {")
                inner.line("    \(target) = undefined;")
                inner.line("}")
            }
            for (_, name, node) in type.tags { inner.line("this.\(Self.member(name)) = reader.read(1, paths[at + \(Self.n(node))]!) !== 0;") }
        }
    }

    static func publicMethods(_ code: inout Code, _ type: String, _ write: [String], _ read: [String], _ what: String) {
        code.blank()
        code.line("/**")
        code.line(" * Writes this \(what) into a buffer; `maxByteCount` bytes always suffice.")
        code.line(" * @returns The number of bytes written.")
        code.line(" * @throws {@link GesWireError} when a value does not fit its field or the buffer is too small.")
        code.line(" */")
        code.open("write(buffer: Uint8Array): number {")
        code.line("const writer = new GesBitWriter(buffer);")
        for line in write { code.line(line) }
        code.line("return writer.finish();")
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Counts the bytes that `write` writes for this \(what), without writing them.")
        code.line(" * @throws {@link GesWireError} when a value does not fit its field.")
        code.line(" */")
        code.open("encodedByteCount(): number {")
        code.line("const writer = GesBitWriter.counting();")
        for line in write { code.line(line) }
        code.line("return writer.finish();")
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Writes this \(what) into a new array of its exact size.")
        code.line(" * @throws {@link GesWireError} when a value does not fit its field.")
        code.line(" */")
        code.open("encoded(): Uint8Array {")
        code.line("const buffer = new Uint8Array(this.encodedByteCount());")
        code.line("this.write(buffer);")
        code.line("return buffer;")
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Reads a \(what) from untrusted data into this instance. After an error its values are unspecified.")
        code.line(" * @param data - The data; it may continue after the record.")
        code.line(" * @param byteLimit - An optional limit on the bytes of this record.")
        code.line(" * @returns The number of bytes the record occupies.")
        code.line(" * @throws {@link GesWireError} when the data is no valid \(what).")
        code.line(" */")
        code.open("read(data: Uint8Array, byteLimit: number = Number.MAX_SAFE_INTEGER): number {")
        code.line("const reader = new GesBitReader(data, byteLimit);")
        for line in read { code.line(line) }
        code.line("return reader.finish();")
        code.close()
        _ = type
    }

    // A message set: its parameters, the selected member and one record per member, with the member as a case.
    func messageSet(_ code: inout Code, _ type: GesPlanType) throws(GesGeneratorError) {
        let name = type.name
        var names: Names = [("selected", "the selected member"), ("asCase", "the generated member asCase"), ("assign", "the generated member assign")]
        for reserved in Self.reserved { names.append((reserved, "the generated member " + reserved)) }
        for member in type.memberNames { names.append((GesSchemaPlanner.camel(member), "the member " + member)) }
        Self.fieldNames(type, &names)
        try GesSchemaPlanner.unique(name, names)
        try declare(name, "the message set \(type.layout.declared)")
        let memberType = name + "_Member"
        let caseType = name + "_Case"
        let outer = owner
        owner = name
        let width = String(type.layout.memberWidth)
        let parameters = !type.fields.isEmpty
        code.line("/** The message set `\(type.layout.declared)`: \(parameters ? "its parameters and " : "")one of its messages. */")
        code.open("export class \(name) {")
        Self.constants(&code, type.layout)
        if parameters {
            Self.paths(&code, type)
            for field in type.fields { members(&code, field) }
        }
        code.line("/** The message this record holds. */")
        code.line("selected: \(memberType) = \(Self.quote(Self.member(type.memberNames[0])));")
        for (member, record) in type.memberPairs {
            code.line("/** The message when `selected` is `\(Self.member(member))`. */")
            code.line("\(Self.member(member)): \(record) = new \(record)();")
        }
        var write: [String] = []
        var read: [String] = []
        if parameters {
            write.append("this.__writeFields(writer, \(name).__paths, 0);")
            read.append("this.__readFields(reader, \(name).__paths, 0);")
        }
        write.append("switch (this.selected) {")
        read.append("const index = reader.read(\(width), \"\");")
        if UInt64(type.members.count) &- 1 < Self.full(type.layout.memberWidth) {
            read.append("if (index > \(Self.n(type.members.count - 1))) throw new GesWireError(GesWireError.invalidIndex, \"\");")
        }
        read.append("this.selected = ([\(type.memberNames.map { Self.quote(Self.member($0)) }.joined(separator: ", "))] as const)[index]!;")
        read.append("switch (this.selected) {")
        var position = 0
        for (member, record) in type.memberPairs {
            write.append(contentsOf: [
                "    case \(Self.quote(Self.member(member))):", "        writer.write(\(Self.n(position)), \(width));", "        this.\(Self.member(member)).__writeFields(writer, \(record).__paths, 0);",
                "        break;",
            ])
            read.append(contentsOf: ["    case \(Self.quote(Self.member(member))):", "        this.\(Self.member(member)).__readFields(reader, \(record).__paths, 0);", "        break;"])
            position += 1
        }
        write.append(contentsOf: ["    default:", "        throw new GesWireError(GesWireError.unknownTag, \"\");", "}"])
        read.append("}")
        Self.publicMethods(&code, name, write, read, "message")
        if parameters { fieldMethods(&code, type) }
        code.blank()
        code.line("/** The selected message as a case. */")
        code.open("get asCase(): \(caseType) {")
        code.line("switch (this.selected) {")
        for index in 0..<type.memberNames.count {
            let member = Self.member(type.memberNames[index])
            code.line(index + 1 < type.memberNames.count ? "    case \(Self.quote(member)):" : "    default:")
            code.line("        return { member: \(Self.quote(member)), value: this.\(member) };")
        }
        code.line("}")
        code.close()
        code.blank()
        code.line("/** Selects the message of a case and stores its record. */")
        code.open("assign(value: \(caseType)): void {")
        code.line("switch (value.member) {")
        for member in type.memberNames {
            code.line("    case \(Self.quote(Self.member(member))):")
            code.line("        this.selected = \(Self.quote(Self.member(member)));")
            code.line("        this.\(Self.member(member)) = value.value;")
            code.line("        break;")
        }
        code.line("}")
        code.close()
        code.blank()
        code.line("/** Copies the parameters and the selected message of another record into this one. */")
        code.open("copyFrom(other: \(name)): void {")
        code.line("if (this === other) return;")
        for field in type.fields { copyField(&code, field, "other") }
        code.line("this.selected = other.selected;")
        for member in type.memberNames { code.line("this.\(Self.member(member)).copyFrom(other.\(Self.member(member)));") }
        code.close()
        code.close()
        code.blank()
        code.line("/** The messages of the set `\(type.layout.declared)`, in declared order. */")
        try declare(memberType, "the members of the message set \(type.layout.declared)")
        code.line("export type \(memberType) = \(type.memberNames.map { Self.quote(Self.member($0)) }.joined(separator: " | "));")
        code.blank()
        code.line("/** A message of the set `\(type.layout.declared)` as a value: its member and its record. */")
        try declare(caseType, "the cases of the message set \(type.layout.declared)")
        code.line("export type \(caseType) =")
        let pairs = Array(type.memberPairs)
        for index in 0..<pairs.count {
            code.line("    | { readonly member: \(Self.quote(Self.member(pairs[index].0))); readonly value: \(pairs[index].1) }\(index + 1 == pairs.count ? ";" : "")")
        }
        for field in type.fields { try declarations(&code, field.value) }
        owner = outer
    }

    static func path(_ value: GesPlanValue) -> String { "paths[at + \(n(value.node))]!" }

    // A recursive schema's methods take the level of the record, 1 where a caller enters the recursion.
    static func levelParameter(_ type: GesPlanType) -> String { type.depth > 0 ? ", level: number = 1" : "" }

    // The level argument of a call into a record: one deeper for the element of a recursive List.
    static func nextLevel(_ value: GesPlanValue) -> String { value.recursive ? ", level + 1" : "" }

    // The level that the item of a recursive union takes: that of the record holding the List.
    static func itemLevel(_ element: GesPlanValue) -> String { element.passesLevel ? ", level" : "" }

    static func throwing(_ code: String, _ value: GesPlanValue) -> String { "throw new GesWireError(GesWireError.\(code), \(path(value)));" }

    // Opens the levels of a recursive List that hold elements; at its depth the List holds nothing, so data there is deeper.
    static func openLevels(_ code: inout Code, _ value: GesPlanValue, _ count: String) {
        let depth = n(value.depth)
        code.open("if (level >= \(depth)) {")
        code.line("if (\(count) > 0) throw new GesWireError(GesWireError.tooDeep, \(path(value)), \"deeper than depth \(depth)\");")
        code.close("} else {")
        code.indent()
    }

    func write(_ code: inout Code, _ value: GesPlanValue, _ target: String) {
        let encoding = value.encoding
        let width = Self.n(encoding.width)
        let max = String(encoding.maxCount)
        switch encoding.kind {
        case .boolean:
            code.line("writer.write(\(target) ? 1 : 0, 1);")
        case .integer, .quantized, .float, .tag, .flags:
            code.line(Self.writeWire(value, wireExpression(&code, value, target)))
        case .text where encoding.tagName:
            code.line("GesWireRules.writeTagName(writer, \(target), \(width), \(max), \(Self.path(value)));")
        case .text:
            code.line("GesWireRules.writeText(writer, \(target), \(width), \(max), \(Self.path(value)));")
        case .bytes:
            code.line("GesWireRules.writeBytes(writer, \(target), \(width), \(max), \(Self.path(value)));")
        case .list:
            let node = Self.n(value.node)
            if value.depth > 0 { Self.openLevels(&code, value, target + ".length") }
            code.line("if (\(target).length > \(max)) \(Self.throwing("tooLong", value))")
            if value.handleMap {
                code.open("for (let position\(node) = 1; position\(node) < \(target).length; position\(node)++) {")
                code.line(
                    "if (\(Self.handleCompare(value, "\(target)[position\(node) - 1]!", "\(target)[position\(node)]!")) >= 0) throw new GesWireError(GesWireError.invalidKeyOrder, \(Self.handleKeyPath(value)));"
                )
                code.close()
            }
            if encoding.fixed {
                code.line("if (\(target).length < \(max)) \(Self.throwing("tooShort", value))")
            } else {
                code.line("writer.write(\(target).length, \(width));")
            }
            code.open("for (const item\(node) of \(target)) {")
            if value.item != nil {
                code.line("item\(node).__writeFields(writer, paths, at + \(Self.n(value.element!.node))\(Self.itemLevel(value.element!)));")
            } else {
                write(&code, value.element!, "item" + node)
            }
            code.close()
            if value.depth > 0 { code.close() }
        case .point, .vector:
            for axis in value.axes { write(&code, axis, target + "." + Self.member(axis.base)) }
            for axis in GesSchemaPlanner.omitted(value) { code.line("if (\(target).\(Self.member(axis)) !== 0) \(Self.throwing("typeMismatch", value))") }
        case .box:
            for corner in value.corners { write(&code, corner, target + "." + Self.member(corner.base)) }
        case .disc:
            for part in value.corners { write(&code, part, target + "." + Self.member(part.base)) }
            if value.corners.count == 1 { code.line("if (\(target).radius !== 0) \(Self.throwing("typeMismatch", value))") }
        case .temporal where GesTemporalPlan.isDuration(value):
            // The parts the form excludes are zero, and each held part is an integer with its range.
            for excluded in GesTemporalPlan.excluded(value) { code.line("if (\(target).\(Self.member(excluded)) !== 0) \(Self.throwing("outOfRange", value))") }
            for part in value.corners { write(&code, part, target + "." + Self.member(part.base)) }
        case .temporal:
            write(&code, GesTemporalPlan.count(value), target + "." + GesTemporalPlan.countMember(encoding.temporalKind, camel: true))
        case .schema:
            code.line("\(target).__writeFields(writer, paths, at + \(Self.n(value.node + 1))\(Self.nextLevel(value)));")
        case .handle:
            writeHandle(&code, value, target)
        case .union:
            code.line("switch (\(target)) {")
            for (index, alternative) in value.alternatives.enumerated() {
                code.open("case \(Self.quote(Self.member(alternative.label))):")
                code.line("writer.write(\(Self.n(index)), \(width));")
                if alternative.encoding.kind != .nothing { write(&code, alternative, "this." + Self.member(alternative.base)) }
                code.line("break;")
                code.dedent()
            }
            code.open("default:")
            code.line(Self.throwing("unknownTag", value))
            code.close("}")
        default:
            break
        }
    }

    // Writes the wire value of a scalar: a binary64 as its two 32-bit halves, without a bigint.
    static func writeWire(_ value: GesPlanValue, _ wire: String) -> String {
        value.encoding.kind == .float ? "writer.writeBinary64(\(wire));" : "writer.write(\(wire), \(n(value.encoding.width)));"
    }

    // The wire value of a scalar: its index, the binary64 with negative zero made zero, or its mask, after the checks that
    // writing it needs. Locals carry the node.
    func wireExpression(_ code: inout Code, _ value: GesPlanValue, _ target: String) -> String {
        let encoding = value.encoding
        let node = Self.n(value.node)
        switch encoding.kind {
        case .integer where isBig(value) && !encoding.range:
            code.line("if (BigInt.asIntN(64, \(target)) !== \(target)) \(Self.throwing("outOfRange", value))")
            return "BigInt.asUintN(64, \(target))"
        case .integer where isBig(value):
            let lower = Self.bigLiteral(encoding.lower)
            let period = Self.bigLiteral(Self.bigSum(1, encoding.maxIndex))
            if encoding.wrapping { return "(((\(target) - \(lower)) % \(period)) + \(period)) % \(period)" }
            code.line("if (\(target) < \(lower) || \(target) > \(Self.bigLiteral(Self.bigSum(encoding.lower, encoding.maxIndex)))) \(Self.throwing("outOfRange", value))")
            return "\(target) - \(lower)"
        case .integer:
            code.line("if (!Number.isInteger(\(target))) \(Self.throwing("notRepresentable", value))")
            if bigIndex(value) {
                let lower = Self.bigLiteral(encoding.lower)
                let period = Self.bigLiteral(Self.bigSum(1, encoding.maxIndex))
                if encoding.wrapping { return "(((BigInt(\(target)) - \(lower)) % \(period)) + \(period)) % \(period)" }
                code.line("if (\(target) < \(Self.long(encoding.lower)) || \(target) > \(Self.upper(encoding))) \(Self.throwing("outOfRange", value))")
                return "BigInt(\(target)) - \(lower)"
            }
            if encoding.wrapping { return "GesWireRules.wrappedIndex(\(target), \(Self.long(encoding.lower)), \(Self.unsigned(encoding.maxIndex &+ 1)))" }
            code.line("if (\(target) < \(Self.long(encoding.lower)) || \(target) > \(Self.upper(encoding))) \(Self.throwing("outOfRange", value))")
            return encoding.lower == 0 ? target : "\(target) - \(Self.signed(encoding.lower))"
        case .quantized where encoding.wrapping:
            return
                "GesWireRules.wrappedQuantizedIndex(\(target), \(Self.number(encoding.tenPower)), \(Self.number(encoding.numerator)), \(Self.long(encoding.lower)), \(Self.unsigned(encoding.maxIndex &+ 1)), \(Self.path(value)))"
        case .quantized:
            return
                "GesWireRules.quantizedIndex(\(target), \(Self.num(encoding.lowerValue)), \(Self.num(encoding.upperValue)), \(Self.number(encoding.tenPower)), \(Self.number(encoding.numerator)), \(Self.long(encoding.lower)), \(Self.path(value)))"
        case .float:
            code.line("if (Number.isNaN(\(target))) \(Self.throwing("notRepresentable", value))")
            if encoding.range {
                code.line("if (\(target) < \(Self.num(encoding.lowerValue)) || \(target) > \(Self.num(encoding.upperValue))) \(Self.throwing("outOfRange", value))")
            }
            return "\(target) === 0 ? 0 : \(target)"
        case .tag:
            code.line("const tag\(node) = \(tagsArray(value)).indexOf(\(target));")
            code.line("if (tag\(node) < 0) \(Self.throwing("unknownTag", value))")
            return "tag" + node
        default:
            // Flags: one bit per member in declared order, in a bigint beyond 31 members.
            let big = encoding.width > 31
            code.line("let mask\(node) = \(big ? "0n" : "0");")
            code.open("for (const flag\(node) of \(target)) {")
            code.line("const bit\(node) = \(tagsArray(value)).indexOf(flag\(node));")
            code.line("if (bit\(node) < 0) \(Self.throwing("unknownTag", value))")
            code.line(big ? "mask\(node) |= 1n << BigInt(bit\(node));" : "mask\(node) |= 1 << bit\(node);")
            code.close()
            return "mask" + node
        }
    }

    func read(_ code: inout Code, _ value: GesPlanValue, _ target: String) {
        let encoding = value.encoding
        let width = Self.n(encoding.width)
        let max = String(encoding.maxCount)
        let node = Self.n(value.node)
        switch encoding.kind {
        case .boolean:
            code.line("\(target) = reader.read(1, \(Self.path(value))) !== 0;")
        case .integer, .quantized, .float, .tag, .flags:
            let wire = readWire(&code, value)
            code.line("\(target) = \(valueExpression(value, wire));")
        case .text where encoding.tagName:
            code.line("\(target) = GesWireRules.readTagName(reader, \(width), \(max), \(Self.held(target)), \(Self.path(value)));")
        case .text:
            code.line("\(target) = GesWireRules.readText(reader, \(width), \(max), \(Self.held(target)), \(Self.path(value)));")
        case .bytes:
            code.line("\(target) = GesWireRules.readBytes(reader, \(width), \(max), \(Self.path(value)));")
        case .list:
            let element = value.element!
            let name = elementName(value)
            let list = "list" + node
            code.line("const \(list): \(name)[] = [];")
            if value.depth > 0 {
                // The deepest level reads no count, since its List takes no bits.
                code.open("if (level < \(Self.n(value.depth))) {")
            } else {
                code.open("{")
            }
            if encoding.fixed {
                code.line("const count\(node) = \(max);")
            } else {
                code.line("const count\(node) = reader.read(\(width), \(Self.path(value)));")
                code.line("if (count\(node) > \(max)) \(Self.throwing("invalidCount", value))")
            }
            code.open("for (let index\(node) = 0; index\(node) < count\(node); index\(node)++) {")
            if value.item != nil {
                code.line("const item\(node) = new \(name)();")
                code.line("item\(node).__readFields(reader, paths, at + \(Self.n(element.node))\(Self.itemLevel(element)));")
            } else if element.encoding.kind == .schema {
                code.line("const item\(node) = new \(name)();")
                read(&code, element, "item" + node)
            } else {
                code.line("let item\(node): \(name);")
                read(&code, element, "item" + node)
            }
            if value.handleMap {
                code.line("const previous\(node) = \(list)[\(list).length - 1];")
                code.line(
                    "if (previous\(node) !== undefined && \(Self.handleCompare(value, "previous" + node, "item" + node)) >= 0) throw new GesWireError(GesWireError.invalidKeyOrder, \(Self.handleKeyPath(value)));"
                )
            }
            code.line("\(list).push(item\(node));")
            code.close()
            code.close()
            code.line("\(target) = \(list);")
        case .point, .vector:
            // The axes arrive one by one into locals; the value is immutable.
            var axes: [String] = []
            for axis in ["X", "Y", "Z"] {
                guard let plan = value.axes.first(where: { $0.base == axis }) else {
                    axes.append("0")
                    continue
                }
                let local = Self.member(axis) + Self.n(plan.node)
                code.line("let \(local): number;")
                read(&code, plan, local)
                axes.append(local)
            }
            while !axes.isEmpty && axes[axes.count - 1] == "0" { axes.removeLast() }
            code.line("\(target) = new \(encoding.kind == .point ? "GesPoint" : "GesVector")(\(axes.joined(separator: ", ")));")
        case .box:
            // The corners arrive as two Points; the box orders them.
            for corner in value.corners {
                code.line("let \(corner.label)\(node): GesPoint;")
                read(&code, corner, corner.label + node)
            }
            code.line("\(target) = new GesBox(lower\(node), upper\(node));")
        case .disc:
            // The centre and the radius, which a block can leave out; the disc takes the radius's magnitude.
            let hasCenter = value.corners.contains { $0.label == "center" }
            let hasRadius = value.corners.contains { $0.label == "radius" }
            for part in value.corners {
                code.line("let \(part.label)\(node): \(part.label == "center" ? "GesPoint" : "number");")
                read(&code, part, part.label + node)
            }
            code.line("\(target) = new GesDisc(\(hasCenter ? "center" + node : "new GesPoint()"), \(hasRadius ? "radius" + node : "0"));")
        case .temporal where GesTemporalPlan.isDuration(value):
            // The parts in wire order; nonzero parts of different signs are no Duration.
            for part in value.corners {
                code.line("let \(part.label)\(node): number;")
                read(&code, part, part.label + node)
            }
            if let mixed = GesTemporalPlan.mixedSigns(value, node) { code.line("if (\(mixed)) \(Self.throwing("outOfRange", value))") }
            code.line("\(target) = new GesDuration(\(GesTemporalPlan.parts(value, node)));")
        case .temporal:
            code.line("let count\(node): number;")
            read(&code, GesTemporalPlan.count(value), "count" + node)
            code.line("\(target) = \(GesTemporalPlan.typeScriptValue(encoding.temporalKind, "count" + node));")
        case .schema:
            code.line("\(target).__readFields(reader, paths, at + \(Self.n(value.node + 1))\(Self.nextLevel(value)));")
        case .handle:
            readHandle(&code, value, target)
        case .union:
            code.line("const choice\(node) = reader.read(\(width), \(Self.path(value)));")
            if UInt64(value.alternatives.count) &- 1 < Self.full(encoding.width) {
                code.line("if (choice\(node) > \(Self.n(value.alternatives.count - 1))) \(Self.throwing("invalidIndex", value))")
            }
            code.line("\(target) = ([\(value.alternatives.map { Self.quote(Self.member($0.label)) }.joined(separator: ", "))] as const)[choice\(node)]!;")
            if !value.alternatives.contains(where: { $0.encoding.kind != .nothing }) { break }
            code.line("switch (choice\(node)) {")
            for (index, alternative) in value.alternatives.enumerated() where alternative.encoding.kind != .nothing {
                code.open("case \(Self.n(index)): {")
                read(&code, alternative, "this." + Self.member(alternative.base))
                code.line("break;")
                code.close()
            }
            code.line("}")
        default:
            break
        }
    }

    // Reads the wire value of a scalar into a local and checks it; returns the local.
    func readWire(_ code: inout Code, _ value: GesPlanValue) -> String {
        let encoding = value.encoding
        let node = Self.n(value.node)
        let local = "wire" + node
        let width = Self.n(encoding.width)
        if encoding.kind == .float {
            // Without NaN and negative zero, two binary64 wire values are equal exactly when their bits are.
            code.line("const \(local) = reader.readBinary64(\(Self.path(value)));")
            code.line("if (\(encoding.range ? "!Number.isFinite" : "Number.isNaN")(\(local)) || Object.is(\(local), -0)) \(Self.throwing("invalidNumber", value))")
            if encoding.range {
                code.line("if (\(local) < \(Self.num(encoding.lowerValue)) || \(local) > \(Self.num(encoding.upperValue))) \(Self.throwing("outOfRange", value))")
            }
            return local
        }
        let big = wireIsBig(value)
        code.line("const \(local) = reader.\(big ? "readBig" : "read")(\(width), \(Self.path(value)));")
        let largest: UInt64 =
            switch encoding.kind {
            case .tag: UInt64(encoding.tags.count) &- 1
            case .flags: Self.full(encoding.width)
            default: encoding.maxIndex
            }
        if largest < Self.full(encoding.width) {
            code.line("if (\(local) > \(big ? Self.unsigned(largest) + "n" : Self.unsigned(largest))) \(Self.throwing("invalidIndex", value))")
        }
        return local
    }

    // Whether the wire value of a scalar is a bigint: an index beyond 2^53 − 1 or a wide mask. A binary64 is a number.
    func wireIsBig(_ value: GesPlanValue) -> Bool {
        switch value.encoding.kind {
        case .integer: bigIndex(value)
        case .flags: value.encoding.width > 31
        default: false
        }
    }

    // The value of a checked wire value.
    func valueExpression(_ value: GesPlanValue, _ wire: String) -> String {
        let encoding = value.encoding
        switch encoding.kind {
        case .integer where isBig(value) && !encoding.range:
            return "BigInt.asIntN(64, \(wire))"
        case .integer where isBig(value):
            return encoding.lower == 0 ? wire : "\(Self.bigLiteral(encoding.lower)) + \(wire)"
        case .integer where bigIndex(value):
            return "Number(\(Self.bigLiteral(encoding.lower)) + \(wire))"
        case .integer:
            return encoding.lower == 0 ? wire : "\(Self.long(encoding.lower)) + \(wire)"
        case .quantized:
            return "GesWireRules.quantizedValue(\(wire), \(Self.long(encoding.lower)), \(Self.number(encoding.numerator)), \(Self.number(encoding.tenPower)))"
        case .float:
            return wire
        case .tag:
            return "\(tagsArray(value))[\(wire)]!"
        default:
            let node = Self.n(value.node)
            let count = Self.n(value.encoding.tags.count)
            let test = encoding.width > 31 ? "((\(wire) >> BigInt(bit)) & 1n) === 1n" : "((\(wire) >>> bit) & 1) === 1"
            return GesComputedEmitter.replace("new Set(\(tagsArray(value)).filter((_, bit) => bit < \(count) && \(test)))", "bit", "bit" + node)
        }
    }

    // The array of a tag type's or a flag type's members in declared order, whose position is the wire index.
    func tagsArray(_ value: GesPlanValue) -> String { "__" + nestedName(value) }

    // The key member of a handle map's items and the path of the key, where a key out of order is reported.
    static func handleKeyPath(_ map: GesPlanValue) -> String { "paths[at + \(n(map.element!.node + 1))]!" }

    static func handleCompare(_ map: GesPlanValue, _ left: String, _ right: String) -> String {
        let key = member(map.item!.fields[0].base)
        return "\(map.item!.fields[0].value.handleType).compare(\(left).\(key), \(right).\(key))"
    }

    // The plan values of a handle's id, version and part; integers among them are bigints.
    func handleParts(_ value: GesPlanValue) -> (id: GesPlanValue, version: GesPlanValue?, part: GesPlanValue?) {
        let parts = GesCSharpEmitter.handleParts(value)
        big[ObjectIdentifier(parts.id)] = parts.id
        if let version = parts.version { big[ObjectIdentifier(version)] = version }
        if let part = parts.part { big[ObjectIdentifier(part)] = part }
        return parts
    }

    // Writes a handle's id, version and part; a field without a version leaves the handle's out.
    func writeHandle(_ code: inout Code, _ value: GesPlanValue, _ target: String) {
        let (id, version, part) = handleParts(value)
        let node = Self.n(value.node)
        writeHandleKey(&code, id, target + GesCSharpEmitter.idMember(value, camel: true))
        if let version {
            code.line("const version\(node) = \(target).version;")
            code.line("if (version\(node) === undefined) \(Self.throwing("missingVersion", version))")
            if version.encoding.kind == .bytes {
                code.line("writer.writeBytes(version\(node));")
            } else {
                write(&code, version, "version" + node)
            }
        }
        if let part { writeHandleKey(&code, part, target + ".part") }
    }

    func writeHandleKey(_ code: inout Code, _ key: GesPlanValue, _ target: String) {
        if key.encoding.kind != .text {
            write(&code, key, target)
        } else {
            code.line("GesWireRules.writeText(writer, \(target), \(Self.n(key.encoding.width)), \(key.encoding.maxCount), \(Self.path(key)));")
        }
    }

    // The text a read may keep when the bytes say the same; a List's elements start without one.
    static func held(_ target: String, _ member: String = "") -> String { target.hasPrefix("item") ? "undefined" : target + member }

    // Reads a handle into locals and builds it; a text id that equals the held one keeps its string.
    func readHandle(_ code: inout Code, _ value: GesPlanValue, _ target: String) {
        let (id, version, part) = handleParts(value)
        let node = Self.n(value.node)
        readHandleKey(&code, id, "id" + node, Self.held(target, GesCSharpEmitter.idMember(value, camel: true)))
        if GesCSharpEmitter.holdsIdValues(value) { code.line("if (!\(GesCSharpEmitter.idType(value)).isIdText(id\(node))) \(Self.throwing("invalidText", id))") }
        if let version {
            if version.encoding.kind == .bytes {
                code.line("const version\(node) = new Uint8Array(\(version.encoding.maxCount));")
                code.line("reader.readBytes(version\(node), \(Self.path(version)));")
            } else {
                code.line("let version\(node): bigint;")
                read(&code, version, "version" + node)
            }
        }
        if let part { readHandleKey(&code, part, "part" + node, Self.held(target, ".part")) }
        code.line("\(target) = \(Self.handleConstruction(value, version != nil, node));")
    }

    func readHandleKey(_ code: inout Code, _ key: GesPlanValue, _ local: String, _ current: String) {
        if key.encoding.kind == .text {
            code.line("const \(local) = GesWireRules.readText(reader, \(Self.n(key.encoding.width)), \(key.encoding.maxCount), \(current), \(Self.path(key)));")
            return
        }
        code.line("let \(local): bigint;")
        read(&code, key, local)
    }

    // Builds a handle from the locals of its id, version and part, as C# HandleConstruction.
    static func handleConstruction(_ value: GesPlanValue, _ versioned: Bool, _ node: String) -> String {
        let keyed = value.handle!.keyed && versioned
        let version = versioned ? ", version\(node)" : ""
        let rootVersion = keyed ? "" : version
        // A checked id of several values builds without being checked again.
        if GesCSharpEmitter.holdsIdValues(value) {
            return value.handleRoot != nil
                ? "new \(value.handleType)(\(GesCSharpEmitter.handleRootType(value)).__unchecked(id\(node)\(rootVersion)), part\(node)\(keyed ? version : ""))"
                : "\(value.handleType).__unchecked(id\(node)\(version))"
        }
        return value.handleRoot != nil
            ? "new \(value.handleType)(new \(GesCSharpEmitter.handleRootType(value))(id\(node)\(rootVersion)), part\(node)\(keyed ? version : ""))"
            : "new \(value.handleType)(id\(node)\(version))"
    }

    // The nested declarations of a value: tag types, flag types, union alternatives and list items, at file level.
    func declarations(_ code: inout Code, _ value: GesPlanValue) throws(GesGeneratorError) {
        let name = nestedName(value)
        switch value.encoding.kind {
        case .tag:
            if !value.tagType.isEmpty { break }
            code.blank()
            try tagSet(&code, name, value.encoding.tags, "the tags of \(owner).\(Self.member(value.base))", "The tags of `\(owner).\(Self.member(value.base))`")
        case .flags:
            code.blank()
            try tagSet(&code, name, value.encoding.tags, "the flags of \(owner).\(Self.member(value.base))", "The members of the flags `\(owner).\(Self.member(value.base))`")
        case .union:
            code.blank()
            try declare(name, "the alternatives of \(owner).\(Self.member(value.base))")
            code.line("/** The alternatives of `\(owner).\(Self.member(value.base))`, in declared order. */")
            code.line("export type \(name) = \(value.alternatives.map { Self.quote(Self.member($0.label)) }.joined(separator: " | "));")
            for alternative in value.alternatives { try declarations(&code, alternative) }
        case .list:
            if let item = value.item {
                code.blank()
                try record(&code, item, owner + "_" + item.name)
            } else {
                try declarations(&code, value.element!)
            }
        case .schema:
            guard let item = value.item else { break }
            code.blank()
            try record(&code, item, owner + "_" + item.name)
        default:
            break
        }
    }

    // A tag set as a union of string literals, a constant object of its members and the array of their wire order.
    func tagSet(_ code: inout Code, _ name: String, _ tags: [String], _ origin: String, _ summary: String) throws(GesGeneratorError) {
        try declare(name, origin)
        try declare("__" + name, "the wire order of " + origin)
        code.line("/** \(summary), as their names without `#`. */")
        code.line("export type \(name) = \(tags.map(Self.quote).joined(separator: " | "));")
        code.blank()
        code.line("/** \(summary) by name. */")
        code.line("export const \(name) = { \(tags.map { (Self.identifier($0) ? $0 : Self.quote($0)) + ": " + Self.quote($0) }.joined(separator: ", ")) } as const;")
        code.blank()
        code.line("/** @internal \(summary) in declared order, whose position is the wire index. */")
        code.line("export const __\(name): readonly \(name)[] = [\(tags.map(Self.quote).joined(separator: ", "))];")
    }

    // Whether a text is an ASCII identifier: `^[A-Za-z_$][A-Za-z0-9_$]*$`.
    static func identifier(_ text: String) -> Bool {
        let scalars = Array(text.unicodeScalars)
        guard let first = scalars.first, isLetter(first) || first == "_" || first == "$" else { return false }
        return scalars.dropFirst().allSatisfy { isLetter($0) || isDigit($0) || $0 == "_" || $0 == "$" }
    }

    private static func isLetter(_ scalar: Unicode.Scalar) -> Bool { (scalar >= "A" && scalar <= "Z") || (scalar >= "a" && scalar <= "z") }

    private static func isDigit(_ scalar: Unicode.Scalar) -> Bool { scalar >= "0" && scalar <= "9" }

    // A character of a regular-expression word (`\w`) or `$`: generated identifiers are ASCII, and any other scalar counts as a word one.
    private static func isWord(_ scalar: Unicode.Scalar) -> Bool { isLetter(scalar) || isDigit(scalar) || scalar == "_" || scalar == "$" || scalar.value > 127 }

    // Whether the text names `name` as a whole identifier, not after a word character, `$` or `.` and not before a word character
    // or `$`.
    private static func mentions(_ text: [Unicode.Scalar], _ name: [Unicode.Scalar]) -> Bool {
        if name.isEmpty || name.count > text.count { return false }
        var index = 0
        while index + name.count <= text.count {
            if text[index..<(index + name.count)].elementsEqual(name) {
                let before = index > 0 ? text[index - 1] : nil
                let after = index + name.count < text.count ? text[index + name.count] : nil
                let open = before.map { !(isWord($0) || $0 == ".") } ?? true
                let close = after.map { !isWord($0) } ?? true
                if open && close { return true }
            }
            index += 1
        }
        return false
    }

    // Whether code reads a name, rather than holding it in a string literal, such as a tag, or as a member.
    static func reads(_ code: String, _ name: String) -> Bool {
        let source = Array(code.unicodeScalars)
        var text: [Unicode.Scalar] = []
        var index = 0
        while index < source.count {
            var end = index + 1
            if source[index] == "\"" {
                while end < source.count && source[end] != "\"" && source[end] != "\n" { end += source[end] == "\\" ? 2 : 1 }
                if end < source.count && source[end] == "\"" {
                    index = end + 1
                    continue
                }
            }
            text.append(source[index])
            index += 1
        }
        return mentions(text, Array(name.unicodeScalars))
    }

    // Writes a function or method whose parameters that the body does not use start with `_`, as strict compilers require.
    static func function<E: Error>(_ code: inout Code, _ head: String, _ parameters: String, _ result: String, _ body: (inout Code) throws(E) -> Void) throws(E) {
        var inner = GesSchemaPlanner.Code(depth: code.depth + 1)
        try body(&inner)
        let text = inner.text
        var list: [String] = []
        for parameter in split(parameters, ", ") {
            let name = parameter.prefix { $0 != ":" && $0 != " " }
            list.append(reads(text, String(name)) ? parameter : "_" + parameter)
        }
        code.line("\(head)(\(list.joined(separator: ", ")))\(result) {")
        code.raw(text)
        code.line("}")
    }

    // Splits a text at every occurrence of a separator; an empty text has no parts.
    private static func split(_ text: String, _ separator: String) -> [String] {
        if text.isEmpty { return [] }
        let marker = GesComputedEmitter.replace(text, separator, "\u{0}")
        return marker.split(separator: "\u{0}", omittingEmptySubsequences: false).map(String.init)
    }

    static func full(_ width: Int) -> UInt64 { width >= 64 ? UInt64.max : (1 << UInt64(width)) - 1 }

    static func n(_ value: Int) -> String { String(value) }

    static func unsigned(_ value: UInt64) -> String { String(value) }

    // A number literal of a long within ±(2^53 − 1); generated code uses bigints beyond.
    static func long(_ value: Int64) -> String { String(value) }

    static func signed(_ value: Int64) -> String { value < 0 ? "(" + long(value) + ")" : long(value) }

    static func number(_ value: Int64) -> String { String(value) }

    static func upper(_ encoding: GesLayoutEncoding) -> String { bigSum(encoding.lower, encoding.maxIndex) }

    static func bigLiteral(_ value: Int64) -> String { String(value) + "n" }

    static func bigLiteral(_ decimal: String) -> String { decimal + "n" }

    // The exact decimal text of an Int64 plus a UInt64, which may exceed either range.
    static func bigSum(_ lower: Int64, _ add: UInt64) -> String {
        if lower < 0 {
            let magnitude = lower.magnitude
            return add >= magnitude ? String(add - magnitude) : "-" + String(magnitude - add)
        }
        let (sum, overflow) = add.addingReportingOverflow(UInt64(lower))
        return overflow ? addDecimal("18446744073709551616", String(sum)) : String(sum)
    }

    // The sum of two non-negative decimal texts.
    private static func addDecimal(_ a: String, _ b: String) -> String {
        let x = Array(a.utf8.reversed())
        let y = Array(b.utf8.reversed())
        var digits: [UInt8] = []
        var carry = 0
        for index in 0..<max(x.count, y.count) {
            let sum = (index < x.count ? Int(x[index]) - 48 : 0) + (index < y.count ? Int(y[index]) - 48 : 0) + carry
            digits.append(UInt8(sum % 10 + 48))
            carry = sum / 10
        }
        if carry > 0 { digits.append(UInt8(carry + 48)) }
        return String(decoding: digits.reversed(), as: UTF8.self)
    }

    // Whether the magnitude of an integer in decimal text, with an optional leading '-', exceeds 2^53 − 1.
    static func isBeyondSafe(_ decimal: String) -> Bool {
        var digits = Substring(decimal)
        if digits.first == "-" { digits = digits.dropFirst() }
        while digits.count > 1 && digits.first == "0" { digits = digits.dropFirst() }
        let limit = "9007199254740991"
        if digits.count != limit.count { return digits.count > limit.count }
        return limit.utf8.lexicographicallyPrecedes(digits.utf8)
    }

    static func hex64(_ value: UInt64) -> String { "0x" + GesSchemaLayoutJson.hex(value) + "n" }

    // A binary64 literal that reads back as the same value: the shortest round-trip form, or Infinity, -Infinity, NaN, -0.
    // The form is that of .NET: plain digits for decimal exponents from -5 to 14, else scientific with two exponent digits.
    static func num(_ value: Double) -> String {
        if value.isNaN { return "NaN" }
        if value == .infinity { return "Infinity" }
        if value == -.infinity { return "-Infinity" }
        if value == 0 { return value.sign == .minus ? "-0" : "0" }
        let text = value.magnitude.description
        let parts = text.split(separator: "e", omittingEmptySubsequences: false)
        let exponent = parts.count > 1 ? Int(parts[1])! : 0
        let mantissa = parts[0].split(separator: ".", omittingEmptySubsequences: false)
        let whole = String(mantissa[0])
        let fraction = mantissa.count > 1 ? String(mantissa[1]) : ""
        var digits = Array(whole + fraction)
        var point = whole.count + exponent
        while digits.count > 1 && digits.first == "0" {
            digits.removeFirst()
            point -= 1
        }
        while digits.count > 1 && digits.last == "0" { digits.removeLast() }
        let sign = value < 0 ? "-" : ""
        let scientific = point - 1
        if scientific >= 15 || scientific <= -5 {
            let rest = digits.count > 1 ? "." + String(digits[1...]) : ""
            let magnitude = String(abs(scientific))
            return sign + String(digits[0]) + rest + "e" + (scientific < 0 ? "-" : "") + (magnitude.count < 2 ? "0" + magnitude : magnitude)
        }
        if point <= 0 { return sign + "0." + String(repeating: "0", count: -point) + String(digits) }
        if point >= digits.count { return sign + String(digits) + String(repeating: "0", count: point - digits.count) }
        return sign + String(digits[0..<point]) + "." + String(digits[point...])
    }

    static func quote(_ text: String) -> String { GesSchemaPlanner.literal(text, swift: true) }
}
