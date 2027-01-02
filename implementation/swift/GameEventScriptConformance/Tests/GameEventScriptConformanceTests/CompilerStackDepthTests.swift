// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// Sources at the expression and statement nesting limits compile on a 512 KB thread stack, the stack of Swift
/// concurrency threads that hosts compile on; one level more reports the limit instead of exhausting the stack.
final class CompilerStackDepthTests: XCTestCase {
    private static func repeated(_ text: String, _ count: Int) -> String { String(repeating: text, count: count) }

    // The deepest forms of the recursive parser and compiler passes, each with the nesting count that reaches the
    // limit as C# counts it (a message argument adds one level): calls in nested blocks, labeled constructors, selector pipelines, lists, a predicate of nested sums.
    private static let deepestForms: [(name: String, limit: Int, source: @Sendable (Int) -> String)] = [
        (
            "calls in blocks", 30,
            { n in "function f(_ x) be x\non Start(a) {\n" + repeated("if a > 1 {\n", 31) + "emit Out(" + repeated("f(", n) + "a" + repeated(")", n) + ")\n" + repeated("}\n", 31) + "}" }
        ),
        ("vectors", 30, { n in "on Start() { emit Out(" + repeated(":Vector(x: ", n) + "1" + repeated(", y: 1)", n) + ") }" }),
        ("pipelines", 30, { n in "on Start(a) { emit Out(" + (0..<n).map { "a[:select x\($0) => " }.joined() + "1" + repeated("]", n) + ") }" }),
        ("dice patterns", 30, { n in "on Start(b) { emit Out(" + repeated("b[:has three of ", n) + "b" + repeated("]", n) + ") }" }),
        // Both limits at once: the frames of 32 bodies lie below those of the deepest expression.
        (
            "choices in blocks", 30,
            { n in "on Start(a) {\n" + repeated("if a {\n", 32) + "emit Out(" + (0..<n).map { "a[:choose 1 x\($0) where " }.joined() + "a" + repeated("]", n) + ")\n" + repeated("}\n", 32) + "}" }
        ),
        (
            "combined collections in loops", 30,
            { n in
                "on Start(a) {\n" + (0..<32).map { "for i\($0) in a {\n" }.joined() + "emit Out(" + repeated("a[:cartesian ", n) + "a" + repeated("]", n) + ")\n" + repeated("}\n", 32) + "}"
            }
        ),
        ("lists", 30, { n in "on Start() { emit Out(" + repeated("[", n) + "1" + repeated("]", n) + ") }" }),
        ("predicate", 10, { n in "function f(_ x) be x\npredicate blocked(_ x) be " + repeated("f(x + (", n) + "x" + repeated("))", n) + " > 1\non Start(a) { emit Out(blocked(a)) }" }),
        ("blocks", 32, { n in "on Start(a) {\n" + repeated("if a > 1 {\n", n) + "emit Out(a)\n" + repeated("}\n", n) + "}" }),
        (
            "returns in function blocks", 31,
            { n in
                "function f(_ x) be x\nfunction g(a) {\n" + repeated("if a > 1 {\n", n + 1) + "return " + repeated("f(", 28) + "a" + repeated(")", 28) + "\n" + repeated("}\n", n + 1)
                    + "}\non Start(a) { random with g(a: a) as :Number { emit Out(a) } }"
            }
        ),
        (
            "failures in function blocks", 31,
            { n in
                "function f(_ x) be x\nfunction g(a) {\n" + (0...n).map { "try f(a) on failure as r_\($0), d_\($0) {\n" }.joined() + "return a default " + repeated("fail (a default ", 10) + "a"
                    + repeated(")", 10) + "\n" + repeated("}\n", n + 1) + "}\non Start(a) { emit Out(g(a: a)) }"
            }
        ),
        // Iterative chains inside arguments and items count too: a call or list is one level deeper than its deepest
        // argument or item, so nesting them cannot grow without bound.
        ("chain in a call", 31, { n in "function f(_ x) be x\non Start(a) {\nlet x be f(" + Array(repeating: "a", count: n).joined(separator: " + ") + ")\nemit Out(x)\n}" }),
        ("chain in a list", 31, { n in "on Start(a) {\nlet x be [" + Array(repeating: "a", count: n).joined(separator: " + ") + "]\nemit Out(x)\n}" }),
        ("member chain in a call", 31, { n in "function f(_ x) be x\non Start(a) {\nlet x be f(a" + repeated(".x", n - 1) + ")\nemit Out(x)\n}" }),
        ("sums in calls", 15, { n in "function f(_ x) be x\non Start(a) {\nlet x be " + repeated("f(", n) + "a" + repeated(" + a)", n) + "\nemit Out(x)\n}" }),
    ]

    func testSourcesAtTheNestingLimitsCompileOnASmallStack() {
        for form in Self.deepestForms { XCTAssertEqual(Self.compileOnSmallStack(form.source(form.limit)), [], form.name) }
    }

    func testSourcesBeyondTheNestingLimitsReportTheLimit() {
        for form in Self.deepestForms { XCTAssertEqual(Self.compileOnSmallStack(form.source(form.limit + 1)), ["parse.sourceNestingExceeded"], form.name) }
    }

    // A valid acyclic chain of functions whose result types the validator derives through every call, for a predicate
    // result, a local binding and a send delay, as the call-chain probe of the C# compiler worker.
    func testALongCallChainTypesOnASmallStack() {
        let length = 5000
        var source = "function c0() be true\nfunction d0() be 1s\n"
        for index in 1..<length { source += "function c\(index)() be c\(index - 1)()\nfunction d\(index)() be d\(index - 1)()\n" }
        source += "predicate check() be c\(length - 1)()\n"
        source += "on Start {\n  let value be c\(length - 1)()\n  emit after d\(length - 1)() Done(value: value, check: check())\n}\n"
        XCTAssertEqual(Self.compileOnSmallStack(source), [])
    }

    // All errors of a document at its nesting limit are found on the same stack in Release. Debug builds need more for the check of a deep record, also
    // for a document without an error.
    func testTheDeepestDocumentIsValidatedOnASmallStack() throws {
        let set = try GesSchemaSet(sources: [
            GesSchemaSource(name: "a.gess", text: "schema :Node as {\n  name: :Text max 4\n  children: :List(:Node) max 4 depth 40 optional\n}\n")
        ])
        let text = ":Schema(:Node)\nname: 'abcde'\nchildren: " + Self.repeated("[[name: 'abcde', children: ", 30) + "[]" + Self.repeated("]]", 30) + "\n"
        let deeper = "a: " + Self.repeated("[", 64) + "word" + Self.repeated("]", 64) + "\nb: " + Self.repeated(":List(", 31) + "[word]" + Self.repeated(")", 31) + "\n"
        #if DEBUG
            let kilobytes = 2048
        #else
            let kilobytes = 512
        #endif
        XCTAssertEqual(Self.onSmallStack(kilobytes) { set.validateDocument(text).diagnostics.map(\.code) }, Array(repeating: "document.outOfRange", count: 31))
        XCTAssertFalse(Self.onSmallStack(kilobytes) { GesDocument.validate(deeper).diagnostics.map(\.code) }.isEmpty)
    }

    // The diagnostic codes of compiling `source` on a thread with a 512 KB stack; empty when compilation succeeds.
    private static func compileOnSmallStack(_ source: String) -> [String] {
        onSmallStack {
            do {
                _ = try GesProgramBuilder().addScript(source).compile()
                return []
            } catch let error as GesCompileError {
                return error.diagnostics.map(\.code)
            } catch {
                return ["\(error)"]
            }
        }
    }

    private static func onSmallStack(_ kilobytes: Int = 512, _ codes: @escaping @Sendable () -> [String]) -> [String] {
        // Written by the compiling thread before it signals and read only after the wait.
        final class Outcome: @unchecked Sendable {
            var codes: [String] = []
        }

        let outcome = Outcome()
        let done = DispatchSemaphore(value: 0)
        let thread = Thread {
            outcome.codes = codes()
            done.signal()
        }
        thread.stackSize = kilobytes * 1024
        thread.start()
        done.wait()
        return outcome.codes
    }
}
