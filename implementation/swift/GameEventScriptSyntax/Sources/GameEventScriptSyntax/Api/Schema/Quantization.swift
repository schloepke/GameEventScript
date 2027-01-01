// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The arithmetic of a range with a step `p / 10^k` in binary64 (specs/Schemas.md#decimal-form), which the ids of several values and the
/// wire rules share. No formula adds next to a multiplication, so that no compiler can fuse them.
@_spi(Syntax) public enum GesQuantization {
    /// The steps of a value from zero, before they are rounded.
    @_spi(Syntax) @inlinable public static func quotient(_ value: Double, _ tenPower: Double, _ numerator: Double) -> Double { value * tenPower / numerator }

    @_spi(Syntax) @inlinable public static func nearest(_ quotient: Double) -> Int64 { Int64(quotient.rounded(.toNearestOrEven)) }

    @_spi(Syntax) @inlinable public static func value(_ index: UInt64, lower: Int64, numerator: Int64, tenPower: Double) -> Double {
        Double((Int64(bitPattern: index) &+ lower) &* numerator) / tenPower
    }
}
