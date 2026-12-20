// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Api;

/// <summary>
/// Defines the supported game event script bytecode instruction unit values.
/// </summary>
public enum GesQuantityUnit : byte
{
    /// <summary>
    /// Identifies the unit none value.
    /// </summary>
    UnitNone = 0,
    /// <summary>
    /// Identifies the unit degree value.
    /// </summary>
    UnitDegree = 1,
    /// <summary>
    /// Identifies the unit meter value.
    /// </summary>
    UnitMeter = 2,
    /// <summary>
    /// Identifies the unit second value.
    /// </summary>
    UnitSecond = 3,
    /// <summary>
    /// Identifies the meter per second (m/s), for speed.
    /// </summary>
    UnitMeterPerSecond = 4,
    /// <summary>
    /// Identifies the meter per second squared (m/s²), for acceleration.
    /// </summary>
    UnitMeterPerSecondSquared = 5,
    /// <summary>
    /// Identifies the kilogram (kg), for mass.
    /// </summary>
    UnitKilogram = 6,
    /// <summary>
    /// Identifies the newton (N), for force.
    /// </summary>
    UnitNewton = 7,
    /// <summary>
    /// Identifies the joule (J), for energy.
    /// </summary>
    UnitJoule = 8,
    /// <summary>
    /// Identifies the watt (W), for power.
    /// </summary>
    UnitWatt = 9,
    /// <summary>
    /// Identifies the volt (V), for voltage.
    /// </summary>
    UnitVolt = 10,
    /// <summary>
    /// Identifies the ampere (A), for current.
    /// </summary>
    UnitAmpere = 11,
    /// <summary>
    /// Identifies the hertz (Hz), for frequency.
    /// </summary>
    UnitHertz = 12,
    /// <summary>
    /// Identifies the square meter (m²), for areas.
    /// </summary>
    UnitSquareMeter = 13,
    /// <summary>
    /// Identifies the cubic meter (m³), for volumes.
    /// </summary>
    UnitCubicMeter = 14,
    /// <summary>
    /// Identifies the watt per square meter (W/m²), for flux and intensity.
    /// </summary>
    UnitWattPerSquareMeter = 15,
    /// <summary>
    /// Identifies the kelvin (K), for temperature.
    /// </summary>
    UnitKelvin = 16,
    /// <summary>
    /// Identifies the degree per second (°/s), for angular speed.
    /// </summary>
    UnitDegreePerSecond = 17,
    /// <summary>
    /// Identifies the decibel (dB), for levels on a logarithmic scale.
    /// </summary>
    UnitDecibel = 18,
    /// <summary>
    /// Identifies the watt per kelvin (W/K), for thermal conductance.
    /// </summary>
    UnitWattPerKelvin = 19,
    /// <summary>
    /// Identifies the joule per kelvin (J/K), for heat capacity.
    /// </summary>
    UnitJoulePerKelvin = 20,
    /// <summary>
    /// Identifies the pascal (Pa), for pressure and stress.
    /// </summary>
    UnitPascal = 21,
    /// <summary>
    /// Identifies the kilogram per cubic meter (kg/m³), for density.
    /// </summary>
    UnitKilogramPerCubicMeter = 22,
    /// <summary>
    /// Identifies the joule per kilogram (J/kg), for specific energy.
    /// </summary>
    UnitJoulePerKilogram = 23,
    /// <summary>
    /// Identifies the joule per kilogram kelvin (J/(kg·K)), for specific heat capacity.
    /// </summary>
    UnitJoulePerKilogramKelvin = 24,
    /// <summary>
    /// Identifies the newton meter (N·m), for torque.
    /// </summary>
    UnitNewtonMeter = 25,
    /// <summary>
    /// Identifies the kilogram square meter (kg·m²), for moment of inertia.
    /// </summary>
    UnitKilogramSquareMeter = 26,
    /// <summary>
    /// Identifies the degree per second squared (°/s²), for angular acceleration.
    /// </summary>
    UnitDegreePerSecondSquared = 27,
    /// <summary>
    /// Identifies the kilogram per second (kg/s), for mass flow.
    /// </summary>
    UnitKilogramPerSecond = 28,
    /// <summary>
    /// Identifies the ohm (Ω), for electrical resistance.
    /// </summary>
    UnitOhm = 29,
    /// <summary>
    /// Identifies the coulomb (C), for electric charge.
    /// </summary>
    UnitCoulomb = 30,
    /// <summary>
    /// Identifies the byte (B), for amounts of data.
    /// </summary>
    UnitByte = 31,
    /// <summary>
    /// Identifies the byte per second (B/s), for data rates.
    /// </summary>
    UnitBytePerSecond = 32,
    /// <summary>
    /// Identifies the display point (dp), a logical user-interface point.
    /// </summary>
    UnitDisplayPoint = 33,
    /// <summary>
    /// Identifies the em (em), a multiple of the theme text size.
    /// </summary>
    UnitEm = 34,
    /// <summary>
    /// Identifies the newton second (N·s), for impulse and momentum.
    /// </summary>
    UnitNewtonSecond = 35,
    /// <summary>
    /// Identifies the newton per meter (N/m), for spring stiffness.
    /// </summary>
    UnitNewtonPerMeter = 36,
    /// <summary>
    /// Identifies the newton second per meter (N·s/m), for damping.
    /// </summary>
    UnitNewtonSecondPerMeter = 37,
    /// <summary>
    /// Identifies the cubic meter per second (m³/s), for volume flow.
    /// </summary>
    UnitCubicMeterPerSecond = 38,
    /// <summary>
    /// Identifies the kilogram per square meter (kg/m²), for area density.
    /// </summary>
    UnitKilogramPerSquareMeter = 39,
    /// <summary>
    /// Identifies the decibel per meter (dB/m), for attenuation over distance.
    /// </summary>
    UnitDecibelPerMeter = 40,
    /// <summary>
    /// Identifies the farad (F), for capacitance.
    /// </summary>
    UnitFarad = 41,
    /// <summary>
    /// Identifies the lux (lx), for illuminance.
    /// </summary>
    UnitLux = 42,
    /// <summary>
    /// Identifies the lumen (lm), for luminous flux.
    /// </summary>
    UnitLumen = 43,
    /// <summary>
    /// Identifies the tesla (T), for magnetic flux density.
    /// </summary>
    UnitTesla = 44,
    /// <summary>
    /// Identifies the watt per meter kelvin (W/(m·K)), for thermal conductivity.
    /// </summary>
    UnitWattPerMeterKelvin = 45,
    /// <summary>
    /// Identifies the joule per square meter (J/m²), for energy per area.
    /// </summary>
    UnitJoulePerSquareMeter = 46,
    /// <summary>
    /// Identifies the henry (H), for inductance.
    /// </summary>
    UnitHenry = 47,
    /// <summary>
    /// Identifies the sievert (Sv), for radiation dose.
    /// </summary>
    UnitSievert = 48,
    /// <summary>
    /// Identifies the character (ch), the advance width of the digit zero in the current font.
    /// </summary>
    UnitCharacter = 49,
    /// <summary>
    /// Identifies the meter per watt (m/W), for range per power.
    /// </summary>
    UnitMeterPerWatt = 50,

    /// <summary>
    /// Identifies the unit invalid value.
    /// </summary>
    UnitInvalid = 255 // Sentinel for invalid or unsupported unit input.
}
