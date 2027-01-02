// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Validates parsed modules and collects their program-wide declarations, as GesAstValidator of the C# compiler
// together with the declaration checks of its GesScriptValidator: program-wide duplicates and conflicts, the calls between
// declarations, and per module the rules of its records, predicates, functions and handlers that need other sources or the
// imports. The modules may come from sources with syntax errors. Every rule reports into `findings`, which leaves out what
// another error may explain and orders the rest.
@_spi(Syntax) public final class GesAstValidator {
    @_spi(Syntax) public let modules: [GesModule]
    // What the binder noted of each module.
    let notes: [GesExchangeNotes]
    // The handle types by name without `@`; the validator checks every `@Name` against it.
    @_spi(Syntax) public private(set) var handleTypes: [String: GesHandleType]
    // The handle type names in the order of the schema set.
    @_spi(Syntax) public let handleTypeOrder: [String]
    // What the imports bring, whose schemas only type the fields of values.
    let imports: GesImportResolver
    @_spi(Syntax) public private(set) var moduleName = ""
    @_spi(Syntax) public private(set) var constants: [String: GesExpression] = [:]
    // Callables by signature; a predicate wins over a function of the same signature, as in C#.
    @_spi(Syntax) public private(set) var definitions: [String: GesDefinition] = [:]
    @_spi(Syntax) public private(set) var records: [String: GesRecord] = [:]
    // The imported schema types (specs/Schemas.md#schema-types-in-scripts): a script names them
    // like records and the validator knows their fields, but they have no constructor and never enter the Program.
    @_spi(Syntax) public private(set) var schemaTypes: [String: GesRecord] = [:]
    // The external types of the imports. They never enter the Program either, only the calls of their constructors.
    private(set) var externalTypes: [String: GesSchemaTypeDefinitions.ExternalType] = [:]
    @_spi(Syntax) public var externalTypeNames: Set<String> { Set(externalTypes.keys) }
    private let findings: GesFindings
    // Per module, the names without a visible binding that the Syntax validator found, with true for those a syntax error may explain.
    private let unbound: [[GesSyntaxValidator.Position: Bool]]
    // The callables by name.
    @_spi(Syntax) public private(set) var names = GesCallableNames([:])
    // The handle types the host enumerates, or nil when the compilation does not know; a store read of any other
    // declared type warns.
    let enumerableHandleTypes: Set<String>?
    // What the host's sources may do with external stores; a type without a mark is unknown.
    let handleAccess: [String: GesHandleAccess]
    // The types that already have a change request handler in this Program.
    private var changeRequestTypes: Set<String> = []
    // The result types of callables whose inference met no cycle. Such a result depends only on the callee, so every
    // later inference reuses it instead of inferring the callee again; see CallableResults.
    var callResults: [String: String] = [:]

    init(
        modules: [GesModule],
        notes: [GesExchangeNotes],
        unbound: [[GesSyntaxValidator.Position: Bool]],
        imports: GesImportResolver,
        enumerableHandleTypes: Set<String>?,
        handleAccess: [String: GesHandleAccess],
        findings: GesFindings
    ) {
        self.modules = modules
        self.handleAccess = handleAccess
        self.enumerableHandleTypes = enumerableHandleTypes
        self.notes = notes
        self.unbound = unbound
        (handleTypes, handleTypeOrder) = imports.handleTypes()
        self.imports = imports
        self.findings = findings
    }

    func validate() {
        declarations()
        resolveModuleName()
        validateCalls()
        var calls: GesImportCheck.CallJudge?
        for (index, module) in modules.enumerated() {
            validate(module)
            if notes[index].calls.isEmpty { continue }
            let judge = calls ?? GesImportCheck.CallJudge(imports)
            calls = judge
            judge.report(notes[index], findings)
        }
    }

    // `missing` says what the finding did not find, by default its symbol.
    func report(
        _ code: String,
        _ location: GesSourceLocation,
        symbol: String? = nil,
        kind: GesDiagnosticSymbolKind = .unknown,
        message: String? = nil,
        severity: GesDiagnosticSeverity = .error,
        rank: Int = GesFindings.noRank,
        missing: GesMissing? = nil,
        name: String? = nil
    ) {
        let text = message ?? diagnosticMessage(code, symbol: symbol)
        findings.add(
            .init(phase: .validate, code: code, message: text, symbol: symbol, symbolKind: kind, sourceLocation: location, programName: location.moduleName, severity: severity),
            rank: rank,
            missing: missing,
            name: name
        )
    }

    // The calls between functions, predicates and records are acyclic, and a change request handler reaches no random value through
    // them. The Syntax validator reports what its own body does.
    private func validateCalls() {
        // A record with the name of a type of GES is no target of its casts.
        let graph = GesCallGraph(notes.flatMap(\.routines).filter { $0.kind != .record || !Self.builtinConstructorType($0.name) })
        for path in graph.cycles() {
            let names = path.map(\.name).joined(separator: " -> ")
            report("validate.cyclicCallGraph", path[0].place, symbol: path[0].name, kind: Self.symbolKind(path[0].kind), message: "Recursive calls are not allowed. Cyclic call path: \(names).")
        }
        for (handler, reached) in graph.draws() {
            let message = "The change request handler for '\(handler.name)' calls '\(reached.name)', which draws random values."
            report("validate.forbiddenInChangeRequest", reached.draw!, symbol: reached.name, kind: Self.symbolKind(reached.kind), message: message)
        }
    }

    private static func symbolKind(_ kind: GesRoutineKind) -> GesDiagnosticSymbolKind {
        switch kind {
        case .function: .function
        case .predicate: .predicate
        case .record, .changeRequestHandler: .type
        }
    }

    // Whether a name at this place has no visible binding or may have another one, and whether a syntax error may explain it.
    func unboundName(_ e: GesExpression) -> (isUnbound: Bool, isHidden: Bool) {
        guard let source = e.location.sourceID, let line = e.location.line, let column = e.location.column, let hidden = unbound[Int(source)][.init(line: line, column: column)] else { return (false, false) }
        return (true, hidden)
    }

    // MARK: Program-wide declarations

    private func declarations() {
        for module in modules {
            for (name, value, location) in module.constants {
                if constants[name] != nil { report("validate.duplicateConstant", location, symbol: name, kind: .globalDefinition) } else { constants[name] = value }
            }
        }
        for module in modules {
            for record in module.records {
                if records[record.name] != nil { report("validate.duplicateType", record.location, symbol: record.name, kind: .type) } else { records[record.name] = record }
            }
        }
        importedTypes()
        var predicates: [String: GesDefinition] = [:]
        var functions: [String: GesDefinition] = [:]
        var functionOrder: [String] = []
        for module in modules {
            for d in module.definitions where d.kind == "predicate" {
                if predicates[d.signature] != nil { report("validate.duplicatePredicate", d.location, symbol: d.name, kind: .predicate) } else { predicates[d.signature] = d }
            }
        }
        for module in modules {
            for d in module.definitions where d.isFunction {
                if functions[d.signature] != nil {
                    report("validate.duplicateFunction", d.location, symbol: d.name, kind: .function)
                } else {
                    functions[d.signature] = d
                    functionOrder.append(d.signature)
                }
            }
        }
        // One conflict per name, at the first function of that name.
        let predicateNames = Set(predicates.values.map(\.name))
        var reported: Set<String> = []
        for signature in functionOrder {
            let function = functions[signature]!
            if predicateNames.contains(function.name), reported.insert(function.name).inserted { report("validate.predicateFunctionConflict", function.location, symbol: function.name, kind: .globalDefinition) }
        }
        definitions = predicates
        for (signature, function) in functions where definitions[signature] == nil { definitions[signature] = function }
        names = GesCallableNames(definitions)
        buildHandleTypes()
    }

    // The imported types of schemas. The names of the project's set are unique in it; one of GES's modules may meet one of the project.
    private func importedTypes() {
        let known = GesSchemaTypeDefinitions.build(handleTypes, imports.schemas)
        var project = known.keys.map { (name: $0, external: GesSchemaTypeDefinitions.ExternalType?.none, place: imports.place(of: $0)) }
        var shipped: [(name: String, external: GesSchemaTypeDefinitions.ExternalType?, place: GesSourceLocation?)] = []
        for (type, set, isShipped, place) in imports.externals {
            let external = (name: type.name, external: GesSchemaTypeDefinitions.ExternalType?.some(GesSchemaTypeDefinitions.build(type, of: set, handleTypes)), place: GesSourceLocation?.some(place))
            if isShipped { shipped.append(external) } else { project.append(external) }
        }
        let sorted = project.sorted { GesText.scalarLess($0.name, $1.name) } + shipped.sorted { GesText.scalarLess($0.name, $1.name) }
        for (name, external, place) in sorted {
            let kind = external == nil ? "schema type" : "external type"
            if let record = records[name] {
                let message = "Type '\(name)' is defined both as a script record and an imported \(kind)."
                report("validate.duplicateType", record.location, symbol: name, kind: .type, message: message)
            } else if externalTypes[name] != nil || schemaTypes[name] != nil {
                let message = "Type '\(name)' is imported both from the schemas and from a module of GES."
                report("validate.duplicateType", place ?? GesSourceLocation(sourceName: "UnknownSource"), symbol: name, kind: .type, message: message, rank: place.map(imports.rank(of:)) ?? GesFindings.noRank)
            } else if let external {
                externalTypes[name] = external
            } else {
                schemaTypes[name] = known[name]
            }
        }
    }

    // What an unknown type lacks when only an import is missing, as a sentence behind the error, or nothing.
    private func typeHint(_ name: String, isConstructor: Bool = false) -> String {
        imports.openType(name, isConstructor: isConstructor).map { GesImportCheck.notImported($0, ":" + name, "imported") } ?? ""
    }

    // Adds the built-in `@Transaction` and `@Conflict` and the internal types the sources declare with `handle`
    // (specs/Language.md#internal-stores) to the imported handle types. A root may be an imported type or another internal
    // type; declarations resolve in any order.
    private func buildHandleTypes() {
        if handleTypes[GesHandleType.transactionTypeName] == nil { handleTypes[GesHandleType.transactionTypeName] = GesHandleType.transaction }
        if handleTypes[GesHandleType.conflictTypeName] == nil { handleTypes[GesHandleType.conflictTypeName] = GesHandleType.conflict }
        var pending: [GesHandleDefinition] = []
        var declared: Set<String> = []
        for module in modules {
            for definition in module.handleDefinitions {
                let name = Self.trimmedHandleName(definition.name)
                if handleTypes[name] != nil || !declared.insert(name).inserted {
                    report("validate.invalidHandleDeclaration", definition.location, symbol: definition.name, kind: .type, message: "Handle type '@\(name)' is declared more than once.")
                    continue
                }
                // What is said of a type whose declaration is wrong follows from that error.
                findings.hidden.hideHandleType(name)
                guard let record = records[definition.record] else {
                    report("validate.invalidHandleDeclaration", definition.location, symbol: definition.record, kind: .type, message: "'@\(name)' stores ':\(definition.record)', which is no record type of the program.", missing: .type)
                    continue
                }
                if let field = unstorableField(record) {
                    report("validate.invalidHandleDeclaration", definition.location, symbol: field, kind: .type, message: "'@\(name)' cannot store ':\(definition.record)': its field '\(field)' has no bounded size.")
                    continue
                }
                if let positional = record.fields.first(where: { $0.label == "_" }) {
                    report(
                        "validate.invalidHandleDeclaration",
                        definition.location,
                        symbol: positional.name,
                        kind: .type,
                        message: "'@\(name)' cannot store ':\(definition.record)': its field '\(positional.name)' is unlabeled, and a store document names every field."
                    )
                    continue
                }
                if let key = definition.key, key.isText ? key.maximumLength < 1 || key.maximumLength > 65535 : key.minimum > key.maximum {
                    report("validate.invalidHandleDeclaration", definition.location, symbol: definition.name, kind: .type, message: "The key of '@\(name)' has an empty or too large range.")
                    continue
                }
                pending.append(definition)
            }
        }
        while !pending.isEmpty {
            var progressed = false
            var index = pending.count - 1
            while index >= 0 {
                defer { index -= 1 }
                let definition = pending[index]
                var root: GesHandleType?
                if let rootName = definition.root {
                    guard let found = handleTypes[Self.trimmedHandleName(rootName)] else { continue }
                    root = found
                }
                let name = Self.trimmedHandleName(definition.name)
                progressed = true
                pending.remove(at: index)
                if let root, root.part != nil {
                    report("validate.invalidHandleDeclaration", definition.location, symbol: definition.root!, kind: .type, message: "'@\(name)' is keyed by '\(definition.root!)', which has a part and is no root.")
                    continue
                }
                let key: GesHandleKey
                if let declared = definition.key {
                    key = GesHandleType.internalKey(declared.isText, declared.minimum, declared.maximum, declared.maximumLength)
                } else {
                    key = GesHandleType.internalKey(false, 0, 0, 0)
                }
                handleTypes[name] = GesHandleType.createInternal(name, definition.record, key, root, root != nil && definition.key != nil)
            }
            if progressed { continue }
            let roots = Dictionary(uniqueKeysWithValues: pending.map { (Self.trimmedHandleName($0.name), Self.trimmedHandleName($0.root!)) })
            for definition in pending {
                // The root that is missing, unless the roots form a cycle.
                var missing = Self.trimmedHandleName(definition.root!)
                for _ in roots { missing = roots[missing] ?? missing }
                report(
                    "validate.invalidHandleDeclaration",
                    definition.location,
                    symbol: definition.root!,
                    kind: .type,
                    message: "'@\(Self.trimmedHandleName(definition.name))' is keyed by '\(definition.root!)', which names no handle type or forms a cycle.",
                    missing: roots[missing] == nil ? .handleType : nil,
                    name: missing
                )
            }
            break
        }
    }

    // A handle type name without its leading `@` characters.
    static func trimmedHandleName(_ name: String) -> String { String(name.drop { $0 == "@" }) }

    // The first field of a stored record without a bounded size: an unbounded List, a Map, an External value, a schema type
    // field without a script type (a union, an abstract schema, a handle of an undeclared type) or a record containing one,
    // or a record nested deeper than the store type hash and entry bound read (8 levels). Script records and schema types
    // hold only such fields through their declared types, so the check reads those.
    private func unstorableField(_ record: GesRecord, _ depth: Int = 0) -> String? {
        for field in record.fields {
            if field.computed != nil { continue }
            if field.isTypedList {
                if field.listBound <= 0 { return field.name }
                if let element = records[field.elementType!] ?? schemaTypes[field.elementType!], depth >= 8 || unstorableField(element, depth + 1) != nil { return field.name }
                continue
            }
            let type = field.type
            if ["unknown", "list", "map", "Any", "handler", "message"].contains(type) || type.hasPrefix("map(") || type.hasPrefix("list(") { return field.name }
            if let nested = records[type] ?? schemaTypes[type], depth >= 8 || unstorableField(nested, depth + 1) != nil { return field.name }
        }
        return nil
    }

    private func resolveModuleName() {
        for module in modules where !module.name.isEmpty {
            if moduleName.isEmpty {
                moduleName = module.name
            } else if moduleName != module.name {
                report(
                    "validate.invalidIdentifierCase",
                    module.location,
                    symbol: module.name,
                    kind: .globalDefinition,
                    message: "All source files compiled together must declare the same module name; expected '\(moduleName)', found '\(module.name)'."
                )
            }
        }
    }

    // MARK: Module declarations

    private func validate(_ module: GesModule) {
        changeRequestHandlers(module)
        for record in module.records {
            for field in record.fields {
                if GesHandleTypeNames.isHandleType(field.type) {
                    handleTypeName(field.type, field.location)
                } else if field.type == "record" || !knownType(field.type) {
                    unknownType("Field '\(field.name)'", "type", field.type, field.location)
                }
                if let element = field.elementType, element == "record" || !knownType(element) { unknownType("Field '\(field.name)'", "element type", element, field.location) }
                for value in [field.minimum, field.maximum, field.computed, field.fallback].compactMap({ $0 }) { expression(value, [:]) }
            }
        }
        for d in module.definitions where d.kind == "predicate" { callable(d, symbolKind: .predicate) }
        for d in module.definitions where d.isFunction { callable(d, symbolKind: .function) }
        for d in module.definitions where d.kind.hasSuffix("andler") { handler(d) }
    }

    // Reports a type or unit that `user` names and nothing declares.
    private func unknownType(_ user: String, _ what: String, _ type: String, _ location: GesSourceLocation) {
        if type.hasPrefix("quantity:") { return unknownUnit(user, type, location) }
        if type == "failure" { return noType(type, "\(user) cannot have the type ':Failure'; name the type of its value, which keeps a failure.", location) }
        if type == "record" { return noType(type, "\(user) cannot have the type ':Record'; name the record, such as ':Name'.", location) }
        report("validate.invalidTypeConstructor", location, symbol: type, kind: .type, message: "\(user) uses unknown \(what) ':\(type)'." + typeHint(type), missing: .type)
    }

    // `:Failure` and `:Record` build values; nothing is cast to them, checked against them or declared with them.
    private func noType(_ type: String, _ message: String, _ location: GesSourceLocation) { report("validate.invalidTypeConstructor", location, symbol: type, kind: .type, message: message) }

    private func unknownUnit(_ user: String, _ type: String, _ location: GesSourceLocation) {
        let unit = type.dropFirst("quantity:".count)
        report("validate.invalidTypeConstructor", location, symbol: "Quantity(\(unit))", kind: .type, message: "\(user) uses unknown unit '\(unit)' in ':Quantity(\(unit))'.")
    }

    private func unknownHandleType(_ name: String, _ location: GesSourceLocation) {
        report("validate.unknownHandleType", location, symbol: "@" + name, kind: .type, message: "Handle type '@\(name)' is not declared.", missing: .handleType, name: name)
    }

    static func isUnknownUnit(_ type: String) -> Bool { type.hasPrefix("quantity:") && GesQuantityUnit(quantityName: String(type.dropFirst(9))) == nil }

    // Whether nothing declares the handle type, or one of the types of a union.
    func isUnknownHandleType(_ type: String) -> Bool { GesHandleTypeNames.isHandleType(type) && GesHandleTypeNames.names(type).contains { handleTypes[$0] == nil } }

    // The type a parameter or a field of the program declares; one that nothing declares is reported there and counts as any.
    func declaredType(_ type: String) -> String { (GesHandleTypeNames.isHandleType(type) ? isUnknownHandleType(type) : !knownType(type)) ? Self.openType : type }

    // A count that an instruction holds in a signed word.
    private func count(_ count: Int, _ what: String, _ location: GesSourceLocation) {
        if count > Int(Int16.max) { report("validate.numericLimitExceeded", location, symbol: what, message: "The \(what) is at most \(Int16.max), and this one is \(count).") }
    }

    private func callable(_ d: GesDefinition, symbolKind: GesDiagnosticSymbolKind) {
        parameterTypeHints(d)
        var scope = parameterScope(d)
        if d.kind == "predicate" { scope.predicate = d.name }
        statements(d.statements, scope)
    }

    // A Program has at most one change request handler per type, for an external type this host may receive change requests
    // for (specs/Language.md#change-requests).
    private func changeRequestHandlers(_ module: GesModule) {
        for d in module.definitions where d.kind == "changeRequestHandler" {
            let name = String(d.name.dropFirst())
            if let type = handleTypes[name] {
                if type.isInternal {
                    report(
                        GesDiagnosticCodes.validateInvalidChangeRequestHandler,
                        d.location,
                        symbol: d.name,
                        kind: .type,
                        message: "'\(d.name)' is an internal type, which never leaves the host, so no change request reaches it."
                    )
                } else if handleAccess[name] == .readOnly || handleAccess[name] == .acceptsChanges || handleAccess[name] == .cached {
                    report(GesDiagnosticCodes.validateInvalidChangeRequestHandler, d.location, symbol: d.name, kind: .type, message: "This host writes change requests for '\(d.name)' rather than receiving them.")
                } else if !changeRequestTypes.insert(name).inserted {
                    report(GesDiagnosticCodes.validateDuplicateChangeRequestHandler, d.location, symbol: d.name, kind: .type, message: "The Program already has a change request handler for '\(d.name)'.")
                }
            } else {
                unknownHandleType(name, d.location)
            }
            warnUnreachable(d.statements)
            if let type = handleTypes[String(d.name.dropFirst())], !type.isInternal { refusals(d.statements, type) }
        }
    }

    // Each refusal's place names a place of the handler's type's state (specs/Language.md#change-requests).
    private func refusals(_ list: [GesStatement], _ type: GesHandleType) {
        for statement in list {
            switch statement.kind {
            case .refusal(_, let place?, _):
                if case .failure(let error) = GesVerbPaths.refusalTemplate(type, place, statement.location) {
                    report(GesDiagnosticCodes.validateInvalidRefusal, statement.location, symbol: place[0].name, kind: .variable, message: error.message)
                }
            case .condition(_, let then, let otherwise):
                refusals(then, type)
                refusals(otherwise, type)
            case .loop(_, _, _, let body): refusals(body, type)
            default: break
            }
        }
    }

    // A statement after accept or reject in the same block is unreachable.
    private func warnUnreachable(_ list: [GesStatement]) {
        for index in list.indices {
            switch list[index].kind {
            // Behind a statement that does not parse, nobody knows what belongs to which block.
            case .error: return
            case .decision(let accept, _) where index + 1 < list.count:
                if case .error = list[index + 1].kind { return }
                let word = accept ? "accept" : "reject"
                report(GesDiagnosticCodes.validateUnreachableStatement, list[index + 1].location, symbol: word, kind: .handler, message: "No path reaches this statement after '\(word)'.", severity: .warning)
                return
            case .condition(_, let then, let otherwise):
                warnUnreachable(then)
                warnUnreachable(otherwise)
            case .loop(_, _, _, let body): warnUnreachable(body)
            default: break
            }
        }
    }

    private func handler(_ d: GesDefinition) {
        if d.kind != "changeRequestHandler" { parameterTypeHints(d) }
        statements(d.statements, parameterScope(d))
    }

    private func parameterTypeHints(_ d: GesDefinition) {
        let owner = d.kind == "predicate" ? "Predicate" : d.isFunction ? "Function" : "Handler"
        for p in d.parameters {
            if p.resolved && owner != "Handler" {
                let message = "\(owner) '\(d.name)' parameter '\(p.name)' is marked 'resolved'; only handler parameters wait for current state."
                report("validate.invalidHandleUse", p.location, symbol: p.name, kind: .variable, message: message)
            } else if p.resolved && !GesHandleTypeNames.isHandleType(p.type) {
                report("validate.invalidHandleUse", p.location, symbol: p.name, kind: .variable, message: "Parameter '\(p.name)' is marked 'resolved', but its type is no handle type.")
            }
            if let type = p.type, GesHandleTypeNames.isHandleType(type) {
                handleTypeName(type, p.location)
            } else if let type = p.type, !parameterType(type) {
                unknownType("\(owner) '\(d.name)' parameter '\(p.name)'", "type", type, p.location)
            }
        }
    }

    // A repeated parameter name, already reported, keeps its last declared type, as in C#.
    private func parameterTypes(_ d: GesDefinition) -> [String: String] { Dictionary(d.parameters.compactMap { p in p.type.map { (p.name, declaredType($0)) } }, uniquingKeysWith: { _, last in last }) }

    func parameterScope(_ d: GesDefinition) -> Scope { Scope(names: Set(d.parameters.map(\.name)), types: parameterTypes(d)) }

    func tagLiteral(_ tag: GesExpression) {
        var value = tag.kind
        if case .list(let items) = value { return items.forEach(tagLiteral) }
        if case .constant(let name) = value, let constant = constants[name] { value = constant.kind }
        if case .literal(let literal) = value, literal.kind == .nothing {
            report("validate.invalidTag", tag.location, symbol: "nothing", kind: .type, message: "The value nothing is no tag.")
        }
    }

    // A parameter hint names a type a value can be converted to, as in C#: a built-in constructor type, a quantity with
    // a known unit, a script record, a schema type or an external type; `:Record` and the numeric helpers are no conversion targets.
    func parameterType(_ type: String) -> Bool {
        Self.builtinConstructorType(type) || records[type] != nil || schemaTypes[type] != nil || externalTypes[type] != nil
    }

    // A built-in constructor type or a quantity with a known unit.
    static func builtinConstructorType(_ type: String) -> Bool {
        [
            "nothing", "tag", "text", "percentage", "vector", "point", "boolean", "number", "numeric", "series", "list", "range", "message", "handler", "handlerSet", "type", "map", "dice", "bytes", "instant", "dateTime", "date", "time", "yearWeek",
            "yearMonth", "duration",
        ].contains(type)
            || type.hasPrefix("quantity:") && GesQuantityUnit(quantityName: String(type.dropFirst(9))) != nil
    }

    func knownType(_ type: String) -> Bool { parameterType(type) || ["record", "integer", "fractional"].contains(type) }

    // MARK: Statements

    // The bindings of one scope and the declared types visible in it; a child starts without bindings.
    struct Scope {
        var names: Set<String> = []
        var types: [String: String] = [:]
        // The predicate around the statements, whose returned values must be Boolean or nothing; nil elsewhere.
        var predicate: String?

        func child() -> Scope { Scope(names: [], types: types, predicate: predicate) }
    }

    private func statements(_ list: [GesStatement], _ scope: Scope) {
        var scope = scope
        for s in list { statement(s, &scope) }
    }

    private func statement(_ s: GesStatement, _ scope: inout Scope) {
        switch s.kind {
        case .publish(let publish, let message, let tags):
            expression(message, scope.types)
            if publish { internalHandlesStayLocal(message, scope.types) }
            for tag in tags {
                tagLiteral(tag)
                expression(tag, scope.types)
            }
        case .assembly(let block):
            for line in block.lines { for operand in line.operands { expression(operand, scope.types) } }
            for declaration in block.declarations where declaration.export { bind(declaration.name, nil, s.location, &scope) }
        case .letBinding(let name, let value):
            expression(value, scope.types)
            bind(name, value, s.location, &scope)
        case .condition(let conditions, let then, let otherwise):
            var conditionScope = scope.child()
            for (binding, value, location) in conditions {
                expression(value, conditionScope.types)
                if let binding { bind(binding, value, location, &conditionScope) }
            }
            statements(then, conditionScope)
            statements(otherwise, scope.child())
        case .loop(let bindings, let source, _, let body):
            expression(source, scope.types)
            var loopScope = scope.child()
            if let first = bindings.first { loopScope.names.insert(first) }
            statements(body, loopScope.child())
        case .seeded(let seed, let body):
            expression(seed, scope.types)
            validateSeed(seed, scope.types)
            statements(body, scope.child())
        case .expression(let value): expression(value, scope.types)
        case .transaction(_, let key, let nested, let binding):
            if let key {
                expression(key, scope.types)
                validateTransactionKey(key, scope.types)
            }
            statements(nested, scope.child())
            if let binding, !scope.names.contains(binding) {
                scope.names.insert(binding)
                scope.types[binding] = "@" + GesHandleType.transactionTypeName
            }
        case .verb(let verb, let path, let value): self.verb(verb, path, value, s.location, scope.types)
        case .decision, .error: break
        case .result(let value):
            guard let value else { return }
            expression(value, scope.types)
            if let predicate = scope.predicate, !["boolean", "nothing", Self.openType].contains(infer(value, scope.types)) { report("validate.invalidPredicate", value.location, symbol: predicate, kind: .predicate) }
        case .refusal(let entry, let place, _):
            expression(entry, scope.types)
            for step in place ?? [] { if let index = step.index { expression(index, scope.types) } }
        }
    }

    // A published message leaves the host, so none of its arguments may be a handle of an internal type; a value the
    // compiler cannot type is checked by the host when it publishes (specs/Language.md#internal-stores).
    private func internalHandlesStayLocal(_ message: GesExpression, _ types: [String: String]) {
        guard case .message(_, let args) = message.kind else { return }
        for argument in args {
            let type = infer(argument.value, types)
            guard GesHandleTypeNames.isHandleType(type) else { continue }
            for alternative in type.split(separator: "|", omittingEmptySubsequences: false).map(String.init) {
                guard let handleType = handleTypes[GesHandleTypeNames.split(alternative).name], handleType.isInternal else { continue }
                let text = "'@\(handleType.name)' is stored by this host and never leaves it, so a published message cannot carry it; send its id instead."
                report("validate.internalHandleOutbound", argument.value.location, symbol: alternative, kind: .type, message: text)
                break
            }
        }
    }

    // A verb changes a part of an internal store that its kind applies to (specs/Language.md#transactions).
    private func verb(_ verb: GesVerbKind, _ path: GesExpression, _ value: GesExpression?, _ location: GesSourceLocation, _ types: [String: String]) {
        // A path's keys and index are expressions; `@X` and `@X(root)` name a store only here, for `remove`.
        var current = path
        while true {
            if case .selector(let target, let selector) = current.kind, selector.operation == "index" {
                expression(selector.expressions[0], types)
                current = target
            } else if case .member(let target, _) = current.kind {
                current = target
            } else {
                break
            }
        }
        if case .store(_, let root, let part) = current.kind {
            if let root { expression(root, types) }
            if let part { expression(part, types) }
        } else {
            expression(current, types)
        }
        if let value { expression(value, types) }
        // A path that starts at an unknown type or value is reported there.
        if case .store(let typeName, _, _) = current.kind, isUnknownHandleType(typeName) { return unknownHandleType(GesHandleTypeNames.split(typeName).name, location) }
        if infer(current, types) == Self.openType { return }
        let error: String?
        switch GesVerbPaths.resolve(
            path,
            { types[$0] },
            handleTypes,
            records,
            { [handleAccess] in handleAccess[$0] ?? .unknown },
            isUnknownType: { [self] in !GesHandleTypeNames.isHandleType($0) && !knownType($0) }
        ) {
        case .success(let target):
            error = Self.verbError(verb, target)
            if error == nil { verbLimits(verb, target, location) }
        case .failure(let failure): error = failure.message.isEmpty ? nil : failure.message
        }
        if let error { report("validate.invalidVerb", location, symbol: Self.verbName(verb), kind: .variable, message: error) }
    }

    // A verb of an internal store holds the position of its field and the bound of its List in a word.
    private func verbLimits(_ verb: GesVerbKind, _ target: GesVerbTarget, _ location: GesSourceLocation) {
        guard let field = target.field else { return }
        let most = Int(UInt16.max)
        if field.listBound > Int64(most) && (verb == .append || !(target.steps ?? []).isEmpty) {
            let message = "The List '\(field.name)' is bounded to \(field.listBound) elements, but a verb reaches only Lists of at most \(most)."
            report("validate.numericLimitExceeded", location, symbol: field.name, kind: .variable, message: message)
        } else if target.path == nil && target.fieldIndex >= most {
            report("validate.numericLimitExceeded", location, symbol: field.name, kind: .variable, message: "A verb reaches only the first \(most) fields of a record.")
        }
    }

    private static func verbError(_ verb: GesVerbKind, _ target: GesVerbTarget) -> String? {
        if target.type === GesHandleType.conflict && (verb != .remove || ![.entry, .parts, .store].contains(target.kind)) {
            return "'@Conflict' holds the host's parked conflicts; a transaction can only 'remove' its entries."
        }
        let field = target.field
        if let projection = target.projection, target.kind == .entry, verb != .remove {
            return "A binding read through ':\(projection)' sees only part of the entry; set its fields, or the entry through '@\(target.type.name)'."
        }
        if let field, field.computed != nil { return "'\(field.name)' is computed by its record, so no verb sets it." }
        switch verb {
        case .remove:
            return [.entry, .parts, .store].contains(target.kind) ? nil : "'remove' removes an entry, the parts of a root or a whole store; use 'set' to clear a field."
        case .set:
            return target.kind == .parts || target.kind == .store ? "'set' writes one entry, a field or a list element." : nil
        case .append, .removeFirst:
            guard target.kind == .field, let field, field.isTypedList else { return "'\(verbName(verb))' changes a bounded List field." }
            return field.listExact ? "'\(field.name)' has exactly \(field.listBound) elements, so '\(verbName(verb))' cannot change its length." : nil
        default:
            guard target.kind == .field || target.kind == .element, let field else { return "'\(verbName(verb))' changes a number field or element." }
            let numberType = target.kind == .element || field.isTypedList ? field.elementType : field.type
            if let numberType, numberType == "number" || numberType.hasPrefix("quantity:") { return nil }
            // A date or time value takes a Duration and the later or earlier of two values, but no factor (specs/Language.md#transactions).
            if let numberType, GesLiteralForms.isTemporal(numberType) {
                return verb == .scale ? "'scale' changes numbers, but '\(field.name)' holds ':\(numberType)', which has no factor." : nil
            }
            return "'\(verbName(verb))' changes numbers, but '\(field.name)' holds ':\(numberType ?? "")'."
        }
    }

    static func verbName(_ verb: GesVerbKind) -> String {
        switch verb {
        case .set: "set"
        case .add: "add"
        case .subtract: "subtract"
        case .scale: "scale"
        case .raise: "raise"
        case .lower: "lower"
        case .append: "append"
        case .removeFirst: "remove first"
        case .remove: "remove"
        }
    }

    // Declares a let, if-let or exported assembly binding; a repeated name in the same scope, which the Syntax
    // validator reports, keeps the type of the first.
    private func bind(_ name: String, _ value: GesExpression?, _ location: GesSourceLocation, _ scope: inout Scope) {
        if scope.names.contains(name) { return }
        scope.names.insert(name)
        if let value { scope.types[name] = infer(value, scope.types) }
    }

    // MARK: Expressions

    // Visits an expression in the order of the C# ValidateExpressionReferences; names resolve during lowering.
    // The dispatcher binds no payloads that need stack: an unoptimized build reserves stack for the bindings of every case on each
    // call, so each form function reads its own.
    private func expression(_ e: GesExpression, _ types: [String: String]) {
        switch e.kind {
        case .literal, .series: break
        case .constant(let name): if constants[name] == nil { report("validate.unresolvedConstant", e.location, symbol: name, kind: .globalDefinition, message: "No constant named '$\(name)' exists.", missing: .name) }
        case .dice(let dice, let sides):
            count(dice, "dice count", e.location)
            count(sides, "dice side count", e.location)
        case .unary, .binary, .between, .range, .random, .combined, .list, .extensionCall, .assembly: operands(e, types)
        case .name, .handler, .member, .map, .objectPattern, .generated: namedReferences(e, types)
        case .store, .storeRead: storeReferences(e, types)
        case .call, .message, .constructor: argumentReferences(e, types)
        case .predicate, .send, .watch, .cancel, .subscribe, .fail, .intrinsic, .seeded, .check, .signatureCheck, .cast, .typeValue: checkedOperands(e, types)
        case .choice: choiceReferences(e, types)
        case .selector: selectorReferences(e, types)
        }
    }

    // A store is read only through its selectors and named by one declared handle type without version or projection; the
    // parts of one root need a type with a part (specs/Language.md#stores).
    private func storeReferences(_ e: GesExpression, _ types: [String: String]) {
        switch e.kind {
        case .store(let typeName, let root, let part):
            // The owner constructs its own handles: `@X(id)`, `@X(root)` or `@X(root, part)` (specs/Language.md#internal-stores).
            if let root, let type = handleTypes[String(typeName.dropFirst())], type.isInternal, (type.part == nil) == (part == nil) {
                if let part { expression(part, types) }
                expression(root, types)
                return
            }
            if root != nil && isUnknownHandleType(typeName) {
                unknownHandleType(GesHandleTypeNames.split(typeName).name, e.location)
            } else if part != nil {
                report("validate.invalidHandleUse", e.location, symbol: typeName, kind: .type, message: "'\(typeName)(root, part)' constructs a handle only of an internal type with a part.")
            } else {
                let message = "'\(typeName)' reads a store only with '[:count]', '[:keys]', '[:values]', '[:entries]', '[:bytes]', '[:entryBytes]', '[:argmax]' or '[:argmin]'."
                report("validate.invalidHandleUse", e.location, symbol: typeName, kind: .type, message: message)
            }
            if let root { expression(root, types) }
        case .storeRead(let typeName, let root, let selector):
            storeName(typeName, hasRoot: root != nil, selector: selector, e.location)
            if let root { expression(root, types) }
        default: preconditionFailure()
        }
    }

    private func storeName(_ typeName: String, hasRoot: Bool, selector: GesStoreSelector, _ location: GesSourceLocation) {
        if typeName.utf8.contains(UInt8(ascii: "~")) {
            report("validate.invalidHandleUse", location, symbol: typeName, kind: .type, message: "A store is named by its handle type without version, not '\(typeName)'.")
            return
        }
        let name = GesHandleTypeNames.split(typeName).name
        let projection = GesHandleTypeNames.projection(typeName)
        if let type = handleTypes[name] {
            if !projection.isEmpty && (!type.hasState || type.root != nil || type.findProjection(projection) == nil) {
                report("validate.invalidProjection", location, symbol: typeName, kind: .type, message: "':\(projection)' is no projection of '@\(name)'.")
            } else if !projection.isEmpty && (selector == .bytes || selector == .entryBytes) {
                let message = "'\(typeName)' reads through a projection; the host keeps bytes only of '@\(name)'."
                report("validate.invalidHandleUse", location, symbol: typeName, kind: .type, message: message)
            } else if hasRoot && type.part == nil {
                report("validate.invalidHandleUse", location, symbol: typeName, kind: .type, message: "'\(typeName)(root)' lists the parts of one root; '\(typeName)' has no part.")
            } else if (selector == .bytes || selector == .entryBytes) && !type.isInternal {
                report("validate.invalidHandleUse", location, symbol: typeName, kind: .type, message: "'\(typeName)' is no internal type, so the host keeps no bytes for it.")
            } else if selector == .bytes && hasRoot {
                let message = "'\(typeName)(root)[:bytes]' is not available; '\(typeName)[:bytes]' reads the bytes of the whole store."
                report("validate.invalidHandleUse", location, symbol: typeName, kind: .type, message: message)
            } else if !type.hasState && (selector == .values || selector == .entries) {
                let message = "'\(typeName)' has no state, so its store has no values; declare it with 'of :State' to read them."
                report("validate.invalidHandleUse", location, symbol: typeName, kind: .type, message: message)
            } else if !type.isInternal, let enumerableHandleTypes, !enumerableHandleTypes.contains(name) {
                let message = "The host does not enumerate '\(typeName)', so this store reads as nothing."
                report("validate.handleTypeNotEnumerable", location, symbol: typeName, kind: .type, message: message, severity: .warning)
            }
        } else {
            unknownHandleType(name, location)
        }
    }

    // Forms whose operands are visited without further checks.
    private func operands(_ e: GesExpression, _ types: [String: String]) {
        switch e.kind {
        case .unary(_, let a): expression(a, types)
        case .binary(_, let a, let b):
            expression(a, types)
            expression(b, types)
        case .between(let value, let minimum, let maximum):
            expression(value, types)
            expression(minimum, types)
            expression(maximum, types)
        case .range(let from, let to, let step):
            expression(from, types)
            expression(to, types)
            if let step { expression(step, types) }
        case .random(let from, let to):
            expression(from, types)
            expression(to, types)
        case .combined(_, let items), .list(let items): for item in items { expression(item, types) }
        case .extensionCall(_, _, let args): for argument in args { expression(argument.value, types) }
        case .assembly(let block): for line in block.lines { for operand in line.operands { expression(operand, types) } }
        default: preconditionFailure()
        }
    }

    // Forms that name variables, members, map keys or handlers.
    private func namedReferences(_ e: GesExpression, _ types: [String: String]) {
        switch e.kind {
        case .name, .handler: break
        case .member(let target, let member):
            let type = infer(target, types)
            let meta = Self.isHandleMetaMember(member)
            if meta && !GesHandleTypeNames.isKnownMetaMember(member) {
                let message = "'.\(member)' is no handle meta member; they are '.@id', '.@version', '.@root', '.@part', '.@cached', '.@resolved' and '.@missing'."
                report("validate.invalidHandleUse", e.location, symbol: member, kind: .type, message: message)
            } else if meta && !["", "unknown", "other", Self.openType].contains(type) && !GesHandleTypeNames.isHandleType(type) {
                report("validate.invalidHandleUse", e.location, symbol: member, kind: .type, message: "'.\(member)' reads a handle meta member, but the value is ':\(type)', no handle.")
            } else if GesHandleTypeNames.isHandleType(type) {
                if meta || statelessAlternative(type) != nil {
                    handleMember(e, member, type)
                } else if GesHandleTypeNames.hasProjection(type) {
                    projectedMember(e, member, type)
                }
            }
            expression(target, types)
        case .map(let entries), .objectPattern(let entries): for (_, value) in entries { expression(value, types) }
        case .generated(_, _, let source, _, let predicate, let projection):
            expression(source, types)
            if let predicate { expression(predicate, types) }
            expression(projection, types)
        default: preconditionFailure()
        }
    }

    // Arguments nest, so the checks of a call or constructor run in their own functions after its arguments are visited.
    private func argumentReferences(_ e: GesExpression, _ types: [String: String]) {
        switch e.kind {
        case .call(let name, let args):
            call(name, args, e)
            arguments(args, types)
            callViews(name, args, types)
        case .message(_, let args): arguments(args, types)
        case .constructor(let type, let args):
            arguments(args, types)
            constructor(type, args, e, types)
        default: preconditionFailure()
        }
    }

    private func arguments(_ args: [GesArgument], _ types: [String: String]) { for argument in args { expression(argument.value, types) } }

    private func callViews(_ name: String, _ args: [GesArgument], _ types: [String: String]) {
        if let callee = definitions[callableSignature(name, args.map(\.label))] {
            for (argument, parameter) in zip(args, callee.parameters) { handleView(argument.value, parameter.type, types) }
        }
    }

    // Forms with a check of their own besides their operands.
    private func checkedOperands(_ e: GesExpression, _ types: [String: String]) {
        switch e.kind {
        case .predicate(let value, let name):
            predicateReference(name, count: value == nil ? 0 : 1, e.location)
            if let value { expression(value, types) }
        case .send(let publish, let message, let tags, let delay, let name, _):
            expression(message, types)
            if publish { internalHandlesStayLocal(message, types) }
            if let delay {
                expression(delay, types)
                sendDelay(delay, types)
            }
            if let name { timerName(name, types) }
            for tag in tags {
                tagLiteral(tag)
                expression(tag, types)
            }
        case .watch(let watch):
            expression(watch.message, types)
            if watch.publish { internalHandlesStayLocal(watch.message, types) }
            if watch.boundIndex >= Int(UInt8.max) {
                let message = "The argument that takes the entry of a deferred send must be among the first \(UInt8.max) arguments."
                report("validate.numericLimitExceeded", e.location, symbol: "bound argument", message: message)
            }
            if let name = watch.name { timerName(name, types) }
            watched(watch.condition, watch.watched, types)
            for tag in watch.tags {
                tagLiteral(tag)
                expression(tag, types)
            }
        case .cancel(_, let name): if let name { timerName(name, types) }
        case .subscribe(_, let target): subscription(target, types)
        case .fail(let tag, let details):
            expression(tag, types)
            guard let details else { return }
            failureDetails(details, types)
            expression(details, types)
        case .intrinsic(let name, let args):
            if let expected = Self.expectedArguments(name, args.count) {
                report("validate.wrongFunctionArity", e.location, symbol: name, kind: .function, message: "Intrinsic '\(name)' expects \(expected) arguments but got \(args.count).")
            }
            for arg in args { expression(arg, types) }
        case .seeded(let seed, let body):
            expression(seed, types)
            validateSeed(seed, types)
            expression(body, types)
        // A cast or check may name a custom type that is bound only later, such as a record value a message delivers.
        case .check(let value, let type):
            if GesHandleTypeNames.isHandleType(type) { handleTypeName(type, e.location) } else if Self.isUnknownUnit(type) { unknownUnit("'is'", type, e.location) }
            if type == "failure" { noType(type, "':Failure' is no type to test for; use 'is failure'.", e.location) }
            if type == "record" { noType(type, "':Record' is no type to test for; name the record, such as 'is :Name'.", e.location) }
            expression(value, types)
        case .signatureCheck(let value, _, _): expression(value, types)
        // A type value names a type without constructing it; only a handle type must be declared.
        case .typeValue(let type):
            if GesTypeValueNames.referenceText(type) == nil {
                report("validate.invalidTypeConstructor", e.location, symbol: type, kind: .type, message: "':Type' holds a built-in, record, schema, external or handle type, not '\(type)'.")
            } else if GesHandleTypeNames.isHandleType(type) {
                handleTypeName(type, e.location)
            }
        case .cast(let value, let type):
            // A constant that is no value of a date or time type is an error (specs/Semantics/Time.md#binding-errors).
            if let name = GesTemporalConstants.typeName(type), GesTemporalConstants.evaluate(e)?.isNothing == true {
                report("validate.invalidTypeConstructor", e.location, symbol: type, kind: .type, message: "The constant is no value of ':\(name)'.")
            }
            if Self.isUnknownUnit(type) { unknownUnit("'as'", type, e.location) }
            if type == "record" { noType(type, "':Record' is no cast target; use ':Record(type, fields)' to build a Record.", e.location) }
            if type == "failure" { noType(type, "':Failure' is no cast target; use ':Failure(#tag)' to build a failure or 'is failure' to test for one.", e.location) }
            // A handle has no constructor and no cast; only parameter and field types check handles (specs/Language.md#handles).
            if GesHandleTypeNames.isHandleType(type) {
                report("validate.invalidHandleUse", e.location, symbol: type, kind: .type, message: "'as \(type)' is only a parameter or field type; use 'is \(type)' to test a value.")
            } else if case let source = infer(value, types), GesHandleTypeNames.isHandleType(source) {
                if !Self.builtinConstructorType(type), let stateless = statelessAlternative(source) {
                    let message = "'@\(stateless.name)' has no state, so 'as :\(type)' reads nothing; declare it with 'of :State' to read state."
                    report("validate.invalidHandleUse", e.location, symbol: type, kind: .type, message: message)
                } else if GesHandleTypeNames.hasProjection(source) {
                    projectedStateCast(e, type, source)
                }
            }
            expression(value, types)
        default: preconditionFailure()
        }
    }

    private func choiceReferences(_ e: GesExpression, _ types: [String: String]) {
        guard case .choice(let branches, let fallback) = e.kind else { preconditionFailure() }
        for (value, condition) in branches {
            expression(value, types)
            expression(condition, types)
        }
        expression(fallback, types)
    }

    private func selectorReferences(_ e: GesExpression, _ types: [String: String]) {
        guard case .selector(let target, let s) = e.kind else { preconditionFailure() }
        expression(target, types)
        selector(s, e.location) { expression($0, types) }
    }

    // The numbers of arguments an intrinsic takes when it does not take `count`.
    private static func expectedArguments(_ name: String, _ count: Int) -> String? {
        switch name {
        case "min", "max", "clamp": nil
        case "atan2": count == 2 ? nil : "2"
        case "hypot": [2, 3].contains(count) ? nil : "2 or 3"
        case "lengthSquared", "normalize": (1...3).contains(count) ? nil : "1, 2 or 3"
        default: [2, 4, 6].contains(count) ? nil : "2, 4 or 6"
        }
    }

    private func predicateReference(_ name: String, count: Int, _ location: GesSourceLocation) {
        if names.resolvePredicate(name, count: count) == nil {
            let message = "No unique predicate named '\(name)' with \(count) parameters is available."
            report("validate.invalidPredicate", location, symbol: name, kind: .predicate, message: message, missing: .name)
        }
    }

    private func sendDelay(_ delay: GesExpression, _ types: [String: String]) {
        let type = infer(delay, types)
        // An exact Duration delays as its milliseconds; a calendar one has no fixed length (specs/Semantics/Time.md#exact-durations-and-time-quantities).
        if type == "duration" {
            if let parts = GesTemporalConstants.evaluate(delay)?.durationParts, parts.months != 0 || parts.days != 0 {
                report("validate.invalidTypeConstructor", delay.location, symbol: "Duration", kind: .type, message: "Send delay requires an exact Duration without months or days.")
            }
            return
        }
        let time = type.hasPrefix("quantity:") && GesQuantityUnit(quantityName: String(type.dropFirst(9))) == .second
        if !time && !["unknown", "other", "nothing", Self.openType].contains(type) {
            report("validate.invalidTypeConstructor", delay.location, symbol: "Quantity(s)", kind: .type, message: "Send delay requires a time quantity or an exact Duration, for example 0.2s or :Duration(\"PT0.2S\").")
        }
    }

    // The watched operand of a deferred send (specs/Language.md#deferred-sends): a store expression of a declared store
    // keeps its forms (`@X`, `@X(root)` for its parts, `@X(key)`); any other operand is checked only where its type is known.
    private func watched(_ condition: GesWatchKind, _ watched: GesExpression, _ types: [String: String]) {
        let outcome = condition.isOutcome
        if case .store(let typeName, let root, let part) = watched.kind {
            // `@X(:P)` watches the store or an entry through a projection; a filtered one fires on membership.
            let projection = GesHandleTypeNames.projection(typeName)
            if !outcome && !projection.isEmpty, let viewed = handleTypes[GesHandleTypeNames.split(typeName).name],
                !viewed.hasState || viewed.root != nil || viewed.findProjection(projection) == nil
            {
                report("validate.invalidProjection", watched.location, symbol: typeName, kind: .type, message: "':\(projection)' is no projection of '@\(viewed.name)'.")
                return
            }
            if !outcome, let type = handleTypes[GesHandleTypeNames.split(typeName).name], mayOwn(type), root == nil ? part == nil : part == nil || type.part != nil {
                if let root { expression(root, types) }
                if let part { expression(part, types) }
                return
            }
            if !outcome && isUnknownHandleType(typeName) { return unknownHandleType(GesHandleTypeNames.split(typeName).name, watched.location) }
            let message = outcome ? "'on \(Self.watchWord(condition)) of' watches an @Transaction, not '\(typeName)'." : "'\(typeName)' is not a store the host may own."
            report("validate.invalidWatch", watched.location, symbol: typeName, kind: .type, message: message)
            return
        }
        expression(watched, types)
        let type = infer(watched, types)
        if type == "unknown" || type == "nothing" || type == Self.openType { return }
        let transaction = type == "@" + GesHandleType.transactionTypeName
        let handle = type.utf8.count > 1 && type.utf8.first == UInt8(ascii: "@")
        if outcome ? transaction : handle && !transaction && handleTypes[GesHandleTypeNames.split(type).name].map(mayOwn) ?? true { return }
        let message =
            outcome
            ? "'on \(Self.watchWord(condition)) of' watches an @Transaction."
            : handle && !transaction ? "'\(type)' is not a store the host may own." : "'on \(Self.watchWord(condition)) of' watches a handle or a store."
        report("validate.invalidWatch", watched.location, symbol: type == "other" ? "Other" : type, kind: .type, message: message)
    }

    // The operand of a subscription (specs/Language.md#subscriptions): `@X` of a declared type with state, also through
    // one of its projections, `@X(root)` of such a type with a part, or a handle; any other operand is checked only where its type is
    // known, and an Unknown one compiles.
    private func subscription(_ target: GesExpression, _ types: [String: String]) {
        if case .store(let typeName, let root, nil) = target.kind, root == nil || Self.isRootSubscription(target, handleTypes) {
            let name = GesHandleTypeNames.split(typeName).name
            if !Self.isLogType(name) && (handleTypes[name].map(mayOwn) ?? true) {
                let projection = GesHandleTypeNames.projection(typeName)
                if !projection.isEmpty, let stored = handleTypes[name], stored.root != nil || stored.findProjection(projection) == nil {
                    report("validate.invalidProjection", target.location, symbol: typeName, kind: .type, message: "':\(projection)' is no projection of '@\(name)'.")
                    return
                }
                if let root { expression(root, types) }
                return
            }
            report(GesDiagnosticCodes.validateInvalidSubscription, target.location, symbol: typeName, kind: .type, message: "'\(typeName)' is not a store that can be subscribed.")
            return
        }
        expression(target, types)
        let type = infer(target, types)
        if type == "unknown" || type == "nothing" || type == Self.openType { return }
        if GesHandleTypeNames.isHandleType(type) && GesHandleTypeNames.names(type).allSatisfy({ !Self.isLogType($0) && (handleTypes[$0].map(mayOwn) ?? true) }) { return }
        let symbol = type == "other" ? "Other" : type
        report(GesDiagnosticCodes.validateInvalidSubscription, target.location, symbol: symbol, kind: .type, message: "'\(symbol)' is not a handle or a store that can be subscribed.")
    }

    // `@X(root)` subscribes the parts of one root of a type with a part; of any other type it constructs a handle.
    @_spi(Syntax) public static func isRootSubscription(_ target: GesExpression, _ handleTypes: [String: GesHandleType]) -> Bool {
        guard case .store(let typeName, .some, nil) = target.kind else { return false }
        return handleTypes[GesHandleTypeNames.split(typeName).name]?.part != nil
    }

    private static func isLogType(_ name: String) -> Bool { name == GesHandleType.transactionTypeName || name == GesHandleType.conflictTypeName }

    // A watch needs a type with a state (specs/Language.md#deferred-sends): an internal type, or an external type the host
    // owns or serves from a cache that a subscription keeps current.
    private func mayOwn(_ type: GesHandleType) -> Bool { type.isInternal || type.hasState }

    private static func watchWord(_ condition: GesWatchKind) -> String {
        switch condition {
        case .change: "change"
        case .creation: "creation"
        case .removal: "removal"
        case .success: "success"
        case .failure: "failure"
        case .conflict: "conflict"
        case .result: "result"
        }
    }

    // A timer name is Text, a Tag or a handle; statically unknown names are checked at runtime.
    private func timerName(_ name: GesExpression, _ types: [String: String]) {
        expression(name, types)
        let type = infer(name, types)
        if !["text", "tag", "unknown", "other", "nothing", Self.openType].contains(type) && !GesHandleTypeNames.isHandleType(type) {
            report("validate.invalidTypeConstructor", name.location, symbol: "Text", kind: .type, message: "Timer name requires Text, Tag or a handle.")
        }
    }

    // Each alternative of a handle type or union is a declared `@Name`, `@Name~` names a type with versions and
    // `@Name(:P)` a projection of a type with state and without a root, at most once per type in a union.
    private func handleTypeName(_ typeName: String, _ location: GesSourceLocation) {
        let alternatives = GesHandleTypeNames.alternatives(typeName)
        for (index, alternative) in alternatives.enumerated() {
            guard GesHandleTypeNames.isHandleType(alternative) else {
                let written = GesHandleTypeNames.sourceName(alternative)
                report("validate.invalidHandleUse", location, symbol: written, kind: .type, message: "A union is written only of handle types, not '\(written)'.")
                continue
            }
            let (name, versioned) = GesHandleTypeNames.split(alternative)
            let projection = GesHandleTypeNames.projection(alternative)
            guard let type = handleTypes[name] else {
                unknownHandleType(name, location)
                continue
            }
            if versioned && type.version == .none {
                report("validate.invalidHandleUse", location, symbol: alternative, kind: .type, message: "'@\(name)~' needs a handle type with versions.")
            } else if !projection.isEmpty && type.root != nil {
                report("validate.invalidProjection", location, symbol: alternative, kind: .type, message: "'@\(name)' has a root; a projection reads a handle type without one.")
            } else if !projection.isEmpty && !type.hasState {
                report("validate.invalidProjection", location, symbol: alternative, kind: .type, message: "'@\(name)' has no state, which a projection could read.")
            } else if !projection.isEmpty && type.findProjection(projection) == nil {
                report("validate.invalidProjection", location, symbol: alternative, kind: .type, message: "':\(projection)' is no projection of '@\(name)', whose state is ':\(type.stateName)'.")
            } else if alternatives[..<index].contains(where: { other in
                GesHandleTypeNames.isHandleType(other) && GesHandleTypeNames.split(other).name == name && (!projection.isEmpty || !GesHandleTypeNames.projection(other).isEmpty)
            }) {
                report("validate.invalidProjection", location, symbol: alternative, kind: .type, message: "A union holds '@\(name)' with two projections or with and without one.")
            }
        }
    }

    // A member other than the identity of a projected handle must be a field of its projection (specs/Language.md#projections).
    private func projectedMember(_ e: GesExpression, _ member: String, _ typeName: String) {
        for alternative in GesHandleTypeNames.alternatives(typeName) {
            let projectionName = GesHandleTypeNames.projection(alternative)
            guard !projectionName.isEmpty, let projection = handleTypes[GesHandleTypeNames.split(alternative).name]?.findProjection(projectionName) else { continue }
            if !projection.fields.contains(where: { $0.name == member }) && !projection.computedFields.contains(where: { $0.name == member }) {
                report("validate.invalidProjection", e.location, symbol: member, kind: .type, message: "'\(member)' is no field of ':\(projectionName)', the view of '\(alternative)'.")
                return
            }
        }
    }

    // `h as :S` on a projected handle reads no more than its view: the state schema or a projection that does not narrow
    // the view is widening; any other target is an ordinary cast.
    private func projectedStateCast(_ e: GesExpression, _ castType: String, _ typeName: String) {
        // A union reads the view through every alternative that can, so only a cast none of them reads would widen.
        var widening: (alternative: String, view: String)?
        for alternative in GesHandleTypeNames.alternatives(typeName) {
            guard let type = handleTypes[GesHandleTypeNames.split(alternative).name] else { continue }
            let target = type.findProjection(castType)
            if type.stateName != castType && target == nil { continue }
            let projectionName = GesHandleTypeNames.projection(alternative)
            guard !projectionName.isEmpty, let view = type.findProjection(projectionName) else { return }
            if let target, target === view || target.narrows(view) { return }
            if widening == nil { widening = (alternative, projectionName) }
        }
        if let widening {
            report("validate.handleWidening", e.location, symbol: castType, kind: .type, message: "'\(widening.alternative)' reads only ':\(widening.view)', so 'as :\(castType)' would read more.")
        }
    }

    // A value of a statically projected handle type passes only to a view it narrows to (specs/Language.md#projections).
    private func handleView(_ value: GesExpression, _ declaredType: String?, _ types: [String: String]) {
        guard let declaredType, GesHandleTypeNames.isHandleType(declaredType) else { return }
        let sourceType = infer(value, types)
        guard GesHandleTypeNames.isHandleType(sourceType), GesHandleTypeNames.hasProjection(sourceType) else { return }
        for alternative in GesHandleTypeNames.alternatives(sourceType) {
            let viewName = GesHandleTypeNames.projection(alternative)
            let name = GesHandleTypeNames.split(alternative).name
            guard !viewName.isEmpty, let type = handleTypes[name], let view = type.findProjection(viewName) else { continue }
            for target in GesHandleTypeNames.alternatives(declaredType) where GesHandleTypeNames.isHandleType(target) && GesHandleTypeNames.split(target).name == name {
                let targetName = GesHandleTypeNames.projection(target)
                let targetView = targetName.isEmpty ? nil : type.findProjection(targetName)
                if targetView == nil && !targetName.isEmpty { break }
                if let targetView, targetView === view || targetView.narrows(view) { break }
                report("validate.handleWidening", value.location, symbol: target, kind: .type, message: "'\(alternative)' reads only ':\(viewName)', so it cannot pass to '\(target)'.")
                return
            }
        }
    }

    private static func isHandleMetaMember(_ member: String) -> Bool { member.utf8.count > 1 && member.utf8.first == 0x40 }

    // `h.@version` needs a type with versions, `h.@root` types with one root type and any state member types with state;
    // other alternatives are not declared and already reported.
    private func handleMember(_ e: GesExpression, _ member: String, _ typeName: String) {
        var versioned = false
        var stateless: GesHandleType?
        for alternative in GesHandleTypeNames.alternatives(typeName) {
            guard let type = handleTypes[GesHandleTypeNames.split(alternative).name] else { return }
            versioned = versioned || type.version != .none
            if !type.hasState && stateless == nil { stateless = type }
        }
        if let stateless, !Self.isHandleMetaMember(member) {
            let message = "'@\(stateless.name)' has no state, so '\(member)' reads nothing; declare it with 'of :State' to read state."
            report("validate.invalidHandleUse", e.location, symbol: member, kind: .type, message: message)
        } else if member == "@version" && !versioned {
            report("validate.invalidHandleUse", e.location, symbol: typeName, kind: .type, message: "'\(typeName)' has no versions.")
        } else if member == "@root" && typeName.unicodeScalars.contains("|") && GesHandleTypeNames.commonRoot(typeName, handleTypes) == nil {
            report("validate.invalidHandleUse", e.location, symbol: typeName, kind: .type, message: noCommonRoot(typeName))
        }
    }

    // The first declared alternative of a handle type or union without state, whose members other than the identity read nothing.
    private func statelessAlternative(_ typeName: String) -> GesHandleType? {
        for alternative in GesHandleTypeNames.alternatives(typeName) {
            if let type = handleTypes[GesHandleTypeNames.split(alternative).name], !type.hasState { return type }
        }
        return nil
    }

    // Names the two alternatives whose roots differ, or the first one without a root.
    private func noCommonRoot(_ typeName: String) -> String {
        var first: (name: String, root: GesHandleType)?
        for alternative in GesHandleTypeNames.alternatives(typeName) {
            let name = GesHandleTypeNames.split(alternative).name
            guard let root = handleTypes[name]?.root else { return "'@\(name)' has no root, so '\(typeName)' has no common root type." }
            if let first {
                if first.root.name != root.name {
                    return "The root of '@\(first.name)' is '@\(first.root.name)' and the root of '@\(name)' is '@\(root.name)', so '\(typeName)' has no common root type."
                }
            } else {
                first = (name, root)
            }
        }
        return "The alternatives of '\(typeName)' have no common root type."
    }

    private func selector(_ s: GesSelector, _ location: GesSourceLocation, _ visit: (GesExpression) -> Void) {
        let limited = ["choose": "choose count", "take": "slice count", "drop": "slice count", "draw": "draw count"]
        if let what = limited[s.operation] { count(s.count, what, s.location ?? location) }
        if s.operation == "choose" {
            if let predicate = s.expressions.first { visit(predicate) }
            if s.expressions.count > 1 { visit(s.expressions[1]) }
            return
        }
        s.expressions.forEach(visit)
        if let keys = s.keys { visit(keys) }
    }

    // A call must name a declared signature; otherwise the name has another arity, or no callable exists. A labeled call of a
    // binding gives the handler it holds these arguments.
    private func call(_ name: String, _ args: [GesArgument], _ e: GesExpression) {
        let resolved = definitions[callableSignature(name, args.map(\.label))]
        if let resolved, !resolved.isExported { return }
        if resolved != nil || names.hasOnlyExported(name) {
            let message = "'\(name)' is exported and only the application calls it; put what both need into a plain function"
            report("validate.exportedCall", e.location, symbol: name, kind: .function, message: message, missing: resolved == nil ? .name : nil)
        } else if names.has(name) {
            let predicate = names.isPredicate(name)
            report(predicate ? "validate.wrongPredicateArity" : "validate.wrongFunctionArity", e.location, symbol: name, kind: predicate ? .predicate : .function, missing: .name)
        } else {
            let (isUnbound, isHidden) = unboundName(e)
            if isUnbound && !isHidden || args.allSatisfy({ $0.label == "_" }) { report("validate.missingCallable", e.location, symbol: name, kind: .globalDefinition, missing: .name) }
        }
    }

    // `:HandlerSet(...)` takes unlabeled Handlers; a message literal or a repeated handler literal is an error here, while
    // other values that are no distinct Handlers make the set nothing at run time.
    private func handlerSetConstructor(_ args: [GesArgument], _ e: GesExpression) {
        func invalid(_ message: String) { report("validate.invalidTypeConstructor", e.location, symbol: "handlerSet", kind: .type, message: message) }

        var seen: Set<String> = []
        for argument in args {
            if argument.label != "_" { return invalid("A handler set takes unlabeled Handlers such as ':HandlerSet(Stop(), Go(x))'.") }
            switch argument.value.kind {
            case .message(let name, _): return invalid("A handler set holds Handlers, not the Message '\(name)(...)'; write its labels without values.")
            case .handler(let name, let parameters):
                let signature = name + "(" + parameters.map(\.label).joined(separator: ",") + ")"
                if !seen.insert(signature).inserted { return invalid("A handler set holds each signature once, but '\(signature)' repeats.") }
            default: break
            }
        }
    }

    // The date and time forms: their argument shape, and constant arguments that make no value (specs/Semantics/Time.md#binding-errors).
    private func temporalConstructor(_ type: String, _ name: String, _ args: [GesArgument], _ e: GesExpression) {
        func invalid(_ message: String) { report("validate.invalidTypeConstructor", e.location, symbol: type, kind: .type, message: message) }

        if GesLiteralForms.positions(type, args.map(\.label)) == nil { return invalid("Invalid ':\(name)' arguments; see the forms of specs/Semantics/Time.md#constructors.") }
        for argument in args where argument.label == "offset" {
            if let offset = GesConstantFolding.evaluate(argument.value), GesTemporalConstants.offset(offset) == nil {
                return invalid("An offset is 'Z', '+hh:mm', '-hhmm' or '+hh' Text, an exact Duration or a seconds Quantity of whole minutes under 24 hours.")
            }
        }
        if GesTemporalConstants.evaluate(e)?.isNothing == true { invalid("The constant arguments make no ':\(name)' value.") }
    }

    private func failureConstructor(_ args: [GesArgument], _ e: GesExpression, _ types: [String: String]) {
        guard GesLiteralForms.positions("failure", args.map(\.label)) != nil else {
            return report("validate.invalidTypeConstructor", e.location, symbol: "failure", kind: .type, message: "A failure takes a tag and optionally details; use ':Failure(#tag, details)'.")
        }
        if args.count == 2 { failureDetails(args[args[0].label == "details" ? 0 : 1].value, types) }
    }

    // The details of a failure are a Map or a Record; an expression known to be anything else is an error, a value that turns
    // out to be something else at run time is left out (specs/Language.md#failures).
    private func failureDetails(_ details: GesExpression, _ types: [String: String]) {
        if case .fail = details.kind { return }
        var known = false
        if case .list = details.kind { known = true }
        let type = infer(details, types)
        if ["boolean", "nothing", "integer", "float"].contains(type) || type.hasPrefix("@") && !type.contains("|") || type != "map" && Self.builtinConstructorType(type) { known = true }
        if known { report("validate.invalidTypeConstructor", details.location, symbol: "failure", kind: .type, message: "The details of a failure are a Map or a Record.") }
    }

    private func constructor(_ type: String, _ args: [GesArgument], _ e: GesExpression, _ types: [String: String]) {
        func invalid() { report("validate.invalidTypeConstructor", e.location, symbol: type, kind: .type) }

        if ["__split", "__splitWhitespace"].contains(type) { return }
        if type == "failure" { return failureConstructor(args, e, types) }
        if type == "handlerSet" { return handlerSetConstructor(args, e) }
        if let name = GesTemporalConstants.typeName(type) { return temporalConstructor(type, name, args, e) }
        if ["record", "range", "series", "number", "message", "nothing", "percentage", "boolean", "text", "tag", "list", "map", "dice", "bytes", "handler"].contains(type) {
            if type == "message" {
                var isLiteral = false
                if case .message = args.first?.value.kind { isLiteral = true }
                if args.contains(where: { $0.label == "value" || ($0.label == "tags" && !isLiteral) }) { return invalid() }
                if args.count == 2 { tagLiteral(args[1].value) }
            }
            if GesLiteralForms.positions(type, args.map(\.label)) == nil { invalid() }
            return
        }
        if ["vector", "point"].contains(type) {
            for argument in args {
                if case .literal(let value) = argument.value.kind, value.kind == .boolean { return invalid() }
            }
            let labeled = args.filter { $0.label != "_" }
            if labeled.isEmpty && (args.count == 1 || args.count == 2) { return }
            if !labeled.isEmpty && labeled.count != args.count { return invalid() }
            if !labeled.isEmpty || args.isEmpty {
                var previous = -1
                for argument in args {
                    guard let index = ["x", "y", "z"].firstIndex(of: argument.label), index > previous, previous < 0 || index == previous + 1 else { return invalid() }
                    previous = index
                }
                return
            }
            if args.count > 3 { invalid() }
            return
        }
        if ["numeric", "integer", "fractional", "unit"].contains(type) || type.hasPrefix("quantity:") {
            if Self.isUnknownUnit(type) { return unknownUnit("A constructor", type, e.location) }
            if args.count != 1 || args[0].label != "_" { invalid() }
            return
        }
        // Script records and external types take their constructor fields by label; unlabeled fields take positions.
        let external = records[type] == nil ? externalTypes[type] : nil
        let labels: [String]
        if let record = records[type] {
            labels = record.fields.compactMap(\.label)
        } else if let external {
            labels = external.record.fields.map(\.name)
        } else if schemaTypes[type] != nil {
            return report("validate.invalidTypeConstructor", e.location, symbol: type, kind: .type, message: "Schema type ':\(type)' has no constructor.")
        } else {
            return report("validate.invalidTypeConstructor", e.location, symbol: type, kind: .type, message: "Unknown type ':\(type)' in this program." + typeHint(type, isConstructor: true), missing: .type)
        }
        if args.filter({ $0.label == "_" }).count > labels.filter({ $0 == "_" }).count { invalid() }
        let named = Set(labels.filter { $0 != "_" })
        for argument in args where argument.label != "_" {
            if !named.contains(argument.label) {
                invalid()
            } else if let field = records[type]?.fields.first(where: { $0.name == argument.label }) {
                handleView(argument.value, field.type, types)
            }
        }
        // An unlabeled, unknown or repeated label is reported for itself.
        let known = Set(args.map(\.label)).intersection(named)
        if let external, known.count == args.count, !external.constructors.contains(where: { $0.count == known.count && $0.allSatisfy(known.contains) }) {
            report("validate.invalidTypeConstructor", e.location, symbol: type, kind: .type, message: Self.missingConstructorText(type, external.constructors, args))
        }
    }

    private static func missingConstructorText(_ type: String, _ constructors: [[String]], _ args: [GesArgument]) -> String {
        if constructors.isEmpty { return "External type ':\(type)' has no constructor." }
        let declared = constructors.map { "(" + $0.joined(separator: ", ") + ")" }
        return "External type ':\(type)' has no constructor (\(args.map(\.label).joined(separator: ", "))). It has \(declared.joined(separator: ", "))."
    }
}
