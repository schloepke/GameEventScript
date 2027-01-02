// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptGenerator
@_spi(Tool) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax
import TerminalSupport

// `build`: reads and checks a build file (specs/Build.md#running-a-build), selects its targets or steps with everything
// they depend on, orders them, and runs each CLI step in process through the command it names, each run step's program
// each copy and each check of headers; `--plan` prints those commands instead, `--check` compares what the steps would write with the files.
extension Tool {
    func build(_ arguments: [String]) throws -> Int {
        var path: String?
        var names: [String] = []
        var check = false
        var plan = false
        var keepGoing = false
        var force = false
        var watch = false
        var parameters: [String] = []
        var variables: [String: String] = [:]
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
            } else if argument == "--force" {
                force = true
            } else if argument == "--watch" {
                watch = true
            } else if argument == "--param" {
                guard index + 1 < arguments.count else { throw ToolError.usage("Specify name=literal after --param.") }
                index += 1
                let parameter = arguments[index]
                guard let separator = parameter.firstIndex(of: "="), separator != parameter.startIndex else { throw ToolError.usage("A parameter is written [set.]name=literal.") }
                parameters.append(parameter)
            } else if argument == "--set" {
                guard index + 1 < arguments.count else { throw ToolError.usage("Specify name=value after --set.") }
                index += 1
                let variable = arguments[index]
                guard let separator = variable.firstIndex(of: "="), separator != variable.startIndex else { throw ToolError.usage("A variable is written name=value.") }
                variables[String(variable[..<separator])] = String(variable[variable.index(after: separator)...])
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
        if watch && (check || plan) { throw ToolError.usage("--watch builds again when files change; it does not go with --check or --plan.") }

        let current = FileManager.default.currentDirectoryPath
        let (opened, code) = try loadBuild(path, names, parameters, variables, current, check: check, plan: plan, keepGoing: keepGoing, force: force)
        guard let loaded = opened else { return code }
        if watch {
            return watchBuild(loaded, path ?? "build.gesd") { [self] in
                (try? loadBuild(path, names, parameters, variables, current, check: false, plan: false, keepGoing: keepGoing, force: force))?.loaded
            }
        }
        return plan ? loaded.context.plan(loaded.selection) : loaded.context.build(loaded.selection, loaded.title)
    }

    // A build file ready to run: its context, the selected steps in build order and the title of the header.
    struct LoadedBuild {
        let file: BuildFile
        let display: String
        let context: BuildContext
        let selection: [Int]
        let title: String
    }

    // Reads the build file, selects the named targets and steps and binds the parameters of their sets; nil with the exit code
    // after printing the errors.
    private func loadBuild(
        _ path: String?,
        _ names: [String],
        _ parameters: [String],
        _ variables: [String: String],
        _ current: String,
        check: Bool,
        plan: Bool,
        keepGoing: Bool,
        force: Bool
    ) throws -> (loaded: LoadedBuild?, code: Int) {
        let (opened, display, code) = try openBuildFile(path, variables, current)
        guard let file = opened else { return (nil, code) }
        let context = BuildContext(file: file, display: display, directory: file.directory, current: current, check: check, keepGoing: keepGoing || check, force: force, io: io)
        let (selection, title, unknown) = Self.select(file, names)
        if let unknown {
            io.line("error build.unknownTarget: \(display) declares no target or step '\(unknown)'.", toError: true)
            return (nil, 2)
        }
        if context.report(Self.missingVariables(file, selection, check && !plan)) { return (nil, 1) }
        let bound = context.bindParameters(selection, parameters)
        if bound != 0 { return (nil, bound) }
        return (LoadedBuild(file: file, display: display, context: context, selection: selection, title: title), 0)
    }

    // Reads and checks a build file as `ges build` and `ges launch` do (specs/Build.md#running-a-build): the document check,
    // build.local.gesd with the variables, and the build validation, whose errors it reports; a --set for no declared variable
    // exits with 2. Nil with the exit code when the file cannot run.
    func openBuildFile(_ path: String?, _ variables: [String: String], _ current: String) throws -> (file: BuildFile?, display: String, code: Int) {
        let fullPath = BuildGlob.absolute(path ?? "build.gesd")
        let display = BuildGlob.relative(current, fullPath)
        var isDirectory: ObjCBool = false
        guard FileManager.default.fileExists(atPath: fullPath, isDirectory: &isDirectory), !isDirectory.boolValue else {
            io.line("\(display): error build.notFound: The build file does not exist.", toError: true)
            return (nil, display, 1)
        }
        let data = try Data(contentsOf: URL(fileURLWithPath: fullPath))
        guard let text = String(data: data, encoding: .utf8) else {
            io.line("\(display): error cli.invalidEncoding: Expected valid UTF-8.", toError: true)
            return (nil, display, 1)
        }

        guard try checkBuildDocument(display, text) else { return (nil, display, 1) }
        let directory = (fullPath as NSString).deletingLastPathComponent
        guard let local = try BuildLocal.read(directory, current, io) else { return (nil, display, 1) }
        let sources = BuildFile.VariableSources(set: variables, local: local.values, environment: { ProcessInfo.processInfo.environment[$0] })
        let file = try BuildFile.read(text, directory: directory, sources: sources)
        let invalid = BuildContext(file: file, display: display, directory: directory, current: current, check: false, keepGoing: false, io: io).report(file.diagnostics)
        if local.report(file, io) || invalid { return (nil, display, 1) }
        for name in variables.keys.sorted(by: GesText.scalarLess)
        where file.findVariable(name) == nil || BuildFile.builtinVariables.contains(name) {
            io.line("error build.unknownVariable: \(display) declares no variable '\(name)'.", toError: true)
            return (nil, display, 2)
        }
        return (file, display, 0)
    }

    // The variables without a value that the steps to run use (specs/Build.md#variables): a step skipped on this system or, under
    // --check, a run step without checks runs nothing.
    static func missingVariables(_ file: BuildFile, _ selection: [Int], _ check: Bool) -> [BuildFile.Diagnostic] {
        var diagnostics: [BuildFile.Diagnostic] = []
        for index in selection {
            let step = file.steps[index]
            if !step.runsHere { continue }
            if check, case .gesBuild_Run(let run) = step.model, !run.checks { continue }
            var missing = step.missing
            if let set = step.set { for chained in file.setChain(set) { missing += chained.missing } }
            addMissing(file, missing, &diagnostics)
        }
        return diagnostics
    }

    // Adds build.missingVariable for each variable without a value, once per position.
    static func addMissing(_ file: BuildFile, _ missing: [BuildFile.Missing], _ diagnostics: inout [BuildFile.Diagnostic]) {
        for item in missing where !diagnostics.contains(where: { $0.offset == item.offset }) {
            let environment = file.findVariable(item.name)?.environment.map { "set \($0), " } ?? ""
            diagnostics.append(
                BuildFile.Diagnostic(
                    offset: item.offset,
                    code: "build.missingVariable",
                    message: "'\(item.name)' has no value on \(BuildFile.system); \(environment)add it to build.local.gesd or pass --set \(item.name)=…."
                )
            )
        }
    }

    // Checks the build file against the built-in schema and reports the first error as `document check` does.
    private func checkBuildDocument(_ display: String, _ text: String) throws -> Bool {
        if case .type(let name) = ToolDocumentSchemas.header(text), BuildGlob.same(name, "GesBuild") {
            return try ToolDocumentSchemas.builtin().check(display, text, .type(name), .default, io)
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
    static func select(_ file: BuildFile, _ names: [String]) -> (selection: [Int], title: String, unknown: String?) {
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
    private let force: Bool
    private let io: ToolIO
    // The directory that shown paths are relative to: the current one, and the build file's while a key is computed, so that a
    // key does not depend on where the build runs.
    private var from: String
    // The values of each set's parameters by name, as literals: the set's own over those of the sets it builds on, under the
    // values of --param.
    private var parameters: [String: [String: String]] = [:]
    // Guards the running program and the temporary folder against the interrupt handler.
    private let gate = NSLock()
    private var temporary: String?
    // Whether a command of the running step succeeded with diagnostics on stderr: its warnings.
    private var printedWarnings = false
    // Whether a step whose level nobody chose had a finding about its messages.
    private var judgedMessages = false
    // The files that git tracks below the build file's directory for the step being built, nil when git gives none, and whether
    // git was asked.
    private var tracked: [String]?
    private var askedGit = false
    // Whether a headers step checked every matching file because git gave no list.
    private var missedGit = false
    // The lines about schema sources that the build has printed, which a later step with the same schemas does not repeat.
    private var schemaErrors: Swift.Set<String> = []
    private var program: Int32 = 0
    private var isCancelled = false
    // Under --watch the watch handles the signals and cancels the build instead of the build exiting with 130.
    var watching = false
    // When set, each build adds the names of the steps that ran and changed their output files (specs/Build.md#watching).
    var changed: Swift.Set<String>?

    // Whether cancel stopped the build.
    var cancelled: Bool {
        gate.lock()
        defer { gate.unlock() }
        return isCancelled
    }

    // Stops the build from a signal handler of the watch: the running program ends with everything it started, and no further
    // step runs.
    func cancel() {
        gate.lock()
        isCancelled = true
        ges_build_kill(program)
        gate.unlock()
    }

    init(file: BuildFile, display: String, directory: String, current: String, check: Bool, keepGoing: Bool, force: Bool = false, io: ToolIO) {
        self.file = file
        self.display = display
        self.directory = directory
        self.current = current
        self.check = check
        self.keepGoing = keepGoing
        self.force = force
        self.io = io
        self.from = current
    }

    // Prints diagnostics in file order as `path(line,column): error code: message`; whether there were any.
    func report(_ diagnostics: [BuildFile.Diagnostic]) -> Bool {
        for diagnostic in diagnostics.enumerated().sorted(by: { ($0.element.offset, $0.offset) < ($1.element.offset, $1.offset) }) { io.line(format(diagnostic.element), toError: true) }
        return !diagnostics.isEmpty
    }

    func format(_ diagnostic: BuildFile.Diagnostic) -> String {
        let (line, column) = file.location(diagnostic.offset)
        return "\(display)(\(line),\(column)): error \(diagnostic.code): \(diagnostic.message)"
    }

    // A path relative to the build file as the commands and reports see it: relative to the current directory, with `./`
    // before a name that starts with `-`.
    func show(_ relative: String) -> String {
        let shown = BuildGlob.relative(from, BuildGlob.join(directory, relative))
        return shown.hasPrefix("-") ? "./" + shown : shown
    }

    private static func sortedNames(_ values: [String: String]) -> [(String, String)] {
        values.sorted { GesText.scalarLess($0.key, $1.key) }.map { ($0.key, $0.value) }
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
            if !syntax.errors.isEmpty { return nil }
            for declaration in syntax.declarations where declaration.kind == .parameter {
                if let type = declaration.type, declarations[declaration.name] == nil { declarations[declaration.name] = (type, show(source.path)) }
            }
        }
        return declarations
    }

    // Why a value does not fit a declared parameter, or nil: it must be a literal of the declared kind and unit.
    static func typeError(_ name: String, _ literal: String?, _ kind: String, _ declaration: (type: GesSchemaTypeSyntax, source: String)) -> String? {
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
            switch step.model {
            case .gesBuild_Run:
                io.line(planRun(step))
                continue
            case .gesBuild_Copy(let copy):
                io.line(planCopy(step, copy))
                continue
            case .gesBuild_Headers(let headers):
                io.line(planHeaders(step, headers))
                continue
            default:
                break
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

    // A run step as a shell runs it: its environment entries before the program, in a subshell that changes into its directory
    // when that is not the current one.
    private func planRun(_ step: BuildFile.Step) -> String {
        shellLine(step.environment.map(\.value), step.program.value, step.arguments.map(\.value), step.workingDirectory)
    }

    // A program as a shell runs it: environment entries before the program and its arguments, in a subshell that changes into
    // its working directory (relative to the build file) when that is not the current one.
    func shellLine(_ environment: [String], _ program: String, _ arguments: [String], _ workingDirectory: String?) -> String {
        var words: [String] = []
        for entry in environment {
            let separator = entry.firstIndex(of: "=")!
            words.append(String(entry[..<separator]) + "=" + Self.quote(String(entry[entry.index(after: separator)...])))
        }
        words.append(Self.commandLine(program, arguments))
        let line = words.joined(separator: " ")
        let shown = show(workingDirectory ?? ".")
        return shown == "." ? line : "(cd \(Self.quote(shown)) && \(line))"
    }

    // The program and its arguments as a POSIX shell reads them.
    static func commandLine(_ program: String, _ arguments: [String]) -> String { ([program] + arguments).map(quote).joined(separator: " ") }

    private static func commandLine(_ step: BuildFile.Step) -> String { commandLine(step.program.value, step.arguments.map(\.value)) }

    // A copy step: its files, less the excluded ones, below their base into its folder, which it cleans.
    private func planCopy(_ step: BuildFile.Step, _ copy: Build.GesBuild_Copy) -> String {
        var line = "\(step.title): " + step.files.map { Self.quote(show(BuildGlob.normalize($0.pattern))) }.joined(separator: " ")
        if !step.exclude.isEmpty { line += " except " + step.exclude.map { Self.quote(show(BuildGlob.normalize($0))) }.joined(separator: " ") }
        if let base = step.base { line += " below " + Self.quote(show(base)) }
        line += " into " + Self.quote(show(step.folderPath!))
        if copy.clean { line += ", cleaning it" }
        return line + "."
    }

    // A headers step: the lines it looks for, in how many lines of which files.
    private func planHeaders(_ step: BuildFile.Step, _ headers: Build.GesBuild_Headers) -> String {
        var line = "\(step.title): " + step.lines.map { Self.quote($0.value) }.joined(separator: " ") + " in \(Self.firstLines(headers.within)) of "
        line += step.files.map { Self.quote(show(BuildGlob.normalize($0.pattern))) }.joined(separator: " ")
        if !step.exclude.isEmpty { line += " except " + step.exclude.map { Self.quote(show(BuildGlob.normalize($0))) }.joined(separator: " ") }
        if headers.tracked { line += ", tracked by git" }
        return line + "."
    }

    // An argument as a POSIX shell reads it: bare when it holds only safe characters, else in single quotes.
    static func quote(_ argument: String) -> String {
        let safe =
            !argument.isEmpty
            && argument.unicodeScalars.allSatisfy { scalar in
                ("a"..."z").contains(scalar) || ("A"..."Z").contains(scalar) || ("0"..."9").contains(scalar) || "_-./:=@%+,".unicodeScalars.contains(scalar)
            }
        return safe ? argument : "'" + argument.replacingOccurrences(of: "'", with: "'\\''") + "'"
    }

    // Runs the selected steps in order and prints a line per step and the summary. Outside --check, a step whose key the state
    // records is up to date unless --force is given; each step that runs records its key or, when it fails, printed warnings or
    // has none, forgets it, so that warnings return with every build until they are repaired.
    func build(_ selection: [Int], _ title: String) -> Int {
        let started = ProcessInfo.processInfo.systemUptime
        io.line("\(check ? "Check" : "Build") \(display), \(title): \(Self.count(selection.count, "step")).")
        let state = check ? nil : BuildState.read(directory, current, file.steps.map(\.name), io)
        var outcomes: [Int: Outcome] = [:]
        var failed: [String] = []
        var outdated: [String] = []
        var skipped = 0
        var done = 0
        var upToDate = 0
        var stopped = false
        schemaErrors = []
        missedGit = false
        var interrupt: (any DispatchSourceSignal)?
        if !watching {
            ges_build_ignore_interrupt()
            let source = DispatchSource.makeSignalSource(signal: SIGINT, queue: .global())
            source.setEventHandler { [self] in self.interrupt() }
            source.resume()
            interrupt = source
        }
        defer {
            if let interrupt {
                interrupt.cancel()
                signal(SIGINT, SIG_DFL)
            }
            gate.lock()
            removeTemporary()
            gate.unlock()
        }
        for index in selection {
            if cancelled { break }
            let step = file.steps[index]
            if stopped || step.dependencies.contains(where: { outcomes[$0.step] == .failed }) {
                outcomes[index] = .failed
                continue
            }
            var skip = !step.runsHere
            if check, case .gesBuild_Run(let run) = step.model, !run.checks { skip = true }
            if skip {
                io.line(step.runsHere ? "skip \(step.title): not run with --check." : Self.skipLine(step))
                outcomes[index] = .done
                skipped += 1
                continue
            }
            askedGit = false
            // The key's inputs as they are before the step runs, so that an input changed while it runs runs it again.
            let start = state == nil ? nil : keyStart(step)
            if let state, !force, state.isCurrent(step.name, keyEnd(start)) {
                io.line("\(step.title): up to date.")
                outcomes[index] = .done
                upToDate += 1
                continue
            }
            let before = changed == nil ? nil : outputPrint(step)
            printedWarnings = false
            let outcome: Outcome
            switch step.model {
            case .gesBuild_Run: outcome = runProgram(step)
            case .gesBuild_Copy(let copy): outcome = self.copy(step, copy)
            case .gesBuild_Headers(let headers): outcome = checkHeaders(step, headers)
            default: outcome = runStep(step)
            }
            outcomes[index] = outcome
            if changed != nil && outcome == .done && wroteChanges(step, before) { changed!.insert(step.name) }
            state?.record(step.name, outcome == .done && !printedWarnings ? keyEnd(start) : nil)
            switch outcome {
            case .done: done += 1
            case .outdated: outdated.append(step.title)
            case .failed:
                failed.append(step.title)
                if !keepGoing { stopped = true }
            }
        }
        if cancelled { return 130 }
        if judgedMessages { io.line("note: Messages are checked against what schemas declare and imports bring. 'messages: #off' in a step or in defaults turns that off.", toError: true) }
        if missedGit { io.line("note: 'tracked: true' needs git and a repository; without them every matching file is checked.", toError: true) }
        let notRun = selection.count - done - upToDate - skipped - failed.count - outdated.count
        if failed.isEmpty && outdated.isEmpty {
            let seconds = String(format: "%.1f", locale: Locale(identifier: "en_US_POSIX"), ProcessInfo.processInfo.systemUptime - started)
            io.line("\(check ? "Checked" : "Built") \(title): \(Self.count(done, "step")) done\(upToDate > 0 ? ", \(upToDate) up to date" : "")\(skipped > 0 ? ", \(skipped) skipped" : "") (\(seconds) s).")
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

    // Whether a step that ran changed its output files: a run step without outputs always counts as changed, a step that
    // writes nothing never.
    private func wroteChanges(_ step: BuildFile.Step, _ before: String?) -> Bool {
        if case .gesBuild_Run = step.model, step.outputPatterns.isEmpty { return true }
        guard let before, let after = outputPrint(step) else { return true }
        return before != after
    }

    // A digest of the files a step writes: its output, every file below its folder and the entries of a run step's outputs; nil
    // when a file cannot be read.
    private func outputPrint(_ step: BuildFile.Step) -> String? {
        var paths = Swift.Set<String>()
        if let output = step.outputPath { paths.insert(output) }
        if let folder = step.folderPath { paths.insert(folder) }
        for pattern in step.outputPatterns {
            if !BuildGlob.hasWildcard(pattern) {
                paths.insert(pattern)
            } else {
                for match in BuildGlob.expand(directory, pattern) { paths.insert(match) }
            }
        }
        if paths.isEmpty { return "" }
        var parts: [String] = []
        for path in BuildState.sorted(paths) {
            guard BuildState.addFile(&parts, "output", path, BuildGlob.join(directory, path)) else { return nil }
        }
        return BuildState.digest(parts)
    }

    // The files each step that runs here reads, relative to the build file (specs/Build.md#watching): the sources of its set
    // (and for a generate step of the steps whose schemas or models it uses), its files less exclude and a run step's inputs;
    // without the files that a selected step writes and the state's folder. Entries that match nothing add nothing.
    func watchedInputs(_ selection: [Int]) -> [Int: Swift.Set<String>] {
        var watched: [Int: Swift.Set<String>] = [:]
        askedGit = false
        for index in selection {
            let step = file.steps[index]
            if !step.runsHere { continue }
            var inputs = Swift.Set<String>()
            switch step.model {
            case .gesBuild_Run:
                for match in expand(step.files, []).files { inputs.insert(match.path) }
            case .gesBuild_Copy:
                for match in expand(step.files, step.exclude).files where !BuildGlob.isWithin(match.path, step.folderPath!) { inputs.insert(match.path) }
            case .gesBuild_Headers(let headers):
                inputs.formUnion(headerFiles(step, headers).files)
            default:
                var visited: [String] = []
                addSources(step, &inputs, &visited)
                if !step.files.isEmpty {
                    for match in expand(step.files, step.exclude).files { inputs.insert(match.path) }
                }
            }
            watched[index] = inputs.filter { !isWritten($0, selection) && !$0.split(separator: "/").contains { $0 == BuildState.folderName } }
        }
        return watched
    }

    // Whether a selected step that runs here writes the file.
    private func isWritten(_ path: String, _ selection: [Int]) -> Bool {
        for index in selection {
            let step = file.steps[index]
            if !step.runsHere { continue }
            if let output = step.outputPath, BuildGlob.same(output, path) { return true }
            if let folder = step.folderPath, folder != ".", BuildGlob.isWithin(path, folder) { return true }
            for pattern in step.outputPatterns where BuildGlob.hasWildcard(pattern) ? BuildGlob.matches(pattern, path) : pattern != "." && BuildGlob.isWithin(path, pattern) {
                return true
            }
        }
        return false
    }

    // The part of a step's key that the step's run does not change: the parts up to its input files with their content hashes,
    // and what names its output files.
    private struct KeyParts {
        let step: BuildFile.Step
        var parts: [String] = []
        // The output files known before the run.
        var outputs = Swift.Set<String>()
        // The entries with wildcards of a run step's outputs, expanded after the run.
        var patterns: [String] = []
        // A generate step's folder, whose files count as they are after the run.
        var generated: String?
        // The files of a copy step with clean, whose surplus counts as it is after the run.
        var cleaned: [(source: String, target: String)]?
    }

    // A step's key (specs/Build.md#incremental-builds): SHA-256 over the CLI, the step's kind and name, its arguments with the
    // paths relative to the build file, and each of its input and output files with its content hash. keyStart takes the
    // arguments and inputs before the step runs, keyEnd adds the outputs as they are then, so that the key a run records holds
    // the inputs it read. Nil, so that the step runs, for a run step without inputs, an entry that matches nothing and a file
    // that cannot be read, and for a CLI that cannot read its own executable.
    private func keyStart(_ step: BuildFile.Step) -> KeyParts? {
        guard let tool = BuildState.tool else { return nil }
        var key = KeyParts(step: step)
        key.parts = ["ges build key 1", tool, step.kind, step.name]
        var inputs = Swift.Set<String>()
        switch step.model {
        case .gesBuild_Run:
            if step.files.isEmpty { return nil }
            let (files, errors) = expand(step.files, [])
            if !errors.isEmpty { return nil }
            key.parts += ["program", step.program.value, "directory", step.workingDirectory ?? "."]
            for argument in step.arguments { key.parts += ["argument", argument.value] }
            for entry in step.environment { key.parts += ["environment", entry.value] }
            for match in files { inputs.insert(match.path) }
            for pattern in step.outputPatterns {
                key.parts += ["declares", pattern]
                if !BuildGlob.hasWildcard(pattern) {
                    key.outputs.insert(pattern)
                } else {
                    key.patterns.append(pattern)
                }
            }
        case .gesBuild_Copy(let copy):
            let (files, errors) = copyFiles(step)
            if !errors.isEmpty { return nil }
            key.parts += ["folder", step.folderPath!, "clean", copy.clean ? "true" : "false"]
            for (source, target) in files {
                key.parts += ["copy", source, target]
                inputs.insert(source)
                key.outputs.insert(target)
            }
            if copy.clean { key.cleaned = files }
        case .gesBuild_Headers(let headers):
            let (files, errors) = headerFiles(step, headers)
            if !errors.isEmpty { return nil }
            key.parts += ["within", String(headers.within), "tracked", headers.tracked ? "true" : "false"]
            for line in step.lines { key.parts += ["line", line.value] }
            inputs.formUnion(files)
        default:
            var errors: [BuildFile.Diagnostic] = []
            var fileCount = 0
            var schemaCount = 0
            from = directory
            let invocations = invocations(step, plan: false, &errors, &fileCount, &schemaCount)
            from = current
            if !errors.isEmpty { return nil }
            for invocation in invocations {
                key.parts += ["command", String(invocation.arguments.count)] + invocation.arguments
                guard let output = invocation.output else { continue }
                key.parts += ["output", output]
                key.outputs.insert(output)
            }
            var visited: [String] = []
            addSources(step, &inputs, &visited)
            if !step.files.isEmpty {
                for match in expand(step.files, step.exclude).files { inputs.insert(match.path) }
            }
            if case .gesBuild_Generate = step.model, let folder = step.folderPath { key.generated = folder }
        }
        for input in BuildState.sorted(inputs) {
            guard BuildState.addFile(&key.parts, "input", input, BuildGlob.join(directory, input), follow: true) else { return nil }
        }
        return key
    }

    private func keyEnd(_ key: KeyParts?) -> String? {
        guard let key else { return nil }
        var parts = key.parts
        var outputs = key.outputs
        for pattern in key.patterns {
            for match in BuildGlob.expand(directory, pattern) { outputs.insert(match) }
        }
        if let folder = key.generated {
            outputs.insert(folder + "/.ges-generated.json")
            for name in Self.snapshot(BuildGlob.join(directory, folder)).keys { outputs.insert(BuildGlob.normalize(folder + "/" + name)) }
        }
        for output in BuildState.sorted(outputs) {
            guard BuildState.addFile(&parts, "output", output, BuildGlob.join(directory, output)) else { return nil }
        }
        if let files = key.cleaned {
            let folder = key.step.folderPath!
            for path in Self.surplus(BuildGlob.join(directory, folder), folder, kept(key.step, files)) { parts += ["surplus", path] }
        }
        return BuildState.digest(parts)
    }

    // The sources of a step's set and, for a generate step, those of the steps whose schemas or models it uses.
    private func addSources(_ step: BuildFile.Step, _ inputs: inout Swift.Set<String>, _ visited: inout [String]) {
        if visited.contains(where: { BuildGlob.same($0, step.name) }) { return }
        visited.append(step.name)
        if let set = step.set {
            for source in expand(file.setInputs(set), []).files { inputs.insert(source.path) }
        }
        guard case .gesBuild_Generate(let generate) = step.model else { return }
        for used in (generate.useModels ?? []) + (generate.useSchemas.map { [$0] } ?? []) {
            if let other = file.findStep(used) { addSources(other, &inputs, &visited) }
        }
    }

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
        // The declarations of the set that a check or compilation gives its sources; an empty text says that a list is empty.
        let declarations = schemas + Self.imports("--import", step.imports) + Self.imports("--open", step.open) + (level(of: step).map { ["--messages", $0.rawValue] } ?? [])
        var invocations: [Invocation] = []
        switch step.model {
        case .gesBuild_Generate(let generate):
            invocations.append(self.generate(step, generate, setFiles))
        case .gesBuild_Layout(let layout):
            var arguments = ["schema", "layout"] + setFiles
            Self.addSelection(&arguments, layout)
            addParameters(&arguments, step, setFiles, layout.model != nil ? nil : layout, nil)
            invocations.append(Invocation(arguments: arguments, output: step.outputPath, printed: true))
        case .gesBuild_Hash(let hash):
            var arguments = ["schema", "hash"] + setFiles + ["--root", hash.root]
            addParameters(&arguments, step, setFiles, nil, hash.root)
            invocations.append(Invocation(arguments: arguments, output: step.outputPath, printed: true, redirect: true))
        case .gesBuild_Schemas:
            invocations.append(Invocation(arguments: ["schema", "check"] + setFiles + ["-q"]))
        case .gesBuild_Documents(let documents):
            invocations.append(Invocation(arguments: ["document", "check"] + files + schemas + setParameters(step, schemas) + Self.stores(documents.stores) + ["-q"]))
        case .gesBuild_Scripts(let scripts):
            if scripts.together {
                invocations.append(Invocation(arguments: ["check"] + files + declarations + ["-q"]))
            } else {
                for source in files { invocations.append(Invocation(arguments: ["check", source] + declarations + ["-q"])) }
            }
        case .gesBuild_Compile(let compile):
            let options = declarations + (compile.debug ? [] : ["--no-debug"]) + ["-q"]
            if compile.together {
                invocations.append(Invocation(arguments: ["compile"] + files + options, output: step.outputPath))
            } else {
                for input in inputs {
                    let below = input.base == "." ? input.path : String(decoding: input.path.utf8.dropFirst(input.base.utf8.count + 1), as: UTF8.self)
                    var stem = below
                    if let dot = below.lastIndex(of: "."), below[dot...].firstIndex(of: "/") == nil { stem = String(below[..<dot]) }
                    invocations.append(Invocation(arguments: ["compile", show(input.path)] + options, output: BuildGlob.normalize(step.folderPath! + "/" + stem + ".gesb")))
                }
            }
        case .gesBuild_Export(let export):
            invocations.append(Invocation(arguments: ["store", "export"] + files + schemas + Self.stores(export.stores), output: step.outputPath))
        case .gesBuild_Run, .gesBuild_Copy, .gesBuild_Headers:
            break
        }
        return invocations
    }

    private static func imports(_ option: String, _ entries: [BuildFile.Text]?) -> [String] {
        guard let entries else { return [] }
        return entries.isEmpty ? [option, ""] : entries.flatMap { [option, $0.value] }
    }

    // Every parameter value of the step's set, which its documents are checked with; none without schemas.
    private func setParameters(_ step: BuildFile.Step, _ schemas: [String]) -> [String] {
        guard !schemas.isEmpty, let set = step.set, let values = parameters[set] else { return [] }
        return Self.sortedNames(values).flatMap { ["--param", $0.0 + "=" + $0.1] }
    }

    private static func stores(_ stores: [String]?) -> [String] { (stores ?? []).flatMap { ["--store", $0.hasPrefix("@") ? $0 : "@" + $0] } }

    private static func addSelection(_ arguments: inout [String], _ selection: any Build.GesBuild_RootSelection) {
        for root in selection.roots ?? [] { arguments += ["--root", root] }
        if selection.allRoots == true { arguments.append("--all-roots") }
        if let wire = selection.wire { arguments += ["--wire", wire] }
        if let model = selection.model { arguments += ["--model", model] }
    }

    private static let messageFindings = [GesDiagnosticCodes.validateUnreachableHandler, GesDiagnosticCodes.validateUndeliverableSend].map { " warning \($0): " }

    // How a scripts or compile step judges messages, or nil where the file leaves it to the commands.
    private func level(of step: BuildFile.Step) -> Build.GesBuild_Messages? { step.messages ?? file.model.defaults?.messages }

    // The parameter values of the step's set that its roots, a selection or one root, reach, in name order; model code,
    // without either, takes none. Without a set that reads, every value is passed, and the command reports the schema error.
    private func addParameters(_ arguments: inout [String], _ step: BuildFile.Step, _ setFiles: [String], _ selection: (any Build.GesBuild_RootSelection)?, _ root: String?) {
        guard selection != nil || root != nil, let set = step.set, let values = parameters[set], !values.isEmpty else { return }
        var schemaSet: GesSchemaSet?
        var roots: [String] = []
        do {
            let sources = try setFiles.map { GesSchemaSource(name: $0, text: try ToolFiles.source(BuildGlob.join(from, $0))) }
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
        if let output = step.outputPath { return Invocation(arguments: arguments, output: output, printed: true) }
        arguments += ["-d", show(step.folderPath!)]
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
        var findings = ""
        var outdated: [String] = []
        var written = 0
        var failed = false
        var before: [String: [UInt8]]?
        var folder: String?
        var shownFolder = ""
        if case .gesBuild_Generate = step.model, let generated = step.folderPath {
            folder = BuildGlob.join(directory, generated)
            shownFolder = show(generated)
            before = Self.snapshot(folder!)
        }
        var outputs: [String] = []
        var listErrors = Set<String>()
        for invocation in invocations {
            if let duplicate = invocation.output {
                if outputs.contains(where: { BuildGlob.same($0, duplicate) }) {
                    findings += format(BuildFile.Diagnostic(offset: step.filesOffset, code: "build.outputConflict", message: "\(step.title) writes '\(duplicate)' for two of its files.")) + "\n"
                    failed = true
                    continue
                }
                outputs.append(duplicate)
            }
            var arguments = invocation.arguments
            var temporaryPath: String?
            if invocation.output != nil && !invocation.printed {
                gate.lock()
                if temporary == nil { temporary = (NSTemporaryDirectory() as NSString).appendingPathComponent("ges-build-" + UUID().uuidString) }
                let folder = temporary!
                gate.unlock()
                try? FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)
                temporaryPath = (folder as NSString).appendingPathComponent("output")
                arguments += ["-o", temporaryPath!]
            }
            let (code, output, error) = invoke(arguments)
            if code != 0 {
                let lines = error.split(separator: "\n").map(String.init)
                if folder != nil && check && !lines.isEmpty && lines.allSatisfy({ $0.hasPrefix("error cli.outdated: ") }) {
                    outdated += lines
                } else {
                    // Every file the step checks reports an error in imports or open again, and every step with the schemas one in them.
                    let sources =
                        arguments[0] == "schema"
                        ? Array(arguments.dropFirst(2).prefix { !$0.hasPrefix("-") }) : arguments.indices.dropFirst().filter { arguments[$0 - 1] == "--schema" }.map { arguments[$0] }
                    let schemas = sources.map { $0 + "(" }
                    for line in lines {
                        let isNew =
                            schemas.contains { line.hasPrefix($0) }
                            ? schemaErrors.insert(line).inserted : !(line.hasPrefix("imports(") || line.hasPrefix("open(")) || listErrors.insert(line).inserted
                        if isNew { findings += line + "\n" }
                    }
                    failed = true
                }
                continue
            }
            findings += error
            if !error.isEmpty { printedWarnings = true }
            guard let relative = invocation.output else { continue }
            let bytes: [UInt8]
            if let temporaryPath {
                guard let data = FileManager.default.contents(atPath: temporaryPath) else {
                    findings += "error cli.io: \(temporaryPath) was not written.\n"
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
                    findings += "error cli.io: \(error.localizedDescription)\n"
                    failed = true
                }
            }
        }
        io.write(findings, toError: true)
        if level(of: step) == nil, Self.messageFindings.contains(where: { findings.contains($0) }) { judgedMessages = true }
        if failed {
            io.line("\(step.title): failed.", toError: true)
            return .failed
        }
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
                let shown = show(step.folderPath!)
                report = written == 0 ? "\(shown) unchanged (\(Self.count(invocations.count, "file")))" : "\(Self.count(written, "file")) written to \(shown)"
            default: report = "\(show(invocations[0].output!)) \(written == 0 ? "unchanged" : "written")"
            }
        }
        io.line("\(step.title): \(report).")
        return .done
    }

    // Ctrl-C: stops the running program with everything it started, removes the temporary folder and exits with 130. It waits
    // for the killed program, so that it has ended when the CLI exits; a wait of the run step that has reaped it already ends
    // at once.
    private func interrupt() {
        gate.lock()
        ges_build_kill(program)
        if program > 0 {
            var code: Int32 = 0
            _ = ges_build_wait(program, &code)
        }
        removeTemporary()
        fflush(nil)
        _exit(130)
    }

    private func removeTemporary() {
        if let temporary { try? FileManager.default.removeItem(atPath: temporary) }
    }

    // Prints diagnostics of a step and its failed line.
    private func fail(_ step: BuildFile.Step, _ errors: [BuildFile.Diagnostic]) -> Outcome {
        for error in errors { io.line(format(error), toError: true) }
        io.line("\(step.title): failed.", toError: true)
        return .failed
    }

    // Runs a run step's program (specs/Build.md#run-steps): without a shell, in its directory with its environment entries over
    // the inherited ones and standard input from the null device, each line of its output prefixed with the step's name on the
    // stream it was written to. A non-zero exit code fails the step.
    private func runProgram(_ step: BuildFile.Step) -> Outcome {
        let (_, errors) = expand(step.files, [])
        if !errors.isEmpty { return fail(step, errors) }
        let working = step.workingDirectory.map { BuildGlob.join(directory, $0) } ?? directory
        var isDirectory: ObjCBool = false
        guard FileManager.default.fileExists(atPath: working, isDirectory: &isDirectory), isDirectory.boolValue else {
            let offset = BuildFile.start(BuildFile.field(step.node, "directory"), step.node)
            return fail(step, [BuildFile.Diagnostic(offset: offset, code: "build.noMatch", message: "\(step.title): the directory '\(step.workingDirectory ?? ".")' does not exist.")])
        }
        let (resolved, problem) = Self.resolveProgram(step.program.value, working)
        guard let resolved else {
            return fail(step, [BuildFile.Diagnostic(offset: step.program.offset, code: "build.programNotFound", message: "\(step.title): \(problem!)")])
        }
        var environment = ProcessInfo.processInfo.environment
        for entry in step.environment {
            let separator = entry.value.firstIndex(of: "=")!
            environment[String(entry.value[..<separator])] = String(entry.value[entry.value.index(after: separator)...])
        }
        io.line("\(step.title): \(Self.commandLine(step))")
        let argv = ([step.program.value] + step.arguments.map(\.value)).map { strdup($0) } + [nil]
        let envp = environment.map { strdup($0.key + "=" + $0.value) } + [nil]
        defer {
            for pointer in argv { free(pointer) }
            for pointer in envp { free(pointer) }
        }
        var pid: Int32 = 0
        var output: Int32 = -1
        var error: Int32 = -1
        gate.lock()
        let failure = ges_build_spawn(resolved, argv, envp, working, &pid, &output, &error)
        if failure == 0 { program = pid }
        gate.unlock()
        if failure != 0 {
            let reason = String(cString: strerror(failure))
            return fail(step, [BuildFile.Diagnostic(offset: step.program.offset, code: "build.programNotFound", message: "\(step.title): '\(step.program.value)' does not start: \(reason)")])
        }
        Self.pump(output, error, step.name + " | ") { line, toError in self.io.line(line, toError: toError) }
        var code: Int32 = 0
        _ = ges_build_wait(pid, &code)
        gate.lock()
        program = 0
        gate.unlock()
        if cancelled { return .failed }
        if code != 0 {
            io.line("\(step.title): failed with exit code \(code).", toError: true)
            return .failed
        }
        io.line("\(step.title): done.")
        return .done
    }

    // Writes the lines of a program's standard output and error with a prefix until both end: split at `\n`, one `\r` before
    // it removed, decoded as UTF-8 with replacement characters; a last line without `\n` too.
    static func pump(_ output: Int32, _ error: Int32, _ prefix: String, _ write: (String, Bool) -> Void) {
        var lines: [[UInt8]] = [[], []]

        func emit(_ index: Int) {
            var line = lines[index]
            if line.last == 13 { line.removeLast() }
            write(prefix + String(decoding: line, as: UTF8.self), index == 1)
            lines[index].removeAll(keepingCapacity: true)
        }

        drain(output, error) { index, bytes in
            for byte in bytes {
                if byte == 10 { emit(index) } else { lines[index].append(byte) }
            }
            if bytes.isEmpty && !lines[index].isEmpty { emit(index) }
        }
    }

    // Reads a program's standard output (0) and error (1) as they arrive until both end, each end given as no bytes.
    private static func drain(_ output: Int32, _ error: Int32, _ receive: (Int, ArraySlice<UInt8>) -> Void) {
        var descriptors = [output, error]
        var buffer = [UInt8](repeating: 0, count: 8192)
        while descriptors[0] >= 0 || descriptors[1] >= 0 {
            var readyOutput: Int32 = 0
            var readyError: Int32 = 0
            if ges_build_poll(descriptors[0], descriptors[1], &readyOutput, &readyError) != 0 { break }
            let ready = [readyOutput, readyError]
            for index in 0..<2 where ready[index] != 0 {
                let count = buffer.withUnsafeMutableBytes { ges_build_read(descriptors[index], $0.baseAddress, UInt($0.count)) }
                receive(index, buffer[0..<max(count, 0)])
                if count <= 0 {
                    close(descriptors[index])
                    descriptors[index] = -1
                }
            }
        }
    }

    // The file a program runs from: a name with a `/` relative to the working directory, a bare name the first match in PATH;
    // nil with the reason when there is none.
    static func resolveProgram(_ program: String, _ working: String) -> (path: String?, problem: String?) {
        if program.contains("/") {
            let path = BuildGlob.join(working, BuildGlob.normalize(program))
            if isProgram(path) { return (path, nil) }
            return (nil, FileManager.default.fileExists(atPath: path) ? "'\(program)' is not executable." : "'\(program)' does not exist.")
        }
        for entry in (ProcessInfo.processInfo.environment["PATH"] ?? "").split(separator: ":") {
            let candidate = BuildGlob.absolute(String(entry) + "/" + program)
            if isProgram(candidate) { return (candidate, nil) }
        }
        return (nil, "'\(program)' is no program on PATH.")
    }

    private static func isProgram(_ path: String) -> Bool {
        var isDirectory: ObjCBool = false
        return FileManager.default.fileExists(atPath: path, isDirectory: &isDirectory) && !isDirectory.boolValue && access(path, X_OK) == 0
    }

    // The files a copy step copies and where: each match of its files, less the excluded ones and those inside its folder, below
    // its base or its pattern's literal directory. Errors when an entry matches nothing, a file lies outside the base or two
    // files land on one path.
    private func copyFiles(_ step: BuildFile.Step) -> (files: [(source: String, target: String)], errors: [BuildFile.Diagnostic]) {
        var (matches, errors) = expand(step.files, step.exclude)
        var files: [(source: String, target: String)] = []
        let folder = step.folderPath!
        matches.removeAll { BuildGlob.isWithin($0.path, folder) }
        if errors.isEmpty && matches.isEmpty {
            errors.append(BuildFile.Diagnostic(offset: step.filesOffset, code: "build.noMatch", message: "The files of \(step.title) match no file that exclude leaves."))
        }
        for match in matches {
            let below = step.base ?? match.base
            guard BuildGlob.isWithin(match.path, below), !BuildGlob.same(match.path, below) else {
                let offset = BuildFile.start(BuildFile.field(step.node, "base"), step.node)
                errors.append(BuildFile.Diagnostic(offset: offset, code: "build.invalidStep", message: "\(step.title): '\(match.path)' is not inside its base '\(below)'."))
                continue
            }
            let relative = below == "." ? match.path : String(decoding: match.path.utf8.dropFirst(below.utf8.count + 1), as: UTF8.self)
            let target = BuildGlob.normalize(folder + "/" + relative)
            if files.contains(where: { BuildGlob.same($0.target, target) }) {
                errors.append(BuildFile.Diagnostic(offset: step.filesOffset, code: "build.outputConflict", message: "\(step.title) copies two files to '\(target)'."))
                continue
            }
            files.append((match.path, target))
        }
        return (files, errors)
    }

    // Copies the files whose bytes or permissions differ, and with clean removes what no copy step into the folder copies; under
    // --check compares instead.
    private func copy(_ step: BuildFile.Step, _ copy: Build.GesBuild_Copy) -> Outcome {
        let (files, errors) = copyFiles(step)
        if !errors.isEmpty { return fail(step, errors) }
        let folder = step.folderPath!
        var outdated: [String] = []
        var copied = 0
        var removed = 0
        do {
            for (source, target) in files {
                let sourcePath = BuildGlob.join(directory, source)
                let targetPath = BuildGlob.join(directory, target)
                let bytes = try Data(contentsOf: URL(fileURLWithPath: sourcePath))
                let existing = FileManager.default.contents(atPath: targetPath)
                if let existing, existing == bytes, Self.mode(sourcePath) == Self.mode(targetPath) { continue }
                if check {
                    outdated.append("error cli.outdated: \(show(target)) \(existing != nil ? "differs from \(show(source))" : "does not exist").")
                    continue
                }
                try ToolFiles.write(bytes, to: targetPath)
                if let mode = Self.mode(sourcePath) { try FileManager.default.setAttributes([.posixPermissions: mode], ofItemAtPath: targetPath) }
                copied += 1
            }
            if copy.clean {
                let root = BuildGlob.join(directory, folder)
                for path in Self.surplus(root, folder, kept(step, files)) {
                    if check {
                        outdated.append("error cli.outdated: \(show(path)) is not copied.")
                    } else {
                        try FileManager.default.removeItem(atPath: BuildGlob.join(directory, path))
                        removed += 1
                    }
                }
                if !check { Self.removeEmptyDirectories(root) }
            }
        } catch {
            io.line("error cli.io: \(error.localizedDescription)", toError: true)
            io.line("\(step.title): failed.", toError: true)
            return .failed
        }
        if !outdated.isEmpty {
            io.line("\(step.title): outdated (\(Self.count(outdated.count, "file"))).", toError: true)
            for line in outdated { io.line(line, toError: true) }
            return .outdated
        }
        let shown = show(folder)
        io.line(
            copied == 0 && removed == 0
                ? "\(step.title): \(shown) unchanged (\(Self.count(files.count, "file")))."
                : "\(step.title): \(Self.count(copied, "file")) copied to \(shown)\(removed > 0 ? ", \(removed) removed" : "")."
        )
        return .done
    }

    // The files a headers step checks, in scalar order: each match of its files, less the excluded ones, with tracked only of the
    // files that git tracks and that exist, when git gives their list. Errors when an entry matches nothing.
    private func headerFiles(_ step: BuildFile.Step, _ headers: Build.GesBuild_Headers) -> (files: [String], errors: [BuildFile.Diagnostic]) {
        var files: [String] = []
        var errors: [BuildFile.Diagnostic] = []
        if headers.tracked, let tracked = trackedFiles() {
            let inputs = step.files.map { (input: $0, segments: BuildGlob.segments($0.pattern), wildcard: BuildGlob.hasWildcard($0.pattern), rooted: $0.pattern.hasPrefix("/")) }
            let exclude = step.exclude.map { BuildGlob.segments($0) }
            var matched = [Bool](repeating: false, count: inputs.count)
            for name in tracked {
                var found: String?
                let relative = BuildGlob.segments(name)
                for (index, input) in inputs.enumerated() {
                    let path = input.rooted ? BuildGlob.join(directory, name) : name
                    let segments = input.rooted ? BuildGlob.segments(path) : relative
                    if !BuildGlob.matches(input.segments, segments) { continue }
                    // A deleted file matches nothing. A name that is no UTF-8 names no file here and stays, so that it is reported.
                    let full = BuildGlob.join(directory, name)
                    var isDirectory: ObjCBool = false
                    if !name.unicodeScalars.contains("\u{FFFD}") {
                        guard FileManager.default.fileExists(atPath: full, isDirectory: &isDirectory), !isDirectory.boolValue, !input.wildcard || !BuildGlob.isLink(full) else { continue }
                    }
                    matched[index] = true
                    if found == nil && !exclude.contains(where: { BuildGlob.matches($0, segments) }) { found = path }
                }
                if let found { files.append(found) }
            }
            for (index, input) in inputs.enumerated() where !matched[index] && !input.input.optional {
                errors.append(
                    BuildFile.Diagnostic(
                        offset: input.input.offset,
                        code: "build.noMatch",
                        message: "'\(input.input.pattern)' matches no file that git tracks; write [optional: '\(input.input.pattern)'] if it may be missing."
                    )
                )
            }
        } else {
            let (matches, missing) = expand(step.files, step.exclude)
            files = matches.map(\.path)
            errors = missing
        }
        if errors.isEmpty && files.isEmpty {
            errors.append(BuildFile.Diagnostic(offset: step.filesOffset, code: "build.noMatch", message: "The files of \(step.title) match no file that exclude leaves."))
        }
        return (files.sorted(by: GesText.scalarLess), errors)
    }

    // The files that git tracks below the build file's directory, or nil without git or a repository that it reads; asked once
    // per step. The repository may be a foreign one, so nothing that its configuration names may start: a file system monitor
    // is switched off, and the objects of a partial clone that a sparse index lacks are not fetched, since a fetch starts the
    // programs of the remote (GIT_NO_LAZY_FETCH, and GIT_ALLOW_PROTOCOL for git before 2.45).
    private func trackedFiles() -> [String]? {
        if askedGit { return tracked }
        askedGit = true
        tracked = nil
        guard let git = Self.resolveProgram("git", directory).path else { return nil }
        var environment = ProcessInfo.processInfo.environment
        environment["GIT_NO_LAZY_FETCH"] = "1"
        environment["GIT_ALLOW_PROTOCOL"] = "none"
        let command: [String] = ["git", "-c", "core.fsmonitor=false", "ls-files", "-z"]
        let argv = command.map { strdup($0) } + [nil]
        let envp = environment.map { strdup($0.key + "=" + $0.value) } + [nil]
        defer {
            for pointer in argv { free(pointer) }
            for pointer in envp { free(pointer) }
        }
        var pid: Int32 = 0
        var output: Int32 = -1
        var error: Int32 = -1
        gate.lock()
        let failure = isCancelled ? ECANCELED : ges_build_spawn(git, argv, envp, directory, &pid, &output, &error)
        if failure == 0 { program = pid }
        gate.unlock()
        if failure != 0 { return nil }
        var list: [UInt8] = []
        Self.drain(output, error) { index, bytes in
            if index == 0 { list += bytes }
        }
        var code: Int32 = 0
        _ = ges_build_wait(pid, &code)
        gate.lock()
        program = 0
        gate.unlock()
        if code != 0 { return nil }
        // A file in conflict is listed once per version, one after the other.
        var names: [String] = []
        for bytes in list.split(separator: 0) {
            let name = String(decoding: bytes, as: UTF8.self)
            if names.last.map({ BuildGlob.same($0, name) }) != true { names.append(name) }
        }
        tracked = names
        return names
    }

    private static func firstLines(_ within: Int) -> String { within == 1 ? "the first line" : "the first \(within) lines" }

    // Checks the files of a headers step and prints one finding for each that does not hold the header.
    private func checkHeaders(_ step: BuildFile.Step, _ headers: Build.GesBuild_Headers) -> Outcome {
        let (files, errors) = headerFiles(step, headers)
        if cancelled { return .failed }
        if !errors.isEmpty { return fail(step, errors) }
        if headers.tracked && tracked == nil { missedGit = true }
        let lines = step.lines.map(\.value)
        var failed = false
        for path in files {
            if cancelled { return .failed }
            let data = try? Data(contentsOf: URL(fileURLWithPath: BuildGlob.join(directory, path)))
            guard let finding = data.map({ Self.headerFinding(Array($0), lines, headers.within) }) ?? "cli.io: The file cannot be read." else { continue }
            io.line("\(show(path)): error \(finding)", toError: true)
            failed = true
        }
        if failed {
            io.line("\(step.title): failed.", toError: true)
            return .failed
        }
        io.line("\(step.title): \(Self.count(files.count, "file")) checked.")
        return .done
    }

    // Why a file does not hold a header, or nil: of its first lines, those that hold any header line must be as many as the header
    // has and hold one each, in order. Lines end at `\n`, `\r\n` or `\r`; the texts compare byte by byte.
    static func headerFinding(_ bytes: [UInt8], _ lines: [String], _ within: Int) -> String? {
        guard String(bytes: bytes, encoding: .utf8) != nil else { return "cli.invalidEncoding: Expected valid UTF-8." }
        var held = [Bool](repeating: false, count: lines.count)
        var count = 0
        var ordered = true
        var start = 0
        for _ in 0..<within where start < bytes.count {
            let end = bytes[start...].firstIndex { $0 == 10 || $0 == 13 } ?? bytes.count
            let line = bytes[start..<end]
            start = end + (end + 1 < bytes.count && bytes[end] == 13 && bytes[end + 1] == 10 ? 2 : 1)
            var holds: [Int] = []
            for (index, text) in lines.enumerated() where contains(line, Array(text.utf8)) { holds.append(index) }
            if holds.isEmpty { continue }
            for index in holds { held[index] = true }
            if !holds.contains(count) { ordered = false }
            count += 1
        }
        if let missing = held.firstIndex(of: false) { return "build.missingHeader: '\(lines[missing])' is missing in \(firstLines(within))." }
        return ordered && count == lines.count ? nil : "build.missingHeader: The header lines do not stand once each and in order in \(firstLines(within))."
    }

    private static func contains(_ line: ArraySlice<UInt8>, _ text: [UInt8]) -> Bool {
        line.count >= text.count && (line.startIndex...(line.endIndex - text.count)).contains { line[$0] == text[0] && line[$0..<($0 + text.count)].elementsEqual(text) }
    }

    // The files in a copy step's folder that it or another copy step into that folder that runs here copies.
    private func kept(_ step: BuildFile.Step, _ files: [(source: String, target: String)]) -> Swift.Set<String> {
        var kept = Swift.Set(files.map(\.target))
        for other in file.steps where other !== step && other.runsHere && other.kind == "copy" && other.folderPath.map({ BuildGlob.same($0, step.folderPath!) }) == true {
            for (_, target) in copyFiles(other).files { kept.insert(target) }
        }
        return kept
    }

    // The permissions of a file, those of the file a symbolic link finally points to, as File.GetUnixFileMode reads them in the
    // C# CLI: a copy source named as a link gives the permissions of its target, never the link's own.
    private static func mode(_ path: String) -> Int? {
        let resolved = BuildGlob.isLink(path) ? URL(fileURLWithPath: path).resolvingSymlinksInPath().path : path
        return (try? FileManager.default.attributesOfItem(atPath: resolved)[.posixPermissions] as? NSNumber)?.intValue
    }

    // The files and symbolic links below a folder that are not kept, as paths relative to the build file in scalar order; links
    // are never followed.
    private static func surplus(_ root: String, _ folder: String, _ kept: Swift.Set<String>) -> [String] {
        var surplus: [String] = []
        var isDirectory: ObjCBool = false
        guard FileManager.default.fileExists(atPath: root, isDirectory: &isDirectory), isDirectory.boolValue, !BuildGlob.isLink(root) else { return surplus }

        func walk(_ path: String, _ relative: String) {
            for name in (try? FileManager.default.contentsOfDirectory(atPath: path)) ?? [] {
                let entry = (path as NSString).appendingPathComponent(name)
                let child = relative + "/" + name
                var isDirectory: ObjCBool = false
                if !BuildGlob.isLink(entry) && FileManager.default.fileExists(atPath: entry, isDirectory: &isDirectory) && isDirectory.boolValue {
                    walk(entry, child)
                } else if !kept.contains(child) {
                    surplus.append(child)
                }
            }
        }

        walk(root, folder)
        return surplus.sorted(by: GesText.scalarLess)
    }

    // Removes the directories below a folder that hold nothing, deepest first; the folder itself stays.
    private static func removeEmptyDirectories(_ folder: String) {
        for name in (try? FileManager.default.contentsOfDirectory(atPath: folder)) ?? [] {
            let entry = (folder as NSString).appendingPathComponent(name)
            var isDirectory: ObjCBool = false
            guard !BuildGlob.isLink(entry), FileManager.default.fileExists(atPath: entry, isDirectory: &isDirectory), isDirectory.boolValue else { continue }
            removeEmptyDirectories(entry)
            if ((try? FileManager.default.contentsOfDirectory(atPath: entry)) ?? ["?"]).isEmpty { try? FileManager.default.removeItem(atPath: entry) }
        }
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
        captured.errorContext = false
        let code = Tool(io: captured).run(arguments)
        return (code, output, error)
    }
}
