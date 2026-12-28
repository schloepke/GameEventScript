// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

extension GesBinaryBuilder {
    func materialize(
        _ sourceBindings: [GesBindingSegment.Entry],
        _ sourceCode: [GesBytecodeInstruction],
        handleTypes: [(name: String, words: [UInt16], entryAddress: UInt16)] = []
    ) -> ([GesBindingSegment.Entry], [GesBytecodeInstruction]) {
        let oldStrings = strings
        let oldLists = lists
        strings = []
        lists = []
        stringIDs = [:]
        listIDs = [:]

        func resolve(_ index: UInt16) -> UInt16 { UInt16(text(oldStrings[Int(index)])) }

        let order: [GesBinaryBindKind: Int] = [.messageHandler: 0, .messageNameHandler: 0, .changeRequestHandler: 0, .record: 1, .predicate: 2, .function: 3, .exportedFunction: 4, .outboundMessage: 5, .extensionCall: 6, .externalType: 7]
        let ordered = sourceBindings.enumerated().sorted { a, b in
            let ak = order[a.element.kind]!
            let bk = order[b.element.kind]!
            return ak == bk ? a.offset < b.offset : ak < bk
        }.map(\.element)
        var bindings = ordered.map { binding in
            let args = binding.argumentNames.map(resolve)
            let required = binding.requiredTags.map(resolve)
            let excluded = binding.excludedTags.map(resolve)
            _ = list(args.map(Int.init))
            _ = list(required.map(Int.init))
            _ = list(excluded.map(Int.init))
            // Only a handler with `|` groups adds their encoded list, so Programs without one keep their list indexes.
            // Resolved argument positions lead the handler's list, ahead of any alternative groups.
            let alternatives = binding.requiredTagAlternatives.map { $0.map(resolve) }
            let resolved = binding.resolvedArguments
            if !alternatives.isEmpty || !resolved.isEmpty { _ = list(GesBindingSegment.flattenHandlerList(resolved, alternatives).map(Int.init)) }
            return GesBindingSegment.Entry(
                kind: binding.kind,
                name: resolve(binding.name),
                argumentNames: args,
                entryAddress: binding.entryAddress,
                id: binding.id,
                requiredTags: required,
                excludedTags: excluded,
                requiredRegisterCount: binding.requiredRegisterCount,
                requiredCallStackDepth: binding.requiredCallStackDepth,
                requiredTagAlternatives: alternatives,
                resolvedArguments: resolved
            )
        }
        // Handle type imports follow all other bindings; their arguments are the raw hash words, not texts.
        for handle in handleTypes {
            _ = rawList(handle.words)
            _ = rawList([])
            bindings.append(.init(kind: .handleType, name: UInt16(truncatingIfNeeded: text(handle.name)), argumentNames: handle.words, entryAddress: handle.entryAddress, id: 0xFFFF))
        }
        // Store type declarations follow the handle type imports in scalar name order, without an entry address.
        for name in storeTypes.keys.sorted(by: GesText.scalarLess) {
            let plan = storeTypes[name]!
            var flags: UInt16 = plan.rootName == nil ? 0 : GesStoreTypeLayout.hasRoot
            if plan.hasPart { flags |= GesStoreTypeLayout.hasPart }
            if plan.idText { flags |= GesStoreTypeLayout.idText }
            if plan.partText { flags |= GesStoreTypeLayout.partText }
            let stateName = UInt16(truncatingIfNeeded: text(plan.stateName))
            var rootName: UInt16 = GesStoreTypeLayout.noRoot
            if let root = plan.rootName { rootName = UInt16(truncatingIfNeeded: text(root)) }
            let words = GesStoreTypeLayout(
                hash: plan.hash,
                stateName: stateName,
                flags: flags,
                rootName: rootName,
                idMinimum: plan.idMinimum,
                idMaximum: plan.idMaximum,
                idMaxLength: plan.idMaxLength,
                partMinimum: plan.partMinimum,
                partMaximum: plan.partMaximum,
                partMaxLength: plan.partMaxLength,
                entryBytes: plan.entryBytes
            ).write()
            _ = rawList(words)
            _ = rawList([])
            bindings.append(.init(kind: .storeType, name: UInt16(truncatingIfNeeded: text(name)), argumentNames: words, entryAddress: 0xFFFF, id: 0xFFFF))
        }
        let instructions = sourceCode.map { instruction in
            var fields = instruction.fields
            let texts = GesCompilerSupport.textSlots(instruction)
            let textLists = GesCompilerSupport.listSlots(instruction, text: true)
            let registerLists = GesCompilerSupport.listSlots(instruction, text: false)
            // Tagged emission resolves its argument list before the secondary tag list.
            let order = instruction.opcode == .emitMessageWithTags || instruction.opcode == .publishMessageWithTags ? [0, 2, 1, 3, 4, 5, 6] : Array(0...6)
            for slot in order {
                if texts.contains(slot) {
                    fields[slot] = resolve(fields[slot])
                } else if textLists.contains(slot) {
                    fields[slot] = UInt16(list(oldLists[Int(fields[slot])].map { Int(resolve($0)) }))
                } else if registerLists.contains(slot) {
                    fields[slot] = UInt16(list(oldLists[Int(fields[slot])].map(Int.init)))
                }
            }
            return instruction.replacing(fields)
        }
        return (bindings, instructions)
    }
}
