// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Syntax) import GameEventScriptSyntax

// A checked build file (specs/Build.md): the typed model that the generated GesBuild code reads, the document's node
// tree that gives every value its position, and the steps, sets and targets with their references. Validation reports what
// the schema cannot state: names shared by steps and targets, the fields each step kind needs, references, cycles and
// overlapping outputs.
final class BuildFile {
    struct Diagnostic {
        let offset: Int
        let code: String
        let message: String
    }

    // A file-list entry: a pattern, whether it may match nothing, and its position.
    struct Input: Equatable {
        let pattern: String
        let optional: Bool
        let offset: Int
    }

    // A file or folder a step writes, normalized, with its position.
    struct Output {
        let path: String
        let folder: Bool
        let offset: Int
    }

    // A dependency on another step, at the reference or input that states it.
    struct Edge {
        let step: Int
        let offset: Int
    }

    // A value of the document's tree with the offset where it starts; both absent for a value that is not written.
    struct Located {
        let node: GesDocumentNode?
        let offset: Int?

        static let none = Located(node: nil, offset: nil)
    }

    final class Step {
        let index: Int
        // The head word: generate, layout, hash, schemas, documents, scripts, compile, export, run or copy.
        let kind: String
        let name: String
        let offset: Int
        let model: Build.GesBuild_Step
        let node: Located
        // The fields every step kind takes: after and systems.
        let common: any Build.GesBuild_StepCommon
        var systems: [String]?
        var set: String?
        var setOffset = 0
        var files: [Input] = []
        var exclude: [String] = []
        var filesOffset = 0
        var outputs: [Output] = []
        var dependencies: [Edge] = []

        init(index: Int, kind: String, name: String, offset: Int, model: Build.GesBuild_Step, node: Located, common: any Build.GesBuild_StepCommon) {
            self.index = index
            self.kind = kind
            self.name = name
            self.offset = offset
            self.model = model
            self.node = node
            self.common = common
        }

        // `kind name`, as step lines name a step.
        var title: String { kind + " " + name }

        // Whether the step runs on this system.
        var runsHere: Bool { systems.map { $0.contains(BuildFile.system) } ?? true }

        // Whether the CLI runs the step in process; run and copy steps follow later.
        var isCliStep: Bool { kind != "run" && kind != "copy" }
    }

    final class Set {
        let name: String
        let offset: Int
        var files: [Input] = []
        var with: [(name: String, offset: Int)] = []
        // The entries of `parameters`: the name, the literal as written (nil when the value is no number) and its position.
        var parameters: [(name: String, literal: String?, kind: String, offset: Int)] = []

        init(name: String, offset: Int) {
            self.name = name
            self.offset = offset
        }
    }

    final class Target {
        let name: String
        let offset: Int
        var members: [(name: String, offset: Int)] = []
        var includes: [(name: String, offset: Int)] = []

        init(name: String, offset: Int) {
            self.name = name
            self.offset = offset
        }
    }

    // The system this CLI runs on, as `systems` names it.
    static var system: String {
        #if os(macOS)
            return "macos"
        #elseif os(Windows)
            return "windows"
        #else
            return "linux"
        #endif
    }

    let bytes: [UInt8]
    let model: Build.GesBuild
    let root: Located
    var steps: [Step] = []
    var sets: [Set] = []
    var targets: [Target] = []
    var diagnostics: [Diagnostic] = []

    private init(text: String, model: Build.GesBuild, root: GesDocumentNode?) {
        bytes = Array(text.utf8)
        self.model = model
        self.root = Located(node: root, offset: 0)
    }

    // Reads a checked build file; the document check has passed, so reading the model and the tree succeeds.
    static func read(_ text: String) throws -> BuildFile {
        let model = try Build.GesBuild(document: text)
        let file = BuildFile(text: text, model: model, root: GesDocumentReader.read(text, names: true).root)
        file.collect()
        file.validate()
        return file
    }

    // The 1-based line and column of an offset of the text.
    func location(_ offset: Int) -> (line: Int, column: Int) { GesDocumentSyntax.location(bytes, offset) }

    func findStep(_ name: String) -> Step? { steps.first { BuildGlob.same($0.name, name) } }

    func findSet(_ name: String) -> Set? { sets.first { BuildGlob.same($0.name, name) } }

    func findTarget(_ name: String) -> Target? { targets.first { BuildGlob.same($0.name, name) } }

    private func collect() {
        let setList = Self.field(root, "sets")
        for (index, model) in (self.model.sets ?? []).enumerated() {
            let node = Self.item(setList, index)
            let set = Set(name: model.name, offset: Self.start(Self.field(node, "name"), node))
            Self.addInputs(&set.files, model.files, Self.field(node, "files"), node)
            let with = Self.field(node, "with")
            for (item, name) in (model.with ?? []).enumerated() { set.with.append((name, Self.start(Self.item(with, item), node))) }
            if case .map(let keys, let values, _, let offsets, _) = Self.field(node, "parameters").node {
                for (item, key) in keys.enumerated() {
                    var literal: String?
                    if case .number = values[item] { literal = literalText(offsets[item]) }
                    set.parameters.append((key, literal, Self.kindName(values[item]), offsets[item]))
                }
            }
            sets.append(set)
        }

        let stepList = Self.field(root, "steps")
        for (index, model) in self.model.steps.enumerated() {
            let node = Self.item(stepList, index)
            let (kind, name, common): (String, String, any Build.GesBuild_StepCommon) =
                switch model {
                case .gesBuild_Generate(let value): ("generate", value.name, value)
                case .gesBuild_Layout(let value): ("layout", value.name, value)
                case .gesBuild_Hash(let value): ("hash", value.name, value)
                case .gesBuild_Schemas(let value): ("schemas", value.name, value)
                case .gesBuild_Documents(let value): ("documents", value.name, value)
                case .gesBuild_Scripts(let value): ("scripts", value.name, value)
                case .gesBuild_Compile(let value): ("compile", value.name, value)
                case .gesBuild_Export(let value): ("export", value.name, value)
                case .gesBuild_Run(let value): ("run", value.name, value)
                case .gesBuild_Copy(let value): ("copy", value.name, value)
                }
            let step = Step(index: index, kind: kind, name: name, offset: node.offset ?? 0, model: model, node: node, common: common)
            step.systems = common.systems?.map { system in
                switch system {
                case .macos: "macos"
                case .linux: "linux"
                case .windows: "windows"
                }
            }

            func setOf(_ set: String?) {
                step.set = set
                step.setOffset = Self.start(Self.field(node, "set"), node)
            }

            func filesOf(_ files: any Build.GesBuild_Files) {
                let list = Self.field(node, "files")
                step.filesOffset = Self.start(list, node)
                Self.addInputs(&step.files, files.files, list, node)
                step.exclude.append(contentsOf: files.exclude ?? [])
            }

            func output(_ path: String?, _ field: String, folder: Bool = false) {
                if let path { step.outputs.append(Output(path: BuildGlob.normalize(path), folder: folder, offset: Self.start(Self.field(node, field), node))) }
            }

            switch model {
            case .gesBuild_Generate(let value):
                setOf(value.set)
                output(value.output, "output")
                output(value.folder, "folder", folder: true)
            case .gesBuild_Layout(let value):
                setOf(value.set)
                output(value.output, "output")
            case .gesBuild_Hash(let value):
                setOf(value.set)
                output(value.output, "output")
            case .gesBuild_Schemas(let value):
                setOf(value.set)
            case .gesBuild_Documents(let value):
                setOf(value.set)
                filesOf(value)
            case .gesBuild_Scripts(let value):
                setOf(value.set)
                filesOf(value)
            case .gesBuild_Compile(let value):
                setOf(value.set)
                filesOf(value)
                output(value.output, "output")
                output(value.folder, "folder", folder: true)
            case .gesBuild_Export(let value):
                setOf(value.set)
                filesOf(value)
                output(value.output, "output")
            case .gesBuild_Run, .gesBuild_Copy:
                break
            }
            steps.append(step)
        }

        let targetList = Self.field(root, "targets")
        for (index, model) in (self.model.targets ?? []).enumerated() {
            let node = Self.item(targetList, index)
            let target = Target(name: model.name, offset: Self.start(Self.field(node, "name"), node))
            let members = Self.field(node, "members")
            for (item, name) in (model.members ?? []).enumerated() { target.members.append((name, Self.start(Self.item(members, item), node))) }
            let includes = Self.field(node, "includes")
            for (item, name) in (model.includes ?? []).enumerated() { target.includes.append((name, Self.start(Self.item(includes, item), node))) }
            targets.append(target)
        }
    }

    private static func addInputs(_ inputs: inout [Input], _ models: [Build.GesBuild_Input]?, _ list: Located, _ owner: Located) {
        for (index, model) in (models ?? []).enumerated() {
            let offset = start(item(list, index), owner)
            switch model {
            case .text(let pattern): inputs.append(Input(pattern: pattern, optional: false, offset: offset))
            case .gesBuild_Optional(let optional): inputs.append(Input(pattern: optional.optional, optional: true, offset: offset))
            }
        }
    }

    // The literal of a number as written: from its start to the next separator, space or comment.
    private func literalText(_ start: Int) -> String {
        var end = start
        while end < bytes.count {
            let byte = bytes[end]
            if [UInt8(ascii: ","), UInt8(ascii: "]"), UInt8(ascii: "}"), UInt8(ascii: ")"), UInt8(ascii: " "), UInt8(ascii: "\t"), 13, 10].contains(byte) { break }
            if byte == UInt8(ascii: "/") && end + 1 < bytes.count && bytes[end + 1] == UInt8(ascii: "/") { break }
            end += 1
        }
        return String(decoding: bytes[start..<end], as: UTF8.self)
    }

    // What a parameter value is when it is no number, for build.parameterType.
    private static func kindName(_ node: GesDocumentNode) -> String {
        switch node {
        case .text: "a Text"
        case .boolean: "a Boolean"
        case .tag: "a Tag"
        case .list: "a List"
        case .map: "a Map"
        case .nothing: "nothing"
        default: "no number"
        }
    }

    // A field of a record entry, written as a Map or a block: its key value is the block's positional value and its body
    // field the block body.
    static func field(_ located: Located, _ name: String) -> Located {
        switch located.node {
        case .map(let keys, let values, _, let offsets, _):
            guard let index = keys.firstIndex(where: { BuildGlob.same($0, name) }) else { return .none }
            return Located(node: values[index], offset: offsets[index])
        case .block(let block):
            if let index = block.labels.firstIndex(where: { BuildGlob.same($0, name) }) { return Located(node: block.values[index], offset: block.valueOffsets[index]) }
            if name == "name" { return block.positional.map { Located(node: $0, offset: block.positionalOffset) } ?? .none }
            if name == "members" || name == "processes" { return block.body.map { Located(node: $0, offset: block.open) } ?? .none }
            return .none
        default:
            return .none
        }
    }

    static func item(_ located: Located, _ index: Int) -> Located {
        guard case .list(let items, let offsets) = located.node, index < items.count else { return .none }
        return Located(node: items[index], offset: offsets[index])
    }

    // The position of a value, or of its entry when the value is not written.
    static func start(_ located: Located, _ owner: Located) -> Int { located.offset ?? owner.offset ?? 0 }

    private func error(_ offset: Int, _ code: String, _ message: String) { diagnostics.append(Diagnostic(offset: offset, code: code, message: message)) }

    private func validate() {
        for target in targets {
            if let step = findStep(target.name) {
                error(target.offset, "build.duplicateName", "'\(target.name)' names the step \(step.title) and a target; steps and targets share one name space.")
            }
        }
        let variables = Self.field(root, "variables")
        for (index, variable) in (model.variables ?? []).enumerated() where ["system", "architecture", "exe", "root"].contains(variable.name) {
            error(Self.start(Self.field(Self.item(variables, index), "name"), Self.item(variables, index)), "build.duplicateName", "'\(variable.name)' is a built-in variable.")
        }
        validateLaunches()
        for step in steps { validateStep(step) }
        addImplicitEdges()
        findCycles()
        findSetCycles()
        findTargetCycles()
        findOutputConflicts()
    }

    private func validateLaunches() {
        let list = Self.field(root, "launches")
        for (index, launch) in (model.launches ?? []).enumerated() {
            let node = Self.item(list, index)
            let parameters = Self.field(node, "parameters")
            var seen: [String] = []
            for (item, parameter) in (launch.parameters ?? []).enumerated() {
                let entry = Self.item(parameters, item)
                let offset = Self.start(Self.field(entry, "name"), entry)
                if ["no-build", "watch", "help"].contains(parameter.name) {
                    error(offset, "build.duplicateName", "'\(parameter.name)' is an option of ges launch.")
                } else if seen.contains(where: { BuildGlob.same($0, parameter.name) }) {
                    error(offset, "build.duplicateName", "The launch \(launch.name) declares the parameter '\(parameter.name)' twice.")
                } else {
                    seen.append(parameter.name)
                }
            }
            let processes = Self.field(node, "processes")
            seen.removeAll()
            for (item, process) in launch.processes.enumerated() {
                if seen.contains(where: { BuildGlob.same($0, process.name) }) {
                    let entry = Self.item(processes, item)
                    error(Self.start(Self.field(entry, "name"), entry), "build.duplicateName", "The launch \(launch.name) declares the process '\(process.name)' twice.")
                } else {
                    seen.append(process.name)
                }
            }
        }
    }

    private func validateStep(_ step: Step) {
        let node = step.node
        let after = Self.field(node, "after")
        for (index, name) in (step.common.after ?? []).enumerated() { depend(step, name, Self.start(Self.item(after, index), node)) }
        switch step.model {
        case .gesBuild_Generate(let generate):
            validateGenerate(step, generate)
        case .gesBuild_Layout(let layout):
            selection(step, layout)
        case .gesBuild_Compile(let compile):
            if compile.together && compile.output == nil {
                error(step.offset, "build.invalidStep", "\(step.title) compiles one Program with together; give output.")
            } else if compile.together && compile.folder != nil {
                error(Self.start(Self.field(node, "folder"), node), "build.invalidStep", "\(step.title) compiles one Program with together into output, not into a folder.")
            } else if !compile.together && compile.folder == nil {
                error(step.offset, "build.invalidStep", "\(step.title) compiles one Program per file; give folder, or together with output.")
            } else if !compile.together && compile.output != nil {
                error(Self.start(Self.field(node, "output"), node), "build.invalidStep", "\(step.title) compiles one Program per file into folder; output needs together.")
            }
        default:
            break
        }
    }

    private func validateGenerate(_ step: Step, _ generate: Build.GesBuild_Generate) {
        let node = step.node
        selection(step, generate)
        let model = generate.model != nil
        if generate.output == nil && generate.folder == nil {
            error(step.offset, "build.invalidStep", "\(step.title) writes nowhere; give output or folder.")
        } else if generate.output != nil && generate.folder != nil {
            error(later(node, "output", "folder"), "build.invalidStep", "\(step.title) gives both output and folder; give one of them.")
        }
        if generate.split != nil && generate.output != nil { error(Self.start(Self.field(node, "split"), node), "build.invalidStep", "\(step.title): split divides the files of a folder, not output.") }
        for (field, given) in [("documents", generate.documents == true), ("stores", generate.stores == true), ("bindings", generate.bindings == true), ("useModels", generate.useModels != nil)]
        where given && !model {
            error(Self.start(Self.field(node, field), node), "build.invalidStep", "\(step.title): \(field) concerns model code and needs model.")
        }
        for (field, given) in [("checkedExclusivity", generate.checkedExclusivity == true), ("models", generate.models != nil)] where given && model {
            error(Self.start(Self.field(node, field), node), "build.invalidStep", "\(step.title): \(field) concerns wire code, not model.")
        }
        for (field, given) in [("extendNamespace", generate.extendNamespace != nil), ("imports", generate.imports != nil)] where given && generate.language != .swift {
            error(Self.start(Self.field(node, field), node), "build.invalidStep", "\(step.title): \(field) concerns Swift.")
        }
        if generate.schemaSet != nil && generate.useSchemas != nil {
            error(later(node, "schemaSet", "useSchemas"), "build.invalidStep", "\(step.title) gives both schemaSet and useSchemas; give one of them.")
        }
        if let useSchemas = generate.useSchemas, let other = findStep(useSchemas) {
            let offset = Self.start(Self.field(node, "useSchemas"), node)
            if case .gesBuild_Generate(let schemas) = other.model {
                if schemas.schemaSet == nil {
                    error(offset, "build.invalidReference", "useSchemas names \(other.title), which declares no schemaSet.")
                } else if schemas.language != generate.language {
                    error(offset, "build.invalidReference", "useSchemas names \(other.title), which generates \(Self.language(schemas.language)), not \(Self.language(generate.language)).")
                }
            } else {
                error(offset, "build.invalidReference", "useSchemas names \(other.title), which is no generate step.")
            }
            depend(step, useSchemas, offset)
        }
        let useModels = Self.field(node, "useModels")
        for (index, name) in (generate.useModels ?? []).enumerated() {
            guard let other = findStep(name) else { continue }
            let offset = Self.start(Self.item(useModels, index), node)
            if index == 1 {
                error(offset, "build.invalidStep", "\(step.title): useModels names more than one step; schema generate uses the models of one model generation.")
            }
            if case .gesBuild_Generate(let models) = other.model {
                if models.model == nil {
                    error(offset, "build.invalidReference", "useModels names \(other.title), which generates no model code.")
                } else if models.language != generate.language {
                    error(offset, "build.invalidReference", "useModels names \(other.title), which generates \(Self.language(models.language)), not \(Self.language(generate.language)).")
                }
            } else {
                error(offset, "build.invalidReference", "useModels names \(other.title), which is no generate step.")
            }
            depend(step, other.name, offset)
        }
    }

    static func language(_ language: Build.GesBuild_Language) -> String {
        switch language {
        case .csharp: "csharp"
        case .swift: "swift"
        case .typescript: "typescript"
        }
    }

    // Exactly one of roots, allRoots, wire and model.
    private func selection(_ step: Step, _ selection: any Build.GesBuild_RootSelection) {
        var given: [(field: String, offset: Int)] = []
        if selection.roots != nil { given.append(("roots", Self.start(Self.field(step.node, "roots"), step.node))) }
        if selection.allRoots == true { given.append(("allRoots", Self.start(Self.field(step.node, "allRoots"), step.node))) }
        if selection.wire != nil { given.append(("wire", Self.start(Self.field(step.node, "wire"), step.node))) }
        if selection.model != nil { given.append(("model", Self.start(Self.field(step.node, "model"), step.node))) }
        given.sort { $0.offset < $1.offset }
        if given.isEmpty {
            error(step.offset, "build.invalidStep", "\(step.title) selects no roots; give one of roots, allRoots, wire and model.")
        } else if given.count > 1 {
            error(given[1].offset, "build.invalidStep", "\(step.title) gives both \(given[0].field) and \(given[1].field); give one of roots, allRoots, wire and model.")
        }
    }

    // The position of the later of two given fields.
    private func later(_ node: Located, _ first: String, _ second: String) -> Int { max(Self.start(Self.field(node, first), node), Self.start(Self.field(node, second), node)) }

    private func depend(_ step: Step, _ name: String, _ offset: Int) {
        if let other = findStep(name) { step.dependencies.append(Edge(step: other.index, offset: offset)) }
    }

    // A step depends on every other step that writes a file one of its inputs matches: a source of its set or of a set that
    // set builds on, or an entry of its files.
    private func addImplicitEdges() {
        for step in steps {
            var inputs: [Input] = []
            if let set = step.set { inputs.append(contentsOf: setInputs(set)) }
            inputs.append(contentsOf: step.files)
            for other in steps where other !== step && !step.dependencies.contains(where: { $0.step == other.index }) {
                for input in inputs {
                    let pattern = BuildGlob.normalize(input.pattern)
                    guard other.outputs.contains(where: { $0.folder ? BuildGlob.matchesBelow(pattern, $0.path) : BuildGlob.matches(pattern, $0.path) }) else { continue }
                    step.dependencies.append(Edge(step: other.index, offset: input.offset))
                    break
                }
            }
        }
    }

    // The sources of a set: those of the sets it builds on, first, then its own, each entry once.
    func setInputs(_ name: String) -> [Input] {
        var inputs: [Input] = []
        var visiting: [String] = []

        func visit(_ current: String) {
            guard let set = findSet(current), !visiting.contains(where: { BuildGlob.same($0, current) }) else { return }
            visiting.append(current)
            for (with, _) in set.with { visit(with) }
            for input in set.files where !inputs.contains(where: { BuildGlob.same($0.pattern, input.pattern) }) { inputs.append(input) }
        }

        visit(name)
        return inputs
    }

    // Reports each reference that closes a cycle of step dependencies: the back edges of a depth-first search in file order.
    private func findCycles() {
        var state = Array(repeating: 0, count: steps.count)
        var stack: [Int] = []

        func visit(_ index: Int) {
            if state[index] != 0 { return }
            state[index] = 1
            stack.append(index)
            for edge in steps[index].dependencies {
                if state[edge.step] == 1 {
                    let names = stack[stack.firstIndex(of: edge.step)!...].map { steps[$0].name }
                    error(edge.offset, "build.cycle", names.count == 1 ? "The step \(names[0]) depends on itself." : "The steps \(Self.join(names + [names[0]])) depend on each other.")
                } else {
                    visit(edge.step)
                }
            }
            stack.removeLast()
            state[index] = 2
        }

        for step in steps { visit(step.index) }
    }

    private func findSetCycles() {
        var state: [String: Int] = [:]
        var stack: [String] = []

        func visit(_ set: Set) {
            if state[set.name] != nil { return }
            state[set.name] = 1
            stack.append(set.name)
            for (name, offset) in set.with {
                if state[name] == 1 {
                    let names = Array(stack[stack.firstIndex(of: name)!...])
                    error(offset, "build.cycle", names.count == 1 ? "The set \(name) builds on itself." : "The sets \(Self.join(names + [name])) build on each other.")
                } else if let other = findSet(name) {
                    visit(other)
                }
            }
            stack.removeLast()
            state[set.name] = 2
        }

        for set in sets { visit(set) }
    }

    private func findTargetCycles() {
        var state: [String: Int] = [:]
        var stack: [String] = []

        func visit(_ target: Target) {
            if state[target.name] != nil { return }
            state[target.name] = 1
            stack.append(target.name)
            for (name, offset) in target.includes {
                if state[name] == 1 {
                    let names = Array(stack[stack.firstIndex(of: name)!...])
                    error(offset, "build.cycle", names.count == 1 ? "The target \(name) includes itself." : "The targets \(Self.join(names + [name])) include each other.")
                } else if let other = findTarget(name) {
                    visit(other)
                }
            }
            stack.removeLast()
            state[target.name] = 2
        }

        for target in targets { visit(target) }
    }

    // Two CLI steps may not write the same file, and no step may write into a folder that another step owns.
    private func findOutputConflicts() {
        for later in steps.indices {
            for output in steps[later].outputs {
                if let message = outputConflict(later, output) { error(output.offset, "build.outputConflict", message) }
            }
        }
    }

    private func outputConflict(_ later: Int, _ output: Output) -> String? {
        for earlier in 0..<later {
            for other in steps[earlier].outputs {
                if BuildGlob.same(output.path, other.path) { return "\(steps[later].title) writes '\(output.path)', which \(steps[earlier].title) writes too." }
                if other.folder && BuildGlob.isWithin(output.path, other.path) { return "\(steps[later].title) writes '\(output.path)' into the folder of \(steps[earlier].title)." }
                if output.folder && BuildGlob.isWithin(other.path, output.path) {
                    return "The folder '\(output.path)' of \(steps[later].title) holds '\(other.path)', which \(steps[earlier].title) writes."
                }
            }
        }
        return nil
    }

    // Names joined as `a, b and c`.
    static func join(_ names: [String]) -> String { names.count == 1 ? names[0] : names.dropLast().joined(separator: ", ") + " and " + names[names.count - 1] }
}
