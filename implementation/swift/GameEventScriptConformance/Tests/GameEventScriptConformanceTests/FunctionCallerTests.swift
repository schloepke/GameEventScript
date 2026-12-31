// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import XCTest

@testable import GameEventScriptRuntime

/// What the API of a function caller adds to the shared corpus (conformance/suites/api/function-calls.md): argument checks, the
/// argument buffer, receivers and contexts, reentrant calls, references after a call and allocations. Mirrors the C# tests
/// (GesFunctionCallerTests).
final class FunctionCallerTests: XCTestCase {
    private static let source = """
        module calls
        export function damage(base as :Number, _ armor as :Number, range as :Number, critical as :Boolean) {
          let reduced be base - armor * 0.5
          if critical { return reduced * 2 / (1 + range) }
          return reduced / (1 + range)
        }
        export function same(_ value) be value
        export function count(a, b, c, d, f, g) be [a, b, c, d, f, g]
        export function seven(a, b, c, d, f, g, h) be h
        export function announce(_ value) {
          emit First(value: value)
          let accepted be emit Second(value: value)
          publish Third(value: value)
          if value < 0 { fail #negative }
          return accepted
        }
        export function draw() be random 1 to 1000000
        export function outside(_ value) be :game.outside(value)
        on Go(value) { emit Done(:game.outside(value)) }
        on First(value) { }
        on Second(value) { }
        on Third(value) { }
        """

    private static let damageLabels = ["base", "_", "range", "critical"]

    private func program() throws -> GameEventScriptProgram {
        let schemas = try GesSchemaSet(parsing: "extension :game { function outside(_ value: :Number) → :Number }")
        return try GesProgramBuilder().withSchemas(schemas).withImports(":game").addScript(Self.source, sourceName: "calls.ges").compile()
    }

    func testArgumentsAreCheckedAndTheBufferKeepsThem() throws {
        let caller = try GesFunctionCaller(program: program())
        let damage = try caller.prepare("damage", labels: Self.damageLabels)
        XCTAssertEqual(damage.function.signatureID, "damage(base,_,range,critical)")
        let result = try damage.call(.integer(20), .integer(8), .integer(3), .boolean(false))
        XCTAssertEqual(result.status, .completed)
        XCTAssertEqual(result.value, .float(4))
        XCTAssertGreaterThan(result.steps, 0)
        assertInvalidArgument { _ = try damage.call(.integer(20)) }
        assertInvalidArgument { _ = try damage.callWithArguments(stepLimit: 0) }
        assertInvalidArgument { _ = try caller.prepare("same", labels: ["_"], stepLimit: -1) }

        XCTAssertEqual(damage.arguments.count, 4)
        damage.arguments[0] = .integer(20)
        damage.arguments[1] = .integer(8)
        damage.arguments[2] = .integer(3)
        damage.arguments[3] = .boolean(false)
        XCTAssertEqual(try damage.callWithArguments().value, .float(4))
        damage.arguments[3] = .boolean(true)
        XCTAssertEqual(try damage.callWithArguments().value, .float(8))
        damage.arguments.clear()
        XCTAssertTrue(damage.arguments[0].isNothing)

        let values = (1...6).map { GesValue.integer($0) }
        let six = try caller.prepare("count", labels: ["a", "b", "c", "d", "f", "g"]).call(values[0], values[1], values[2], values[3], values[4], values[5])
        XCTAssertEqual(six.value, .list(values))
        let seven = try caller.prepare("seven", labels: ["a", "b", "c", "d", "f", "g", "h"])
        seven.arguments[6] = values[5]
        XCTAssertEqual(try seven.callWithArguments().value, values[5])
    }

    func testAReceiverGetsTheMessagesOfACompletedCallInOrder() throws {
        let announce = try GesFunctionCaller(program: program()).prepare("announce", labels: ["_"])
        XCTAssertEqual(try announce.call(.integer(1)).status, .refused)
        let receiver = Receiver()
        XCTAssertEqual(try announce.call(.integer(1), context: receiver).value, .boolean(true))
        XCTAssertEqual(receiver.messages, ["emit First", "emit Second", "publish Third"])
        receiver.messages.removeAll()
        let result = try announce.call(.integer(-1), context: receiver)
        XCTAssertEqual(result.status, .failed)
        XCTAssertEqual(result.failure.failureTag, "negative")
        XCTAssertTrue(result.value.isNothing)
        XCTAssertTrue(receiver.messages.isEmpty)
    }

    func testAFailingReceiverLeavesTheCallerUsable() throws {
        struct Full: Error {}

        let announce = try GesFunctionCaller(program: program()).prepare("announce", labels: ["_"])
        let receiver = Receiver()
        receiver.action = { if $0.name == "Second" { throw Full() } }
        XCTAssertThrowsError(try announce.call(.integer(1), context: receiver)) { XCTAssertTrue($0 is Full) }
        XCTAssertEqual(receiver.messages, ["emit First"])
        receiver.action = nil
        receiver.messages.removeAll()
        XCTAssertTrue(try announce.call(.integer(1), context: receiver).isCompleted)
        XCTAssertEqual(receiver.messages.count, 3)
    }

    func testACallInsideACallOfTheSameCallerIsRefused() throws {
        var statuses: [GesFunctionStatus] = []
        var same: GesPreparedFunction?
        let registry = Registry { value, _ in
            statuses.append(try same!.call(value).status)
            return value
        }
        let caller = try GesFunctionCaller(program: program(), extensionRegistry: registry)
        same = try caller.prepare("same", labels: ["_"])
        XCTAssertEqual(try caller.prepare("outside", labels: ["_"]).call(.integer(3)).value, .integer(3))
        let receiver = Receiver()
        receiver.action = { _ in statuses.append(try same!.call(.integer(1)).status) }
        XCTAssertTrue(try caller.prepare("announce", labels: ["_"]).call(.integer(3), context: receiver).isCompleted)
        XCTAssertEqual(statuses, [.refused, .refused, .refused, .refused])
        XCTAssertTrue(try same!.call(.integer(1)).isCompleted)
    }

    // An extension that calls a function into the host of the calling script: the queue of the host answers, counting what
    // the call holds, and gets the messages when the function has returned.
    func testAnExtensionLendsTheContextOfItsScript() throws {
        for queue in [0, 4] {
            let announce = try GesFunctionCaller(program: program()).prepare("announce", labels: ["_"])
            var pending: [Int] = []
            let seen = Observer()
            let registry = Registry { value, context in
                let result = try announce.call(value, context: context)
                pending.append(context.pendingMessageCount)
                return result.value
            }
            var limits = GesRuntimeLimits()
            limits.maxQueuedMessages = queue
            let host = try GameEventScriptHost.makeBuilder().withExtensionRegistry(registry).withRuntimeObserver(seen).withRuntimeLimits(limits).build()
            _ = try host.load(program())
            _ = try host.subscribeMessageName("Done", handler: Handler())
            _ = try host.startForTest()
            XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Go", arguments: [.init(name: "value", value: .integer(1))])))
            _ = try host.runToCompletion()
            XCTAssertEqual(pending, [3])
            XCTAssertEqual(seen.emitted, ["First", "Second", "Third", "Done"])
        }
    }

    func testAFullQueueOfTheLentContextIsALimitOfTheCall() throws {
        let announce = try GesFunctionCaller(program: program()).prepare("announce", labels: ["_"])
        var result: GesFunctionResult?
        let registry = Registry { value, context in
            result = try announce.call(value, context: context)
            return result!.value
        }
        var limits = GesRuntimeLimits()
        limits.maxQueuedMessages = 1
        let host = try GameEventScriptHost.makeBuilder().withExtensionRegistry(registry).withRuntimeLimits(limits).build()
        _ = try host.load(program())
        _ = try host.startForTest()
        XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Go", arguments: [.init(name: "value", value: .integer(1))])))
        _ = try host.executeFrame(opcodeBudget: 1000)
        XCTAssertEqual(result?.status, .limitReached)
        XCTAssertEqual(result?.diagnostic?.symbol, "MaxQueuedMessages")
        XCTAssertTrue(host.isIdle)
    }

    func testAMissingExtensionMattersOnlyToTheFunctionThatCallsIt() throws {
        let caller = try GesFunctionCaller(program: program())
        XCTAssertTrue(try caller.prepare("same", labels: ["_"]).call(.nothing).isCompleted)
        XCTAssertThrowsError(try caller.prepare("outside", labels: ["_"])) { error in
            let diagnostics = (error as? GesDynamicLinkError)?.diagnostics ?? []
            XCTAssertEqual(diagnostics.map(\.code), ["link.missingExtension", "link.missingExtension"])
            XCTAssertEqual(diagnostics.first?.symbol, "game.outside(_)")
        }
    }

    func testAHandleWithARefIsNotPassed() throws {
        let same = try GesFunctionCaller(program: program()).prepare("same", labels: ["_"])
        let plain = try GesHandle(parsing: "@Target:1")
        XCTAssertEqual(try same.call(.handle(plain)).value, .handle(plain))
        let held = try GesHandle(parsing: "@Target:1~#live")
        XCTAssertThrowsError(try same.call(.handle(held))) { XCTAssertEqual(($0 as? GesWireError)?.code, "wire.unresolvedRef") }
        XCTAssertEqual(try same.call(.handle(plain)).value, .handle(plain))
    }

    func testRandomStatesFollowTheSeedAndTheSignature() throws {
        XCTAssertEqual(GesFunctionCaller.functionSeed(7, "draw()"), GesFunctionCaller.functionSeed(7, "draw()"))
        XCTAssertNotEqual(GesFunctionCaller.functionSeed(7, "draw()"), GesFunctionCaller.functionSeed(8, "draw()"))
        // FNV-1a 64 of the nine bytes 00 00 00 00 00 00 00 00 61, computed independently.
        var hash: UInt64 = 0xcbf2_9ce4_8422_2325
        for byte in [0, 0, 0, 0, 0, 0, 0, 0, 0x61] as [UInt64] { hash = (hash ^ byte) &* 0x100_0000_01b3 }
        XCTAssertEqual(GesFunctionCaller.functionSeed(0, "a"), Int64(bitPattern: hash))

        func draws(_ seed: Int64) throws -> [GesValue] {
            let draw = try GesFunctionCaller(program: program(), seed: seed).prepare("draw")
            return try (0..<8).map { _ in try draw.call().value }
        }

        XCTAssertEqual(try draws(7), try draws(7))
        XCTAssertNotEqual(try draws(7), try draws(8))
    }

    // A call keeps nothing alive: neither its arguments nor the result it gave.
    func testNothingOfACallStaysReferenced() throws {
        final class Probe: GesExternalValue {
            let definition: GesExternalTypeDefinition

            init(_ definition: GesExternalTypeDefinition) { self.definition = definition }

            func field(_ name: String) throws -> GesValue? { nil }
        }

        let same = try GesFunctionCaller(program: program()).prepare("same", labels: ["_"])
        weak var kept: Probe?
        do {
            let probe = Probe(try .init(name: "Probe", fields: [], constructors: []))
            kept = probe
            XCTAssertTrue(try same.call(.external(probe)).value.externalValue === probe)
        }
        XCTAssertNil(kept)
        XCTAssertTrue(try same.call(.nothing).isCompleted)
    }

    // Calls allocate nothing once warmed. The function with four arguments runs through the caller, as a message through a host
    // and as a native closure, beside calls whose body is nearly empty. The times, the best of several samples, are printed.
    func testCallBenchmark() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let caller = try GesFunctionCaller(program: program())
            let damage = try caller.prepare("damage", labels: Self.damageLabels)
            let same = try caller.prepare("same", labels: ["_"])
            let announce = try caller.prepare("announce", labels: ["_"])
            let a = GesValue.integer(20)
            let b = GesValue.integer(8)
            let c = GesValue.float(3.5)
            let d = GesValue.boolean(true)
            let list = GesValue.list((0..<32).map { .integer($0) })
            damage.arguments[0] = a
            damage.arguments[1] = b
            damage.arguments[2] = c
            damage.arguments[3] = d
            let host = try GameEventScriptHost.makeBuilder().build()
            let source = """
                module message
                on Damage(base as :Number, armor as :Number, range as :Number, critical as :Boolean) {
                  let reduced be base - armor * 0.5
                  if critical { emit Answer(reduced * 2 / (1 + range)) }
                  else { emit Answer(reduced / (1 + range)) }
                }
                record :Unit as { hp: :Number default 100, armor: :Number default 5, shield: :Number default 50 }
                handle @Unit of :Unit with id :Number integer between 1 and 999
                export function damage(base as :Number, _ armor as :Number, range as :Number, critical as :Boolean) {
                  let reduced be base - armor * 0.5
                  if critical { return reduced * 2 / (1 + range) }
                  return reduced / (1 + range)
                }
                export function hp(_ unit as @Unit) be unit.hp
                export function absorb(_ unit as @Unit, damage as :Number) {
                  let held be damage when damage < unit.shield otherwise unit.shield
                  transaction {
                    subtract held from unit.shield
                    subtract damage - held from unit.hp
                  }
                  if unit.hp < 0 { emit Died(unit: unit) }
                  return damage - held
                }
                on Absorb(unit as @Unit, damage as :Number) {
                  let held be damage when damage < unit.shield otherwise unit.shield
                  transaction {
                    subtract held from unit.shield
                    subtract damage - held from unit.hp
                  }
                  if unit.hp < 0 { emit Died(unit: unit) }
                  emit Answer(damage - held)
                }
                on Fill(unit as @Unit) { transaction { set unit.hp to 1000000; set unit.shield to 1000000 } }
                """
            let instance = try host.load(GesProgramBuilder().addScript(source).compile())
            _ = try host.subscribeMessageName("Answer", handler: Handler())
            _ = try host.startForTest()
            let hosted = try instance.prepareFunction("damage", labels: Self.damageLabels)
            let hp = try instance.prepareFunction("hp", labels: ["_"])
            let absorb = try instance.prepareFunction("absorb", labels: ["_", "damage"])
            let unit = GesValue.handle(try GesHandle(parsing: "@Unit:1"))
            let little = GesValue.float(0.0625)
            _ = try host.receive(GameEventScriptMessage(name: "Fill", arguments: [.init(name: "unit", value: unit)]))
            _ = try host.runToCompletion()
            let receiver = Receiver()
            receiver.keeps = false
            let closure: (GesValue, GesValue, GesValue, GesValue) -> GesValue = { base, armor, range, critical in
                let reduced = base.asNumber - armor.asNumber * 0.5
                return .float(critical.asBoolean ? reduced * 2 / (1 + range.asNumber) : reduced / (1 + range.asNumber))
            }
            let lines = [
                try measure("call of 4 arguments", allocates: false) { try damage.call(a, b, c, d).isCompleted },
                try measure("call with the argument buffer", allocates: false) { try damage.callWithArguments().isCompleted },
                try measure("call that returns its argument", allocates: false) { try same.call(a).isCompleted },
                try measure("call that returns a list of 32", allocates: false) { try same.call(list).isCompleted },
                try measure("call with 3 sends to a receiver", allocates: true) { try announce.call(a, context: receiver).isCompleted },
                try measure("host call of 4 arguments", allocates: false) { try hosted.call(a, b, c, d).isCompleted },
                try measure("host call that reads an entry", allocates: false) { try hp.call(unit).isCompleted },
                try measure("host call with a transaction", allocates: true) { try absorb.call(unit, little).isCompleted },
                try measure("message with the same transaction", allocates: true) {
                    let message = try GameEventScriptMessage(name: "Absorb", arguments: [.init(name: "unit", value: unit), .init(name: "damage", value: little)])
                    return try host.receive(message) && host.runToCompletion().processedMessages == 2
                },
                try measure("message and answer through a host", allocates: true) {
                    let message = try GameEventScriptMessage(
                        name: "Damage",
                        arguments: [.init(name: "base", value: a), .init(name: "armor", value: b), .init(name: "range", value: c), .init(name: "critical", value: d)]
                    )
                    return try host.receive(message) && host.runToCompletion().processedMessages == 2
                },
                try measure("native closure", allocates: false) { !closure(a, b, c, d).isNothing },
            ]
            print("Function calls (Swift):\n" + lines.joined(separator: "\n"))
        #endif
    }

    #if canImport(Darwin)
        private func measure(_ row: String, allocates: Bool, _ action: () throws -> Bool) throws -> String {
            func run(_ count: Int) throws { for _ in 0..<count where try !action() { return XCTFail(row) } }

            try run(1000)
            var best = UInt64.max
            for _ in 0..<50 {
                let start = ges_monotonic_nanoseconds()
                try run(1000)
                best = min(best, ges_monotonic_nanoseconds() - start)
            }
            XCTAssertTrue(ges_allocation_begin())
            try run(100)
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            if !allocates { XCTAssertEqual(sample.allocations, 0, row) }
            return "\(row): \(Double(best) / 1000) ns, \(sample.allocations / 100) allocations, \(sample.bytes / 100) B"
        }
    #endif

    private func assertInvalidArgument(_ body: () throws -> Void, line: UInt = #line) {
        XCTAssertThrowsError(try body(), line: line) { error in
            guard case GesApiError.invalidArgument = error else { return XCTFail("\(error)", line: line) }
        }
    }

    private final class Receiver: GesMessageReceiver {
        var messages: [String] = []
        var action: ((GameEventScriptMessage) throws -> Void)?
        var keeps = true

        func emit(_ message: GameEventScriptMessage) throws -> Bool { try take("emit ", message) }

        func publish(_ message: GameEventScriptMessage) throws -> GesPublishResult {
            _ = try take("publish ", message)
            return .init(localAccepted: false, outboundAttempted: false, outboundAccepted: false)
        }

        private func take(_ verb: String, _ message: GameEventScriptMessage) throws -> Bool {
            try action?(message)
            if keeps { messages.append(verb + message.name) }
            return true
        }
    }

    private struct Handler: GesNativeMessageHandler {
        func handle(_ message: GameEventScriptMessage, context: GesContext) {}
    }

    private final class Observer: GesRuntimeObserver {
        var emitted: [String] = []

        func messageEmitted(_ message: GameEventScriptMessage, id: Int64, accepted: Bool) { emitted.append(message.name) }

        func messagePublished(_ message: GameEventScriptMessage, id: Int64, result: GesPublishResult) { emitted.append(message.name) }
    }

    private struct Registry: GesExtensionRegistry, GesExtensionFunction {
        let function: (GesValue, GesContext) throws -> GesValue

        func resolve(_ reference: GesExtensionReference) -> (any GesExtensionFunction)? { reference.signatureID == "game.outside(_)" ? self : nil }

        func invoke(_ call: GesExtensionCall) throws { call.setValue(try function(call.arguments[0], call.context)) }
    }
}
