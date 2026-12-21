// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Syntax) import GameEventScriptSyntax
import TerminalSupport

// `launch`: builds a launch's target and starts its processes together (specs/Build.md#launches), with the launch's
// parameters and flags from the command line, their output prefixed with their names, and stops them all when one ends or on
// Ctrl-C or SIGTERM. Without a name it lists the launches of the build file.
extension Tool {
    // A process ready to start, with its texts expanded.
    private struct LaunchPrepared {
        let process: BuildFile.Process
        var path = ""
        let program: String
        let arguments: [String]
        let directory: String?
        let environment: [String]

        // Whether another preparation runs the same command in the same way.
        func sameCommand(_ other: LaunchPrepared) -> Bool {
            path == other.path && program == other.program && arguments == other.arguments && directory == other.directory && environment == other.environment
        }
    }

    // A launch ready to build and start: its file, the context of its build, the processes that run here and the steps of its
    // target (nil without a build).
    private struct LaunchSetup {
        let file: BuildFile
        let display: String
        let launch: BuildFile.Launch
        let context: BuildContext
        let prepared: [LaunchPrepared]
        let selection: [Int]?
        let title: String
    }

    func launch(_ arguments: [String]) throws -> Int {
        if arguments == ["--help"] || arguments == ["-h"] {
            io.line(ToolHelp.launch)
            return 0
        }
        var path: String?
        var name: String?
        var noBuild = false
        var force = false
        var plan = false
        var watch = false
        var variables: [String: String] = [:]
        var options: [String] = []
        var rest: [String] = []
        // The arguments ending in .gesd that directly follow an option `--name`: the value of the launch's parameter name, or
        // else the build file.
        var valued: [(option: Int, name: String, argument: String)] = []
        var lastOption = -1
        var index = 0
        while index < arguments.count {
            let argument = arguments[index]
            if argument == "--" {
                rest = Array(arguments[(index + 1)...])
                break
            }
            if argument == "--help" || argument == "-h" {
                io.line(ToolHelp.launch)
                return 0
            }
            if argument == "--no-build" {
                noBuild = true
            } else if argument == "--force" {
                force = true
            } else if argument == "--plan" {
                plan = true
            } else if argument == "--watch" {
                watch = true
            } else if argument == "--set" {
                guard index + 1 < arguments.count else { throw ToolError.usage("Specify name=value after --set.") }
                index += 1
                let variable = arguments[index]
                guard let separator = variable.firstIndex(of: "="), separator != variable.startIndex else { throw ToolError.usage("A variable is written name=value.") }
                variables[String(variable[..<separator])] = String(variable[variable.index(after: separator)...])
            } else if argument.hasSuffix(".gesd") && !argument.hasPrefix("-") && lastOption >= 0 && lastOption == index - 1 {
                valued.append((options.count, String(options[options.count - 1].dropFirst(2)), argument))
                options.append(argument)
            } else if argument.hasSuffix(".gesd") && !argument.hasPrefix("-") {
                guard path == nil else { throw ToolError.usage("Specify one build file.") }
                path = argument
            } else if argument.hasPrefix("-") {
                guard name != nil else { throw ToolError.usage("Give the launch's name before its option '\(argument)'.") }
                if argument.hasPrefix("--") && argument.count > 2 && !argument.contains("=") { lastOption = index }
                options.append(argument)
            } else if name == nil {
                if argument.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { throw ToolError.usage("The launch's name must not be empty.") }
                name = argument
            } else {
                options.append(argument)
            }
            index += 1
        }
        if watch && plan { throw ToolError.usage("--watch keeps the launch running; it does not go with --plan.") }
        if watch && noBuild { throw ToolError.usage("--watch builds the launch's target again; it does not go with --no-build.") }

        let current = FileManager.default.currentDirectoryPath
        // Without another build file and without build.gesd here, the one .gesd argument after an option is the build file.
        var determined = path != nil
        // The option whose following .gesd argument became the build file.
        var taken: (option: Int, name: String, argument: String)?
        if path == nil && !valued.isEmpty && !FileManager.default.fileExists(atPath: BuildGlob.join(current, "build.gesd")) {
            guard valued.count == 1 else { throw ToolError.usage("Specify one build file.") }
            taken = valued[0]
            path = valued[0].argument
            options.remove(at: valued[0].option)
            valued = []
            determined = true
        }
        var (opened, display, code) = try openBuildFile(path, variables, current)
        guard var file = opened else { return code }
        guard let name else { return listLaunches(file, display) }
        // A .gesd argument after an option that is no parameter of the launch, a flag or an unknown name, is the build file.
        let files = valued.filter { !Self.isParameter(file.findLaunch(name), $0.name) }
        if let first = files.first {
            guard !determined && files.count == 1 else { throw ToolError.usage("Specify one build file.") }
            options.remove(at: first.option)
            path = first.argument
            (opened, display, code) = try openBuildFile(first.argument, variables, current)
            guard let reopened = opened else { return code }
            file = reopened
            if valued.contains(where: { $0.option != first.option && !Self.isParameter(file.findLaunch(name), $0.name) }) { throw ToolError.usage("Specify one build file.") }
        }
        guard let launch = file.findLaunch(name) else {
            io.line("error build.unknownLaunch: \(display) declares no launch '\(name)'.", toError: true)
            return 2
        }
        if let taken, Self.isParameter(launch, taken.name) {
            throw ToolError.usage("\(taken.argument) was taken as the build file, so --\(taken.name) has no value; write --\(taken.name)=\(taken.argument) if it is the value.")
        }
        let (prepared, preparedCode) = try prepareLaunch(file, display, launch, options, rest, noBuild: noBuild, force: force, current)
        guard let setup = prepared else { return preparedCode }
        let context = setup.context

        if plan {
            if let selection = setup.selection { _ = context.plan(selection) }
            for process in launch.processes {
                if let item = setup.prepared.first(where: { $0.process === process }) {
                    io.line("\(process.title): \(context.shellLine(item.environment, item.program, item.arguments, item.directory))")
                } else {
                    io.line(Self.skipLine(process))
                }
            }
            return 0
        }
        if watch {
            let buildFile = path ?? "build.gesd"
            return watchLaunch(setup, buildFile) { [self] in
                guard let result = try? openBuildFile(buildFile, variables, current), let reloaded = result.file else { return nil }
                let shown = result.display
                guard let next = reloaded.findLaunch(name) else {
                    io.line("error build.unknownLaunch: \(shown) declares no launch '\(name)'.", toError: true)
                    return nil
                }
                do {
                    return try prepareLaunch(reloaded, shown, next, options, rest, noBuild: false, force: force, current).setup
                } catch ToolError.usage(let message) {
                    io.line("error cli.usage: \(message) Run 'ges launch --help' for usage.", toError: true)
                    return nil
                } catch {
                    io.report(error)
                    return nil
                }
            }
        }
        if let selection = setup.selection, context.build(selection, setup.title) != 0 { return 1 }
        guard let resolved = resolveLaunch(setup) else { return 1 }
        return startLaunch(context, display, launch, resolved, file.directory)
    }

    // Expands the texts of the launch's processes with its parameters from the command line and selects the steps of its target;
    // nil with the exit code after printing the errors. Throws the usage errors of the parameters.
    private func prepareLaunch(
        _ file: BuildFile,
        _ display: String,
        _ launch: BuildFile.Launch,
        _ options: [String],
        _ rest: [String],
        noBuild: Bool,
        force: Bool,
        _ current: String
    ) throws -> (setup: LaunchSetup?, code: Int) {
        var missing: [BuildFile.Missing] = []
        let values = try Self.launchValues(file, launch, options, &missing)

        let context = BuildContext(file: file, display: display, directory: file.directory, current: current, check: false, keepGoing: false, force: force, io: io)
        let running = launch.processes.filter(\.runsHere)
        let restProcess = launch.processes.first { $0.model.rest } ?? running.first
        var prepared: [LaunchPrepared] = []
        for process in running {
            let program = file.expandLaunch(process.program, values, &missing)
            var expanded: [String] = []
            for argument in process.arguments where !Self.isEmptyParameter(argument.value, values) { expanded.append(file.expandLaunch(argument, values, &missing)) }
            if process === restProcess { expanded += rest }
            let directory = process.directory.map { BuildGlob.normalize(file.expandLaunch($0, values, &missing)) }
            let environment = process.environment.map { file.expandLaunch($0, values, &missing) }
            prepared.append(LaunchPrepared(process: process, program: program, arguments: expanded, directory: directory, environment: environment))
        }
        var diagnostics: [BuildFile.Diagnostic] = []
        var selection: [Int]?
        var title = ""
        if !noBuild, let target = launch.model.build {
            let selected = Self.select(file, [target])
            selection = selected.selection
            title = selected.title
            diagnostics += Self.missingVariables(file, selected.selection, false)
        }
        Self.addMissing(file, missing, &diagnostics)
        if context.report(diagnostics) { return (nil, 1) }
        if let selection {
            let bound = context.bindParameters(selection, [])
            if bound != 0 { return (nil, bound) }
        }
        return (LaunchSetup(file: file, display: display, launch: launch, context: context, prepared: prepared, selection: selection, title: title), 0)
    }

    // The prepared processes with their programs resolved, which happens after the build; nil after printing the errors of a
    // missing directory or program.
    private func resolveLaunch(_ setup: LaunchSetup) -> [LaunchPrepared]? {
        let file = setup.file
        var resolved: [LaunchPrepared] = []
        var errors: [BuildFile.Diagnostic] = []
        for var item in setup.prepared {
            let process = item.process
            let working = item.directory.map { BuildGlob.join(file.directory, $0) } ?? file.directory
            var isDirectory: ObjCBool = false
            guard FileManager.default.fileExists(atPath: working, isDirectory: &isDirectory), isDirectory.boolValue else {
                errors.append(
                    BuildFile.Diagnostic(offset: process.directory!.offset, code: "build.noMatch", message: "\(process.title): the directory '\(item.directory ?? ".")' does not exist.")
                )
                continue
            }
            let (path, problem) = BuildContext.resolveProgram(item.program, working)
            guard let path else {
                errors.append(BuildFile.Diagnostic(offset: process.program.offset, code: "build.programNotFound", message: "\(process.title): \(problem!)"))
                continue
            }
            item.path = path
            resolved.append(item)
        }
        return setup.context.report(errors) ? nil : resolved
    }

    // The values of the launch's parameters by name: a parameter's text from the command line as written, else its default; a
    // flag's value when it is given, else empty. Throws the usage error when an option is unknown, repeated, lacks its value or
    // a parameter without default is not given. Variables without a value that the used texts name go to missing.
    private static func launchValues(_ file: BuildFile, _ launch: BuildFile.Launch, _ options: [String], _ missing: inout [BuildFile.Missing]) throws -> [String: String?] {
        var given: [String: String?] = [:]
        var index = 0
        while index < options.count {
            let option = options[index]
            guard option.hasPrefix("--"), option.count > 2 else { throw ToolError.usage("Unexpected argument '\(option)'; arguments for the processes follow --.") }
            var name = String(option.dropFirst(2))
            var value: String?
            if let separator = name.firstIndex(of: "=") {
                value = String(name[name.index(after: separator)...])
                name = String(name[..<separator])
            }
            guard let parameter = launch.parameters.first(where: { BuildGlob.same($0.name, name) }) else {
                throw ToolError.usage("The launch \(launch.name) has no parameter '\(name)'.")
            }
            if given.keys.contains(where: { BuildGlob.same($0, name) }) { throw ToolError.usage("--\(name) is given twice.") }
            if parameter.flag && value != nil { throw ToolError.usage("The flag --\(name) takes no value.") }
            if !parameter.flag && value == nil {
                guard index + 1 < options.count else { throw ToolError.usage("Specify a value after --\(name).") }
                index += 1
                value = options[index]
            }
            given[name] = .some(value)
            index += 1
        }
        var values: [String: String?] = [:]
        for parameter in launch.parameters {
            if parameter.flag {
                values[parameter.name] = .some(given[parameter.name] != nil ? file.expandLaunch(parameter.value!, nil, &missing) : "")
            } else if let value = given[parameter.name] {
                values[parameter.name] = .some(value)
            } else if let written = parameter.default {
                values[parameter.name] = .some(file.expandLaunch(written, nil, &missing))
            } else {
                throw ToolError.usage("The launch \(launch.name) needs --\(parameter.name) <value>.")
            }
        }
        return values
    }

    // Whether an argument is only `{name}` of a parameter whose value is empty, which leaves it out.
    // Whether the launch has a parameter, not a flag, of this name.
    private static func isParameter(_ launch: BuildFile.Launch?, _ name: String) -> Bool {
        launch?.parameters.first { $0.name.utf8.elementsEqual(name.utf8) }.map { !$0.flag } ?? false
    }

    private static func isEmptyParameter(_ argument: String, _ values: [String: String?]) -> Bool {
        guard argument.count > 2, argument.hasPrefix("{"), argument.hasSuffix("}") else { return false }
        if case .some(.some("")) = values[String(argument.dropFirst().dropLast())] { return true }
        return false
    }

    private static func skipLine(_ process: BuildFile.Process) -> String { "skip \(process.title): only on \(BuildFile.join(process.systems!))." }

    // Lists the launches with their options, the target they build and the processes they start.
    private func listLaunches(_ file: BuildFile, _ display: String) -> Int {
        guard !file.launches.isEmpty else {
            io.line("\(display) declares no launches.")
            return 0
        }
        io.line("Launches in \(display):")
        for launch in file.launches {
            var line = "  " + launch.name
            for parameter in launch.parameters {
                line += parameter.flag ? " [--\(parameter.name)]" : parameter.default == nil ? " --\(parameter.name) <value>" : " [--\(parameter.name) <value>]"
            }
            let processes = launch.processes.map { process in process.systems.map { "\(process.name) (only on \(BuildFile.join($0)))" } ?? process.name }
            line += ": " + (launch.model.build.map { "builds \($0), " } ?? "") + "starts " + processes.joined(separator: ", ") + "."
            io.line(line)
        }
        return 0
    }

    // A process of a watched launch: what it runs, its current run and the event that run's end posts (-1 without a run).
    private final class LaunchSlot {
        var item: LaunchPrepared
        var process: LaunchProcess?
        var id = -1
        // Whether the run ended by itself and was reported.
        var ended = false

        init(_ item: LaunchPrepared) { self.item = item }

        var name: String { item.process.name }
    }

    // `ges launch --watch` (specs/Build.md#watching): builds and starts the processes, then builds the steps whose inputs change
    // again and restarts the processes whose restart steps changed their output, or whose command a changed build file changed.
    // A failed build restarts nothing; a process that ends is reported and the others keep running. SIGINT and SIGTERM stop
    // every process and end the launch with 130 or 143.
    private func watchLaunch(_ setup: LaunchSetup, _ buildFile: String, _ reload: () -> LaunchSetup?) -> Int {
        let events = watchEvents ?? LaunchEvents()
        let output = NSLock()
        let write: (String, Bool) -> Void = { [io] line, toError in
            output.lock()
            io.line(line, toError: toError)
            output.unlock()
        }
        var current = setup
        let target = BuildWatchTarget(current.context)
        ges_launch_handle_signals()
        let sources = [(SIGINT, LaunchEvents.interrupt), (SIGTERM, LaunchEvents.terminate)].map { signal, event in
            let source = DispatchSource.makeSignalSource(signal: signal, queue: .global())
            source.setEventHandler {
                target.cancel()
                events.post(event)
            }
            source.resume()
            return source
        }
        defer {
            for source in sources { source.cancel() }
            ges_launch_restore_signals()
        }
        var slots: [LaunchSlot] = []
        var runs = 0
        // The steps that changed their output since the last successful build, which restarts the processes they concern.
        var changed = Swift.Set<String>()
        var started = false
        // The steps of a failed build, which build again with the next change.
        var retry = Swift.Set<Int>()

        func begin(_ next: LaunchSetup) -> BuildWatch {
            next.context.watching = true
            next.context.changed = []
            return BuildWatch.watching(next.context, next.file, buildFile, next.selection ?? [])
        }

        func restarts(_ item: LaunchPrepared) -> Bool { item.process.model.restart?.contains { changed.contains($0) } ?? false }

        // Starts a slot's process after its line; a program that does not start is reported and starts again with the next
        // successful build.
        func startSlot(_ slot: LaunchSlot) {
            let item = slot.item
            write("\(item.process.title): \(BuildContext.commandLine(item.program, item.arguments))", false)
            var environment: [String: String] = [:]
            for entry in item.environment {
                let separator = entry.firstIndex(of: "=")!
                environment[String(entry[..<separator])] = String(entry[entry.index(after: separator)...])
            }
            let id = runs
            runs += 1
            let directory = current.file.directory
            let (launched, failure) = LaunchProcess.start(
                name: item.process.name,
                path: item.path,
                program: item.program,
                arguments: item.arguments,
                directory: item.directory.map { BuildGlob.join(directory, $0) } ?? directory,
                environment: environment,
                write: write,
                ended: { _ in events.post(id) }
            )
            guard let launched else {
                output.lock()
                _ = current.context.report([
                    BuildFile.Diagnostic(offset: item.process.program.offset, code: "build.programNotFound", message: "\(item.process.title): '\(item.program)' does not start: \(failure!)")
                ])
                output.unlock()
                slot.process = nil
                slot.id = -1
                return
            }
            slot.process = launched
            slot.id = id
            slot.ended = false
        }

        // Starts every process the first time; later restarts those whose restart steps changed or whose command changed, stops
        // those the build file no longer declares and starts those it newly declares.
        func apply(_ resolved: [LaunchPrepared]) {
            if !started {
                started = true
                write("Launch \(current.display), \(current.launch.name): \(resolved.count == 1 ? "1 process" : "\(resolved.count) processes").", false)
                for process in current.launch.processes {
                    guard let item = resolved.first(where: { $0.process === process }) else {
                        write(Self.skipLine(process), false)
                        continue
                    }
                    let slot = LaunchSlot(item)
                    slots.append(slot)
                    startSlot(slot)
                }
                return
            }
            var next: [LaunchSlot] = []
            var restart: [LaunchSlot] = []
            for item in resolved {
                if let slot = slots.first(where: { BuildGlob.same($0.name, item.process.name) }) {
                    if !slot.item.sameCommand(item) || restarts(item) || slot.process == nil { restart.append(slot) }
                    slot.item = item
                    next.append(slot)
                } else {
                    let slot = LaunchSlot(item)
                    restart.append(slot)
                    next.append(slot)
                }
            }
            let removed = slots.filter { slot in !next.contains { $0 === slot } }
            for slot in restart where slot.process != nil { write("process \(slot.name): restarting.", false) }
            let stopping = (restart + removed).filter { $0.process?.finished == false }
            var deferred: [Int] = []
            if !stopping.isEmpty {
                for slot in stopping { slot.id = -1 }
                deferred = Self.stopLaunch(stopping.map { $0.process! }, events, keep: true)
            }
            for slot in removed where slot.process != nil && !slot.ended { write("process \(slot.name): stopped.", false) }
            slots = next
            for event in deferred { events.post(event) }
            if deferred.contains(where: { $0 == LaunchEvents.interrupt || $0 == LaunchEvents.terminate }) { return }
            for slot in next where restart.contains(where: { $0 === slot }) { startSlot(slot) }
        }

        // Builds the steps, then starts or restarts the processes that a successful build concerns.
        func round(_ steps: [Int]?, reloaded: Bool = false) {
            if let steps {
                retry = BuildWatch.run(current.context, steps, current.title)
                changed.formUnion(current.context.changed ?? [])
                current.context.changed = []
                if !retry.isEmpty { return }
            }
            if current.context.cancelled { return }
            if started && !reloaded && !slots.contains(where: { restarts($0.item) }) { return }
            guard let resolved = resolveLaunch(current) else { return }
            apply(resolved)
            changed.removeAll()
        }

        // Stops every process and ends the launch.
        func finish(_ signal: Int) -> Int {
            Self.stopLaunch(slots.compactMap(\.process).filter { !$0.finished }, events)
            for slot in slots where slot.process != nil && !slot.ended { write("process \(slot.name): stopped.", false) }
            return signal == LaunchEvents.interrupt ? 130 : 143
        }

        var watch = begin(current)
        round(current.selection)
        while !current.context.cancelled {
            write(BuildWatch.waiting, false)
            var change: BuildWatch.Change?
            while change == nil {
                let (settled, event) = watch.wait(events)
                if let settled {
                    change = settled
                    break
                }
                if event == LaunchEvents.interrupt || event == LaunchEvents.terminate { return finish(event) }
                guard let slot = slots.first(where: { $0.id == event }), let ended = slot.process else { continue }
                slot.ended = true
                slot.id = -1
                _ = ended.waitForOutput(Date().addingTimeInterval(LaunchProcess.drain))
                write("process \(ended.name): \(Self.ending(ended)).", ended.exitCode != 0 || ended.signal != 0)
            }
            guard let change else { continue }
            if change.buildFile {
                write(BuildWatch.reloading(current.display), false)
                guard let next = reload() else {
                    write(BuildWatch.invalid(current.display), true)
                    continue
                }
                current = next
                target.context = next.context
                watch = begin(next)
                round(next.selection, reloaded: true)
                continue
            }
            write(BuildWatch.rebuilding(current.context, change.files), false)
            round(current.selection.map { BuildWatch.affected(current.file, $0, change.steps.union(retry)) })
        }
        var signal = LaunchEvents.interrupt
        while let pending = events.take(timeout: 0) {
            if pending == LaunchEvents.interrupt || pending == LaunchEvents.terminate {
                signal = pending
                break
            }
        }
        return finish(signal)
    }

    // Starts the processes and waits until one ends or a signal arrives, then stops them all.
    private func startLaunch(_ context: BuildContext, _ display: String, _ launch: BuildFile.Launch, _ prepared: [LaunchPrepared], _ directory: String) -> Int {
        let events = LaunchEvents()
        let output = NSLock()
        let write: (String, Bool) -> Void = { [io] line, toError in
            output.lock()
            io.line(line, toError: toError)
            output.unlock()
        }
        ges_launch_handle_signals()
        let sources = [(SIGINT, LaunchEvents.interrupt), (SIGTERM, LaunchEvents.terminate)].map { signal, event in
            let source = DispatchSource.makeSignalSource(signal: signal, queue: .global())
            source.setEventHandler { events.post(event) }
            source.resume()
            return source
        }
        defer {
            for source in sources { source.cancel() }
            ges_launch_restore_signals()
        }
        write("Launch \(display), \(launch.name): \(prepared.count == 1 ? "1 process" : "\(prepared.count) processes").", false)
        var started: [LaunchProcess] = []
        for process in launch.processes {
            guard let item = prepared.first(where: { $0.process === process }) else {
                write(Self.skipLine(process), false)
                continue
            }
            write("\(process.title): \(BuildContext.commandLine(item.program, item.arguments))", false)
            var environment: [String: String] = [:]
            for entry in item.environment {
                let separator = entry.firstIndex(of: "=")!
                environment[String(entry[..<separator])] = String(entry[entry.index(after: separator)...])
            }
            let index = started.count
            let (launched, failure) = LaunchProcess.start(
                name: process.name,
                path: item.path,
                program: item.program,
                arguments: item.arguments,
                directory: item.directory.map { BuildGlob.join(directory, $0) } ?? directory,
                environment: environment,
                write: write,
                ended: { _ in events.post(index) }
            )
            guard let launched else {
                output.lock()
                _ = context.report([BuildFile.Diagnostic(offset: process.program.offset, code: "build.programNotFound", message: "\(process.title): '\(item.program)' does not start: \(failure!)")])
                output.unlock()
                Self.stopLaunch(started, events)
                for other in started { write("process \(other.name): stopped.", false) }
                return 1
            }
            started.append(launched)
        }
        if started.isEmpty { return 0 }

        let first = events.take()
        let ended = first >= 0 ? started[first] : nil
        if let ended {
            _ = ended.waitForOutput(Date().addingTimeInterval(LaunchProcess.drain))
            write("process \(ended.name): \(Self.ending(ended)).", ended.exitCode != 0 || ended.signal != 0)
        }
        Self.stopLaunch(started, events)
        for process in started where process !== ended { write("process \(process.name): stopped.", false) }
        guard let ended else { return first == LaunchEvents.interrupt ? 130 : 143 }
        if ended.exitCode == 0 && ended.signal == 0 { return 0 }
        write("\(display): error build.processEnded: Launch \(launch.name) stopped: process \(ended.name) \(Self.ending(ended)).", true)
        return ended.signal != 0 ? 1 : Int(ended.exitCode)
    }

    private static func ending(_ process: LaunchProcess) -> String { process.signal != 0 ? "ended by signal \(process.signal)" : "ended with exit code \(process.exitCode)" }

    // Stops every process with everything it started: SIGINT, after the grace period SIGTERM, after another SIGKILL, at once on a
    // second Ctrl-C. Returns the events that arrived meanwhile when keep is set; otherwise they are dropped.
    @discardableResult
    private static func stopLaunch(_ processes: [LaunchProcess], _ events: LaunchEvents, keep: Bool = false) -> [Int] {
        let start = Date()
        var stage = 0
        var deferred: [Int] = []

        func escalate(_ signal: Int32, _ next: Int) {
            for process in processes { process.send(signal) }
            stage = max(stage, next)
        }

        escalate(SIGINT, 0)
        while !processes.allSatisfy({ $0.ended && (stage == 2 || !$0.running) }) {
            if let event = events.take(timeout: 0.05) {
                if event == LaunchEvents.interrupt { escalate(SIGKILL, 2) }
                if keep { deferred.append(event) }
                continue
            }
            let elapsed = Date().timeIntervalSince(start)
            if stage == 0 && elapsed >= LaunchProcess.grace {
                escalate(SIGTERM, 1)
            } else if stage == 1 && elapsed >= LaunchProcess.grace * 2 {
                escalate(SIGKILL, 2)
            }
        }
        let deadline = Date().addingTimeInterval(LaunchProcess.drain)
        for process in processes { _ = process.waitForOutput(deadline) }
        return deferred
    }
}

// What a running launch waits for: a process that ended (its index), or a signal to the CLI.
final class LaunchEvents {
    static let interrupt = -2
    static let terminate = -15

    private let condition = NSCondition()
    private var events: [Int] = []

    func post(_ event: Int) {
        condition.lock()
        events.append(event)
        condition.signal()
        condition.unlock()
    }

    // The next event, waiting for it at most timeout seconds (nil: without limit).
    func take(timeout: TimeInterval? = nil) -> Int? {
        let deadline = timeout.map { Date().addingTimeInterval($0) }
        condition.lock()
        defer { condition.unlock() }
        while events.isEmpty {
            if let deadline {
                if !condition.wait(until: deadline) && events.isEmpty { return nil }
            } else {
                condition.wait()
            }
        }
        return events.removeFirst()
    }

    func take() -> Int { take(timeout: nil)! }
}

// A running process of `ges launch` (specs/Build.md#launches): started without a shell in a process group of its own, with
// standard input from the null device, the default dispositions of the signals the CLI handles and each line of its output
// written with its name before it on the stream it was written to, so that a signal to the group reaches everything it
// started and the terminal's Ctrl-C reaches only the CLI, which forwards it.
final class LaunchProcess {
    // The grace periods of stopping: SIGINT, then SIGTERM after the first, then SIGKILL after the second.
    static let grace: TimeInterval = 5
    // How long the output of ended processes may take to end, for processes they started that keep it open.
    static let drain: TimeInterval = 1

    let name: String
    private let pid: Int32
    private let output = DispatchGroup()
    private let lock = NSLock()
    private var isEnded = false
    private var isFinished = false
    private var code: Int32 = 0
    private var endingSignal: Int32 = 0

    private init(name: String, pid: Int32) {
        self.name = name
        self.pid = pid
    }

    var ended: Bool { locked { isEnded } }

    // The exit code, or 0 when a signal ended the process.
    var exitCode: Int32 { locked { code } }

    // The signal that ended the process, or 0 when it exited.
    var signal: Int32 { locked { endingSignal } }

    // Whether the process has ended and its group was seen empty: its id may then belong to another process group, so it is
    // never signalled again.
    var finished: Bool { locked { isFinished } }

    // Whether a process of its group still runs; never once the process has finished.
    var running: Bool { !probe() }

    // How often the group of an ended process is checked until it is empty.
    private static let groupPoll: useconds_t = 50_000

    // Whether the process has finished: it has ended and no process of its group runs any more. Before it has, a process of
    // its group still runs or the process is not yet reaped, so no other process group can have its id.
    private func probe() -> Bool {
        locked {
            if !isFinished && isEnded && ges_launch_group_runs(pid) == 0 { isFinished = true }
            return isFinished
        }
    }

    private func locked<T>(_ body: () -> T) -> T {
        lock.lock()
        defer { lock.unlock() }
        return body()
    }

    // Starts a program, whose path is resolved, with its arguments in a working directory with environment entries over the
    // inherited ones; ended runs on another thread once the process has ended. Nil with the reason when it does not start.
    static func start(
        name: String,
        path: String,
        program: String,
        arguments: [String],
        directory: String,
        environment overrides: [String: String],
        write: @escaping (String, Bool) -> Void,
        ended: @escaping (LaunchProcess) -> Void
    ) -> (LaunchProcess?, String?) {
        var environment = ProcessInfo.processInfo.environment
        for (variable, value) in overrides { environment[variable] = value }
        let argv = ([program] + arguments).map { strdup($0) } + [nil]
        let envp = environment.sorted { GesText.scalarLess($0.key, $1.key) }.map { strdup($0.key + "=" + $0.value) } + [nil]
        defer {
            for pointer in argv { free(pointer) }
            for pointer in envp { free(pointer) }
        }
        var pid: Int32 = 0
        var outputDescriptor: Int32 = -1
        var errorDescriptor: Int32 = -1
        let failure = ges_build_spawn(path, argv, envp, directory, &pid, &outputDescriptor, &errorDescriptor)
        if failure != 0 { return (nil, String(cString: strerror(failure))) }
        let process = LaunchProcess(name: name, pid: pid)
        let (spawned, output, error) = (pid, outputDescriptor, errorDescriptor)
        process.output.enter()
        detach {
            BuildContext.pump(output, error, name + " | ", write)
            process.output.leave()
        }
        detach {
            var code: Int32 = 0
            var signal: Int32 = 0
            _ = ges_launch_wait(spawned, &code, &signal)
            process.locked {
                process.code = code
                process.endingSignal = signal
                process.isEnded = true
            }
            _ = process.probe()
            ended(process)
            // Watches the group of an ended process until it is empty, from when on its id is no longer signalled.
            while !process.probe() { usleep(groupPoll) }
        }
        return (process, nil)
    }

    // Runs a body on a thread of its own, which may block in a system call.
    private static func detach(_ body: @escaping () -> Void) {
        let task = LaunchTask(body)
        Thread { task.run() }.start()
    }

    // Sends a signal to the process group, unless the process has finished.
    func send(_ signal: Int32) {
        locked {
            if !isFinished { _ = ges_launch_signal(pid, signal) }
        }
    }

    // Waits until the process's output has ended, at most until the deadline; whether it has.
    func waitForOutput(_ deadline: Date) -> Bool {
        let remaining = max(0, deadline.timeIntervalSinceNow)
        return output.wait(timeout: .now() + remaining) == .success
    }
}

// A body for a thread of its own; LaunchProcess and LaunchEvents guard what their threads share with locks.
private final class LaunchTask: @unchecked Sendable {
    private let body: () -> Void

    init(_ body: @escaping () -> Void) { self.body = body }

    func run() { body() }
}
