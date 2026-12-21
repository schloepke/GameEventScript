// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Portable quantity units. The names do not depend on the embedding platform.
public enum GesQuantityUnit: String, Hashable, Sendable {
    /// A unitless value.
    case none
    /// Distance measured in meters.
    case meter
    /// Duration measured in seconds.
    case second
    /// Angle measured in degrees.
    case degree
    /// Speed measured in meters per second.
    case meterPerSecond
    /// Acceleration measured in meters per second squared.
    case meterPerSecondSquared
    /// Mass measured in kilograms.
    case kilogram
    /// Force measured in newtons.
    case newton
    /// Energy measured in joules.
    case joule
    /// Power measured in watts.
    case watt
    /// Voltage measured in volts.
    case volt
    /// Current measured in amperes.
    case ampere
    /// Frequency measured in hertz.
    case hertz
    /// Area measured in square meters.
    case squareMeter
    /// Volume measured in cubic meters.
    case cubicMeter
    /// Flux or intensity measured in watts per square meter.
    case wattPerSquareMeter
    /// Temperature measured in kelvins.
    case kelvin
    /// Angular speed measured in degrees per second.
    case degreePerSecond
    /// A level on a logarithmic scale measured in decibels.
    case decibel
    /// Thermal conductance measured in watts per kelvin.
    case wattPerKelvin
    /// Heat capacity measured in joules per kelvin.
    case joulePerKelvin
    /// Pressure or stress measured in pascals.
    case pascal
    /// Density measured in kilograms per cubic meter.
    case kilogramPerCubicMeter
    /// Specific energy measured in joules per kilogram.
    case joulePerKilogram
    /// Specific heat capacity measured in joules per kilogram kelvin.
    case joulePerKilogramKelvin
    /// Torque measured in newton meters.
    case newtonMeter
    /// Moment of inertia measured in kilogram square meters.
    case kilogramSquareMeter
    /// Angular acceleration measured in degrees per second squared.
    case degreePerSecondSquared
    /// Mass flow measured in kilograms per second.
    case kilogramPerSecond
    /// Electrical resistance measured in ohms.
    case ohm
    /// Electric charge measured in coulombs.
    case coulomb
    /// An amount of data measured in bytes.
    case byte
    /// A data rate measured in bytes per second.
    case bytePerSecond
    /// A user-interface length measured in logical display points.
    case displayPoint
    /// A user-interface length measured in multiples of the theme text size.
    case em
    /// Impulse or momentum measured in newton seconds.
    case newtonSecond
    /// Spring stiffness measured in newtons per meter.
    case newtonPerMeter
    /// Damping measured in newton seconds per meter.
    case newtonSecondPerMeter
    /// Volume flow measured in cubic meters per second.
    case cubicMeterPerSecond
    /// Area density measured in kilograms per square meter.
    case kilogramPerSquareMeter
    /// Attenuation over distance measured in decibels per meter.
    case decibelPerMeter
    /// Capacitance measured in farads.
    case farad
    /// Illuminance measured in lux.
    case lux
    /// Luminous flux measured in lumens.
    case lumen
    /// Magnetic flux density measured in teslas.
    case tesla
    /// Thermal conductivity measured in watts per meter kelvin.
    case wattPerMeterKelvin
    /// Energy per area measured in joules per square meter.
    case joulePerSquareMeter
    /// Inductance measured in henries.
    case henry
    /// Radiation dose measured in sieverts.
    case sievert
    /// A user-interface length measured in characters, the advance width of the digit zero in the current font.
    case character
    /// Range per power measured in meters per watt.
    case meterPerWatt

    /// Canonical text suffix that formatting appends, such as `m`, `m/s` or `°/s`; empty for unitless values.
    public var suffix: String {
        switch self {
        case .none: ""
        case .meter: "m"
        case .second: "s"
        case .degree: "°"
        case .meterPerSecond: "m/s"
        case .meterPerSecondSquared: "m/s²"
        case .kilogram: "kg"
        case .newton: "N"
        case .joule: "J"
        case .watt: "W"
        case .volt: "V"
        case .ampere: "A"
        case .hertz: "Hz"
        case .squareMeter: "m²"
        case .cubicMeter: "m³"
        case .wattPerSquareMeter: "W/m²"
        case .kelvin: "K"
        case .degreePerSecond: "°/s"
        case .decibel: "dB"
        case .wattPerKelvin: "W/K"
        case .joulePerKelvin: "J/K"
        case .pascal: "Pa"
        case .kilogramPerCubicMeter: "kg/m³"
        case .joulePerKilogram: "J/kg"
        case .joulePerKilogramKelvin: "J/(kg·K)"
        case .newtonMeter: "N·m"
        case .kilogramSquareMeter: "kg·m²"
        case .degreePerSecondSquared: "°/s²"
        case .kilogramPerSecond: "kg/s"
        case .ohm: "Ω"
        case .coulomb: "C"
        case .byte: "B"
        case .bytePerSecond: "B/s"
        case .displayPoint: "dp"
        case .em: "em"
        case .newtonSecond: "N·s"
        case .newtonPerMeter: "N/m"
        case .newtonSecondPerMeter: "N·s/m"
        case .cubicMeterPerSecond: "m³/s"
        case .kilogramPerSquareMeter: "kg/m²"
        case .decibelPerMeter: "dB/m"
        case .farad: "F"
        case .lux: "lx"
        case .lumen: "lm"
        case .tesla: "T"
        case .wattPerMeterKelvin: "W/(m·K)"
        case .joulePerSquareMeter: "J/m²"
        case .henry: "H"
        case .sievert: "Sv"
        case .character: "ch"
        case .meterPerWatt: "m/W"
        }
    }
}
