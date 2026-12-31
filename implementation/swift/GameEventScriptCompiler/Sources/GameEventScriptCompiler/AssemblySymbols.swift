// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

extension GesCompiler {
    func assemblySend(_ line: GesAssemblyLine) -> (publish: Bool, result: Bool, delayed: Bool, tags: Bool, named: Bool)? {
        let name = line.name
        if ["EmitNamed", "PublishNamed", "EmitNamedEvery", "PublishNamedEvery"].contains(name) {
            return (name.hasPrefix("Publish"), true, true, line.operands.count == 5, true)
        }
        if ["EmitInstant", "EmitAfter", "PublishInstant", "PublishAfter"].contains(name) {
            let delayed = name.hasSuffix("After")
            return (name.hasPrefix("Publish"), true, delayed, line.operands.count == (delayed ? 4 : 3), false)
        }
        if ["EmitMessage", "EmitMessageWithTags", "EmitMessageValue", "EmitMessageValueWithTags", "PublishMessage", "PublishMessageWithTags", "PublishMessageValue", "PublishMessageValueWithTags"].contains(name) {
            return (name.hasPrefix("Publish"), false, false, name.hasSuffix("WithTags"), false)
        }
        return nil
    }

    // `EmitOn result, #condition, watched, Message(...)`, `EmitOnNamed` and `EmitOnEvery` with a name before the message.
    func assemblyWatch(_ line: GesAssemblyLine) -> (publish: Bool, named: Bool, every: Bool, tags: Bool)? {
        let name = line.name
        guard ["EmitOn", "PublishOn", "EmitOnNamed", "PublishOnNamed", "EmitOnEvery", "PublishOnEvery"].contains(name) else { return nil }
        let named = !name.hasSuffix("On")
        return (name.hasPrefix("Publish"), named, name.hasSuffix("Every"), line.operands.count == (named ? 6 : 5))
    }

    func assemblyWatchCondition(_ operand: GesExpression, _ line: GesAssemblyLine) throws -> GesWatchCondition {
        guard case .literal(let value) = operand.kind, value.valueKind == .tag, let tag = value.textValue else {
            throw assemblyFailure(line.location, "A watched condition is a tag such as #change.")
        }
        switch tag {
        case "change": return .change
        case "creation": return .creation
        case "removal": return .removal
        case "success": return .success
        case "failure": return .failure
        case "conflict": return .conflict
        case "result": return .result
        default: throw assemblyFailure(line.location, "Unknown watched condition.", tag)
        }
    }

    func assemblySignature(_ line: GesAssemblyLine) throws -> String {
        if let signature = try assemblyIteratorSignature(line) { return signature }
        if line.name == "emit" || line.name == "publish" { return String(repeating: "e", count: line.operands.count) }
        if let watch = assemblyWatch(line) {
            let expected = 4 + (watch.named ? 1 : 0) + (watch.tags ? 1 : 0)
            if line.operands.count != expected { throw assemblyFailure(line.location, "Incorrect symbolic send operands.", line.name) }
            return "w" + String(repeating: "e", count: expected - 1)
        }
        if let send = assemblySend(line) {
            let count = (send.result ? 2 : 1) + (send.delayed ? 1 : 0) + (send.named ? 1 : 0) + (send.tags ? 1 : 0)
            if count != line.operands.count { throw assemblyFailure(line.location, "Incorrect send operand count.", line.name) }
            return (send.result ? "w" : "") + String(repeating: "e", count: count - (send.result ? 1 : 0))
        }
        if ["Call", "CallExternal", "CreateList", "CreateMap", "CreateRecord", "CreateExternalType", "CreateVector", "CreatePoint", "LoadMessage", "LoadHandler", "LoadType", "BindHandler", "ConstructData"].contains(line.name) {
            if line.operands.count != 2 { throw assemblyFailure(line.location, "Symbolic instruction requires a destination and value.", line.name) }
            let valid: Bool
            switch (line.name, line.operands[1].kind) {
            case ("Call", .call), ("BindHandler", .call), ("CallExternal", .extensionCall), ("CreateList", .list), ("CreateMap", .map), ("LoadMessage", .message), ("LoadHandler", .handler): valid = true
            case ("LoadType", .typeValue(let type)): valid = GesTypeValueNames.referenceText(type) != nil
            case ("CreateVector", .constructor(let type, _)): valid = type == "vector"
            case ("CreatePoint", .constructor(let type, _)): valid = type == "point"
            case ("CreateRecord", .constructor(let type, _)): valid = records[type] != nil
            case ("CreateExternalType", .constructor(let type, _)): valid = records[type] == nil && type.first?.isUppercase == true && externalTypeNames.contains(type)
            case ("ConstructData", .constructor(let type, let args)):
                valid =
                    ["record", "series", "handlerSet"].contains(type)
                    || ["number", "range", "message", "nothing", "percentage", "boolean", "text", "tag", "list", "map", "dice", "bytes", "handler", "instant", "dateTime", "date", "time", "yearWeek", "yearMonth", "duration"].contains(type)
                        && (args.count != 1 || args[0].label != "_")
            default: valid = false
            }
            if !valid { throw assemblyFailure(line.location, "Operand does not match symbolic instruction.", line.name) }
            return "we"
        }
        if ["Add", "Subtract", "Multiply", "Divide", "Power", "IntegerDivide", "Modulo", "Remainder", "Min", "Max"].contains(line.name) && line.operands.count == 4 { return "wrrt" }
        if ["Move", "Negate", "Abs"].contains(line.name) && line.operands.count == 3 { return "wrt" }
        if line.name == "ParseLiteral" && line.operands.count == 3 { return "wrt" }
        if line.name == "Clamp" && line.operands.count == 5 { return "wrrrt" }
        switch line.name {
        case "LoadInteger" where line.operands.count == 3: return "wiq"
        case "LoadFloat" where line.operands.count == 3: return "wfq"
        case "Cast", "CheckType": return "wry"
        case "CastUnit", "CheckUnit": return "wrq"
        case "CheckSignature": return "wre"
        case "CreateSeries": return "wz"
        case "RandomPush": return "r"
        case "RandomPushConstant": return "i"
        case "RandomPop": return ""
        case "HasPattern", "TakePattern": return line.operands.count == 5 ? "wrpsr" : "wrps"
        case "SplitText": return line.operands.count == 2 ? "wr" : "wrr"
        case "Failure":
            guard line.operands.count == 3 else { return "wr" }
            if case .name = line.operands[1].kind { return "wrr" }
            return "wtr"
        case "Subscribe", "Unsubscribe": return line.operands.count == 2 ? "wr" : line.operands.count == 3 ? "wtr" : "wtrr"
        case "CancelTimers" where line.operands.count == 2:
            if case .name = line.operands[1].kind { return "wr" }
            return "wt"
        default:
            guard let entry = Self.assemblyInstructions[line.name] else { throw assemblyFailure(line.location, "Unsupported assembly instruction.", line.name) }
            return entry.1
        }
    }

    // A non-scalar operand fails at its instruction line, as in C#.
    func assemblySymbolicReads(_ e: GesExpression, at line: GesSourceLocation, handlerTarget: Bool = false) throws -> [GesExpression] {
        var operands: [GesExpression]
        switch e.kind {
        case .call(let name, let args): operands = (handlerTarget ? [.init(.name(name), e.location)] : []) + args.map(\.value)
        case .extensionCall(_, _, let args), .constructor(_, let args), .message(_, let args): operands = args.map(\.value)
        case .handler: operands = []
        case .list(let items): operands = items
        case .map(let entries): operands = entries.map(\.1)
        default: operands = [e]
        }
        for operand in operands {
            if case .name = operand.kind { continue }
            if !assemblyScalar(operand) { throw assemblyFailure(line, "Symbolic arguments must be scalar literals or names.") }
        }
        return operands
    }

    // `Failure d, tag[, details]` makes a failure; `Failure d, #test|#tag|#details, value` reads one.
    func assemblyFailureInstruction(_ args: [GesExpression], _ regs: [Int], _ r: GesRoutinePlan) throws {
        var creates = args.count == 2
        if !creates, case .name = args[1].kind { creates = true }
        if creates { return createFailure(regs[0], regs[1], args.count == 3 ? regs[2] : nil, r) }
        let mode: GesFailureMode
        switch try assemblyText(args[1]) {
        case "test": mode = .test
        case "tag": mode = .tag
        case "details": mode = .details
        case let name: throw assemblyFailure(args[1].location, "Unknown failure mode.", name)
        }
        r.emit(.failure, regs[0], regs[2], payload: .init(Int(mode.rawValue)))
    }

    func assemblySymbolic(_ line: GesAssemblyLine, _ regs: [Int], _ r: GesRoutinePlan, _ scope: GesScope) throws -> Bool {
        if let send = assemblyWatch(line) {
            let condition = try assemblyWatchCondition(line.operands[1], line)
            if send.every && condition.rawValue >= GesWatchCondition.success.rawValue { throw assemblyFailure(line.location, "Only change, creation and removal repeat.", line.name) }
            let watched = line.operands[2]
            let key = send.named ? line.operands[3] : nil
            let message = line.operands[send.named ? 4 : 3]
            var tags: [GesExpression] = []
            if send.tags {
                guard case .list(let items) = line.operands[line.operands.count - 1].kind else { throw assemblyFailure(line.location, "Send tags require a literal list of registers or tags.") }
                tags = items
            }
            let watch = GesWatch(publish: send.publish, condition: condition, every: send.every, watched: watched, name: key, message: message, tags: tags, boundIndex: -1)
            _ = try expression(.init(.watch(watch), line.location), r, scope, destination: regs[0])
            return true
        }
        if let send = assemblySend(line) {
            var offset = send.result ? 1 : 0
            let delay = send.delayed ? line.operands[offset] : nil
            if send.delayed { offset += 1 }
            let timerName = send.named ? line.operands[offset] : nil
            if send.named { offset += 1 }
            let message = line.operands[offset]
            offset += 1
            var tags: [GesExpression] = []
            if send.tags {
                guard case .list(let items) = line.operands[offset].kind else { throw assemblyFailure(line.location, "Send tags require a literal list.") }
                tags = items
            }
            if !send.result {
                let valid: Bool
                if line.name.hasSuffix("Value") || line.name.hasSuffix("ValueWithTags") { if case .name = message.kind { valid = true } else { valid = false } } else { if case .message = message.kind { valid = true } else { valid = false } }
                if !valid { throw assemblyFailure(line.location, "Message opcode and operand disagree.", line.name) }
            }
            if send.result {
                _ = try expression(.init(.send(send.publish, message, tags, delay, timerName, line.name.hasSuffix("Every")), line.location), r, scope, destination: regs[0])
            } else {
                try statements([.init(kind: .publish(send.publish, message, tags), location: line.location)], r, scope)
            }
            return true
        }
        if line.name == "emit" || line.name == "publish" {
            try statements([.init(kind: .publish(line.name == "publish", line.operands[0], Array(line.operands.dropFirst())), location: line.location)], r, scope)
            return true
        }
        if ["Call", "CallExternal", "CreateList", "CreateMap", "CreateRecord", "CreateExternalType", "CreateVector", "CreatePoint", "LoadMessage", "LoadHandler", "LoadType", "BindHandler", "ConstructData"].contains(line.name) {
            if line.name == "Call", case .call(let name, let args) = line.operands[1].kind {
                let key = callableSignature(name, args.map(\.label))
                guard let definition = definitions[key] else { throw compileError(GesDiagnosticCodes.compileUnresolvedSymbol, line.location, symbol: name, phase: .compile) }
                try stageExpressions(args.map(\.value), r, scope)
                r.emit(.call, regs[0], 0, r.call(key), flags: definition.kind == "predicate" ? 0x20 : 0)
                r.dependencies.insert(key)
                return true
            }
            // As C#: BindHandler emits under the line's range; other operands lower with their own range.
            let operand = line.operands[1]
            _ = try expression(line.name == "BindHandler" ? GesExpression(operand.kind, line.location) : operand, r, scope, destination: regs[0])
            return true
        }
        return false
    }

    func assemblyType(_ e: GesExpression) throws -> Int {
        let name = try assemblyText(e)
        let types: [String: GesBytecodeTypeKind] = [
            "nothing": .nothing, "boolean": .boolean, "percentage": .percentage, "vector": .vector, "point": .point, "series": .series, "tag": .tag, "text": .text, "list": .list, "range": .range, "message": .message, "handler": .handler,
            "type": .type,
            "handlerSet": .handlerSet, "map": .map, "dice": .dice, "bytes": .bytes,
            "instant": .instant, "dateTime": .dateTime, "date": .date, "time": .time, "yearWeek": .yearWeek, "yearMonth": .yearMonth, "duration": .duration,
        ]
        if name == "Number" { return Int(GesBytecodeTypeKind.float.rawValue) }
        guard let type = types[GesLiteralForms.formName(name)] else { throw assemblyFailure(e.location, "Unknown assembly type.", name) }
        return Int(type.rawValue)
    }

    func assemblyUnit(_ e: GesExpression) throws -> UInt8 {
        // Unit tags are the portable unit type names, plus the short tags #m and #s.
        let name = try assemblyText(e)
        switch name {
        case "none": return 0
        case "m": return 2
        case "s": return 3
        default:
            guard name != "°", let unit = GesCompilerSupport.unit(typeName: name) else { throw assemblyFailure(e.location, "Unknown assembly unit.") }
            return GesCompilerSupport.unitID(unit)
        }
    }

    func assemblyPattern(_ e: GesExpression) throws -> Int {
        switch try assemblyText(e) {
        case "countAny": return 0
        case "countFace": return 1
        case "fullHouse": return 2
        case "straight": return 3
        default: throw assemblyFailure(e.location, "Unknown assembly pattern.")
        }
    }

    func assemblySeries(_ e: GesExpression) throws -> Int {
        switch try assemblyText(e) {
        case "fibonacci": return 1
        case "factorial": return 2
        default: throw assemblyFailure(e.location, "Unknown assembly series.")
        }
    }

    func assemblySpecial(_ line: GesAssemblyLine, _ regs: [Int], _ r: GesRoutinePlan) throws -> Bool {
        let args = line.operands
        if let opcode = Self.assemblyStoreReads[line.name] {
            let parts = args.count == 3
            storeRead(opcode, regs[0], parts ? regs[1] : nil, try assemblyText(args[parts ? 2 : 1]), r)
            return true
        }
        if ["Add", "Subtract", "Multiply", "Divide", "Power", "IntegerDivide", "Modulo", "Remainder", "Min", "Max"].contains(line.name) && args.count == 4 {
            guard try assemblyText(args[3]) == "numeric" else { throw assemblyFailure(line.location, "Unknown arithmetic mode.") }
            let op: GesBytecodeOpCode = ["Add": .add, "Subtract": .subtract, "Multiply": .multiply, "Divide": .divide, "Power": .power, "IntegerDivide": .integerDivide, "Modulo": .modulo, "Remainder": .remainder, "Min": .min, "Max": .max][line.name]!
            r.emit(op, regs[0], regs[1], regs[2], flags: 64)
            return true
        }
        if ["Move", "Negate", "Abs"].contains(line.name) && args.count == 3 {
            guard try assemblyText(args[2]) == "numeric" else { throw assemblyFailure(line.location, "Unknown arithmetic mode.") }
            r.emit(line.name == "Move" ? .move : line.name == "Negate" ? .negate : .abs, regs[0], regs[1], flags: 64)
            return true
        }
        if line.name == "ParseLiteral" && args.count == 3 {
            guard try assemblyText(args[2]) == "strict" else { throw assemblyFailure(line.location, "Unknown parse mode.") }
            r.emit(.parseLiteral, regs[0], regs[1], flags: 64)
            return true
        }
        if line.name == "Clamp" && args.count == 5 {
            guard try assemblyText(args[4]) == "numeric" else { throw assemblyFailure(line.location, "Unknown arithmetic mode.") }
            r.emit(.clamp, regs[0], regs[1], regs[2], payload: .init(regs[3]), flags: 64)
            return true
        }
        switch line.name {
        case "LoadInteger" where args.count == 3: r.emit(.loadInteger, regs[0], payload: .init(bits: UInt64(bitPattern: try assemblyInteger(args[1]))), flags: try assemblyUnit(args[2]))
        case "LoadFloat" where args.count == 3: r.emit(.loadFloat, regs[0], payload: .init(bits: try assemblyNumber(args[1]).bitPattern), flags: try assemblyUnit(args[2]))
        case "Cast", "CheckType": r.emit(line.name == "Cast" ? .cast : .checkType, regs[0], regs[1], try assemblyType(args[2]))
        case "CheckSignature":
            guard case .handler(let name, let parameters) = args[2].kind else { throw assemblyFailure(line.location, "CheckSignature needs a handler signature such as Example(value).", line.name) }
            r.emit(.checkSignature, regs[0], regs[1], builder.textList([name] + parameters.map(\.label)))
        case "CastUnit", "CheckUnit": r.emit(line.name == "CastUnit" ? .castUnit : .checkUnit, regs[0], regs[1], flags: try assemblyUnit(args[2]))
        case "CreateSeries": r.emit(.createSeries, regs[0], 0, try assemblySeries(args[1]))
        case "RandomPush": r.emit(.randomPush, 0, regs[0])
        case "RandomPushConstant": r.emit(.randomPushConstant, payload: .init(bits: UInt64(bitPattern: try assemblyInteger(args[0]))))
        case "RandomPop": r.emit(.randomPop)
        case "HasPattern", "TakePattern":
            let pattern = try assemblyPattern(args[2])
            let count = try assemblyInteger(args[3], 0, Int64(Int16.max))
            if (pattern == 1) != (args.count == 5) { throw assemblyFailure(line.location, "Only countFace takes a face operand.") }
            r.emit(line.name == "HasPattern" ? .hasPattern : .takePattern, regs[0], regs[1], Int(count), payload: .init(Int(pattern), args.count == 5 ? regs[4] : 0))
        case "CancelTimers":
            var mode = 0
            if case .name = args[1].kind {
            } else {
                switch try assemblyText(args[1]) {
                case "named": mode = 1
                case "all": mode = 2
                case let name: throw assemblyFailure(args[1].location, "Unknown timer cancel mode.", name)
                }
            }
            r.emit(.cancelTimers, regs[0], mode == 0 ? regs[1] : 0, payload: .init(Int(mode)))
        case "Failure": try assemblyFailureInstruction(args, regs, r)
        case "Subscribe", "Unsubscribe":
            var mode = 0
            if args.count != 2 {
                switch try assemblyText(args[1]) {
                case "store" where args.count == 3: mode = 1
                case "root" where args.count == 4: mode = 2
                case let name: throw assemblyFailure(args[1].location, "Unknown subscription mode.", name)
                }
            }
            r.emit(line.name == "Subscribe" ? .subscribe : .unsubscribe, regs[0], regs[mode == 0 ? 1 : 2], mode == 2 ? regs[3] : 0, payload: .init(Int(mode)))
        case "SplitText": r.emit(.splitText, regs[0], regs[1], args.count == 3 ? regs[2] : 0, payload: args.count == 2 ? 1 : 0)
        default: return false
        }
        return true
    }
}
