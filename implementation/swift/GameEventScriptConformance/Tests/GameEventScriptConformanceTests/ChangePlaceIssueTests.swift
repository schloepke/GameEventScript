// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// Issues at places (specs/HostRuntime.md#issues-at-places). Markdown Conformance (runtime.change-request-handlers and
/// runtime.change-requests) owns the mapping; these tests keep the native argument checks and the operations that name no entry.
final class ChangePlaceIssueTests: XCTestCase {
    private static func entry(_ id: Int64) throws -> GesHandle { try GesHandle(typeName: "Profile", id: .integer(id)) }

    private static func set(_ id: Int64, _ path: String?) throws -> GesChangeOperation {
        try GesChangeOperation(verb: .set, typeName: "Profile", entry: entry(id), path: path, operand: .integer(1))
    }

    func testArgumentsAreChecked() throws {
        XCTAssertThrowsError(try GesChangePlaceIssue(entry: Self.entry(1), path: "card..bio"))
        XCTAssertThrowsError(try GesChangePlaceIssue(entry: Self.entry(1), path: "steps[0]"))
        XCTAssertThrowsError(try GesChangePlaceIssue(entry: Self.entry(1), path: "level", detail: "#full"))
        let issue = try GesChangePlaceIssue(entry: Self.entry(1), path: "steps[2].name", detail: "empty")
        XCTAssertEqual(issue.path, "steps[2].name")
        XCTAssertEqual(issue.detail, "empty")
        XCTAssertEqual(issue, try GesChangePlaceIssue(entry: Self.entry(1), path: "steps[2].name", detail: "empty"))

        let request = try GesChangeRequest(author: 2, transaction: 1, operations: [Self.set(1, "level")])
        XCTAssertThrowsError(try request.issues(at: [GesChangePlaceIssue(entry: Self.entry(2), path: "level")]))
    }

    func testARemovalOfTheWholeTypeContainsEveryPlace() throws {
        let request = try GesChangeRequest(
            author: 2,
            transaction: 1,
            operations: [Self.set(1, "level"), GesChangeOperation(verb: .removeAll, typeName: "Profile", entry: nil, path: nil), Self.set(2, "card.bio")]
        )

        let issues = try request.issues(at: [GesChangePlaceIssue(entry: Self.entry(1), path: "card.bio", detail: "bad"), GesChangePlaceIssue(entry: Self.entry(2), path: "level", detail: "low")])

        // The second issue concerns only the removal, which keeps the first; the unrelated `card.bio` takes none.
        XCTAssertEqual(issues, [try GesChangeIssue(operation: 1, detail: "bad")])
    }
}
