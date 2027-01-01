// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime

final class Receiver: GesNativeMessageHandler {
    var value: GesValue = .nothing

    func handle(_ message: GameEventScriptMessage, context: GesContext) throws { value = message.arguments[0] }
}

let receiver = Receiver()
let program = try GameEventScriptProgram.read(Array(Data(contentsOf: URL(fileURLWithPath: CommandLine.arguments[1]))))
let host = try GameEventScriptHost.makeBuilder().withRandomSeed(1).build()
_ = try host.subscribeMessageName("Done", handler: receiver)
_ = try host.load(program)
let startup = try host.start()
precondition(startup.state == .ready)
let message = try GameEventScriptMessage(name: "Start", arguments: [.init(name: "value", value: .text("41"))])
let accepted = try host.receive(message)
precondition(accepted)
let execution = try host.runToCompletion()
precondition(execution.state == .completed)
precondition(receiver.value == .integer(42))
// A script is checked without the compiler.
let schemas = try GesSchemaSet(sources: [.init(name: "game.gess", text: "module game\nmessage Hit(a: :Number)\nmessage Out(value: :Number)\n")])
let script = "import inbound Hit from game\non Hit(a) { emit Out(value: b) }\non Hti(a) {}\n"
let validation = GesScriptValidator().withSchemas(schemas).withImports("outbound Out from game").addScript(script, sourceName: "main.ges").validate()
precondition(validation.diagnostics.map { "\($0.severity) \($0.code) \($0.sourceLocation?.line ?? 0)" } == ["error validate.unresolvedVariable 2", "warning validate.unreachableHandler 3"])
print("SwiftPM Runtime-only consumer passed")
