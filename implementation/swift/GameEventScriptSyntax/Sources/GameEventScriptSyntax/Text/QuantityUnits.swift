// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesQuantityUnit {
    /// One spelling of a unit suffix. Prefixed spellings scale the decimal value exactly by the integer
    /// `factor × 10^exponent` before the single binary64 rounding, for example kWh by 36 × 10^5 and KiB by 1024; the value
    /// keeps the base unit.
    @_spi(Syntax) public struct Suffix: Sendable {
        @_spi(Syntax) public let text: String
        /// The spelling's Unicode scalars, kept so matching allocates nothing.
        @_spi(Syntax) public let scalars: [Unicode.Scalar]
        /// The spelling's UTF-8 bytes, kept so number reading compares bytes without allocating.
        @_spi(Syntax) public let utf8: [UInt8]
        @_spi(Syntax) public let unit: GesQuantityUnit
        @_spi(Syntax) public let exponent: Int
        @_spi(Syntax) public let factor: Int64

        @_spi(Syntax) public init(text: String, unit: GesQuantityUnit, exponent: Int = 0, factor: Int64 = 1) {
            self.text = text
            scalars = Array(text.unicodeScalars)
            utf8 = Array(text.utf8)
            self.unit = unit
            self.exponent = exponent
            self.factor = factor
        }
    }

    // Each spelling precedes every shorter one it starts or ends with, so a match is always the longest one; the
    // symbol precedes its ASCII spelling, which document formatting relies on.
    @_spi(Syntax) public static let suffixes: [Suffix] = [
        .init(text: "kJ/(kg·K)", unit: .joulePerKilogramKelvin, exponent: 3),
        .init(text: "kJ/(kg⋅K)", unit: .joulePerKilogramKelvin, exponent: 3),
        .init(text: "kJ/(kg*K)", unit: .joulePerKilogramKelvin, exponent: 3),
        .init(text: "J/(kg·K)", unit: .joulePerKilogramKelvin),
        .init(text: "J/(kg⋅K)", unit: .joulePerKilogramKelvin),
        .init(text: "J/(kg*K)", unit: .joulePerKilogramKelvin),
        .init(text: "W/(m·K)", unit: .wattPerMeterKelvin),
        .init(text: "W/(m⋅K)", unit: .wattPerMeterKelvin),
        .init(text: "W/(m*K)", unit: .wattPerMeterKelvin),
        .init(text: "kN·s/m", unit: .newtonSecondPerMeter, exponent: 3),
        .init(text: "kN⋅s/m", unit: .newtonSecondPerMeter, exponent: 3),
        .init(text: "kN*s/m", unit: .newtonSecondPerMeter, exponent: 3),
        .init(text: "kNs/m", unit: .newtonSecondPerMeter, exponent: 3),
        .init(text: "N·s/m", unit: .newtonSecondPerMeter),
        .init(text: "N⋅s/m", unit: .newtonSecondPerMeter),
        .init(text: "N*s/m", unit: .newtonSecondPerMeter),
        .init(text: "Ns/m", unit: .newtonSecondPerMeter),
        .init(text: "kN·s", unit: .newtonSecond, exponent: 3),
        .init(text: "kN⋅s", unit: .newtonSecond, exponent: 3),
        .init(text: "kN*s", unit: .newtonSecond, exponent: 3),
        .init(text: "kNs", unit: .newtonSecond, exponent: 3),
        .init(text: "N·s", unit: .newtonSecond),
        .init(text: "N⋅s", unit: .newtonSecond),
        .init(text: "N*s", unit: .newtonSecond),
        .init(text: "Ns", unit: .newtonSecond),
        .init(text: "kN/m", unit: .newtonPerMeter, exponent: 3),
        .init(text: "N/mm", unit: .newtonPerMeter, exponent: 3),
        .init(text: "N/m", unit: .newtonPerMeter),
        .init(text: "MJ/kg", unit: .joulePerKilogram, exponent: 6),
        .init(text: "kJ/kg", unit: .joulePerKilogram, exponent: 3),
        .init(text: "J/kg", unit: .joulePerKilogram),
        .init(text: "kg/m³", unit: .kilogramPerCubicMeter),
        .init(text: "kg/m^3", unit: .kilogramPerCubicMeter),
        .init(text: "kg/m²", unit: .kilogramPerSquareMeter),
        .init(text: "kg/m^2", unit: .kilogramPerSquareMeter),
        .init(text: "kg·m²", unit: .kilogramSquareMeter),
        .init(text: "kg⋅m²", unit: .kilogramSquareMeter),
        .init(text: "kg*m²", unit: .kilogramSquareMeter),
        .init(text: "kg·m^2", unit: .kilogramSquareMeter),
        .init(text: "kg⋅m^2", unit: .kilogramSquareMeter),
        .init(text: "kg*m^2", unit: .kilogramSquareMeter),
        .init(text: "kg/s", unit: .kilogramPerSecond),
        .init(text: "kN·m", unit: .newtonMeter, exponent: 3),
        .init(text: "kN⋅m", unit: .newtonMeter, exponent: 3),
        .init(text: "kN*m", unit: .newtonMeter, exponent: 3),
        .init(text: "kNm", unit: .newtonMeter, exponent: 3),
        .init(text: "N·m", unit: .newtonMeter),
        .init(text: "N⋅m", unit: .newtonMeter),
        .init(text: "N*m", unit: .newtonMeter),
        .init(text: "Nm", unit: .newtonMeter),
        .init(text: "deg/s²", unit: .degreePerSecondSquared),
        .init(text: "deg/s^2", unit: .degreePerSecondSquared),
        .init(text: "°/s²", unit: .degreePerSecondSquared),
        .init(text: "°/s^2", unit: .degreePerSecondSquared),
        .init(text: "mW/m²", unit: .wattPerSquareMeter, exponent: -3),
        .init(text: "mW/m^2", unit: .wattPerSquareMeter, exponent: -3),
        .init(text: "kW/m²", unit: .wattPerSquareMeter, exponent: 3),
        .init(text: "kW/m^2", unit: .wattPerSquareMeter, exponent: 3),
        .init(text: "W/m²", unit: .wattPerSquareMeter),
        .init(text: "W/m^2", unit: .wattPerSquareMeter),
        .init(text: "kJ/m²", unit: .joulePerSquareMeter, exponent: 3),
        .init(text: "kJ/m^2", unit: .joulePerSquareMeter, exponent: 3),
        .init(text: "MJ/m²", unit: .joulePerSquareMeter, exponent: 6),
        .init(text: "MJ/m^2", unit: .joulePerSquareMeter, exponent: 6),
        .init(text: "J/cm²", unit: .joulePerSquareMeter, exponent: 4),
        .init(text: "J/cm^2", unit: .joulePerSquareMeter, exponent: 4),
        .init(text: "J/m²", unit: .joulePerSquareMeter),
        .init(text: "J/m^2", unit: .joulePerSquareMeter),
        .init(text: "mW/K", unit: .wattPerKelvin, exponent: -3),
        .init(text: "kW/K", unit: .wattPerKelvin, exponent: 3),
        .init(text: "MW/K", unit: .wattPerKelvin, exponent: 6),
        .init(text: "W/K", unit: .wattPerKelvin),
        .init(text: "kJ/K", unit: .joulePerKelvin, exponent: 3),
        .init(text: "MJ/K", unit: .joulePerKelvin, exponent: 6),
        .init(text: "J/K", unit: .joulePerKelvin),
        .init(text: "m/s²", unit: .meterPerSecondSquared),
        .init(text: "m/s^2", unit: .meterPerSecondSquared),
        .init(text: "m³/s", unit: .cubicMeterPerSecond),
        .init(text: "m^3/s", unit: .cubicMeterPerSecond),
        .init(text: "mL/s", unit: .cubicMeterPerSecond, exponent: -6),
        .init(text: "L/s", unit: .cubicMeterPerSecond, exponent: -3),
        .init(text: "kbit/s", unit: .bytePerSecond, factor: 125),
        .init(text: "Mbit/s", unit: .bytePerSecond, exponent: 3, factor: 125),
        .init(text: "Gbit/s", unit: .bytePerSecond, exponent: 6, factor: 125),
        .init(text: "bit/s", unit: .bytePerSecond, exponent: -3, factor: 125),
        .init(text: "KiB/s", unit: .bytePerSecond, factor: 1024),
        .init(text: "MiB/s", unit: .bytePerSecond, factor: 1_048_576),
        .init(text: "GiB/s", unit: .bytePerSecond, factor: 1_073_741_824),
        .init(text: "kB/s", unit: .bytePerSecond, exponent: 3),
        .init(text: "MB/s", unit: .bytePerSecond, exponent: 6),
        .init(text: "GB/s", unit: .bytePerSecond, exponent: 9),
        .init(text: "B/s", unit: .bytePerSecond),
        .init(text: "dB/km", unit: .decibelPerMeter, exponent: -3),
        .init(text: "dB/m", unit: .decibelPerMeter),
        .init(text: "deg/s", unit: .degreePerSecond),
        .init(text: "cm²", unit: .squareMeter, exponent: -4),
        .init(text: "cm^2", unit: .squareMeter, exponent: -4),
        .init(text: "km²", unit: .squareMeter, exponent: 6),
        .init(text: "km^2", unit: .squareMeter, exponent: 6),
        .init(text: "cm³", unit: .cubicMeter, exponent: -6),
        .init(text: "cm^3", unit: .cubicMeter, exponent: -6),
        .init(text: "°/s", unit: .degreePerSecond),
        .init(text: "m/s", unit: .meterPerSecond),
        .init(text: "m/kW", unit: .meterPerWatt, exponent: -3),
        .init(text: "m/W", unit: .meterPerWatt),
        .init(text: "m²", unit: .squareMeter),
        .init(text: "m^2", unit: .squareMeter),
        .init(text: "m³", unit: .cubicMeter),
        .init(text: "m^3", unit: .cubicMeter),
        .init(text: "kWh", unit: .joule, exponent: 5, factor: 36),
        .init(text: "kHz", unit: .hertz, exponent: 3),
        .init(text: "MHz", unit: .hertz, exponent: 6),
        .init(text: "GHz", unit: .hertz, exponent: 9),
        .init(text: "deg", unit: .degree),
        .init(text: "rpm", unit: .degreePerSecond, factor: 6),
        .init(text: "Wh", unit: .joule, exponent: 2, factor: 36),
        .init(text: "Hz", unit: .hertz),
        .init(text: "/s", unit: .hertz),
        .init(text: "MPa", unit: .pascal, exponent: 6),
        .init(text: "kPa", unit: .pascal, exponent: 3),
        .init(text: "hPa", unit: .pascal, exponent: 2),
        .init(text: "Pa", unit: .pascal),
        .init(text: "mAh", unit: .coulomb, exponent: -1, factor: 36),
        .init(text: "Ah", unit: .coulomb, exponent: 2, factor: 36),
        .init(text: "ohm", unit: .ohm),
        .init(text: "mSv", unit: .sievert, exponent: -3),
        .init(text: "µSv", unit: .sievert, exponent: -6),
        .init(text: "μSv", unit: .sievert, exponent: -6),
        .init(text: "uSv", unit: .sievert, exponent: -6),
        .init(text: "Sv", unit: .sievert),
        .init(text: "KiB", unit: .byte, factor: 1024),
        .init(text: "MiB", unit: .byte, factor: 1_048_576),
        .init(text: "GiB", unit: .byte, factor: 1_073_741_824),
        .init(text: "TiB", unit: .byte, factor: 1_099_511_627_776),
        .init(text: "kB", unit: .byte, exponent: 3),
        .init(text: "MB", unit: .byte, exponent: 6),
        .init(text: "GB", unit: .byte, exponent: 9),
        .init(text: "TB", unit: .byte, exponent: 12),
        .init(text: "bit", unit: .byte, exponent: -3, factor: 125),
        .init(text: "dB", unit: .decibel),
        .init(text: "mΩ", unit: .ohm, exponent: -3),
        .init(text: "kΩ", unit: .ohm, exponent: 3),
        .init(text: "MΩ", unit: .ohm, exponent: 6),
        .init(text: "mΩ", unit: .ohm, exponent: -3),
        .init(text: "kΩ", unit: .ohm, exponent: 3),
        .init(text: "MΩ", unit: .ohm, exponent: 6),
        .init(text: "km", unit: .meter, exponent: 3),
        .init(text: "ms", unit: .second, exponent: -3),
        .init(text: "µs", unit: .second, exponent: -6),
        .init(text: "μs", unit: .second, exponent: -6),
        .init(text: "us", unit: .second, exponent: -6),
        .init(text: "ns", unit: .second, exponent: -9),
        .init(text: "mm", unit: .meter, exponent: -3),
        .init(text: "cm", unit: .meter, exponent: -2),
        .init(text: "µm", unit: .meter, exponent: -6),
        .init(text: "μm", unit: .meter, exponent: -6),
        .init(text: "um", unit: .meter, exponent: -6),
        .init(text: "kg", unit: .kilogram),
        .init(text: "kN", unit: .newton, exponent: 3),
        .init(text: "kJ", unit: .joule, exponent: 3),
        .init(text: "MJ", unit: .joule, exponent: 6),
        .init(text: "mW", unit: .watt, exponent: -3),
        .init(text: "kW", unit: .watt, exponent: 3),
        .init(text: "MW", unit: .watt, exponent: 6),
        .init(text: "kV", unit: .volt, exponent: 3),
        .init(text: "mV", unit: .volt, exponent: -3),
        .init(text: "mA", unit: .ampere, exponent: -3),
        .init(text: "mF", unit: .farad, exponent: -3),
        .init(text: "µF", unit: .farad, exponent: -6),
        .init(text: "μF", unit: .farad, exponent: -6),
        .init(text: "uF", unit: .farad, exponent: -6),
        .init(text: "nF", unit: .farad, exponent: -9),
        .init(text: "pF", unit: .farad, exponent: -12),
        .init(text: "mT", unit: .tesla, exponent: -3),
        .init(text: "µT", unit: .tesla, exponent: -6),
        .init(text: "μT", unit: .tesla, exponent: -6),
        .init(text: "uT", unit: .tesla, exponent: -6),
        .init(text: "nT", unit: .tesla, exponent: -9),
        .init(text: "mH", unit: .henry, exponent: -3),
        .init(text: "µH", unit: .henry, exponent: -6),
        .init(text: "μH", unit: .henry, exponent: -6),
        .init(text: "uH", unit: .henry, exponent: -6),
        .init(text: "mL", unit: .cubicMeter, exponent: -6),
        .init(text: "klx", unit: .lux, exponent: 3),
        .init(text: "lx", unit: .lux),
        .init(text: "klm", unit: .lumen, exponent: 3),
        .init(text: "lm", unit: .lumen),
        .init(text: "dp", unit: .displayPoint),
        .init(text: "em", unit: .em),
        .init(text: "ch", unit: .character),
        .init(text: "°", unit: .degree),
        .init(text: "Ω", unit: .ohm),
        .init(text: "Ω", unit: .ohm),
        .init(text: "m", unit: .meter),
        .init(text: "s", unit: .second),
        .init(text: "t", unit: .kilogram, exponent: 3),
        .init(text: "N", unit: .newton),
        .init(text: "J", unit: .joule),
        .init(text: "W", unit: .watt),
        .init(text: "V", unit: .volt),
        .init(text: "A", unit: .ampere),
        .init(text: "K", unit: .kelvin),
        .init(text: "C", unit: .coulomb),
        .init(text: "B", unit: .byte),
        .init(text: "F", unit: .farad),
        .init(text: "T", unit: .tesla),
        .init(text: "H", unit: .henry),
        .init(text: "L", unit: .cubicMeter, exponent: -3),
    ]

    // Data amounts written with a capital or a lowercase K and a capital or lowercase B are ambiguous between the decimal
    // kB and the binary KiB, so readers reject them with that hint instead of reading a product or an unknown unit. Each
    // spelling precedes the shorter one it starts with.
    private static let ambiguousSpellings: [[Unicode.Scalar]] = ["KB/s", "Kb/s", "kb/s", "KB", "Kb", "kb"].map { Array($0.unicodeScalars) }

    /// The longest ambiguous data spelling such as `KB` that starts at `start` and ends no later than `end`, or nil.
    @_spi(Syntax) public static func ambiguousSpelling(_ scalars: [Unicode.Scalar], at start: Int, end: Int) -> String? {
        for spelling in ambiguousSpellings where start + spelling.count <= end && scalars[start..<(start + spelling.count)].elementsEqual(spelling) {
            return String(String.UnicodeScalarView(spelling))
        }
        return nil
    }

    /// The spellings a reader suggests for an ambiguous data spelling, for example `kB or KiB`.
    @_spi(Syntax) public static func ambiguousSpellingHint(_ spelling: String) -> String {
        spelling.hasSuffix("/s") ? "kB/s (1000 bytes per second) or KiB/s (1024 bytes per second)" : "kB (1000 bytes) or KiB (1024 bytes)"
    }

    // The distinct units of the spelling table in table order, so the root search tests each unit once.
    private static let spelledUnits: [GesQuantityUnit] = suffixes.reduce(into: []) { units, suffix in
        if !units.contains(suffix.unit) { units.append(suffix.unit) }
    }

    /// The first scalars of every unit suffix spelling, so a lexer can skip the suffix table for unitless numbers.
    @_spi(Syntax) public static let suffixStarts = Set(suffixes.compactMap(\.scalars.first))

    /// The longest unit suffix spelling at `start` that ends at a token boundary, as its scalar count; 0 when none matches.
    @_spi(Syntax) public static func suffixLength(_ scalars: [Unicode.Scalar], at start: Int, boundary: (Unicode.Scalar) -> Bool) -> Int {
        for suffix in suffixes {
            let end = start + suffix.scalars.count
            guard end <= scalars.count, scalars[start..<end].elementsEqual(suffix.scalars) else { continue }
            if end == scalars.count || boundary(scalars[end]) { return suffix.scalars.count }
        }
        return 0
    }

    /// Stable bytecode UnitId from the Bytecode specification; it also orders units in sorting and map keys.
    @_spi(Syntax) public var unitID: UInt8 {
        switch self {
        case .none: 0
        case .degree: 1
        case .meter: 2
        case .second: 3
        case .meterPerSecond: 4
        case .meterPerSecondSquared: 5
        case .kilogram: 6
        case .newton: 7
        case .joule: 8
        case .watt: 9
        case .volt: 10
        case .ampere: 11
        case .hertz: 12
        case .squareMeter: 13
        case .cubicMeter: 14
        case .wattPerSquareMeter: 15
        case .kelvin: 16
        case .degreePerSecond: 17
        case .decibel: 18
        case .wattPerKelvin: 19
        case .joulePerKelvin: 20
        case .pascal: 21
        case .kilogramPerCubicMeter: 22
        case .joulePerKilogram: 23
        case .joulePerKilogramKelvin: 24
        case .newtonMeter: 25
        case .kilogramSquareMeter: 26
        case .degreePerSecondSquared: 27
        case .kilogramPerSecond: 28
        case .ohm: 29
        case .coulomb: 30
        case .byte: 31
        case .bytePerSecond: 32
        case .displayPoint: 33
        case .em: 34
        case .newtonSecond: 35
        case .newtonPerMeter: 36
        case .newtonSecondPerMeter: 37
        case .cubicMeterPerSecond: 38
        case .kilogramPerSquareMeter: 39
        case .decibelPerMeter: 40
        case .farad: 41
        case .lux: 42
        case .lumen: 43
        case .tesla: 44
        case .wattPerMeterKelvin: 45
        case .joulePerSquareMeter: 46
        case .henry: 47
        case .sievert: 48
        case .character: 49
        case .meterPerWatt: 50
        }
    }

    /// The unit for a bytecode UnitId, or nil for an unassigned id.
    @_spi(Syntax) public init?(unitID: UInt8) {
        switch unitID {
        case 0: self = .none
        case 1: self = .degree
        case 2: self = .meter
        case 3: self = .second
        case 4: self = .meterPerSecond
        case 5: self = .meterPerSecondSquared
        case 6: self = .kilogram
        case 7: self = .newton
        case 8: self = .joule
        case 9: self = .watt
        case 10: self = .volt
        case 11: self = .ampere
        case 12: self = .hertz
        case 13: self = .squareMeter
        case 14: self = .cubicMeter
        case 15: self = .wattPerSquareMeter
        case 16: self = .kelvin
        case 17: self = .degreePerSecond
        case 18: self = .decibel
        case 19: self = .wattPerKelvin
        case 20: self = .joulePerKelvin
        case 21: self = .pascal
        case 22: self = .kilogramPerCubicMeter
        case 23: self = .joulePerKilogram
        case 24: self = .joulePerKilogramKelvin
        case 25: self = .newtonMeter
        case 26: self = .kilogramSquareMeter
        case 27: self = .degreePerSecondSquared
        case 28: self = .kilogramPerSecond
        case 29: self = .ohm
        case 30: self = .coulomb
        case 31: self = .byte
        case 32: self = .bytePerSecond
        case 33: self = .displayPoint
        case 34: self = .em
        case 35: self = .newtonSecond
        case 36: self = .newtonPerMeter
        case 37: self = .newtonSecondPerMeter
        case 38: self = .cubicMeterPerSecond
        case 39: self = .kilogramPerSquareMeter
        case 40: self = .decibelPerMeter
        case 41: self = .farad
        case 42: self = .lux
        case 43: self = .lumen
        case 44: self = .tesla
        case 45: self = .wattPerMeterKelvin
        case 46: self = .joulePerSquareMeter
        case 47: self = .henry
        case 48: self = .sievert
        case 49: self = .character
        case 50: self = .meterPerWatt
        default: return nil
        }
    }

    /// A portable unit type name such as `meterPerSecond`; `°` is also accepted for degree.
    @_spi(Syntax) public init?(typeName: String) {
        if typeName == "°" {
            self = .degree
        } else if typeName != "none", let unit = GesQuantityUnit(rawValue: typeName) {
            self = unit
        } else {
            return nil
        }
    }

    // `:Quantity(...)` accepts none, every unit symbol and its ASCII spelling, and the long names meter, second and
    // degree. Prefixed spellings are literal sugar only. `degree` also stands for `°` because the lexer reads `°` so, and
    // the dot operator U+22C5 reads as the middle dot of `N·m`.
    @_spi(Syntax) public init?(quantityName: String) {
        let quantityName = quantityName.unicodeScalars.contains("\u{22C5}") ? String(String.UnicodeScalarView(quantityName.unicodeScalars.map { $0 == "\u{22C5}" ? "\u{00B7}" : $0 })) : quantityName
        switch quantityName {
        case "none": self = .none
        case "degree", "°", "deg": self = .degree
        case "m", "meter": self = .meter
        case "s", "second": self = .second
        case "m/s": self = .meterPerSecond
        case "m/s²", "m/s^2": self = .meterPerSecondSquared
        case "kg": self = .kilogram
        case "N": self = .newton
        case "J": self = .joule
        case "W": self = .watt
        case "V": self = .volt
        case "A": self = .ampere
        case "Hz": self = .hertz
        case "m²", "m^2": self = .squareMeter
        case "m³", "m^3": self = .cubicMeter
        case "W/m²", "W/m^2": self = .wattPerSquareMeter
        case "K": self = .kelvin
        case "°/s", "degree/s", "deg/s": self = .degreePerSecond
        case "dB": self = .decibel
        case "W/K": self = .wattPerKelvin
        case "J/K": self = .joulePerKelvin
        case "Pa": self = .pascal
        case "kg/m³", "kg/m^3": self = .kilogramPerCubicMeter
        case "J/kg": self = .joulePerKilogram
        case "J/(kg·K)", "J/(kg*K)": self = .joulePerKilogramKelvin
        case "N·m", "N*m", "Nm": self = .newtonMeter
        case "kg·m²", "kg*m²", "kg·m^2", "kg*m^2": self = .kilogramSquareMeter
        case "°/s²", "°/s^2", "degree/s²", "degree/s^2", "deg/s²", "deg/s^2": self = .degreePerSecondSquared
        case "kg/s": self = .kilogramPerSecond
        case "Ω", "Ω", "ohm": self = .ohm
        case "C": self = .coulomb
        case "B": self = .byte
        case "B/s": self = .bytePerSecond
        case "dp": self = .displayPoint
        case "em": self = .em
        case "N·s", "N*s", "Ns": self = .newtonSecond
        case "N/m": self = .newtonPerMeter
        case "N·s/m", "N*s/m", "Ns/m": self = .newtonSecondPerMeter
        case "m³/s", "m^3/s": self = .cubicMeterPerSecond
        case "kg/m²", "kg/m^2": self = .kilogramPerSquareMeter
        case "dB/m": self = .decibelPerMeter
        case "F": self = .farad
        case "lx": self = .lux
        case "lm": self = .lumen
        case "T": self = .tesla
        case "W/(m·K)", "W/(m*K)": self = .wattPerMeterKelvin
        case "J/m²", "J/m^2": self = .joulePerSquareMeter
        case "H": self = .henry
        case "Sv": self = .sievert
        case "ch": self = .character
        case "m/W": self = .meterPerWatt
        default: return nil
        }
    }

    /// A canonical unit symbol exactly as formatting writes it, for example `m/s`; the empty symbol is none.
    @_spi(Syntax) public init?(symbol: String) {
        if symbol.isEmpty {
            self = .none
            return
        }
        guard let match = GesQuantityUnit.suffixes.first(where: { $0.exponent == 0 && $0.factor == 1 && $0.text == symbol && $0.unit.suffix == symbol }) else { return nil }
        self = match.unit
    }

    // Unit of a product. Multiplying by a unitless factor keeps the unit; other products follow the closed derivation
    // table and are otherwise unsupported.
    @_spi(Syntax) public static func product(_ left: GesQuantityUnit, _ right: GesQuantityUnit) -> GesQuantityUnit? {
        if left == .none { return right }
        if right == .none { return left }
        return derivedProduct(left, right) ?? derivedProduct(right, left)
    }

    // Unit of a quotient. Dividing by a unitless divisor keeps the unit, equal units cancel, and other quotients follow
    // the closed derivation table and are otherwise unsupported.
    @_spi(Syntax) public static func quotient(_ dividend: GesQuantityUnit, _ divisor: GesQuantityUnit) -> GesQuantityUnit? {
        if divisor == .none { return dividend }
        if dividend == divisor { return GesQuantityUnit.none }
        switch (dividend, divisor) {
        case (.none, .second): return .hertz
        case (.none, .hertz): return .second
        case (.meter, .second): return .meterPerSecond
        case (.meter, .meterPerSecond): return .second
        case (.meterPerSecond, .second): return .meterPerSecondSquared
        case (.meterPerSecond, .meterPerSecondSquared): return .second
        case (.degree, .second): return .degreePerSecond
        case (.degree, .degreePerSecond): return .second
        case (.newton, .kilogram): return .meterPerSecondSquared
        case (.newton, .meterPerSecondSquared): return .kilogram
        case (.joule, .meter): return .newton
        case (.joule, .newton): return .meter
        case (.joule, .second): return .watt
        case (.joule, .watt): return .second
        case (.watt, .volt): return .ampere
        case (.watt, .ampere): return .volt
        case (.watt, .hertz): return .joule
        case (.watt, .joule): return .hertz
        case (.meterPerSecond, .hertz): return .meter
        case (.meterPerSecond, .meter): return .hertz
        case (.degreePerSecond, .hertz): return .degree
        case (.degreePerSecond, .degree): return .hertz
        case (.meterPerSecondSquared, .hertz): return .meterPerSecond
        case (.meterPerSecondSquared, .meterPerSecond): return .hertz
        case (.squareMeter, .meter): return .meter
        case (.cubicMeter, .meter): return .squareMeter
        case (.cubicMeter, .squareMeter): return .meter
        case (.watt, .squareMeter): return .wattPerSquareMeter
        case (.watt, .wattPerSquareMeter): return .squareMeter
        case (.watt, .kelvin): return .wattPerKelvin
        case (.watt, .wattPerKelvin): return .kelvin
        case (.joule, .kelvin): return .joulePerKelvin
        case (.joule, .joulePerKelvin): return .kelvin
        case (.joulePerKelvin, .second): return .wattPerKelvin
        case (.joulePerKelvin, .wattPerKelvin): return .second
        case (.wattPerKelvin, .hertz): return .joulePerKelvin
        case (.wattPerKelvin, .joulePerKelvin): return .hertz
        case (.newton, .squareMeter): return .pascal
        case (.newton, .pascal): return .squareMeter
        case (.joule, .cubicMeter): return .pascal
        case (.joule, .pascal): return .cubicMeter
        case (.pascal, .joulePerKilogram): return .kilogramPerCubicMeter
        case (.pascal, .kilogramPerCubicMeter): return .joulePerKilogram
        case (.kilogram, .cubicMeter): return .kilogramPerCubicMeter
        case (.kilogram, .kilogramPerCubicMeter): return .cubicMeter
        case (.joule, .kilogram): return .joulePerKilogram
        case (.joule, .joulePerKilogram): return .kilogram
        case (.joulePerKilogram, .kelvin): return .joulePerKilogramKelvin
        case (.joulePerKilogram, .joulePerKilogramKelvin): return .kelvin
        case (.joulePerKelvin, .kilogram): return .joulePerKilogramKelvin
        case (.joulePerKelvin, .joulePerKilogramKelvin): return .kilogram
        case (.kilogramSquareMeter, .kilogram): return .squareMeter
        case (.kilogramSquareMeter, .squareMeter): return .kilogram
        case (.degreePerSecond, .second): return .degreePerSecondSquared
        case (.degreePerSecond, .degreePerSecondSquared): return .second
        case (.degreePerSecondSquared, .hertz): return .degreePerSecond
        case (.degreePerSecondSquared, .degreePerSecond): return .hertz
        case (.kilogram, .second): return .kilogramPerSecond
        case (.kilogram, .kilogramPerSecond): return .second
        case (.kilogramPerSecond, .hertz): return .kilogram
        case (.kilogramPerSecond, .kilogram): return .hertz
        case (.volt, .ampere): return .ohm
        case (.volt, .ohm): return .ampere
        case (.coulomb, .second): return .ampere
        case (.coulomb, .ampere): return .second
        case (.ampere, .hertz): return .coulomb
        case (.ampere, .coulomb): return .hertz
        case (.joule, .volt): return .coulomb
        case (.joule, .coulomb): return .volt
        case (.byte, .second): return .bytePerSecond
        case (.byte, .bytePerSecond): return .second
        case (.newtonSecond, .kilogram): return .meterPerSecond
        case (.newtonSecond, .second): return .newton
        case (.newton, .meter): return .newtonPerMeter
        case (.cubicMeter, .second): return .cubicMeterPerSecond
        case (.kilogram, .squareMeter): return .kilogramPerSquareMeter
        case (.coulomb, .volt): return .farad
        case (.lumen, .squareMeter): return .lux
        case (.joule, .squareMeter): return .joulePerSquareMeter
        case (.wattPerKelvin, .meter): return .wattPerMeterKelvin
        case (.wattPerKelvin, .wattPerMeterKelvin): return .meter
        case (.meter, .watt): return .meterPerWatt
        case (.meter, .meterPerWatt): return .watt
        default: return nil
        }
    }

    // Unit of a power. Exponents 0 and 1 give none and the unit itself; 2 and 3 follow the product derivations, and
    // the square and cube root exponents 0.5 and binary64 1/3 invert them, so `m` squared is `m²` and the cube root of
    // `m³` is `m`. Every other quantity power is unsupported.
    @_spi(Syntax) public static func power(_ unit: GesQuantityUnit, _ exponent: Double) -> GesQuantityUnit? {
        if unit == .none || exponent == 0 { return GesQuantityUnit.none }
        if exponent == 1 { return unit }
        if exponent == 2 { return product(unit, unit) }
        if exponent == 3 { return product(unit, unit).flatMap { product($0, unit) } }
        guard exponent == 0.5 || exponent == 1.0 / 3.0 else { return nil }
        // Every unit has its symbol in the spelling table, so the search needs no UnitId bound.
        return spelledUnits.first { power($0, exponent == 0.5 ? 2 : 3) == unit }
    }

    // Percentages scale and offset a quantity by its own magnitude. A decibel level is logarithmic, so a percentage of
    // it has no meaning and every arithmetic combination with a percentage is invalid.
    @_spi(Syntax) public var acceptsPercentage: Bool { self != .decibel }

    private static func derivedProduct(_ left: GesQuantityUnit, _ right: GesQuantityUnit) -> GesQuantityUnit? {
        switch (left, right) {
        case (.meterPerSecond, .second): .meter
        case (.meterPerSecondSquared, .second): .meterPerSecond
        case (.degreePerSecond, .second): .degree
        case (.kilogram, .meterPerSecondSquared): .newton
        case (.newton, .meter): .joule
        case (.watt, .second): .joule
        case (.volt, .ampere): .watt
        case (.hertz, .second): GesQuantityUnit.none
        case (.meter, .hertz): .meterPerSecond
        case (.degree, .hertz): .degreePerSecond
        case (.meterPerSecond, .hertz): .meterPerSecondSquared
        case (.joule, .hertz): .watt
        case (.meter, .meter): .squareMeter
        case (.squareMeter, .meter): .cubicMeter
        case (.wattPerSquareMeter, .squareMeter): .watt
        case (.wattPerKelvin, .kelvin): .watt
        case (.joulePerKelvin, .kelvin): .joule
        case (.wattPerKelvin, .second): .joulePerKelvin
        case (.joulePerKelvin, .hertz): .wattPerKelvin
        case (.pascal, .squareMeter): .newton
        case (.pascal, .cubicMeter): .joule
        case (.kilogramPerCubicMeter, .joulePerKilogram): .pascal
        case (.kilogramPerCubicMeter, .cubicMeter): .kilogram
        case (.joulePerKilogram, .kilogram): .joule
        case (.joulePerKilogramKelvin, .kelvin): .joulePerKilogram
        case (.joulePerKilogramKelvin, .kilogram): .joulePerKelvin
        case (.kilogram, .squareMeter): .kilogramSquareMeter
        case (.degreePerSecondSquared, .second): .degreePerSecond
        case (.degreePerSecond, .hertz): .degreePerSecondSquared
        case (.kilogramPerSecond, .second): .kilogram
        case (.kilogram, .hertz): .kilogramPerSecond
        case (.ohm, .ampere): .volt
        case (.ampere, .second): .coulomb
        case (.coulomb, .hertz): .ampere
        case (.volt, .coulomb): .joule
        case (.bytePerSecond, .second): .byte
        case (.newton, .second): .newtonSecond
        case (.kilogram, .meterPerSecond): .newtonSecond
        case (.newtonPerMeter, .meter): .newton
        case (.newtonSecondPerMeter, .meterPerSecond): .newton
        case (.cubicMeterPerSecond, .second): .cubicMeter
        case (.kilogramPerSquareMeter, .squareMeter): .kilogram
        case (.decibelPerMeter, .meter): .decibel
        case (.farad, .volt): .coulomb
        case (.lux, .squareMeter): .lumen
        case (.joulePerSquareMeter, .squareMeter): .joule
        case (.wattPerMeterKelvin, .meter): .wattPerKelvin
        case (.meterPerWatt, .watt): .meter
        default: nil
        }
    }
}
