// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// One handle type registered with its resolver.
@_spi(Network)
public final class GesHandleBinding {
    /// The handle type.
    public let type: GesHandleType
    /// The resolver that answers the type's reads.
    public let resolver: any GesHandleResolver

    // Which source the host registered: a resolver (read-only when authoritative), its own storage or a writable source.
    let kind: GesHandleSourceKind

    // Whether the resolver keeps several views, each read through itself (specs/HostRuntime.md#several-views).
    let hasViews: Bool

    // The type's name, which the VM compares without touching the type, whose reference count lives in a side table.
    let typeName: String
    // More of the type for the same reason: whether it has a state, whether its ids are texts of several values, whether the
    // host may hold its states across invocations and whether a committed state needs no content hash.
    let hasState: Bool
    let hasIdForm: Bool
    let isHeld: Bool
    let isUnhashed: Bool
    // Whether the resolver answers with what a function call left staged, which no later handler may see.
    let isStaged: Bool
    // Whether the host's own storage answers.
    let isOwn: Bool

    /// Creates a binding.
    /// - Parameters:
    ///   - type: The handle type.
    ///   - resolver: The resolver of the type.
    public convenience init(type: GesHandleType, resolver: any GesHandleResolver) { self.init(type: type, resolver: resolver, kind: .resolver) }

    init(type: GesHandleType, resolver: any GesHandleResolver, kind: GesHandleSourceKind) {
        self.type = type
        self.resolver = resolver
        self.kind = kind
        hasViews = resolver.hasViews
        typeName = type.name
        hasState = type.hasState
        hasIdForm = type.holdsIdValues
        isHeld = GesHandleCache.takes(type)
        isUnhashed = type.version == .none || type.version == .revision
        isStaged = resolver is GesStagedSource
        isOwn = resolver is GesInternalStore
    }
}

enum GesHandleSourceKind {
    case resolver
    case storage
    case writable
}

// A resolved handle state: the normalized state Record of the read view, or Nothing for a missing or not visible object,
// and the view's version. A projected read answered with the full state also keeps that state and its version, so the
// cache serves later reads of other views; they live apart, so the states the VM copies on every read stay small.
@_spi(Network)
public struct GesHandleState {
    /// The normalized state Record of the read view, or Nothing for a missing or not visible object.
    public let state: GesValue
    /// The view's version, or Nothing.
    public let version: GesValue
    /// Whether the object exists but is not visible to the reading party.
    public var notVisible = false
    private var fullState: GesHandleFullState?

    init(state: GesValue, version: GesValue, notVisible: Bool = false, full: GesValue = .nothing, fullVersion: GesValue = .nothing) {
        self.state = state
        self.version = version
        self.notVisible = notVisible
        // Only a full state or a full version other than the view's needs the separate part.
        if !full.isNothing || (!fullVersion.isNothing && !GesHandleStates.versionEquals(fullVersion, version)) {
            fullState = GesHandleFullState(state: full, version: fullVersion)
        }
    }

    /// The full state of a projected read the resolver answered with the full state, or Nothing; a read without a projection
    /// keeps its full state in `state`.
    public var full: GesValue { fullState?.state ?? .nothing }
    var fullVersion: GesValue { fullState?.version ?? version }

    /// The version the answer carried, which a later read passes as the held version: that of the full state when the
    /// answer had one, else that of the view; Nothing for an answer without a state.
    public var answerVersion: GesValue { state.isNothing ? .nothing : fullVersion }
}

// The full state and its version of a projected read answered with the full state.
final class GesHandleFullState {
    let state: GesValue
    let version: GesValue

    init(state: GesValue, version: GesValue) {
        self.state = state
        self.version = version
    }
}

/// Resolves handle states for the VM and refs for the host (specs/HostRuntime.md#handles).
@_spi(Network)
public enum GesHandleStates {
    // Asks the type's resolver for the state of the handle's view, checks it against the schema it names and the view,
    // with defaults applied, and checks the versions. Failures throw a runtime fault that ends the handler. A state the host
    // holds passes its version, and an unchanged answer keeps it.
    static func resolve(
        _ binding: GesHandleBinding,
        _ call: GesHandleResolveCall,
        _ handle: GesHandle,
        _ projection: GesSchema?,
        _ party: Int,
        modelChecks: Bool,
        held: GesHandleCache.Entry? = nil
    ) throws -> GesHandleState {
        // An id of several values that is not spelled canonically names no entry, so no source sees it.
        if binding.hasIdForm && !binding.type.takesId(handle) { return missingState }
        call.begin(handle, binding.type, projection, party, heldVersion: held?.answerVersion ?? .nothing)
        defer { call.end() }
        do {
            try binding.resolver.resolve(call)
        } catch let fault as any GesFatalRuntimeError {
            throw fatal(fault)
        } catch {
            throw fault(GesDiagnosticCodes.runtimeHandleResolveFailed, "The resolver of @\(handle.typeName) failed.", handle.description, error)
        }
        // A committed state of the host's own storage read whole and without a version is the answer as it is.
        if call.committed && projection == nil && binding.isUnhashed && !handle.hasVersion { return GesHandleState(state: call.record, version: call.version) }
        return try check(binding.type, call, modelChecks: modelChecks, held: held?.state)
    }

    /// Asks the resolver for all calls of the batch at once; the caller checks each call and ends the batch.
    /// - Parameters:
    ///   - binding: The type and its resolver.
    ///   - batch: The calls.
    /// - Throws: A runtime error when the resolver fails.
    public static func resolveMany(_ binding: GesHandleBinding, _ batch: GesHandleResolveBatch) throws {
        do {
            try binding.resolver.resolveMany(batch)
        } catch let fault as any GesFatalRuntimeError {
            throw fault
        } catch {
            let first = batch[0].handle
            throw fault(GesDiagnosticCodes.runtimeHandleResolveFailed, "The resolver of @\(first.typeName) failed.", first.description, error)
        }
    }

    /// Checks the answer of one call while it is still valid. A model answer is trusted unless the host checks models. An
    /// unchanged answer keeps the held state, the one the asker passed as the call's held version.
    /// - Parameters:
    ///   - type: The handle type.
    ///   - call: The answered call.
    ///   - modelChecks: Whether a model answer is checked like a Record answer.
    ///   - held: The state the asker holds for the call's held version, kept by an unchanged answer.
    /// - Returns: The checked state.
    /// - Throws: A runtime error when the answer is invalid.
    public static func check(_ type: GesHandleType, _ call: GesHandleResolveCall, modelChecks: Bool, held: GesHandleState? = nil) throws -> GesHandleState {
        let handle = call.handle
        let answer = call.answer
        // An unchanged answer to a held version costs no text; the symbol of a fault is written only then.
        if answer == .unchanged {
            guard !call.heldVersion.isNothing else {
                let unheld = handle.description
                throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The resolver of @\(handle.typeName) answered unchanged, but no version of \(unheld) is held.", unheld)
            }
            return held ?? GesHandleState(state: .nothing, version: .nothing)
        }
        let symbol = Symbol(handle: handle)
        let passed = call.version
        if answer == .none || answer == .several {
            throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The resolver of @\(handle.typeName) must give exactly one answer.", symbol)
        }
        if answer == .pending {
            throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The resolver of @\(handle.typeName) answered pending outside a resolve of current state.", symbol)
        }
        if !passed.isNothing && !isVersionOf(type.version, passed) {
            throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The resolver of @\(handle.typeName) passed no valid version of its type.", symbol)
        }
        if answer == .missing || answer == .notVisible {
            return GesHandleState(state: .nothing, version: try resolved(type, handle, passed, symbol, required: false), notVisible: answer == .notVisible)
        }
        // The host's own stores answer Records of the Program's state type, normalized when they were committed.
        if type.isInternal {
            let revision = try resolved(type, handle, passed, symbol, required: true)
            return GesHandleState(state: call.record, version: revision, notVisible: false, full: .nothing, fullVersion: revision)
        }

        let projection = call.projection
        // A committed state of the host's own storage was checked and normalized when it was committed and carries its computed
        // fields; it is taken as it is (specs/HostRuntime.md#reading-the-storage).
        let (delivered, state) =
            switch answer {
            case _ where call.committed: (type.resolved.state!, call.record)
            case .document: try checkedState(type, projection, call.text!, symbol, derive: true)
            case .model: try modelState(type, projection, call.anyModel!, symbol, checks: modelChecks)
            default: try checkedRecord(type, projection, call.record, symbol, derive: true)
            }
        let view = projection?.declaration ?? type.resolved.state!
        let projected = delivered === view ? state : try project(view, state, symbol, call.projections)
        let full = delivered === type.resolved.state && projection != nil ? state : .nothing
        if type.version == .gesHash {
            // A model answer is trusted unless the host checks models, and so is the content hash its resolver passes with it
            // (specs/HostRuntime.md#model-answers); a projected view of it is still hashed.
            let computed = answer == .model && !modelChecks && !passed.isNothing ? passed : try hash(type, delivered, state)
            if !passed.isNothing && !versionEquals(passed, computed) {
                throw fault(GesDiagnosticCodes.runtimeHandleVersionMismatch, "The content hash of \(symbol) differs.", symbol)
            }
            // An object outside a filtered view reads as nothing and has no version there.
            if projected.isNothing { return GesHandleState(state: .nothing, version: .nothing, notVisible: false, full: full, fullVersion: computed) }
            let viewVersion = delivered === view ? computed : try hash(type, view, projected)
            if handle.hasVersion && !versionEquals(handle.version, viewVersion) {
                throw fault(GesDiagnosticCodes.runtimeHandleVersionMismatch, "The content hash of \(symbol) differs.", symbol)
            }
            return GesHandleState(state: projected, version: viewVersion, full: full, fullVersion: computed)
        }

        let version = try resolved(type, handle, passed, symbol, required: !call.unversioned)
        return GesHandleState(state: projected, version: projected.isNothing ? .nothing : version, full: full, fullVersion: version)
    }

    /// The state of one view of an object whose full state a resolver answered and the caller checked without a projection: what
    /// `check` gives for a call with that projection (specs/Network.md#push-work). An object outside a filtered view keeps its
    /// full state and has no state there.
    /// - Parameters:
    ///   - type: The handle type.
    ///   - handle: The read handle.
    ///   - projection: The view's projection.
    ///   - full: The checked full state.
    /// - Throws: A handle fault when the state does not fit the projection.
    public static func through(_ type: GesHandleType, _ handle: GesHandle, _ projection: GesSchema, _ full: GesHandleState) throws -> GesHandleState {
        if full.state.isNothing { return full }
        let view = projection.declaration
        let projected = try project(view, full.state, Symbol(handle: handle), nil)
        if projected.isNothing { return GesHandleState(state: .nothing, version: .nothing, full: full.state, fullVersion: full.version) }
        let version = type.version == .gesHash ? try hash(type, view, projected) : full.version
        return GesHandleState(state: projected, version: version, full: full.state, fullVersion: full.version)
    }

    // The state of a narrower view derived from a cached wider state, with that view's version. A content hash the
    // handle carries must be the view's. An object outside a filtered view reads as nothing, without version.
    static func narrow(_ type: GesHandleType, _ handle: GesHandle, _ projection: GesSchema, _ wider: GesHandleState, _ plans: GesProjectedRecordPlans? = nil) throws -> GesHandleState {
        if wider.state.isNothing { return GesHandleState(state: .nothing, version: wider.version, notVisible: wider.notVisible) }
        let symbol = Symbol(handle: handle)
        let projected = try project(projection.declaration, wider.state, symbol, plans)
        if projected.isNothing { return GesHandleState(state: .nothing, version: .nothing) }
        if type.version != .gesHash { return GesHandleState(state: projected, version: wider.version) }
        let version = try hash(type, projection.declaration, projected)
        if handle.hasVersion && !versionEquals(handle.version, version) {
            throw fault(GesDiagnosticCodes.runtimeHandleVersionMismatch, "The content hash of \(symbol) differs.", symbol)
        }
        return GesHandleState(state: projected, version: version)
    }

    private static func hash(_ type: GesHandleType, _ declaration: GesResolvedDeclaration, _ state: GesValue) throws -> GesValue {
        GesValue.bytes(try GesSchemaValues.projectedHash(type, declaration, state).bytes)
    }

    private static func project(_ view: GesResolvedDeclaration, _ state: GesValue, _ symbol: Symbol, _ plans: GesProjectedRecordPlans?) throws -> GesValue {
        do {
            return try GesSchemaValues.project(view, state, plans)
        } catch let error as GesWireError {
            throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The state of \(symbol) does not fit :\(view.name).", symbol, error)
        }
    }

    // The schema an answer may name: the state schema, the read projection, or a projection between them.
    private static func answerDeclaration(_ type: GesHandleType, _ projection: GesSchema?, _ name: String?) -> GesResolvedDeclaration? {
        guard let name else { return nil }
        if GesText.scalarEqual(name, type.stateName) { return type.resolved.state }
        guard let projection else { return nil }
        if GesText.scalarEqual(name, projection.name) { return projection.declaration }
        if let between = type.findProjection(name), projection.declaration.narrows(between.declaration) { return between.declaration }
        return nil
    }

    private static func expected(_ type: GesHandleType, _ projection: GesSchema?) -> String {
        projection.map { ":\(type.stateName) or :\($0.name)" } ?? ":\(type.stateName)"
    }

    // The ref of a handle turned into its version by the type's resolver, or nil when the resolver knows no such ref.
    static func resolveRef(_ binding: GesHandleBinding?, _ handle: GesHandle) throws -> GesHandle? {
        if handle.ref.isNothing { return handle }
        if let binding, !binding.type.takesId(handle) { return nil }
        let symbol = handle.description
        guard let binding else {
            throw GesHandleError(code: GesDiagnosticCodes.runtimeHandleResolveFailed, symbol: symbol, message: "No resolver turns refs of @\(handle.typeName) into versions.")
        }
        let version: GesValue
        do {
            version = try binding.resolver.resolveRef(handle)
        } catch let fault as any GesFatalRuntimeError {
            throw fault
        } catch {
            throw GesHandleError(code: GesDiagnosticCodes.runtimeHandleResolveFailed, symbol: symbol, message: "The resolver of @\(handle.typeName) failed.", underlyingError: error)
        }
        if version.isNothing { return nil }
        guard isVersionOf(binding.type.version, version), let versioned = try? handle.withVersion(version) else {
            throw GesHandleError(code: GesDiagnosticCodes.runtimeHandleResolveFailed, symbol: symbol, message: "The resolver of @\(handle.typeName) returned no valid version.")
        }
        return versioned
    }

    // Whether the value is a version of the kind; a type without versions has none.
    static func isVersionOf(_ kind: GesHandleVersionKind, _ version: GesValue) -> Bool {
        switch kind {
        case .revision: version.valueKind == .integer && version.unit == .none
        case .sha1: version.valueKind == .bytes && version.asBytes.count == GesHash20.length
        case .sha256, .gesHash: version.valueKind == .bytes && version.asBytes.count == GesHash32.length
        case .none: false
        }
    }

    /// Whether two versions are equal: both Integers or both Bytes with equal contents, or both Nothing.
    /// - Parameters:
    ///   - left: One version.
    ///   - right: The other version.
    /// - Returns: true when they are equal.
    public static func versionEquals(_ left: GesValue, _ right: GesValue) -> Bool {
        if left.valueKind != right.valueKind { return false }
        switch left.valueKind {
        case .integer: return left.asInteger == right.asInteger
        case .bytes: return left.asBytes == right.asBytes
        default: return left.isNothing && right.isNothing
        }
    }

    // The version of a revision or hash type: the passed one, which must match the carried one, else the carried one. A
    // state needs one of them; a missing object may have none.
    private static func resolved(_ type: GesHandleType, _ handle: GesHandle, _ passed: GesValue, _ symbol: Symbol, required: Bool) throws -> GesValue {
        if type.version == .none { return .nothing }
        if passed.isNothing {
            if required && !handle.hasVersion {
                throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The resolver of @\(handle.typeName) passed no version for \(symbol), which carries none.", symbol)
            }
            return handle.version
        }
        if handle.hasVersion && !versionEquals(passed, handle.version) {
            throw fault(GesDiagnosticCodes.runtimeHandleVersionMismatch, "The resolver of @\(handle.typeName) delivered another version of \(symbol).", symbol)
        }
        return passed
    }

    // The state Record of an external type, checked and normalized as a resolver's answer is (specs/HostRuntime.md#sources); nil
    // when it does not fit the state schema.
    static func normalized(_ type: GesHandleType, _ record: GesValue) -> GesValue? { try? checked(type, record) }

    // The state a script reads of a Record a block committed to the host's own storage: checked and normalized as a Record
    // answer is, with the computed fields added.
    // `earlier` is a committed Record of which this one may share parts, with the state read of it.
    static func derived(_ type: GesHandleType, _ record: GesValue, earlier: (stored: GesValue, read: GesValue)? = nil) throws -> GesValue {
        if let plan = type.statePlan, record.kind == .record, record.isRecord(named: type.stateName) {
            let (outcome, state) = plan.normalize(record, names: type.names, derive: true, earlier: earlier)
            if outcome == .same || outcome == .changed { return state }
        }
        return try checkedRecord(type, nil, record, Symbol(text: "@" + type.name), derive: true).1
    }

    // The same for a caller that reports why a state does not fit: it throws runtime.invalidHandleState.
    static func checked(_ type: GesHandleType, _ record: GesValue) throws -> GesValue {
        try checkedRecord(type, nil, record, Symbol(text: "@" + type.name), derive: false).1
    }

    // A model answer: the model must name the state schema, the read projection or one between them with the schema hash the
    // host knows. Its value already holds the defaults and computed fields and leaves out absent optional fields, so the host
    // keeps it as it is; with model checks, or with added fields, the host checks its stored value like a Record answer instead.
    private static func modelState(_ type: GesHandleType, _ projection: GesSchema?, _ model: any GesModel, _ symbol: Symbol, checks: Bool) throws -> (GesResolvedDeclaration, GesValue) {
        let named = Swift.type(of: model)
        guard let declaration = answerDeclaration(type, projection, named.schemaName), declaration.schemaHash == named.schemaHash else {
            throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The model answering \(symbol) is no \(expected(type, projection)) model of this schema set.", symbol)
        }
        if checks { return try checkedRecord(type, projection, model.toStoredValue(), symbol, derive: true) }
        let state = GesSchemaValues.keptFailures(declaration, model.toGesValue())
        // Nothing has checked what a model holds in its added fields, and a set without them refuses it.
        if declaration.reachesOpen && GesSchemaValues.holdsAdded(declaration, state) { return try checkedRecord(type, projection, model.toStoredValue(), symbol, derive: true) }
        return (declaration, state)
    }

    // A Record answer checked directly against the schema it names, as a document answer would be checked after printing it
    // (GesSchemaValueCheck), as a Record with defaults applied and, for a state a script reads, computed fields added, with
    // that schema. No text is printed or read.
    private static func checkedRecord(_ type: GesHandleType, _ projection: GesSchema?, _ record: GesValue, _ symbol: Symbol, derive: Bool) throws -> (GesResolvedDeclaration, GesValue) {
        guard record.kind == .record, let declaration = answerDeclaration(type, projection, record.customTypeName) else {
            throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The state of \(symbol) is no \(expected(type, projection)) Record.", symbol)
        }
        if let plan = type.statePlan, declaration === type.resolved.state {
            let (outcome, state) = plan.normalize(record, names: type.names, derive: derive)
            if outcome == .same || outcome == .changed { return (declaration, state) }
        }
        return (declaration, try fullyChecked(type, projection, record, symbol, declaration, derive: derive))
    }

    // The full check, which says why a state does not fit, and the normalization after it. GesStatePlan gives the same state in one
    // walk where it can.
    static func fullyChecked(_ type: GesHandleType, _ projection: GesSchema?, _ record: GesValue, _ symbol: Symbol, _ declaration: GesResolvedDeclaration, derive: Bool) throws -> GesValue {
        let (failure, chosen) = GesSchemaValueCheck.failing(record.asMap!, declaration, type.names)
        if let failure { throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The state of \(symbol) does not fit :\(declaration.name).", symbol, failure) }
        do {
            return try GesSchemaValues.normalizeState(declaration, GesSchemaValues.documentShapes(declaration, record, chosen: chosen), type.declarations, chosen: chosen, derive: derive)
        } catch let error as GesWireError {
            throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The state of \(symbol) does not fit \(expected(type, projection)).", symbol, error)
        }
    }

    // The document read and checked against the schema it names, as a Record with defaults applied and, for a state a
    // script reads, computed fields added, with that schema. A committed state keeps only its stored fields.
    private static func checkedState(
        _ type: GesHandleType,
        _ projection: GesSchema?,
        _ text: String,
        _ symbol: Symbol,
        derive: Bool
    ) throws -> (GesResolvedDeclaration, GesValue) {
        do {
            let syntax = GesDocumentReader.read(text, names: true)
            // Bare names have their values once the check gave them.
            var value = GesValue.nothing
            if syntax.hasNames { try GesDocumentReading.validate(syntax) } else { value = try GesDocumentReading.read(syntax).0 }
            var named: String?
            if case .type(let name) = syntax.schema { named = name }
            guard let declaration = answerDeclaration(type, projection, named) else {
                throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The state document of \(symbol) does not name \(expected(type, projection)).", symbol)
            }
            let (failure, chosen, names, _) = try GesSchemaDocumentCheck.choosing(syntax, declaration, nil, names: type.names)
            if let failure { throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The state of \(symbol) does not fit :\(declaration.name).", symbol, failure) }
            if syntax.hasNames { value = try GesDocumentReading.read(syntax, names: names).0 }
            return (declaration, try GesSchemaValues.normalizeState(declaration, GesSchemaValues.documentShapes(declaration, value, chosen: chosen), type.declarations, chosen: chosen, derive: derive))
        } catch let error as GesDocumentError {
            throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The state document of \(symbol) does not read.", symbol, error)
        } catch let error as GesWireError {
            throw fault(GesDiagnosticCodes.runtimeInvalidHandleState, "The state of \(symbol) does not fit \(expected(type, projection)).", symbol, error)
        }
    }

    /// Asks the resolver for the handles of the store or of one root's parts.
    /// - Parameters:
    ///   - binding: The type and its resolver.
    ///   - root: nil for every handle, else the root whose parts are listed.
    ///   - projection: Of a resolver with several views, the projection whose view to list; empty without one.
    /// - Returns: The handles; nil for a type that does not enumerate.
    /// - Throws: A runtime error when the resolver fails.
    public static func handles(_ binding: GesHandleBinding, _ root: GesHandle?, projection: String = "") throws -> [GesHandle]? {
        if let root, !binding.type.takesId(root) { return [] }
        let handles: [GesHandle]?
        do {
            handles = try binding.hasViews ? binding.resolver.handles(root: root, projection: projection) : binding.resolver.handles(root: root)
        } catch let fault as any GesFatalRuntimeError {
            throw fatal(fault)
        } catch {
            throw fault(GesDiagnosticCodes.runtimeHandleResolveFailed, "The resolver of @\(binding.type.name) failed to list its handles.", "@" + binding.type.name, error)
        }
        if let handles, binding.type.idForm != nil {
            for handle in handles { try checkListed(binding.type, handle) }
        }
        return handles
    }

    // A handle a source lists has the canonical text of its id of several values.
    static func checkListed(_ type: GesHandleType, _ handle: GesHandle) throws {
        if !type.takesId(handle) { throw invalidHandles(type, "the handle \(handle), whose id is not the canonical text") }
    }

    // Starts the source's native enumeration of the store or of one root's parts; nil when it does not enumerate.
    static func enumerate(_ binding: GesHandleBinding, _ root: GesHandle?) throws -> GesHandleEnumeration? {
        if let root, !binding.type.takesId(root) { return nil }
        do {
            return try binding.resolver.enumerate(root: root)
        } catch let fault as any GesFatalRuntimeError {
            throw fault
        } catch {
            throw fault(GesDiagnosticCodes.runtimeHandleResolveFailed, "The source of @\(binding.type.name) failed to enumerate.", "@" + binding.type.name, error)
        }
    }

    /// The state of an object that exists but is not visible to the reading party.
    public static var notVisibleState: GesHandleState { GesHandleState(state: .nothing, version: .nothing, notVisible: true) }

    /// The state of an object that does not exist.
    public static var missingState: GesHandleState { GesHandleState(state: .nothing, version: .nothing) }

    /// The runtime error of a resolver answer the reader cannot use, such as a view's Record where the full state is needed.
    /// - Parameters:
    ///   - message: The message.
    ///   - symbol: The handle read, as text.
    /// - Returns: The error.
    public static func invalidState(_ message: String, _ symbol: String) -> any Error {
        fault(GesDiagnosticCodes.runtimeInvalidHandleState, message, symbol)
    }

    /// The error for a list of handles the resolver gave that a store read cannot use.
    /// - Parameters:
    ///   - type: The handle type.
    ///   - reason: What is wrong with the list.
    /// - Returns: The runtime error.
    public static func invalidHandles(_ type: GesHandleType, _ reason: String) -> any Error {
        fault(GesDiagnosticCodes.runtimeHandleResolveFailed, "The resolver of @\(type.name) listed \(reason).", "@" + type.name)
    }

    // The text form of the handle or type a fault names, written only when a fault is thrown, so a valid answer costs no text.
    struct Symbol: CustomStringConvertible {
        var handle: GesHandle?
        var text: String?

        init(handle: GesHandle) { self.handle = handle }

        init(text: String) { self.text = text }

        var description: String { text ?? handle!.description }
    }

    private static func fault(_ code: String, _ message: String, _ symbol: Symbol, _ inner: (any Error)? = nil) -> GesRuntimeError {
        fault(code, message, symbol.description, inner)
    }

    static func fault(_ code: String, _ message: String, _ symbol: String, _ inner: (any Error)? = nil) -> GesRuntimeError {
        GesRuntimeError(diagnostic: .init(phase: .runtime, code: code, message: message, symbol: symbol, technicalDetails: inner.map { String(describing: $0) }), isAnswerFailure: true)
    }

    // Whether what `resolve` or `handles` threw is an ordinary error or an invalid answer of the source itself, which rejects a
    // store load or a change request with #sourceFailed (specs/HostRuntime.md#change-requests); a fatal error goes through both.
    static func isSourceFailure(_ error: any Error) -> Bool { (error as? GesRuntimeError)?.isAnswerFailure ?? !(error is any GesFatalRuntimeError) }

    // A fatal error as a resolver threw it, also one that another host made of an answer of its own resolver.
    private static func fatal(_ thrown: any GesFatalRuntimeError) -> any GesFatalRuntimeError {
        (thrown as? GesRuntimeError).map { GesRuntimeError(diagnostic: $0.diagnostic) } ?? thrown
    }

    // Values that hold a handle with a ref, which never enter the VM. The walk enters only containers that hold a handle;
    // beyond recursionDepth levels it continues on an explicit stack, so no nesting escapes the check.
    static func holdsRef(_ value: GesValue) -> Bool {
        var none: [GesValue]?
        return value.mayHoldHandle && holds(value, nil, 0, &none)
    }

    // Values that hold a handle of one of the host's internal types, which never leave the host.
    static func holdsInternal(_ value: GesValue, _ storage: GesStorage) -> Bool {
        var none: [GesValue]?
        return value.mayHoldHandle && holds(value, storage, 0, &none)
    }

    private static let recursionDepth = 256

    // A handle with a ref, or with `internals` a handle of an internal type.
    private static func matches(_ handle: GesHandle, _ internals: GesStorage?) -> Bool {
        guard let internals else { return !handle.ref.isNothing }
        return internals.isInternal(handle.typeName)
    }

    // Checks the value and its children at once, or pushes the children onto `deep` when it is given.
    private static func holds(_ value: GesValue, _ internals: GesStorage?, _ depth: Int, _ deep: inout [GesValue]?) -> Bool {
        switch value.kind {
        case .handle:
            return matches(value.handleValue!, internals)
        case .list:
            for item in value.asList where childHolds(item, internals, depth, &deep) { return true }
            return false
        case .message:
            for argument in value.messageValue!.arguments.values where childHolds(argument, internals, depth, &deep) { return true }
            return false
        case .record where value.lazyRecord != nil:
            // A lazy Record keeps its handles in its handle and nested fields, read through its source without its map.
            let lazy = value.lazyRecord!
            for (index, kind) in lazy.shape.fieldKinds.enumerated() where kind == .handle || kind == .nested {
                if childHolds(lazy.readField(index), internals, depth, &deep) { return true }
            }
            return false
        case .map, .record:
            let map = value.asMap!
            for index in 0..<map.length where map.handleKey(at: index).map({ matches($0, internals) }) == true || childHolds(map.value(at: index), internals, depth, &deep) {
                return true
            }
            return false
        case .nothing:
            return value.failurePayload.map { childHolds($0.details, internals, depth, &deep) } ?? false
        default:
            return false
        }
    }

    private static func childHolds(_ child: GesValue, _ internals: GesStorage?, _ depth: Int, _ deep: inout [GesValue]?) -> Bool {
        if !child.mayHoldHandle { return false }
        if deep != nil {
            deep!.append(child)
            return false
        }
        if depth + 1 < recursionDepth {
            var none: [GesValue]?
            return holds(child, internals, depth + 1, &none)
        }
        return deepHolds(child, internals)
    }

    private static func deepHolds(_ value: GesValue, _ internals: GesStorage?) -> Bool {
        var pending: [GesValue]? = [value]
        while let current = pending!.popLast() {
            if holds(current, internals, 0, &pending) { return true }
        }
        return false
    }

    // The first message argument that holds a handle of an internal type, or -1.
    static func internalArgument(_ message: GameEventScriptMessage, _ storage: GesStorage) -> Int {
        let arguments = message.arguments
        for index in 0..<arguments.count where holdsInternal(arguments.valueAt(index), storage) { return index }
        return -1
    }

    // The first message argument that holds a ref, or -1.
    static func refArgument(_ message: GameEventScriptMessage) -> Int {
        let arguments = message.arguments
        for index in 0..<arguments.count where holdsRef(arguments.valueAt(index)) { return index }
        return -1
    }

    static func unresolvedRef(_ path: String) -> GesWireError { GesWireError(code: GesWireError.unresolvedRef, path: path) }

    // The runtime fault of a value with a ref that a callback hands to a script.
    static func unresolvedRefFault(_ symbol: String) -> GesRuntimeError {
        GesRuntimeError(diagnostic: .init(phase: .runtime, code: GesWireError.unresolvedRef, message: "\(symbol) returned a handle with an unresolved ref.", symbol: symbol))
    }
}
