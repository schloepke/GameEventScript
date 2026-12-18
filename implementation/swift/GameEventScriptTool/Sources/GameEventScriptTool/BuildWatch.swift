// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import TerminalSupport

// The watch of `ges build --watch` and `ges launch --watch` (specs/Build.md#watching): polls the input files of the selected
// steps and the build file every 250 ms, comparing size, modification time and permissions and, when size or time differ,
// the content hash, and reports a change once 200 ms passed without another. An input named as a symbolic link is watched as
// the file it finally points to, as its key counts it. The entries are expanded again when a directory of a watched file
// changed and at least every 2 s, so that a poll mostly reads only file attributes. Polling behaves alike on every system
// and needs no file-system events.
final class BuildWatch {
    static let interval: TimeInterval = 0.25
    static let settle: TimeInterval = 0.2
    static let rescan: TimeInterval = 2

    // The key of the build file and build.local.gesd among the watched steps.
    private static let buildFileKey = -1

    // A settled change: the changed files relative to the build file, the steps that read one of them, and whether the build
    // file or build.local.gesd changed.
    struct Change {
        var files: Swift.Set<String>
        var steps: Swift.Set<Int>
        var buildFile: Bool
    }

    private struct Entry {
        let length: Int64
        let time: Double
        let mode: Int
        let hash: String?

        // A missing file, or one that cannot be read.
        static let missing = Entry(length: -1, time: 0, mode: -1, hash: nil)
    }

    private let directory: String
    private let scan: () -> [Int: Swift.Set<String>]
    private var files: [String: Entry] = [:]
    private var inputs: [Int: Swift.Set<String>] = [:]
    // The modification times of the directories that hold a watched file, up to the build file's, at the last expansion.
    private var directories: [String: Double] = [:]
    private var scanned: TimeInterval = 0
    private var started = false
    private var pending: Change?
    private var last: TimeInterval = 0

    // Starts watching: the files as they are now are the baseline.
    private init(directory: String, scan: @escaping () -> [Int: Swift.Set<String>]) {
        self.directory = directory
        self.scan = scan
        _ = poll()
    }

    // Watches the inputs of the selected steps and the build file with its build.local.gesd.
    static func watching(_ context: BuildContext, _ file: BuildFile, _ buildFile: String, _ selection: [Int]) -> BuildWatch {
        BuildWatch(directory: file.directory) {
            var inputs = context.watchedInputs(selection)
            inputs[buildFileKey] = [(buildFile as NSString).lastPathComponent, BuildLocal.fileName]
            return inputs
        }
    }

    private static var now: TimeInterval { ProcessInfo.processInfo.systemUptime }

    // Waits until a change has settled, or until an event arrives first, which it returns without a change; a change seen
    // meanwhile stays pending for the next wait.
    func wait(_ events: LaunchEvents) -> (change: Change?, event: Int) {
        while true {
            let timeout = pending == nil ? Self.interval : max(0, Self.settle - (Self.now - last))
            if let event = events.take(timeout: timeout) { return (nil, event) }
            if let change = poll() {
                if var merged = pending {
                    merged.files.formUnion(change.files)
                    merged.steps.formUnion(change.steps)
                    merged.buildFile = merged.buildFile || change.buildFile
                    pending = merged
                } else {
                    pending = change
                }
                last = Self.now
                continue
            }
            if let settled = pending, Self.now - last >= Self.settle {
                pending = nil
                return (settled, 0)
            }
        }
    }

    // Compares the watched files with the last poll and makes them the baseline; the change, or nil when there is none. The
    // entries are expanded again at the start, when a directory of a watched file changed and when the last expansion is
    // rescan old; otherwise the files of the last one are compared.
    private func poll() -> Change? {
        var scanned = inputs
        if !started || Self.now - self.scanned >= Self.rescan || directoriesChanged() {
            // The times are taken before the expansion, so that a file added meanwhile is found now or by the next poll.
            var times: [String: Double] = [:]
            for paths in inputs.values { for path in paths { addDirectories(&times, path) } }
            self.scanned = Self.now
            scanned = scan()
            for paths in scanned.values { for path in paths { addDirectories(&times, path) } }
            directories = times
        }
        var current: [String: Entry] = [:]
        var changed = Swift.Set<String>()
        for paths in scanned.values {
            for path in paths where current[path] == nil {
                let old = files[path]
                let entry = read(path, old)
                current[path] = entry
                if old == nil || old!.hash != entry.hash || old!.mode != entry.mode { changed.insert(path) }
            }
        }
        // A file that leaves the entries changed, unless it was already missing at the last poll: a link whose target was removed
        // outside the watched directories is missing at once and leaves the entries with the next expansion.
        for (path, entry) in files where current[path] == nil && entry.hash != nil { changed.insert(path) }
        let previous = inputs
        let baseline = !started
        started = true
        files = current
        inputs = scanned
        if baseline || changed.isEmpty { return nil }
        var steps = Swift.Set<Int>()
        var buildFile = false
        for (key, paths) in Array(scanned) + Array(previous) where !paths.isDisjoint(with: changed) {
            if key == Self.buildFileKey { buildFile = true } else { steps.insert(key) }
        }
        return Change(files: changed, steps: steps, buildFile: buildFile)
    }

    // Adds the directories of a watched file, up to the build file's, with their modification times.
    private func addDirectories(_ times: inout [String: Double], _ path: String) {
        var rest = Substring(path)
        while true {
            let slash = rest.lastIndex(of: "/")
            let directory = slash.map { String(rest[..<$0]) } ?? "."
            if times[directory] != nil { return }
            times[directory] = directoryTime(directory)
            guard let slash else { return }
            rest = rest[..<slash]
        }
    }

    // Whether a directory of a watched file changed since the last expansion: a file was added, removed or renamed in it.
    private func directoriesChanged() -> Bool { directories.contains { directoryTime($0.key) != $0.value } }

    // A directory's modification time, or -1 when it does not exist or cannot be read.
    private func directoryTime(_ directory: String) -> Double {
        guard let attributes = try? FileManager.default.attributesOfItem(atPath: BuildGlob.join(self.directory, directory)) else { return -1 }
        return (attributes[.modificationDate] as? Date)?.timeIntervalSince1970 ?? -1
    }

    // A file's size, modification time, permissions and content hash, the hash taken again only when size or time differ from
    // before; a missing file has no hash. A symbolic link counts as the file it finally points to, as BuildState.addFile counts
    // an input with follow, and as missing when it points to nothing: wildcards never reach a link, so every watched link is
    // an input that the step reads through it.
    private func read(_ path: String, _ old: Entry?) -> Entry {
        var full = BuildGlob.join(directory, path)
        if BuildGlob.isLink(full) {
            let resolved = URL(fileURLWithPath: full).resolvingSymlinksInPath().path
            guard !BuildGlob.isLink(resolved) else { return .missing }
            full = resolved
        }
        guard let attributes = try? FileManager.default.attributesOfItem(atPath: full), attributes[.type] as? FileAttributeType != .typeDirectory else {
            return .missing
        }
        let length = (attributes[.size] as? NSNumber)?.int64Value ?? 0
        let time = (attributes[.modificationDate] as? Date)?.timeIntervalSince1970 ?? 0
        let mode = (attributes[.posixPermissions] as? NSNumber)?.intValue ?? 0
        if let old, old.length == length, old.time == time { return Entry(length: length, time: time, mode: mode, hash: old.hash) }
        // A file that cannot be read counts as missing until it can.
        guard let data = FileManager.default.contents(atPath: full) else { return .missing }
        return Entry(length: length, time: time, mode: mode, hash: BuildState.contentHash(Array(data)))
    }

    // The steps to build again: those a change concerns and those that depend on them, in build order.
    static func affected(_ file: BuildFile, _ selection: [Int], _ steps: Swift.Set<Int>) -> [Int] {
        var affected = steps
        var grown = true
        while grown {
            grown = false
            for index in selection where !affected.contains(index) && file.steps[index].dependencies.contains(where: { affected.contains($0.step) }) {
                affected.insert(index)
                grown = true
            }
        }
        return selection.filter { affected.contains($0) }
    }

    // `watch: <file> changed, rebuilding.` with the first changed file as the CLI shows it and the number of the others.
    static func rebuilding(_ context: BuildContext, _ files: Swift.Set<String>) -> String {
        let first = context.show(BuildState.sorted(files)[0])
        let others = files.count - 1
        return "watch: \(first)\(others > 0 ? " and " + BuildContext.count(others, "more file") : "") changed, rebuilding."
    }

    static let waiting = "watch: waiting for changes."

    static func reloading(_ display: String) -> String { "watch: \(display) changed, reloading." }

    static func invalid(_ display: String) -> String { "watch: \(display) has errors; the previous version stays in use." }

    // Builds the steps; those of a failed build, which build again with the next change, or none.
    static func run(_ context: BuildContext, _ steps: [Int], _ title: String) -> Swift.Set<Int> {
        steps.isEmpty || context.build(steps, title) == 0 ? [] : Swift.Set(steps)
    }
}

// The context of the build that a signal cancels, which a reload replaces; the signal handlers run on another thread.
final class BuildWatchTarget: @unchecked Sendable {
    private let lock = NSLock()
    private var current: BuildContext

    init(_ context: BuildContext) { current = context }

    var context: BuildContext {
        get {
            lock.lock()
            defer { lock.unlock() }
            return current
        }
        set {
            lock.lock()
            current = newValue
            lock.unlock()
        }
    }

    func cancel() { context.cancel() }
}

extension Tool {
    // `ges build --watch`: builds, then builds the steps that a change concerns until SIGINT, which ends with 130 at once. A
    // failed build keeps watching; a changed build file is read again, and while it has errors the previous one stays.
    func watchBuild(_ loaded: LoadedBuild, _ buildFile: String, _ reload: () -> LoadedBuild?) -> Int {
        let events = watchEvents ?? LaunchEvents()
        var current = loaded
        let target = BuildWatchTarget(current.context)
        ges_build_ignore_interrupt()
        let interrupt = DispatchSource.makeSignalSource(signal: SIGINT, queue: .global())
        interrupt.setEventHandler {
            target.cancel()
            events.post(LaunchEvents.interrupt)
        }
        interrupt.resume()
        defer {
            interrupt.cancel()
            signal(SIGINT, SIG_DFL)
        }
        current.context.watching = true
        var watch = BuildWatch.watching(current.context, current.file, buildFile, current.selection)
        // The steps of a failed build, which build again with the next change.
        var retry = BuildWatch.run(current.context, current.selection, current.title)
        while !current.context.cancelled {
            io.line(BuildWatch.waiting)
            guard let change = watch.wait(events).change else { break }
            if change.buildFile {
                io.line(BuildWatch.reloading(current.display))
                guard let next = reload() else {
                    io.line(BuildWatch.invalid(current.display), toError: true)
                    continue
                }
                next.context.watching = true
                current = next
                target.context = next.context
                watch = BuildWatch.watching(next.context, next.file, buildFile, next.selection)
                retry = BuildWatch.run(next.context, next.selection, next.title)
                continue
            }
            io.line(BuildWatch.rebuilding(current.context, change.files))
            retry = BuildWatch.run(current.context, BuildWatch.affected(current.file, current.selection, change.steps.union(retry)), current.title)
        }
        return 130
    }
}
