// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import XCTest

/// The measured upper bounds of the allocation benchmarks hold for the optimizer of Swift 6.4 and later, with which they were
/// measured; older compilers leave more temporary objects. Those still run the measurements and every zero bound.
enum AllocationBounds {
    static var measured: Bool {
        #if compiler(>=6.4)
            return true
        #else
            return false
        #endif
    }

    static func check(_ allocations: Double, _ bound: Double, _ row: String = "", file: StaticString = #filePath, line: UInt = #line) {
        guard measured || bound == 0 else { return }
        XCTAssertLessThanOrEqual(allocations, bound, row, file: file, line: line)
    }
}
