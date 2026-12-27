// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime

// Writes TypeScript models: an exported class per schema with public properties in declared order, an optional field as
// `T | undefined`, a constructor that takes the fields as one object and fills defaults as the other ports do, value equality
// and the conversions to and from GES values and V1 JSON. A closed Tag and Flags are string-literal unions with a constant
// object of their names, a union is a discriminated union `{ kind, value }` with a constant object of its alternatives, and
// nested declarations stand at file level as `<Record>_<Name>`, since ES modules have no nested types. Integers are `number`s
// where their declared range lies within ±(2^53 − 1) and `bigint`s otherwise. Messages convert to and from GES messages, and
// a message set carries one of its members as a discriminated union with typed handlers.
final class GesTypeScriptModelEmitter {
    typealias Code = GesSchemaPlanner.Code

    // The helper class of the value conversions, which every model file declares.
    static let support = "__GesModels"

    // The members of every model record, which no field may take.
    static let reserved = ["constructor", "equals", "toGesValue", "toStoredValue", "toJson"]

    // The members that every object literal inherits.
    private static let inherited = ["hasOwnProperty", "isPrototypeOf", "propertyIsEnumerable", "toLocaleString", "toString", "valueOf"]

    // Static members that every class has; a schema constant of such a name collides.
    static let staticReserved = ["name", "length", "prototype", "caller", "arguments"]

    let layout: GesModelLayout

    // The file-level names declared so far, with their origin.
    var declared: [String: String] = [:]

    var computed: GesComputedEmitter?

    init(_ layout: GesModelLayout) { self.layout = layout }

    // Options that TypeScript models do not support: they hold their own GES value conversions, embed no schema sources and
    // bind no external types.
    static func checkModelOptions(_ options: GesSchemaGenerateOptions) throws(GesGeneratorError) {
        if options.bindings { throw GesGeneratorError(GesGeneratorError.usage, "TypeScript models bind no external types; --bindings concerns C# and Swift.") }
        if options.documents { throw GesGeneratorError(GesGeneratorError.usage, "TypeScript models read no GES documents; --documents concerns C# and Swift.") }
        if options.stores { throw GesGeneratorError(GesGeneratorError.usage, "TypeScript models declare no stores; --stores concerns C# and Swift.") }
        if !options.useModels.isEmpty {
            throw GesGeneratorError(GesGeneratorError.usage, "TypeScript models share no declarations with another generation; --use-models concerns C# and Swift.")
        }
        if options.schemaSet != nil || options.useSchemaSet != nil {
            throw GesGeneratorError(GesGeneratorError.usage, "TypeScript code embeds no schema sources; schema sets concern C# and Swift.")
        }
        if !options.imports.isEmpty { throw GesGeneratorError(GesGeneratorError.usage, "--import concerns Swift; TypeScript files import what they use.") }
        if options.extendNamespace != nil { throw GesGeneratorError(GesGeneratorError.usage, "Extending namespace components concerns Swift; TypeScript modules have none.") }
        if options.checkedExclusivity { throw GesGeneratorError(GesGeneratorError.usage, "Checked exclusivity concerns Swift classes.") }
    }

    static func emit(_ layout: GesModelLayout, _ options: GesSchemaGenerateOptions) throws(GesGeneratorError) -> GesCodeDocument {
        let emitter = GesTypeScriptModelEmitter(layout)
        try GesModelPlanner.checkProtocols(layout, swift: true)
        try GesModelPlanner.checkDecoders(layout)
        let topLevel = GesModelPlanner.topLevel(layout, swift: true)
        try GesTypeScriptEmitter.checkTopLevel(topLevel)
        let derived = layout.types.contains { !$0.derived.isEmpty }
        if derived { emitter.computed = GesModelPlanner.computedTypeScript(layout, GesTypeScriptEmitter.computedHelper, emitter.big) }
        var document = GesCodeDocument()
        document.header = GesModelPlanner.header(layout)
        document.space = try GesSchemaPlanner.namespace(options.namespace, GesTypeScriptEmitter.keywords)
        document.typeScript = true
        document.holds = "model"
        for type in layout.types {
            document.units.append(
                GesCodeUnit(owner: type.name) { code in
                    if type.kind == .messages { try emitter.messageSet(&code, type) } else { try emitter.record(&code, type) }
                }
            )
        }
        for protocolType in layout.protocols { document.units.append(GesCodeUnit(owner: protocolType.name) { code in try emitter.interface(&code, protocolType) }) }
        for handle in layout.handles {
            document.units.append(
                GesCodeUnit(owner: GesModelPlanner.handleName(handle.name), write: { code in try GesTypeScriptHandles.handle(&code, layout.handles, handle, emitter.declare) }, handle: handle.name)
            )
        }
        for set in GesModelPlanner.tagSets(layout) {
            document.units.append(GesCodeUnit(owner: set.name) { code in try emitter.names(&code, set.name, set.tags, "the tag set :\(set.name)", "The tags of the tag set `:\(set.name)`") })
        }
        for union in GesModelPlanner.unions(layout) {
            document.units.append(GesCodeUnit(owner: union.union) { code in try emitter.declarations(&code, union, union.union, union.union) })
        }
        let uses = Uses(layout)
        document.units.append(
            GesCodeUnit(owner: "") { code in
                try emitter.declare(Self.support, "the helper of the value conversions")
                GesTypeScriptModelSupport.write(&code, uses.messages, uses.geometry, uses.handles, uses.handleMaps, uses.flags, uses.spatial, uses.failures)
            }
        )
        if derived {
            document.units.append(
                GesCodeUnit(owner: "") { code in
                    try emitter.declare(GesTypeScriptEmitter.computedHelper, "the helper of computed fields")
                    try emitter.declare(GesTypeScriptEmitter.computedHelper + "Value", "the values of computed fields")
                    GesComputedLibrary.writeTypeScript(
                        &code,
                        GesTypeScriptEmitter.computedHelper,
                        true,
                        GesComputedEmitter.usesMath(layout.types.map(\.derived)),
                        GesComputedEmitter.usesSpatial(layout.types.map(\.derived)),
                        GesComputedEmitter.usesIntegers(layout.types.map(\.derived)),
                        true,
                        temporal: GesComputedEmitter.usesTemporal(layout.types.map(\.derived))
                    )
                }
            )
        }
        return document
    }

    // What the models of a layout hold, which decides the sections of the helper class.
    final class Uses {
        var messages = false
        var geometry = false
        var handles = false
        var handleMaps = false
        var flags = false
        var spatial = false
        let failures: Bool

        init(_ layout: GesModelLayout) {
            messages = layout.types.contains { $0.kind != .schema }
            failures = GesModelPlanner.usesFailures(layout)
            for type in layout.types {
                for field in GesModelPlanner.fields(type) { visit(field.value) }
            }
            spatial = layout.types.contains { $0.computed.contains { $0.isSpatial } }
        }

        func visit(_ value: GesModelPlanValue) {
            switch value.kind {
            case .box, .disc, .poly: geometry = true
            case .handle: handles = true
            case .handleMap:
                handles = true
                handleMaps = true
            case .flags: flags = true
            default: break
            }
            if let element = value.element { visit(element) }
            if let key = value.key { visit(key) }
            for alternative in value.alternatives { visit(alternative) }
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

    // The object that gives no field: `{}` inherits members, so a field with the name of one needs an object without them.
    static func empty(_ fields: [GesModelPlanField]) -> String {
        fields.contains { inherited.contains(member($0.base)) } ? "Object.create(null)" : "{}"
    }

    static func quote(_ text: String) -> String { GesTypeScriptEmitter.quote(text) }

    static func n(_ value: Int) -> String { String(value) }

    static func n(_ value: Int64) -> String { String(value) }

    static func identifier(_ text: String) -> Bool {
        let scalars = Array(text.unicodeScalars)
        guard let first = scalars.first, isIdentifierStart(first) else { return false }
        return scalars.dropFirst().allSatisfy { isIdentifierStart($0) || ($0.value >= 48 && $0.value <= 57) }
    }

    private static func isIdentifierStart(_ scalar: Unicode.Scalar) -> Bool {
        let value = scalar.value
        return (value >= 65 && value <= 90) || (value >= 97 && value <= 122) || value == 95 || value == 36
    }

    // A comment's text, which must not end the comment early.
    static func comment(_ text: String) -> String { GesComputedEmitter.replace(text, "*/", "*\\/") }

    // Whether an integer is a bigint: unless both bounds are literals within ±(2^53 − 1).
    func big(_ value: GesModelPlanValue) -> Bool {
        if value.kind != .number || !value.model.integer { return false }
        guard let lower = Self.bound(value.model.lower), let upper = Self.bound(value.model.upper) else { return true }
        return !(lower >= -Self.maxSafe && upper <= Self.maxSafe)
    }

    static let maxSafe = 9007199254740991.0

    // A bound that is a canonical decimal, not a parameter's name.
    static func bound(_ bound: String?) -> Double? {
        guard let bound, let first = bound.unicodeScalars.first, first == "-" || (first.value >= 48 && first.value <= 57) else { return nil }
        return Double(bound)
    }

    // The file-level name of a closed Tag, Flags or union: a named tag set or union by its name, a type within a named union
    // after that union, any other after the record that holds it.
    static func name(_ value: GesModelPlanValue, _ owner: String) -> String {
        if !value.tagSet.isEmpty { return value.tagSet }
        if value.kind == .union && !value.union.isEmpty { return value.union }
        if value.inUnion && !value.holder.isEmpty { return GesComputedEmitter.replace(value.holder, ".", "_") + value.nested }
        return owner + "_" + value.nested
    }

    func type(_ value: GesModelPlanValue, _ owner: String) -> String { plain(value, owner) + (value.nullable ? " | undefined" : "") }

    func plain(_ value: GesModelPlanValue, _ owner: String) -> String {
        switch value.kind {
        case .boolean: "boolean"
        case .number: big(value) ? "bigint" : "number"
        case .tag: value.closedTag ? Self.name(value, owner) : "string"
        case .text: "string"
        case .bytes: "Uint8Array"
        case .list: Self.array(type(value.element!, owner))
        case .values: "GesValue[]"
        case .map: "GesValueMap"
        case .typeValue: "GesTypeReference"
        case .handler: "GesMessageSignature"
        case .handlerSet: "GesHandlerSet"
        case .dependent: "GesValue"
        case .dice: "number[]"
        case .point: "GesPoint"
        case .vector: "GesVector"
        case .box: "GesBox"
        case .poly: "GesPoly"
        case .disc: "GesDisc"
        case .temporal: GesTemporalPlan.typeName(value.model.temporal)
        case .schema: value.model.schema
        case .handle: GesModelPlanner.handleName(value.model.handle)
        case .handleMap: "[\(plain(value.key!, owner)), \(type(value.element!, owner))][]"
        case .flags: "Set<\(Self.name(value, owner))>"
        case .nothing: "undefined"
        case .failure: value.hasDetails ? "GesModelFailure<\(plain(value.alternatives[0], owner)), \(plain(value.alternatives[1], owner))>" : plain(value.alternatives[0], owner)
        default: Self.name(value, owner)
        }
    }

    static func array(_ element: String) -> String { (includes(element, " | ") ? "(" + element + ")" : element) + "[]" }

    // The value of a field that its constructor parameter leaves out, where the field has no default: empty for a list, bytes,
    // Dice, Flags, a handle Map, free data in a List and a handler set, nothing for a dependent value; nil where it is required.
    static func zero(_ value: GesModelPlanValue) -> String? {
        if value.nullable { return nil }
        switch value.kind {
        case .list, .dice, .handleMap, .values: return "[]"
        case .bytes: return "new Uint8Array(0)"
        case .flags: return "new Set()"
        case .handlerSet: return "new GesHandlerSet([])"
        case .dependent: return "GesValue.nothing"
        default: return nil
        }
    }

    // A literal default as a native value; a record calls the constructor of its model with the fields the literal names.
    func native(_ value: GesModelPlanValue, _ fallback: GesLayoutDefault, _ owner: String) -> String {
        if GesModelPlanner.fill(value, fallback) {
            return "Array.from({ length: \(value.model.max!) }, (): \(type(value.element!, owner)) => \(native(value.element!, fallback, owner)))"
        }
        switch fallback.kind {
        case .boolean: return fallback.boolean ? "true" : "false"
        case .text where value.kind == .temporal: return "\(GesTemporalPlan.typeName(value.model.temporal)).parse(\(Self.quote(fallback.value)))!"
        case .tag, .text: return Self.quote(fallback.value)
        case .record: return recordNative(value, fallback)
        case .empty: return value.kind == .map ? "new GesValueMap([], [])" : "[]"
        default: return GesModelPlanner.number(value, fallback) + (big(value) ? "n" : "")
        }
    }

    func recordNative(_ value: GesModelPlanValue, _ fallback: GesLayoutDefault) -> String {
        let schema = value.model.schema
        if layout.type(schema).fields.isEmpty { return "new \(schema)()" }
        let entries = GesModelPlanner.entries(layout, value, fallback)
        return "new \(schema)({ \(entries.map { "\(Self.member($0.field.base)): \(native($0.field.value, $0.value, schema))" }.joined(separator: ", ")) })"
    }

    static func unit(_ value: GesModelPlanValue) -> String { "GesQuantityUnit." + value.model.unit }

    // The version kind of a handle type, which decides whether its model drops a version.
    func versioned(_ handle: String) -> Bool { GesTypeScriptHandles.versionType(layout.handles.first { $0.name == handle }!.version) != nil }

    // Converts a native value to a GES value; `stored` names the Boolean that chooses a nested record's stored value.
    func encode(_ value: GesModelPlanValue, _ owner: String, _ expression: String, _ stored: String, _ depth: Int = 0, _ nullable: Bool = true) -> String {
        let support = Self.support
        let v = "v" + Self.n(depth)
        if nullable && value.nullable { return "\(support).present(\(expression), (\(v)) => \(encode(value, owner, v, stored, depth + 1, false)))" }
        switch value.kind {
        case .boolean: return "GesValue.boolean(\(expression))"
        case .number where value.model.type == "Percentage": return "GesValue.percentage(\(expression))"
        case .number where value.model.integer:
            return big(value) ? "GesValue.integer(\(expression), \(Self.unit(value)))" : "\(support).integerValue(\(expression), \(Self.unit(value)))"
        case .number: return "GesValue.float(\(expression), \(Self.unit(value)))"
        case .text: return "GesValue.text(\(expression))"
        case .tag: return "\(support).tagValue(\(expression))"
        case .bytes: return "GesValue.bytes(\(expression))"
        case .list: return "GesValue.list(\(expression).map((\(v)) => \(encode(value.element!, owner, v, stored, depth + 1))))"
        case .dice: return "\(support).diceValue(\(expression))"
        case .values: return "GesValue.list(\(expression))"
        case .map: return "\(support).mapValue(\(expression))"
        case .typeValue: return "GesValue.type(\(expression))"
        case .handler: return "GesValue.handler(\(expression))"
        case .handlerSet: return "GesValue.handlerSet(\(expression))"
        case .dependent: return expression
        case .point: return "\(support).pointValue(\(expression), \(Self.unit(value)))"
        case .vector: return "\(support).vectorValue(\(expression), \(Self.unit(value)))"
        case .box: return "\(support).boxValue(\(expression), \(Self.unit(value)))"
        case .disc: return "\(support).discValue(\(expression), \(Self.unit(value)))"
        case .poly: return "\(support).polyValue(\(expression), \(Self.unit(value)))"
        case .temporal: return "GesValue.\(GesTemporalPlan.camel(value.model.temporal))(\(expression))"
        case .schema: return "\(expression).__value(\(stored))"
        case .handle:
            return versioned(value.model.handle) && !value.model.versioned
                ? "GesValue.handle(\(expression).withoutVersion().toGesHandle())"
                : "GesValue.handle(\(expression).toGesHandle())"
        case .handleMap:
            return "\(support).handleMapValue(\(expression), (\(v)) => \(encode(value.key!, owner, v, stored, depth + 1)), (\(v)) => \(encode(value.element!, owner, v, stored, depth + 1)))"
        case .flags: return "\(support).flagsValue(\(expression), \(Self.name(value, owner)))"
        case .nothing: return "GesValue.nothing"
        case .failure where value.hasDetails: return "\(support).failureValue(\(expression).tag, \(encode(value.alternatives[1], owner, expression + ".details", stored, depth)))"
        case .failure: return "\(support).failureValue(\(expression))"
        default: return "\(Self.name(value, owner)).__value(\(expression), \(stored))"
        }
    }

    // Reads a GES value as a native value, or throws GesWireError at `path`; `expression` is evaluated more than once, so it
    // is a name.
    func read(_ value: GesModelPlanValue, _ owner: String, _ expression: String, _ path: String, _ depth: Int = 0, _ nullable: Bool = true) -> String {
        let support = Self.support
        if nullable && value.nullable { return "(\(value.takesFailure ? "\(support).absent(\(expression))" : "\(expression).isNothing") ? undefined : \(read(value, owner, expression, path, depth, false)))" }
        switch value.kind {
        case .boolean: return "\(support).readBoolean(\(expression), \(path))"
        case .number where value.model.type == "Percentage": return "\(support).readPercentage(\(expression), \(path))"
        case .number where value.model.integer: return "\(support).\(big(value) ? "readBigInteger" : "readInteger")(\(expression), \(path), \(Self.unit(value)))"
        case .number: return "\(support).readNumber(\(expression), \(path), \(Self.unit(value)))"
        case .text: return "\(support).readText(\(expression), \(path))"
        case .tag where value.closedTag: return "\(support).readClosedTag(\(expression), \(path), \(Self.name(value, owner)))"
        case .tag: return "\(support).readTag(\(expression), \(path))"
        case .bytes: return "\(support).readBytes(\(expression), \(path))"
        case .list: return "\(support).readList(\(expression), \(path), \(lambda(value.element!, owner, depth)))"
        case .dice: return "\(support).readDice(\(expression), \(path))"
        case .values: return "\(support).readValues(\(expression), \(path))"
        case .map: return "\(support).readMap(\(expression), \(path))"
        case .typeValue: return "\(support).readType(\(expression), \(path))"
        case .handler: return "\(support).readHandler(\(expression), \(path))"
        case .handlerSet: return "\(support).readHandlerSet(\(expression), \(path))"
        case .dependent: return expression
        case .point: return "\(support).readPoint(\(expression), \(path), \(Self.unit(value)))"
        case .vector: return "\(support).readVector(\(expression), \(path), \(Self.unit(value)))"
        case .box: return "\(support).readBox(\(expression), \(path), \(Self.unit(value)))"
        case .disc: return "\(support).readDisc(\(expression), \(path), \(Self.unit(value)))"
        case .poly: return "\(support).readPoly(\(expression), \(path), \(Self.unit(value)))"
        case .temporal: return "(\(expression).\(GesTemporalPlan.camel(value.model.temporal))Value ?? \(support).fail(\(expression), \(path)))"
        case .schema: return "\(value.model.schema).__read(\(expression), \(path))"
        case .handle: return handle(value, expression, path)
        case .handleMap: return "\(support).readHandleMap(\(expression), \(path), \(lambda(value.key!, owner, depth)), \(lambda(value.element!, owner, depth)))"
        case .flags: return "\(support).readFlags(\(expression), \(path), \(Self.name(value, owner)))"
        case .nothing: return "\(support).readNothing(\(expression), \(path))"
        case .failure: return "\(support).\(value.hasDetails ? "readReason" : "readFailure")(\(expression), \(path), \(value.alternatives.map { lambda($0, owner, depth) }.joined(separator: ", ")))"
        default: return "\(Self.name(value, owner)).__read(\(expression), \(path))"
        }
    }

    // A read of a handle: one of its type, with a version where the field carries it, and without one where the type has one
    // and the field does not.
    func handle(_ value: GesModelPlanValue, _ expression: String, _ path: String) -> String {
        let type = GesModelPlanner.handleName(value.model.handle)
        let versioned = self.versioned(value.model.handle)
        let read = "\(Self.support).readHandle(\(expression), \(path), \(type).matching, \(versioned && value.model.versioned ? "true" : "false"))"
        return versioned && !value.model.versioned ? read + ".withoutVersion()" : read
    }

    // A function that reads an element at its path, whose path parameter starts with `_` where the read does not use it.
    func lambda(_ value: GesModelPlanValue, _ owner: String, _ depth: Int) -> String {
        let x = "x" + Self.n(depth)
        let p = "p" + Self.n(depth)
        let body = read(value, owner, x, p, depth + 1)
        let path = GesTypeScriptEmitter.reads(body, p) ? p : "_" + p
        return "(\(x): GesValue, \(path): string) => \(body)"
    }

    // Whether two native values are equal, as a TypeScript condition.
    func equal(_ value: GesModelPlanValue, _ owner: String, _ left: String, _ right: String, _ depth: Int = 0, _ nullable: Bool = true) -> String {
        switch value.kind {
        case .boolean, .number, .text, .tag, .nothing: return "\(left) === \(right)"
        case .failure where !value.hasDetails: return "\(left) === \(right)"
        default: break
        }
        let support = Self.support
        let x = "x" + Self.n(depth)
        let y = "y" + Self.n(depth)
        if nullable && value.nullable { return "\(support).sameOptional(\(left), \(right), (\(x), \(y)) => \(equal(value, owner, x, y, depth + 1, false)))" }
        switch value.kind {
        case .bytes: return "GesWireRules.sameBytes(\(left), \(right))"
        case .list: return "\(support).sameList(\(left), \(right), (\(x), \(y)) => \(equal(value.element!, owner, x, y, depth + 1)))"
        case .dice: return "\(support).sameList(\(left), \(right), (\(x), \(y)) => \(x) === \(y))"
        case .values: return "\(support).sameList(\(left), \(right), (\(x), \(y)) => \(x).equals(\(y)))"
        case .handleMap: return "\(support).sameEntries(\(left), \(right), (\(x), \(y)) => \(equal(value.element!, owner, x, y, depth + 1)))"
        case .flags: return "\(support).sameSet(\(left), \(right))"
        case .union: return "\(Self.name(value, owner)).__equal(\(left), \(right))"
        case .failure: return "\(left).tag === \(right).tag && \(equal(value.alternatives[1], owner, left + ".details", right + ".details", depth + 1))"
        default: return "\(left).equals(\(right))"
        }
    }

    // The interface of a schema whose fields others take unchanged with `with`.
    func interface(_ code: inout Code, _ protocolType: GesModelProtocol) throws(GesGeneratorError) {
        let name = GesModelPlanner.protocolName(layout, protocolType.name, swift: true)
        try declare(name, "the interface of :" + protocolType.name)
        let refines = protocolType.takes.map { GesModelPlanner.protocolName(layout, $0, swift: true) }
        code.line("/** The fields of the schema `:\(protocolType.name)`, which every model type that takes them unchanged with `with` has. */")
        code.open("export interface \(name)\(refines.isEmpty ? "" : " extends " + refines.joined(separator: ", ")) {")
        var holder = GesModelType()
        holder.name = protocolType.name
        holder.fields = protocolType.fields
        for field in GesModelPlanner.fields(holder) {
            code.line("/** `\(Self.comment(field.field.name + ": " + GesModelPlanner.describe(layout, field.field)))`. */")
            code.line("readonly \(Self.member(field.base)): \(type(field.value, protocolType.name));")
        }
        code.close()
    }

    // A record: a schema or a message, with its constants, fields, computed fields, constructor, equality and conversions, and
    // after it the declarations of its nested types.
    func record(_ code: inout Code, _ type: GesModelType) throws(GesGeneratorError) {
        let name = type.name
        let message = type.kind == .message
        let fields = GesModelPlanner.fields(type)
        var names: [(name: String, origin: String)] = []
        for reserved in Self.reserved { names.append((reserved, "the generated member " + reserved)) }
        if message { names.append(("toMessage", "the generated member toMessage")) }
        for field in fields { names.append((Self.member(field.base), (field.tag ? "the tag " : "the field ") + field.field.name)) }
        GesComputedEmitter.names(type.derived, name, swift: true, &names)
        try GesSchemaPlanner.unique(name, names)
        var statics: [(name: String, origin: String)] = [
            ("schemaHash", "the schema hash"), ("__names", "the generated member __names"), ("__read", "the generated member __read"),
        ]
        if message {
            statics.append(("fromMessage", "the generated member fromMessage"))
            statics.append(("__readMessage", "the generated member __readMessage"))
        } else {
            statics.append(("schemaName", "the schema name"))
            statics.append(("fromGesValue", "the generated member fromGesValue"))
            statics.append(("fromJson", "the generated member fromJson"))
            if !type.computed.isEmpty { statics.append(("__keys", "the generated member __keys")) }
        }
        for conversion in type.conversions { statics.append(("from" + conversion.source, "the conversion from :" + conversion.source)) }
        for field in fields where field.field.defaultValue?.kind == .record {
            statics.append((GesSchemaPlanner.privateName(field.base, "default"), "the record default of " + field.field.name))
            statics.append((GesSchemaPlanner.privateName(field.base, "held"), "the record default of " + field.field.name))
        }
        for constant in type.constants {
            if Self.staticReserved.contains(constant.name) {
                throw GesGeneratorError(GesGeneratorError.nameCollision, "In '\(name)', the let \(constant.name) takes the name of a member that every TypeScript class has.")
            }
            statics.append((constant.name, "the let " + constant.name))
        }
        try GesSchemaPlanner.unique(name, statics)
        try declare(name, message ? "the message \(type.declared)" : "the schema :\(type.declared)")
        let adopted = GesModelPlanner.adopted(layout, type, swift: true)
        code.line(
            message
                ? "/** The model of the message `\(type.declared)`: its arguments and a Boolean per tag, a plain value that is never encoded. */"
                : "/** The model of the schema `:\(type.declared)`: a plain value that is never encoded. */"
        )
        code.open("export class \(name)\(adopted.isEmpty ? "" : " implements " + adopted.joined(separator: ", ")) {")
        code.line(
            message
                ? "/** The hash of the message `\(type.declared)`, which wire code of it carries too; a test that compares it notices stale generated code. */"
                : "/** The hash of the schema `:\(type.declared)`, which wire records of it carry too; a test that compares it notices stale generated code. */"
        )
        code.line("static readonly schemaHash: bigint = \(GesTypeScriptEmitter.hex64(type.hash));")
        if !message {
            code.line("/** The name of the schema `:\(type.declared)`, which a resolver that answers this model names. */")
            code.line("static readonly schemaName = \(Self.quote(type.declared));")
        }
        GesTypeScriptEmitter.lets(&code, type.constants)
        Self.fieldNames(&code, type, fields)
        for field in fields {
            code.line("/** `\(Self.comment(field.field.name + ": " + GesModelPlanner.describe(layout, field.field)))`. */")
            code.line("\(Self.member(field.base)): \(self.type(field.value, name));")
        }
        computed?.members(&code, name, type.derived, "")
        constructor(&code, type, fields, nil)
        equality(&code, name, fields, nil)
        if message { messageConversions(&code, type, fields) } else { conversions(&code, type, fields) }
        readRecord(&code, type, fields, nil)
        recordDefaults(&code, type, fields)
        code.close()
        for field in fields { try declarations(&code, field.value, name, nil) }
    }

    // The field names in declared order, which reading checks the keys of a Map against, and with the computed fields those
    // that a value carries.
    static func fieldNames(_ code: inout Code, _ type: GesModelType, _ fields: [GesModelPlanField]) {
        code.line("/** @internal The fields in declared order. */")
        code.line("static readonly __names: readonly string[] = [\(fields.map { quote($0.field.name) }.joined(separator: ", "))];")
        if type.kind != .schema || type.computed.isEmpty { return }
        code.line("/** @internal The fields and then the computed fields, as a value carries them. */")
        code.line("static readonly __keys: readonly string[] = [...\(type.name).__names, \(type.computed.map { quote($0.name) }.joined(separator: ", "))];")
    }

    // The constructor, which takes the fields as one object: a field without a default and without a value of its own is
    // required, a field with a default takes it where the object leaves the field out, and a field that names a sibling
    // takes that sibling's value. A message set takes its carried message first.
    func constructor(_ code: inout Code, _ type: GesModelType, _ fields: [GesModelPlanField], _ carried: String?) {
        let name = type.name
        var parameters: [String] = []
        var required = false
        for field in fields {
            let member = Self.member(field.base)
            let sibling = GesModelPlanner.sibling(fields, field) != nil
            if !sibling && field.field.defaultValue == nil && Self.zero(field.value) == nil && !field.value.nullable {
                required = true
                parameters.append("\(member): \(self.type(field.value, name))")
            } else {
                parameters.append("\(member)?: \(plain(field.value, name)) | undefined")
            }
        }
        let siblings = fields.contains { GesModelPlanner.sibling(fields, $0) != nil }
        code.blank()
        code.line("/**")
        code.line(carried != nil ? " * Creates a set that carries a message, with its parameters." : " * Creates a record from its fields.")
        if carried != nil { code.line(" * @param message - The carried message.") }
        if !fields.isEmpty {
            code.line(
                " * @param fields - The \(carried != nil ? "parameters" : "fields"); one left out is undefined, a list empty and one with a default takes it\(siblings ? ", where one that names a sibling takes the sibling's value" : "")."
            )
        }
        code.line(" */")
        var list: [String] = []
        if let carried { list.append("message: \(carried)") }
        if !fields.isEmpty { list.append("fields: { \(parameters.joined(separator: "; ")) }\(required ? "" : " = " + Self.empty(fields))") }
        code.open("constructor(\(list.joined(separator: ", "))) {")
        if carried != nil { code.line("this.message = message;") }
        for index in GesModelPlanner.readOrder(fields) {
            let field = fields[index]
            let member = Self.member(field.base)
            let assigned: String
            if let named = GesModelPlanner.sibling(fields, field) {
                assigned = "fields.\(member) ?? this.\(Self.member(fields[named].base))"
            } else if let fallback = field.field.defaultValue {
                assigned =
                    field.value.nullable
                    ? "\(Self.quote(member)) in fields ? fields.\(member) : \(native(field.value, fallback, name))" : "fields.\(member) ?? \(native(field.value, fallback, name))"
            } else if let zero = Self.zero(field.value) {
                assigned = "fields.\(member) ?? \(zero)"
            } else {
                assigned = "fields.\(member)"
            }
            code.line("this.\(member) = \(assigned);")
        }
        code.close()
    }

    // Value equality over every field, and the carried message of a set.
    func equality(_ code: inout Code, _ name: String, _ fields: [GesModelPlanField], _ carried: String?) {
        var terms: [String] = []
        if let carried { terms.append("\(carried).__equal(this.message, other.message)") }
        for field in fields { terms.append(equal(field.value, name, "this." + Self.member(field.base), "other." + Self.member(field.base))) }
        code.blank()
        code.line("/** Whether another instance holds equal values; numbers compare by value, lists element by element and handles by identity. */")
        code.open("equals(other: \(name)): boolean {")
        if terms.isEmpty {
            code.line("return other instanceof \(name);")
        } else {
            code.line("return (")
            code.line("    this === other ||")
            for index in terms.indices { code.line("    \(index == 0 ? "(" : "")\(terms[index])\(index == terms.count - 1 ? ")" : " &&")") }
            code.line(");")
        }
        code.close()
    }

    // The GES value conversions of a schema's model: the full and the stored value, V1 JSON and the projections.
    func conversions(_ code: inout Code, _ type: GesModelType, _ fields: [GesModelPlanField]) {
        let name = type.name
        let support = Self.support
        code.blank()
        code.line("/** The record as a plain GES Record of its fields, as `GesSchemaValues` decodes the bytes of the record, with the computed fields at every depth. */")
        code.line("toGesValue(): GesValue {")
        code.line("    return this.__value(false);")
        code.line("}")
        code.blank()
        code.line("/**")
        code.line(" * The record as a plain GES Record of only its stored fields, at every depth, as an internal store keeps it: the value a")
        code.line(" * resolver answers. The host computes the computed fields.")
        code.line(" */")
        code.line("toStoredValue(): GesValue {")
        code.line("    return this.__value(true);")
        code.line("}")
        code.blank()
        code.line("/**")
        code.line(" * The record's full value as compact V1 value JSON (specs/MessageFormat.md).")
        code.line(" * @throws {@link GesMessageFormatError} for a value without a portable JSON form.")
        code.line(" */")
        code.line("toJson(): string {")
        code.line("    return this.toGesValue().toJson();")
        code.line("}")
        code.blank()
        code.line("/**")
        code.line(" * Reads a Record of this schema, or a Map of only its fields, as `GesSchemaValues` encodes it; computed fields it carries")
        code.line(" * are ignored and fields it leaves out take their defaults.")
        code.line(" * @throws {@link GesWireError} with `wire.typeMismatch`, `wire.nothingValue` or `wire.missingField` at the path of a field that does not convert.")
        code.line(" */")
        code.line("static fromGesValue(value: GesValue): \(name) {")
        code.line("    return \(name).__read(value, \"\");")
        code.line("}")
        code.blank()
        code.line("/**")
        code.line(" * Reads V1 value JSON of a Record of this schema.")
        code.line(" * @throws {@link GesMessageFormatError} for invalid JSON, or {@link GesWireError} for a value that does not convert.")
        code.line(" */")
        code.line("static fromJson(json: string): \(name) {")
        code.line("    return \(name).fromGesValue(GesValue.fromJson(json));")
        code.line("}")
        for conversion in type.conversions {
            let paths = conversion.paths.map { "[" + $0.map { Self.quote($0) }.joined(separator: ", ") + "]" }.joined(separator: ", ")
            code.blank()
            code.line("/** Narrows a `:\(conversion.source)` to this projection: every taken field along its path, absent where an optional Record on the path is absent. */")
            code.open("static from\(conversion.source)(source: \(conversion.source)): \(name) {")
            code.line("return \(name).__read(\(support).select(source.__value(false), \(Self.quote(type.declared)), \(name).__names, [\(paths)]), \"\");")
            code.close()
        }
        let absentable = GesModelPlanner.absentable(type, fields)
        let values = fields.map { encode($0.value, name, "this." + Self.member($0.base), "stored") }
        code.blank()
        code.line("/** @internal The full value, or with `stored` the value without computed fields at every depth. */")
        let computed = self.computed
        GesTypeScriptEmitter.function(&code, "__value", "stored: boolean", ": GesValue") { inner in
            let keys = "\(name).__\(!type.computed.isEmpty ? "keys" : "names")"
            let absent = absentable.map { Self.n($0) }.joined(separator: ", ")
            let record = "\(support).record(\(Self.quote(type.declared)), \(keys), values, [\(absent)])"
            if values.isEmpty && type.computed.isEmpty {
                inner.line("return GesValue.record(\(Self.quote(type.declared)), []);")
                return
            }
            inner.line("const values: GesValue[] = [")
            for value in values { inner.line("    \(value),") }
            inner.line("];")
            if !type.computed.isEmpty {
                inner.line("if (stored) return \(support).record(\(Self.quote(type.declared)), \(name).__names, values, [\(absent)]);")
                for field in type.computed {
                    let unit = "GesQuantityUnit." + GesSchemaLayoutBuilder.unitName(field.kind, field.unit)
                    let exact = computed!.valueOf("this", name, field)
                    inner.line(
                        field.isSpatial
                            ? "values.push(\(support).spatialValue(\(exact), \(unit)));"
                            : "values.push(\(GesTypeScriptEmitter.computedHelper).gesValue(\(exact), \(unit)));"
                    )
                }
            }
            inner.line("return \(record);")
        }
    }

    // Reads a Record of the type's fields: each in read order with its default, then the record; a set takes its carried
    // message too.
    func readRecord(_ code: inout Code, _ type: GesModelType, _ fields: [GesModelPlanField], _ carried: String?) {
        let name = type.name
        let support = Self.support
        code.blank()
        code.line("/** @internal Reads a Record or a Map of the fields, or throws GesWireError at the path of a field that does not convert. */")
        let parameters = "value: GesValue, path: string" + (carried.map { ", message: \($0)" } ?? "")
        GesTypeScriptEmitter.function(&code, "static __read", parameters, ": " + name) { inner in
            let checks = packedChecks(type, fields)
            inner.line(
                fields.isEmpty
                    ? "\(support).fields(value, \(Self.quote(type.declared)), \(name).__names, path);"
                    : "const fields = \(support).fields(value, \(Self.quote(type.declared)), \(name).__names, path);"
            )
            for index in GesModelPlanner.readOrder(fields) {
                let field = fields[index]
                let literal = Self.quote(field.field.name)
                let held = "value" + Self.n(index)
                let missing = field.value.nullable ? "fields.get(\(literal)) ?? GesValue.nothing" : "\(support).required(fields, \(literal), path)"
                inner.line("const \(held) = \(self.held(type, fields, index, missing));")
                inner.line("const field\(Self.n(index)) = \(read(field.value, name, held, "\(support).path(path, \(literal))"));")
                if let check = checks[index] {
                    inner.line("if (!(\(GesComputedEmitter.replace(check, "@", "field" + Self.n(index))))) throw new GesWireError(GesWireError.outOfRange, \(support).path(path, \(literal)));")
                }
            }
            var arguments: [String] = []
            if carried != nil { arguments.append("message") }
            if !fields.isEmpty {
                var entries: [String] = []
                for index in fields.indices { entries.append("\(Self.member(fields[index].base)): field\(Self.n(index))") }
                arguments.append("{ " + entries.joined(separator: ", ") + " }")
            }
            let kept = GesModelPlanner.kept(fields)
            if kept.isEmpty {
                inner.line("return new \(name)(\(arguments.joined(separator: ", ")));")
            } else {
                inner.line("const record = new \(name)(\(arguments.joined(separator: ", ")));")
                for index in kept { inner.line("record.\(Self.member(fields[index].base)) = field\(Self.n(index));") }
                inner.line("return record;")
            }
        }
    }

    // The GES value that a field left out of a Record or Map takes: its literal default, the value read for the sibling it
    // names, or else `missing`. A record default reads the value its class builds once.
    func held(_ type: GesModelType, _ fields: [GesModelPlanField], _ index: Int, _ missing: String) -> String {
        let field = fields[index]
        let key = "fields.get(\(Self.quote(field.field.name)))"
        guard let fallback = field.field.defaultValue else { return missing }
        switch fallback.kind {
        case .field: return "\(key) ?? value\(Self.n(GesModelPlanner.sibling(fields, field)!))"
        case .tag where !GesModelPlanner.fill(field.value, fallback): return "\(key) ?? \(Self.support).tagValue(\(Self.quote(fallback.value)))"
        case .record: return "\(key) ?? \(type.name).\(GesSchemaPlanner.privateName(field.base, "default"))"
        case .empty: return "\(key) ?? \(field.value.kind == .map ? "GesValue.map([])" : "GesValue.list([])")"
        default: return "\(key) ?? \(encode(field.value, type.name, native(field.value, fallback, type.name), "false", 0, false))"
        }
    }

    // The GES values of a type's record defaults, built once on first use, so that a left-out record field neither creates a
    // model nor encodes one on every read.
    func recordDefaults(_ code: inout Code, _ type: GesModelType, _ fields: [GesModelPlanField]) {
        for field in fields {
            guard let fallback = field.field.defaultValue, fallback.kind == .record else { continue }
            let value = encode(field.value, type.name, native(field.value, fallback, type.name), "false", 0, false)
            code.blank()
            code.line("private static \(GesSchemaPlanner.privateName(field.base, "held")): GesValue | undefined;")
            code.blank()
            code.line("/** @internal The value of the record default of `\(field.field.name)`, built once. */")
            code.open("static get \(GesSchemaPlanner.privateName(field.base, "default"))(): GesValue {")
            code.line("return (\(type.name).\(GesSchemaPlanner.privateName(field.base, "held")) ??= \(value));")
            code.close()
        }
    }

    // The tests of a packed model's fields by index, with `@` for the value, nil where every value fits or the model is not
    // packed, so that reading a value outside its field fails with wire.outOfRange as the other ports' setters would trap.
    func packedChecks(_ type: GesModelType, _ fields: [GesModelPlanField]) -> [String?] {
        var checks = [String?](repeating: nil, count: fields.count)
        guard let packed = type.packed else { return checks }
        let bits = GesCSharpEmitter.packedLayout(packed, packed.type(type.name))
        for index in fields.indices {
            let encoding = bits[index].field.encoding
            let big = self.big(fields[index].value) ? "n" : ""
            switch encoding.kind {
            case .integer where !encoding.wrapping:
                checks[index] = "@ >= \(Self.n(encoding.lower))\(big) && @ <= \(GesTypeScriptEmitter.bigSum(encoding.lower, encoding.maxIndex))\(big)"
            case .quantized where encoding.wrapping:
                checks[index] =
                    "\(Self.support).fits(() => GesWireRules.wrappedQuantizedIndex(@, \(Self.n(encoding.tenPower)), \(Self.n(encoding.numerator)), \(Self.n(encoding.lower)), \(encoding.maxIndex &+ 1), \"\"))"
            case .quantized:
                checks[index] = "@ >= \(GesTypeScriptEmitter.num(encoding.lowerValue)) && @ <= \(GesTypeScriptEmitter.num(encoding.upperValue))"
            default:
                checks[index] = nil
            }
        }
        return checks
    }

    // A string-literal union of names and a constant object of them by name: a closed Tag, a named tag set or Flags.
    func names(_ code: inout Code, _ name: String, _ tags: [String], _ origin: String, _ summary: String) throws(GesGeneratorError) {
        try declare(name, origin)
        code.line("/** \(summary), as their names without `#`. */")
        code.line("export type \(name) = \(tags.map { Self.quote($0) }.joined(separator: " | "));")
        code.blank()
        code.line("/** \(summary) by name, in declared order. */")
        code.line("export const \(name) = { \(tags.map { (Self.identifier($0) ? $0 : Self.quote($0)) + ": " + Self.quote($0) }.joined(separator: ", ")) } as const;")
    }

    // The nested declarations of a value: closed Tags, Flags and unions in it, its elements and alternatives. Those of a named
    // union belong to the unit of that union, which passes its name.
    func declarations(_ code: inout Code, _ value: GesModelPlanValue, _ owner: String, _ union: String?) throws(GesGeneratorError) {
        if value.inUnion && (union == nil || (!value.union.isEmpty && value.union != union)) { return }
        if value.closedTag {
            if !value.tagSet.isEmpty { return }
            code.blank()
            try names(&code, Self.name(value, owner), value.model.tags, "the tags of \(owner).\(value.nested)", "The tags")
        } else if value.kind == .flags {
            code.blank()
            try names(&code, Self.name(value, owner), value.model.tags, "the flags of \(owner).\(value.nested)", "The flags")
        } else if value.kind == .union {
            if value.union.isEmpty || value.union == union { try self.union(&code, value, owner, union != nil && value.union == union) }
            for alternative in value.alternatives { try declarations(&code, alternative, owner, union) }
        } else if value.kind == .failure {
            try declarations(&code, value.alternatives[0], owner, union)
        } else if let element = value.element {
            try declarations(&code, element, owner, union)
        }
    }

    // A union: a discriminated union of its alternatives and a constant object that creates each and converts them.
    func union(_ code: inout Code, _ value: GesModelPlanValue, _ owner: String, _ top: Bool) throws(GesGeneratorError) {
        let name = Self.name(value, owner)
        try declare(name, top ? "the union :" + value.union : "the alternatives of \(owner).\(value.nested)")
        var cases: [(name: String, origin: String)] = [
            ("__value", "the generated member __value"), ("__read", "the generated member __read"), ("__equal", "the generated member __equal"),
        ]
        for alternative in value.alternatives { cases.append((Self.member(alternative.label), "the alternative " + alternative.label)) }
        try GesSchemaPlanner.unique(name, cases)
        if !top { code.blank() }
        code.line(top ? "/** The union `:\(value.union)`: one of its alternatives, by `kind`. */" : "/** The alternatives, one of them by `kind`. */")
        code.line("export type \(name) =")
        for (index, alternative) in value.alternatives.enumerated() {
            code.line(
                "    | { readonly kind: \(Self.quote(Self.member(alternative.label))); readonly value: \(type(alternative, owner)) }\(index == value.alternatives.count - 1 ? ";" : "")"
            )
        }
        code.blank()
        code.line(top ? "/** The alternatives of the union `:\(value.union)`. */" : "/** Creates and converts the alternatives. */")
        code.open("export const \(name) = {")
        for alternative in value.alternatives {
            let kind = Self.member(alternative.label)
            code.line("/** The alternative `\(alternative.label)`. */")
            code.open("\(kind)(value: \(type(alternative, owner))): \(name) {")
            code.line("return { kind: \(Self.quote(kind)), value };")
            code.close("},")
        }
        code.line("/** @internal */")
        Self.method(&code, "__value", "value: \(name), stored: boolean", ": GesValue") { inner in
            inner.line("switch (value.kind) {")
            for alternative in value.alternatives {
                inner.line("    case \(Self.quote(Self.member(alternative.label))):")
                inner.line("        return \(encode(alternative, owner, "value.value", "stored"));")
            }
            inner.line("}")
        }
        code.line("/** @internal Reads the first alternative that the value converts to, in declared order. */")
        Self.method(&code, "__read", "value: GesValue, path: string", ": " + name) { inner in
            inner.line("return (")
            for alternative in value.alternatives {
                inner.line("    \(Self.support).attempt((): \(name) => ({ kind: \(Self.quote(Self.member(alternative.label))), value: \(read(alternative, owner, "value", "path")) })) ??")
            }
            inner.line("    \(Self.support).fail(value, path)")
            inner.line(");")
        }
        code.line("/** @internal */")
        Self.method(&code, "__equal", "left: \(name), right: \(name)", ": boolean") { inner in
            inner.line("switch (left.kind) {")
            for alternative in value.alternatives {
                let kind = Self.quote(Self.member(alternative.label))
                inner.line("    case \(kind):")
                inner.line("        return right.kind === \(kind) && \(equal(alternative, owner, "left.value", "right.value"));")
            }
            inner.line("}")
        }
        code.close("};")
    }

    // A method of an object literal, which ends with `},`; parameters that the body does not use start with `_`.
    static func method(_ code: inout Code, _ head: String, _ parameters: String, _ result: String, _ body: (inout Code) -> Void) {
        var inner = Code(depth: code.depth + 1)
        body(&inner)
        let text = inner.text
        var list: [String] = []
        for parameter in split(parameters, ", ") {
            let name = String(parameter.prefix { $0 != ":" && $0 != " " })
            list.append(GesTypeScriptEmitter.reads(text, name) ? parameter : "_" + parameter)
        }
        code.line("\(head)(\(list.joined(separator: ", ")))\(result) {")
        code.raw(text)
        code.line("},")
    }

    // Splits a text at every occurrence of a separator, keeping empty pieces.
    static func split(_ text: String, _ separator: String) -> [String] {
        let source = Array(text.unicodeScalars)
        let pattern = Array(separator.unicodeScalars)
        var pieces: [String] = []
        var piece = String.UnicodeScalarView()
        var index = 0
        while index < source.count {
            if index + pattern.count <= source.count && source[index..<(index + pattern.count)].elementsEqual(pattern) {
                pieces.append(String(piece))
                piece = String.UnicodeScalarView()
                index += pattern.count
            } else {
                piece.append(source[index])
                index += 1
            }
        }
        pieces.append(String(piece))
        return pieces
    }

    // Whether a text contains another, without the newer standard library or Foundation.
    static func includes(_ text: String, _ part: String) -> Bool { split(text, part).count > 1 }
}
