// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

#if canImport(Darwin)
    import Darwin
#elseif canImport(Glibc)
    import Glibc
#elseif canImport(Musl)
    import Musl
#elseif canImport(Android)
    import Android
#elseif canImport(WASILibc)
    import WASILibc
#endif

extension GesNumber {
    /// A binary64 power: NaN for NaN, the platform's pow, and for the exponent 0.5, which `sqrt` and `√` lower to, the
    /// correctly rounded square root, so that a root has the same bits on every platform.
    static func power(_ left: Double, _ right: Double) -> Double {
        left.isNaN || right.isNaN ? .nan : right == 0.5 ? squareRoot(left) : pow(left, right)
    }

    /// The square root that pow gives for the exponent 0.5: correctly rounded, and +infinity for -infinity.
    static func squareRoot(_ value: Double) -> Double { value == -.infinity ? .infinity : value.squareRoot() }
}
