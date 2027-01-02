// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Syntax) import GameEventScriptSyntax

// A checked build file (specs/Build.md): the typed model that the generated GesBuild code reads, the document's node
// tree that gives every value its position, and the steps, sets and targets with their references, their texts and paths
// with the variables they name replaced. Validation reports what the schema cannot state: names shared by steps and
// targets, unknown variables, the fields each step kind needs, references, cycles, overlapping outputs and unsafe cleans.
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

    // A file or folder a step writes, normalized, with its position. A run step only declares what its program writes: a
    // pattern counts as the folder before its first wildcard, and the declaration orders the build without owning the path.
    struct Output {
        let path: String
        let folder: Bool
        let offset: Int
        var declared = false
    }

    // A variable that names no value on this system, at the text that names it.
    struct Missing: Equatable {
        let name: String
        let offset: Int
    }

    // A text of a run step with its position.
    struct Text {
        let value: String
        let offset: Int
    }

    // Where variables take their values besides the build file: --set, the environment and build.local.gesd.
    struct VariableSources {
        let set: [String: String]
        let local: [String: String]
        let environment: (String) -> String?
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
        // The head word: generate, layout, hash, schemas, documents, scripts, compile, export, run, copy or headers.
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
        // What a scripts or compile step imports for every source and lets its sources import, or nil without the field.
        var imports: [Text]?
        var open: [Text]?
        // How a scripts or compile step judges messages, or nil without the field.
        var messages: Build.GesBuild_Messages?
        var outputs: [Output] = []
        var dependencies: [Edge] = []
        // The variables without a value that the step's texts name.
        var missing: [Missing] = []
        // The file a step writes and the folder it writes into, normalized, with variables replaced.
        var outputPath: String?
        var folderPath: String?
        // A run step: the program, its arguments, working directory (normalized, nil for the build file's) and environment.
        var program = Text(value: "", offset: 0)
        var arguments: [Text] = []
        var workingDirectory: String?
        var environment: [Text] = []
        // A run step's outputs as written, normalized, for its key.
        var outputPatterns: [String] = []
        // A copy step: the directory below which each file keeps its path (normalized), or nil for its pattern's.
        var base: String?
        // A headers step: the lines that each file holds.
        var lines: [Text] = []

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
    }

    final class Set {
        let name: String
        let offset: Int
        var files: [Input] = []
        var with: [(name: String, offset: Int)] = []
        // The entries of `parameters`: the name, the literal as written (nil when the value is no number) and its position.
        var parameters: [(name: String, literal: String?, kind: String, offset: Int)] = []
        // The variables without a value that the patterns of its files name.
        var missing: [Missing] = []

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

    // A launch (specs/Build.md#launches): its parameters and processes, whose texts `ges launch` expands with the parameter
    // values it is given.
    final class Launch {
        let name: String
        let offset: Int
        let model: Build.GesBuild_Launch
        var parameters: [LaunchParameter] = []
        var processes: [Process] = []

        init(name: String, offset: Int, model: Build.GesBuild_Launch) {
            self.name = name
            self.offset = offset
            self.model = model
        }
    }

    // A parameter or flag of a launch with the positions of its texts, which name variables only.
    struct LaunchParameter {
        let name: String
        let flag: Bool
        let `default`: Text?
        let value: Text?
    }

    // A process of a launch: its texts as written with their positions, and on which systems it runs.
    final class Process {
        let name: String
        let model: Build.GesBuild_Process
        let systems: [String]?
        let program: Text
        let arguments: [Text]
        let directory: Text?
        let environment: [Text]

        init(name: String, model: Build.GesBuild_Process, systems: [String]?, program: Text, arguments: [Text], directory: Text?, environment: [Text]) {
            self.name = name
            self.model = model
            self.systems = systems
            self.program = program
            self.arguments = arguments
            self.directory = directory
            self.environment = environment
        }

        var title: String { "process " + name }

        var runsHere: Bool { systems.map { $0.contains(BuildFile.system) } ?? true }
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

    // The architecture of this process in the spelling of .NET runtime identifiers: arm64 or x64.
    static var architecture: String {
        #if arch(arm64)
            return "arm64"
        #elseif arch(x86_64)
            return "x64"
        #elseif arch(arm)
            return "arm"
        #else
            return "x86"
        #endif
    }

    // The names of the built-in variables, which no declaration may take.
    static let builtinVariables = ["system", "architecture", "exe", "root"]

    // The options of `ges launch`, which no launch parameter may take as its name.
    static let launchOptions = ["no-build", "watch", "help", "set", "plan", "force"]

    let bytes: [UInt8]
    let model: Build.GesBuild
    let root: Located
    // The absolute directory of the build file.
    let directory: String
    var steps: [Step] = []
    var sets: [Set] = []
    var targets: [Target] = []
    var launches: [Launch] = []
    var diagnostics: [Diagnostic] = []
    // The value of each variable: the built-in ones and the declared ones that have a value here.
    private var values: [String: String] = [:]

    private init(text: String, model: Build.GesBuild, root: GesDocumentNode?, directory: String) {
        bytes = Array(text.utf8)
        self.model = model
        self.root = Located(node: root, offset: 0)
        self.directory = directory
    }

    // Reads a checked build file in its directory; the document check has passed, so reading the model and the tree succeeds.
    static func read(_ text: String, directory: String, sources: VariableSources) throws -> BuildFile {
        let model = try Build.GesBuild(document: text)
        let file = BuildFile(text: text, model: model, root: GesDocumentReader.read(text, names: true).root, directory: directory)
        file.bind(sources)
        file.collect()
        file.validate()
        return file
    }

    func findVariable(_ name: String) -> Build.GesBuild_Variable? { model.variables?.first { BuildGlob.same($0.name, name) } }

    // The value of each variable, the first found: --set, the environment variable it names (a blank one counts as unset),
    // build.local.gesd, its value for this system, its default. Built-in ones cannot be set.
    private func bind(_ sources: VariableSources) {
        values["system"] = Self.system
        values["architecture"] = Self.architecture
        values["exe"] = Self.system == "windows" ? ".exe" : ""
        values["root"] = directory
        for variable in model.variables ?? [] where !Self.builtinVariables.contains(variable.name) {
            let forSystem =
                switch Self.system {
                case "macos": variable.macos
                case "windows": variable.windows
                default: variable.linux
                }
            var value = sources.set[variable.name]
            if value == nil, let environment = variable.environment, let fromEnvironment = sources.environment(environment),
                !fromEnvironment.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            {
                value = fromEnvironment
            }
            if let found = value ?? sources.local[variable.name] ?? forSystem ?? variable.default { values[variable.name] = found }
        }
    }

    // A text with each `{name}` replaced by the variable's value and `{{` and `}}` by one brace. An unknown name is
    // build.unknownVariable at the text; a known one without a value stays as written and is added to missing. Launch texts
    // also know the launch's parameters: a parameter with a value is replaced by it, one without (validation) stays.
    private func expand(_ text: String, _ offset: Int, _ missing: inout [Missing], _ parameters: [String: String?]? = nil) -> String {
        let units = Array(text.utf16)
        guard units.contains(where: { $0 == 0x7B || $0 == 0x7D }) else { return text }
        var result: [UInt16] = []
        var index = 0
        while index < units.count {
            let unit = units[index]
            if (unit == 0x7B || unit == 0x7D) && index + 1 < units.count && units[index + 1] == unit {
                result.append(unit)
                index += 2
                continue
            }
            let close = unit == 0x7B ? units[(index + 1)...].firstIndex(of: 0x7D) : nil
            guard let close, Self.isVariableName(units[(index + 1)..<close]) else {
                result.append(unit)
                index += 1
                continue
            }
            let name = String(decoding: units[(index + 1)..<close], as: UTF16.self)
            if let value = values[name] {
                result.append(contentsOf: value.utf16)
            } else if let parameter = parameters?[name] {
                if let parameter { result.append(contentsOf: parameter.utf16) } else { result.append(contentsOf: units[index...close]) }
            } else {
                result.append(contentsOf: units[index...close])
                if findVariable(name) == nil {
                    error(offset, "build.unknownVariable", "'\(name)' names no variable; declare it under variables.")
                } else if !missing.contains(Missing(name: name, offset: offset)) {
                    missing.append(Missing(name: name, offset: offset))
                }
            }
            index = close + 1
        }
        return String(decoding: result, as: UTF16.self)
    }

    // Whether a text between braces is a variable name: letters, digits, `_` and `-`.
    private static func isVariableName(_ name: ArraySlice<UInt16>) -> Bool {
        !name.isEmpty
            && name.allSatisfy { unit in
                (0x30...0x39).contains(unit) || (0x41...0x5A).contains(unit) || (0x61...0x7A).contains(unit) || unit == 0x5F || unit == 0x2D
            }
    }

    // The texts of a list with their positions and variables replaced.
    private func texts(_ values: [String]?, _ list: Located, _ owner: Located, _ missing: inout [Missing]) -> [Text] {
        var texts: [Text] = []
        for (index, value) in (values ?? []).enumerated() {
            let offset = Self.start(Self.item(list, index), owner)
            texts.append(Text(value: expand(value, offset, &missing), offset: offset))
        }
        return texts
    }

    // The texts of a list as written, with their positions.
    private static func written(_ values: [String]?, _ list: Located, _ owner: Located) -> [Text] {
        (values ?? []).enumerated().map { Text(value: $0.element, offset: start(item(list, $0.offset), owner)) }
    }

    // A text of a launch with the variables and the given parameter values replaced; variables without a value are added to
    // missing. A parameter text (nil parameters) names variables only.
    func expandLaunch(_ text: Text, _ parameters: [String: String?]?, _ missing: inout [Missing]) -> String { expand(text.value, text.offset, &missing, parameters) }

    // The 1-based line and column of an offset of the text.
    func location(_ offset: Int) -> (line: Int, column: Int) { GesDocumentSyntax.location(bytes, offset) }

    func findStep(_ name: String) -> Step? { steps.first { BuildGlob.same($0.name, name) } }

    func findSet(_ name: String) -> Set? { sets.first { BuildGlob.same($0.name, name) } }

    func findTarget(_ name: String) -> Target? { targets.first { BuildGlob.same($0.name, name) } }

    func findLaunch(_ name: String) -> Launch? { launches.first { BuildGlob.same($0.name, name) } }

    private func collect() {
        let setList = Self.field(root, "sets")
        for (index, model) in (self.model.sets ?? []).enumerated() {
            let node = Self.item(setList, index)
            let set = Set(name: model.name, offset: Self.start(Self.field(node, "name"), node))
            set.files = inputs(model.files, Self.field(node, "files"), node, &set.missing)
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
                case .gesBuild_Headers(let value): ("headers", value.name, value)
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

            func importsOf(_ value: any Build.GesBuild_Imports) {
                if let imports = value.imports { step.imports = texts(imports, Self.field(node, "imports"), node, &step.missing) }
                step.messages = value.messages
                if let open = value.open { step.open = texts(open, Self.field(node, "open"), node, &step.missing) }
            }

            func filesOf(_ files: any Build.GesBuild_Files) {
                let list = Self.field(node, "files")
                step.filesOffset = Self.start(list, node)
                step.files = inputs(files.files, list, node, &step.missing)
                step.exclude = texts(files.exclude, Self.field(node, "exclude"), node, &step.missing).map(\.value)
            }

            func output(_ path: String?, _ field: String, folder: Bool = false) {
                guard let path else { return }
                let offset = Self.start(Self.field(node, field), node)
                let normalized = BuildGlob.normalize(expand(path, offset, &step.missing))
                if folder { step.folderPath = normalized } else { step.outputPath = normalized }
                step.outputs.append(Output(path: normalized, folder: folder, offset: offset))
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
                importsOf(value)
                filesOf(value)
            case .gesBuild_Compile(let value):
                setOf(value.set)
                importsOf(value)
                filesOf(value)
                output(value.output, "output")
                output(value.folder, "folder", folder: true)
            case .gesBuild_Export(let value):
                setOf(value.set)
                filesOf(value)
                output(value.output, "output")
            case .gesBuild_Run(let value):
                let programOffset = Self.start(Self.field(node, "program"), node)
                step.program = Text(value: expand(value.program, programOffset, &step.missing), offset: programOffset)
                step.arguments = texts(value.arguments, Self.field(node, "arguments"), node, &step.missing)
                step.environment = texts(value.environment, Self.field(node, "environment"), node, &step.missing)
                if let directory = value.directory {
                    step.workingDirectory = BuildGlob.normalize(expand(directory, Self.start(Self.field(node, "directory"), node), &step.missing))
                }
                step.filesOffset = Self.start(Self.field(node, "inputs"), node)
                step.files = inputs(value.inputs, Self.field(node, "inputs"), node, &step.missing)
                for output in texts(value.outputs, Self.field(node, "outputs"), node, &step.missing) {
                    let path = BuildGlob.normalize(output.value)
                    step.outputPatterns.append(path)
                    step.outputs.append(
                        BuildGlob.hasWildcard(path)
                            ? Output(path: BuildGlob.literalBase(path), folder: true, offset: output.offset, declared: true)
                            : Output(path: path, folder: false, offset: output.offset, declared: true)
                    )
                }
            case .gesBuild_Copy(let value):
                filesOf(value)
                if let base = value.base { step.base = BuildGlob.normalize(expand(base, Self.start(Self.field(node, "base"), node), &step.missing)) }
                output(value.folder, "folder", folder: true)
            case .gesBuild_Headers(let value):
                filesOf(value)
                step.lines = texts(value.lines, Self.field(node, "lines"), node, &step.missing)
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

    private func inputs(_ models: [Build.GesBuild_Input]?, _ list: Located, _ owner: Located, _ missing: inout [Missing]) -> [Input] {
        var inputs: [Input] = []
        for (index, model) in (models ?? []).enumerated() {
            let offset = Self.start(Self.item(list, index), owner)
            switch model {
            case .text(let pattern): inputs.append(Input(pattern: expand(pattern, offset, &missing), optional: false, offset: offset))
            case .gesBuild_Optional(let optional): inputs.append(Input(pattern: expand(optional.optional, offset, &missing), optional: true, offset: offset))
            }
        }
        return inputs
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
        for (index, variable) in (model.variables ?? []).enumerated() where Self.builtinVariables.contains(variable.name) {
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

    // Collects the launches and reports what their schema cannot state: parameters named like an option of `ges launch` or a
    // variable, or declared twice; a flag without the value it inserts, a flag with a default, a parameter with a value;
    // processes declared twice or more than one taking the rest; unknown names in their texts and environment entries not
    // written NAME=value. Parameter texts name variables only, process texts also the launch's parameters.
    private func validateLaunches() {
        let list = Self.field(root, "launches")
        for (index, model) in (self.model.launches ?? []).enumerated() {
            let node = Self.item(list, index)
            let launch = Launch(name: model.name, offset: Self.start(Self.field(node, "name"), node), model: model)
            let parameters = Self.field(node, "parameters")
            var names: [String: String?] = [:]
            var ignored: [Missing] = []
            for (item, parameter) in (model.parameters ?? []).enumerated() {
                let entry = Self.item(parameters, item)
                let offset = Self.start(Self.field(entry, "name"), entry)
                let name = parameter.name
                if Self.launchOptions.contains(name) {
                    error(offset, "build.duplicateName", "'\(name)' is an option of ges launch.")
                } else if Self.builtinVariables.contains(name) || findVariable(name) != nil {
                    error(offset, "build.duplicateName", "'\(name)' names a variable; a parameter of the launch \(model.name) takes a name of its own.")
                } else if names.keys.contains(where: { BuildGlob.same($0, name) }) {
                    error(offset, "build.duplicateName", "The launch \(model.name) declares the parameter '\(name)' twice.")
                } else {
                    names[name] = .some(nil)
                }
                let flag = parameter.kind == .flag
                if flag && parameter.default != nil {
                    error(Self.start(Self.field(entry, "default"), entry), "build.invalidStep", "The flag \(name) of the launch \(model.name) takes a value, not a default.")
                } else if flag && parameter.value == nil {
                    error(offset, "build.invalidStep", "The flag \(name) of the launch \(model.name) gives no value; give the text it inserts.")
                } else if !flag && parameter.value != nil {
                    error(
                        Self.start(Self.field(entry, "value"), entry),
                        "build.invalidStep",
                        "The parameter \(name) of the launch \(model.name) takes a default, not a value; a flag inserts a value."
                    )
                }
                let defaultText = parameter.default.map { Text(value: $0, offset: Self.start(Self.field(entry, "default"), entry)) }
                let valueText = parameter.value.map { Text(value: $0, offset: Self.start(Self.field(entry, "value"), entry)) }
                for text in [defaultText, valueText] { if let text { _ = expand(text.value, text.offset, &ignored) } }
                launch.parameters.append(LaunchParameter(name: name, flag: flag, default: defaultText, value: valueText))
            }
            let processes = Self.field(node, "processes")
            var seen: [String] = []
            var rest: String?
            for (item, process) in model.processes.enumerated() {
                let entry = Self.item(processes, item)
                if seen.contains(where: { BuildGlob.same($0, process.name) }) {
                    error(Self.start(Self.field(entry, "name"), entry), "build.duplicateName", "The launch \(model.name) declares the process '\(process.name)' twice.")
                } else {
                    seen.append(process.name)
                }
                if process.rest, let rest {
                    error(
                        Self.start(Self.field(entry, "rest"), entry),
                        "build.invalidStep",
                        "The launch \(model.name) gives the rest of the command line to \(rest) and \(process.name); mark one process."
                    )
                } else if process.rest {
                    rest = process.name
                }
                let program = Text(value: process.program, offset: Self.start(Self.field(entry, "program"), entry))
                let directory = process.directory.map { Text(value: $0, offset: Self.start(Self.field(entry, "directory"), entry)) }
                let arguments = Self.written(process.arguments, Self.field(entry, "arguments"), entry)
                let environment = Self.written(process.environment, Self.field(entry, "environment"), entry)
                for text in [program] + (directory.map { [$0] } ?? []) + arguments { _ = expand(text.value, text.offset, &ignored, names) }
                for text in environment {
                    environmentEntry(Text(value: expand(text.value, text.offset, &ignored, names), offset: text.offset), "The process \(process.name) of the launch \(model.name)")
                }
                let systems = process.systems?.map { system in
                    switch system {
                    case .macos: "macos"
                    case .linux: "linux"
                    case .windows: "windows"
                    }
                }
                launch.processes.append(
                    Process(name: process.name, model: process, systems: systems, program: program, arguments: arguments, directory: directory, environment: environment)
                )
            }
            launches.append(launch)
        }
    }

    private func validateStep(_ step: Step) {
        let node = step.node
        let after = Self.field(node, "after")
        for (index, name) in (step.common.after ?? []).enumerated() { depend(step, name, Self.start(Self.item(after, index), node)) }
        importList(step, "imports", step.imports)
        importList(step, "open", step.open)
        switch step.model {
        case .gesBuild_Generate(let generate):
            validateGenerate(step, generate)
        case .gesBuild_Layout(let layout):
            selection(step, layout)
        case .gesBuild_Run:
            for entry in step.environment { environmentEntry(entry, step.title) }
        case .gesBuild_Copy(let copy) where copy.clean:
            let inside = BuildGlob.relative(directory, BuildGlob.join(directory, step.folderPath!))
            let offset = Self.start(Self.field(node, "folder"), node)
            if inside == "." {
                error(offset, "build.unsafeClean", "\(step.title) cleans the build file's directory itself; clean only a folder inside it.")
            } else if inside == ".." || inside.hasPrefix("../") || inside.hasPrefix("/") {
                error(offset, "build.unsafeClean", "\(step.title) cleans '\(step.folderPath!)', which is not inside the build file's directory.")
            }
        case .gesBuild_Headers(let headers):
            if step.lines.isEmpty { error(Self.start(Self.field(node, "lines"), node), "build.invalidStep", "\(step.title) looks for no lines; give those of the header.") }
            for line in step.lines {
                if line.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                    error(line.offset, "build.invalidStep", "\(step.title): a header line is blank.")
                } else if line.value.utf8.contains(where: { $0 == 10 || $0 == 13 }) {
                    error(line.offset, "build.invalidStep", "\(step.title): a header line has a line break; give each line as an entry of its own.")
                }
            }
            if step.lines.count > headers.within {
                let offset = Self.field(node, "within").offset ?? Self.start(Self.field(node, "lines"), node)
                error(offset, "build.invalidStep", "\(step.title) looks for \(step.lines.count) lines within the first \(headers.within); raise within.")
            }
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
        for (field, given) in [("documents", generate.documents == true), ("stores", generate.stores == true), ("useModels", generate.useModels != nil)]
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

    // `imports` names declarations of the step's set or of a module of GES or the CLI, `open` limits what the set opens. Their spelling is the compiler's to check, except for texts that the options
    // of the commands would not take as an import.
    private func importList(_ step: Step, _ field: String, _ entries: [Text]?) {
        guard let entries else { return }
        if step.set == nil && field == "open" { error(Self.start(Self.field(step.node, field), step.node), "build.invalidStep", "\(step.title): open limits what a set opens and needs set.") }
        for entry in entries where entry.value.hasPrefix("-") || entry.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            error(entry.offset, "build.invalidStep", "\(step.title): the \(field) entry '\(entry.value)' is no import.")
        }
    }

    // An environment entry is written NAME=value.
    private func environmentEntry(_ entry: Text, _ owner: String) {
        let separator = entry.value.firstIndex(of: "=")
        if separator == nil || separator == entry.value.startIndex {
            error(entry.offset, "build.invalidStep", "\(owner): the environment entry '\(entry.value)' is written NAME=value.")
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
    // set builds on, or an entry of its files. A headers step does not wait for what its exclude leaves out, so that a check of
    // `**/*.cs` does not build the project first.
    private func addImplicitEdges() {
        for step in steps {
            var inputs: [Input] = []
            if let set = step.set { inputs.append(contentsOf: setInputs(set)) }
            inputs.append(contentsOf: step.files)
            for other in steps where other !== step && !step.dependencies.contains(where: { $0.step == other.index }) {
                for input in inputs {
                    let pattern = BuildGlob.normalize(input.pattern)
                    let writes = other.outputs.contains { output in
                        (output.folder ? BuildGlob.matchesBelow(pattern, output.path) : BuildGlob.matches(pattern, output.path))
                            && !(step.kind == "headers" && step.exclude.contains { Self.covers($0, output) })
                    }
                    guard writes else { continue }
                    step.dependencies.append(Edge(step: other.index, offset: input.offset))
                    break
                }
            }
        }
    }

    // Whether a pattern matches a file, or everything in a folder: then it ends in `**`, which also matches no directory.
    private static func covers(_ pattern: String, _ output: Output) -> Bool {
        BuildGlob.matches(pattern, output.path) && (!output.folder || BuildGlob.segments(pattern).last == "**")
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

    // The set and the sets it builds on, those first.
    func setChain(_ name: String) -> [Set] {
        var chain: [Set] = []

        func visit(_ current: String) {
            guard let set = findSet(current), !chain.contains(where: { $0 === set }) else { return }
            for (with, _) in set.with { visit(with) }
            chain.append(set)
        }

        visit(name)
        return chain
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

    // Two steps may not write the same file, and no step may write into a folder that another step owns; copy steps may share
    // folders with each other, and what a run step declares is not checked.
    private func findOutputConflicts() {
        for later in steps.indices {
            for output in steps[later].outputs {
                if let message = outputConflict(later, output) { error(output.offset, "build.outputConflict", message) }
            }
        }
    }

    private func outputConflict(_ later: Int, _ output: Output) -> String? {
        if output.declared { return nil }
        for earlier in 0..<later {
            for other in steps[earlier].outputs where !other.declared && !(steps[earlier].kind == "copy" && steps[later].kind == "copy") {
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
