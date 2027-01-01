// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Derives what the exported functions of a valid Program need (specs/ProgramModel.md#exported-functions). It splits the code
/// into routines as the call graph validator does and finds the first cause of each routine bottom-up, so its time does not
/// grow with the number of exported functions that share a routine.
final class GesFunctionNeedsAnalysis: Sendable {
    // The routines of the code and the calls between them. The functions keep it for their extension calls.
    private let code: GesCodeSegment
    private let strings: GesStringConstantSegment
    private let entries: [Int]
    private let records: [Int]
    // Per routine: the routines it calls in code order, and whether it parses, which may run every record constructor.
    private let calls: [[Call]]
    private let parses: [Bool]
    private let extensions: [UInt16: GesBindingSegment.Entry]

    private struct Call: Sendable {
        let address: Int
        let callee: Int
    }

    /// The exported functions of a validated Program in binding order.
    static func analyze(_ program: GameEventScriptProgram) -> [GesExportedFunction] {
        if !program.bindings.contains(where: { $0.kind == .exportedFunction }) { return [] }
        let causes = Causes(program, .init(program))
        return causes.functions()
    }

    private init(_ program: GameEventScriptProgram) {
        code = program.code
        strings = program.stringConstants
        let executable = program.bindings.filter(\.isExecutable)
        let entries = Set(executable.map { Int($0.entryAddress) } + program.code.filter { $0.opcode == .call }.map { Int($0.word2) }).sorted()
        self.entries = entries
        let indexes = Dictionary(uniqueKeysWithValues: entries.enumerated().map { ($0.element, $0.offset) })
        var recordIDs: [UInt16: Int] = [:]
        var recordNames: [String: Int] = [:]
        var records: [Int] = []
        for binding in executable where binding.kind == .record {
            let routine = indexes[Int(binding.entryAddress)]!
            recordIDs[binding.id] = routine
            recordNames[program.stringConstants[Int(binding.name)]] = routine
            records.append(routine)
        }
        self.records = records
        var extensions: [UInt16: GesBindingSegment.Entry] = [:]
        for binding in program.bindings where binding.kind == .extensionCall && binding.id != .max { extensions[binding.id] = binding }
        self.extensions = extensions
        var calls = [[Call]](repeating: [], count: entries.count)
        var parses = [Bool](repeating: false, count: entries.count)
        for routine in entries.indices {
            let end = routine + 1 < entries.count ? entries[routine + 1] : program.code.count
            for address in entries[routine]..<end {
                let instruction = program.code[address]
                let callee: Int?
                switch instruction.opcode {
                case .call: callee = indexes[Int(instruction.word2)]
                case .createRecord: callee = recordIDs[instruction.word1]
                case .castCustom: callee = recordNames[program.stringConstants[Int(instruction.word2)]]
                case .parseLiteral:
                    callee = nil
                    parses[routine] = true
                default: callee = nil
                }
                if let callee { calls[routine].append(.init(address: address, callee: callee)) }
            }
        }
        self.calls = calls
        self.parses = parses
    }

    private func end(_ routine: Int) -> Int { routine + 1 < entries.count ? entries[routine + 1] : code.count }

    private func text(_ index: UInt16) -> String { strings[Int(index)] }

    private func reference(_ binding: GesBindingSegment.Entry) -> GesExtensionReference? { try? GesExtensionReference.fromImport(text(binding.name), binding.argumentNames.map(text)) }

    func extensionCalls(_ routine: Int) -> [GesExtensionReference] { reachedBinds(routine, .extensionCall).compactMap { extensions[$0].flatMap(reference) } }

    // The binding IDs, in ascending order, of the extension calls or the external constructions a routine reaches.
    func reachedBinds(_ routine: Int, _ kind: GesBinaryBindKind) -> [UInt16] {
        let opcode: GesBytecodeOpCode = kind == .extensionCall ? .callExternal : .createExternalType
        var binds: Set<UInt16> = []
        var visited = [Bool](repeating: false, count: entries.count)
        var pending = [routine]
        while let current = pending.popLast() {
            if visited[current] { continue }
            visited[current] = true
            for address in entries[current]..<end(current) where code[address].opcode == opcode { binds.insert(code[address].word1) }
            for call in calls[current] where !visited[call.callee] { pending.append(call.callee) }
            if parses[current] { pending += records.filter { !visited[$0] } }
        }
        return binds.sorted()
    }

    private struct Cause {
        let kind: GesFunctionNeedsCause
        let address: Int
    }

    // An instruction behind which a register is known to hold a handle, and whether the Program declares its type itself.
    private struct Producer: Hashable {
        let address: Int
        let declared: Bool
    }

    /// The walk over the routines the exported functions reach.
    private struct Causes {
        let program: GameEventScriptProgram
        let graph: GesFunctionNeedsAnalysis
        // The first state read of each handle type, which the compiler records for the linker.
        var typeReads: Set<Int> = []
        // The handle types the Program declares itself, whose roots it knows.
        var declaredTypes: Set<String> = []

        init(_ program: GameEventScriptProgram, _ graph: GesFunctionNeedsAnalysis) {
            self.program = program
            self.graph = graph
            for binding in program.bindings {
                if binding.kind == .handleType && binding.entryAddress != .max { typeReads.insert(Int(binding.entryAddress)) }
                if binding.kind == .storeType { declaredTypes.insert(graph.text(binding.name)) }
            }
        }

        func functions() -> [GesExportedFunction] {
            let exported = program.bindings.filter { $0.kind == .exportedFunction }.map { (binding: $0, routine: index(of: $0)) }
            let order = reached(exported.map(\.routine))
            var context = [Cause?](repeating: nil, count: graph.entries.count)
            var direct = [[Cause]](repeating: [], count: graph.entries.count)
            for routine in order { directCauses(routine, &context, &direct) }
            var host = [Cause?](repeating: nil, count: graph.entries.count)
            for routine in order { host[routine] = firstHostCause(routine, direct[routine], host, parsed: nil) }
            // `parse` may run any constructor. A constructor that parses adds nothing to what parsing reaches already.
            if let parsed = graph.records.lazy.compactMap({ host[$0] }).first {
                for routine in order { host[routine] = firstHostCause(routine, direct[routine], host, parsed: parsed) }
            }
            return exported.map { binding, routine in
                let cause = host[routine] ?? context[routine]
                let reason = cause.map {
                    GesFunctionNeedsReason(cause: $0.kind, codeAddress: UInt16($0.address), symbol: symbol($0), sourceLocation: GesSourceCallSites.locateAddress(program, UInt16($0.address)))
                }
                return GesExportedFunction(
                    analysis: graph,
                    routine: routine,
                    name: graph.text(binding.name),
                    labels: binding.argumentNames.map(graph.text),
                    binding: binding,
                    needs: host[routine] != nil ? .host : cause != nil ? .context : .nothing,
                    reason: reason
                )
            }
        }

        private func index(of binding: GesBindingSegment.Entry) -> Int { graph.entries.partitionPoint { $0 >= Int(binding.entryAddress) } }

        // The routines the exported functions reach, each behind those it calls. The call graph of a valid Program has no cycle.
        private func reached(_ roots: [Int]) -> [Int] {
            var order: [Int] = []
            var states = [UInt8](repeating: 0, count: graph.entries.count)
            var constructors = false

            func visit(_ root: Int) {
                var pending = [root]
                while let routine = pending.last {
                    if states[routine] == 0 {
                        states[routine] = 1
                        if graph.parses[routine] { constructors = true }
                        for call in graph.calls[routine].reversed() where states[call.callee] == 0 { pending.append(call.callee) }
                        continue
                    }
                    pending.removeLast()
                    if states[routine] == 2 { continue }
                    states[routine] = 2
                    order.append(routine)
                }
            }

            for root in roots { visit(root) }
            if constructors { for record in graph.records { visit(record) } }
            return order
        }

        // The first send of a routine, its callees done before it, and its own causes that need a host.
        private func directCauses(_ routine: Int, _ context: inout [Cause?], _ direct: inout [[Cause]]) {
            var host: [Cause] = []
            var first: Cause?
            var producers: [Producer] = []
            let calls = graph.calls[routine]
            var call = 0
            for address in graph.entries[routine]..<graph.end(routine) {
                if call < calls.count && calls[call].address == address {
                    if first == nil { first = context[calls[call].callee] }
                    call += 1
                }
                let instruction = graph.code[address]
                if let kind = hostCause(instruction) {
                    host.append(.init(kind: kind, address: address))
                } else if typeReads.contains(address) {
                    host.append(.init(kind: .handleRead, address: address))
                } else if first == nil && Self.sendsAtOnce(instruction.opcode) {
                    first = .init(kind: .send, address: address)
                }
                if let declared = givesHandle(instruction) { producers.append(.init(address: address, declared: declared)) }
            }
            context[routine] = first
            if !producers.isEmpty { handleReads(routine, producers, &host) }
            direct[routine] = host.sorted { $0.address < $1.address }
        }

        private func firstHostCause(_ routine: Int, _ direct: [Cause], _ host: [Cause?], parsed: Cause?) -> Cause? {
            var first = direct.first
            var before = first?.address ?? .max
            for call in graph.calls[routine] {
                if call.address >= before { break }
                guard let cause = host[call.callee] else { continue }
                first = cause
                before = call.address
                break
            }
            guard let parsed, graph.parses[routine] else { return first }
            let start = graph.entries[routine]
            return (start..<max(start, min(graph.end(routine), before))).contains { graph.code[$0].opcode == .parseLiteral } ? parsed : first
        }

        private static func sendsAtOnce(_ opcode: GesBytecodeOpCode) -> Bool {
            opcode.rawValue >= GesBytecodeOpCode.emitMessage.rawValue && opcode.rawValue <= GesBytecodeOpCode.publishMessageValueWithTags.rawValue || opcode == .emitInstant || opcode == .publishInstant
        }

        private func hostCause(_ instruction: GesBytecodeInstruction) -> GesFunctionNeedsCause? {
            switch instruction.opcode {
            case .emitAfter, .publishAfter: return .delayedSend
            case .emitNamed, .publishNamed: return .namedSend
            case .emitOn, .publishOn: return .deferredSend
            case .cancelTimers: return .cancel
            case .subscribe, .unsubscribe: return .subscription
            case .transactionDefaults, .transactionPath: return .transaction
            case .storeBytes: return .storeRead
            case .callExternal: return graph.extensions[instruction.word1].map { isLibrary(graph.text($0.name)) } == true ? .hostExtension : nil
            default:
                let value = instruction.opcode.rawValue
                if value >= GesBytecodeOpCode.transactionBegin.rawValue && value <= GesBytecodeOpCode.transactionCommit.rawValue { return .transaction }
                return value >= GesBytecodeOpCode.countStore.rawValue && value <= GesBytecodeOpCode.entriesOfParts.rawValue ? .storeRead : nil
            }
        }

        private func isLibrary(_ name: String) -> Bool {
            guard let separator = name.lastIndex(of: "."), separator != name.startIndex else { return false }
            return GesHostLibrary.owns(String(name[..<separator]))
        }

        // The instructions behind which a register is known to hold a handle or nothing: whether the Program declares its type.
        private func givesHandle(_ instruction: GesBytecodeInstruction) -> Bool? {
            switch instruction.opcode {
            case .makeHandle: return true
            case .castCustom, .checkCustomType:
                let type = graph.text(instruction.word2)
                return type.utf8.first == UInt8(ascii: "@") ? declaredTypes.contains(String(type.dropFirst())) : nil
            case .memberAccess:
                // The root of an entry, by its type where the compiler knows it.
                let member = graph.text(instruction.word1)
                guard member.utf8.count > 1, member.utf8.first == UInt8(ascii: "@") else { return nil }
                let name = String(member.dropFirst())
                return name == "root" || (65...90).contains(name.utf8.first!) ? declaredTypes.contains(name) : nil
            default: return nil
            }
        }

        // Follows each register known to hold a handle until it is overwritten and finds the reads through it, one origin at a
        // time as the check of internal values does (GesProgramInternalValueValidator).
        private func handleReads(_ routine: Int, _ origins: [Producer], _ host: inout [Cause]) {
            let start = graph.entries[routine]
            let end = graph.end(routine)
            var producers = origins
            var known = Set(origins)
            var visited = [Int](repeating: 0, count: end - start)
            var next = 0
            while next < producers.count {
                let origin = producers[next]
                next += 1
                let producer = graph.code[origin.address]
                var register = producer.word0
                var pending: [Int] = []

                func enqueue(_ address: Int) {
                    if address < start || address >= end || visited[address - start] == next { return }
                    visited[address - start] = next
                    pending.append(address)
                }

                if producer.opcode == .checkCustomType {
                    // `x is @Type` followed by the jump that tests it: the value itself is a handle where the test holds.
                    register = producer.word1
                    guard origin.address + 1 < end else { continue }
                    let test = graph.code[origin.address + 1]
                    switch test.opcode {
                    case .jumpIfTrue where test.word1 == producer.word0: enqueue(Int(test.word2))
                    case .jumpIfFalse where test.word1 == producer.word0, .jumpIfNotTrue where test.word1 == producer.word0: enqueue(origin.address + 2)
                    default: continue
                    }
                } else {
                    enqueue(origin.address + 1)
                }
                var cursor = 0
                while cursor < pending.count {
                    let address = pending[cursor]
                    cursor += 1
                    let instruction = graph.code[address]
                    if readsThrough(instruction, register, declared: origin.declared) { host.append(.init(kind: .handleRead, address: address)) }
                    if instruction.opcode == .move && instruction.word1 == register || instruction.opcode == .default && (instruction.word1 == register || instruction.word2 == register) {
                        let copy = Producer(address: address, declared: origin.declared)
                        if known.insert(copy).inserted { producers.append(copy) }
                    }
                    if overwrites(instruction, register) || instruction.opcode == .returnVoid || instruction.opcode == .returnValue { continue }
                    if instruction.opcode.branches { enqueue(Int(instruction.word2)) }
                    if instruction.opcode != .jump { enqueue(address + 1) }
                }
            }
        }

        // The identity of a handle is a plain value; its state and what only its resolver knows are not, nor the root of an entry
        // whose type the Program does not declare.
        private func readsThrough(_ instruction: GesBytecodeInstruction, _ register: UInt16, declared: Bool) -> Bool {
            switch instruction.opcode {
            case .memberAccess where instruction.word2 == register:
                let member = graph.text(instruction.word1)
                return member.utf8.first != UInt8(ascii: "@") || ["@cached", "@resolved", "@missing"].contains(member) || !declared && member == "@root"
            case .propertyAccess: return instruction.word2 == register
            case .castCustom: return instruction.word1 == register && graph.text(instruction.word2).utf8.first != UInt8(ascii: "@")
            default: return false
            }
        }

        private func overwrites(_ instruction: GesBytecodeInstruction, _ register: UInt16) -> Bool {
            instruction.operands.contains { operand in
                operand == .targetRegister && instruction.word0 == register || operand == .targetRegisterList && program.uint16IndexLists[Int(instruction.word0)].contains(register)
            }
        }

        private func symbol(_ cause: Cause) -> String? {
            let instruction = graph.code[cause.address]
            switch cause.kind {
            case .send, .delayedSend, .namedSend, .deferredSend:
                let message: UInt16
                if instruction.opcode.isResultSend {
                    if instruction.modifiers & 0x80 != 0 { return nil }
                    message = instruction.word1
                } else {
                    if !instruction.operands.contains(.outboundMessage) { return nil }
                    message = instruction.word0
                }
                return program.bindings.first { $0.kind == .outboundMessage && $0.id == message }.map { graph.text($0.name) }
            case .storeRead:
                for operand in instruction.operands {
                    if operand == .storeName { return "@" + graph.text(instruction.word1) }
                    if operand == .customTypeName { return graph.text(instruction.word2) }
                }
                return nil
            case .handleRead: return instruction.opcode == .memberAccess ? graph.text(instruction.word1) : nil
            case .hostExtension: return graph.extensions[instruction.word1].flatMap { graph.reference($0)?.signatureID }
            case .cancel, .subscription, .transaction: return nil
            }
        }
    }
}
