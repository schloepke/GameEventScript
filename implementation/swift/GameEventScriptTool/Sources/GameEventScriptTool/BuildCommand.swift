// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptGenerator
@_spi(Tool) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// `build`: reads and checks a build file (specs/Build.md#running-a-build), selects its targets or steps with everything
// they depend on, orders them, and runs each CLI step in process through the command it names; `--plan` prints those
// commands instead, `--check` compares what the steps would write with the files.
extension Tool {
    func build(_ arguments: [String]) throws -> Int {
        var path: String?
        var names: [String] = []
        var check = false
        var plan = false
        var keepGoing = false
        var parameters: [String] = []
        var index = 0
        while index < arguments.count {
            let argument = arguments[index]
            if argument == "--help" || argument == "-h" {
                io.line(ToolHelp.build)
                return 0
            }
            if argument == "--check" {
                check = true
            } else if argument == "--plan" {
                plan = true
            } else if argument == "--keep-going" {
                keepGoing = true
            } else if argument == "--param" {
                guard index + 1 < arguments.count else { throw ToolError.usage("Specify name=literal after --param.") }
                index += 1
                let parameter = arguments[index]
                guard let separator = parameter.firstIndex(of: "="), separator != parameter.startIndex else { throw ToolError.usage("A parameter is written [set.]name=literal.") }
                parameters.append(parameter)
            } else if argument.hasPrefix("-") {
                throw ToolError.usage("Unknown build option '\(argument)'.")
            } else if argument.hasSuffix(".gesd") {
                guard path == nil else { throw ToolError.usage("Specify one build file.") }
                path = argument
            } else if argument.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                throw ToolError.usage("Target and step names must not be empty.")
            } else if !names.contains(where: { BuildGlob.same($0, argument) }) {
                names.append(argument)
            }
            index += 1
        }
        if check && plan { throw ToolError.usage("--check runs the steps and --plan prints them; give one of them.") }

        let current = FileManager.default.currentDirectoryPath
        let fullPath = BuildGlob.absolute(path ?? "build.gesd")
        let display = BuildGlob.relative(current, fullPath)
        var isDirectory: ObjCBool = false
        guard FileManager.default.fileExists(atPath: fullPath, isDirectory: &isDirectory), !isDirectory.boolValue else {
            io.line("\(display): error build.notFound: The build file does not exist.", toError: true)
            return 1
        }
        let data = try Data(contentsOf: URL(fileURLWithPath: fullPath))
        guard let text = String(data: data, encoding: .utf8) else {
            io.line("\(display): error cli.invalidEncoding: Expected valid UTF-8.", toError: true)
            return 1
        }

        guard try checkBuildDocument(display, text) else { return 1 }
        let file = try BuildFile.read(text)
        let context = BuildContext(file: file, display: display, directory: (fullPath as NSString).deletingLastPathComponent, current: current, check: check, keepGoing: keepGoing || check, io: io)
        if context.report(file.diagnostics) { return 1 }

        let (selection, title, unknown) = Self.select(file, names)
        if let unknown {
            io.line("error build.unknownTarget: \(display) declares no target or step '\(unknown)'.", toError: true)
            return 2
        }
        var diagnostics: [BuildFile.Diagnostic] = []
        for index in selection {
            let step = file.steps[index]
            if step.runsHere && !step.isCliStep {
                diagnostics.append(
                    BuildFile.Diagnostic(offset: step.offset, code: "build.unsupported", message: "\(step.title): \(step.kind) steps are not supported yet; this version runs the CLI's own steps only.")
                )
            }
        }
        if context.report(diagnostics) { return 1 }
        let parameterResult = context.bindParameters(selection, parameters)
        if parameterResult != 0 { return parameterResult }
        return plan ? context.plan(selection) : context.build(selection, title)
    }

    // Checks the build file against the built-in schema and reports the first error as `document check` does.
    private func checkBuildDocument(_ display: String, _ text: String) throws -> Bool {
        if case .type(let name) = ToolDocumentSchemas.header(text), BuildGlob.same(name, "GesBuild") {
            return try ToolDocumentSchemas.builtin().check(display, text, .type(name), io)
        }
        do {
            _ = try Build.GesBuild(document: text)
            return true
        } catch {
            io.line("\(display)(\(error.line),\(error.column)): error \(error.code): \(error.message)", toError: true)
            return false
        }
    }

    // The selected steps in build order: the named targets and steps, or the target default, or every step, with all they
    // depend on. Unknown is the first name that is neither a target nor a step.
    private static func select(_ file: BuildFile, _ names: [String]) -> (selection: [Int], title: String, unknown: String?) {
        var chosen = Set<Int>()
        var parts: [String] = []
        var unknown: String?

        func addTarget(_ target: BuildFile.Target, _ visited: inout [String]) {
            if visited.contains(where: { BuildGlob.same($0, target.name) }) { return }
            visited.append(target.name)
            for (include, _) in target.includes {
                if let included = file.findTarget(include) { addTarget(included, &visited) }
            }
            for (member, _) in target.members {
                if let step = file.findStep(member) { chosen.insert(step.index) }
            }
        }

        if names.isEmpty {
            if let target = file.findTarget("default") {
                var visited: [String] = []
                addTarget(target, &visited)
                parts.append("target default")
            } else {
                for step in file.steps { chosen.insert(step.index) }
                parts.append("all steps")
            }
        }
        for name in names {
            if let target = file.findTarget(name) {
                var visited: [String] = []
                addTarget(target, &visited)
                parts.append("target " + name)
            } else if let step = file.findStep(name) {
                chosen.insert(step.index)
                parts.append("step " + name)
            } else {
                unknown = name
                break
            }
        }

        var pending = Array(chosen)
        while let index = pending.popLast() {
            for edge in file.steps[index].dependencies where chosen.insert(edge.step).inserted { pending.append(edge.step) }
        }

        // Kahn's algorithm, always taking the earliest ready step in file order.
        let candidates = chosen.sorted()
        var order: [Int] = []
        var done = Set<Int>()
        while order.count < candidates.count {
            let next = candidates.first { index in !done.contains(index) && file.steps[index].dependencies.allSatisfy { done.contains($0.step) } }!
            order.append(next)
            done.insert(next)
        }
        return (order, parts.joined(separator: ", "), unknown)
    }
}

// One run of `ges build`: the file, where it lives and prints, the options and the parameter values of the sets.
final class BuildContext {
    private enum Outcome {
        case done
        case outdated
        case failed
    }

    // One command a step runs: its arguments without `ges`, and for a step that writes one file, that file (relative to the
    // build file) and whether the command prints it (`-o` or `>` in the plan) or writes it to a path it is given with `-o`.
    private struct Invocation {
        var arguments: [String]
        var output: String? = nil
        var printed = false
        // Whether the plan writes the printed output with `>` because the command has no `-o`.
        var redirect = false
    }

    private let file: BuildFile
    private let display: String
    private let directory: String
    private let current: String
    private let check: Bool
    private let keepGoing: Bool
    private let io: ToolIO
    // The values of each set's parameters by name, as literals: the set's own over those of the sets it builds on, under the
    // values of --param.
    private var parameters: [String: [String: String]] = [:]
    private var temporary: String?

    init(file: BuildFile, display: String, directory: String, current: String, check: Bool, keepGoing: Bool, io: ToolIO) {
        self.file = file
        self.display = display
        self.directory = directory
        self.current = current
        self.check = check
        self.keepGoing = keepGoing
        self.io = io
    }

    // Prints diagnostics in file order as `path(line,column): error code: message`; whether there were any.
    func report(_ diagnostics: [BuildFile.Diagnostic]) -> Bool {
        for diagnostic in diagnostics.enumerated().sorted(by: { ($0.element.offset, $0.offset) < ($1.element.offset, $1.offset) }) { io.line(format(diagnostic.element), toError: true) }
        return !diagnostics.isEmpty
    }

    private func format(_ diagnostic: BuildFile.Diagnostic) -> String {
        let (line, column) = file.location(diagnostic.offset)
        return "\(display)(\(line),\(column)): error \(diagnostic.code): \(diagnostic.message)"
    }

    // A path relative to the build file as the commands and reports see it: relative to the current directory, with `./`
    // before a name that starts with `-`.
    private func show(_ relative: String) -> String {
        let shown = BuildGlob.relative(current, BuildGlob.join(directory, relative))
        return shown.hasPrefix("-") ? "./" + shown : shown
    }

    private static func sortedNames(_ values: [String: String]) -> [(String, String)] {
        values.sorted { $0.key.utf16.lexicographicallyPrecedes($1.key.utf16) }.map { ($0.key, $0.value) }
    }

    // Types the parameters of the sets that the steps to run use (specs/Build.md#parameters): each must be declared by a
    // source of the set with the kind and unit of its literal. File values are reported at their position with exit code 1,
    // --param values with exit code 2.
    func bindParameters(_ selection: [Int], _ arguments: [String]) -> Int {
        var used: [String] = []
        for index in selection {
            let step = file.steps[index]
            if step.runsHere, let set = step.set, !used.contains(set) { used.append(set) }
        }
        var declared: [String: [String: (type: GesSchemaTypeSyntax, source: String)]?] = [:]
        var diagnostics: [BuildFile.Diagnostic] = []
        for name in used {
            declared[name] = declarations(name)
            var values: [String: String] = [:]
            for set in chain(name) {
                for (parameter, literal, kind, offset) in set.parameters {
                    if let declarations = declared[name] ?? nil {
                        guard let declaration = declarations[parameter] else {
                            diagnostics.append(
                                BuildFile.Diagnostic(offset: offset, code: "build.unknownParameter", message: "No source of the set \(name) declares the parameter '\(parameter)'.")
                            )
                            continue
                        }
                        if let message = Self.typeError(parameter, literal, kind, declaration) {
                            diagnostics.append(BuildFile.Diagnostic(offset: offset, code: "build.parameterType", message: message))
                            continue
                        }
                    }
                    if let literal { values[parameter] = literal }
                }
            }
            parameters[name] = values
        }
        var unique: [BuildFile.Diagnostic] = []
        for diagnostic in diagnostics where !unique.contains(where: { $0.offset == diagnostic.offset }) { unique.append(diagnostic) }
        if report(unique) { return 1 }

        for argument in arguments {
            let separator = argument.firstIndex(of: "=")!
            var name = String(argument[..<separator])
            let literal = String(argument[argument.index(after: separator)...])
            var only: String?
            if let dot = name.firstIndex(of: ".") {
                only = String(name[..<dot])
                name = String(name[name.index(after: dot)...])
                if file.findSet(only!) == nil {
                    io.line("error build.unknownParameter: \(display) declares no set '\(only!)'.", toError: true)
                    return 2
                }
            }
            var bound = false
            for set in used {
                if let only, !BuildGlob.same(set, only) { continue }
                if let declarations = declared[set] ?? nil {
                    guard let declaration = declarations[name] else { continue }
                    if let message = Self.typeError(name, literal, "no literal", declaration) {
                        io.line("error build.parameterType: \(message)", toError: true)
                        return 2
                    }
                }
                parameters[set, default: [:]][name] = literal
                bound = true
            }
            if !bound {
                io.line(
                    only == nil
                        ? "error build.unknownParameter: No set of the selected steps declares the parameter '\(name)'."
                        : "error build.unknownParameter: The set \(only!) is not used by the selected steps or declares no parameter '\(name)'.",
                    toError: true
                )
                return 2
            }
        }
        return 0
    }

    // The set and the sets it builds on, those first.
    private func chain(_ name: String) -> [BuildFile.Set] {
        var chain: [BuildFile.Set] = []

        func visit(_ current: String) {
            guard let set = file.findSet(current), !chain.contains(where: { $0 === set }) else { return }
            for (with, _) in set.with { visit(with) }
            chain.append(set)
        }

        visit(name)
        return chain
    }

    // The parameters that the sources of a set declare, with their kind and source; nil when a source is missing or
    // unreadable, so that its step reports that when it runs.
    private func declarations(_ set: String) -> [String: (type: GesSchemaTypeSyntax, source: String)]? {
        var declarations: [String: (type: GesSchemaTypeSyntax, source: String)] = [:]
        let (files, errors) = expand(file.setInputs(set), [])
        if !errors.isEmpty { return nil }
        for source in files {
            guard let data = FileManager.default.contents(atPath: BuildGlob.join(directory, source.path)), let text = String(data: data, encoding: .utf8) else { return nil }
            let syntax = GesSchemaSourceReader.read(text)
            if syntax.error != nil { return nil }
            for declaration in syntax.declarations where declaration.kind == .parameter {
                if let type = declaration.type, declarations[declaration.name] == nil { declarations[declaration.name] = (type, show(source.path)) }
            }
        }
        return declarations
    }

    // Why a value does not fit a declared parameter, or nil: it must be a literal of the declared kind and unit.
    private static func typeError(_ name: String, _ literal: String?, _ kind: String, _ declaration: (type: GesSchemaTypeSyntax, source: String)) -> String? {
        let declared =
            switch declaration.type.kind {
            case .percentage: ":Percentage"
            case .quantity: ":Quantity(\(declaration.type.unit.suffix))"
            default: ":Number"
            }
        guard let literal, let value = GesSchemaLiterals.read(literal) else {
            return "'\(name)' is declared \(declared) in \(declaration.source); this is \(literal == nil ? kind : "no literal")."
        }
        let percentage = declaration.type.kind == .percentage
        if value.unit == declaration.type.unit && value.isPercent == percentage { return nil }
        let actual = value.isPercent ? "a Percentage" : value.unit == .none ? "a Number" : "a :Quantity(\(value.unit.suffix))"
        return "'\(name)' is declared \(declared) in \(declaration.source); this is \(actual)."
    }

    // The files of entries below the build file's directory, less the excluded ones, each once in entry order with the literal
    // directory of the pattern that matched it; an entry that matches nothing is build.noMatch unless optional. A plan keeps an
    // entry that matches nothing yet as written, since an earlier step may write the file.
    private func expand(_ inputs: [BuildFile.Input], _ exclude: [String], plan: Bool = false) -> (files: [BuildGlob.Match], errors: [BuildFile.Diagnostic]) {
        var files: [BuildGlob.Match] = []
        var errors: [BuildFile.Diagnostic] = []
        for input in inputs {
            var matches = BuildGlob.expand(directory, input.pattern)
            if matches.isEmpty && !input.optional && plan {
                matches.append(BuildGlob.normalize(input.pattern))
            } else if matches.isEmpty && !input.optional {
                errors.append(
                    BuildFile.Diagnostic(
                        offset: input.offset,
                        code: "build.noMatch",
                        message: "'\(input.pattern)' matches no file; write [optional: '\(input.pattern)'] if it may be missing."
                    )
                )
            }
            let literalBase = BuildGlob.literalBase(input.pattern)
            for match in matches where !files.contains(where: { BuildGlob.same($0.path, match) }) && !exclude.contains(where: { BuildGlob.matches($0, match) }) {
                files.append(BuildGlob.Match(path: match, base: literalBase))
            }
        }
        return (files, errors)
    }

    // Prints each step as the `ges` commands it runs.
    func plan(_ selection: [Int]) -> Int {
        for index in selection {
            let step = file.steps[index]
            if !step.runsHere {
                io.line(Self.skipLine(step))
                continue
            }
            var errors: [BuildFile.Diagnostic] = []
            var fileCount = 0
            var schemaCount = 0
            for invocation in invocations(step, plan: true, &errors, &fileCount, &schemaCount) {
                var line = "ges " + invocation.arguments.map(Self.quote).joined(separator: " ")
                if let output = invocation.output { line += (invocation.redirect ? " > " : " -o ") + Self.quote(show(output)) }
                io.line(line)
            }
        }
        return 0
    }

    private static func skipLine(_ step: BuildFile.Step) -> String { "skip \(step.title): only on \(BuildFile.join(step.systems!))." }

    // An argument as a POSIX shell reads it: bare when it holds only safe characters, else in single quotes.
    private static func quote(_ argument: String) -> String {
        let safe =
            !argument.isEmpty
            && argument.unicodeScalars.allSatisfy { scalar in
                ("a"..."z").contains(scalar) || ("A"..."Z").contains(scalar) || ("0"..."9").contains(scalar) || "_-./:=@%+,".unicodeScalars.contains(scalar)
            }
        return safe ? argument : "'" + argument.replacingOccurrences(of: "'", with: "'\\''") + "'"
    }

    // Runs the selected steps in order and prints a line per step and the summary.
    func build(_ selection: [Int], _ title: String) -> Int {
        let started = ProcessInfo.processInfo.systemUptime
        io.line("\(check ? "Check" : "Build") \(display), \(title): \(Self.count(selection.count, "step")).")
        var outcomes: [Int: Outcome] = [:]
        var failed: [String] = []
        var outdated: [String] = []
        var skipped = 0
        var done = 0
        var stopped = false
        defer {
            if let temporary { try? FileManager.default.removeItem(atPath: temporary) }
        }
        for index in selection {
            let step = file.steps[index]
            if stopped || step.dependencies.contains(where: { outcomes[$0.step] == .failed }) {
                outcomes[index] = .failed
                continue
            }
            if !step.runsHere {
                io.line(Self.skipLine(step))
                outcomes[index] = .done
                skipped += 1
                continue
            }
            let outcome = runStep(step)
            outcomes[index] = outcome
            switch outcome {
            case .done: done += 1
            case .outdated: outdated.append(step.title)
            case .failed:
                failed.append(step.title)
                if !keepGoing { stopped = true }
            }
        }
        let notRun = selection.count - done - skipped - failed.count - outdated.count
        if failed.isEmpty && outdated.isEmpty {
            let seconds = String(format: "%.1f", locale: Locale(identifier: "en_US_POSIX"), ProcessInfo.processInfo.systemUptime - started)
            io.line("\(check ? "Checked" : "Built") \(title): \(Self.count(done, "step")) done\(skipped > 0 ? ", \(skipped) skipped" : "") (\(seconds) s).")
            return 0
        }
        var parts: [String] = []
        if !outdated.isEmpty { parts.append("\(Self.count(outdated.count, "step")) outdated (\(outdated.joined(separator: ", ")))") }
        if !failed.isEmpty { parts.append("\(Self.count(failed.count, "step")) failed (\(failed.joined(separator: ", ")))") }
        if notRun > 0 { parts.append("\(Self.count(notRun, "step")) not run") }
        io.line("\(display): error build.stepFailed: \(check ? "Check" : "Build") failed: \(parts.joined(separator: ", ")).", toError: true)
        return 1
    }

    static func count(_ count: Int, _ noun: String) -> String { count == 1 ? "1 \(noun)" : "\(count) \(noun)s" }

    // The commands of a step with the number of files and schema sources they read; errors when a file entry matches nothing.
    private func invocations(_ step: BuildFile.Step, plan: Bool, _ errors: inout [BuildFile.Diagnostic], _ fileCount: inout Int, _ schemaCount: inout Int) -> [Invocation] {
        errors = []
        var setFiles: [String] = []
        if let set = step.set {
            let (sources, setErrors) = expand(file.setInputs(set), [], plan: plan)
            errors.append(contentsOf: setErrors)
            setFiles = sources.map { show($0.path) }
        }
        var inputs: [BuildGlob.Match] = []
        if !step.files.isEmpty {
            let (found, fileErrors) = expand(step.files, step.exclude, plan: plan)
            errors.append(contentsOf: fileErrors)
            inputs = found
            if fileErrors.isEmpty && found.isEmpty {
                errors.append(BuildFile.Diagnostic(offset: step.filesOffset, code: "build.noMatch", message: "The files of \(step.title) match no file that exclude leaves."))
            }
        }
        fileCount = inputs.count
        schemaCount = setFiles.count
        let files = inputs.map { show($0.path) }
        let schemas = setFiles.flatMap { ["--schema", $0] }
        var invocations: [Invocation] = []
        switch step.model {
        case .gesBuild_Generate(let generate):
            invocations.append(self.generate(step, generate, setFiles))
        case .gesBuild_Layout(let layout):
            var arguments = ["schema", "layout"] + setFiles
            Self.addSelection(&arguments, layout)
            addParameters(&arguments, step, setFiles, layout.model != nil ? nil : layout, nil)
            invocations.append(Invocation(arguments: arguments, output: BuildGlob.normalize(layout.output), printed: true))
        case .gesBuild_Hash(let hash):
            var arguments = ["schema", "hash"] + setFiles + ["--root", hash.root]
            addParameters(&arguments, step, setFiles, nil, hash.root)
            invocations.append(Invocation(arguments: arguments, output: BuildGlob.normalize(hash.output), printed: true, redirect: true))
        case .gesBuild_Schemas:
            invocations.append(Invocation(arguments: ["schema", "check"] + setFiles + ["-q"]))
        case .gesBuild_Documents(let documents):
            invocations.append(Invocation(arguments: ["document", "check"] + files + schemas + Self.stores(documents.stores) + ["-q"]))
        case .gesBuild_Scripts(let scripts):
            if scripts.together {
                invocations.append(Invocation(arguments: ["check"] + files + schemas + ["-q"]))
            } else {
                for source in files { invocations.append(Invocation(arguments: ["check", source] + schemas + ["-q"])) }
            }
        case .gesBuild_Compile(let compile):
            let options = schemas + (compile.debug ? [] : ["--no-debug"]) + ["-q"]
            if compile.together {
                invocations.append(Invocation(arguments: ["compile"] + files + options, output: BuildGlob.normalize(compile.output!)))
            } else {
                for input in inputs {
                    let below = input.base == "." ? input.path : String(decoding: input.path.utf8.dropFirst(input.base.utf8.count + 1), as: UTF8.self)
                    var stem = below
                    if let dot = below.lastIndex(of: "."), below[dot...].firstIndex(of: "/") == nil { stem = String(below[..<dot]) }
                    invocations.append(Invocation(arguments: ["compile", show(input.path)] + options, output: BuildGlob.normalize(compile.folder! + "/" + stem + ".gesb")))
                }
            }
        case .gesBuild_Export(let export):
            invocations.append(Invocation(arguments: ["store", "export"] + files + schemas + Self.stores(export.stores), output: BuildGlob.normalize(export.output)))
        case .gesBuild_Run, .gesBuild_Copy:
            break
        }
        return invocations
    }

    private static func stores(_ stores: [String]?) -> [String] { (stores ?? []).flatMap { ["--store", $0.hasPrefix("@") ? $0 : "@" + $0] } }

    private static func addSelection(_ arguments: inout [String], _ selection: any Build.GesBuild_RootSelection) {
        for root in selection.roots ?? [] { arguments += ["--root", root] }
        if selection.allRoots == true { arguments.append("--all-roots") }
        if let wire = selection.wire { arguments += ["--wire", wire] }
        if let model = selection.model { arguments += ["--model", model] }
    }

    // The parameter values of the step's set that its roots, a selection or one root, reach, in name order; model code,
    // without either, takes none. Without a set that reads, every value is passed, and the command reports the schema error.
    private func addParameters(_ arguments: inout [String], _ step: BuildFile.Step, _ setFiles: [String], _ selection: (any Build.GesBuild_RootSelection)?, _ root: String?) {
        guard selection != nil || root != nil, let set = step.set, let values = parameters[set], !values.isEmpty else { return }
        var schemaSet: GesSchemaSet?
        var roots: [String] = []
        do {
            let sources = try setFiles.map { GesSchemaSource(name: $0, text: try ToolFiles.source($0)) }
            let parsed = try ToolBuiltinSchemas.parse(sources)
            if let root {
                roots = [root]
            } else if selection!.allRoots == true {
                roots = Tool.allRoots(parsed)
            } else if let wire = selection!.wire {
                roots = GesSchemaGenerator.wireRoots(parsed, group: wire)
            } else {
                roots = selection!.roots ?? []
            }
            schemaSet = parsed
        } catch {
            schemaSet = nil
        }
        for (name, literal) in Self.sortedNames(values) {
            if let schemaSet, !roots.contains(where: { (try? Tool.reaches(schemaSet, $0, name)) ?? false }) { continue }
            arguments += ["--param", name + "=" + literal]
        }
    }

    private func generate(_ step: BuildFile.Step, _ generate: Build.GesBuild_Generate, _ setFiles: [String]) -> Invocation {
        let defaults = file.model.defaults?.generate
        let model = generate.model != nil
        var arguments = ["schema", "generate"] + setFiles
        Self.addSelection(&arguments, generate)
        addParameters(&arguments, step, setFiles, model ? nil : generate, nil)
        arguments += ["--language", BuildFile.language(generate.language)]
        if let space = generate.namespace { arguments += ["--namespace", space] }
        let access = generate.access ?? (generate.language == .typescript ? nil : defaults?.access)
        if access == .internal { arguments += ["--access", "internal"] }
        if generate.values ?? defaults?.values ?? false { arguments.append("--values") }
        if !model && (generate.checkedExclusivity ?? defaults?.checkedExclusivity ?? false) { arguments.append("--checked-exclusivity") }
        let suffix = generate.messageSuffix ?? defaults?.messageSuffix ?? ""
        if !suffix.isEmpty { arguments += ["--message-suffix", suffix] }
        if model && (generate.bindings ?? defaults?.bindings ?? false) { arguments.append("--bindings") }
        if model && (generate.documents ?? defaults?.documents ?? false) { arguments.append("--documents") }
        if model && (generate.stores ?? defaults?.stores ?? false) { arguments.append("--stores") }
        if let models = generate.models { arguments += ["--models", models] }
        for used in generate.useModels ?? [] {
            if case .gesBuild_Generate(let other)? = file.findStep(used)?.model { arguments += ["--use-models", (other.model ?? "") + "=" + (other.namespace ?? "")] }
        }
        if let extend = generate.extendNamespace { arguments += ["--extend-namespace", extend] }
        if let schemaSet = generate.schemaSet { arguments += ["--schemas", schemaSet] }
        if let useSchemas = generate.useSchemas, case .gesBuild_Generate(let owner)? = file.findStep(useSchemas)?.model {
            let space = owner.namespace ?? ""
            arguments += ["--use-schemas", space.isEmpty ? owner.schemaSet ?? "" : space + "." + (owner.schemaSet ?? "")]
        }
        for module in generate.imports ?? [] { arguments += ["--import", module] }
        if let output = generate.output { return Invocation(arguments: arguments, output: BuildGlob.normalize(output), printed: true) }
        arguments += ["-d", show(BuildGlob.normalize(generate.folder!))]
        if (generate.split ?? defaults?.split) == .file { arguments += ["--split", "file"] }
        if check { arguments.append("--check") }
        return Invocation(arguments: arguments)
    }

    // Runs one step and prints its line: what it wrote or checked, outdated with the files that differ, or failed after the
    // diagnostics of its commands.
    private func runStep(_ step: BuildFile.Step) -> Outcome {
        var errors: [BuildFile.Diagnostic] = []
        var fileCount = 0
        var schemaCount = 0
        let invocations = invocations(step, plan: false, &errors, &fileCount, &schemaCount)
        if !errors.isEmpty {
            for error in errors { io.line(format(error), toError: true) }
            io.line("\(step.title): failed.", toError: true)
            return .failed
        }
        var warnings = ""
        var failures = ""
        var outdated: [String] = []
        var written = 0
        var failed = false
        var before: [String: [UInt8]]?
        var folder: String?
        var shownFolder = ""
        if case .gesBuild_Generate(let generate) = step.model, let generated = generate.folder {
            folder = BuildGlob.join(directory, BuildGlob.normalize(generated))
            shownFolder = show(BuildGlob.normalize(generated))
            before = Self.snapshot(folder!)
        }
        var outputs: [String] = []
        for invocation in invocations {
            if let duplicate = invocation.output {
                if outputs.contains(where: { BuildGlob.same($0, duplicate) }) {
                    failures += format(BuildFile.Diagnostic(offset: step.filesOffset, code: "build.outputConflict", message: "\(step.title) writes '\(duplicate)' for two of its files.")) + "\n"
                    failed = true
                    continue
                }
                outputs.append(duplicate)
            }
            var arguments = invocation.arguments
            var temporaryPath: String?
            if invocation.output != nil && !invocation.printed {
                if temporary == nil { temporary = (NSTemporaryDirectory() as NSString).appendingPathComponent("ges-build-" + UUID().uuidString) }
                try? FileManager.default.createDirectory(atPath: temporary!, withIntermediateDirectories: true)
                temporaryPath = (temporary! as NSString).appendingPathComponent("output")
                arguments += ["-o", temporaryPath!]
            }
            let (code, output, error) = invoke(arguments)
            if code != 0 {
                let lines = error.split(separator: "\n").map(String.init)
                if folder != nil && check && !lines.isEmpty && lines.allSatisfy({ $0.hasPrefix("error cli.outdated: ") }) {
                    outdated += lines
                } else {
                    failures += error
                    failed = true
                }
                continue
            }
            warnings += error
            guard let relative = invocation.output else { continue }
            let bytes: [UInt8]
            if let temporaryPath {
                guard let data = FileManager.default.contents(atPath: temporaryPath) else {
                    failures += "error cli.io: \(temporaryPath) was not written.\n"
                    failed = true
                    continue
                }
                bytes = Array(data)
            } else {
                bytes = Array(output.utf8)
            }
            let target = BuildGlob.join(directory, relative)
            let existing = FileManager.default.contents(atPath: target)
            if let existing, Array(existing) == bytes { continue }
            if check {
                outdated.append("error cli.outdated: \(show(relative)) \(existing != nil ? "differs from the output of \(step.title)" : "does not exist").")
            } else {
                do {
                    try ToolFiles.write(Data(bytes), to: target)
                    written += 1
                } catch {
                    failures += "error cli.io: \(error.localizedDescription)\n"
                    failed = true
                }
            }
        }
        if failed {
            io.write(warnings, toError: true)
            io.write(failures, toError: true)
            io.line("\(step.title): failed.", toError: true)
            return .failed
        }
        io.write(warnings, toError: true)
        if !outdated.isEmpty {
            io.line("\(step.title): outdated (\(Self.count(outdated.count, "file"))).", toError: true)
            for line in outdated { io.line(line, toError: true) }
            return .outdated
        }
        let report: String
        if let folder, let before {
            let after = check ? before : Self.snapshot(folder)
            written = after.filter { before[$0.key] != $0.value }.count
            let removed = before.keys.filter { after[$0] == nil }.count
            report =
                written == 0 && removed == 0
                ? "\(shownFolder) unchanged (\(Self.count(after.count, "file")))" : "\(Self.count(written, "file")) written to \(shownFolder)\(removed > 0 ? ", \(removed) removed" : "")"
        } else {
            switch step.model {
            case .gesBuild_Schemas: report = "\(Self.count(schemaCount, "schema")) checked"
            case .gesBuild_Documents: report = "\(Self.count(fileCount, "document")) checked"
            case .gesBuild_Scripts(let scripts) where scripts.together: report = "\(Self.count(fileCount, "file")) checked as one program"
            case .gesBuild_Scripts: report = "\(Self.count(invocations.count, "program")) checked"
            case .gesBuild_Compile(let compile) where !compile.together:
                let shown = show(BuildGlob.normalize(compile.folder!))
                report = written == 0 ? "\(shown) unchanged (\(Self.count(invocations.count, "file")))" : "\(Self.count(written, "file")) written to \(shown)"
            default: report = "\(show(invocations[0].output!)) \(written == 0 ? "unchanged" : "written")"
            }
        }
        io.line("\(step.title): \(report).")
        return .done
    }

    // The generated files of a folder with their contents, as its manifest .ges-generated.json lists them.
    private static func snapshot(_ folder: String) -> [String: [UInt8]] {
        var files: [String: [UInt8]] = [:]
        guard let data = FileManager.default.contents(atPath: (folder as NSString).appendingPathComponent(".ges-generated.json")),
            let manifest = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
            let names = manifest["files"] as? [String]
        else { return files }
        for name in names {
            if let contents = FileManager.default.contents(atPath: (folder as NSString).appendingPathComponent(name)) { files[name] = Array(contents) }
        }
        return files
    }

    // Runs a command of this CLI in process with its output captured.
    private func invoke(_ arguments: [String]) -> (code: Int, output: String, error: String) {
        var output = ""
        var error = ""
        let captured = ToolIO(
            output: { output += $0 },
            error: { error += $0 },
            input: { nil },
            inputTerminal: false,
            outputTerminal: false,
            errorTerminal: false,
            noColor: true
        )
        let code = Tool(io: captured).run(arguments)
        return (code, output, error)
    }
}
