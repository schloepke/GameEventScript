// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func send(_ i: GesBytecodeInstruction, _ c: GesContext) throws {
        var micros: Int64 = 0
        let delayed = i.opcode == .emitAfter || i.opcode == .publishAfter
        if delayed {
            guard let delay = readDelay(i.b) else {
                setBoolean(Int(i.word0), false)
                return
            }
            micros = delay
        }
        setBoolean(Int(i.word0), try sendResolved(i, publish: i.opcode == .publishInstant || i.opcode == .publishAfter, c, delay: delayed ? micros : nil, name: nil, repeats: false))
    }

    func sendNamed(_ i: GesBytecodeInstruction, _ c: GesContext) throws {
        guard let micros = readDelay(i.b), let name = readTimerName(i.c) else {
            setBoolean(Int(i.word0), false)
            return
        }
        let repeats = i.modifiers & 0x20 != 0
        if repeats && micros == 0 {
            setBoolean(Int(i.word0), false)
            return
        }
        setBoolean(Int(i.word0), try sendResolved(i, publish: i.opcode == .publishNamed, c, delay: micros, name: name, repeats: repeats))
    }

    // `emit|publish on [every] CONDITION of X [as name] [named key] Message(...)`: true when the send watches or is queued
    // (specs/HostRuntime.md#deferred-sends).
    func executeEmitOn(_ i: GesBytecodeInstruction, _ c: GesContext) throws {
        try setUpWatch(i, c)
    }

    func executePublishOn(_ i: GesBytecodeInstruction, _ c: GesContext) throws {
        try setUpWatch(i, c)
    }

    private func setUpWatch(_ i: GesBytecodeInstruction, _ c: GesContext) throws {
        let word = i.d
        var name: GesValue?
        if word & GesWatchWord.named != 0 {
            name = readTimerName(i.c)
            if name == nil {
                setBoolean(Int(i.word0), false)
                return
            }
        }
        let watched = frameStart + Int(i.b)
        let key: GesHandle?
        let typeName: String
        if word & GesWatchWord.store != 0 {
            guard registers[watched].kind == .text else {
                setBoolean(Int(i.word0), false)
                return
            }
            key = nil
            typeName = registers[watched].textValue!
        } else {
            guard let handle = registers[watched].handleValue else {
                setBoolean(Int(i.word0), false)
                return
            }
            key = handle
            typeName = handle.typeName
        }
        let request = WatchRequest(
            condition: GesWatchCondition(rawValue: word & GesWatchWord.conditionMask)!,
            every: i.modifiers & 0x20 != 0,
            name: name,
            key: key,
            typeName: typeName,
            boundIndex: Int(word >> GesWatchWord.boundShift) - 1
        )
        setBoolean(Int(i.word0), try sendResolved(i, publish: i.opcode == .publishOn, c, delay: nil, name: nil, repeats: false, watch: request))
    }

    // The deferred send that the message being built sets up.
    struct WatchRequest {
        let condition: GesWatchCondition
        let every: Bool
        let name: GesValue?
        let key: GesHandle?
        let typeName: String
        let boundIndex: Int
    }

    func executeCancelTimers(_ i: GesBytecodeInstruction, _ c: GesContext) {
        var name: GesValue?
        if i.a == 0 {
            name = readTimerName(i.word1)
            if name == nil {
                setBoolean(Int(i.word0), false)
                return
            }
        }
        setBoolean(Int(i.word0), c.cancelTimers(mode: Int(i.a), name: name))
    }

    // Mode 0 holds a handle in X; modes 1 (store) and 2 (root) a type name as Text in X, mode 2 also the root's handle in Y.
    // Anything else subscribes nothing.
    func executeSubscribe(_ i: GesBytecodeInstruction, _ c: GesContext) throws {
        let target = readSubscriptionTarget(i)
        let result = try target.map { try c.subscribe(typeName: $0.typeName, handle: $0.handle, root: i.a == 2, subscribe: true) } ?? false
        setBoolean(Int(i.word0), result)
    }

    func executeUnsubscribe(_ i: GesBytecodeInstruction, _ c: GesContext) throws {
        let target = readSubscriptionTarget(i)
        let result = try target.map { try c.subscribe(typeName: $0.typeName, handle: $0.handle, root: i.a == 2, subscribe: false) } ?? false
        setBoolean(Int(i.word0), result)
    }

    // Mode 0 holds a handle in X; modes 1 (store) and 2 (root) a type name as Text in X, mode 2 also the root's handle in Y.
    // Anything else subscribes nothing.
    private func readSubscriptionTarget(_ i: GesBytecodeInstruction) -> (typeName: String, handle: GesHandle?)? {
        let x = frameStart + Int(i.word1)
        if i.a == 0 {
            guard registers[x].kind == .handle, let handle = registers[x].registerValue.handleValue else { return nil }
            return (handle.typeName, handle)
        }
        guard registers[x].kind == .text, let typeName = registers[x].textValue, !typeName.isEmpty else { return nil }
        if i.a == 1 { return (typeName, nil) }
        let y = frameStart + Int(i.word2)
        guard registers[y].kind == .handle, let root = registers[y].registerValue.handleValue, !root.hasPart else { return nil }
        return (typeName, root)
    }

    // A Text or Tag names a timer by its text, a handle by itself (specs/HostRuntime.md#named-timers).
    private func readTimerName(_ register: UInt16) -> GesValue? {
        let index = frameStart + Int(register)
        switch registers[index].kind {
        case .text, .handle: return registers[index].registerValue
        case .tag: return .text(registers[index].textValue!)
        default: return nil
        }
    }

    // A delay is a seconds Quantity rounded up to whole microseconds, or an exact Duration of its milliseconds
    // (specs/Semantics/Time.md#exact-durations-and-time-quantities); negative, calendar or unrepresentable delays fail.
    private func readDelay(_ register: UInt16) -> Int64? {
        let index = frameStart + Int(register)
        if registers[index].kind == .duration {
            guard registers[index].isPayloadFree, registers[index].temporalCount >= 0 else { return nil }
            return registers[index].temporalCount * 1000
        }
        guard registers[index].unit == .second && (registers[index].kind == .integer || registers[index].kind == .float) else { return nil }
        if registers[index].kind == .integer {
            let value = registers[index].integerValue!
            guard value >= 0 && value <= Int64.max / 1_000_000 else { return nil }
            return value * 1_000_000
        }
        let number = registers[index].asNumber
        let rounded = (number * 1_000_000).rounded(.up)
        guard number >= 0 && rounded.isFinite && rounded >= 0 && rounded < 9223372036854775808.0 else { return nil }
        return Int64(rounded)
    }

    private func sendResolved(_ i: GesBytecodeInstruction, publish: Bool, _ c: GesContext, delay: Int64?, name: GesValue?, repeats: Bool, watch: WatchRequest? = nil) throws -> Bool {
        let message: GameEventScriptMessage?
        if i.modifiers & 0x80 != 0 { message = value(Int(i.word1)).messageValue } else { message = linked!.outbound[i.word1]?.makeMessage(values(i.word2)) }
        guard var message else { return false }
        if i.modifiers & 0x40 != 0 {
            guard let taggedMessage = try? Self.tagged(message, values(i.a)) else { return false }
            message = taggedMessage
        }
        if let watch {
            guard watch.boundIndex < message.arguments.count else { return false }
            return try c.watch(message, publish: publish, condition: watch.condition, every: watch.every, name: watch.name, key: watch.key, typeName: watch.typeName, boundIndex: watch.boundIndex)
        }
        if let name { return try c.sendNamed(message, publish: publish, microseconds: delay ?? 0, name: name, repeats: repeats) }
        return try c.send(message, publish: publish, microseconds: delay ?? 0)
    }
}
