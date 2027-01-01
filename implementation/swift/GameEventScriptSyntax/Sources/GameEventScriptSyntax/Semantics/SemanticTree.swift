// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) public struct GesSource {
    // The text without a byte order mark.
    @_spi(Syntax) public let text: String
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let id: UInt32
    // The text as it was added.
    @_spi(Syntax) public let givenText: String
}

extension GesSourceLocation {
    /// The source without a range: an instruction of a node that the source does not write itself carries no source mapping.
    @_spi(Syntax) public var withoutRange: GesSourceLocation { .init(sourceName: sourceName, moduleName: moduleName, sourceID: sourceID) }
}

// Unary operators of the source language; `predicate` wraps an extension predicate call.
@_spi(Syntax) public enum GesUnaryOperator {
    case parse
    case parseStrict
    case negate
    case not
    case hasValue
    case empty
    case chance
    case abs
    case naturalLog
    case exp
    case floor
    case ceil
    case truncate
    case roundHalfEven
    case roundHalfUp
    case roundHalfDown
    case degreeToRadians
    case degreeFromRadians
    case wrapDegree
    case sin
    case cos
    case tan
    case asin
    case acos
    case atan
    // `type of x`.
    case typeOf
    // `x is failure`, `failure of x` and `failure details of x`.
    case isFailure
    case failureOf
    case failureDetailsOf
    case predicate

    // Function-style prefix operator after multi-word forms such as `wrap degree` are resolved.
    @_spi(Syntax) public init?(prefixText: String) {
        switch prefixText {
        case "abs": self = .abs
        case "ln": self = .naturalLog
        case "exp": self = .exp
        case "chance": self = .chance
        case "floor": self = .floor
        case "ceil": self = .ceil
        case "truncate": self = .truncate
        case "rad": self = .degreeToRadians
        case "deg": self = .degreeFromRadians
        case "wrapDegree": self = .wrapDegree
        case "roundHalfEven": self = .roundHalfEven
        case "roundHalfUp": self = .roundHalfUp
        case "roundHalfDown": self = .roundHalfDown
        case "sin": self = .sin
        case "cos": self = .cos
        case "tan": self = .tan
        case "asin": self = .asin
        case "acos": self = .acos
        case "atan": self = .atan
        default: return nil
        }
    }
}

// Binary operators of the source language. `not in` parses as `not` applied to `contains`, as in C#.
@_spi(Syntax) public enum GesBinaryOperator {
    case or
    case xor
    case and
    case implies
    case equal
    case notEqual
    case less
    case greater
    case lessOrEqual
    case greaterOrEqual
    case add
    case subtract
    case multiply
    case divide
    case integerDivide
    case modulo
    case remainder
    case power
    case `default`
    case contains
    case containsValue
    case startsWith
    case endsWith
    case union
    case intersect
    case zip

    // Operator spelled by an infix source token, after multi-word forms are resolved.
    // The binary operator a token kind spells; `in`, `starts` and `ends` complete their forms in the parser.
    @_spi(Syntax) public init?(_ kind: GesTokenKind) {
        switch kind {
        case .operatorOr: self = .or
        case .operatorXor: self = .xor
        case .operatorAnd: self = .and
        case .operatorImplication: self = .implies
        case .operatorEqual: self = .equal
        case .operatorNotEqual: self = .notEqual
        case .operatorLess: self = .less
        case .operatorGreater: self = .greater
        case .operatorLessOrEqual: self = .lessOrEqual
        case .operatorGreaterOrEqual: self = .greaterOrEqual
        case .operatorPlus: self = .add
        case .operatorMinus: self = .subtract
        case .operatorMultiply: self = .multiply
        case .operatorDivide: self = .divide
        case .operatorIntegerDivide: self = .integerDivide
        case .operatorModulo: self = .modulo
        case .operatorRemainder: self = .remainder
        case .operatorPower: self = .power
        case .default: self = .default
        case .in: self = .contains
        case .operatorCollectionUnion: self = .union
        case .operatorCollectionIntersect: self = .intersect
        case .zip: self = .zip
        default: return nil
        }
    }
}

@_spi(Syntax) public struct GesParameter {
    @_spi(Syntax) public let label: String
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let type: String?
    @_spi(Syntax) public let location: GesSourceLocation
    // Marked `resolved`: the host makes the handle's state current before the handler runs.
    @_spi(Syntax) public var resolved = false

    @_spi(Syntax) public init(
        label: String,
        name: String,
        type: String?,
        location: GesSourceLocation,
        resolved: Bool = false
    ) {
        self.label = label
        self.name = name
        self.type = type
        self.location = location
        self.resolved = resolved
    }
}

@_spi(Syntax) public struct GesArgument {
    @_spi(Syntax) public let label: String
    @_spi(Syntax) public let value: GesExpression
    // From the label through the value; a synthesized argument uses its value's range.
    @_spi(Syntax) public let location: GesSourceLocation

    @_spi(Syntax) public init(label: String, value: GesExpression, location: GesSourceLocation? = nil) {
        self.label = label
        self.value = value
        self.location = location ?? value.location
    }
}

@_spi(Syntax) public final class GesExpression {
    // The assembly and selector payloads are boxed: inline they would size every Kind value, and unoptimized builds
    // reserve stack for each one that the recursive parser and compiler passes create.
    @_spi(Syntax) public enum Kind {
        indirect case assembly(GesAssembly)
        case literal(GesConstant)
        case name(String)
        case constant(String)
        case unary(GesUnaryOperator, GesExpression)
        case binary(GesBinaryOperator, GesExpression, GesExpression)
        case between(GesExpression, GesExpression, GesExpression)
        case call(String, [GesArgument])
        case extensionCall(String, String, [GesArgument])
        case constructor(String, [GesArgument])
        // Publish flag, message, tags, delay, timer name and whether the timer repeats.
        case send(Bool, GesExpression, [GesExpression], GesExpression?, GesExpression?, Bool)
        // A deferred send `emit|publish on [every] CONDITION of X ...`, boxed like the assembly payload.
        indirect case watch(GesWatch)
        // Timer cancellation: mode 0 cancels the named key, 1 all named timers, 2 all timers.
        case cancel(Int, GesExpression?)
        // `subscribe` or `unsubscribe` (the flag) of a store, a root's parts or an entry; it yields whether the host holds the subscription.
        case subscribe(Bool, GesExpression)
        // `fail tag [with details]`, which ends the function or predicate with a failure (specs/Language.md#fail).
        case fail(GesExpression, GesExpression?)
        case message(String, [GesArgument])
        case handler(String, [GesParameter])
        case list([GesExpression])
        case map([(String, GesExpression)])
        // The pattern of `[:has [...]]`, which stands only there and in the value place of another one. Its other values are compared.
        case objectPattern([(String, GesExpression)])
        case member(GesExpression, String)
        // `@X`, `@X(root)` and `@X(root, part)` before their selector; only a store read may hold one, and with a root of
        // an internal type it constructs that handle (specs/Language.md#stores). The type name keeps its `@`.
        case store(String, GesExpression?, GesExpression?)
        // `@X[:count]`, `@X[:keys]`, `@X[:values]` and `@X[:entries]`, with a root the same of that root's parts;
        // `@X[:bytes]` and `@X[:entryBytes]` of an internal type.
        case storeRead(String, GesExpression?, GesStoreSelector)
        indirect case selector(GesExpression, GesSelector)
        case combined(String, [GesExpression])
        case cast(GesExpression, String)
        case check(GesExpression, String)
        // `x is Hit(target, _)`: true for a Message or Handler of exactly this signature; the labels hold `_` for an
        // unlabeled position.
        case signatureCheck(GesExpression, String, [String])
        // `:Type(reference)` with the bound type name, such as `quantity:m/s`, `number`, `@Unit` or `Unit`.
        case typeValue(String)
        case predicate(GesExpression?, String)
        case intrinsic(String, [GesExpression])
        case range(GesExpression, GesExpression, GesExpression?)
        case random(GesExpression, GesExpression)
        case seeded(GesExpression, GesExpression)
        case dice(Int, Int)
        case series(String)
        case choice([(GesExpression, GesExpression)], GesExpression)
        case generated(String, String, GesExpression, Bool, GesExpression?, GesExpression)
    }

    @_spi(Syntax) public let kind: Kind
    @_spi(Syntax) public let location: GesSourceLocation
    @_spi(Syntax) public var decimalLiteral = false

    @_spi(Syntax) public init(_ kind: Kind, _ location: GesSourceLocation) {
        self.kind = kind
        self.location = location
    }
}

// A deferred send (specs/Language.md#deferred-sends): `watched` is the operand after `of`, `boundIndex` the message
// argument the watched entry fills in, or -1.
@_spi(Syntax) public struct GesWatch {
    @_spi(Syntax) public var publish: Bool
    @_spi(Syntax) public var condition: GesWatchKind
    @_spi(Syntax) public var every: Bool
    @_spi(Syntax) public var watched: GesExpression
    @_spi(Syntax) public var name: GesExpression?
    @_spi(Syntax) public var message: GesExpression
    @_spi(Syntax) public var tags: [GesExpression]
    @_spi(Syntax) public var boundIndex: Int

    @_spi(Syntax) public init(
        publish: Bool,
        condition: GesWatchKind,
        every: Bool,
        watched: GesExpression,
        name: GesExpression? = nil,
        message: GesExpression,
        tags: [GesExpression],
        boundIndex: Int
    ) {
        self.publish = publish
        self.condition = condition
        self.every = every
        self.watched = watched
        self.name = name
        self.message = message
        self.tags = tags
        self.boundIndex = boundIndex
    }
}

// What a deferred send waits for.
@_spi(Syntax) public enum GesWatchKind {
    case change
    case creation
    case removal
    case success
    case failure
    case conflict
    case result

    // Whether a transaction is watched and not an entry or a store.
    @_spi(Syntax) public var isOutcome: Bool {
        switch self {
        case .change, .creation, .removal: false
        case .success, .failure, .conflict, .result: true
        }
    }
}

@_spi(Syntax) public enum GesStoreSelector {
    case count
    case keys
    case values
    case entries
    case bytes
    case entryBytes
}

@_spi(Syntax) public struct GesSelector {
    @_spi(Syntax) public var operation: String
    @_spi(Syntax) public var name = "value"
    @_spi(Syntax) public var names: [String] = []
    @_spi(Syntax) public var weightNames: [String] = []
    @_spi(Syntax) public var expressions: [GesExpression] = []
    @_spi(Syntax) public var count = 0
    @_spi(Syntax) public var mode = ""
    @_spi(Syntax) public var weightName = ""
    @_spi(Syntax) public var accumulator = ""
    // `[:argmax]` and `[:argmin]` over a store: the read of its handles in the order of its values.
    @_spi(Syntax) public var keys: GesExpression?
    // The selector keyword through its last clause; diagnostics about its bindings point here.
    @_spi(Syntax) public var location: GesSourceLocation?

    @_spi(Syntax) public init(
        operation: String,
        name: String = "value",
        names: [String] = [],
        weightNames: [String] = [],
        expressions: [GesExpression] = [],
        count: Int = 0,
        mode: String = "",
        weightName: String = "",
        accumulator: String = "",
        keys: GesExpression? = nil,
        location: GesSourceLocation? = nil
    ) {
        self.operation = operation
        self.name = name
        self.names = names
        self.weightNames = weightNames
        self.expressions = expressions
        self.count = count
        self.mode = mode
        self.weightName = weightName
        self.accumulator = accumulator
        self.keys = keys
        self.location = location
    }
}

// One step of a refusal's place: a field of the state and, with an index expression, one element of its List.
@_spi(Syntax) public struct GesRefusalStep {
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public var index: GesExpression?

    @_spi(Syntax) public init(
        name: String,
        index: GesExpression? = nil
    ) {
        self.name = name
        self.index = index
    }
}

@_spi(Syntax) public struct GesStatement {
    @_spi(Syntax) public indirect enum Kind {
        case assembly(GesAssembly)
        case expression(GesExpression)
        case letBinding(String, GesExpression)
        case publish(Bool, GesExpression, [GesExpression])
        case condition([(binding: String?, value: GesExpression, location: GesSourceLocation)], [GesStatement], [GesStatement])
        case loop([String], GesExpression, Bool, [GesStatement])
        case seeded(GesExpression, [GesStatement])
        // `transaction [overwrite] [keyed by key] { … }`, or `let binding be transaction …` (specs/Language.md#transactions).
        case transaction(Bool, GesExpression?, [GesStatement], String?)
        // One store verb: its path and, except for `remove` and `remove first`, its value.
        case verb(GesVerbKind, GesExpression, GesExpression?)
        // `accept`, `reject` or `reject #detail` in a change request handler, which ends the handler with its decision.
        case decision(Bool, String?)
        // `refuse <entry> [at <place>] [with #detail]` in a change request handler (specs/Language.md#change-requests), which
        // collects one issue; the place is nil for the whole entry.
        case refusal(GesExpression, [GesRefusalStep]?, String?)
        // `return [expression]` in a function or predicate, which ends it (specs/Language.md#return).
        case result(GesExpression?)
        // A statement that does not parse, in a source whose other parts are still validated. It may do anything.
        case error
    }

    @_spi(Syntax) public let kind: Kind
    @_spi(Syntax) public let location: GesSourceLocation

    @_spi(Syntax) public init(
        kind: Kind,
        location: GesSourceLocation
    ) {
        self.kind = kind
        self.location = location
    }
}

@_spi(Syntax) public struct GesDefinition {
    @_spi(Syntax) public let kind: String
    /// Whether it is a function, which only the application calls when it is exported (specs/Language.md#exported-functions).
    @_spi(Syntax) public var isFunction: Bool { kind == "function" || isExported }
    @_spi(Syntax) public var isExported: Bool { kind == "exportedFunction" }
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let parameters: [GesParameter]
    // The body; `be expression` is the one statement `return expression` with the location of the definition.
    @_spi(Syntax) public let statements: [GesStatement]
    @_spi(Syntax) public let required: [String]
    @_spi(Syntax) public let excluded: [String]
    /// The `|` groups of a handler's `matching` clauses after absorption, in source order.
    @_spi(Syntax) public var alternatives: [[String]] = []
    @_spi(Syntax) public let location: GesSourceLocation

    @_spi(Syntax) public init(
        kind: String,
        name: String,
        parameters: [GesParameter],
        statements: [GesStatement],
        required: [String],
        excluded: [String],
        alternatives: [[String]] = [],
        location: GesSourceLocation
    ) {
        self.kind = kind
        self.name = name
        self.parameters = parameters
        self.statements = statements
        self.required = required
        self.excluded = excluded
        self.alternatives = alternatives
        self.location = location
    }

    @_spi(Syntax) public var signature: String { name + "(" + parameters.map(\.label).joined(separator: ",") + ")" }

    // Name of an argument register in bindings and debug symbols: a message-name handler names its single
    // argument after the local binding, every other routine after the argument label, as in C#.
    @_spi(Syntax) public func argumentName(_ parameter: GesParameter) -> String { kind == "messageNameHandler" || kind == "changeRequestHandler" ? parameter.name : parameter.label }

    // The binding records the fixed label `message` for a message-name handler and `request` for a change request
    // handler; the source name stays a local (specs/Bytecode.md#entry-tables).
    @_spi(Syntax) public func bindingLabel(_ parameter: GesParameter) -> String { kind == "messageNameHandler" ? "message" : kind == "changeRequestHandler" ? "request" : parameter.label }
}

@_spi(Syntax) public struct GesField {
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let type: String
    @_spi(Syntax) public let label: String?
    @_spi(Syntax) public let minimum: GesExpression?
    @_spi(Syntax) public let maximum: GesExpression?
    @_spi(Syntax) public let computed: GesExpression?
    // The value of a constructor parameter whose argument is left out or gives nothing.
    @_spi(Syntax) public let fallback: GesExpression?
    // The element type of a `:List(T)` field, its bound (0 for none) and whether the bound is exact.
    @_spi(Syntax) public var elementType: String? = nil
    @_spi(Syntax) public var listBound: Int64 = 0
    @_spi(Syntax) public var listExact = false
    @_spi(Syntax) public let location: GesSourceLocation

    @_spi(Syntax) public init(
        name: String,
        type: String,
        label: String?,
        minimum: GesExpression?,
        maximum: GesExpression?,
        computed: GesExpression?,
        fallback: GesExpression?,
        elementType: String? = nil,
        listBound: Int64 = 0,
        listExact: Bool = false,
        location: GesSourceLocation
    ) {
        self.name = name
        self.type = type
        self.label = label
        self.minimum = minimum
        self.maximum = maximum
        self.computed = computed
        self.fallback = fallback
        self.elementType = elementType
        self.listBound = listBound
        self.listExact = listExact
        self.location = location
    }

    @_spi(Syntax) public var isTypedList: Bool { elementType != nil }
}

@_spi(Syntax) public enum GesVerbKind {
    case set
    case add
    case subtract
    case scale
    case raise
    case lower
    case append
    case removeFirst
    case remove
}

// `handle @X of :R with id <key>` or `handle @X of :R keyed by @Root [with part <key>]`: an internal handle type of the
// script.
@_spi(Syntax) public struct GesHandleDefinition {
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let record: String
    @_spi(Syntax) public let root: String?
    @_spi(Syntax) public let key: GesHandleKeyDefinition?
    @_spi(Syntax) public let location: GesSourceLocation
}

// A handle key: `:Text max n` or `:Number integer between a and b`.
@_spi(Syntax) public struct GesHandleKeyDefinition {
    @_spi(Syntax) public let isText: Bool
    @_spi(Syntax) public let minimum: Int64
    @_spi(Syntax) public let maximum: Int64
    @_spi(Syntax) public let maximumLength: Int64
    @_spi(Syntax) public let location: GesSourceLocation
}

@_spi(Syntax) public struct GesRecord {
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let fields: [GesField]
    @_spi(Syntax) public let location: GesSourceLocation

    @_spi(Syntax) public init(
        name: String,
        fields: [GesField],
        location: GesSourceLocation
    ) {
        self.name = name
        self.fields = fields
        self.location = location
    }
}

@_spi(Syntax) public struct GesModule {
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let definitions: [GesDefinition]
    @_spi(Syntax) public let constants: [(name: String, value: GesExpression, location: GesSourceLocation)]
    @_spi(Syntax) public let records: [GesRecord]
    // The internal handle types the script declares, in source order.
    @_spi(Syntax) public var handleDefinitions: [GesHandleDefinition] = []
    @_spi(Syntax) public let location: GesSourceLocation

    @_spi(Syntax) public init(
        name: String,
        definitions: [GesDefinition],
        constants: [(name: String, value: GesExpression, location: GesSourceLocation)],
        records: [GesRecord],
        handleDefinitions: [GesHandleDefinition] = [],
        location: GesSourceLocation
    ) {
        self.name = name
        self.definitions = definitions
        self.constants = constants
        self.records = records
        self.handleDefinitions = handleDefinitions
        self.location = location
    }
}

// The functions and predicates by name.
@_spi(Syntax) public struct GesCallableNames {
    private let named: [String: [GesDefinition]]

    @_spi(Syntax) public init(_ definitions: [String: GesDefinition]) { named = Dictionary(grouping: definitions.values, by: \.name) }

    @_spi(Syntax) public func has(_ name: String) -> Bool { named[name] != nil }

    @_spi(Syntax) public func isPredicate(_ name: String) -> Bool { named[name]?.contains { $0.kind == "predicate" } ?? false }

    @_spi(Syntax) public func hasOnlyExported(_ name: String) -> Bool { named[name]?.allSatisfy(\.isExported) ?? false }

    // The one predicate of this name with this number of parameters.
    @_spi(Syntax) public func resolvePredicate(_ name: String, count: Int) -> GesDefinition? {
        let matches = (named[name] ?? []).filter { $0.kind == "predicate" && $0.parameters.count == count }
        return matches.count == 1 ? matches[0] : nil
    }
}

// Callable overload identity: the name and its ordered argument labels, as C# GesCallableSignatures.
@_spi(Syntax) public func callableSignature(_ name: String, _ labels: [String]) -> String { name + "(" + labels.joined(separator: ",") + ")" }

@_spi(Syntax) public func diagnosticMessage(_ code: String, symbol: String?) -> String {
    let name = symbol.map { "'\($0)'" } ?? "this expression"
    switch code {
    case "validate.duplicateConstant": return "Constant \(name) is already declared."
    case "validate.duplicateType": return "Type \(name) is already declared."
    case "validate.duplicateFunction": return "Function \(name) already has an overload with these argument labels."
    case "validate.duplicatePredicate": return "Predicate \(name) already has an overload with these argument labels."
    case "validate.duplicateVariable": return "Binding \(name) is declared more than once in this scope."
    case "validate.shadowedVariable": return "Binding \(name) would shadow a binding in an enclosing scope. Use a different name."
    case "validate.duplicateDefinitionParameter", "validate.duplicateHandlerParameter": return "The parameter list for \(name) contains a duplicate name or label."
    case "validate.duplicatePublishArgument": return "Message or call \(name) contains a repeated argument label."
    case "validate.invalidIdentifierCase": return "Identifier \(name) does not follow the naming rules for this declaration."
    case "validate.invalidMessageCase": return "Invalid handler declaration \(name). Check its name and parameter form."
    case "validate.invalidPredicate": return "Predicate \(name) must produce a Boolean value or nothing."
    case "validate.invalidTypeConstructor": return "Invalid arguments for type constructor \(name). Check the argument count and labels."
    case "validate.predicateFunctionConflict": return "A function and a predicate cannot share the name \(name)."
    case "validate.missingCallable": return "No function or predicate matches \(name). Check the name and argument labels."
    case "validate.wrongFunctionArity", "validate.wrongPredicateArity": return "The arguments for \(name) do not match its declared parameters."
    case "compile.unresolvedSymbol": return "Unknown symbol \(name). Declare it in this program before using it."
    default: return "Compilation failed near \(name). See the diagnostic code for the failure category."
    }
}
