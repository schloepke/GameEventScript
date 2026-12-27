// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

enum GesDataConstruction {
    static func create(_ type: String, _ labels: [String], _ arguments: [GesValue], _ context: GesContext?) throws -> GesValue {
        try create(type, labels, arguments, context, sink: GesValueFactory())
    }

    static func create<Output: GesValueOutput>(_ type: String, _ labels: [String], _ arguments: [GesValue], _ context: GesContext?, sink: Output) throws -> Output.Result {
        guard let positions = GesLiteralForms.positions(type, labels) else { return sink.nothing }
        return try create(type, positions: positions, arguments, context, sink: sink)
    }

    // Positions come from GesLiteralForms, resolved once per constant type/label list.
    static func create<Output: GesValueOutput>(_ type: String, positions: [Int], _ arguments: [GesValue], _ context: GesContext?, sink: Output) throws -> Output.Result {
        guard arguments.count == positions.count else { return sink.nothing }
        if let failure = arguments.first(where: \.isFailure), type != "failure" { return sink.copy(try handOn(failure, type, positions, arguments, context)) }
        return try construct(type, positions: positions, arguments, context, sink: sink)
    }

    // A construction without a result gives the first failure among its arguments (specs/Language.md#passing-failures-on).
    @inline(never)
    private static func handOn(_ failure: GesValue, _ type: String, _ positions: [Int], _ arguments: [GesValue], _ context: GesContext?) throws -> GesValue {
        let value = try construct(type, positions: positions, arguments, context, sink: GesValueFactory())
        return value.isNothing ? failure : value
    }

    private static func construct<Output: GesValueOutput>(_ type: String, positions: [Int], _ arguments: [GesValue], _ context: GesContext?, sink: Output) throws -> Output.Result {
        if type == "handlerSet" { return handlerSet(arguments.count, { arguments[$0] }, sink: sink) }
        if let temporal = temporalKind(type) { return sink.copy(self.temporal(temporal, positions, { arguments[$0] })) }
        var slots = (GesValue.nothing, GesValue.nothing, GesValue.nothing)
        for (index, position) in positions.enumerated() { place(arguments[index], at: position, in: &slots) }
        if positions == [1] { return utf8(type, slots.1, sink: sink) }
        return try create(type, count: arguments.count, slots, context, sink: sink)
    }

    // VM entry: reads the argument registers directly instead of collecting them into arrays.
    static func create<Output: GesValueOutput>(_ type: String, positions: [Int], registers list: UInt16, _ state: GesVirtualMachine, _ context: GesContext, sink: Output) throws -> Output.Result {
        let registers = state.list(list)
        guard registers.count == positions.count else { return sink.nothing }
        if registers.contains(where: { state.value(Int($0)).isFailure }), type != "failure" {
            return try create(type, positions: positions, registers.map { state.value(Int($0)) }, context, sink: sink)
        }
        if type == "handlerSet" { return handlerSet(registers.count, { state.value(Int(registers[$0])) }, sink: sink) }
        if let temporal = temporalKind(type) { return sink.copy(self.temporal(temporal, positions, { state.value(Int(registers[$0])) })) }
        var slots = (GesValue.nothing, GesValue.nothing, GesValue.nothing)
        for (index, position) in positions.enumerated() { place(state.value(Int(registers[index])), at: position, in: &slots) }
        if positions == [1] { return utf8(type, slots.1, sink: sink) }
        return try create(type, count: registers.count, slots, context, sink: sink)
    }

    // The kind of a date or time form name such as `dateTime`.
    static func temporalKind(_ type: String) -> GesValueKind? {
        switch type {
        case "instant": .instant
        case "dateTime": .dateTime
        case "date": .date
        case "time": .time
        case "yearWeek": .yearWeek
        case "yearMonth": .yearMonth
        case "duration": .duration
        default: nil
        }
    }

    // A date or time form: the arguments at their parameter positions (specs/Semantics/Time.md#constructors).
    private static func temporal(_ kind: GesValueKind, _ positions: [Int], _ argument: (Int) -> GesValue) -> GesValue {
        var parts = [GesValue](repeating: .nothing, count: 9)
        var present = [Bool](repeating: false, count: 9)
        for (index, position) in positions.enumerated() {
            parts[position] = argument(index)
            present[position] = true
        }
        return GesTemporalOperations.construct(kind, parts, present)
    }

    // `:HandlerSet(...)`: distinct Handlers in their order; another value or a repeated signature gives nothing.
    private static func handlerSet<Output: GesValueOutput>(_ count: Int, _ argument: (Int) -> GesValue, sink: Output) -> Output.Result {
        var signatures: [GesMessageSignature] = []
        signatures.reserveCapacity(count)
        for index in 0..<count {
            guard let signature = argument(index).signatureValue else { return sink.nothing }
            signatures.append(signature)
        }
        guard let set = GesHandlerSetValue.make(signatures) else { return sink.nothing }
        return sink.copy(.handlerSet(set))
    }

    // `utf8:` converts between Text and its UTF-8 Bytes; invalid UTF-8 and other kinds give nothing. Only Text and Bytes
    // forms have a lone second parameter.
    private static func utf8<Output: GesValueOutput>(_ type: String, _ input: GesValue, sink: Output) -> Output.Result {
        if type == "bytes" {
            guard input.kind == .text || input.kind == .tag, let text = input.textValue else { return sink.nothing }
            return sink.bytes(Array(text.utf8))
        }
        guard let bytes = input.bytesValue, bytes.withUnsafeBytes({ GesWireRules.isValidUTF8($0) }) else { return sink.nothing }
        return sink.text(String(decoding: bytes, as: UTF8.self))
    }

    // Every shape has at most three parameters, so positions are 0...2.
    private static func place(_ value: GesValue, at position: Int, in slots: inout (GesValue, GesValue, GesValue)) {
        switch position {
        case 0: slots.0 = value
        case 1: slots.1 = value
        default: slots.2 = value
        }
    }

    private static func create<Output: GesValueOutput>(_ type: String, count: Int, _ slots: (GesValue, GesValue, GesValue), _ context: GesContext?, sink: Output) throws -> Output.Result {
        let first = slots.0
        switch type {
        case "nothing": return sink.nothing
        // The data form takes only a tag, and only a Map or a Record as details; `:Failure(...)` in a script is an instruction
        // that also takes other values.
        case "failure":
            guard first.kind == .tag, count == 1 || slots.1.isFailureDetails else { return sink.nothing }
            return sink.copy(GesValue.makeFailure(tag: first, details: slots.1))
        case "number":
            if count == 1 { return GesCasts.number(first, sink: sink) }
            let number = GesCasts.number(first)
            guard slots.1.kind == .text, let name = slots.1.textValue else { return sink.nothing }
            guard let unit = unit(named: name), number.numericOnly, !number.hasUnit || number.unit == unit else { return sink.nothing }
            if let integer = number.integerValue { return sink.integer(integer, unit: unit) }
            return sink.float(number.asNumber, unit: unit)
        case "record":
            guard first.kind == .text, let name = first.textValue, GesNames.type(name), slots.1.kind == .map, let fields = slots.1.asMap else { return sink.nothing }
            return sink.record(typeName: name, fields: fields)
        case "range" where count > 1:
            let step = count > 2 ? slots.2 : .integer(1)
            guard first.numericOnly, slots.1.numericOnly, step.numericOnly, !first.hasUnit, !slots.1.hasUnit, !step.hasUnit else { return sink.nothing }
            if let from = first.integerValue, let to = slots.1.integerValue, let stride = step.integerValue { return sink.integerRange(from: from, to: to, step: stride) }
            return sink.floatRange(from: first.asNumber, to: slots.1.asNumber, step: step.asNumber)
        case "series" where first.kind == .text:
            guard let kind = first.textValue, ["fibonacci", "factorial"].contains(kind) else { return sink.nothing }
            if count > 1 && (slots.1.integerValue == nil || slots.1.hasUnit || slots.1.asInteger < 0) { return sink.nothing }
            return sink.series(.init(signatureID: kind, offset: count > 1 ? slots.1.asInteger : 0))
        case "message" where count == 2:
            guard let message = first.messageValue else { return sink.nothing }
            var tags: [String] = []

            func add(_ value: GesValue) {
                if let list = value.listValue { for item in list { add(item) } } else { tags.append(value.isNothing ? "_" : value.asText) }
            }

            add(slots.1)
            guard let tagged = try? message.withTags(tags) else { return sink.nothing }
            return sink.message(tagged)
        default:
            return try GesCasts.cast(first, castKind(type), context, sink: sink)
        }
    }

    // Switches instead of per-call dictionary literals; same exact-name mapping as before.
    private static func unit(named name: String) -> GesQuantityUnit? {
        // The unit text accepts the same names as `:Quantity(...)`, plus the empty text for none.
        name.isEmpty ? GesQuantityUnit.none : GesQuantityUnit(quantityName: name)
    }

    private static func castKind(_ type: String) -> GesBytecodeTypeKind {
        switch type {
        case "percentage": .percentage
        case "boolean": .boolean
        case "text": .text
        case "tag": .tag
        case "list": .list
        case "map": .map
        case "dice": .dice
        case "bytes": .bytes
        case "range": .range
        case "series": .series
        case "message": .message
        case "handler": .handler
        default: .nothing
        }
    }
}
