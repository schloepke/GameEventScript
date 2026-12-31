// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Host-specific resolution; this object is never retained by the portable Program.
final class GesLinkedProgram {
    struct Handler {
        let signature: GesMessageSignature
        let binding: GesBindingSegment.Entry
        let requiredTags: [GesTagName]
        /// The `|` groups of the handler's `matching` clauses; nil when it has none.
        let requiredTagAlternatives: [[GesTagName]]?
        let excludedTags: [GesTagName]
    }

    var profiler: (any GesProgramProfiler)?
    let textValues: [GesValue]
    /// The string constants as Tag values with their words, for the instructions that load a tag.
    let tagValues: [GesValue]
    /// The Program's instructions in storage this object owns, which the VM's fetch reads after its own range check.
    let code: GesInstructionStore
    let program: GameEventScriptProgram
    var handlers: [Handler] = []
    var records: [UInt16: GesBindingSegment.Entry] = [:]
    var recordsByName: [String: GesBindingSegment.Entry] = [:]
    var extensions: [UInt16: any GesExtensionFunction] = [:]
    var extensionBindings: [UInt16: GesBindingSegment.Entry] = [:]
    var constructors: [UInt16: any GesExternalTypeConstructor] = [:]
    var constructorBindings: [UInt16: GesBindingSegment.Entry] = [:]
    var outbound: [UInt16: GesMessageSignature] = [:]
    // The change request handler of each type the Program decides, in binding order (specs/Language.md#change-requests).
    var changeRequestHandlers: [(typeName: String, entryAddress: UInt16)] = []
    // The host's resolvers by handle type name, which state reads use.
    let handleResolvers: [String: GesHandleBinding]?
    // Each imported handle type with the host's registration, nil when the host registered none.
    private(set) var handleBindings: [String: GesHandleBinding?]?
    private var mapLayouts: [GesMapLayout?]

    private var dataPositions: [UInt32: [Int]?] = [:]
    private var typeReferences: [GesValueObject<GesTypeReference>?] = []

    /// Per instruction, where the member or key it reads was found last in a Map or Record that holds its fields
    /// (`GesValueMap.indexOfKey(_:_:)`). Like the caches above it belongs to this host's use of the Program.
    let keyPlaces: UnsafeMutablePointer<UInt16>

    deinit {
        code.deallocate()
        keyPlaces.deallocate()
    }

    /// Argument positions of a constant data-construction type and label list, resolved on first use;
    /// nil when the shape is invalid and construction yields Nothing.
    func dataConstructionPositions(type: UInt16, labels: UInt16) -> [Int]? {
        let key = UInt32(type) << 16 | UInt32(labels)
        if let positions = dataPositions[key] { return positions }
        let positions = GesLiteralForms.positions(program.stringConstants[Int(type)], program.uint16IndexLists[Int(labels)].map { program.stringConstants[Int($0)] })
        dataPositions[key] = .some(positions)
        return positions
    }

    /// The type value of a LoadType constant, parsed on first use; the validator guarantees canonical text.
    func typeReference(_ stringIndex: UInt16) -> GesValueObject<GesTypeReference> {
        if typeReferences.isEmpty { typeReferences = .init(repeating: nil, count: program.stringConstants.count) }
        if let reference = typeReferences[Int(stringIndex)] { return reference }
        let reference = GesValueObject(GesTypeReference.fromParts(GesTypeReferenceText.parse(program.stringConstants[Int(stringIndex)])!))
        typeReferences[Int(stringIndex)] = reference
        return reference
    }

    // Per string constant, the path of a verb at a nested place (specs/Bytecode.md#transactions).
    private var changePaths: [GesChangePath?] = []

    /// The path template of a TransactionPath constant, parsed on first use; the validator guarantees its form.
    func changePath(_ stringIndex: UInt16) -> GesChangePath {
        if changePaths.isEmpty { changePaths = .init(repeating: nil, count: program.stringConstants.count) }
        if let path = changePaths[Int(stringIndex)] { return path }
        let path = GesChangePath.parseTemplate(program.stringConstants[Int(stringIndex)])!.path
        changePaths[Int(stringIndex)] = path
        return path
    }

    // Per string constant, the declared index of that member name in the last lazy Record shape read with it: an inline
    // cache, so a member read of a lazy Record finds its field without a name search (specs/PublicApi.md#lazy-records).
    @exclusivity(unchecked) private var memberIndexes: [(shape: GesRecordShape?, index: Int)] = []

    /// The declared index of the member name `key` in `shape`, or -1 when the shape has no such field.
    @inline(__always)
    func memberIndex(_ key: UInt16, _ shape: GesRecordShape) -> Int {
        let slot = Int(key)
        if memberIndexes.isEmpty { memberIndexes = .init(repeating: (nil, -1), count: program.stringConstants.count) }
        if memberIndexes[slot].shape !== shape { memberIndexes[slot] = (shape, shape.index(of: program.stringConstants[slot]) ?? -1) }
        return memberIndexes[slot].index
    }

    // Per string constant, the parts of a handle type text, located on first use (Doctrine-2, R9).
    @exclusivity(unchecked) private var handleTypeTexts: [GesVirtualMachine.HandleTypeText?] = []

    /// The parts of the handle type text of a CastCustom, CheckCustomType or store read constant, located on first use; the
    /// validator guarantees that the text names a handle type.
    func handleTypeText(_ stringIndex: UInt16) -> GesVirtualMachine.HandleTypeText {
        let slot = Int(stringIndex)
        if handleTypeTexts.isEmpty { handleTypeTexts = .init(repeating: nil, count: program.stringConstants.count) }
        if let text = handleTypeTexts[slot] { return text }
        let text = GesVirtualMachine.HandleTypeText(program.stringConstants[slot])
        handleTypeTexts[slot] = text
        return text
    }

    private var recordTypeNames: Set<String>?

    // Whether the Program knows a type name as a Record type: a script record it constructs, the state of an internal store
    // or a schema type the host's handle types reach (specs/Schemas.md#schema-types-in-scripts). An external value never
    // passes as such a type.
    func namesRecordType(_ typeName: String) -> Bool {
        if recordTypeNames == nil { recordTypeNames = collectRecordTypeNames() }
        return recordTypeNames!.contains(typeName)
    }

    private func collectRecordTypeNames() -> Set<String> {
        var names = Set(recordsByName.keys)
        // The host's handle types: the compiler knows the schema types of every handle type it is given, also of those the
        // Program never names.
        var bindings = handleResolvers.map { Array($0.values) } ?? []
        for case let binding? in handleBindings?.values ?? [:].values { bindings.append(binding) }
        var pending: [GesResolvedDeclaration] = []
        for binding in bindings {
            let type = binding.type
            if type.isInternal {
                names.insert(type.stateName)
                continue
            }
            guard let state = type.resolved?.state else { continue }
            pending.append(state)
            for projection in type.projections { pending.append(projection.declaration) }
        }
        var visited = Set<ObjectIdentifier>()
        while let declaration = pending.popLast() {
            guard declaration.kind == .schema, !declaration.isAbstract, visited.insert(ObjectIdentifier(declaration)).inserted else { continue }
            names.insert(declaration.name)
            for field in declaration.fields {
                for alternative in field.alternatives { Self.reach(alternative, &pending) }
            }
        }
        return names
    }

    private static func reach(_ type: GesResolvedType, _ pending: inout [GesResolvedDeclaration]) {
        if type.kind == .reference || type.kind == .failure, let reference = type.reference { pending.append(reference) }
        for alternative in type.element ?? [] { reach(alternative, &pending) }
    }

    /// Canonical key order of a constant map-literal key list, computed on first use.
    func mapLayout(_ list: UInt16) -> GesMapLayout {
        if let layout = mapLayouts[Int(list)] { return layout }
        let layout = GesMapLayout(program.uint16IndexLists[Int(list)].map { program.stringConstants[Int($0)] })
        mapLayouts[Int(list)] = layout
        return layout
    }

    init(_ program: GameEventScriptProgram, extensions: (any GesExtensionRegistry)?, types: (any GesExternalTypeRegistry)?, handleResolvers: [String: GesHandleBinding]? = nil, forFunctions: Bool = false) throws {
        self.program = program
        self.handleResolvers = handleResolvers
        textValues = program.stringConstants.map(GesValue.text)
        tagValues = textValues.map(GesValue.tag(constant:))
        mapLayouts = .init(repeating: nil, count: program.uint16IndexLists.count)
        code = GesInstructionStore(program.code.instructions)
        keyPlaces = .allocate(capacity: Swift.max(code.count, 1))
        keyPlaces.initialize(repeating: 0, count: Swift.max(code.count, 1))
        // Handlers whose entries share one group array (as the Program reader produces) share one resolved copy.
        var resolvedAlternatives: [UnsafeRawPointer: [[GesTagName]]] = [:]

        func tagName(_ index: UInt16) -> GesTagName { tagValues[Int(index)].tagName }

        func resolveAlternatives(_ binding: GesBindingSegment.Entry) -> [[GesTagName]]? {
            guard let identity = binding.tagAlternativesIdentity else { return nil }
            if let shared = resolvedAlternatives[identity] { return shared }
            let names = binding.requiredTagAlternatives.map { $0.map(tagName) }
            resolvedAlternatives[identity] = names
            return names
        }

        // Handle and store type bindings keep field data and layout words in their argument list; bindHandleTypes and the
        // host's store declaration read them.
        for binding in program.bindings where binding.kind != .handleType && binding.kind != .storeType {
            let name = program.stringConstants[Int(binding.name)]
            let labels = binding.argumentNames.map { program.stringConstants[Int($0)] }
            switch binding.kind {
            // A caller without a host runs exported functions only: it has no resolvers and no handlers, and an import it misses
            // matters only to the functions that reach it (requireImports).
            case .messageHandler, .messageNameHandler:
                if forFunctions { continue }
                handlers.append(
                    try .init(
                        signature: .init(name: name, parameters: labels),
                        binding: binding,
                        requiredTags: binding.requiredTags.map(tagName),
                        requiredTagAlternatives: resolveAlternatives(binding),
                        excludedTags: binding.excludedTags.map(tagName)
                    )
                )
            case .changeRequestHandler: if !forFunctions { changeRequestHandlers.append((name, binding.entryAddress)) }
            case .record:
                if binding.id != .max { records[binding.id] = binding }
                recordsByName[name] = binding
            case .outboundMessage: if binding.id != .max { outbound[binding.id] = try .init(name: name, parameters: labels) }
            case .extensionCall:
                if binding.id == .max { continue }
                guard let reference = try GesExtensionReference.fromImport(name, labels) else {
                    throw GesDynamicLinkError(code: "link.invalidExtensionReference", program: program.moduleName, message: "External extension reference '\(name)' has an invalid name.")
                }
                guard let function = try extensions?.resolve(reference) else {
                    if forFunctions { continue }
                    throw Self.missingExtension(program, binding.id, reference.signatureID)
                }
                self.extensions[binding.id] = function
                extensionBindings[binding.id] = binding
            case .externalType:
                if binding.id == .max { continue }
                let reference = try GesExternalTypeConstructorReference(typeName: name, argumentLabels: labels)
                guard let constructor = try types?.resolve(reference) else {
                    if forFunctions { continue }
                    throw Self.missingConstructor(program, binding.id, reference.signatureID)
                }
                if constructor.definition.signatureID != reference.signatureID {
                    throw GesDynamicLinkError(
                        code: "link.mismatchedExternalTypeConstructor",
                        program: program,
                        message: "External type constructor registry returned :\(constructor.definition.signatureID) for :\(reference.signatureID)",
                        symbol: reference.signatureID,
                        calls: (.createExternalType, binding.id)
                    )
                }
                constructors[binding.id] = constructor
                constructorBindings[binding.id] = binding
            default: break
            }
        }
        if !forFunctions { try bindHandleTypes() }
    }

    private static func missingExtension(_ program: GameEventScriptProgram, _ bindID: UInt16, _ signature: String) -> GesDynamicLinkError {
        .init(code: "link.missingExtension", program: program, message: "Unknown extension :\(signature)", symbol: signature, calls: (.callExternal, bindID))
    }

    private static func missingConstructor(_ program: GameEventScriptProgram, _ bindID: UInt16, _ signature: String) -> GesDynamicLinkError {
        .init(code: "link.missingExternalTypeConstructor", program: program, message: "Unknown external type constructor :\(signature)", symbol: signature, calls: (.createExternalType, bindID))
    }

    // Refuses a function of a caller without a host that reaches an import its registries do not have.
    func requireImports(_ function: GesExportedFunction) throws {
        func labels(_ binding: GesBindingSegment.Entry) -> [String] { binding.argumentNames.map { program.stringConstants[Int($0)] } }

        for binding in program.bindings where binding.kind == .extensionCall && binding.id != .max && extensions[binding.id] == nil {
            guard function.reachedBinds(.extensionCall).contains(binding.id), let reference = try GesExtensionReference.fromImport(program.stringConstants[Int(binding.name)], labels(binding)) else { continue }
            throw Self.missingExtension(program, binding.id, reference.signatureID)
        }
        for binding in program.bindings where binding.kind == .externalType && binding.id != .max && constructors[binding.id] == nil {
            guard function.reachedBinds(.externalType).contains(binding.id) else { continue }
            throw Self.missingConstructor(program, binding.id, try GesExternalTypeConstructorReference(typeName: program.stringConstants[Int(binding.name)], argumentLabels: labels(binding)).signatureID)
        }
    }

    // The types of the `handle` declarations of the Program, which a caller without a host needs for the keys of the handles its
    // functions make; a host has them in its storage.
    private lazy var declaredHandleTypes: [String: GesHandleType] = {
        var types: [String: GesHandleType] = [:]
        for binding in program.bindings where binding.kind == .storeType {
            let layout = GesStoreTypeLayout.read(binding.argumentNames)
            let name = program.stringConstants[Int(binding.name)]
            let none = GesHandleType.internalKey(false, 0, 0, 0)
            // Only the name of a root matters to the handles keyed by it.
            let root = layout.rooted ? GesHandleType.createInternal(program.stringConstants[Int(layout.rootName)], "", none, nil, false) : nil
            types[name] = GesHandleType.createInternal(name, program.stringConstants[Int(layout.stateName)], layout.parted || !layout.rooted ? layout.key(part: layout.parted) : none, root, layout.parted)
        }
        return types
    }()

    func declaredHandleType(_ typeName: String) -> GesHandleType? { declaredHandleTypes[typeName] }

    // Compares each imported handle type with the host's registration; a type whose state the Program reads needs one.
    private func bindHandleTypes() throws {
        for binding in program.bindings where binding.kind == .handleType {
            let name = program.stringConstants[Int(binding.name)]
            var bound: GesHandleBinding?
            if let registered = handleResolvers?[name] {
                if registered.type.linkHash != GesProgramDumper.handleTypeHash(binding) {
                    throw GesDynamicLinkError(
                        .init(
                            phase: .link,
                            code: GesDiagnosticCodes.linkMismatchedHandleType,
                            message: "The registered handle type @\(name) differs from the one the Program was compiled with.",
                            symbol: name,
                            programName: program.moduleName
                        )
                    )
                }
                bound = registered
            } else if binding.entryAddress != .max {
                throw GesDynamicLinkError(
                    .init(
                        phase: .link,
                        code: GesDiagnosticCodes.linkMissingHandleResolver,
                        message: "No resolver reads the state or the id of several values of @\(name). Register the handle type with the host; for its ids a resolver that answers every read as missing is enough.",
                        symbol: name,
                        sourceLocation: GesSourceCallSites.locateAddress(program, binding.entryAddress),
                        programName: program.moduleName
                    )
                )
            }
            if handleBindings == nil { handleBindings = [:] }
            handleBindings![name] = .some(bound)
        }
    }
}

/// Canonical GesValueMap order for a fixed key list: ascending scalar keys, last duplicate wins.
final class GesMapLayout {
    let inputCount: Int
    let keys: [String]
    /// The words of the keys, or nil when a key is no packed name.
    let shared: GesMapKeys?
    /// Input (staged) position supplying each canonical entry.
    let sources: [Int]

    init(_ inputKeys: [String]) {
        inputCount = inputKeys.count
        let canonical = GesValueMap(inputKeys.enumerated().map { GesMapEntry(key: $0.element, value: .integer(Int64($0.offset))) })
        keys = canonical.keyStorage
        shared = GesMapKeys(words: keys)
        sources = canonical.valueStorage.map { Int($0.integerValue!) }
    }
}
