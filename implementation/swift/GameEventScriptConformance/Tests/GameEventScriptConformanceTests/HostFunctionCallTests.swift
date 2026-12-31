// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import XCTest

@testable import GameEventScriptRuntime

/// What the shared corpus (conformance/suites/runtime/function-calls.md) cannot show of calls through a host: random
/// comparisons with handlers and with a host that never made a call, calls between hosts and allocations. Mirrors the C# tests
/// (GesHostFunctionCallTests), which draw the same random cases; an observer cannot throw here.
final class HostFunctionCallTests: XCTestCase {
    private static let unit = """
        record :Unit as { load: :Number default 0, tags: :List(:Text) max 2 default [] }
        handle @Unit of :Unit with id :Number integer between 1 and 9

        """

    // Types of the host's own storage, whose entries are tied to their root.
    private static let schemas = """
        schema :Ship as { load: :Number integer between 0 and 60 default 0, tags: :List(:Text max 24) max 2 default [] }
        schema :Named as { name: :Text max 24 default '' }
        handle @Ship of :Ship with id :Number integer between 1 and 9
        handle @Crew of :Named keyed by @Ship with part :Number integer between 1 and 9 on remove cascade
        handle @Cargo of :Named keyed by @Ship on remove restrict
        handle @Note of :Named keyed by @Ship with part :Number integer between 1 and 9 on remove keep
        extension :test {
          function boom() → :Number
          function next(_ depth: :Number) → :Number
        }
        """

    private static let types = ["Ship", "Crew", "Cargo", "Note"]

    // The entries the blocks write, which a script cannot name itself, as parameters.
    private static let labels = ["s1", "s2", "s3", "c1", "c2", "c3", "g1", "g2", "g3", "n1", "n2", "n3"]

    private static let parameters = zip(labels, ["Ship", "Ship", "Ship", "Crew", "Crew", "Crew", "Cargo", "Cargo", "Cargo", "Note", "Note", "Note"]).map { "\($0) as @\($1)" }.joined(separator: ", ")

    private static let view = "[@Ship[:keys], @Ship[:values][:map x by x.load], s1.tags, @Crew[:entries], @Cargo[:keys], @Note[:count], @Unit[:entries], @Unit[:bytes]]"

    private var set: GesSchemaSet!

    override func setUpWithError() throws { set = try GesSchemaSet(parsing: Self.schemas) }

    private func entries() throws -> [GesValue] {
        func of(_ type: Int, _ ship: Int64, _ part: Int64? = nil) throws -> GesValue {
            let root = try GesHandle(typeName: "Ship", id: .integer(ship))
            if type == 0 { return .handle(root) }
            return .handle(try part.map { try GesHandle(typeName: Self.types[type], attachedTo: root, part: .integer($0)) } ?? GesHandle(typeName: Self.types[type], attachedTo: root))
        }

        return try [of(0, 1), of(0, 2), of(0, 3), of(1, 1, 1), of(1, 1, 2), of(1, 2, 1), of(2, 1), of(2, 2), of(2, 3), of(3, 1, 1), of(3, 2, 1), of(3, 3, 2)]
    }

    private func compile(_ source: String) throws -> GameEventScriptProgram { try GesProgramBuilder().importHandles(set).withImports(":test").addScript(source, sourceName: "calls.ges").compile() }

    private func message(_ name: String, _ index: Int) throws -> GameEventScriptMessage {
        try GameEventScriptMessage(name: name, arguments: zip(Self.labels, entries()).map { try GesMessageArgument(name: $0, value: $1) }, tags: ["n\(index)"])
    }

    private func prepare(_ instance: GesProgramInstance, _ name: String) throws -> GesPreparedFunction {
        let function = try instance.prepareFunction(name, labels: Self.labels)
        for (place, entry) in try entries().enumerated() { function.arguments[place] = entry }
        return function
    }

    private func store(_ builder: GesHostBuilder) throws { for type in set.handleTypes { try builder.withHandleStorage(type) } }

    func testBlocksOfACallGiveWhatTheySayInAHandler() throws {
        var applied = 0
        var rejected = 0
        for seed in 1...60 as ClosedRange<UInt64> {
            let random = Draw(seed)
            let bodies = (0..<6).map { _ in Self.blocks(random) }
            var source = "module blocks\n" + Self.unit + "record :Log as { text: :Text default '' }\nhandle @Log of :Log with id :Number integer between 0 and 9\n"
            for (index, body) in bodies.enumerated() {
                source += "export function run\(index)(\(Self.parameters)) {\n\(body.text)  return \(body.results)\n}\n"
                source += "on Run(\(Self.parameters)) matching #n\(index) {\n\(body.text)  let results be \(body.results)\n  emit Out(results: results)\n}\n"
            }
            let program = try compile(source)
            let limit = random.next(2) == 0 ? 0 : Int64(300 + random.next(300))
            let (called, instance) = try start(program) { try self.store($0.withStorageLimit(limit)) }
            let (handled, _) = try start(program) { try self.store($0.withStorageLimit(limit)) }
            var outputs: [GesValue] = []
            _ = try handled.subscribe(GesMessageSignature(name: "Out", parameters: ["results"]), handler: Handler { message, _ in outputs.append(message.arguments[0]) })
            for (index, body) in bodies.enumerated() {
                outputs.removeAll()
                _ = try handled.receive(message("Run", index))
                _ = try handled.runToCompletion()
                let result = try prepare(instance, "run\(index)").callWithArguments()
                let context = "seed \(seed), run \(index)\n\(body.text)"
                XCTAssertEqual(result.status, .completed, context)
                XCTAssertEqual(outputs.count, 1, context)
                let text = result.value.asText
                XCTAssertEqual(text, outputs.first?.asText, context)
                XCTAssertEqual(try called.printStores(Self.types), try handled.printStores(Self.types), context)
                XCTAssertEqual(called.storageBytes, handled.storageBytes, context)
                applied += text.components(separatedBy: "#applied").count - 1
                rejected += text.components(separatedBy: "#rejected").count - 1
            }
        }
        XCTAssertGreaterThan(applied, 300)
        XCTAssertGreaterThan(rejected, 300)
    }

    func testAnUndoneCallLeavesTheHostAsItWas() throws {
        for seed in 1...40 as ClosedRange<UInt64> {
            let random = Draw(seed + 1000)
            var source = "module undone\n" + Self.unit
            for index in 0..<5 {
                let kept = Self.blocks(random)
                let lost = Self.blocks(random)
                source += "on Step(\(Self.parameters)) matching #n\(index) {\n\(kept.text)\(Self.effects(random, 4).text)  emit Seen(drawn: random from 1 to 1000000, view: \(Self.view))\n}\n"
                source += "export function lose\(index)(\(Self.parameters), mode) {\n\(lost.text)\(Self.effects(random, 5).text)  let drawn be random from 1 to 1000000\n  if mode = 1 { fail #lost }\n"
                source += "  if mode = 2 { for i from 1 to 10000 { let x be i } }\n  transaction { set s1.tags to [(drawn + mode) as :Text] }\n  if mode = 3 { return :test.boom() }\n  return drawn\n}\n"
            }
            source += "on Seen(drawn, view) { }\non X(n) { }\non Y(n) { }\n"
            let program = try compile(source)
            let traces = [Trace(), Trace()]
            let clocks = [Clock(), Clock()]
            let writers = [Writer(), Writer()]
            var limits = GesRuntimeLimits()
            limits.maxExecutionSteps = 20000
            limits.maxQueuedMessages = 40

            func configure(_ builder: GesHostBuilder, _ index: Int) throws {
                try store(builder)
                builder.withRuntimeObserver(traces[index]).withClock(clocks[index]).withRandomSeed(7).withExtensionRegistry(Extension(id: "test.boom()") { _ in throw Refusal() }).withRuntimeLimits(limits)
                try builder.withCommitWriter(writers[index])
            }

            let (called, instance) = try start(program) { try configure($0, 0) }
            let (spared, _) = try start(program) { try configure($0, 1) }
            for index in 0..<5 {
                let function = try instance.prepareFunction("lose\(index)", labels: Self.labels + ["mode"])
                for (place, entry) in try entries().enumerated() { function.arguments[place] = entry }
                for (mode, expected) in [(1, .failed), (2, .limitReached), (3, .faulted), (4, .rejected)] as [(Int64, GesFunctionStatus)] {
                    traces[0].isMuted = true
                    writers[0].refuses = mode == 4
                    let before = try called.printStores()
                    function.arguments[Self.labels.count] = .integer(mode)
                    let result = try function.callWithArguments()
                    writers[0].refuses = false
                    traces[0].isMuted = false
                    XCTAssertEqual(result.status, expected, "seed \(seed), step \(index), mode \(mode): \(result.diagnostic.map(String.init(describing:)) ?? "")")
                    XCTAssertEqual(try called.printStores(), before)
                }
                for (host, clock) in [(called, clocks[0]), (spared, clocks[1])] {
                    _ = try host.receive(message("Step", index))
                    _ = try host.runToCompletion()
                    clock.elapsedMicroseconds += 700_000
                    _ = try host.runToCompletion()
                }
                XCTAssertEqual(traces[0].lines, traces[1].lines, "seed \(seed), step \(index)")
                XCTAssertEqual(try called.printStores(), try spared.printStores())
                XCTAssertEqual(called.storageBytes, spared.storageBytes)
                XCTAssertEqual(called.lastTransactionId, spared.lastTransactionId)
                XCTAssertEqual(Self.timers(called), Self.timers(spared))
                XCTAssertEqual(called.pendingMessageCount, spared.pendingMessageCount)
            }
        }
    }

    func testHeldEffectsAnswerAndActLikeThoseOfAHandler() throws {
        var limited = 0
        var completed = 0
        for seed in 1...300 as ClosedRange<UInt64> {
            let random = Draw(seed + 5000)
            var source = "module effects\n" + Self.unit + "record :Log as { text: :Text default '' }\nhandle @Log of :Log with id :Number integer between 0 and 9\non Setup { transaction { set @Unit(1).load to 1; set @Unit(2).load to 2 } }\n"
            let texts = (0..<4).map { _ in Self.effects(random, 8) }
            for (index, effects) in texts.enumerated() {
                source += "export function run\(index)() {\n\(effects.text)  return \(effects.results) as :Text\n}\n"
                source += "on Run matching #n\(index) {\n\(effects.text)  transaction { set @Log(\(index)).text to \(effects.results) as :Text }\n}\nexport function log\(index)() be @Log(\(index)).text\n"
            }
            source += "on X(n) { }\non Y(n) { }\n"
            let program = try compile(source)
            let traces = [Trace(hasIds: false), Trace(hasIds: false)]
            let clocks = [Clock(), Clock()]
            var limits = GesRuntimeLimits()
            limits.maxQueuedMessages = 3 + random.next(6)
            limits.maxNamedTimers = 1 + random.next(3)
            let (called, instance) = try start(program) { $0.withRuntimeObserver(traces[0]).withClock(clocks[0]).withRuntimeLimits(limits) }
            let (handled, handledInstance) = try start(program) { $0.withRuntimeObserver(traces[1]).withClock(clocks[1]).withRuntimeLimits(limits) }
            for host in [called, handled] {
                _ = try host.receive(GameEventScriptMessage(name: "Setup"))
                _ = try host.runToCompletion()
            }
            for (index, effects) in texts.enumerated() {
                for trace in traces { trace.lines.removeAll() }
                let context = "seed \(seed), run \(index), queue \(limits.maxQueuedMessages), names \(limits.maxNamedTimers)\n\(effects.text)"
                if try !handled.receive(GameEventScriptMessage(name: "Run", tags: ["n\(index)"])) { break }
                // With one step per frame no other message begins.
                while !traces[1].lines.contains(where: { $0.hasPrefix("done Run") }) { _ = try handled.executeFrame(opcodeBudget: 1) }
                let result = try instance.prepareFunction("run\(index)").call()
                let log = try handledInstance.prepareFunction("log\(index)").call().value
                if result.status == .limitReached {
                    // The handler stopped at the same limit, but what it did before stays; the hosts are no longer alike.
                    XCTAssertTrue(log.isNothing, context)
                    limited += 1
                    break
                }
                XCTAssertEqual(result.status, .completed, context)
                XCTAssertEqual(result.value.asText, log.asText, context)
                completed += 1
                XCTAssertEqual(Self.timers(called), Self.timers(handled), context)
                for turn in 0..<3 {
                    // The last turn leaves nothing due, which a handler would find in the queue and a call would not.
                    if turn > 0 { for clock in clocks { clock.elapsedMicroseconds += 600_000 } }
                    _ = try called.runToCompletion()
                    _ = try handled.runToCompletion()
                }
                XCTAssertEqual(Self.effective(traces[0]), Self.effective(traces[1]), context)
                XCTAssertEqual(Self.timers(called), Self.timers(handled), context)
            }
        }
        XCTAssertGreaterThan(limited, 40)
        XCTAssertGreaterThan(completed, 200)
    }

    // The order of what happened, without the step of the test itself.
    private static func effective(_ trace: Trace) -> [String] { trace.lines.filter { !$0.contains(" Run") && !$0.hasPrefix("commit") && !$0.hasPrefix("call") } }

    func testACallIsRefusedFromInsideItsHostAndReachesOthersAtAnyDepth() throws {
        let program = try compile(
            Self.unit + """
                export function ask(_ depth) {
                  transaction { add 1 to @Unit(1).load }
                  return :test.next(depth)
                }
                on Trigger { }
                """
        )
        var hosts: [GameEventScriptHost] = []
        var functions: [GesPreparedFunction] = []
        var refusals = 0
        for index in 0..<4 {
            let (host, instance) = try start(program) {
                $0.withExtensionRegistry(
                    Extension(id: "test.next(_)") { call in
                        if try functions[index].call(.integer(0)).diagnostic?.code == "runtime.functionBusy" { refusals += 1 }
                        let depth = call.arguments[0].asInteger
                        call.setValue(index + 1 < functions.count ? try functions[index + 1].call(.integer(depth + 1)).value : .integer(depth))
                    }
                )
            }
            hosts.append(host)
            functions.append(try instance.prepareFunction("ask", labels: ["_"]))
        }
        XCTAssertEqual(try functions[0].call(.integer(0)).value, .integer(3))
        XCTAssertEqual(refusals, 4)
        XCTAssertEqual(hosts.map(\.lastTransactionId), [1, 1, 1, 1])

        // A native handler belongs to the run of its host.
        var status = GesFunctionStatus.completed
        _ = try hosts[0].subscribe(GesMessageSignature(name: "Trigger"), handler: Handler { _, _ in status = try functions[0].call(.integer(0)).status })
        _ = try hosts[0].receive(GameEventScriptMessage(name: "Trigger"))
        _ = try hosts[0].runToCompletion()
        XCTAssertEqual(status, .refused)
        XCTAssertThrowsError(try functions[0].call(.integer(0), context: Receiver())) { error in
            guard case GesApiError.invalidArgument = error else { return XCTFail("\(error)") }
        }
    }

    // A prepared function keeps its program, but not the host.
    func testAFunctionDoesNotKeepItsHost() throws {
        weak var released: GameEventScriptHost?
        let function: GesPreparedFunction
        do {
            let (host, instance) = try start(compile(Self.unit + "export function change() { transaction { add 1 to @Unit(1).load }; return 1 }")) { _ in }
            released = host
            function = try instance.prepareFunction("change")
            XCTAssertTrue(try function.call().isCompleted)
        }
        XCTAssertNil(released)
        let result = try function.call()
        XCTAssertEqual(result.status, .refused)
        XCTAssertEqual(result.diagnostic?.code, "runtime.functionNotReady")
    }

    func testACommitWriterHearsOneCommitPerCall() throws {
        let writer = Writer()
        let source = """
            export function change(\(Self.parameters)) {
              transaction { set s1.load to 1; set s2.load to 1; set c1.name to 'one' }
              transaction { add 1 to s1.load; remove s2; set s3.load to 3; remove c1 }
              transaction { set s1.load to 'x' }
              transaction { add 1 to s1.load }
              return s1.load
            }
            """
        let (host, instance) = try start(compile(source)) {
            try self.store($0)
            try $0.withCommitWriter(writer)
        }
        let change = try prepare(instance, "change")
        XCTAssertEqual(try change.callWithArguments().value, .integer(3))
        XCTAssertEqual(writer.commits, ["1: created @Ship:1, created @Ship:3"])
        let before = try host.printStores()
        writer.refuses = true
        XCTAssertEqual(try change.callWithArguments().status, .completed, "Nothing changed, so nothing was written.")
        change.arguments[0] = try entries()[1]
        change.arguments[1] = try entries()[0]
        let refused = try change.callWithArguments()
        XCTAssertEqual(refused.status, .rejected)
        XCTAssertEqual(refused.reason, .sourceFailed)
        XCTAssertNil(refused.diagnostic)
        XCTAssertTrue(refused.value.isNothing)
        XCTAssertEqual(try host.printStores(), before)
        writer.refuses = false
        writer.commits.removeAll()
        XCTAssertTrue(try change.callWithArguments().isCompleted)
        // Two calls took two ids each, one for their accepted blocks and one for the rejected block; the refused call took none.
        XCTAssertEqual(writer.commits, ["5: created @Ship:2, removed @Ship:1"])
    }

    func testWarmCallsWithoutATransactionAllocateNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let source =
                Self.unit + """
                    export function damage(base as :Number, _ armor as :Number, range as :Number, critical as :Boolean) {
                      let reduced be base - armor * 0.5
                      if critical { return reduced * 2 / (1 + range) }
                      return reduced / (1 + range)
                    }
                    export function load(_ unit as @Unit) be unit.load
                    export function fill() { transaction { set @Unit(1).load to 7 } }
                    export function draw() be random from 1 to 6
                    """
            let (host, instance) = try start(compile(source)) { _ in }
            XCTAssertTrue(try instance.prepareFunction("fill").call().isCompleted)
            let damage = try instance.prepareFunction("damage", labels: ["base", "_", "range", "critical"])
            let load = try instance.prepareFunction("load", labels: ["_"])
            let draw = try instance.prepareFunction("draw")
            let unit = GesValue.handle(try GesHandle(parsing: "@Unit:1"))
            let calls: [() throws -> GesFunctionResult] = [
                { try damage.call(.integer(20), .integer(8), .integer(3), .boolean(false)) }, { try load.call(unit) }, { try draw.call() },
            ]
            for (index, call) in calls.enumerated() {
                for _ in 0..<1000 { XCTAssertGreaterThan(try call().value.asNumber, 0) }
                XCTAssertTrue(ges_allocation_begin())
                for _ in 0..<1000 { _ = try call() }
                let sample = ges_allocation_end()
                XCTAssertTrue(sample.valid)
                XCTAssertEqual(sample.allocations, 0, "call \(index)")
            }
            XCTAssertTrue(host.isIdle)
        #endif
    }

    // Random blocks over the four stores, and what the script sees after each.
    private static func blocks(_ random: Draw) -> (text: String, results: String) {
        var text = ""
        var results: [String] = []
        let count = 2 + random.next(4)
        for block in 0..<count {
            let key = random.next(4) == 0 ? " keyed by 'k\(random.next(6))'" : ""
            text += "  let t\(block) be transaction\(key) {\n"
            let verbs = 1 + random.next(4)
            for _ in 0..<verbs { text += "    \(verb(random))\n" }
            text += "  }\n  let v\(block) be \(view)\n"
            results.append("[t\(block).status, t\(block).reason, v\(block)]")
        }
        return (text, "[" + results.joined(separator: ", ") + "]")
    }

    private static func verb(_ random: Draw) -> String {
        let ship = 1 + random.next(3)
        let part = 1 + random.next(3)
        let number = random.next(20)

        func name(_ letter: Character, _ count: Int) -> String { String(repeating: letter, count: count) }

        switch random.next(18) {
        case 0, 1: return "set s\(ship).load to \(number)"
        case 2: return "add \(number) to s\(ship).load"
        case 3: return "append '\(name("t", 1 + number))' to s\(ship).tags"
        case 4: return "remove first from s\(ship).tags"
        case 5, 6: return "set c\(part).name to '\(name("c", number))'"
        case 7: return "set g\(ship).name to '\(name("g", number))'"
        case 8: return "set n\(part).name to '\(name("n", number))'"
        case 9, 10: return "remove s\(ship)"
        case 11: return "remove c\(part)"
        case 12: return "remove g\(ship)"
        case 13: return "set @Unit(\(ship)).load to \(number)"
        case 14: return "append 'u' to @Unit(\(ship)).tags"
        case 15: return "remove @Unit(\(ship))"
        case 16: return "add @Crew[:count] to @Unit(\(ship)).load"
        default: return random.next(3) == 0 ? "set s\(ship).load to 'x'" : "set @Unit(\(ship)) to :Unit(load: \(number), tags: ['a'])"
        }
    }

    // Random sends, timers, deferred sends and cancels, and their answers.
    private static func effects(_ random: Draw, _ count: Int) -> (text: String, results: String) {
        var text = ""
        var results: [String] = []
        for index in 0..<count {
            let name = "'" + ["a", "b", "c"][random.next(3)] + "'"
            let after = 1 + random.next(20)
            let verb: String
            switch random.next(12) {
            case 0: verb = "emit X(n: \(index))"
            case 1: verb = "publish Y(n: \(index))"
            case 2: verb = "emit after 0.\(after)s X(n: \(index))"
            case 3, 4: verb = "emit after 0.\(after)s named \(name) X(n: \(index))"
            case 5: verb = "emit every 0.\(after)s named \(name) X(n: \(index))"
            case 6: verb = "cancel \(name)"
            case 7: verb = random.next(2) == 0 ? "cancel named" : "cancel all"
            case 8: verb = "emit on every change of @Unit(\(1 + random.next(4))) named \(name) X(n: \(index))"
            case 9: verb = "emit on creation of @Unit(\(1 + random.next(4))) X(n: \(index))"
            case 10: verb = "emit on every creation of @Unit(\(1 + random.next(4))) named \(name) Y(n: \(index))"
            default: verb = "emit Nobody(n: \(index))"
            }
            // A cancel is always read; a send also stands alone.
            if !verb.hasPrefix("cancel") && random.next(3) == 0 {
                text += "  \(verb)\n"
                continue
            }
            text += "  let e\(index) be \(verb)\n"
            results.append("e\(index)")
        }
        return (text, "[" + results.joined(separator: ", ") + "]")
    }

    private static func timers(_ host: GameEventScriptHost) -> [String] { host.pendingTimers.map { "\($0.name) \($0.messageName) \($0.deadline) \($0.period)" } }

    private func start(_ program: GameEventScriptProgram, _ configure: (GesHostBuilder) throws -> Void) throws -> (GameEventScriptHost, GesProgramInstance) {
        let builder = GameEventScriptHost.makeBuilder()
        try configure(builder)
        let host = try builder.build()
        let instance = try host.load(program)
        return (try host.startForTest(), instance)
    }

    // The generator of the random cases, equal in both ports.
    private final class Draw {
        private var state: UInt64

        init(_ seed: UInt64) { state = seed &* 0x9E37_79B9_7F4A_7C15 }

        func next(_ count: Int) -> Int {
            state = state &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
            return Int((state >> 33) % UInt64(count))
        }
    }

    private final class Clock: GesClock { var elapsedMicroseconds: Int64 = 0 }

    private struct Refusal: Error {}

    private struct Handler: GesNativeMessageHandler {
        let action: (GameEventScriptMessage, GesContext) throws -> Void

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { try action(message, context) }
    }

    private final class Receiver: GesMessageReceiver {
        func emit(_ message: GameEventScriptMessage) -> Bool { true }

        func publish(_ message: GameEventScriptMessage) -> GesPublishResult { .init(localAccepted: false, outboundAttempted: false, outboundAccepted: false) }
    }

    private final class Writer: GesCommitWriter {
        var refuses = false
        var commits: [String] = []

        func write(_ commit: GesStorageCommit) throws {
            commits.append("\(commit.transactionId): " + commit.changes.map { "\($0.kind) \($0.handle)" }.joined(separator: ", "))
            if refuses { throw Refusal() }
        }
    }

    private struct Extension: GesExtensionRegistry, GesExtensionFunction {
        let id: String
        let action: (GesExtensionCall) throws -> Void

        func resolve(_ reference: GesExtensionReference) -> (any GesExtensionFunction)? { reference.signatureID == id ? self : nil }

        func invoke(_ call: GesExtensionCall) throws { try action(call) }
    }

    private final class Trace: GesRuntimeObserver {
        var lines: [String] = []
        var isMuted = false
        private let hasIds: Bool

        init(hasIds: Bool = true) { self.hasIds = hasIds }

        private func add(_ line: String) { if !isMuted { lines.append(line) } }

        private func id(_ id: Int64) -> String { hasIds ? " \(id)" : "" }

        func messageEmitted(_ message: GameEventScriptMessage, id: Int64, accepted: Bool) { add("emit \(message)\(self.id(id)) \(accepted)") }

        func messagePublished(_ message: GameEventScriptMessage, id: Int64, result: GesPublishResult) { add("publish \(message)\(self.id(id)) \(result.localAccepted)") }

        func dispatchStarted(_ message: GameEventScriptMessage, id: Int64, signatureID: String) { add("dispatch \(message)\(self.id(id))") }

        func dispatchCompleted(_ message: GameEventScriptMessage, id: Int64, signatureID: String) { add("done \(message)\(self.id(id))") }

        func runtimeLimitReached(_ limitName: String, detail: String, limit: Int) { add("limit \(limitName) \(limit)") }

        func runtimeError(_ diagnostic: GesDiagnostic) { add("error \(diagnostic.code)") }

        func messageScheduled(_ message: GameEventScriptMessage, id: Int64, deadline: Int64, publish: Bool, name: GesValue, period: Int64) { add("schedule \(message)\(self.id(id)) \(deadline) \(name) \(period)") }

        func messageDiscarded(id: Int64) { add("discard\(self.id(id))") }

        func transactionCommitted(id: Int64, delta: Int64) { add("commit \(id) \(delta)") }

        func transactionRejected(id: Int64, reason: GesTransactionReason) { add("reject \(id) \(reason)") }

        func functionCallStarted(_ function: GesExportedFunction) { add("call started \(function.signatureID)") }

        func functionCallCompleted(_ function: GesExportedFunction, status: GesFunctionStatus, steps: Int) { add("call ended \(function.signatureID) \(status) \(steps)") }
    }
}
