// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

extension GesBinaryBuilder {
    // Builds the tables of the Program from a plan's bindings and finished code, as BinaryMaterializer of the C# builder: only what
    // they use, in the order of its first use.
    final class BinaryMaterializer {
        private let owner: GesBinaryBuilder
        private(set) var strings: [String] = [], lists: [[UInt16]] = [], bindings: [GesBindingSegment.Entry] = [], code: [GesBytecodeInstruction] = []
        private var stringIDs: [[UInt32]: UInt16] = [:], listIDs: [[UInt16]: UInt16] = [:]
        // The numbers of the plan's texts in the Program once they are used.
        private var resolved: [UInt16?]
        // The routine whose binding or code is being added, which a limit diagnostic points at.
        private var routine: GesRoutinePlan?

        init(_ owner: GesBinaryBuilder) {
            self.owner = owner
            resolved = .init(repeating: nil, count: owner.strings.count)
        }

        func text(_ value: String) throws -> UInt16 {
            let key = value.unicodeScalars.map(\.value)
            if let id = stringIDs[key] { return id }
            if strings.count == GesBinaryBuilder.maxTableEntries { throw owner.limitExceeded("texts", GesBinaryBuilder.maxTableEntries, routine) }
            let id = UInt16(strings.count)
            strings.append(value)
            stringIDs[key] = id
            return id
        }

        private func resolve(_ index: Int) throws -> UInt16 {
            if let id = resolved[index] { return id }
            let id = try text(owner.strings[index])
            resolved[index] = id
            return id
        }

        @discardableResult private func list(_ values: [UInt16]) throws -> UInt16 {
            if let id = listIDs[values] { return id }
            if lists.count == GesBinaryBuilder.maxTableEntries { throw owner.limitExceeded("lists", GesBinaryBuilder.maxTableEntries, routine) }
            let id = UInt16(lists.count)
            lists.append(values)
            listIDs[values] = id
            return id
        }

        func materialize(
            _ sourceBindings: [PlanBinding],
            _ sourceCode: [PlanInstruction],
            codeRoutines: [(start: Int, routine: GesRoutinePlan)],
            handleTypes: [(name: String, words: [UInt16], entryAddress: UInt16)]
        ) throws {
            let order: [GesBinaryBindKind: Int] = [.messageHandler: 0, .messageNameHandler: 0, .changeRequestHandler: 0, .record: 1, .predicate: 2, .function: 3, .exportedFunction: 4, .outboundMessage: 5, .extensionCall: 6, .externalType: 7]
            let ordered = sourceBindings.enumerated().sorted { a, b in
                let ak = order[a.element.kind]!
                let bk = order[b.element.kind]!
                return ak == bk ? a.offset < b.offset : ak < bk
            }.map(\.element)
            for binding in ordered { try add(binding) }
            routine = nil
            for handle in handleTypes { try add(handle) }
            for name in owner.storeTypes.keys.sorted(by: GesText.scalarLess) { try addStoreType(name, owner.storeTypes[name]!) }
            code.reserveCapacity(sourceCode.count)
            for (index, start) in codeRoutines.enumerated() {
                routine = start.routine
                let end = index + 1 < codeRoutines.count ? codeRoutines[index + 1].start : sourceCode.count
                for address in start.start..<end { code.append(try encode(sourceCode[address])) }
            }
            routine = nil
        }

        private func add(_ binding: PlanBinding) throws {
            routine = binding.routine
            let args = try binding.argumentNames.map(resolve)
            let required = try binding.requiredTags.map(resolve)
            let excluded = try binding.excludedTags.map(resolve)
            try list(args)
            try list(required)
            try list(excluded)
            // Only a handler with `|` groups adds their encoded list, so Programs without one keep their list indexes.
            // Resolved argument positions lead the handler's list, ahead of any alternative groups.
            let alternatives = try binding.requiredTagAlternatives.map { try $0.map(resolve) }
            if !alternatives.isEmpty || !binding.resolvedArguments.isEmpty { try list(GesBindingSegment.flattenHandlerList(binding.resolvedArguments, alternatives)) }
            bindings.append(
                .init(
                    kind: binding.kind,
                    name: try resolve(binding.name),
                    argumentNames: args,
                    entryAddress: UInt16(binding.entryAddress),
                    id: UInt16(binding.id),
                    requiredTags: required,
                    excludedTags: excluded,
                    requiredRegisterCount: UInt16(binding.requiredRegisterCount),
                    requiredCallStackDepth: UInt16(binding.requiredCallStackDepth),
                    requiredTagAlternatives: alternatives,
                    resolvedArguments: binding.resolvedArguments
                )
            )
        }

        // Handle type imports follow all other bindings; their arguments are the raw hash words, not texts.
        private func add(_ handle: (name: String, words: [UInt16], entryAddress: UInt16)) throws {
            try list(handle.words)
            try list([])
            bindings.append(.init(kind: .handleType, name: try text(handle.name), argumentNames: handle.words, entryAddress: handle.entryAddress, id: 0xFFFF))
        }

        // Store type declarations follow the handle type imports in scalar name order, without an entry address.
        private func addStoreType(_ name: String, _ plan: StoreTypePlan) throws {
            var flags: UInt16 = plan.rootName == nil ? 0 : GesStoreTypeLayout.hasRoot
            if plan.hasPart { flags |= GesStoreTypeLayout.hasPart }
            if plan.idText { flags |= GesStoreTypeLayout.idText }
            if plan.partText { flags |= GesStoreTypeLayout.partText }
            let stateName = try text(plan.stateName)
            let words = GesStoreTypeLayout(
                hash: plan.hash,
                stateName: stateName,
                flags: flags,
                rootName: try plan.rootName.map(text) ?? GesStoreTypeLayout.noRoot,
                idMinimum: plan.idMinimum,
                idMaximum: plan.idMaximum,
                idMaxLength: plan.idMaxLength,
                partMinimum: plan.partMinimum,
                partMaximum: plan.partMaximum,
                partMaxLength: plan.partMaxLength,
                entryBytes: plan.entryBytes
            ).write()
            try list(words)
            try list([])
            bindings.append(.init(kind: .storeType, name: try text(name), argumentNames: words, entryAddress: 0xFFFF, id: 0xFFFF))
        }

        private func encode(_ instruction: PlanInstruction) throws -> GesBytecodeInstruction {
            let shape = instruction.encoded
            let texts = GesCompilerSupport.textSlots(shape)
            let textLists = GesCompilerSupport.listSlots(shape, text: true)
            let registerLists = GesCompilerSupport.listSlots(shape, text: false)
            if texts.isEmpty && textLists.isEmpty && registerLists.isEmpty { return shape }
            var fields = instruction.fields
            // Tagged emission resolves its argument list before the secondary tag list.
            let order = instruction.opcode == .emitMessageWithTags || instruction.opcode == .publishMessageWithTags ? [0, 2, 1, 3, 4, 5, 6] : Array(0...6)
            for slot in order {
                if texts.contains(slot) {
                    fields[slot] = UInt32(try resolve(Int(fields[slot])))
                } else if textLists.contains(slot) {
                    fields[slot] = UInt32(try list(owner.lists[Int(fields[slot])].map { try resolve(Int($0)) }))
                } else if registerLists.contains(slot) {
                    fields[slot] = UInt32(try list(owner.lists[Int(fields[slot])].map { UInt16($0) }))
                }
            }
            return instruction.replacing(fields).encoded
        }
    }
}
