// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Deterministic GESA presentation of a validated Program, including retained source/debug data.
/// Dumping neither executes code nor accesses files; it is outside the runtime hot path.
enum GesProgramDumper {
    /// Renders a validated Program as deterministic GESA text, optionally including instruction addresses. Performs no
    /// execution or file I/O.
    static func dump(_ program: GameEventScriptProgram, includeInstructionAddresses: Bool = false) -> String { GesProgramDump(program).dump(addresses: includeInstructionAddresses) }

    // The 64-bit schema hash of a handle type import, stored as four 16-bit words with the least significant first.
    static func handleTypeHash(_ binding: GesBindingSegment.Entry) -> UInt64 {
        var hash: UInt64 = 0
        for (index, word) in binding.argumentNames.prefix(4).enumerated() { hash |= UInt64(word) << UInt64(16 * index) }
        return hash
    }
}

/// The names of registers by address, for lookups at addresses that never decrease: each debug symbol is taken up and dropped
/// once, so a dump costs its symbols and operands instead of their product.
private struct GesRegisterNames {
    private struct Track {
        var symbols: [Int] = []  // By start address, then symbol order.
        var next = 0
        var active: [Int] = []
    }

    private let symbols: [GesDebugSymbol]
    private var tracks: [UInt16: Track] = [:]

    init(_ symbols: [GesDebugSymbol]) {
        self.symbols = symbols
        let order = symbols.indices.sorted { (symbols[$0].codeStart, $0) < (symbols[$1].codeStart, $1) }
        for index in order { tracks[symbols[index].registerID, default: Track()].symbols.append(index) }
    }

    /// The name of the shortest symbol of the register that covers the address, the first of equally long ones.
    mutating func name(_ register: UInt16, at address: Int) -> String? {
        guard var track = tracks.removeValue(forKey: register) else { return nil }
        while track.next < track.symbols.count, Int(symbols[track.symbols[track.next]].codeStart) <= address {
            track.active.append(track.symbols[track.next])
            track.next += 1
        }
        track.active.removeAll { UInt64(symbols[$0].codeStart) + UInt64(symbols[$0].codeLength) <= UInt64(address) }
        let best = track.active.min { (symbols[$0].codeLength, $0) < (symbols[$1].codeLength, $1) }
        tracks[register] = track
        return best.map { symbols[$0].name }
    }
}

/// The labels given so far. The next number of a repeated name is remembered, so that many handlers of one name cost no
/// search from the first number each.
private struct GesUniqueLabels {
    private var used = Set<String>()
    private var next: [String: Int] = [:]

    /// The name when it is free, otherwise `base`, by default the name, with the first free number from `first` on.
    mutating func add(_ name: String, base: String? = nil, first: Int = 2) -> String {
        if used.insert(name).inserted { return name }
        let base = base ?? name
        var suffix = next[base] ?? first
        while !used.insert(base + "_" + String(suffix)).inserted { suffix += 1 }
        next[base] = suffix + 1
        return base + "_" + String(suffix)
    }

    mutating func remove(_ name: String) {
        used.remove(name)
        next.removeAll()
    }
}

private final class GesProgramDump {
    let p: GameEventScriptProgram
    let separator = "// -------------------------------------------------------------------------------"
    var textLabels: [String] = [], bindLabels: [String] = [], listLabels: [String] = []
    var listRoles: [Int] = []
    var labels = Set<Int>(), codeNames: [Int: String] = [:], codeComments: [Int: String] = [:]
    var output = ""
    // Each of them costs its table once, however often the code refers to it.
    private var registerNames: GesRegisterNames
    private var sourceLines: [UInt32: [Substring]] = [:]
    private var bindingIndexes: [GesBinaryBindKind: [UInt16: Int]] = [:]
    private var exportsByAddress: [UInt16: [GesExportedFunction]] = [:]

    init(_ program: GameEventScriptProgram) {
        p = program
        registerNames = GesRegisterNames(p.debugSymbols?.symbols ?? [])
        exportsByAddress = Dictionary(grouping: p.exportedFunctions) { $0.binding.entryAddress }
        var usedCodeNames = GesUniqueLabels()
        var used = GesUniqueLabels()
        for (index, text) in p.stringConstants.enumerated() {
            let name = labelName(text)
            textLabels.append(used.add("T_" + (name.isEmpty || name == "_" ? String(index) : name)))
        }
        used = GesUniqueLabels()
        for (index, binding) in p.bindings.enumerated() {
            let name = labelName(text(binding.name))
            bindLabels.append(used.add(prefix(binding.kind) + "_" + (name.isEmpty || name == "_" ? String(binding.id == .max ? index : Int(binding.id)) : name)))
            if bindingIndexes[binding.kind]?[binding.id] == nil { bindingIndexes[binding.kind, default: [:]][binding.id] = index }
            let address = Int(binding.entryAddress)
            if address < p.code.count {
                labels.insert(address)
                if binding.isExecutable && !name.isEmpty {
                    let codePrefix: String
                    switch binding.kind {
                    case .function: codePrefix = "function_"
                    case .predicate: codePrefix = "predicate_"
                    case .record: codePrefix = "record_"
                    case .changeRequestHandler: codePrefix = "changeRequest_"
                    case .exportedFunction: codePrefix = "export_"
                    default: codePrefix = ""
                    }
                    let label = usedCodeNames.add(codePrefix + name, base: name, first: 1)
                    if let replaced = codeNames.updateValue(label, forKey: address) { usedCodeNames.remove(replaced) }
                    let kind = binding.kind == .changeRequestHandler ? "changeRequest" : binding.kind == .exportedFunction ? "export function" : binding.isHandler ? "handler" : String(describing: binding.kind)
                    codeComments[address] = kind + " " + signature(binding, escaped: false, tags: false) + needs(binding)
                }
            }
        }
        listLabels = p.uint16IndexLists.indices.map { "U16_" + String($0) }
        listRoles = .init(repeating: 0, count: listLabels.count)
        if !p.code.isEmpty { labels.insert(0) }
        for i in p.code {
            for part in i.operands {
                if part.isAddress, Int(i.address(part)) < p.code.count { labels.insert(Int(i.address(part))) }
                if part.isList {
                    let index = Int(i.list(part))
                    guard index < listLabels.count else { continue }
                    let name: String
                    switch part {
                    case .messageShapeList: name = "Shape"
                    case .argumentNameList: name = "Names"
                    case .keyNameList: name = "Keys"
                    case .argumentRegisterList: name = "Args"
                    case .itemRegisterList: name = "Items"
                    case .valueRegisterList: name = "Values"
                    case .captureRegisterList: name = "Captures"
                    case .indexRegisterList: name = "Indexes"
                    case .recordRegisterList: name = "Records"
                    case .sourceRegisterList: name = "Sources"
                    case .targetRegisterList: name = "Targets"
                    default: name = "Tags"
                    }
                    listLabels[index] = name + "_" + String(index)
                    if listRoles[index] == 0 { listRoles[index] = part.isTextList ? 2 : 1 }
                }
            }
        }
        let named = codeNames.keys.sorted()
        var next = 0
        for address in labels.sorted() {
            while next < named.count && named[next] <= address { next += 1 }
            if next > 0 && named[next - 1] != address { codeNames[address] = usedCodeNames.add(codeNames[named[next - 1]]! + "_" + String(address), first: 1) }
        }
    }

    func dump(addresses: Bool) -> String {
        output = separator + "\n//  Module: " + p.moduleName + "\n//  Type: Game Event Script Assembler\n//  Format version: " + String(p.formatVersion) + ".0\n" + separator + "\n\n"
        output += ".gesb " + String(p.formatVersion) + "\n.module " + quote(p.moduleName) + "\n.program-version " + String(p.programVersion) + "\n"
        for source in p.sourceArchive?.sources ?? [] {
            let name = "Source: " + source.sourceName
            region(name, segment: "source " + quote(source.sourceName))
            let value = normalizeLines(source.text)
            output += value
            if !value.hasSuffix("\n") { output += "\n" }
            endRegion(name)
        }
        region("Text", segment: "text")
        for index in p.stringConstants.indices { output += aligned(textLabels[index]) + ".text " + quote(p.stringConstants[index]) + "\n" }
        endRegion("Text")
        region("Lists", segment: "lists")
        for (index, values) in p.uint16IndexLists.enumerated() {
            let role = listRoles[index]
            let rendered = values.map { role == 2 ? textLabels[Int($0)] : (role == 1 ? "r" : "") + String($0) }
            output += aligned(listLabels[index]) + (role == 2 ? ".texts" : role == 1 ? ".registers" : ".u16") + " [" + rendered.joined(separator: ", ") + "]"
            if role == 2 && !values.isEmpty { output += " // " + values.map { quote(text($0)) }.joined(separator: ", ") }
            output += "\n"
        }
        endRegion("Lists")
        region("Bindings", segment: "bind")
        for (index, binding) in p.bindings.enumerated() {
            output += aligned(bindLabels[index]) + ".bind " + enumName(binding.kind) + " id=" + (binding.id == .max ? "none" : String(binding.id)) + " name=" + textLabels[Int(binding.name)]
            // A handle type import keeps its schema hash, not text, in its argument list.
            if binding.kind == .handleType {
                output += " hash=0x" + GesProgramDump.hex16(GesProgramDumper.handleTypeHash(binding))
            } else if binding.kind == .storeType {
                output += storeType(GesStoreTypeLayout.read(binding.argumentNames))
            } else {
                output += " args=" + texts(binding.argumentNames)
            }
            if binding.entryAddress != .max { output += " entry=" + code(binding.entryAddress) }
            if !binding.requiredTags.isEmpty { output += " requiredTags=" + texts(binding.requiredTags) }
            if !binding.requiredTagAlternatives.isEmpty { output += " tagAlternatives=[" + binding.requiredTagAlternatives.map(texts).joined(separator: ", ") + "]" }
            if !binding.resolvedArguments.isEmpty { output += " resolvedArguments=[" + binding.resolvedArguments.map { String($0) }.joined(separator: ", ") + "]" }
            if !binding.excludedTags.isEmpty { output += " excludedTags=" + texts(binding.excludedTags) }
            output += " // \"" + signature(binding, escaped: true, tags: true) + "\"\n"
        }
        endRegion("Bindings")
        region("Code", segment: "code")
        var previousSource: UInt32?
        var previousLine = -1
        var generated = false
        // The mappings of a validated Program are ordered and disjoint, and a source's ID is its index.
        let mappings = p.sourceMap?.entries ?? []
        var next = 0
        for (address, i) in p.code.enumerated() {
            let named = codeComments[address] != nil
            let hasLabel = labels.contains(address)
            let inline = hasLabel && !named && !addresses
            if named && address > 0 { blank() }
            while next < mappings.count, UInt64(mappings[next].codeStart) + UInt64(mappings[next].codeLength) <= UInt64(address) { next += 1 }
            if next < mappings.count, mappings[next].codeStart <= address, let source = p.sourceMap?.sources[Int(mappings[next].sourceID)] {
                let mapping = mappings[next]
                generated = false
                let line = lineIndex(source.lineStartByteOffsets, mapping.sourceStartByteOffset)
                if previousSource != mapping.sourceID || previousLine != line {
                    previousSource = mapping.sourceID
                    previousLine = line
                    blank()
                    var content = ""
                    let lines = lines(of: mapping.sourceID)
                    if line < lines.count { content = String(lines[line]) }
                    output += ".source-line " + quote(source.sourceName) + " " + String(line + 1) + " | " + content + "\n"
                }
            } else if !generated {
                output += "// compiler-generated\n"
                generated = true
                previousSource = nil
                previousLine = -1
            }
            if hasLabel && !inline { output += aligned(code(UInt16(address))) + (codeComments[address].map { " // " + $0 } ?? "") + "\n" }
            if addresses {
                let number = String(address)
                output += "\t\t@" + String(repeating: "0", count: max(0, 4 - number.count)) + number + "\t\t"
            } else {
                output += inline ? aligned(code(UInt16(address))) : String(repeating: "\t", count: 5)
            }
            output += enumName(i.opcode)
            let parts = i.operands
            let operands = parts.enumerated().map { operand(i, $0.element, $0.offset, address) }.filter { !$0.isEmpty }
            if !operands.isEmpty { output += " " + operands.joined(separator: ", ") }
            if [.iteratorCreate, .iteratorCreateOrJump].contains(i.opcode), i.modifiers >> 5 != 0 {
                output += " mode=" + ["Normal", "Union", "Intersect", "Difference", "Lockstep", "Cartesian", "Entries"][Int(i.modifiers >> 5)]
            } else if [.move, .add, .subtract, .multiply, .divide, .power, .integerDivide, .modulo, .remainder, .min, .max, .negate, .abs, .clamp].contains(i.opcode), i.modifiers & 64 != 0 {
                output += " mode=Numeric"
            } else if i.opcode == .cast {
                if i.modifiers & GesBytecodeInstruction.keepFailureFlag != 0 { output += " flags=KeepFailure" }
            } else if i.opcode == .parseLiteral {
                if i.modifiers & 64 != 0 { output += " mode=Strict" }
            } else if i.opcode == .iteratorNext && i.modifiers & 32 != 0 {
                output += " output=Components"
            } else if i.isLazyStoreRead {
                output += " flags=Iterate"
            } else if i.opcode.isTransaction {
                var flags: [String] = []
                if i.modifiers & 0x20 != 0 { flags.append(i.opcode == .transactionBegin ? "Overwrite" : i.opcode == .transactionCommit ? "WithHandle" : "Element") }
                if i.modifiers & 0x40 != 0 { flags.append(i.opcode == .transactionBegin ? "Keyed" : "CheckedCast") }
                if !flags.isEmpty { output += " flags=" + flags.joined(separator: ", ") }
            } else {
                var flags: [String] = []
                if i.opcode.isResultSend {
                    if i.modifiers & 0x20 != 0 { flags.append("Repeat") }
                } else if i.normalizeResultAsPredicate {
                    flags.append("NormalizeResultAsPredicate")
                }
                if i.modifiers & 0x40 != 0 { flags.append("WithTags") }
                if i.modifiers & 0x80 != 0 { flags.append("Indirect") }
                if !flags.isEmpty { output += " flags=" + flags.joined(separator: ", ") }
            }
            let comments = parts.compactMap { comment(i, $0) }
            if !comments.isEmpty { output += " // " + comments.joined(separator: ", ") }
            output += "\n"
        }
        endRegion("Code")
        return output
    }

    // The lines of an archived source, split once; none without the archive.
    private func lines(of sourceID: UInt32) -> [Substring] {
        if let lines = sourceLines[sourceID] { return lines }
        let lines = p.sourceArchive?.first { $0.sourceID == sourceID }.map { normalizeLines($0.text).split(separator: "\n", omittingEmptySubsequences: false) } ?? []
        sourceLines[sourceID] = lines
        return lines
    }

    // The last line that starts at or before a byte offset; line starts increase and the first is 0.
    private func lineIndex(_ starts: [UInt32], _ offset: UInt32) -> Int {
        var low = 0
        var high = starts.count
        while high - low > 1 {
            let middle = (low + high) / 2
            if starts[middle] <= offset { low = middle } else { high = middle }
        }
        return low
    }

    func operand(_ i: GesBytecodeInstruction, _ part: GesOperand, _ position: Int, _ address: Int) -> String {
        if part.isRegister {
            let register = i.register(part, position)
            return "r" + String(register) + (registerNames.name(register, at: address).map { "(" + $0 + ")" } ?? "")
        }
        if part.isAddress { return code(i.address(part)) }
        if part.isList { return listLabels[Int(i.list(part))] }
        if part.isString { return textLabels[Int(i.string(part))] }
        switch part {
        case .outboundMessage, .recordReference, .externalReference: return binding(i, part).map { bindLabels[$0] } ?? "Bind_none"
        case .localRegisterDelta, .diceCount, .spatialStart, .fromImmediate: return "#" + String(i.signedWord1)
        case .countImmediate where i.opcode == .splitText || i.opcode == .cancelTimers || i.opcode == .subscribe || i.opcode == .unsubscribe || i.opcode == .transactionPath: return "#" + String(i.a)
        case .countImmediate where i.opcode == .transactionVerb: return "#" + String(i.b)
        case .diceSideCount, .countImmediate, .toImmediate: return "#" + String(i.signedWord2)
        case .indexImmediate: return "#" + String(i.word1)
        case .stepImmediate: return "#" + String(Int16(bitPattern: i.a))
        case .integerImmediate: return "#" + String(i.integer)
        case .floatImmediate: return floatImmediate(i.float)
        case .unit: return i.unit == .none ? "" : "unit:" + i.unit.rawValue
        case .typeKind: return GesBytecodeTypeKind(rawValue: i.word2).map(enumName) ?? "Unknown"
        case .patternKind: return GesBytecodePatternKind(rawValue: i.a).map(enumName) ?? "Unknown"
        case .seriesKind: return GesBytecodeSeriesKind(rawValue: i.word2).map(enumName) ?? "Unknown"
        case .fieldImmediate:
            if i.c == .max { return "entry" }
            if i.opcode == .transactionVerb && i.d == GesTransactionVerbKind.reject.rawValue { return GesTransactionReason(rawValue: i.c).map(enumName) ?? String(i.c) }
            return "#" + String(i.c)
        case .verbKind: return GesTransactionVerbKind(rawValue: i.d).map(enumName) ?? String(i.d)
        case .watchCondition: return watchCondition(i.d)
        case .pathVerb:
            return i.d == GesPathVerb.defaults ? "Defaults" : i.d == GesPathVerb.setDefaults ? "SetDefaults" : GesChangeVerb(pathVerb: i.d).map(enumName) ?? String(i.d)
        case .failureMode: return GesFailureMode(rawValue: i.a).map(enumName) ?? String(i.a)
        case .arithmeticOperator: return GesTransactionOperator(rawValue: i.d).map(enumName) ?? String(i.d)
        default: return ""
        }
    }

    // The condition of a watching send, with `+Store` for a whole store, `+Named` for a named watcher and `+BoundN` for the
    // argument the firing entry fills.
    private func watchCondition(_ word: UInt16) -> String {
        var text = GesWatchCondition(rawValue: word & GesWatchWord.conditionMask).map(enumName) ?? String(word & GesWatchWord.conditionMask)
        if word & GesWatchWord.store != 0 { text += "+Store" }
        if word & GesWatchWord.named != 0 { text += "+Named" }
        let bound = Int(word >> GesWatchWord.boundShift)
        if bound > 0 { text += "+Bound" + String(bound - 1) }
        return text
    }

    // An internal store type: its hash, state record, root, the forms of its id and part and the bytes of one full entry.
    private func storeType(_ layout: GesStoreTypeLayout) -> String {
        var result = " hash=0x" + GesProgramDump.hex16(layout.hash) + " state=" + textLabels[Int(layout.stateName)]
        if layout.rooted { result += " root=" + textLabels[Int(layout.rootName)] }
        if !layout.rooted { result += " id=" + storeKey(layout.flags & GesStoreTypeLayout.idText != 0, layout.idMinimum, layout.idMaximum, layout.idMaxLength) }
        if layout.parted { result += " part=" + storeKey(layout.flags & GesStoreTypeLayout.partText != 0, layout.partMinimum, layout.partMaximum, layout.partMaxLength) }
        result += " entryBytes=" + String(layout.entryBytes)
        return result
    }

    private func storeKey(_ text: Bool, _ minimum: Int64, _ maximum: Int64, _ maxLength: UInt32) -> String {
        text ? "text(" + String(maxLength) + ")" : "integer(" + String(minimum) + ".." + String(maximum) + ")"
    }

    private func floatImmediate(_ value: Double) -> String {
        let text = GesNumber.format(value)
        if value == 0 || !value.isFinite { return "#" + text }

        // Keep the runtime's shortest round-trip digits, with GESA's own notation threshold.
        let negative = value < 0
        let magnitude = negative ? String(text.dropFirst()) : text
        let parts = magnitude.split(separator: "e")
        let coefficient = parts[0].split(separator: ".", omittingEmptySubsequences: false)
        let digits = Array(coefficient.joined().utf8)
        var first = 0
        var last = digits.count - 1
        while digits[first] == 48 { first += 1 }
        while digits[last] == 48 { last -= 1 }
        let exponent = (parts.count == 2 ? Int(parts[1])! : 0) + coefficient[0].count - first - 1
        let significant = String(decoding: digits[first...last], as: UTF8.self)
        let formatted: String
        if (-4..<16).contains(exponent) {
            let point = exponent + 1
            if point <= 0 {
                formatted = "0." + String(repeating: "0", count: -point) + significant
            } else if point >= significant.count {
                formatted = significant + String(repeating: "0", count: point - significant.count)
            } else {
                formatted = significant.prefix(point) + "." + significant.dropFirst(point)
            }
        } else {
            let significand = significant.count == 1 ? significant : significant.prefix(1) + "." + significant.dropFirst()
            formatted = significand + "e" + String(exponent)
        }
        return (negative ? "#-" : "#") + formatted
    }

    func comment(_ i: GesBytecodeInstruction, _ part: GesOperand) -> String? {
        if part.isString { return quote(text(i.string(part))) }
        if part.isTextList {
            let values = p.uint16IndexLists[Int(i.list(part))]
            return values.isEmpty ? nil : values.map { quote(text($0)) }.joined(separator: ", ")
        }
        if [.outboundMessage, .recordReference, .externalReference].contains(part), let index = binding(i, part) { return "\"" + signature(p.bindings[index], escaped: true, tags: true) + "\"" }
        if part.isAddress && part != .jumpTarget { return codeComments[Int(i.address(part))] }
        return nil
    }

    func binding(_ i: GesBytecodeInstruction, _ part: GesOperand) -> Int? {
        let kind: GesBinaryBindKind = part == .outboundMessage ? .outboundMessage : part == .recordReference ? .record : i.opcode == .createExternalType ? .externalType : .extensionCall
        let id = part == .outboundMessage && !i.opcode.isResultSend ? i.word0 : i.word1
        return bindingIndexes[kind]?[id]
    }

    func signature(_ binding: GesBindingSegment.Entry, escaped: Bool, tags: Bool) -> String {
        func resolve(_ id: UInt16) -> String { escaped ? escape(text(id)) : text(id) }

        var result = resolve(binding.name)
        if binding.kind == .handleType || binding.kind == .storeType { return "@" + result }
        if binding.kind == .changeRequestHandler { result = "@" + result }
        if binding.kind == .messageNameHandler { result += " as message" } else { result += "(" + binding.argumentNames.map(resolve).joined(separator: ", ") + ")" }
        if tags {
            let matching = binding.requiredTags.map { "#" + resolve($0) } + binding.requiredTagAlternatives.map { $0.map { "#" + resolve($0) }.joined(separator: " | ") }
            if !matching.isEmpty { result += " matching " + matching.joined(separator: ", ") }
            if !binding.excludedTags.isEmpty { result += " without " + binding.excludedTags.map { "#" + resolve($0) }.joined(separator: ", ") }
        }
        return result
    }

    // What an exported function needs and why, and the extension functions it reaches.
    func needs(_ binding: GesBindingSegment.Entry) -> String {
        guard binding.kind == .exportedFunction, let function = exportsByAddress[binding.entryAddress]?.first(where: { $0.binding.name == binding.name }) else { return "" }
        var result = " needs " + (function.needs == .nothing ? "nothing" : function.needs == .context ? "a context" : "a host")
        if let reason = function.needsReason { result += " for \(reason)" }
        let calls = function.extensionCalls.map { ":" + $0.signatureID }.joined(separator: ", ")
        return calls.isEmpty ? result : result + " calls " + calls
    }

    func text(_ index: UInt16) -> String { p.stringConstants[Int(index)] }

    static func hex16(_ value: UInt64) -> String {
        let digits = String(value, radix: 16)
        return String(repeating: "0", count: 16 - digits.count) + digits
    }

    func texts(_ values: [UInt16]) -> String { "[" + values.map { textLabels[Int($0)] }.joined(separator: ", ") + "]" }

    func code(_ address: UInt16) -> String { address == .max ? "L_none" : codeNames[Int(address)] ?? "L_" + String(address) }

    func enumName<T>(_ value: T) -> String {
        let text = String(describing: value)
        return text.prefix(1).uppercased() + text.dropFirst()
    }

    func prefix(_ kind: GesBinaryBindKind) -> String {
        switch kind {
        case .messageHandler, .messageNameHandler: "Handler"
        case .extensionCall: "Extension"
        case .outboundMessage: "Outbound"
        case .changeRequestHandler: "ChangeRequest"
        case .exportedFunction: "Export"
        default: enumName(kind)
        }
    }

    func labelName(_ text: String) -> String {
        if text.unicodeScalars.allSatisfy({ $0.properties.isWhitespace }) { return "" }
        var output = ""
        // Per UTF-16 code unit, as the C# port iterates chars: a supplementary scalar becomes two `_`, in both ports.
        for (index, scalar) in text.utf16.enumerated() {
            let letter = (65...90).contains(scalar) || (97...122).contains(scalar)
            let digit = (48...57).contains(scalar)
            if index == 0 && !letter && scalar != 95 {
                output += "_"
                if digit { output.append(Character(Unicode.Scalar(scalar)!)) }
            } else {
                output += letter || digit || scalar == 95 ? String(Unicode.Scalar(scalar)!) : "_"
            }
        }
        return output
    }

    func escape(_ text: String) -> String { text.unicodeScalars.map { $0 == "\\" ? "\\\\" : $0 == "\"" ? "\\\"" : String($0) }.joined() }

    func quote(_ text: String) -> String { "\"" + escape(text) + "\"" }

    // The label length in UTF-16 code units, as the C# port counts chars (labels are ASCII).
    func aligned(_ label: String) -> String { label + ":" + String(repeating: "\t", count: max(1, (20 - label.utf16.count - 1 + 3) / 4)) }

    func blank() { if !output.isEmpty && !output.hasSuffix("\n\n") { output += "\n" } }

    func region(_ name: String, segment: String) {
        blank()
        output += separator + "\n.region " + quote(name) + "\n\n.segment " + segment + "\n\n"
    }

    func endRegion(_ name: String) {
        blank()
        output += ".region-end " + quote(name) + "\n" + separator + "\n"
    }

    func normalizeLines(_ text: String) -> String {
        var result = ""
        var carriage = false
        for scalar in text.unicodeScalars {
            if scalar == "\n" && carriage {
                carriage = false
                continue
            }
            carriage = scalar == "\r"
            result.unicodeScalars.append(carriage ? "\n" : scalar)
        }
        return result
    }
}
