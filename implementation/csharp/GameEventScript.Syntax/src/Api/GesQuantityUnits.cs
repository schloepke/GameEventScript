// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using static GameEventScript.Api.GesQuantityUnit;

namespace GameEventScript.Api;

/// <summary>
/// Names, spellings and arithmetic of the closed set of GameEventScript quantity units.
/// </summary>
public static class GesQuantityUnits
{
    // One spelling of a unit suffix. Prefixed spellings scale the decimal value exactly by the integer Factor × 10^Exponent
    // before the single binary64 rounding, for example kWh by 36 × 10^5 and KiB by 1024; the value keeps the base unit.
    internal readonly struct Suffix
    {
        internal Suffix(string text, GesQuantityUnit unit, int exponent = 0, long factor = 1)
        {
            Text = text;
            Unit = unit;
            Exponent = exponent;
            Factor = factor;
        }

        internal string Text { get; }
        internal GesQuantityUnit Unit { get; }
        internal int Exponent { get; }
        internal long Factor { get; }
    }

    // Each spelling precedes every shorter one it starts or ends with, so a match is always the longest one; the
    // symbol precedes its ASCII spelling, which document formatting relies on.
    internal static readonly Suffix[] Suffixes =
    [
        new("kJ/(kg·K)", UnitJoulePerKilogramKelvin, 3),
        new("kJ/(kg⋅K)", UnitJoulePerKilogramKelvin, 3),
        new("kJ/(kg*K)", UnitJoulePerKilogramKelvin, 3),
        new("J/(kg·K)", UnitJoulePerKilogramKelvin),
        new("J/(kg⋅K)", UnitJoulePerKilogramKelvin),
        new("J/(kg*K)", UnitJoulePerKilogramKelvin),
        new("W/(m·K)", UnitWattPerMeterKelvin),
        new("W/(m⋅K)", UnitWattPerMeterKelvin),
        new("W/(m*K)", UnitWattPerMeterKelvin),
        new("kN·s/m", UnitNewtonSecondPerMeter, 3),
        new("kN⋅s/m", UnitNewtonSecondPerMeter, 3),
        new("kN*s/m", UnitNewtonSecondPerMeter, 3),
        new("kNs/m", UnitNewtonSecondPerMeter, 3),
        new("N·s/m", UnitNewtonSecondPerMeter),
        new("N⋅s/m", UnitNewtonSecondPerMeter),
        new("N*s/m", UnitNewtonSecondPerMeter),
        new("Ns/m", UnitNewtonSecondPerMeter),
        new("kN·s", UnitNewtonSecond, 3),
        new("kN⋅s", UnitNewtonSecond, 3),
        new("kN*s", UnitNewtonSecond, 3),
        new("kNs", UnitNewtonSecond, 3),
        new("N·s", UnitNewtonSecond),
        new("N⋅s", UnitNewtonSecond),
        new("N*s", UnitNewtonSecond),
        new("Ns", UnitNewtonSecond),
        new("kN/m", UnitNewtonPerMeter, 3),
        new("N/mm", UnitNewtonPerMeter, 3),
        new("N/m", UnitNewtonPerMeter),
        new("MJ/kg", UnitJoulePerKilogram, 6),
        new("kJ/kg", UnitJoulePerKilogram, 3),
        new("J/kg", UnitJoulePerKilogram),
        new("kg/m³", UnitKilogramPerCubicMeter),
        new("kg/m^3", UnitKilogramPerCubicMeter),
        new("kg/m²", UnitKilogramPerSquareMeter),
        new("kg/m^2", UnitKilogramPerSquareMeter),
        new("kg·m²", UnitKilogramSquareMeter),
        new("kg⋅m²", UnitKilogramSquareMeter),
        new("kg*m²", UnitKilogramSquareMeter),
        new("kg·m^2", UnitKilogramSquareMeter),
        new("kg⋅m^2", UnitKilogramSquareMeter),
        new("kg*m^2", UnitKilogramSquareMeter),
        new("kg/s", UnitKilogramPerSecond),
        new("kN·m", UnitNewtonMeter, 3),
        new("kN⋅m", UnitNewtonMeter, 3),
        new("kN*m", UnitNewtonMeter, 3),
        new("kNm", UnitNewtonMeter, 3),
        new("N·m", UnitNewtonMeter),
        new("N⋅m", UnitNewtonMeter),
        new("N*m", UnitNewtonMeter),
        new("Nm", UnitNewtonMeter),
        new("deg/s²", UnitDegreePerSecondSquared),
        new("deg/s^2", UnitDegreePerSecondSquared),
        new("°/s²", UnitDegreePerSecondSquared),
        new("°/s^2", UnitDegreePerSecondSquared),
        new("mW/m²", UnitWattPerSquareMeter, -3),
        new("mW/m^2", UnitWattPerSquareMeter, -3),
        new("kW/m²", UnitWattPerSquareMeter, 3),
        new("kW/m^2", UnitWattPerSquareMeter, 3),
        new("W/m²", UnitWattPerSquareMeter),
        new("W/m^2", UnitWattPerSquareMeter),
        new("kJ/m²", UnitJoulePerSquareMeter, 3),
        new("kJ/m^2", UnitJoulePerSquareMeter, 3),
        new("MJ/m²", UnitJoulePerSquareMeter, 6),
        new("MJ/m^2", UnitJoulePerSquareMeter, 6),
        new("J/cm²", UnitJoulePerSquareMeter, 4),
        new("J/cm^2", UnitJoulePerSquareMeter, 4),
        new("J/m²", UnitJoulePerSquareMeter),
        new("J/m^2", UnitJoulePerSquareMeter),
        new("mW/K", UnitWattPerKelvin, -3),
        new("kW/K", UnitWattPerKelvin, 3),
        new("MW/K", UnitWattPerKelvin, 6),
        new("W/K", UnitWattPerKelvin),
        new("kJ/K", UnitJoulePerKelvin, 3),
        new("MJ/K", UnitJoulePerKelvin, 6),
        new("J/K", UnitJoulePerKelvin),
        new("m/s²", UnitMeterPerSecondSquared),
        new("m/s^2", UnitMeterPerSecondSquared),
        new("m³/s", UnitCubicMeterPerSecond),
        new("m^3/s", UnitCubicMeterPerSecond),
        new("mL/s", UnitCubicMeterPerSecond, -6),
        new("L/s", UnitCubicMeterPerSecond, -3),
        new("kbit/s", UnitBytePerSecond, 0, 125),
        new("Mbit/s", UnitBytePerSecond, 3, 125),
        new("Gbit/s", UnitBytePerSecond, 6, 125),
        new("bit/s", UnitBytePerSecond, -3, 125),
        new("KiB/s", UnitBytePerSecond, 0, 1024),
        new("MiB/s", UnitBytePerSecond, 0, 1048576),
        new("GiB/s", UnitBytePerSecond, 0, 1073741824),
        new("kB/s", UnitBytePerSecond, 3),
        new("MB/s", UnitBytePerSecond, 6),
        new("GB/s", UnitBytePerSecond, 9),
        new("B/s", UnitBytePerSecond),
        new("dB/km", UnitDecibelPerMeter, -3),
        new("dB/m", UnitDecibelPerMeter),
        new("deg/s", UnitDegreePerSecond),
        new("cm²", UnitSquareMeter, -4),
        new("cm^2", UnitSquareMeter, -4),
        new("km²", UnitSquareMeter, 6),
        new("km^2", UnitSquareMeter, 6),
        new("cm³", UnitCubicMeter, -6),
        new("cm^3", UnitCubicMeter, -6),
        new("°/s", UnitDegreePerSecond),
        new("m/s", UnitMeterPerSecond),
        new("m/kW", UnitMeterPerWatt, -3),
        new("m/W", UnitMeterPerWatt),
        new("m²", UnitSquareMeter),
        new("m^2", UnitSquareMeter),
        new("m³", UnitCubicMeter),
        new("m^3", UnitCubicMeter),
        new("kWh", UnitJoule, 5, 36),
        new("kHz", UnitHertz, 3),
        new("MHz", UnitHertz, 6),
        new("GHz", UnitHertz, 9),
        new("deg", UnitDegree),
        new("rpm", UnitDegreePerSecond, 0, 6),
        new("Wh", UnitJoule, 2, 36),
        new("Hz", UnitHertz),
        new("/s", UnitHertz),
        new("MPa", UnitPascal, 6),
        new("kPa", UnitPascal, 3),
        new("hPa", UnitPascal, 2),
        new("Pa", UnitPascal),
        new("mAh", UnitCoulomb, -1, 36),
        new("Ah", UnitCoulomb, 2, 36),
        new("ohm", UnitOhm),
        new("mSv", UnitSievert, -3),
        new("µSv", UnitSievert, -6),
        new("μSv", UnitSievert, -6),
        new("uSv", UnitSievert, -6),
        new("Sv", UnitSievert),
        new("KiB", UnitByte, 0, 1024),
        new("MiB", UnitByte, 0, 1048576),
        new("GiB", UnitByte, 0, 1073741824),
        new("TiB", UnitByte, 0, 1099511627776L),
        new("kB", UnitByte, 3),
        new("MB", UnitByte, 6),
        new("GB", UnitByte, 9),
        new("TB", UnitByte, 12),
        new("bit", UnitByte, -3, 125),
        new("dB", UnitDecibel),
        new("mΩ", UnitOhm, -3),
        new("kΩ", UnitOhm, 3),
        new("MΩ", UnitOhm, 6),
        new("mΩ", UnitOhm, -3),
        new("kΩ", UnitOhm, 3),
        new("MΩ", UnitOhm, 6),
        new("km", UnitMeter, 3),
        new("ms", UnitSecond, -3),
        new("µs", UnitSecond, -6),
        new("μs", UnitSecond, -6),
        new("us", UnitSecond, -6),
        new("ns", UnitSecond, -9),
        new("mm", UnitMeter, -3),
        new("cm", UnitMeter, -2),
        new("µm", UnitMeter, -6),
        new("μm", UnitMeter, -6),
        new("um", UnitMeter, -6),
        new("kg", UnitKilogram),
        new("kN", UnitNewton, 3),
        new("kJ", UnitJoule, 3),
        new("MJ", UnitJoule, 6),
        new("mW", UnitWatt, -3),
        new("kW", UnitWatt, 3),
        new("MW", UnitWatt, 6),
        new("kV", UnitVolt, 3),
        new("mV", UnitVolt, -3),
        new("mA", UnitAmpere, -3),
        new("mF", UnitFarad, -3),
        new("µF", UnitFarad, -6),
        new("μF", UnitFarad, -6),
        new("uF", UnitFarad, -6),
        new("nF", UnitFarad, -9),
        new("pF", UnitFarad, -12),
        new("mT", UnitTesla, -3),
        new("µT", UnitTesla, -6),
        new("μT", UnitTesla, -6),
        new("uT", UnitTesla, -6),
        new("nT", UnitTesla, -9),
        new("mH", UnitHenry, -3),
        new("µH", UnitHenry, -6),
        new("μH", UnitHenry, -6),
        new("uH", UnitHenry, -6),
        new("mL", UnitCubicMeter, -6),
        new("klx", UnitLux, 3),
        new("lx", UnitLux),
        new("klm", UnitLumen, 3),
        new("lm", UnitLumen),
        new("dp", UnitDisplayPoint),
        new("em", UnitEm),
        new("ch", UnitCharacter),
        new("°", UnitDegree),
        new("Ω", UnitOhm),
        new("Ω", UnitOhm),
        new("m", UnitMeter),
        new("s", UnitSecond),
        new("t", UnitKilogram, 3),
        new("N", UnitNewton),
        new("J", UnitJoule),
        new("W", UnitWatt),
        new("V", UnitVolt),
        new("A", UnitAmpere),
        new("K", UnitKelvin),
        new("C", UnitCoulomb),
        new("B", UnitByte),
        new("F", UnitFarad),
        new("T", UnitTesla),
        new("H", UnitHenry),
        new("L", UnitCubicMeter, -3),
    ];

    // Data amounts written with a capital or a lowercase K and a capital or lowercase B are ambiguous between the decimal
    // kB and the binary KiB, so readers reject them with that hint instead of reading a product or an unknown unit. Each
    // spelling precedes the shorter one it starts with.
    private static readonly string[] AmbiguousSpellings = ["KB/s", "Kb/s", "kb/s", "KB", "Kb", "kb"];

    // The longest ambiguous data spelling that starts at `start` and ends no later than `end`, or null.
    internal static string? AmbiguousSpellingAt(string text, int start, int end)
    {
        foreach (var spelling in AmbiguousSpellings)
            if (start + spelling.Length <= end && string.CompareOrdinal(text, start, spelling, 0, spelling.Length) == 0) return spelling;
        return null;
    }

    // The spellings a reader suggests for an ambiguous data spelling, for example `kB or KiB`.
    internal static string AmbiguousSpellingHint(string spelling)
        => spelling.EndsWith("/s", StringComparison.Ordinal) ? "kB/s (1000 bytes per second) or KiB/s (1024 bytes per second)" : "kB (1000 bytes) or KiB (1024 bytes)";

    // The distinct units of the spelling table in table order, so the root search tests each unit once.
    private static readonly GesQuantityUnit[] SpelledUnits = DistinctSpelledUnits();

    private static GesQuantityUnit[] DistinctSpelledUnits()
    {
        var units = new List<GesQuantityUnit>();
        foreach (var suffix in Suffixes)
            if (!units.Contains(suffix.Unit)) units.Add(suffix.Unit);
        return units.ToArray();
    }

    /// <summary>
    /// Determines whether the unit is a defined quantity unit other than none.
    /// </summary>
    /// <param name="unit">The unit value.</param>
    /// <returns><see langword="true"/> for a defined unit other than <see cref="GesQuantityUnit.UnitNone"/>.</returns>
    public static bool IsNumericUnit(this GesQuantityUnit unit)
        => (uint)unit - 1 <= (uint)UnitMeterPerWatt - 1; // UnitIds 1 to 50

    internal static GesQuantityUnit ToStoredUnit(this GesQuantityUnit? unit)
        => unit is { } value && value.IsNumericUnit() ? value : UnitNone;

    internal static GesQuantityUnit ToStoredUnit(this GesQuantityUnit unit)
        => unit.IsNumericUnit() ? unit : UnitNone;

    /// <summary>
    /// Determines whether is quantity type name.
    /// </summary>
    /// <param name="typeName">The type name value.</param>
    /// <returns>The result of the operation.</returns>
    public static bool IsQuantityTypeName(string? typeName)
        => typeName != null && typeName.StartsWith("quantity:", StringComparison.Ordinal);

    /// <summary>
    /// Converts this value to its portable unit type name, for example <c>meterPerSecond</c>.
    /// </summary>
    /// <param name="unit">The unit value.</param>
    /// <returns>The portable unit type name.</returns>
    public static string ToTypeName(this GesQuantityUnit unit)
        => unit switch
        {
            UnitDegree => "degree",
            UnitMeter => "meter",
            UnitSecond => "second",
            UnitMeterPerSecond => "meterPerSecond",
            UnitMeterPerSecondSquared => "meterPerSecondSquared",
            UnitKilogram => "kilogram",
            UnitNewton => "newton",
            UnitJoule => "joule",
            UnitWatt => "watt",
            UnitVolt => "volt",
            UnitAmpere => "ampere",
            UnitHertz => "hertz",
            UnitSquareMeter => "squareMeter",
            UnitCubicMeter => "cubicMeter",
            UnitWattPerSquareMeter => "wattPerSquareMeter",
            UnitKelvin => "kelvin",
            UnitDegreePerSecond => "degreePerSecond",
            UnitDecibel => "decibel",
            UnitWattPerKelvin => "wattPerKelvin",
            UnitJoulePerKelvin => "joulePerKelvin",
            UnitPascal => "pascal",
            UnitKilogramPerCubicMeter => "kilogramPerCubicMeter",
            UnitJoulePerKilogram => "joulePerKilogram",
            UnitJoulePerKilogramKelvin => "joulePerKilogramKelvin",
            UnitNewtonMeter => "newtonMeter",
            UnitKilogramSquareMeter => "kilogramSquareMeter",
            UnitDegreePerSecondSquared => "degreePerSecondSquared",
            UnitKilogramPerSecond => "kilogramPerSecond",
            UnitOhm => "ohm",
            UnitCoulomb => "coulomb",
            UnitByte => "byte",
            UnitBytePerSecond => "bytePerSecond",
            UnitDisplayPoint => "displayPoint",
            UnitEm => "em",
            UnitNewtonSecond => "newtonSecond",
            UnitNewtonPerMeter => "newtonPerMeter",
            UnitNewtonSecondPerMeter => "newtonSecondPerMeter",
            UnitCubicMeterPerSecond => "cubicMeterPerSecond",
            UnitKilogramPerSquareMeter => "kilogramPerSquareMeter",
            UnitDecibelPerMeter => "decibelPerMeter",
            UnitFarad => "farad",
            UnitLux => "lux",
            UnitLumen => "lumen",
            UnitTesla => "tesla",
            UnitWattPerMeterKelvin => "wattPerMeterKelvin",
            UnitJoulePerSquareMeter => "joulePerSquareMeter",
            UnitHenry => "henry",
            UnitSievert => "sievert",
            UnitCharacter => "character",
            UnitMeterPerWatt => "meterPerWatt",
            _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "Unknown GameEventScript numeric unit.")
        };

    /// <summary>
    /// Converts this value to its canonical text suffix, for example <c>m/s</c>.
    /// </summary>
    /// <param name="unit">The unit value.</param>
    /// <returns>The canonical unit symbol that formatted quantities append.</returns>
    public static string ToSuffix(this GesQuantityUnit unit)
        => unit switch
        {
            UnitDegree => "°",
            UnitMeter => "m",
            UnitSecond => "s",
            UnitMeterPerSecond => "m/s",
            UnitMeterPerSecondSquared => "m/s²",
            UnitKilogram => "kg",
            UnitNewton => "N",
            UnitJoule => "J",
            UnitWatt => "W",
            UnitVolt => "V",
            UnitAmpere => "A",
            UnitHertz => "Hz",
            UnitSquareMeter => "m²",
            UnitCubicMeter => "m³",
            UnitWattPerSquareMeter => "W/m²",
            UnitKelvin => "K",
            UnitDegreePerSecond => "°/s",
            UnitDecibel => "dB",
            UnitWattPerKelvin => "W/K",
            UnitJoulePerKelvin => "J/K",
            UnitPascal => "Pa",
            UnitKilogramPerCubicMeter => "kg/m³",
            UnitJoulePerKilogram => "J/kg",
            UnitJoulePerKilogramKelvin => "J/(kg·K)",
            UnitNewtonMeter => "N·m",
            UnitKilogramSquareMeter => "kg·m²",
            UnitDegreePerSecondSquared => "°/s²",
            UnitKilogramPerSecond => "kg/s",
            UnitOhm => "Ω",
            UnitCoulomb => "C",
            UnitByte => "B",
            UnitBytePerSecond => "B/s",
            UnitDisplayPoint => "dp",
            UnitEm => "em",
            UnitNewtonSecond => "N·s",
            UnitNewtonPerMeter => "N/m",
            UnitNewtonSecondPerMeter => "N·s/m",
            UnitCubicMeterPerSecond => "m³/s",
            UnitKilogramPerSquareMeter => "kg/m²",
            UnitDecibelPerMeter => "dB/m",
            UnitFarad => "F",
            UnitLux => "lx",
            UnitLumen => "lm",
            UnitTesla => "T",
            UnitWattPerMeterKelvin => "W/(m·K)",
            UnitJoulePerSquareMeter => "J/m²",
            UnitHenry => "H",
            UnitSievert => "Sv",
            UnitCharacter => "ch",
            UnitMeterPerWatt => "m/W",
            _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "Unknown GameEventScript numeric unit.")
        };

    /// <summary>
    /// Parses a portable unit type name such as <c>meterPerSecond</c>; <c>°</c> is also accepted for degree.
    /// </summary>
    /// <param name="typeName">The type name value.</param>
    /// <returns>The unit, or <see langword="null"/> for an unknown name.</returns>
    public static GesQuantityUnit? ParseTypeName(string? typeName)
        => typeName switch
        {
            "degree" or "°" => UnitDegree,
            "meter" => UnitMeter,
            "second" => UnitSecond,
            "meterPerSecond" => UnitMeterPerSecond,
            "meterPerSecondSquared" => UnitMeterPerSecondSquared,
            "kilogram" => UnitKilogram,
            "newton" => UnitNewton,
            "joule" => UnitJoule,
            "watt" => UnitWatt,
            "volt" => UnitVolt,
            "ampere" => UnitAmpere,
            "hertz" => UnitHertz,
            "squareMeter" => UnitSquareMeter,
            "cubicMeter" => UnitCubicMeter,
            "wattPerSquareMeter" => UnitWattPerSquareMeter,
            "kelvin" => UnitKelvin,
            "degreePerSecond" => UnitDegreePerSecond,
            "decibel" => UnitDecibel,
            "wattPerKelvin" => UnitWattPerKelvin,
            "joulePerKelvin" => UnitJoulePerKelvin,
            "pascal" => UnitPascal,
            "kilogramPerCubicMeter" => UnitKilogramPerCubicMeter,
            "joulePerKilogram" => UnitJoulePerKilogram,
            "joulePerKilogramKelvin" => UnitJoulePerKilogramKelvin,
            "newtonMeter" => UnitNewtonMeter,
            "kilogramSquareMeter" => UnitKilogramSquareMeter,
            "degreePerSecondSquared" => UnitDegreePerSecondSquared,
            "kilogramPerSecond" => UnitKilogramPerSecond,
            "ohm" => UnitOhm,
            "coulomb" => UnitCoulomb,
            "byte" => UnitByte,
            "bytePerSecond" => UnitBytePerSecond,
            "displayPoint" => UnitDisplayPoint,
            "em" => UnitEm,
            "newtonSecond" => UnitNewtonSecond,
            "newtonPerMeter" => UnitNewtonPerMeter,
            "newtonSecondPerMeter" => UnitNewtonSecondPerMeter,
            "cubicMeterPerSecond" => UnitCubicMeterPerSecond,
            "kilogramPerSquareMeter" => UnitKilogramPerSquareMeter,
            "decibelPerMeter" => UnitDecibelPerMeter,
            "farad" => UnitFarad,
            "lux" => UnitLux,
            "lumen" => UnitLumen,
            "tesla" => UnitTesla,
            "wattPerMeterKelvin" => UnitWattPerMeterKelvin,
            "joulePerSquareMeter" => UnitJoulePerSquareMeter,
            "henry" => UnitHenry,
            "sievert" => UnitSievert,
            "character" => UnitCharacter,
            "meterPerWatt" => UnitMeterPerWatt,
            _ => null
        };

    /// <summary>
    /// Parses the quantity type name.
    /// </summary>
    /// <param name="typeName">The type name value.</param>
    /// <returns>The result of the operation.</returns>
    public static GesQuantityUnit? ParseQuantityTypeName(string? typeName)
        => typeName != null && typeName.StartsWith("quantity:", StringComparison.Ordinal)
            ? ParseQuantityName(typeName["quantity:".Length..])
            : null;

    internal static GesQuantityUnit? ParseSourceQuantityTypeName(string? typeName)
        => typeName is not null && typeName.StartsWith("Quantity(", StringComparison.Ordinal) && typeName.EndsWith(")", StringComparison.Ordinal)
            ? ParseQuantityName(typeName["Quantity(".Length..^1])
            : null;

    // `:Quantity(...)` accepts none, every unit symbol and its ASCII spelling, and the long names meter, second and
    // degree. Prefixed spellings are literal sugar only. `degree` also stands for `°` because the lexer reads `°` so, and
    // the dot operator U+22C5 reads as the middle dot of `N·m`.
    internal static GesQuantityUnit? ParseQuantityName(string? quantityName)
        => (quantityName is not null && quantityName.IndexOf('\u22C5') >= 0 ? quantityName.Replace('\u22C5', '\u00B7') : quantityName) switch
        {
            "none" => UnitNone,
            "degree" or "°" or "deg" => UnitDegree,
            "m" or "meter" => UnitMeter,
            "s" or "second" => UnitSecond,
            "m/s" => UnitMeterPerSecond,
            "m/s²" or "m/s^2" => UnitMeterPerSecondSquared,
            "kg" => UnitKilogram,
            "N" => UnitNewton,
            "J" => UnitJoule,
            "W" => UnitWatt,
            "V" => UnitVolt,
            "A" => UnitAmpere,
            "Hz" => UnitHertz,
            "m²" or "m^2" => UnitSquareMeter,
            "m³" or "m^3" => UnitCubicMeter,
            "W/m²" or "W/m^2" => UnitWattPerSquareMeter,
            "K" => UnitKelvin,
            "°/s" or "degree/s" or "deg/s" => UnitDegreePerSecond,
            "dB" => UnitDecibel,
            "W/K" => UnitWattPerKelvin,
            "J/K" => UnitJoulePerKelvin,
            "Pa" => UnitPascal,
            "kg/m³" or "kg/m^3" => UnitKilogramPerCubicMeter,
            "J/kg" => UnitJoulePerKilogram,
            "J/(kg·K)" or "J/(kg*K)" => UnitJoulePerKilogramKelvin,
            "N·m" or "N*m" or "Nm" => UnitNewtonMeter,
            "kg·m²" or "kg*m²" or "kg·m^2" or "kg*m^2" => UnitKilogramSquareMeter,
            "°/s²" or "°/s^2" or "degree/s²" or "degree/s^2" or "deg/s²" or "deg/s^2" => UnitDegreePerSecondSquared,
            "kg/s" => UnitKilogramPerSecond,
            "Ω" or "Ω" or "ohm" => UnitOhm,
            "C" => UnitCoulomb,
            "B" => UnitByte,
            "B/s" => UnitBytePerSecond,
            "dp" => UnitDisplayPoint,
            "em" => UnitEm,
            "N·s" or "N*s" or "Ns" => UnitNewtonSecond,
            "N/m" => UnitNewtonPerMeter,
            "N·s/m" or "N*s/m" or "Ns/m" => UnitNewtonSecondPerMeter,
            "m³/s" or "m^3/s" => UnitCubicMeterPerSecond,
            "kg/m²" or "kg/m^2" => UnitKilogramPerSquareMeter,
            "dB/m" => UnitDecibelPerMeter,
            "F" => UnitFarad,
            "lx" => UnitLux,
            "lm" => UnitLumen,
            "T" => UnitTesla,
            "W/(m·K)" or "W/(m*K)" => UnitWattPerMeterKelvin,
            "J/m²" or "J/m^2" => UnitJoulePerSquareMeter,
            "H" => UnitHenry,
            "Sv" => UnitSievert,
            "ch" => UnitCharacter,
            "m/W" => UnitMeterPerWatt,
            _ => null
        };

    // Parses a canonical unit symbol exactly as formatting writes it, for example `m/s`; the empty symbol is none.
    internal static GesQuantityUnit? ParseSymbol(string symbol)
    {
        if (symbol.Length == 0) return UnitNone;
        foreach (var candidate in Suffixes)
            if (candidate.Exponent == 0 && candidate.Factor == 1 && candidate.Unit.ToSuffix() == symbol && candidate.Text == symbol) return candidate.Unit;
        return null;
    }

    // Finds the longest suffix spelling that ends text[start..end], leaving at least one character before it.
    internal static bool TryMatchTrailingSuffix(string text, int start, int end, out Suffix suffix)
    {
        foreach (var candidate in Suffixes)
        {
            var length = candidate.Text.Length;
            if (end - start > length && string.CompareOrdinal(text, end - length, candidate.Text, 0, length) == 0)
            {
                suffix = candidate;
                return true;
            }
        }

        suffix = default;
        return false;
    }

    // Unit of a product. Multiplying by a unitless factor keeps the unit; other products follow the closed derivation
    // table and are otherwise unsupported.
    internal static GesQuantityUnit? Product(GesQuantityUnit left, GesQuantityUnit right)
    {
        if (left == UnitNone) return right;
        if (right == UnitNone) return left;
        return DerivedProduct(left, right) ?? DerivedProduct(right, left);
    }

    // Unit of a quotient. Dividing by a unitless divisor keeps the unit, equal units cancel, and other quotients follow
    // the closed derivation table and are otherwise unsupported.
    internal static GesQuantityUnit? Quotient(GesQuantityUnit dividend, GesQuantityUnit divisor)
    {
        if (divisor == UnitNone) return dividend;
        if (dividend == divisor) return UnitNone;
        return (dividend, divisor) switch
        {
            (UnitNone, UnitSecond) => UnitHertz,
            (UnitNone, UnitHertz) => UnitSecond,
            (UnitMeter, UnitSecond) => UnitMeterPerSecond,
            (UnitMeter, UnitMeterPerSecond) => UnitSecond,
            (UnitMeterPerSecond, UnitSecond) => UnitMeterPerSecondSquared,
            (UnitMeterPerSecond, UnitMeterPerSecondSquared) => UnitSecond,
            (UnitDegree, UnitSecond) => UnitDegreePerSecond,
            (UnitDegree, UnitDegreePerSecond) => UnitSecond,
            (UnitNewton, UnitKilogram) => UnitMeterPerSecondSquared,
            (UnitNewton, UnitMeterPerSecondSquared) => UnitKilogram,
            (UnitJoule, UnitMeter) => UnitNewton,
            (UnitJoule, UnitNewton) => UnitMeter,
            (UnitJoule, UnitSecond) => UnitWatt,
            (UnitJoule, UnitWatt) => UnitSecond,
            (UnitWatt, UnitVolt) => UnitAmpere,
            (UnitWatt, UnitAmpere) => UnitVolt,
            (UnitWatt, UnitHertz) => UnitJoule,
            (UnitWatt, UnitJoule) => UnitHertz,
            (UnitMeterPerSecond, UnitHertz) => UnitMeter,
            (UnitMeterPerSecond, UnitMeter) => UnitHertz,
            (UnitDegreePerSecond, UnitHertz) => UnitDegree,
            (UnitDegreePerSecond, UnitDegree) => UnitHertz,
            (UnitMeterPerSecondSquared, UnitHertz) => UnitMeterPerSecond,
            (UnitMeterPerSecondSquared, UnitMeterPerSecond) => UnitHertz,
            (UnitSquareMeter, UnitMeter) => UnitMeter,
            (UnitCubicMeter, UnitMeter) => UnitSquareMeter,
            (UnitCubicMeter, UnitSquareMeter) => UnitMeter,
            (UnitWatt, UnitSquareMeter) => UnitWattPerSquareMeter,
            (UnitWatt, UnitWattPerSquareMeter) => UnitSquareMeter,
            (UnitWatt, UnitKelvin) => UnitWattPerKelvin,
            (UnitWatt, UnitWattPerKelvin) => UnitKelvin,
            (UnitJoule, UnitKelvin) => UnitJoulePerKelvin,
            (UnitJoule, UnitJoulePerKelvin) => UnitKelvin,
            (UnitJoulePerKelvin, UnitSecond) => UnitWattPerKelvin,
            (UnitJoulePerKelvin, UnitWattPerKelvin) => UnitSecond,
            (UnitWattPerKelvin, UnitHertz) => UnitJoulePerKelvin,
            (UnitWattPerKelvin, UnitJoulePerKelvin) => UnitHertz,
            (UnitNewton, UnitSquareMeter) => UnitPascal,
            (UnitNewton, UnitPascal) => UnitSquareMeter,
            (UnitJoule, UnitCubicMeter) => UnitPascal,
            (UnitJoule, UnitPascal) => UnitCubicMeter,
            (UnitPascal, UnitJoulePerKilogram) => UnitKilogramPerCubicMeter,
            (UnitPascal, UnitKilogramPerCubicMeter) => UnitJoulePerKilogram,
            (UnitKilogram, UnitCubicMeter) => UnitKilogramPerCubicMeter,
            (UnitKilogram, UnitKilogramPerCubicMeter) => UnitCubicMeter,
            (UnitJoule, UnitKilogram) => UnitJoulePerKilogram,
            (UnitJoule, UnitJoulePerKilogram) => UnitKilogram,
            (UnitJoulePerKilogram, UnitKelvin) => UnitJoulePerKilogramKelvin,
            (UnitJoulePerKilogram, UnitJoulePerKilogramKelvin) => UnitKelvin,
            (UnitJoulePerKelvin, UnitKilogram) => UnitJoulePerKilogramKelvin,
            (UnitJoulePerKelvin, UnitJoulePerKilogramKelvin) => UnitKilogram,
            (UnitKilogramSquareMeter, UnitKilogram) => UnitSquareMeter,
            (UnitKilogramSquareMeter, UnitSquareMeter) => UnitKilogram,
            (UnitDegreePerSecond, UnitSecond) => UnitDegreePerSecondSquared,
            (UnitDegreePerSecond, UnitDegreePerSecondSquared) => UnitSecond,
            (UnitDegreePerSecondSquared, UnitHertz) => UnitDegreePerSecond,
            (UnitDegreePerSecondSquared, UnitDegreePerSecond) => UnitHertz,
            (UnitKilogram, UnitSecond) => UnitKilogramPerSecond,
            (UnitKilogram, UnitKilogramPerSecond) => UnitSecond,
            (UnitKilogramPerSecond, UnitHertz) => UnitKilogram,
            (UnitKilogramPerSecond, UnitKilogram) => UnitHertz,
            (UnitVolt, UnitAmpere) => UnitOhm,
            (UnitVolt, UnitOhm) => UnitAmpere,
            (UnitCoulomb, UnitSecond) => UnitAmpere,
            (UnitCoulomb, UnitAmpere) => UnitSecond,
            (UnitAmpere, UnitHertz) => UnitCoulomb,
            (UnitAmpere, UnitCoulomb) => UnitHertz,
            (UnitJoule, UnitVolt) => UnitCoulomb,
            (UnitJoule, UnitCoulomb) => UnitVolt,
            (UnitByte, UnitSecond) => UnitBytePerSecond,
            (UnitByte, UnitBytePerSecond) => UnitSecond,
            (UnitNewtonSecond, UnitKilogram) => UnitMeterPerSecond,
            (UnitNewtonSecond, UnitSecond) => UnitNewton,
            (UnitNewton, UnitMeter) => UnitNewtonPerMeter,
            (UnitCubicMeter, UnitSecond) => UnitCubicMeterPerSecond,
            (UnitKilogram, UnitSquareMeter) => UnitKilogramPerSquareMeter,
            (UnitCoulomb, UnitVolt) => UnitFarad,
            (UnitLumen, UnitSquareMeter) => UnitLux,
            (UnitJoule, UnitSquareMeter) => UnitJoulePerSquareMeter,
            (UnitWattPerKelvin, UnitMeter) => UnitWattPerMeterKelvin,
            (UnitWattPerKelvin, UnitWattPerMeterKelvin) => UnitMeter,
            (UnitMeter, UnitWatt) => UnitMeterPerWatt,
            (UnitMeter, UnitMeterPerWatt) => UnitWatt,
            _ => null
        };
    }

    // Unit of a power. Exponents 0 and 1 give none and the unit itself; 2 and 3 follow the product derivations, and
    // the square and cube root exponents 0.5 and binary64 1/3 invert them, so `m` squared is `m²` and the cube root of
    // `m³` is `m`. Every other quantity power is unsupported.
    internal static GesQuantityUnit? Power(GesQuantityUnit unit, double exponent)
    {
        if (unit == UnitNone || exponent == 0d) return UnitNone;
        if (exponent == 1d) return unit;
        if (exponent == 2d) return Product(unit, unit);
        if (exponent == 3d) return Product(unit, unit) is { } square ? Product(square, unit) : null;
        if (exponent is not (0.5d or 1d / 3d)) return null;
        // Every unit has its symbol in the spelling table, so the search needs no UnitId bound.
        foreach (var candidate in SpelledUnits)
            if (Power(candidate, exponent == 0.5d ? 2d : 3d) == unit) return candidate;
        return null;
    }

    // Percentages scale and offset a quantity by its own magnitude. A decibel level is logarithmic, so a percentage of
    // it has no meaning and every arithmetic combination with a percentage is invalid.
    internal static bool AcceptsPercentage(this GesQuantityUnit unit) => unit != UnitDecibel;

    private static GesQuantityUnit? DerivedProduct(GesQuantityUnit left, GesQuantityUnit right)
        => (left, right) switch
        {
            (UnitMeterPerSecond, UnitSecond) => UnitMeter,
            (UnitMeterPerSecondSquared, UnitSecond) => UnitMeterPerSecond,
            (UnitDegreePerSecond, UnitSecond) => UnitDegree,
            (UnitKilogram, UnitMeterPerSecondSquared) => UnitNewton,
            (UnitNewton, UnitMeter) => UnitJoule,
            (UnitWatt, UnitSecond) => UnitJoule,
            (UnitVolt, UnitAmpere) => UnitWatt,
            (UnitHertz, UnitSecond) => UnitNone,
            (UnitMeter, UnitHertz) => UnitMeterPerSecond,
            (UnitDegree, UnitHertz) => UnitDegreePerSecond,
            (UnitMeterPerSecond, UnitHertz) => UnitMeterPerSecondSquared,
            (UnitJoule, UnitHertz) => UnitWatt,
            (UnitMeter, UnitMeter) => UnitSquareMeter,
            (UnitSquareMeter, UnitMeter) => UnitCubicMeter,
            (UnitWattPerSquareMeter, UnitSquareMeter) => UnitWatt,
            (UnitWattPerKelvin, UnitKelvin) => UnitWatt,
            (UnitJoulePerKelvin, UnitKelvin) => UnitJoule,
            (UnitWattPerKelvin, UnitSecond) => UnitJoulePerKelvin,
            (UnitJoulePerKelvin, UnitHertz) => UnitWattPerKelvin,
            (UnitPascal, UnitSquareMeter) => UnitNewton,
            (UnitPascal, UnitCubicMeter) => UnitJoule,
            (UnitKilogramPerCubicMeter, UnitJoulePerKilogram) => UnitPascal,
            (UnitKilogramPerCubicMeter, UnitCubicMeter) => UnitKilogram,
            (UnitJoulePerKilogram, UnitKilogram) => UnitJoule,
            (UnitJoulePerKilogramKelvin, UnitKelvin) => UnitJoulePerKilogram,
            (UnitJoulePerKilogramKelvin, UnitKilogram) => UnitJoulePerKelvin,
            (UnitKilogram, UnitSquareMeter) => UnitKilogramSquareMeter,
            (UnitDegreePerSecondSquared, UnitSecond) => UnitDegreePerSecond,
            (UnitDegreePerSecond, UnitHertz) => UnitDegreePerSecondSquared,
            (UnitKilogramPerSecond, UnitSecond) => UnitKilogram,
            (UnitKilogram, UnitHertz) => UnitKilogramPerSecond,
            (UnitOhm, UnitAmpere) => UnitVolt,
            (UnitAmpere, UnitSecond) => UnitCoulomb,
            (UnitCoulomb, UnitHertz) => UnitAmpere,
            (UnitVolt, UnitCoulomb) => UnitJoule,
            (UnitBytePerSecond, UnitSecond) => UnitByte,
            (UnitNewton, UnitSecond) => UnitNewtonSecond,
            (UnitKilogram, UnitMeterPerSecond) => UnitNewtonSecond,
            (UnitNewtonPerMeter, UnitMeter) => UnitNewton,
            (UnitNewtonSecondPerMeter, UnitMeterPerSecond) => UnitNewton,
            (UnitCubicMeterPerSecond, UnitSecond) => UnitCubicMeter,
            (UnitKilogramPerSquareMeter, UnitSquareMeter) => UnitKilogram,
            (UnitDecibelPerMeter, UnitMeter) => UnitDecibel,
            (UnitFarad, UnitVolt) => UnitCoulomb,
            (UnitLux, UnitSquareMeter) => UnitLumen,
            (UnitJoulePerSquareMeter, UnitSquareMeter) => UnitJoule,
            (UnitWattPerMeterKelvin, UnitMeter) => UnitWattPerKelvin,
            (UnitMeterPerWatt, UnitWatt) => UnitMeter,
            _ => null
        };
}
