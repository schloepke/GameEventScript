---
formatVersion: 1
suiteId: runtime.physical-units
title: Physical quantity units
kind: scriptApi
level: scenario
categories: [conformance]
tags: [quantity, units, arithmetic]
---

# Physical quantity units

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

These cases verify the closed set of quantity units: literal spellings and prefixes, the derivation table for products and quotients with folded and runtime operands, rejected combinations, casts, checks, and text formatting and parsing.

---

## Test: unit literals take the longest attached spelling

Every unit symbol and ASCII spelling forms one quantity literal when attached; with whitespace `10m / s` stays a division by the binding `s`.

### Case description

```yaml
gesBlock: case
id: literal-spellings
sources:
  - name: literal-spellings.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  let s be 2
  emit Lexed(speed: 10m/s, divided: 10m / s, accel: 6m/s², accelAscii: 6m/s^2, turn: 120°/s, turnAscii: 120deg/s, angle: 90deg, squared: 10m²)
  emit Units(mass: 3300kg, force: 21400N, energy: 500J, power: 120W, voltage: 400V, current: 300A, frequency: 20Hz, temperature: 350K)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Lexed
        args:
          - name: speed
            value: { type: ":Quantity.int64", value: "10", unit: ":meterPerSecond" }
          - name: divided
            value: { type: ":Quantity.int64", value: "5", unit: ":meter" }
          - name: accel
            value: { type: ":Quantity.int64", value: "6", unit: ":meterPerSecondSquared" }
          - name: accelAscii
            value: { type: ":Quantity.int64", value: "6", unit: ":meterPerSecondSquared" }
          - name: turn
            value: { type: ":Quantity.int64", value: "120", unit: ":degreePerSecond" }
          - name: turnAscii
            value: { type: ":Quantity.int64", value: "120", unit: ":degreePerSecond" }
          - name: angle
            value: { type: ":Quantity.int64", value: "90", unit: ":degree" }
          - name: squared
            value: { type: ":Quantity.int64", value: "10", unit: ":squareMeter" }
      - name: Units
        args:
          - name: mass
            value: { type: ":Quantity.int64", value: "3300", unit: ":kilogram" }
          - name: force
            value: { type: ":Quantity.int64", value: "21400", unit: ":newton" }
          - name: energy
            value: { type: ":Quantity.int64", value: "500", unit: ":joule" }
          - name: power
            value: { type: ":Quantity.int64", value: "120", unit: ":watt" }
          - name: voltage
            value: { type: ":Quantity.int64", value: "400", unit: ":volt" }
          - name: current
            value: { type: ":Quantity.int64", value: "300", unit: ":ampere" }
          - name: frequency
            value: { type: ":Quantity.int64", value: "20", unit: ":hertz" }
          - name: temperature
            value: { type: ":Quantity.int64", value: "350", unit: ":kelvin" }
```

---

## Test: prefixed spellings normalize exactly to the base unit

Prefixed literal spellings scale the exact decimal value once and keep the base unit.

### Case description

```yaml
gesBlock: case
id: prefixed-spellings
sources:
  - name: prefixed-spellings.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Prefixed(km: 2km, mm: 250mm, cm: 150cm, wholeCm: 200cm, ms: 3ms, halfKm: 0.5km, kN: 1.5kN, kJ: 2kJ, megaJoule: 1MJ, kW: 3kW, megaWatt: 2MW, kV: 11kV, kHz: 2kHz, wattHour: 1Wh, kWh: 1.5kWh, smallMs: 0.1ms)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Prefixed
        args:
          - name: km
            value: { type: ":Quantity.int64", value: "2000", unit: ":meter" }
          - name: mm
            value: { type: ":Quantity.binary64", value: "0.25", unit: ":meter" }
          - name: cm
            value: { type: ":Quantity.binary64", value: "1.5", unit: ":meter" }
          - name: wholeCm
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
          - name: ms
            value: { type: ":Quantity.binary64", value: "0.003", unit: ":second" }
          - name: halfKm
            value: { type: ":Quantity.int64", value: "500", unit: ":meter" }
          - name: kN
            value: { type: ":Quantity.int64", value: "1500", unit: ":newton" }
          - name: kJ
            value: { type: ":Quantity.int64", value: "2000", unit: ":joule" }
          - name: megaJoule
            value: { type: ":Quantity.int64", value: "1000000", unit: ":joule" }
          - name: kW
            value: { type: ":Quantity.int64", value: "3000", unit: ":watt" }
          - name: megaWatt
            value: { type: ":Quantity.int64", value: "2000000", unit: ":watt" }
          - name: kV
            value: { type: ":Quantity.int64", value: "11000", unit: ":volt" }
          - name: kHz
            value: { type: ":Quantity.int64", value: "2000", unit: ":hertz" }
          - name: wattHour
            value: { type: ":Quantity.int64", value: "3600", unit: ":joule" }
          - name: kWh
            value: { type: ":Quantity.int64", value: "5400000", unit: ":joule" }
          - name: smallMs
            value: { type: ":Quantity.binary64", value: "0.0001", unit: ":second" }
```

---

## Test: kinematic and angular derivations match for folded and runtime operands

Products and quotients of meters, seconds, speeds, accelerations, degrees and angular speeds follow the derivation table, identically for constant-folded literals and runtime arguments.

### Case description

```yaml
gesBlock: case
id: kinematic-derivations
sources:
  - name: kinematic-derivations.ges
    program: main
```

### Source code under test

```ges
module main
on Derive(m, s, speed, accel, heading, turn) {
  emit Runtime(speed: m / s, distance: speed * s, distanceSwapped: s * speed, time: m / speed, accel: speed / s, speedFromAccel: accel * s, accelTime: speed / accel, turn: heading / s, heading: turn * s, turnTime: heading / turn)
  emit Folded(speed: 10m / 2s, distance: 5m/s * 2s, distanceSwapped: 2s * 5m/s, time: 10m / 5m/s, accel: 5m/s / 2s, speedFromAccel: 2.5m/s² * 2s, accelTime: 5m/s / 2.5m/s², turn: 90° / 2s, heading: 45°/s * 2s, turnTime: 90° / 45°/s)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| derive | Derive | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  derive:
    input:
      args:
        - name: m
          value: { type: ":Quantity.int64", value: "10", unit: ":meter" }
        - name: s
          value: { type: ":Quantity.int64", value: "2", unit: ":second" }
        - name: speed
          value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecond" }
        - name: accel
          value: { type: ":Quantity.binary64", value: "2.5", unit: ":meterPerSecondSquared" }
        - name: heading
          value: { type: ":Quantity.int64", value: "90", unit: ":degree" }
        - name: turn
          value: { type: ":Quantity.int64", value: "45", unit: ":degreePerSecond" }
    local:
      - name: Runtime
        args:
          - name: speed
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecond" }
          - name: distance
            value: { type: ":Quantity.int64", value: "10", unit: ":meter" }
          - name: distanceSwapped
            value: { type: ":Quantity.int64", value: "10", unit: ":meter" }
          - name: time
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: accel
            value: { type: ":Quantity.binary64", value: "2.5", unit: ":meterPerSecondSquared" }
          - name: speedFromAccel
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecond" }
          - name: accelTime
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: turn
            value: { type: ":Quantity.int64", value: "45", unit: ":degreePerSecond" }
          - name: heading
            value: { type: ":Quantity.int64", value: "90", unit: ":degree" }
          - name: turnTime
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
      - name: Folded
        args:
          - name: speed
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecond" }
          - name: distance
            value: { type: ":Quantity.int64", value: "10", unit: ":meter" }
          - name: distanceSwapped
            value: { type: ":Quantity.int64", value: "10", unit: ":meter" }
          - name: time
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: accel
            value: { type: ":Quantity.binary64", value: "2.5", unit: ":meterPerSecondSquared" }
          - name: speedFromAccel
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecond" }
          - name: accelTime
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: turn
            value: { type: ":Quantity.int64", value: "45", unit: ":degreePerSecond" }
          - name: heading
            value: { type: ":Quantity.int64", value: "90", unit: ":degree" }
          - name: turnTime
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
```

---

## Test: mechanical and electrical derivations match for folded and runtime operands

Mass, force, energy, power, voltage and current follow the derivation table, identically for constant-folded literals and runtime arguments.

### Case description

```yaml
gesBlock: case
id: mechanical-electrical-derivations
sources:
  - name: mechanical-electrical-derivations.ges
    program: main
```

### Source code under test

```ges
module main
on Derive(kg, accel, force, m, energy, s, power, volt, amp) {
  emit Runtime(force: kg * accel, forceSwapped: accel * kg, accel: force / kg, mass: force / accel, energy: force * m, forceFromEnergy: energy / m, distance: energy / force, power: energy / s, energyFromPower: power * s, time: energy / power, electric: volt * amp, current: power / volt, voltage: power / amp)
  emit Folded(force: 2kg * 3m/s², forceSwapped: 3m/s² * 2kg, accel: 6N / 2kg, mass: 6N / 3m/s², energy: 6N * 2m, forceFromEnergy: 12J / 2m, distance: 12J / 6N, power: 12J / 3s, energyFromPower: 4W * 3s, time: 12J / 4W, electric: 2V * 3A, current: 6W / 2V, voltage: 6W / 3A)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| derive | Derive | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  derive:
    input:
      args:
        - name: kg
          value: { type: ":Quantity.int64", value: "2", unit: ":kilogram" }
        - name: accel
          value: { type: ":Quantity.int64", value: "3", unit: ":meterPerSecondSquared" }
        - name: force
          value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
        - name: m
          value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
        - name: energy
          value: { type: ":Quantity.int64", value: "12", unit: ":joule" }
        - name: s
          value: { type: ":Quantity.int64", value: "3", unit: ":second" }
        - name: power
          value: { type: ":Quantity.int64", value: "4", unit: ":watt" }
        - name: volt
          value: { type: ":Quantity.int64", value: "2", unit: ":volt" }
        - name: amp
          value: { type: ":Quantity.int64", value: "3", unit: ":ampere" }
    local:
      - name: Runtime
        args:
          - name: force
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: forceSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: accel
            value: { type: ":Quantity.int64", value: "3", unit: ":meterPerSecondSquared" }
          - name: mass
            value: { type: ":Quantity.int64", value: "2", unit: ":kilogram" }
          - name: energy
            value: { type: ":Quantity.int64", value: "12", unit: ":joule" }
          - name: forceFromEnergy
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: distance
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
          - name: power
            value: { type: ":Quantity.int64", value: "4", unit: ":watt" }
          - name: energyFromPower
            value: { type: ":Quantity.int64", value: "12", unit: ":joule" }
          - name: time
            value: { type: ":Quantity.int64", value: "3", unit: ":second" }
          - name: electric
            value: { type: ":Quantity.int64", value: "6", unit: ":watt" }
          - name: current
            value: { type: ":Quantity.int64", value: "2", unit: ":ampere" }
          - name: voltage
            value: { type: ":Quantity.binary64", value: "1.3333333333333333", unit: ":volt" }
      - name: Folded
        args:
          - name: force
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: forceSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: accel
            value: { type: ":Quantity.int64", value: "3", unit: ":meterPerSecondSquared" }
          - name: mass
            value: { type: ":Quantity.int64", value: "2", unit: ":kilogram" }
          - name: energy
            value: { type: ":Quantity.int64", value: "12", unit: ":joule" }
          - name: forceFromEnergy
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: distance
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
          - name: power
            value: { type: ":Quantity.int64", value: "4", unit: ":watt" }
          - name: energyFromPower
            value: { type: ":Quantity.int64", value: "12", unit: ":joule" }
          - name: time
            value: { type: ":Quantity.int64", value: "3", unit: ":second" }
          - name: electric
            value: { type: ":Quantity.int64", value: "6", unit: ":watt" }
          - name: current
            value: { type: ":Quantity.int64", value: "3", unit: ":ampere" }
          - name: voltage
            value: { type: ":Quantity.int64", value: "2", unit: ":volt" }
```

---

## Test: frequency derivations match for folded and runtime operands

Unitless numbers, seconds and hertz convert into each other, and hertz turns distances, angles, speeds and energies into their rates, identically for constant-folded literals and runtime arguments.

### Case description

```yaml
gesBlock: case
id: frequency-derivations
sources:
  - name: frequency-derivations.ges
    program: main
```

### Source code under test

```ges
module main
on Derive(n, s, hz, m, heading, speed, energy, power) {
  emit Runtime(frequency: n / s, period: n / hz, cycles: hz * s, cyclesSwapped: s * hz, speed: m * hz, turn: heading * hz, accel: speed * hz, power: energy * hz, energy: power / hz)
  emit Inverse(rate: power / energy, distance: speed / hz, speedRate: speed / m, heading: (heading * hz) / hz, turnRate: (heading * hz) / heading, speed: (speed * hz) / hz, accelRate: (speed * hz) / speed)
  emit Folded(frequency: 1 / 2s, period: 1 / 4Hz, cycles: 4Hz * 2s, cyclesSwapped: 2s * 4Hz, speed: 3m * 2Hz, turn: 90° * 2Hz, accel: 5m/s * 2Hz, power: 10J * 2Hz, energy: 20W / 2Hz)
  emit FoldedInverse(rate: 20W / 10J, distance: 6m/s / 2Hz, speedRate: 6m/s / 3m, heading: 180°/s / 2Hz, turnRate: 180°/s / 90°, speed: 10m/s² / 2Hz, accelRate: 10m/s² / 5m/s)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| derive | Derive | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  derive:
    input:
      args:
        - name: n
          value: { type: ":Number.int64", value: "1" }
        - name: s
          value: { type: ":Quantity.int64", value: "2", unit: ":second" }
        - name: hz
          value: { type: ":Quantity.int64", value: "4", unit: ":hertz" }
        - name: m
          value: { type: ":Quantity.int64", value: "3", unit: ":meter" }
        - name: heading
          value: { type: ":Quantity.int64", value: "90", unit: ":degree" }
        - name: speed
          value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecond" }
        - name: energy
          value: { type: ":Quantity.int64", value: "10", unit: ":joule" }
        - name: power
          value: { type: ":Quantity.int64", value: "20", unit: ":watt" }
    local:
      - name: Runtime
        args:
          - name: frequency
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":hertz" }
          - name: period
            value: { type: ":Quantity.binary64", value: "0.25", unit: ":second" }
          - name: cycles
            value: { type: ":Number.int64", value: "8" }
          - name: cyclesSwapped
            value: { type: ":Number.int64", value: "8" }
          - name: speed
            value: { type: ":Quantity.int64", value: "12", unit: ":meterPerSecond" }
          - name: turn
            value: { type: ":Quantity.int64", value: "360", unit: ":degreePerSecond" }
          - name: accel
            value: { type: ":Quantity.int64", value: "20", unit: ":meterPerSecondSquared" }
          - name: power
            value: { type: ":Quantity.int64", value: "40", unit: ":watt" }
          - name: energy
            value: { type: ":Quantity.int64", value: "5", unit: ":joule" }
      - name: Inverse
        args:
          - name: rate
            value: { type: ":Quantity.int64", value: "2", unit: ":hertz" }
          - name: distance
            value: { type: ":Quantity.binary64", value: "1.25", unit: ":meter" }
          - name: speedRate
            value: { type: ":Quantity.binary64", value: "1.6666666666666667", unit: ":hertz" }
          - name: heading
            value: { type: ":Quantity.int64", value: "90", unit: ":degree" }
          - name: turnRate
            value: { type: ":Quantity.int64", value: "4", unit: ":hertz" }
          - name: speed
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecond" }
          - name: accelRate
            value: { type: ":Quantity.int64", value: "4", unit: ":hertz" }
      - name: Folded
        args:
          - name: frequency
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":hertz" }
          - name: period
            value: { type: ":Quantity.binary64", value: "0.25", unit: ":second" }
          - name: cycles
            value: { type: ":Number.int64", value: "8" }
          - name: cyclesSwapped
            value: { type: ":Number.int64", value: "8" }
          - name: speed
            value: { type: ":Quantity.int64", value: "6", unit: ":meterPerSecond" }
          - name: turn
            value: { type: ":Quantity.int64", value: "180", unit: ":degreePerSecond" }
          - name: accel
            value: { type: ":Quantity.int64", value: "10", unit: ":meterPerSecondSquared" }
          - name: power
            value: { type: ":Quantity.int64", value: "20", unit: ":watt" }
          - name: energy
            value: { type: ":Quantity.int64", value: "10", unit: ":joule" }
      - name: FoldedInverse
        args:
          - name: rate
            value: { type: ":Quantity.int64", value: "2", unit: ":hertz" }
          - name: distance
            value: { type: ":Quantity.int64", value: "3", unit: ":meter" }
          - name: speedRate
            value: { type: ":Quantity.int64", value: "2", unit: ":hertz" }
          - name: heading
            value: { type: ":Quantity.int64", value: "90", unit: ":degree" }
          - name: turnRate
            value: { type: ":Quantity.int64", value: "2", unit: ":hertz" }
          - name: speed
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecond" }
          - name: accelRate
            value: { type: ":Quantity.int64", value: "2", unit: ":hertz" }
```

---

## Test: area, volume, flux, level and rate spellings form one literal

The square and cube meter, watt per square meter and decibel take their symbols and ASCII spellings, `2/s` is a rate while `2 / s` divides, `(2m)²` squares, and the new prefixed spellings scale exactly to the base unit.

### Case description

```yaml
gesBlock: case
id: area-volume-flux-level-literals
sources:
  - name: area-volume-flux-level-literals.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  let s be 4
  emit Lexed(area: 2m², areaAscii: 2m^2, volume: 0.5m³, volumeAscii: 3m^3, flux: 3W/m², fluxAscii: 3W/m^2, level: 6dB, rate: 2/s, divided: 2 / s, squared: (2m)²)
  emit Prefixed(centimeter: 3cm², kilometer: 2km^2, milliwatt: 3mW, sensitivity: 14mW/m², kiloFlux: 2kW/m², tonne: 2t, halfTonne: 0.5t)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Lexed
        args:
          - name: area
            value: { type: ":Quantity.int64", value: "2", unit: ":squareMeter" }
          - name: areaAscii
            value: { type: ":Quantity.int64", value: "2", unit: ":squareMeter" }
          - name: volume
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":cubicMeter" }
          - name: volumeAscii
            value: { type: ":Quantity.int64", value: "3", unit: ":cubicMeter" }
          - name: flux
            value: { type: ":Quantity.int64", value: "3", unit: ":wattPerSquareMeter" }
          - name: fluxAscii
            value: { type: ":Quantity.int64", value: "3", unit: ":wattPerSquareMeter" }
          - name: level
            value: { type: ":Quantity.int64", value: "6", unit: ":decibel" }
          - name: rate
            value: { type: ":Quantity.int64", value: "2", unit: ":hertz" }
          - name: divided
            value: { type: ":Number.binary64", value: "0.5" }
          - name: squared
            value: { type: ":Quantity.int64", value: "4", unit: ":squareMeter" }
      - name: Prefixed
        args:
          - name: centimeter
            value: { type: ":Quantity.binary64", value: "0.0003", unit: ":squareMeter" }
          - name: kilometer
            value: { type: ":Quantity.int64", value: "2000000", unit: ":squareMeter" }
          - name: milliwatt
            value: { type: ":Quantity.binary64", value: "0.003", unit: ":watt" }
          - name: sensitivity
            value: { type: ":Quantity.binary64", value: "0.014", unit: ":wattPerSquareMeter" }
          - name: kiloFlux
            value: { type: ":Quantity.int64", value: "2000", unit: ":wattPerSquareMeter" }
          - name: tonne
            value: { type: ":Quantity.int64", value: "2000", unit: ":kilogram" }
          - name: halfTonne
            value: { type: ":Quantity.int64", value: "500", unit: ":kilogram" }
```

---

## Test: area, volume and flux derivations match for folded and runtime operands

Meters multiply into areas and volumes and divide back, and watts divided by an area give a flux that multiplies back into watts, identically for constant-folded literals and runtime arguments.

### Case description

```yaml
gesBlock: case
id: area-volume-flux-derivations
sources:
  - name: area-volume-flux-derivations.ges
    program: main
```

### Source code under test

```ges
module main
on Derive(m, area, volume, power, flux) {
  emit Runtime(area: m * m, volume: area * m, volumeSwapped: m * area, length: area / m, areaFromVolume: volume / m, lengthFromVolume: volume / area, flux: power / area, power: flux * area, powerSwapped: area * flux, aperture: power / flux)
  emit Folded(area: 3m * 3m, volume: 6m² * 3m, volumeSwapped: 3m * 6m², length: 6m² / 3m, areaFromVolume: 12m³ / 3m, lengthFromVolume: 12m³ / 6m², flux: 10W / 6m², power: 5W/m² * 6m², powerSwapped: 6m² * 5W/m², aperture: 10W / 5W/m²)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| derive | Derive | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  derive:
    input:
      args:
        - name: m
          value: { type: ":Quantity.int64", value: "3", unit: ":meter" }
        - name: area
          value: { type: ":Quantity.int64", value: "6", unit: ":squareMeter" }
        - name: volume
          value: { type: ":Quantity.int64", value: "12", unit: ":cubicMeter" }
        - name: power
          value: { type: ":Quantity.int64", value: "10", unit: ":watt" }
        - name: flux
          value: { type: ":Quantity.int64", value: "5", unit: ":wattPerSquareMeter" }
    local:
      - name: Runtime
        args:
          - name: area
            value: { type: ":Quantity.int64", value: "9", unit: ":squareMeter" }
          - name: volume
            value: { type: ":Quantity.int64", value: "18", unit: ":cubicMeter" }
          - name: volumeSwapped
            value: { type: ":Quantity.int64", value: "18", unit: ":cubicMeter" }
          - name: length
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
          - name: areaFromVolume
            value: { type: ":Quantity.int64", value: "4", unit: ":squareMeter" }
          - name: lengthFromVolume
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
          - name: flux
            value: { type: ":Quantity.binary64", value: "1.6666666666666667", unit: ":wattPerSquareMeter" }
          - name: power
            value: { type: ":Quantity.int64", value: "30", unit: ":watt" }
          - name: powerSwapped
            value: { type: ":Quantity.int64", value: "30", unit: ":watt" }
          - name: aperture
            value: { type: ":Quantity.int64", value: "2", unit: ":squareMeter" }
      - name: Folded
        args:
          - name: area
            value: { type: ":Quantity.int64", value: "9", unit: ":squareMeter" }
          - name: volume
            value: { type: ":Quantity.int64", value: "18", unit: ":cubicMeter" }
          - name: volumeSwapped
            value: { type: ":Quantity.int64", value: "18", unit: ":cubicMeter" }
          - name: length
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
          - name: areaFromVolume
            value: { type: ":Quantity.int64", value: "4", unit: ":squareMeter" }
          - name: lengthFromVolume
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
          - name: flux
            value: { type: ":Quantity.binary64", value: "1.6666666666666667", unit: ":wattPerSquareMeter" }
          - name: power
            value: { type: ":Quantity.int64", value: "30", unit: ":watt" }
          - name: powerSwapped
            value: { type: ":Quantity.int64", value: "30", unit: ":watt" }
          - name: aperture
            value: { type: ":Quantity.int64", value: "2", unit: ":squareMeter" }
```

---

## Test: quantity squares, cubes and roots follow the unit derivations

Exponents 2 and 3 take the unit of the derived product, square and cube roots invert it, and powers without a derivation are invalid, identically for constant-folded literals and runtime arguments.

### Case description

```yaml
gesBlock: case
id: quantity-squares-cubes-roots
sources:
  - name: quantity-squares-cubes-roots.ges
    program: main
```

### Source code under test

```ges
module main
on Power(m, area, volume, s) {
  emit Runtime(square: m², squareAscii: m ^ 2, cube: m³, cubeAscii: m ^ 3, root: sqrt area, rootSymbol: √area, cubeRoot: cbrt volume, cubeRootSymbol: ∛volume, time: s², rootOfLength: sqrt m, squareOfArea: area², half: m ^ 0.5)
  emit Folded(square: (3m)², squareAscii: (3m) ^ 2, cube: (2m)³, cubeAscii: (2m) ^ 3, root: sqrt 16m², rootSymbol: √16m², cubeRoot: cbrt 8m³, cubeRootSymbol: ∛8m³, time: (2s)², rootOfLength: sqrt 4m, squareOfArea: (2m²)², half: (4m) ^ 0.5)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| power | Power | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  power:
    input:
      args:
        - name: m
          value: { type: ":Quantity.int64", value: "3", unit: ":meter" }
        - name: area
          value: { type: ":Quantity.int64", value: "16", unit: ":squareMeter" }
        - name: volume
          value: { type: ":Quantity.int64", value: "8", unit: ":cubicMeter" }
        - name: s
          value: { type: ":Quantity.int64", value: "2", unit: ":second" }
    local:
      - name: Runtime
        args:
          - name: square
            value: { type: ":Quantity.int64", value: "9", unit: ":squareMeter" }
          - name: squareAscii
            value: { type: ":Quantity.int64", value: "9", unit: ":squareMeter" }
          - name: cube
            value: { type: ":Quantity.int64", value: "27", unit: ":cubicMeter" }
          - name: cubeAscii
            value: { type: ":Quantity.int64", value: "27", unit: ":cubicMeter" }
          - name: root
            value: { type: ":Quantity.int64", value: "4", unit: ":meter" }
          - name: rootSymbol
            value: { type: ":Quantity.int64", value: "4", unit: ":meter" }
          - name: cubeRoot
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
          - name: cubeRootSymbol
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
          - name: time
            value: { type: ":Nothing" }
          - name: rootOfLength
            value: { type: ":Nothing" }
          - name: squareOfArea
            value: { type: ":Nothing" }
          - name: half
            value: { type: ":Nothing" }
      - name: Folded
        args:
          - name: square
            value: { type: ":Quantity.int64", value: "9", unit: ":squareMeter" }
          - name: squareAscii
            value: { type: ":Quantity.int64", value: "9", unit: ":squareMeter" }
          - name: cube
            value: { type: ":Quantity.int64", value: "8", unit: ":cubicMeter" }
          - name: cubeAscii
            value: { type: ":Quantity.int64", value: "8", unit: ":cubicMeter" }
          - name: root
            value: { type: ":Quantity.int64", value: "4", unit: ":meter" }
          - name: rootSymbol
            value: { type: ":Quantity.int64", value: "4", unit: ":meter" }
          - name: cubeRoot
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
          - name: cubeRootSymbol
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
          - name: time
            value: { type: ":Nothing" }
          - name: rootOfLength
            value: { type: ":Nothing" }
          - name: squareOfArea
            value: { type: ":Nothing" }
          - name: half
            value: { type: ":Nothing" }
```

---

## Test: decibel levels keep same-unit rules without derivations or percentages

Levels add, compare and scale by unitless numbers, a level divided by a level is unitless, and every combination with another unit or a percentage gives nothing, while other quantities keep the percentage rule.

### Case description

```yaml
gesBlock: case
id: decibel-levels
sources:
  - name: decibel-levels.ges
    program: main
```

### Source code under test

```ges
module main
on Level(level, gain, percent, power) {
  emit Runtime(sum: level + gain, difference: level - gain, half: level * 0.5, scaled: 2 * gain, ratio: level / gain, lower: min of level and gain, louder: level > gain, magnitude: abs (gain - level))
  emit Rejected(plus: level + percent, minus: level - percent, times: level * percent, timesSwapped: percent * level, over: level / percent, integerOver: level div percent, watts: level * power, mixed: level + power)
  emit Folded(sum: 3dB + 3dB, half: 6dB * 0.5, ratio: 6dB / 2dB, plus: 6dB + 50%, times: 6dB * 50%, timesSwapped: 50% * 6dB, watts: 3dB * 2W, meters: 10m + 50%)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| level | Level | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  level:
    input:
      args:
        - name: level
          value: { type: ":Quantity.int64", value: "6", unit: ":decibel" }
        - name: gain
          value: { type: ":Quantity.int64", value: "3", unit: ":decibel" }
        - name: percent
          value: { type: ":Percentage", value: "0.5" }
        - name: power
          value: { type: ":Quantity.int64", value: "2", unit: ":watt" }
    local:
      - name: Runtime
        args:
          - name: sum
            value: { type: ":Quantity.int64", value: "9", unit: ":decibel" }
          - name: difference
            value: { type: ":Quantity.int64", value: "3", unit: ":decibel" }
          - name: half
            value: { type: ":Quantity.int64", value: "3", unit: ":decibel" }
          - name: scaled
            value: { type: ":Quantity.int64", value: "6", unit: ":decibel" }
          - name: ratio
            value: { type: ":Number.int64", value: "2" }
          - name: lower
            value: { type: ":Quantity.int64", value: "3", unit: ":decibel" }
          - name: louder
            value: { type: ":Boolean", value: true }
          - name: magnitude
            value: { type: ":Quantity.int64", value: "3", unit: ":decibel" }
      - name: Rejected
        args:
          - name: plus
            value: { type: ":Nothing" }
          - name: minus
            value: { type: ":Nothing" }
          - name: times
            value: { type: ":Nothing" }
          - name: timesSwapped
            value: { type: ":Nothing" }
          - name: over
            value: { type: ":Nothing" }
          - name: integerOver
            value: { type: ":Nothing" }
          - name: watts
            value: { type: ":Nothing" }
          - name: mixed
            value: { type: ":Nothing" }
      - name: Folded
        args:
          - name: sum
            value: { type: ":Quantity.int64", value: "6", unit: ":decibel" }
          - name: half
            value: { type: ":Quantity.int64", value: "3", unit: ":decibel" }
          - name: ratio
            value: { type: ":Number.int64", value: "3" }
          - name: plus
            value: { type: ":Nothing" }
          - name: times
            value: { type: ":Nothing" }
          - name: timesSwapped
            value: { type: ":Nothing" }
          - name: watts
            value: { type: ":Nothing" }
          - name: meters
            value: { type: ":Quantity.int64", value: "15", unit: ":meter" }
```

---

## Test: area, volume, flux and level names are quantity types

Casts and checks accept the new symbols and ASCII spellings, also with whitespace between their parts, and reject a conflicting unit.

### Case description

```yaml
gesBlock: case
id: area-volume-flux-level-types
sources:
  - name: area-volume-flux-level-types.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Cast(area: 5 as :Quantity(m²), areaAscii: 5 as :Quantity(m^2), volume: 5 as :Quantity(m³), volumeAscii: 5 as :Quantity(m^3), flux: 5 as :Quantity(W/m²), fluxSpaced: 5 as :Quantity(W / m ^ 2), level: 5 as :Quantity(dB), conflict: 5m² as :Quantity(m³))
  emit Check(area: 2m² is :Quantity(m^2), volume: 2m³ is :Quantity(m²), flux: 14mW/m² is :Quantity(W/m²), level: 6dB is :Quantity(dB))
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Cast
        args:
          - name: area
            value: { type: ":Quantity.int64", value: "5", unit: ":squareMeter" }
          - name: areaAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":squareMeter" }
          - name: volume
            value: { type: ":Quantity.int64", value: "5", unit: ":cubicMeter" }
          - name: volumeAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":cubicMeter" }
          - name: flux
            value: { type: ":Quantity.int64", value: "5", unit: ":wattPerSquareMeter" }
          - name: fluxSpaced
            value: { type: ":Quantity.int64", value: "5", unit: ":wattPerSquareMeter" }
          - name: level
            value: { type: ":Quantity.int64", value: "5", unit: ":decibel" }
          - name: conflict
            value: { type: ":Nothing" }
      - name: Check
        args:
          - name: area
            value: { type: ":Boolean", value: true }
          - name: volume
            value: { type: ":Boolean", value: false }
          - name: flux
            value: { type: ":Boolean", value: true }
          - name: level
            value: { type: ":Boolean", value: true }
```

---

## Test: area, volume, flux, level and rate format with the base symbol and parse back

Formatting writes the base symbol, so prefixed, tonne and rate spellings appear in their base unit; parsing accepts every new symbol, ASCII and prefixed spelling.

### Case description

```yaml
gesBlock: case
id: area-volume-flux-level-text
sources:
  - name: area-volume-flux-level-text.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Formatted(area: 2m² as :Text, volume: 0.5m³ as :Text, sensitivity: 14mW/m² as :Text, level: 6dB as :Text, tonne: 2t as :Text, rate: 2/s as :Text)
  emit Parsed(area: '2m^2' as :Number, volume: '0.5m³' as :Number, sensitivity: '14mW/m²' as :Number, level: '-3dB' as :Number, tonne: '2t' as :Number, rate: '2/s' as :Number, square: '3km²' as :Number, roundtrip: ((14mW/m² as :Text) as :Number) = 14mW/m²)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Formatted
        args:
          - name: area
            value: { type: ":Text", value: "2m²" }
          - name: volume
            value: { type: ":Text", value: "0.5m³" }
          - name: sensitivity
            value: { type: ":Text", value: "0.014W/m²" }
          - name: level
            value: { type: ":Text", value: "6dB" }
          - name: tonne
            value: { type: ":Text", value: "2000kg" }
          - name: rate
            value: { type: ":Text", value: "2Hz" }
      - name: Parsed
        args:
          - name: area
            value: { type: ":Quantity.int64", value: "2", unit: ":squareMeter" }
          - name: volume
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":cubicMeter" }
          - name: sensitivity
            value: { type: ":Quantity.binary64", value: "0.014", unit: ":wattPerSquareMeter" }
          - name: level
            value: { type: ":Quantity.int64", value: "-3", unit: ":decibel" }
          - name: tonne
            value: { type: ":Quantity.int64", value: "2000", unit: ":kilogram" }
          - name: rate
            value: { type: ":Quantity.int64", value: "2", unit: ":hertz" }
          - name: square
            value: { type: ":Quantity.int64", value: "3000000", unit: ":squareMeter" }
          - name: roundtrip
            value: { type: ":Boolean", value: true }
```

---

## Test: thermal conductance and heat capacity literals

The watt and joule per kelvin read with their prefixes, normalize to the base unit, and a spaced quotient derives the same unit.

### Case description

```yaml
gesBlock: case
id: thermal-literals
sources:
  - name: thermal-literals.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Lexed(conductance: 3W/K, milli: 250mW/K, kilo: 2kW/K, mega: 2MW/K, capacity: 4J/K, kiloCapacity: 2kJ/K, megaCapacity: 3MJ/K, split: 10W / 2K)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Lexed
        args:
          - name: conductance
            value: { type: ":Quantity.int64", value: "3", unit: ":wattPerKelvin" }
          - name: milli
            value: { type: ":Quantity.binary64", value: "0.25", unit: ":wattPerKelvin" }
          - name: kilo
            value: { type: ":Quantity.int64", value: "2000", unit: ":wattPerKelvin" }
          - name: mega
            value: { type: ":Quantity.int64", value: "2000000", unit: ":wattPerKelvin" }
          - name: capacity
            value: { type: ":Quantity.int64", value: "4", unit: ":joulePerKelvin" }
          - name: kiloCapacity
            value: { type: ":Quantity.int64", value: "2000", unit: ":joulePerKelvin" }
          - name: megaCapacity
            value: { type: ":Quantity.int64", value: "3000000", unit: ":joulePerKelvin" }
          - name: split
            value: { type: ":Quantity.int64", value: "5", unit: ":wattPerKelvin" }
```

---

## Test: thermal derivations match for folded and runtime operands

Conductance and capacity multiply by a temperature into power and energy and divide back, and they convert into each other through time and frequency, identically for constant-folded literals and runtime arguments.

### Case description

```yaml
gesBlock: case
id: thermal-derivations
sources:
  - name: thermal-derivations.ges
    program: main
```

### Source code under test

```ges
module main
on Derive(t, g, c, p, q, s, f) {
  emit Runtime(power: g * t, powerSwapped: t * g, energy: c * t, conductance: p / t, capacity: q / t, fromPower: p / g, fromEnergy: q / c, capacityOverTime: g * s, conductanceFromTime: c / s, timeConstant: c / g, conductanceFromRate: c * f, capacityFromRate: g / f, rate: g / c)
  emit Folded(power: 3W/K * 4K, powerSwapped: 4K * 3W/K, energy: 6J/K * 4K, conductance: 12W / 4K, capacity: 24J / 4K, fromPower: 12W / 3W/K, fromEnergy: 24J / 6J/K, capacityOverTime: 3W/K * 2s, conductanceFromTime: 6J/K / 2s, timeConstant: 6J/K / 3W/K, conductanceFromRate: 6J/K * 2Hz, capacityFromRate: 3W/K / 2Hz, rate: 3W/K / 6J/K)
  emit Other(squared: 2W/K * 3W/K, mixed: 2W/K + 3J/K, cancelled: 6W/K / 3W/K)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| derive | Derive | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  derive:
    input:
      args:
        - name: t
          value: { type: ":Quantity.int64", value: "4", unit: ":kelvin" }
        - name: g
          value: { type: ":Quantity.int64", value: "3", unit: ":wattPerKelvin" }
        - name: c
          value: { type: ":Quantity.int64", value: "6", unit: ":joulePerKelvin" }
        - name: p
          value: { type: ":Quantity.int64", value: "12", unit: ":watt" }
        - name: q
          value: { type: ":Quantity.int64", value: "24", unit: ":joule" }
        - name: s
          value: { type: ":Quantity.int64", value: "2", unit: ":second" }
        - name: f
          value: { type: ":Quantity.int64", value: "2", unit: ":hertz" }
    local:
      - name: Runtime
        args:
          - name: power
            value: { type: ":Quantity.int64", value: "12", unit: ":watt" }
          - name: powerSwapped
            value: { type: ":Quantity.int64", value: "12", unit: ":watt" }
          - name: energy
            value: { type: ":Quantity.int64", value: "24", unit: ":joule" }
          - name: conductance
            value: { type: ":Quantity.int64", value: "3", unit: ":wattPerKelvin" }
          - name: capacity
            value: { type: ":Quantity.int64", value: "6", unit: ":joulePerKelvin" }
          - name: fromPower
            value: { type: ":Quantity.int64", value: "4", unit: ":kelvin" }
          - name: fromEnergy
            value: { type: ":Quantity.int64", value: "4", unit: ":kelvin" }
          - name: capacityOverTime
            value: { type: ":Quantity.int64", value: "6", unit: ":joulePerKelvin" }
          - name: conductanceFromTime
            value: { type: ":Quantity.int64", value: "3", unit: ":wattPerKelvin" }
          - name: timeConstant
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: conductanceFromRate
            value: { type: ":Quantity.int64", value: "12", unit: ":wattPerKelvin" }
          - name: capacityFromRate
            value: { type: ":Quantity.binary64", value: "1.5", unit: ":joulePerKelvin" }
          - name: rate
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":hertz" }
      - name: Folded
        args:
          - name: power
            value: { type: ":Quantity.int64", value: "12", unit: ":watt" }
          - name: powerSwapped
            value: { type: ":Quantity.int64", value: "12", unit: ":watt" }
          - name: energy
            value: { type: ":Quantity.int64", value: "24", unit: ":joule" }
          - name: conductance
            value: { type: ":Quantity.int64", value: "3", unit: ":wattPerKelvin" }
          - name: capacity
            value: { type: ":Quantity.int64", value: "6", unit: ":joulePerKelvin" }
          - name: fromPower
            value: { type: ":Quantity.int64", value: "4", unit: ":kelvin" }
          - name: fromEnergy
            value: { type: ":Quantity.int64", value: "4", unit: ":kelvin" }
          - name: capacityOverTime
            value: { type: ":Quantity.int64", value: "6", unit: ":joulePerKelvin" }
          - name: conductanceFromTime
            value: { type: ":Quantity.int64", value: "3", unit: ":wattPerKelvin" }
          - name: timeConstant
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: conductanceFromRate
            value: { type: ":Quantity.int64", value: "12", unit: ":wattPerKelvin" }
          - name: capacityFromRate
            value: { type: ":Quantity.binary64", value: "1.5", unit: ":joulePerKelvin" }
          - name: rate
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":hertz" }
      - name: Other
        args:
          - name: squared
            value: { type: ":Nothing" }
          - name: mixed
            value: { type: ":Nothing" }
          - name: cancelled
            value: { type: ":Number.int64", value: "2" }
```

---

## Test: thermal units are quantity types and format with their base symbol

Casts and checks accept the symbol with ignored whitespace and ÷, and formatting uses the base symbol, also after a prefixed spelling.

### Case description

```yaml
gesBlock: case
id: thermal-names
sources:
  - name: thermal-names.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Names(conductance: 5 as :Quantity(W/K), capacity: 5 as :Quantity(J/K), spaced: 5 as :Quantity(W / K), division: 5 as :Quantity(J÷K), matches: 5W/K is :Quantity(W/K), other: 5W/K is :Quantity(J/K))
  emit Formatted(conductance: 2kW/K as :Text, capacity: 2kJ/K as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Names
        args:
          - name: conductance
            value: { type: ":Quantity.int64", value: "5", unit: ":wattPerKelvin" }
          - name: capacity
            value: { type: ":Quantity.int64", value: "5", unit: ":joulePerKelvin" }
          - name: spaced
            value: { type: ":Quantity.int64", value: "5", unit: ":wattPerKelvin" }
          - name: division
            value: { type: ":Quantity.int64", value: "5", unit: ":joulePerKelvin" }
          - name: matches
            value: { type: ":Boolean", value: true }
          - name: other
            value: { type: ":Boolean", value: false }
      - name: Formatted
        args:
          - name: conductance
            value: { type: ":Text", value: "2000W/K" }
          - name: capacity
            value: { type: ":Text", value: "2000J/K" }
```

---

## Test: prefixed thermal spellings are not quantity type names

Prefixed spellings are literal sugar only, so `:Quantity(kW/K)` is rejected.

### Case description

```yaml
gesBlock: case
id: thermal-prefixed-type-name-rejected
kind: compileError
sources:
  - name: thermal-prefixed-type-name-rejected.ges
    program: main
```

### Source code under test

```ges
module main
on Start { let value be 5 as :Quantity(kW/K) }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: compile, code: compile.unsupportedConstruct }
```

---

## Test: mechanical, electrical and thermal literals

Pressure, density, specific energy and heat, torque, moment of inertia, angular acceleration, mass flow, resistance and charge read with their prefixed and ASCII spellings, normalize to the base unit, and a spaced quotient derives the same unit.

### Case description

```yaml
gesBlock: case
id: mechanical-literals
sources:
  - name: mechanical-literals.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Lexed(pressure: 5Pa, hecto: 2hPa, kilo: 101.3kPa, mega: 2MPa, density: 1.2kg/m³, densityAscii: 3kg/m^3, specificEnergy: 4J/kg, kiloSpecific: 2kJ/kg, megaSpecific: 3MJ/kg, specificHeat: 4J/(kg·K), specificHeatAscii: 4J/(kg*K), kiloSpecificHeat: 4.18kJ/(kg·K), torque: 5N·m, torqueStar: 5N*m, torqueJoined: 5Nm, kiloTorque: 2kN·m, inertia: 3kg·m², inertiaAscii: 3kg*m^2, angular: 9°/s², angularAscii: 9deg/s^2, massFlow: 10kg/s, resistance: 4Ω, ohmSign: 4Ω, ohmWord: 4ohm, kiloOhm: 2kΩ, megaOhm: 2MΩ, milliOhm: 500mΩ, charge: 3C, ampereHours: 2Ah, milliampereHours: 500mAh, split: 10N / 2m²)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Lexed
        args:
          - name: pressure
            value: { type: ":Quantity.int64", value: "5", unit: ":pascal" }
          - name: hecto
            value: { type: ":Quantity.int64", value: "200", unit: ":pascal" }
          - name: kilo
            value: { type: ":Quantity.int64", value: "101300", unit: ":pascal" }
          - name: mega
            value: { type: ":Quantity.int64", value: "2000000", unit: ":pascal" }
          - name: density
            value: { type: ":Quantity.binary64", value: "1.2", unit: ":kilogramPerCubicMeter" }
          - name: densityAscii
            value: { type: ":Quantity.int64", value: "3", unit: ":kilogramPerCubicMeter" }
          - name: specificEnergy
            value: { type: ":Quantity.int64", value: "4", unit: ":joulePerKilogram" }
          - name: kiloSpecific
            value: { type: ":Quantity.int64", value: "2000", unit: ":joulePerKilogram" }
          - name: megaSpecific
            value: { type: ":Quantity.int64", value: "3000000", unit: ":joulePerKilogram" }
          - name: specificHeat
            value: { type: ":Quantity.int64", value: "4", unit: ":joulePerKilogramKelvin" }
          - name: specificHeatAscii
            value: { type: ":Quantity.int64", value: "4", unit: ":joulePerKilogramKelvin" }
          - name: kiloSpecificHeat
            value: { type: ":Quantity.int64", value: "4180", unit: ":joulePerKilogramKelvin" }
          - name: torque
            value: { type: ":Quantity.int64", value: "5", unit: ":newtonMeter" }
          - name: torqueStar
            value: { type: ":Quantity.int64", value: "5", unit: ":newtonMeter" }
          - name: torqueJoined
            value: { type: ":Quantity.int64", value: "5", unit: ":newtonMeter" }
          - name: kiloTorque
            value: { type: ":Quantity.int64", value: "2000", unit: ":newtonMeter" }
          - name: inertia
            value: { type: ":Quantity.int64", value: "3", unit: ":kilogramSquareMeter" }
          - name: inertiaAscii
            value: { type: ":Quantity.int64", value: "3", unit: ":kilogramSquareMeter" }
          - name: angular
            value: { type: ":Quantity.int64", value: "9", unit: ":degreePerSecondSquared" }
          - name: angularAscii
            value: { type: ":Quantity.int64", value: "9", unit: ":degreePerSecondSquared" }
          - name: massFlow
            value: { type: ":Quantity.int64", value: "10", unit: ":kilogramPerSecond" }
          - name: resistance
            value: { type: ":Quantity.int64", value: "4", unit: ":ohm" }
          - name: ohmSign
            value: { type: ":Quantity.int64", value: "4", unit: ":ohm" }
          - name: ohmWord
            value: { type: ":Quantity.int64", value: "4", unit: ":ohm" }
          - name: kiloOhm
            value: { type: ":Quantity.int64", value: "2000", unit: ":ohm" }
          - name: megaOhm
            value: { type: ":Quantity.int64", value: "2000000", unit: ":ohm" }
          - name: milliOhm
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":ohm" }
          - name: charge
            value: { type: ":Quantity.int64", value: "3", unit: ":coulomb" }
          - name: ampereHours
            value: { type: ":Quantity.int64", value: "7200", unit: ":coulomb" }
          - name: milliampereHours
            value: { type: ":Quantity.int64", value: "1800", unit: ":coulomb" }
          - name: split
            value: { type: ":Quantity.int64", value: "5", unit: ":pascal" }
```

---

## Test: mechanical, electrical and thermal derivations match for folded and runtime operands

Force and energy derive pressure, mass and volume derive density, energy and mass derive specific energy and heat, mass and area derive the moment of inertia, time and frequency derive angular acceleration, mass flow and charge, and voltage, current, resistance and charge derive each other, identically for constant-folded literals and runtime arguments. A force times a distance stays an energy; a torque over a moment of inertia, a squared velocity and a torque times an angle derive nothing.

### Case description

```yaml
gesBlock: case
id: mechanical-derivations
sources:
  - name: mechanical-derivations.ges
    program: main
```

### Source code under test

```ges
module main
on Derive(f, ar, pr, en, vol, m, rho, se, t, sh, hc, i, w, s, aa, mf, hz, v, amp, r, q) {
  emit Runtime(pressure: f / ar, area: f / pr, pressureFromEnergy: en / vol, volume: en / pr, force: pr * ar, energyFromPressure: vol * pr, density: m / vol, volumeFromDensity: m / rho, mass: rho * vol, densityFromPressure: pr / se, specificFromPressure: pr / rho, pressureFromDensity: se * rho, specificEnergy: en / m, massFromEnergy: en / se, energyFromSpecific: se * m, specificHeat: se / t, temperature: se / sh, specificHeatFromCapacity: hc / m, massFromCapacity: hc / sh, specificFromHeat: t * sh, capacity: sh * m, inertia: m * ar, areaFromInertia: i / m, massFromInertia: i / ar, angular: w / s, angularTime: w / aa, angularRate: aa * s, angularFromRate: hz * w, rateFromAngular: aa / hz, angularFrequency: aa / w, massFlow: m / s, flowTime: m / mf, flowMass: s * mf, flowFromRate: m * hz, massFromFlow: mf / hz, flowFrequency: mf / m, resistance: v / amp, current: v / r, voltage: amp * r, charge: s * amp, currentFromCharge: q / s, chargeTime: q / amp, chargeFromRate: amp / hz, chargeFrequency: amp / q, currentFromRate: q * hz, energyFromCharge: q * v, chargeFromEnergy: en / v, voltageFromCharge: en / q)
  emit Folded(pressure: 12N / 3m², area: 12N / 4Pa, pressureFromEnergy: 24J / 2m³, volume: 24J / 4Pa, force: 4Pa * 3m², energyFromPressure: 2m³ * 4Pa, density: 12kg / 2m³, volumeFromDensity: 12kg / 2kg/m³, mass: 2kg/m³ * 2m³, densityFromPressure: 4Pa / 2J/kg, specificFromPressure: 4Pa / 2kg/m³, pressureFromDensity: 2J/kg * 2kg/m³, specificEnergy: 24J / 12kg, massFromEnergy: 24J / 2J/kg, energyFromSpecific: 2J/kg * 12kg, specificHeat: 2J/kg / 2K, temperature: 2J/kg / 1J/(kg·K), specificHeatFromCapacity: 24J/K / 12kg, massFromCapacity: 24J/K / 1J/(kg·K), specificFromHeat: 2K * 1J/(kg·K), capacity: 1J/(kg·K) * 12kg, inertia: 12kg * 3m², areaFromInertia: 24kg·m² / 12kg, massFromInertia: 24kg·m² / 3m², angular: 6°/s / 2s, angularTime: 6°/s / 3°/s², angularRate: 3°/s² * 2s, angularFromRate: 2Hz * 6°/s, rateFromAngular: 3°/s² / 2Hz, angularFrequency: 3°/s² / 6°/s, massFlow: 12kg / 2s, flowTime: 12kg / 6kg/s, flowMass: 2s * 6kg/s, flowFromRate: 12kg * 2Hz, massFromFlow: 6kg/s / 2Hz, flowFrequency: 6kg/s / 12kg, resistance: 12V / 3A, current: 12V / 4Ω, voltage: 3A * 4Ω, charge: 2s * 3A, currentFromCharge: 6C / 2s, chargeTime: 6C / 3A, chargeFromRate: 3A / 2Hz, chargeFrequency: 3A / 6C, currentFromRate: 6C * 2Hz, energyFromCharge: 6C * 12V, chargeFromEnergy: 24J / 12V, voltageFromCharge: 24J / 6C)
  emit Other(torqueOverInertia: 12N·m / 2kg·m², velocitySquared: 3m/s * 3m/s, forceTimesDistance: 2N * 3m, torqueTimesAngle: 2N·m * 3°, mixed: 2N·m + 3J, cancelled: 6Ω / 3Ω)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| derive | Derive | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  derive:
    input:
      args:
        - name: f
          value: { type: ":Quantity.int64", value: "12", unit: ":newton" }
        - name: ar
          value: { type: ":Quantity.int64", value: "3", unit: ":squareMeter" }
        - name: pr
          value: { type: ":Quantity.int64", value: "4", unit: ":pascal" }
        - name: en
          value: { type: ":Quantity.int64", value: "24", unit: ":joule" }
        - name: vol
          value: { type: ":Quantity.int64", value: "2", unit: ":cubicMeter" }
        - name: m
          value: { type: ":Quantity.int64", value: "12", unit: ":kilogram" }
        - name: rho
          value: { type: ":Quantity.int64", value: "2", unit: ":kilogramPerCubicMeter" }
        - name: se
          value: { type: ":Quantity.int64", value: "2", unit: ":joulePerKilogram" }
        - name: t
          value: { type: ":Quantity.int64", value: "2", unit: ":kelvin" }
        - name: sh
          value: { type: ":Quantity.int64", value: "1", unit: ":joulePerKilogramKelvin" }
        - name: hc
          value: { type: ":Quantity.int64", value: "24", unit: ":joulePerKelvin" }
        - name: i
          value: { type: ":Quantity.int64", value: "24", unit: ":kilogramSquareMeter" }
        - name: w
          value: { type: ":Quantity.int64", value: "6", unit: ":degreePerSecond" }
        - name: s
          value: { type: ":Quantity.int64", value: "2", unit: ":second" }
        - name: aa
          value: { type: ":Quantity.int64", value: "3", unit: ":degreePerSecondSquared" }
        - name: mf
          value: { type: ":Quantity.int64", value: "6", unit: ":kilogramPerSecond" }
        - name: hz
          value: { type: ":Quantity.int64", value: "2", unit: ":hertz" }
        - name: v
          value: { type: ":Quantity.int64", value: "12", unit: ":volt" }
        - name: amp
          value: { type: ":Quantity.int64", value: "3", unit: ":ampere" }
        - name: r
          value: { type: ":Quantity.int64", value: "4", unit: ":ohm" }
        - name: q
          value: { type: ":Quantity.int64", value: "6", unit: ":coulomb" }
    local:
      - name: Runtime
        args:
          - name: pressure
            value: { type: ":Quantity.int64", value: "4", unit: ":pascal" }
          - name: area
            value: { type: ":Quantity.int64", value: "3", unit: ":squareMeter" }
          - name: pressureFromEnergy
            value: { type: ":Quantity.int64", value: "12", unit: ":pascal" }
          - name: volume
            value: { type: ":Quantity.int64", value: "6", unit: ":cubicMeter" }
          - name: force
            value: { type: ":Quantity.int64", value: "12", unit: ":newton" }
          - name: energyFromPressure
            value: { type: ":Quantity.int64", value: "8", unit: ":joule" }
          - name: density
            value: { type: ":Quantity.int64", value: "6", unit: ":kilogramPerCubicMeter" }
          - name: volumeFromDensity
            value: { type: ":Quantity.int64", value: "6", unit: ":cubicMeter" }
          - name: mass
            value: { type: ":Quantity.int64", value: "4", unit: ":kilogram" }
          - name: densityFromPressure
            value: { type: ":Quantity.int64", value: "2", unit: ":kilogramPerCubicMeter" }
          - name: specificFromPressure
            value: { type: ":Quantity.int64", value: "2", unit: ":joulePerKilogram" }
          - name: pressureFromDensity
            value: { type: ":Quantity.int64", value: "4", unit: ":pascal" }
          - name: specificEnergy
            value: { type: ":Quantity.int64", value: "2", unit: ":joulePerKilogram" }
          - name: massFromEnergy
            value: { type: ":Quantity.int64", value: "12", unit: ":kilogram" }
          - name: energyFromSpecific
            value: { type: ":Quantity.int64", value: "24", unit: ":joule" }
          - name: specificHeat
            value: { type: ":Quantity.int64", value: "1", unit: ":joulePerKilogramKelvin" }
          - name: temperature
            value: { type: ":Quantity.int64", value: "2", unit: ":kelvin" }
          - name: specificHeatFromCapacity
            value: { type: ":Quantity.int64", value: "2", unit: ":joulePerKilogramKelvin" }
          - name: massFromCapacity
            value: { type: ":Quantity.int64", value: "24", unit: ":kilogram" }
          - name: specificFromHeat
            value: { type: ":Quantity.int64", value: "2", unit: ":joulePerKilogram" }
          - name: capacity
            value: { type: ":Quantity.int64", value: "12", unit: ":joulePerKelvin" }
          - name: inertia
            value: { type: ":Quantity.int64", value: "36", unit: ":kilogramSquareMeter" }
          - name: areaFromInertia
            value: { type: ":Quantity.int64", value: "2", unit: ":squareMeter" }
          - name: massFromInertia
            value: { type: ":Quantity.int64", value: "8", unit: ":kilogram" }
          - name: angular
            value: { type: ":Quantity.int64", value: "3", unit: ":degreePerSecondSquared" }
          - name: angularTime
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: angularRate
            value: { type: ":Quantity.int64", value: "6", unit: ":degreePerSecond" }
          - name: angularFromRate
            value: { type: ":Quantity.int64", value: "12", unit: ":degreePerSecondSquared" }
          - name: rateFromAngular
            value: { type: ":Quantity.binary64", value: "1.5", unit: ":degreePerSecond" }
          - name: angularFrequency
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":hertz" }
          - name: massFlow
            value: { type: ":Quantity.int64", value: "6", unit: ":kilogramPerSecond" }
          - name: flowTime
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: flowMass
            value: { type: ":Quantity.int64", value: "12", unit: ":kilogram" }
          - name: flowFromRate
            value: { type: ":Quantity.int64", value: "24", unit: ":kilogramPerSecond" }
          - name: massFromFlow
            value: { type: ":Quantity.int64", value: "3", unit: ":kilogram" }
          - name: flowFrequency
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":hertz" }
          - name: resistance
            value: { type: ":Quantity.int64", value: "4", unit: ":ohm" }
          - name: current
            value: { type: ":Quantity.int64", value: "3", unit: ":ampere" }
          - name: voltage
            value: { type: ":Quantity.int64", value: "12", unit: ":volt" }
          - name: charge
            value: { type: ":Quantity.int64", value: "6", unit: ":coulomb" }
          - name: currentFromCharge
            value: { type: ":Quantity.int64", value: "3", unit: ":ampere" }
          - name: chargeTime
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: chargeFromRate
            value: { type: ":Quantity.binary64", value: "1.5", unit: ":coulomb" }
          - name: chargeFrequency
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":hertz" }
          - name: currentFromRate
            value: { type: ":Quantity.int64", value: "12", unit: ":ampere" }
          - name: energyFromCharge
            value: { type: ":Quantity.int64", value: "72", unit: ":joule" }
          - name: chargeFromEnergy
            value: { type: ":Quantity.int64", value: "2", unit: ":coulomb" }
          - name: voltageFromCharge
            value: { type: ":Quantity.int64", value: "4", unit: ":volt" }
      - name: Folded
        args:
          - name: pressure
            value: { type: ":Quantity.int64", value: "4", unit: ":pascal" }
          - name: area
            value: { type: ":Quantity.int64", value: "3", unit: ":squareMeter" }
          - name: pressureFromEnergy
            value: { type: ":Quantity.int64", value: "12", unit: ":pascal" }
          - name: volume
            value: { type: ":Quantity.int64", value: "6", unit: ":cubicMeter" }
          - name: force
            value: { type: ":Quantity.int64", value: "12", unit: ":newton" }
          - name: energyFromPressure
            value: { type: ":Quantity.int64", value: "8", unit: ":joule" }
          - name: density
            value: { type: ":Quantity.int64", value: "6", unit: ":kilogramPerCubicMeter" }
          - name: volumeFromDensity
            value: { type: ":Quantity.int64", value: "6", unit: ":cubicMeter" }
          - name: mass
            value: { type: ":Quantity.int64", value: "4", unit: ":kilogram" }
          - name: densityFromPressure
            value: { type: ":Quantity.int64", value: "2", unit: ":kilogramPerCubicMeter" }
          - name: specificFromPressure
            value: { type: ":Quantity.int64", value: "2", unit: ":joulePerKilogram" }
          - name: pressureFromDensity
            value: { type: ":Quantity.int64", value: "4", unit: ":pascal" }
          - name: specificEnergy
            value: { type: ":Quantity.int64", value: "2", unit: ":joulePerKilogram" }
          - name: massFromEnergy
            value: { type: ":Quantity.int64", value: "12", unit: ":kilogram" }
          - name: energyFromSpecific
            value: { type: ":Quantity.int64", value: "24", unit: ":joule" }
          - name: specificHeat
            value: { type: ":Quantity.int64", value: "1", unit: ":joulePerKilogramKelvin" }
          - name: temperature
            value: { type: ":Quantity.int64", value: "2", unit: ":kelvin" }
          - name: specificHeatFromCapacity
            value: { type: ":Quantity.int64", value: "2", unit: ":joulePerKilogramKelvin" }
          - name: massFromCapacity
            value: { type: ":Quantity.int64", value: "24", unit: ":kilogram" }
          - name: specificFromHeat
            value: { type: ":Quantity.int64", value: "2", unit: ":joulePerKilogram" }
          - name: capacity
            value: { type: ":Quantity.int64", value: "12", unit: ":joulePerKelvin" }
          - name: inertia
            value: { type: ":Quantity.int64", value: "36", unit: ":kilogramSquareMeter" }
          - name: areaFromInertia
            value: { type: ":Quantity.int64", value: "2", unit: ":squareMeter" }
          - name: massFromInertia
            value: { type: ":Quantity.int64", value: "8", unit: ":kilogram" }
          - name: angular
            value: { type: ":Quantity.int64", value: "3", unit: ":degreePerSecondSquared" }
          - name: angularTime
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: angularRate
            value: { type: ":Quantity.int64", value: "6", unit: ":degreePerSecond" }
          - name: angularFromRate
            value: { type: ":Quantity.int64", value: "12", unit: ":degreePerSecondSquared" }
          - name: rateFromAngular
            value: { type: ":Quantity.binary64", value: "1.5", unit: ":degreePerSecond" }
          - name: angularFrequency
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":hertz" }
          - name: massFlow
            value: { type: ":Quantity.int64", value: "6", unit: ":kilogramPerSecond" }
          - name: flowTime
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: flowMass
            value: { type: ":Quantity.int64", value: "12", unit: ":kilogram" }
          - name: flowFromRate
            value: { type: ":Quantity.int64", value: "24", unit: ":kilogramPerSecond" }
          - name: massFromFlow
            value: { type: ":Quantity.int64", value: "3", unit: ":kilogram" }
          - name: flowFrequency
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":hertz" }
          - name: resistance
            value: { type: ":Quantity.int64", value: "4", unit: ":ohm" }
          - name: current
            value: { type: ":Quantity.int64", value: "3", unit: ":ampere" }
          - name: voltage
            value: { type: ":Quantity.int64", value: "12", unit: ":volt" }
          - name: charge
            value: { type: ":Quantity.int64", value: "6", unit: ":coulomb" }
          - name: currentFromCharge
            value: { type: ":Quantity.int64", value: "3", unit: ":ampere" }
          - name: chargeTime
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: chargeFromRate
            value: { type: ":Quantity.binary64", value: "1.5", unit: ":coulomb" }
          - name: chargeFrequency
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":hertz" }
          - name: currentFromRate
            value: { type: ":Quantity.int64", value: "12", unit: ":ampere" }
          - name: energyFromCharge
            value: { type: ":Quantity.int64", value: "72", unit: ":joule" }
          - name: chargeFromEnergy
            value: { type: ":Quantity.int64", value: "2", unit: ":coulomb" }
          - name: voltageFromCharge
            value: { type: ":Quantity.int64", value: "4", unit: ":volt" }
      - name: Other
        args:
          - name: torqueOverInertia
            value: { type: ":Nothing" }
          - name: velocitySquared
            value: { type: ":Nothing" }
          - name: forceTimesDistance
            value: { type: ":Quantity.int64", value: "6", unit: ":joule" }
          - name: torqueTimesAngle
            value: { type: ":Nothing" }
          - name: mixed
            value: { type: ":Nothing" }
          - name: cancelled
            value: { type: ":Number.int64", value: "2" }
```

---

## Test: mechanical, electrical and thermal units are quantity types and format with their base symbol

Casts and checks accept the symbol, its ASCII spellings, ignored whitespace and ÷; formatting uses the base symbol, also after a prefixed or scaled spelling, and `parse` reads the same spellings, a parenthesized unit included.

### Case description

```yaml
gesBlock: case
id: mechanical-names
sources:
  - name: mechanical-names.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Names(pressure: 5 as :Quantity(Pa), density: 5 as :Quantity(kg/m³), densityAscii: 5 as :Quantity(kg/m^3), specificEnergy: 5 as :Quantity(J/kg), specificHeat: 5 as :Quantity(J/(kg·K)), specificHeatAscii: 5 as :Quantity(J / (kg * K)), torque: 5 as :Quantity(N·m), torqueStar: 5 as :Quantity(N*m), torqueJoined: 5 as :Quantity(Nm), inertia: 5 as :Quantity(kg·m²), inertiaAscii: 5 as :Quantity(kg*m^2), angular: 5 as :Quantity(°/s²), angularAscii: 5 as :Quantity(deg/s^2), massFlow: 5 as :Quantity(kg÷s), resistance: 5 as :Quantity(Ω), ohmSign: 5 as :Quantity(Ω), ohmWord: 5 as :Quantity(ohm), charge: 5 as :Quantity(C), matches: 5N·m is :Quantity(N·m), other: 5N·m is :Quantity(J))
  emit Formatted(pressure: 101.3kPa as :Text, specificHeat: 4.18kJ/(kg·K) as :Text, torque: 2kN*m as :Text, resistance: 2kΩ as :Text, charge: 2Ah as :Text)
  emit Parsed(specificHeat: parse "4.18kJ/(kg·K)", torque: parse "2N*m", resistance: parse "5kΩ", charge: parse "500mAh")
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Names
        args:
          - name: pressure
            value: { type: ":Quantity.int64", value: "5", unit: ":pascal" }
          - name: density
            value: { type: ":Quantity.int64", value: "5", unit: ":kilogramPerCubicMeter" }
          - name: densityAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":kilogramPerCubicMeter" }
          - name: specificEnergy
            value: { type: ":Quantity.int64", value: "5", unit: ":joulePerKilogram" }
          - name: specificHeat
            value: { type: ":Quantity.int64", value: "5", unit: ":joulePerKilogramKelvin" }
          - name: specificHeatAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":joulePerKilogramKelvin" }
          - name: torque
            value: { type: ":Quantity.int64", value: "5", unit: ":newtonMeter" }
          - name: torqueStar
            value: { type: ":Quantity.int64", value: "5", unit: ":newtonMeter" }
          - name: torqueJoined
            value: { type: ":Quantity.int64", value: "5", unit: ":newtonMeter" }
          - name: inertia
            value: { type: ":Quantity.int64", value: "5", unit: ":kilogramSquareMeter" }
          - name: inertiaAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":kilogramSquareMeter" }
          - name: angular
            value: { type: ":Quantity.int64", value: "5", unit: ":degreePerSecondSquared" }
          - name: angularAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":degreePerSecondSquared" }
          - name: massFlow
            value: { type: ":Quantity.int64", value: "5", unit: ":kilogramPerSecond" }
          - name: resistance
            value: { type: ":Quantity.int64", value: "5", unit: ":ohm" }
          - name: ohmSign
            value: { type: ":Quantity.int64", value: "5", unit: ":ohm" }
          - name: ohmWord
            value: { type: ":Quantity.int64", value: "5", unit: ":ohm" }
          - name: charge
            value: { type: ":Quantity.int64", value: "5", unit: ":coulomb" }
          - name: matches
            value: { type: ":Boolean", value: true }
          - name: other
            value: { type: ":Boolean", value: false }
      - name: Formatted
        args:
          - name: pressure
            value: { type: ":Text", value: "101300Pa" }
          - name: specificHeat
            value: { type: ":Text", value: "4180J/(kg·K)" }
          - name: torque
            value: { type: ":Text", value: "2000N·m" }
          - name: resistance
            value: { type: ":Text", value: "2000Ω" }
          - name: charge
            value: { type: ":Text", value: "7200C" }
      - name: Parsed
        args:
          - name: specificHeat
            value: { type: ":Quantity.int64", value: "4180", unit: ":joulePerKilogramKelvin" }
          - name: torque
            value: { type: ":Quantity.int64", value: "2", unit: ":newtonMeter" }
          - name: resistance
            value: { type: ":Quantity.int64", value: "5000", unit: ":ohm" }
          - name: charge
            value: { type: ":Quantity.int64", value: "1800", unit: ":coulomb" }
```

---

## Test: `kPa` is not a quantity type name

Prefixed spellings are literal sugar only, so `:Quantity(kPa)` is rejected.

### Case description

```yaml
gesBlock: case
id: pressure-prefixed-type-name-rejected
kind: compileError
sources:
  - name: pressure-prefixed-type-name-rejected.ges
    program: main
```

### Source code under test

```ges
module main
on Start { let value be 5 as :Quantity(kPa) }
```


### Expectation

```yaml
gesBlock: expect
error: { phase: compile, code: compile.unsupportedConstruct }
```

---

## Test: `Ah` is not a quantity type name

Scaled spellings are literal sugar only, so `:Quantity(Ah)` is rejected.

### Case description

```yaml
gesBlock: case
id: ampere-hours-type-name-rejected
kind: compileError
sources:
  - name: ampere-hours-type-name-rejected.ges
    program: main
```

### Source code under test

```ges
module main
on Start { let value be 5 as :Quantity(Ah) }
```


### Expectation

```yaml
gesBlock: expect
error: { phase: compile, code: compile.unsupportedConstruct }
```

---

## Test: same-unit quotients cancel and scalars keep the unit

Dividing equal units gives a unitless number, scalar factors keep any unit, and vectors divided by seconds become velocities.

### Case description

```yaml
gesBlock: case
id: same-and-scalar-units
sources:
  - name: same-and-scalar-units.ges
    program: main
```

### Source code under test

```ges
module main
on Derive(m, s, force, n) {
  emit Runtime(ratio: m / (m * 2), scaled: force * n, halved: force / n, vector: (:Vector(x: 3, y: 4) as :Quantity(m)) / s, vectorScaled: :Vector(x: 1, y: 2) * force)
  emit Folded(ratio: 10m / 2m, scaled: 3N * 2, halved: 6N / 2, frequencyRatio: 4Hz / 2Hz)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| derive | Derive | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  derive:
    input:
      args:
        - name: m
          value: { type: ":Quantity.int64", value: "10", unit: ":meter" }
        - name: s
          value: { type: ":Quantity.int64", value: "2", unit: ":second" }
        - name: force
          value: { type: ":Quantity.int64", value: "3", unit: ":newton" }
        - name: n
          value: { type: ":Number.int64", value: "2" }
    local:
      - name: Runtime
        args:
          - name: ratio
            value: { type: ":Number.binary64", value: "0.5" }
          - name: scaled
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: halved
            value: { type: ":Quantity.binary64", value: "1.5", unit: ":newton" }
          - name: vector
            value: { type: ":Vector", x: "1.5", y: "2", z: "0", unit: ":meterPerSecond" }
          - name: vectorScaled
            value: { type: ":Vector", x: "3", y: "6", z: "0", unit: ":newton" }
      - name: Folded
        args:
          - name: ratio
            value: { type: ":Number.int64", value: "5" }
          - name: scaled
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: halved
            value: { type: ":Quantity.int64", value: "3", unit: ":newton" }
          - name: frequencyRatio
            value: { type: ":Number.int64", value: "2" }
```

---

## Test: rounding keeps the quantity unit

floor, ceil, truncate and every round mode keep the unit of a quantity, identically for constant-folded literals and runtime arguments; rounded percentages stay unitless numbers.

### Case description

```yaml
gesBlock: case
id: rounding-keeps-units
sources:
  - name: rounding-keeps-units.ges
    program: main
```

### Source code under test

```ges
module main
on Derive(force, speed, heading) {
  emit Runtime(floor: floor force, ceil: ceil force, truncate: truncate force, halfEven: round half even speed, halfUp: round half up speed, halfDown: round half down speed, heading: floor heading)
  emit Folded(floor: floor 2.5N, ceil: ceil 2.5N, truncate: truncate -2.5N, halfEven: round half even 2.5m/s, halfUp: round half up 2.5m/s, halfDown: round half down 2.5m/s, heading: floor 43.9°, percentage: floor 150%)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| derive | Derive | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  derive:
    input:
      args:
        - name: force
          value: { type: ":Quantity.binary64", value: "2.5", unit: ":newton" }
        - name: speed
          value: { type: ":Quantity.binary64", value: "2.5", unit: ":meterPerSecond" }
        - name: heading
          value: { type: ":Quantity.binary64", value: "43.9", unit: ":degree" }
    local:
      - name: Runtime
        args:
          - name: floor
            value: { type: ":Quantity.int64", value: "2", unit: ":newton" }
          - name: ceil
            value: { type: ":Quantity.int64", value: "3", unit: ":newton" }
          - name: truncate
            value: { type: ":Quantity.int64", value: "2", unit: ":newton" }
          - name: halfEven
            value: { type: ":Quantity.int64", value: "2", unit: ":meterPerSecond" }
          - name: halfUp
            value: { type: ":Quantity.int64", value: "3", unit: ":meterPerSecond" }
          - name: halfDown
            value: { type: ":Quantity.int64", value: "2", unit: ":meterPerSecond" }
          - name: heading
            value: { type: ":Quantity.int64", value: "43", unit: ":degree" }
      - name: Folded
        args:
          - name: floor
            value: { type: ":Quantity.int64", value: "2", unit: ":newton" }
          - name: ceil
            value: { type: ":Quantity.int64", value: "3", unit: ":newton" }
          - name: truncate
            value: { type: ":Quantity.int64", value: "-2", unit: ":newton" }
          - name: halfEven
            value: { type: ":Quantity.int64", value: "2", unit: ":meterPerSecond" }
          - name: halfUp
            value: { type: ":Quantity.int64", value: "3", unit: ":meterPerSecond" }
          - name: halfDown
            value: { type: ":Quantity.int64", value: "2", unit: ":meterPerSecond" }
          - name: heading
            value: { type: ":Quantity.int64", value: "43", unit: ":degree" }
          - name: percentage
            value: { type: ":Number.int64", value: "1" }
```

---

## Test: unsupported unit combinations give nothing

Products and quotients outside the derivation table, sums of different units, integer division and percentage quotients with units give nothing; comparisons keep their existing results.

### Case description

```yaml
gesBlock: case
id: rejected-combinations
sources:
  - name: rejected-combinations.ges
    program: main
```

### Source code under test

```ges
module main
on Derive(m, s, force, energy, mass) {
  emit Runtime(squaredTime: s * s, mixed: force + energy, massTime: mass * s, integerDivision: m div s, percentage: 50% / s, pace: s / m, less: m < s)
  emit Folded(squaredTime: 2s * 3s, mixed: 2N + 3J, massTime: 6kg * 2s, integerDivision: 10m div 2s, percentage: 50% / 2s, pace: 2s / 3m, less: 2m < 3s)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| derive | Derive | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  derive:
    input:
      args:
        - name: m
          value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
        - name: s
          value: { type: ":Quantity.int64", value: "3", unit: ":second" }
        - name: force
          value: { type: ":Quantity.int64", value: "2", unit: ":newton" }
        - name: energy
          value: { type: ":Quantity.int64", value: "3", unit: ":joule" }
        - name: mass
          value: { type: ":Quantity.int64", value: "6", unit: ":kilogram" }
    local:
      - name: Runtime
        args:
          - name: squaredTime
            value: { type: ":Nothing" }
          - name: mixed
            value: { type: ":Nothing" }
          - name: massTime
            value: { type: ":Nothing" }
          - name: integerDivision
            value: { type: ":Nothing" }
          - name: percentage
            value: { type: ":Nothing" }
          - name: pace
            value: { type: ":Nothing" }
          - name: less
            value: { type: ":Boolean", value: false }
      - name: Folded
        args:
          - name: squaredTime
            value: { type: ":Nothing" }
          - name: mixed
            value: { type: ":Nothing" }
          - name: massTime
            value: { type: ":Nothing" }
          - name: integerDivision
            value: { type: ":Nothing" }
          - name: percentage
            value: { type: ":Nothing" }
          - name: pace
            value: { type: ":Nothing" }
          - name: less
            value: { type: ":Boolean", value: false }
```

---

## Test: quantity casts and checks accept every unit name

Casts apply a unit to unitless input, keep a matching unit, reject a conflicting unit and remove units with none; whitespace in a unit name is ignored and ÷ reads as /; checks match the exact unit.

### Case description

```yaml
gesBlock: case
id: casts-and-checks
sources:
  - name: casts-and-checks.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Cast(force: 5 as :Quantity(N), speed: 5 as :Quantity(m/s), accel: 5 as :Quantity(m/s²), accelAscii: 5 as :Quantity(m/s^2), turn: 5 as :Quantity(°/s), turnAscii: 5 as :Quantity(deg/s), turnName: 5 as :Quantity(degree/s), spaced: 5 as :Quantity(m / s), divided: 5 as :Quantity(m÷s), kept: 5N as :Quantity(N), conflict: 5N as :Quantity(J), removed: 5m/s as :Quantity(none))
  emit Check(force: 5N is :Quantity(N), other: 5N is :Quantity(J), hertz: 2Hz is :Quantity(Hz), kelvin: 350K is :Quantity(K), unitless: 5 is :Quantity(none))
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Cast
        args:
          - name: force
            value: { type: ":Quantity.int64", value: "5", unit: ":newton" }
          - name: speed
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecond" }
          - name: accel
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecondSquared" }
          - name: accelAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecondSquared" }
          - name: turn
            value: { type: ":Quantity.int64", value: "5", unit: ":degreePerSecond" }
          - name: turnAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":degreePerSecond" }
          - name: turnName
            value: { type: ":Quantity.int64", value: "5", unit: ":degreePerSecond" }
          - name: spaced
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecond" }
          - name: divided
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecond" }
          - name: kept
            value: { type: ":Quantity.int64", value: "5", unit: ":newton" }
          - name: conflict
            value: { type: ":Nothing" }
          - name: removed
            value: { type: ":Number.int64", value: "5" }
      - name: Check
        args:
          - name: force
            value: { type: ":Boolean", value: true }
          - name: other
            value: { type: ":Boolean", value: false }
          - name: hertz
            value: { type: ":Boolean", value: true }
          - name: kelvin
            value: { type: ":Boolean", value: true }
          - name: unitless
            value: { type: ":Boolean", value: true }
```

---

## Test: quantities format with the base symbol and parse every spelling

Formatting appends the canonical base symbol; parsing accepts symbols, ASCII and prefixed spellings and recovers the exact value and unit, while unknown spellings and NaN give nothing.

### Case description

```yaml
gesBlock: case
id: text-formatting-and-parsing
sources:
  - name: text-formatting-and-parsing.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Formatted(speed: 3m/s as :Text, accel: 0.1m/s² as :Text, turn: 120deg/s as :Text, energy: 1.5kWh as :Text, delay: 250ms as :Text, frequency: 20Hz as :Text)
  emit Parsed(speed: '3m/s' as :Number, accel: '6m/s^2' as :Number, turn: '120deg/s' as :Number, energy: '1.5kWh' as :Number, delay: '250ms' as :Number, force: '5N' as :Number, nan: 'NaN' as :Number, millimeter: '10mm' as :Number, unknown: '10ft' as :Number, roundtrip: ((0.1m/s² as :Text) as :Number) = 0.1m/s²)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Formatted
        args:
          - name: speed
            value: { type: ":Text", value: "3m/s" }
          - name: accel
            value: { type: ":Text", value: "0.1m/s²" }
          - name: turn
            value: { type: ":Text", value: "120°/s" }
          - name: energy
            value: { type: ":Text", value: "5400000J" }
          - name: delay
            value: { type: ":Text", value: "0.25s" }
          - name: frequency
            value: { type: ":Text", value: "20Hz" }
      - name: Parsed
        args:
          - name: speed
            value: { type: ":Quantity.int64", value: "3", unit: ":meterPerSecond" }
          - name: accel
            value: { type: ":Quantity.int64", value: "6", unit: ":meterPerSecondSquared" }
          - name: turn
            value: { type: ":Quantity.int64", value: "120", unit: ":degreePerSecond" }
          - name: energy
            value: { type: ":Quantity.int64", value: "5400000", unit: ":joule" }
          - name: delay
            value: { type: ":Quantity.binary64", value: "0.25", unit: ":second" }
          - name: force
            value: { type: ":Quantity.int64", value: "5", unit: ":newton" }
          - name: nan
            value: { type: ":Nothing" }
          - name: millimeter
            value: { type: ":Quantity.binary64", value: "0.01", unit: ":meter" }
          - name: unknown
            value: { type: ":Nothing" }
          - name: roundtrip
            value: { type: ":Boolean", value: true }
```

---

## Test: inline assembly accepts the portable unit names as tags

LoadInteger, LoadFloat and CastUnit take the portable name of every unit as a tag.

### Case description

```yaml
gesBlock: case
id: assembly-unit-tags
sources:
  - name: assembly-unit-tags.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  let speed be asm { LoadInteger speed, 5, #meterPerSecond }
  let force be asm { LoadFloat force, 2.5, #newton }
  let turn be asm { CastUnit turn, 3, #degreePerSecond }
  let area be asm { LoadInteger area, 4, #squareMeter }
  let volume be asm { LoadFloat volume, 0.5, #cubicMeter }
  let flux be asm { CastUnit flux, 3, #wattPerSquareMeter }
  let level be asm { LoadInteger level, 6, #decibel }
  emit Assembled(speed: speed, force: force, turn: turn, area: area, volume: volume, flux: flux, level: level)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Assembled
        args:
          - name: speed
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerSecond" }
          - name: force
            value: { type: ":Quantity.binary64", value: "2.5", unit: ":newton" }
          - name: turn
            value: { type: ":Quantity.int64", value: "3", unit: ":degreePerSecond" }
          - name: area
            value: { type: ":Quantity.int64", value: "4", unit: ":squareMeter" }
          - name: volume
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":cubicMeter" }
          - name: flux
            value: { type: ":Quantity.int64", value: "3", unit: ":wattPerSquareMeter" }
          - name: level
            value: { type: ":Quantity.int64", value: "6", unit: ":decibel" }
```

---

## Test: prefixed spellings are not quantity type names

Prefixed spellings are literal sugar only, so `:Quantity(km)` is rejected.

### Case description

```yaml
gesBlock: case
id: prefixed-type-name-rejected
kind: compileError
sources:
  - name: prefixed-type-name-rejected.ges
    program: main
```

### Source code under test

```ges
module main
on Start { let value be 5 as :Quantity(km) }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: compile, code: compile.unsupportedConstruct }
```


---

## Test: prefixed spellings are not quantity type names (centimeter)

Prefixed spellings are literal sugar only, so `:Quantity(cm)` is rejected.

### Case description

```yaml
gesBlock: case
id: centimeter-type-name-rejected
kind: compileError
sources:
  - name: centimeter-type-name-rejected.ges
    program: main
```

### Source code under test

```ges
module main
on Start { let value be 5 as :Quantity(cm) }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: compile, code: compile.unsupportedConstruct }
```

---

## Test: information units are not quantity type names

`bit` is a prefixed spelling of the byte unit `B`, not a type name, so `:Quantity(bit)` is rejected.

### Case description

```yaml
gesBlock: case
id: reserved-unit-rejected
kind: compileError
sources:
  - name: reserved-unit-rejected.ges
    program: main
```

### Source code under test

```ges
module main
on Start { let value be 5 as :Quantity(bit) }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: compile, code: compile.unsupportedConstruct }
```

---

## Test: data, interface, mechanical and field units form one literal each

> **Since: Unreleased**

Every new unit symbol and ASCII spelling forms one quantity literal; the dot operator U+22C5 reads as `·`, and case decides between `T` and `t` and between `B` and `dB`.

### Case description

```yaml
gesBlock: case
id: new-unit-literals
sources:
  - name: new-unit-literals.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Data(byte: 5B, rate: 8B/s, point: 12dp, em: 2em, impulse: 3N·s, impulseAscii: 3N*s, impulseShort: 3Ns, impulseDot: 3N⋅s, stiffness: 200N/m, damping: 15N·s/m, dampingAscii: 15N*s/m, dampingShort: 15Ns/m, flow: 2m³/s, flowAscii: 2m^3/s)
  emit Fields(areaDensity: 40kg/m², areaDensityAscii: 40kg/m^2, attenuation: 3dB/m, capacitance: 2F, illuminance: 500lx, flux: 800lm, tesla: 2T, tonne: 2t, conductivity: 1W/(m·K), conductivityAscii: 1W/(m*K), conductivityDot: 1W/(m⋅K), fluence: 4J/m², fluenceAscii: 4J/m^2, henry: 3H, sievert: 2Sv, decibel: 5dB)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Data
        args:
          - name: byte
            value: { type: ":Quantity.int64", value: "5", unit: ":byte" }
          - name: rate
            value: { type: ":Quantity.int64", value: "8", unit: ":bytePerSecond" }
          - name: point
            value: { type: ":Quantity.int64", value: "12", unit: ":displayPoint" }
          - name: em
            value: { type: ":Quantity.int64", value: "2", unit: ":em" }
          - name: impulse
            value: { type: ":Quantity.int64", value: "3", unit: ":newtonSecond" }
          - name: impulseAscii
            value: { type: ":Quantity.int64", value: "3", unit: ":newtonSecond" }
          - name: impulseShort
            value: { type: ":Quantity.int64", value: "3", unit: ":newtonSecond" }
          - name: impulseDot
            value: { type: ":Quantity.int64", value: "3", unit: ":newtonSecond" }
          - name: stiffness
            value: { type: ":Quantity.int64", value: "200", unit: ":newtonPerMeter" }
          - name: damping
            value: { type: ":Quantity.int64", value: "15", unit: ":newtonSecondPerMeter" }
          - name: dampingAscii
            value: { type: ":Quantity.int64", value: "15", unit: ":newtonSecondPerMeter" }
          - name: dampingShort
            value: { type: ":Quantity.int64", value: "15", unit: ":newtonSecondPerMeter" }
          - name: flow
            value: { type: ":Quantity.int64", value: "2", unit: ":cubicMeterPerSecond" }
          - name: flowAscii
            value: { type: ":Quantity.int64", value: "2", unit: ":cubicMeterPerSecond" }
      - name: Fields
        args:
          - name: areaDensity
            value: { type: ":Quantity.int64", value: "40", unit: ":kilogramPerSquareMeter" }
          - name: areaDensityAscii
            value: { type: ":Quantity.int64", value: "40", unit: ":kilogramPerSquareMeter" }
          - name: attenuation
            value: { type: ":Quantity.int64", value: "3", unit: ":decibelPerMeter" }
          - name: capacitance
            value: { type: ":Quantity.int64", value: "2", unit: ":farad" }
          - name: illuminance
            value: { type: ":Quantity.int64", value: "500", unit: ":lux" }
          - name: flux
            value: { type: ":Quantity.int64", value: "800", unit: ":lumen" }
          - name: tesla
            value: { type: ":Quantity.int64", value: "2", unit: ":tesla" }
          - name: tonne
            value: { type: ":Quantity.int64", value: "2000", unit: ":kilogram" }
          - name: conductivity
            value: { type: ":Quantity.int64", value: "1", unit: ":wattPerMeterKelvin" }
          - name: conductivityAscii
            value: { type: ":Quantity.int64", value: "1", unit: ":wattPerMeterKelvin" }
          - name: conductivityDot
            value: { type: ":Quantity.int64", value: "1", unit: ":wattPerMeterKelvin" }
          - name: fluence
            value: { type: ":Quantity.int64", value: "4", unit: ":joulePerSquareMeter" }
          - name: fluenceAscii
            value: { type: ":Quantity.int64", value: "4", unit: ":joulePerSquareMeter" }
          - name: henry
            value: { type: ":Quantity.int64", value: "3", unit: ":henry" }
          - name: sievert
            value: { type: ":Quantity.int64", value: "2", unit: ":sievert" }
          - name: decibel
            value: { type: ":Quantity.int64", value: "5", unit: ":decibel" }
```

---

## Test: the new prefixed spellings scale by exact factors

> **Since: Unreleased**

Prefixed spellings multiply the exact decimal by an integer times a power of ten before one rounding: `1KiB` is `1024B`, `1bit` is `0.125B`, `3rpm` is `18°/s` and `1L` is `0.001m³`; `µ` is also written as U+03BC or `u`.

### Case description

```yaml
gesBlock: case
id: exact-factor-spellings
sources:
  - name: exact-factor-spellings.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Data(kB: 1kB, megabyte: 1MB, gigabyte: 1GB, terabyte: 1TB, kibibyte: 1KiB, mebibyte: 1MiB, gibibyte: 1GiB, tebibyte: 1TiB, halfKiB: 1.5KiB, bit: 1bit, bits: 8bit)
  emit Rates(kB: 2kB/s, megabyte: 1MB/s, gigabyte: 1GB/s, kibibyte: 1KiB/s, mebibyte: 1MiB/s, gibibyte: 1GiB/s, bit: 8bit/s, kbit: 1kbit/s, megabit: 1Mbit/s, gigabit: 1Gbit/s)
  emit Small(micro: 1µs, microGreek: 1μs, microAscii: 1us, nano: 1ns, micrometer: 1µm, micrometerAscii: 1um, rpm: 3rpm, megahertz: 2MHz, gigahertz: 1GHz, liter: 1L, milliliter: 1mL, cubicCm: 1cm³, cubicCmAscii: 1cm^3, mV: 5mV, mA: 5mA)
  emit Mechanical(kNs: 2kN·s, kNsAscii: 2kN*s, kNsShort: 2kNs, kNPerM: 2kN/m, newtonPerMm: 2N/mm, kNsPerM: 2kN·s/m, kNsPerMShort: 2kNs/m, litersPerS: 2L/s, mLs: 2mL/s, dBkm: 3dB/km)
  emit Electric(mF: 2mF, uF: 100µF, uFAscii: 100uF, nF: 4nF, pF: 22pF, klx: 2klx, klm: 2klm, mT: 5mT, uT: 50µT, uTAscii: 50uT, nT: 7nT, kJm: 2kJ/m², megaJoulePerM: 1MJ/m^2, joulePerCm: 2J/cm², joulePerCmAscii: 2J/cm^2, mH: 10mH, uH: 3µH, uHAscii: 3uH, mSv: 2mSv, uSv: 5µSv, uSvAscii: 5uSv)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Data
        args:
          - name: kB
            value: { type: ":Quantity.int64", value: "1000", unit: ":byte" }
          - name: megabyte
            value: { type: ":Quantity.int64", value: "1000000", unit: ":byte" }
          - name: gigabyte
            value: { type: ":Quantity.int64", value: "1000000000", unit: ":byte" }
          - name: terabyte
            value: { type: ":Quantity.int64", value: "1000000000000", unit: ":byte" }
          - name: kibibyte
            value: { type: ":Quantity.int64", value: "1024", unit: ":byte" }
          - name: mebibyte
            value: { type: ":Quantity.int64", value: "1048576", unit: ":byte" }
          - name: gibibyte
            value: { type: ":Quantity.int64", value: "1073741824", unit: ":byte" }
          - name: tebibyte
            value: { type: ":Quantity.int64", value: "1099511627776", unit: ":byte" }
          - name: halfKiB
            value: { type: ":Quantity.int64", value: "1536", unit: ":byte" }
          - name: bit
            value: { type: ":Quantity.binary64", value: "0.125", unit: ":byte" }
          - name: bits
            value: { type: ":Quantity.int64", value: "1", unit: ":byte" }
      - name: Rates
        args:
          - name: kB
            value: { type: ":Quantity.int64", value: "2000", unit: ":bytePerSecond" }
          - name: megabyte
            value: { type: ":Quantity.int64", value: "1000000", unit: ":bytePerSecond" }
          - name: gigabyte
            value: { type: ":Quantity.int64", value: "1000000000", unit: ":bytePerSecond" }
          - name: kibibyte
            value: { type: ":Quantity.int64", value: "1024", unit: ":bytePerSecond" }
          - name: mebibyte
            value: { type: ":Quantity.int64", value: "1048576", unit: ":bytePerSecond" }
          - name: gibibyte
            value: { type: ":Quantity.int64", value: "1073741824", unit: ":bytePerSecond" }
          - name: bit
            value: { type: ":Quantity.int64", value: "1", unit: ":bytePerSecond" }
          - name: kbit
            value: { type: ":Quantity.int64", value: "125", unit: ":bytePerSecond" }
          - name: megabit
            value: { type: ":Quantity.int64", value: "125000", unit: ":bytePerSecond" }
          - name: gigabit
            value: { type: ":Quantity.int64", value: "125000000", unit: ":bytePerSecond" }
      - name: Small
        args:
          - name: micro
            value: { type: ":Quantity.binary64", value: "1e-6", unit: ":second" }
          - name: microGreek
            value: { type: ":Quantity.binary64", value: "1e-6", unit: ":second" }
          - name: microAscii
            value: { type: ":Quantity.binary64", value: "1e-6", unit: ":second" }
          - name: nano
            value: { type: ":Quantity.binary64", value: "1e-9", unit: ":second" }
          - name: micrometer
            value: { type: ":Quantity.binary64", value: "1e-6", unit: ":meter" }
          - name: micrometerAscii
            value: { type: ":Quantity.binary64", value: "1e-6", unit: ":meter" }
          - name: rpm
            value: { type: ":Quantity.int64", value: "18", unit: ":degreePerSecond" }
          - name: megahertz
            value: { type: ":Quantity.int64", value: "2000000", unit: ":hertz" }
          - name: gigahertz
            value: { type: ":Quantity.int64", value: "1000000000", unit: ":hertz" }
          - name: liter
            value: { type: ":Quantity.binary64", value: "0.001", unit: ":cubicMeter" }
          - name: milliliter
            value: { type: ":Quantity.binary64", value: "1e-6", unit: ":cubicMeter" }
          - name: cubicCm
            value: { type: ":Quantity.binary64", value: "1e-6", unit: ":cubicMeter" }
          - name: cubicCmAscii
            value: { type: ":Quantity.binary64", value: "1e-6", unit: ":cubicMeter" }
          - name: mV
            value: { type: ":Quantity.binary64", value: "0.005", unit: ":volt" }
          - name: mA
            value: { type: ":Quantity.binary64", value: "0.005", unit: ":ampere" }
      - name: Mechanical
        args:
          - name: kNs
            value: { type: ":Quantity.int64", value: "2000", unit: ":newtonSecond" }
          - name: kNsAscii
            value: { type: ":Quantity.int64", value: "2000", unit: ":newtonSecond" }
          - name: kNsShort
            value: { type: ":Quantity.int64", value: "2000", unit: ":newtonSecond" }
          - name: kNPerM
            value: { type: ":Quantity.int64", value: "2000", unit: ":newtonPerMeter" }
          - name: newtonPerMm
            value: { type: ":Quantity.int64", value: "2000", unit: ":newtonPerMeter" }
          - name: kNsPerM
            value: { type: ":Quantity.int64", value: "2000", unit: ":newtonSecondPerMeter" }
          - name: kNsPerMShort
            value: { type: ":Quantity.int64", value: "2000", unit: ":newtonSecondPerMeter" }
          - name: litersPerS
            value: { type: ":Quantity.binary64", value: "0.002", unit: ":cubicMeterPerSecond" }
          - name: mLs
            value: { type: ":Quantity.binary64", value: "2e-6", unit: ":cubicMeterPerSecond" }
          - name: dBkm
            value: { type: ":Quantity.binary64", value: "0.003", unit: ":decibelPerMeter" }
      - name: Electric
        args:
          - name: mF
            value: { type: ":Quantity.binary64", value: "0.002", unit: ":farad" }
          - name: uF
            value: { type: ":Quantity.binary64", value: "0.0001", unit: ":farad" }
          - name: uFAscii
            value: { type: ":Quantity.binary64", value: "0.0001", unit: ":farad" }
          - name: nF
            value: { type: ":Quantity.binary64", value: "4e-9", unit: ":farad" }
          - name: pF
            value: { type: ":Quantity.binary64", value: "2.2e-11", unit: ":farad" }
          - name: klx
            value: { type: ":Quantity.int64", value: "2000", unit: ":lux" }
          - name: klm
            value: { type: ":Quantity.int64", value: "2000", unit: ":lumen" }
          - name: mT
            value: { type: ":Quantity.binary64", value: "0.005", unit: ":tesla" }
          - name: uT
            value: { type: ":Quantity.binary64", value: "5e-5", unit: ":tesla" }
          - name: uTAscii
            value: { type: ":Quantity.binary64", value: "5e-5", unit: ":tesla" }
          - name: nT
            value: { type: ":Quantity.binary64", value: "7e-9", unit: ":tesla" }
          - name: kJm
            value: { type: ":Quantity.int64", value: "2000", unit: ":joulePerSquareMeter" }
          - name: megaJoulePerM
            value: { type: ":Quantity.int64", value: "1000000", unit: ":joulePerSquareMeter" }
          - name: joulePerCm
            value: { type: ":Quantity.int64", value: "20000", unit: ":joulePerSquareMeter" }
          - name: joulePerCmAscii
            value: { type: ":Quantity.int64", value: "20000", unit: ":joulePerSquareMeter" }
          - name: mH
            value: { type: ":Quantity.binary64", value: "0.01", unit: ":henry" }
          - name: uH
            value: { type: ":Quantity.binary64", value: "3e-6", unit: ":henry" }
          - name: uHAscii
            value: { type: ":Quantity.binary64", value: "3e-6", unit: ":henry" }
          - name: mSv
            value: { type: ":Quantity.binary64", value: "0.002", unit: ":sievert" }
          - name: uSv
            value: { type: ":Quantity.binary64", value: "5e-6", unit: ":sievert" }
          - name: uSvAscii
            value: { type: ":Quantity.binary64", value: "5e-6", unit: ":sievert" }
```

---

## Test: the new derivations match for folded and runtime operands

> **Since: Unreleased**

Data rates, impulse, spring stiffness, damping, volume flow, area density, attenuation, capacitance, illuminance, energy per area and thermal conductivity follow the derivation table, identically for constant-folded literals and runtime arguments.

### Case description

```yaml
gesBlock: case
id: new-unit-derivations
sources:
  - name: new-unit-derivations.ges
    program: main
```

### Source code under test

```ges
module main
on Derive(bytes, rate, s, force, kg, speed, impulse, stiffness, m, damping, flow, volume, area, areaDensity, mass, attenuation, farad, volt, charge, lux, lumen, fluence, energy, conductivity, conductance) {
  emit Runtime(rate: bytes / s, bytes: rate * s, bytesSwapped: s * rate, time: bytes / rate, impulse: force * s, impulseSwapped: s * force, momentum: kg * speed, momentumSwapped: speed * kg, speed: impulse / kg, force: impulse / s, spring: stiffness * m, springSwapped: m * stiffness, stiffness: force / m, damper: damping * speed, damperSwapped: speed * damping, volume: flow * s, volumeSwapped: s * flow, flow: volume / s, mass: areaDensity * area, massSwapped: area * areaDensity, areaDensity: mass / area, level: attenuation * m, levelSwapped: m * attenuation, charge: farad * volt, chargeSwapped: volt * farad, capacitance: charge / volt, lux: lumen / area, lumen: lux * area, lumenSwapped: area * lux, fluence: energy / area, energy: fluence * area, energySwapped: area * fluence, conductance: conductivity * m, conductanceSwapped: m * conductivity, conductivity: conductance / m, length: conductance / conductivity)
  emit Folded(rate: 8B / 2s, bytes: 4B/s * 2s, bytesSwapped: 2s * 4B/s, time: 8B / 4B/s, impulse: 6N * 2s, impulseSwapped: 2s * 6N, momentum: 3kg * 2m/s, momentumSwapped: 2m/s * 3kg, speed: 12N·s / 3kg, force: 12N·s / 2s, spring: 5N/m * 2m, springSwapped: 2m * 5N/m, stiffness: 6N / 2m, damper: 3N·s/m * 2m/s, damperSwapped: 2m/s * 3N·s/m, volume: 3m³/s * 2s, volumeSwapped: 2s * 3m³/s, flow: 6m³ / 2s, mass: 4kg/m² * 2m², massSwapped: 2m² * 4kg/m², areaDensity: 8kg / 2m², level: 3dB/m * 2m, levelSwapped: 2m * 3dB/m, charge: 2F * 3V, chargeSwapped: 3V * 2F, capacitance: 6C / 3V, lux: 10lm / 2m², lumen: 5lx * 2m², lumenSwapped: 2m² * 5lx, fluence: 14J / 2m², energy: 7J/m² * 2m², energySwapped: 2m² * 7J/m², conductance: 3W/(m·K) * 2m, conductanceSwapped: 2m * 3W/(m·K), conductivity: 6W/K / 2m, length: 6W/K / 3W/(m·K))
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| derive | Derive | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  derive:
    input:
      args:
        - name: bytes
          value: { type: ":Quantity.int64", value: "8", unit: ":byte" }
        - name: rate
          value: { type: ":Quantity.int64", value: "4", unit: ":bytePerSecond" }
        - name: s
          value: { type: ":Quantity.int64", value: "2", unit: ":second" }
        - name: force
          value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
        - name: kg
          value: { type: ":Quantity.int64", value: "3", unit: ":kilogram" }
        - name: speed
          value: { type: ":Quantity.int64", value: "2", unit: ":meterPerSecond" }
        - name: impulse
          value: { type: ":Quantity.int64", value: "12", unit: ":newtonSecond" }
        - name: stiffness
          value: { type: ":Quantity.int64", value: "5", unit: ":newtonPerMeter" }
        - name: m
          value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
        - name: damping
          value: { type: ":Quantity.int64", value: "3", unit: ":newtonSecondPerMeter" }
        - name: flow
          value: { type: ":Quantity.int64", value: "3", unit: ":cubicMeterPerSecond" }
        - name: volume
          value: { type: ":Quantity.int64", value: "6", unit: ":cubicMeter" }
        - name: area
          value: { type: ":Quantity.int64", value: "2", unit: ":squareMeter" }
        - name: areaDensity
          value: { type: ":Quantity.int64", value: "4", unit: ":kilogramPerSquareMeter" }
        - name: mass
          value: { type: ":Quantity.int64", value: "8", unit: ":kilogram" }
        - name: attenuation
          value: { type: ":Quantity.int64", value: "3", unit: ":decibelPerMeter" }
        - name: farad
          value: { type: ":Quantity.int64", value: "2", unit: ":farad" }
        - name: volt
          value: { type: ":Quantity.int64", value: "3", unit: ":volt" }
        - name: charge
          value: { type: ":Quantity.int64", value: "6", unit: ":coulomb" }
        - name: lux
          value: { type: ":Quantity.int64", value: "5", unit: ":lux" }
        - name: lumen
          value: { type: ":Quantity.int64", value: "10", unit: ":lumen" }
        - name: fluence
          value: { type: ":Quantity.int64", value: "7", unit: ":joulePerSquareMeter" }
        - name: energy
          value: { type: ":Quantity.int64", value: "14", unit: ":joule" }
        - name: conductivity
          value: { type: ":Quantity.int64", value: "3", unit: ":wattPerMeterKelvin" }
        - name: conductance
          value: { type: ":Quantity.int64", value: "6", unit: ":wattPerKelvin" }
    local:
      - name: Runtime
        args:
          - name: rate
            value: { type: ":Quantity.int64", value: "4", unit: ":bytePerSecond" }
          - name: bytes
            value: { type: ":Quantity.int64", value: "8", unit: ":byte" }
          - name: bytesSwapped
            value: { type: ":Quantity.int64", value: "8", unit: ":byte" }
          - name: time
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: impulse
            value: { type: ":Quantity.int64", value: "12", unit: ":newtonSecond" }
          - name: impulseSwapped
            value: { type: ":Quantity.int64", value: "12", unit: ":newtonSecond" }
          - name: momentum
            value: { type: ":Quantity.int64", value: "6", unit: ":newtonSecond" }
          - name: momentumSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":newtonSecond" }
          - name: speed
            value: { type: ":Quantity.int64", value: "4", unit: ":meterPerSecond" }
          - name: force
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: spring
            value: { type: ":Quantity.int64", value: "10", unit: ":newton" }
          - name: springSwapped
            value: { type: ":Quantity.int64", value: "10", unit: ":newton" }
          - name: stiffness
            value: { type: ":Quantity.int64", value: "3", unit: ":newtonPerMeter" }
          - name: damper
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: damperSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: volume
            value: { type: ":Quantity.int64", value: "6", unit: ":cubicMeter" }
          - name: volumeSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":cubicMeter" }
          - name: flow
            value: { type: ":Quantity.int64", value: "3", unit: ":cubicMeterPerSecond" }
          - name: mass
            value: { type: ":Quantity.int64", value: "8", unit: ":kilogram" }
          - name: massSwapped
            value: { type: ":Quantity.int64", value: "8", unit: ":kilogram" }
          - name: areaDensity
            value: { type: ":Quantity.int64", value: "4", unit: ":kilogramPerSquareMeter" }
          - name: level
            value: { type: ":Quantity.int64", value: "6", unit: ":decibel" }
          - name: levelSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":decibel" }
          - name: charge
            value: { type: ":Quantity.int64", value: "6", unit: ":coulomb" }
          - name: chargeSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":coulomb" }
          - name: capacitance
            value: { type: ":Quantity.int64", value: "2", unit: ":farad" }
          - name: lux
            value: { type: ":Quantity.int64", value: "5", unit: ":lux" }
          - name: lumen
            value: { type: ":Quantity.int64", value: "10", unit: ":lumen" }
          - name: lumenSwapped
            value: { type: ":Quantity.int64", value: "10", unit: ":lumen" }
          - name: fluence
            value: { type: ":Quantity.int64", value: "7", unit: ":joulePerSquareMeter" }
          - name: energy
            value: { type: ":Quantity.int64", value: "14", unit: ":joule" }
          - name: energySwapped
            value: { type: ":Quantity.int64", value: "14", unit: ":joule" }
          - name: conductance
            value: { type: ":Quantity.int64", value: "6", unit: ":wattPerKelvin" }
          - name: conductanceSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":wattPerKelvin" }
          - name: conductivity
            value: { type: ":Quantity.int64", value: "3", unit: ":wattPerMeterKelvin" }
          - name: length
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
      - name: Folded
        args:
          - name: rate
            value: { type: ":Quantity.int64", value: "4", unit: ":bytePerSecond" }
          - name: bytes
            value: { type: ":Quantity.int64", value: "8", unit: ":byte" }
          - name: bytesSwapped
            value: { type: ":Quantity.int64", value: "8", unit: ":byte" }
          - name: time
            value: { type: ":Quantity.int64", value: "2", unit: ":second" }
          - name: impulse
            value: { type: ":Quantity.int64", value: "12", unit: ":newtonSecond" }
          - name: impulseSwapped
            value: { type: ":Quantity.int64", value: "12", unit: ":newtonSecond" }
          - name: momentum
            value: { type: ":Quantity.int64", value: "6", unit: ":newtonSecond" }
          - name: momentumSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":newtonSecond" }
          - name: speed
            value: { type: ":Quantity.int64", value: "4", unit: ":meterPerSecond" }
          - name: force
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: spring
            value: { type: ":Quantity.int64", value: "10", unit: ":newton" }
          - name: springSwapped
            value: { type: ":Quantity.int64", value: "10", unit: ":newton" }
          - name: stiffness
            value: { type: ":Quantity.int64", value: "3", unit: ":newtonPerMeter" }
          - name: damper
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: damperSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":newton" }
          - name: volume
            value: { type: ":Quantity.int64", value: "6", unit: ":cubicMeter" }
          - name: volumeSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":cubicMeter" }
          - name: flow
            value: { type: ":Quantity.int64", value: "3", unit: ":cubicMeterPerSecond" }
          - name: mass
            value: { type: ":Quantity.int64", value: "8", unit: ":kilogram" }
          - name: massSwapped
            value: { type: ":Quantity.int64", value: "8", unit: ":kilogram" }
          - name: areaDensity
            value: { type: ":Quantity.int64", value: "4", unit: ":kilogramPerSquareMeter" }
          - name: level
            value: { type: ":Quantity.int64", value: "6", unit: ":decibel" }
          - name: levelSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":decibel" }
          - name: charge
            value: { type: ":Quantity.int64", value: "6", unit: ":coulomb" }
          - name: chargeSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":coulomb" }
          - name: capacitance
            value: { type: ":Quantity.int64", value: "2", unit: ":farad" }
          - name: lux
            value: { type: ":Quantity.int64", value: "5", unit: ":lux" }
          - name: lumen
            value: { type: ":Quantity.int64", value: "10", unit: ":lumen" }
          - name: lumenSwapped
            value: { type: ":Quantity.int64", value: "10", unit: ":lumen" }
          - name: fluence
            value: { type: ":Quantity.int64", value: "7", unit: ":joulePerSquareMeter" }
          - name: energy
            value: { type: ":Quantity.int64", value: "14", unit: ":joule" }
          - name: energySwapped
            value: { type: ":Quantity.int64", value: "14", unit: ":joule" }
          - name: conductance
            value: { type: ":Quantity.int64", value: "6", unit: ":wattPerKelvin" }
          - name: conductanceSwapped
            value: { type: ":Quantity.int64", value: "6", unit: ":wattPerKelvin" }
          - name: conductivity
            value: { type: ":Quantity.int64", value: "3", unit: ":wattPerMeterKelvin" }
          - name: length
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
```

---

## Test: the new units derive nothing beyond their table

> **Since: Unreleased**

A tesla, henry, sievert, em or display point has no derivation, the new quotients exist only as listed, and different units never add; the same-unit rules, scaling and percentages still apply.

### Case description

```yaml
gesBlock: case
id: new-unit-non-derivations
sources:
  - name: new-unit-non-derivations.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Rejected(teslaArea: 2T * 3m², henryCurrent: 2H * 3A, sievertMass: 2Sv * 3kg, sievertEnergy: 6J / 2kg, emPoint: 2em * 3dp, emOverPoint: 6em / 2dp, pointMeter: 2dp * 3m, emPlusPoint: 2em + 1dp, impulseOverForce: 12N·s / 6N, forceOverStiffness: 6N / 3N/m, volumeOverFlow: 6m³ / 3m³/s, energyOverFluence: 14J / 7J/m², torqueVsStiffness: 2N/m * 3m², stiffnessVsFluence: 2N/m + 3J/m², byteTimesHertz: 2B * 3Hz)
  emit Kept(emSum: 2em + 1em, pointRatio: 4dp / 2dp, teslaScaled: 2T * 3, sievertSum: 1mSv + 2mSv, henryHalf: 6H / 2, attenuationPercent: 2dB/m * 50%, bytesPercent: 200B + 50%)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Rejected
        args:
          - name: teslaArea
            value: { type: ":Nothing" }
          - name: henryCurrent
            value: { type: ":Nothing" }
          - name: sievertMass
            value: { type: ":Nothing" }
          - name: sievertEnergy
            value: { type: ":Quantity.int64", value: "3", unit: ":joulePerKilogram" }
          - name: emPoint
            value: { type: ":Nothing" }
          - name: emOverPoint
            value: { type: ":Nothing" }
          - name: pointMeter
            value: { type: ":Nothing" }
          - name: emPlusPoint
            value: { type: ":Nothing" }
          - name: impulseOverForce
            value: { type: ":Nothing" }
          - name: forceOverStiffness
            value: { type: ":Nothing" }
          - name: volumeOverFlow
            value: { type: ":Nothing" }
          - name: energyOverFluence
            value: { type: ":Nothing" }
          - name: torqueVsStiffness
            value: { type: ":Nothing" }
          - name: stiffnessVsFluence
            value: { type: ":Nothing" }
          - name: byteTimesHertz
            value: { type: ":Nothing" }
      - name: Kept
        args:
          - name: emSum
            value: { type: ":Quantity.int64", value: "3", unit: ":em" }
          - name: pointRatio
            value: { type: ":Number.int64", value: "2" }
          - name: teslaScaled
            value: { type: ":Quantity.int64", value: "6", unit: ":tesla" }
          - name: sievertSum
            value: { type: ":Quantity.binary64", value: "0.003", unit: ":sievert" }
          - name: henryHalf
            value: { type: ":Quantity.int64", value: "3", unit: ":henry" }
          - name: attenuationPercent
            value: { type: ":Quantity.int64", value: "1", unit: ":decibelPerMeter" }
          - name: bytesPercent
            value: { type: ":Quantity.int64", value: "300", unit: ":byte" }
```

---

## Test: an `e` after the digits starts an exponent only before digits, and spellings are case-sensitive

> **Since: Unreleased**

`2em` is two em, `1e2em` is `100em` and `2e3` is `2000`; `5dB` is a level and `5B` bytes, `2T` tesla and `2t` tonnes; a hexadecimal literal never takes a unit, so `0x1B` is 27; the ambiguous `5KB` stays Text for `parse`.

### Case description

```yaml
gesBlock: case
id: exponent-and-case
sources:
  - name: exponent-and-case.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Read(em: 2em, parsedEm: parse '2em', exponentEm: parse '1e2em', exponent: parse '2e3', upperExponent: parse '2E3', negativeExponentEm: parse '5e-1em', spaced: '2 em' as :Number, decibel: parse '5dB', byte: parse '5B', tesla: parse '2T', tonne: parse '2t', hex: 0x1B, parsedHex: parse '0x1B', point: parse '2dp', kibibyte: '1.5KiB' as :Number, greekMicro: '3μF' as :Number, dotOperator: '2N⋅s/m' as :Number, ambiguous: parse '5KB', ambiguousStrict: parse strict '5KB')
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Read
        args:
          - name: em
            value: { type: ":Quantity.int64", value: "2", unit: ":em" }
          - name: parsedEm
            value: { type: ":Quantity.int64", value: "2", unit: ":em" }
          - name: exponentEm
            value: { type: ":Quantity.int64", value: "100", unit: ":em" }
          - name: exponent
            value: { type: ":Number.int64", value: "2000" }
          - name: upperExponent
            value: { type: ":Number.int64", value: "2000" }
          - name: negativeExponentEm
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":em" }
          - name: spaced
            value: { type: ":Nothing" }
          - name: decibel
            value: { type: ":Quantity.int64", value: "5", unit: ":decibel" }
          - name: byte
            value: { type: ":Quantity.int64", value: "5", unit: ":byte" }
          - name: tesla
            value: { type: ":Quantity.int64", value: "2", unit: ":tesla" }
          - name: tonne
            value: { type: ":Quantity.int64", value: "2000", unit: ":kilogram" }
          - name: hex
            value: { type: ":Number.int64", value: "27" }
          - name: parsedHex
            value: { type: ":Number.int64", value: "27" }
          - name: point
            value: { type: ":Quantity.int64", value: "2", unit: ":displayPoint" }
          - name: kibibyte
            value: { type: ":Quantity.int64", value: "1536", unit: ":byte" }
          - name: greekMicro
            value: { type: ":Quantity.binary64", value: "3e-6", unit: ":farad" }
          - name: dotOperator
            value: { type: ":Quantity.int64", value: "2", unit: ":newtonSecondPerMeter" }
          - name: ambiguous
            value: { type: ":Text", value: "5KB" }
          - name: ambiguousStrict
            value: { type: ":Nothing" }
```

---

## Test: the new units are quantity types and format with their base symbol

> **Since: Unreleased**

`:Quantity(...)` accepts every new symbol and ASCII spelling, a check matches the exact unit, and `as :Text` writes the canonical base symbol, also for prefixed literals.

### Case description

```yaml
gesBlock: case
id: new-unit-types-and-text
sources:
  - name: new-unit-types-and-text.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Cast(byte: 5 as :Quantity(B), rate: 5 as :Quantity(B/s), point: 5 as :Quantity(dp), em: 5 as :Quantity(em), impulse: 5 as :Quantity(N·s), impulseAscii: 5 as :Quantity(N*s), impulseShort: 5 as :Quantity(Ns), stiffness: 5 as :Quantity(N/m), damping: 5 as :Quantity(N·s/m), dampingShort: 5 as :Quantity(Ns/m), flow: 5 as :Quantity(m³/s), flowAscii: 5 as :Quantity(m^3/s), areaDensity: 5 as :Quantity(kg/m²), areaDensityAscii: 5 as :Quantity(kg/m^2), attenuation: 5 as :Quantity(dB/m), farad: 5 as :Quantity(F), lux: 5 as :Quantity(lx), lumen: 5 as :Quantity(lm), tesla: 5 as :Quantity(T), conductivity: 5 as :Quantity(W/(m·K)), conductivityAscii: 5 as :Quantity(W/(m*K)), fluence: 5 as :Quantity(J/m²), fluenceAscii: 5 as :Quantity(J/m^2), henry: 5 as :Quantity(H), sievert: 5 as :Quantity(Sv))
  emit Check(byte: 5B is :Quantity(B), decibel: 5B is :Quantity(dB), em: 2em is :Quantity(em), point: 2em is :Quantity(dp), tesla: 2T is :Quantity(T), tonne: 2t is :Quantity(T))
  emit Formatted(byte: 5B as :Text, rate: 8B/s as :Text, point: 12dp as :Text, em: 2em as :Text, impulse: 3N·s as :Text, stiffness: 200N/m as :Text, damping: 15N·s/m as :Text, flow: 2m³/s as :Text, areaDensity: 40kg/m² as :Text, attenuation: 3dB/m as :Text, farad: 2F as :Text, lux: 500lx as :Text, lumen: 800lm as :Text, tesla: 2T as :Text, conductivity: 1W/(m·K) as :Text, fluence: 4J/m² as :Text, henry: 3H as :Text, sievert: 2Sv as :Text, kibibyte: 1KiB as :Text, gigabit: 1Gbit/s as :Text, rpm: 3rpm as :Text, liter: 250L as :Text, ascii: 3Ns/m as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Cast
        args:
          - name: byte
            value: { type: ":Quantity.int64", value: "5", unit: ":byte" }
          - name: rate
            value: { type: ":Quantity.int64", value: "5", unit: ":bytePerSecond" }
          - name: point
            value: { type: ":Quantity.int64", value: "5", unit: ":displayPoint" }
          - name: em
            value: { type: ":Quantity.int64", value: "5", unit: ":em" }
          - name: impulse
            value: { type: ":Quantity.int64", value: "5", unit: ":newtonSecond" }
          - name: impulseAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":newtonSecond" }
          - name: impulseShort
            value: { type: ":Quantity.int64", value: "5", unit: ":newtonSecond" }
          - name: stiffness
            value: { type: ":Quantity.int64", value: "5", unit: ":newtonPerMeter" }
          - name: damping
            value: { type: ":Quantity.int64", value: "5", unit: ":newtonSecondPerMeter" }
          - name: dampingShort
            value: { type: ":Quantity.int64", value: "5", unit: ":newtonSecondPerMeter" }
          - name: flow
            value: { type: ":Quantity.int64", value: "5", unit: ":cubicMeterPerSecond" }
          - name: flowAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":cubicMeterPerSecond" }
          - name: areaDensity
            value: { type: ":Quantity.int64", value: "5", unit: ":kilogramPerSquareMeter" }
          - name: areaDensityAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":kilogramPerSquareMeter" }
          - name: attenuation
            value: { type: ":Quantity.int64", value: "5", unit: ":decibelPerMeter" }
          - name: farad
            value: { type: ":Quantity.int64", value: "5", unit: ":farad" }
          - name: lux
            value: { type: ":Quantity.int64", value: "5", unit: ":lux" }
          - name: lumen
            value: { type: ":Quantity.int64", value: "5", unit: ":lumen" }
          - name: tesla
            value: { type: ":Quantity.int64", value: "5", unit: ":tesla" }
          - name: conductivity
            value: { type: ":Quantity.int64", value: "5", unit: ":wattPerMeterKelvin" }
          - name: conductivityAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":wattPerMeterKelvin" }
          - name: fluence
            value: { type: ":Quantity.int64", value: "5", unit: ":joulePerSquareMeter" }
          - name: fluenceAscii
            value: { type: ":Quantity.int64", value: "5", unit: ":joulePerSquareMeter" }
          - name: henry
            value: { type: ":Quantity.int64", value: "5", unit: ":henry" }
          - name: sievert
            value: { type: ":Quantity.int64", value: "5", unit: ":sievert" }
      - name: Check
        args:
          - name: byte
            value: { type: ":Boolean", value: true }
          - name: decibel
            value: { type: ":Boolean", value: false }
          - name: em
            value: { type: ":Boolean", value: true }
          - name: point
            value: { type: ":Boolean", value: false }
          - name: tesla
            value: { type: ":Boolean", value: true }
          - name: tonne
            value: { type: ":Boolean", value: false }
      - name: Formatted
        args:
          - name: byte
            value: { type: ":Text", value: "5B" }
          - name: rate
            value: { type: ":Text", value: "8B/s" }
          - name: point
            value: { type: ":Text", value: "12dp" }
          - name: em
            value: { type: ":Text", value: "2em" }
          - name: impulse
            value: { type: ":Text", value: "3N·s" }
          - name: stiffness
            value: { type: ":Text", value: "200N/m" }
          - name: damping
            value: { type: ":Text", value: "15N·s/m" }
          - name: flow
            value: { type: ":Text", value: "2m³/s" }
          - name: areaDensity
            value: { type: ":Text", value: "40kg/m²" }
          - name: attenuation
            value: { type: ":Text", value: "3dB/m" }
          - name: farad
            value: { type: ":Text", value: "2F" }
          - name: lux
            value: { type: ":Text", value: "500lx" }
          - name: lumen
            value: { type: ":Text", value: "800lm" }
          - name: tesla
            value: { type: ":Text", value: "2T" }
          - name: conductivity
            value: { type: ":Text", value: "1W/(m·K)" }
          - name: fluence
            value: { type: ":Text", value: "4J/m²" }
          - name: henry
            value: { type: ":Text", value: "3H" }
          - name: sievert
            value: { type: ":Text", value: "2Sv" }
          - name: kibibyte
            value: { type: ":Text", value: "1024B" }
          - name: gigabit
            value: { type: ":Text", value: "125000000B/s" }
          - name: rpm
            value: { type: ":Text", value: "18°/s" }
          - name: liter
            value: { type: ":Text", value: "0.25m³" }
          - name: ascii
            value: { type: ":Text", value: "3N·s/m" }
```

---

## Test: `KB` after a number is ambiguous

> **Since: Unreleased**

`KB` could mean `kB` or `KiB`, so it is no unit: directly after a number it is `parse.ambiguousUnit` with the spelling as its symbol, not an implicit product.

### Case description

```yaml
gesBlock: case
id: ambiguous-kilobyte
kind: compileError
sources:
  - name: ambiguous-kilobyte.ges
    program: main
```

### Source code under test

```ges
module main
on Start { let size be 5KB }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.ambiguousUnit
  symbol: "KB"
  line: 2
  column: 24
```

---

## Test: `kb/s` after a number is ambiguous

> **Since: Unreleased**

The rate spellings `KB/s`, `Kb/s` and `kb/s` are ambiguous like `KB`, and a lowercase `kb` is no implicit product with a binding `kb`.

### Case description

```yaml
gesBlock: case
id: ambiguous-kilobyte-rate
kind: compileError
sources:
  - name: ambiguous-kilobyte-rate.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  let kb be 2
  let rate be 3kb/s
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.ambiguousUnit
  symbol: "kb/s"
  line: 4
  column: 15
```

---

## Test: `KiB` is not a quantity type name

> **Since: Unreleased**

Binary prefixes are literal sugar like every prefix, so the type names the base unit `B`.

### Case description

```yaml
gesBlock: case
id: kibibyte-not-a-type
kind: compileError
sources:
  - name: kibibyte-not-a-type.ges
    program: main
```

### Source code under test

```ges
module main
on Start { let value be 5 as :Quantity(KiB) }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: compile, code: compile.unsupportedConstruct }
```

---


## Test: the character unit `ch` reads, converts and formats as its own unit

> **Since: Unreleased**

`ch` is the character unit (UnitId 49): `40ch` is a literal of it, `parse` reads it also after an exponent, `:Quantity(ch)` is its type and `as :Text` writes `ch`; the spelling is case-sensitive and written directly after the number, and `ch` alone stays an ordinary name.

### Case description

```yaml
gesBlock: case
id: character-unit
sources:
  - name: character-unit.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  let ch be 3
  emit Read(width: 40ch, half: 2.5ch, negative: -2ch, parsed: parse '3ch', exponent: parse '1e2ch', negativeExponent: parse '5e-1ch', spaced: '2 ch' as :Number, upper: parse '2CH', upperStrict: parse strict '2CH', name: ch)
  emit Types(cast: 5 as :Quantity(ch), check: 2ch is :Quantity(ch), notEm: 2ch is :Quantity(em), notPoint: 2ch is :Quantity(dp), text: 40ch as :Text, fraction: 2.5ch as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Read
        args:
          - name: width
            value: { type: ":Quantity.int64", value: "40", unit: ":character" }
          - name: half
            value: { type: ":Quantity.binary64", value: "2.5", unit: ":character" }
          - name: negative
            value: { type: ":Quantity.int64", value: "-2", unit: ":character" }
          - name: parsed
            value: { type: ":Quantity.int64", value: "3", unit: ":character" }
          - name: exponent
            value: { type: ":Quantity.int64", value: "100", unit: ":character" }
          - name: negativeExponent
            value: { type: ":Quantity.binary64", value: "0.5", unit: ":character" }
          - name: spaced
            value: { type: ":Nothing" }
          - name: upper
            value: { type: ":Text", value: "2CH" }
          - name: upperStrict
            value: { type: ":Nothing" }
          - name: name
            value: { type: ":Number.int64", value: "3" }
      - name: Types
        args:
          - name: cast
            value: { type: ":Quantity.int64", value: "5", unit: ":character" }
          - name: check
            value: { type: ":Boolean", value: true }
          - name: notEm
            value: { type: ":Boolean", value: false }
          - name: notPoint
            value: { type: ":Boolean", value: false }
          - name: text
            value: { type: ":Text", value: "40ch" }
          - name: fraction
            value: { type: ":Text", value: "2.5ch" }
```

---

## Test: the character unit derives nothing

> **Since: Unreleased**

Like the em and the display point, the character converts into no other unit and has no derivations: products and quotients with another unit and sums of different units are `nothing`, while the same-unit rules, scaling by a unitless number and percentages apply.

### Case description

```yaml
gesBlock: case
id: character-unit-non-derivations
sources:
  - name: character-unit-non-derivations.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Rejected(charEm: 2ch * 3em, charOverEm: 6ch / 2em, charPlusEm: 2ch + 1em, charPlusPoint: 2ch + 1dp, charMeter: 2ch * 3m, charOverSecond: 6ch / 2s, charSquared: 2ch * 3ch)
  emit Kept(sum: 2ch + 1ch, difference: 5ch - 2ch, ratio: 4ch / 2ch, scaled: 2ch * 3, divided: 6ch / 4, percent: 200ch * 50%, offset: 200ch + 50%, larger: 3ch > 2ch)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Rejected
        args:
          - name: charEm
            value: { type: ":Nothing" }
          - name: charOverEm
            value: { type: ":Nothing" }
          - name: charPlusEm
            value: { type: ":Nothing" }
          - name: charPlusPoint
            value: { type: ":Nothing" }
          - name: charMeter
            value: { type: ":Nothing" }
          - name: charOverSecond
            value: { type: ":Nothing" }
          - name: charSquared
            value: { type: ":Nothing" }
      - name: Kept
        args:
          - name: sum
            value: { type: ":Quantity.int64", value: "3", unit: ":character" }
          - name: difference
            value: { type: ":Quantity.int64", value: "3", unit: ":character" }
          - name: ratio
            value: { type: ":Number.int64", value: "2" }
          - name: scaled
            value: { type: ":Quantity.int64", value: "6", unit: ":character" }
          - name: divided
            value: { type: ":Quantity.binary64", value: "1.5", unit: ":character" }
          - name: percent
            value: { type: ":Quantity.int64", value: "100", unit: ":character" }
          - name: offset
            value: { type: ":Quantity.int64", value: "300", unit: ":character" }
          - name: larger
            value: { type: ":Boolean", value: true }
```

---

## Test: `CH` after a number is no unit

> **Since: Unreleased**

Unit spellings are case-sensitive, so `5CH` is the number `5` followed by the message name `CH`, a syntax error in an argument list.

### Case description

```yaml
gesBlock: case
id: character-unit-upper-case
kind: compileError
sources:
  - name: character-unit-upper-case.ges
    program: main
```

### Source code under test

```ges
module main
on Start { emit Done(width: 5CH) }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.syntax }
```

---

## Test: the portable name `character` is not a quantity type name

> **Since: Unreleased**

`:Quantity(...)` takes the symbol `ch`; the portable name `character`, like `displayPoint`, names no quantity type.

### Case description

```yaml
gesBlock: case
id: character-portable-name-not-a-type
kind: compileError
sources:
  - name: character-portable-name-not-a-type.ges
    program: main
```

### Source code under test

```ges
module main
on Start { let value be 5 as :Quantity(character) }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: compile, code: compile.unsupportedConstruct }
```

---

## Test: the meter per watt `m/W` reads, converts and formats as its own unit

> **Since: Unreleased**

`m/W` is the meter per watt (UnitId 50) and `m/kW`, 0.001 m/W, its only prefixed spelling: source and `parse` read both, `:Quantity(m/W)` is the type and `as :Text` writes `m/W`; no other prefix is read.

### Case description

```yaml
gesBlock: case
id: meter-per-watt-unit
sources:
  - name: meter-per-watt-unit.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  let assembled be asm { LoadFloat assembled, 0.05, #meterPerWatt }
  emit Read(symbol: 3m/W, prefixed: 50m/kW, whole: 2000m/kW, negative: -5m/W, parsed: parse '50m/kW', exponent: parse '1e2m/W', converted: '50m/kW' as :Number, spaced: '5 m/W' as :Number)
  emit Unread(kiloPerKilo: parse strict '5km/kW', kilometer: parse strict '5km/W', mega: parse strict '5m/MW', milli: parse strict '5m/mW', hour: parse strict '5m/kWh', lower: parse '5m/w')
  emit Types(cast: 5 as :Quantity(m/W), castSpaced: 5 as :Quantity(m / W), check: 2m/W is :Quantity(m/W), notSpeed: 2m/W is :Quantity(m/s), notMeter: 2m/W is :Quantity(m), text: 3m/W as :Text, prefixedText: 50m/kW as :Text, assembled: assembled)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Read
        args:
          - name: symbol
            value: { type: ":Quantity.int64", value: "3", unit: ":meterPerWatt" }
          - name: prefixed
            value: { type: ":Quantity.binary64", value: "0.05", unit: ":meterPerWatt" }
          - name: whole
            value: { type: ":Quantity.int64", value: "2", unit: ":meterPerWatt" }
          - name: negative
            value: { type: ":Quantity.int64", value: "-5", unit: ":meterPerWatt" }
          - name: parsed
            value: { type: ":Quantity.binary64", value: "0.05", unit: ":meterPerWatt" }
          - name: exponent
            value: { type: ":Quantity.int64", value: "100", unit: ":meterPerWatt" }
          - name: converted
            value: { type: ":Quantity.binary64", value: "0.05", unit: ":meterPerWatt" }
          - name: spaced
            value: { type: ":Nothing" }
      - name: Unread
        args:
          - name: kiloPerKilo
            value: { type: ":Nothing" }
          - name: kilometer
            value: { type: ":Nothing" }
          - name: mega
            value: { type: ":Nothing" }
          - name: milli
            value: { type: ":Nothing" }
          - name: hour
            value: { type: ":Nothing" }
          - name: lower
            value: { type: ":Text", value: "5m/w" }
      - name: Types
        args:
          - name: cast
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerWatt" }
          - name: castSpaced
            value: { type: ":Quantity.int64", value: "5", unit: ":meterPerWatt" }
          - name: check
            value: { type: ":Boolean", value: true }
          - name: notSpeed
            value: { type: ":Boolean", value: false }
          - name: notMeter
            value: { type: ":Boolean", value: false }
          - name: text
            value: { type: ":Text", value: "3m/W" }
          - name: prefixedText
            value: { type: ":Text", value: "0.05m/W" }
          - name: assembled
            value: { type: ":Quantity.binary64", value: "0.05", unit: ":meterPerWatt" }
```

---

## Test: `5m/kW` is one literal, also beside a binding `kW`

> **Since: Unreleased**

Directly attached, `5m/kW` is the literal 0.005 m/W although a binding `kW` is visible. With a space it divides by the binding, and every attached text that no spelling matches up to a boundary, such as `5m/kWh`, `5m/mW`, `5km/kW` or `50m/2kW`, divides as well.

### Case description

```yaml
gesBlock: case
id: meter-per-watt-boundaries
sources:
  - name: meter-per-watt-boundaries.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  let kW be 2
  let kWh be 4
  let mW be 5
  emit Attached(literal: 5m/kW, halved: 5m/kW/2, times: 5m/kW*2kW, speed: 3m/s)
  emit Divided(spaced: 5m / kW, spaceAfter: 5m/ kW, spaceBefore: 5m /kW, grouped: (5m)/kW, kilometers: 5km/kW, milli: 5m/mW, longer: 5m/kWh, quantity: 50m / 2kW, quantityAttached: 50m/2kW)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Attached
        args:
          - name: literal
            value: { type: ":Quantity.binary64", value: "0.005", unit: ":meterPerWatt" }
          - name: halved
            value: { type: ":Quantity.binary64", value: "0.0025", unit: ":meterPerWatt" }
          - name: times
            value: { type: ":Quantity.int64", value: "10", unit: ":meter" }
          - name: speed
            value: { type: ":Quantity.int64", value: "3", unit: ":meterPerSecond" }
      - name: Divided
        args:
          - name: spaced
            value: { type: ":Quantity.binary64", value: "2.5", unit: ":meter" }
          - name: spaceAfter
            value: { type: ":Quantity.binary64", value: "2.5", unit: ":meter" }
          - name: spaceBefore
            value: { type: ":Quantity.binary64", value: "2.5", unit: ":meter" }
          - name: grouped
            value: { type: ":Quantity.binary64", value: "2.5", unit: ":meter" }
          - name: kilometers
            value: { type: ":Quantity.int64", value: "2500", unit: ":meter" }
          - name: milli
            value: { type: ":Quantity.int64", value: "1", unit: ":meter" }
          - name: longer
            value: { type: ":Quantity.binary64", value: "1.25", unit: ":meter" }
          - name: quantity
            value: { type: ":Quantity.binary64", value: "0.025", unit: ":meterPerWatt" }
          - name: quantityAttached
            value: { type: ":Quantity.binary64", value: "0.025", unit: ":meterPerWatt" }
```

---

## Test: the meter per watt derives from meters and watts

> **Since: Unreleased**

A range per power follows three derivations, identically for constant-folded literals and runtime arguments: `m / W`, `m/W × W` in both orders and `m / (m/W)`, also for a vector in place of the meters. A range between two sectors, `power * (full + (focus - full) * share)`, is in meters, in a handler and as a computed field.

### Case description

```yaml
gesBlock: case
id: meter-per-watt-derivations
sources:
  - name: meter-per-watt-derivations.ges
    program: main
```

### Source code under test

```ges
module main
record :Radar as {
  power: :Quantity(W),
  share: :Percentage,
  focus: :Quantity(m/W),
  full: :Quantity(m/W),
  range: :Quantity(m) computed by power * (full + (focus - full) * share)
}
on Derive(power, range, perPower, focus, full, share, reach, ratio) {
  emit Runtime(perPower: range / power, range: perPower * power, rangeSwapped: power * perPower, power: range / perPower, vectorPerPower: reach / power, vector: ratio * power, vectorSwapped: power * ratio, sector: power * (full + (focus - full) * share), computed: :Radar(power: power, share: share, focus: focus, full: full).range)
  emit Folded(perPower: 100m / 2kW, range: 50m/kW * 2kW, rangeSwapped: 2kW * 50m/kW, power: 100m / 50m/kW, powerGrouped: 100m / (50m/kW), vectorPerPower: :Vector(x: 1000m, y: 2000m) / 2kW, vector: :Vector(x: 0.5m/W, y: 1m/W) * 2kW, vectorSwapped: 2kW * :Vector(x: 0.5m/W, y: 1m/W), sector: 2kW * (50m/kW + (100m/kW - 50m/kW) * 25%), equal: 100m / 2kW = 50m/kW, back: 50m/kW * 2kW = 100m)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Derive | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    input:
      args:
        - name: power
          value: { type: ":Quantity.int64", value: "2000", unit: ":watt" }
        - name: range
          value: { type: ":Quantity.int64", value: "100", unit: ":meter" }
        - name: perPower
          value: { type: ":Quantity.binary64", value: "0.05", unit: ":meterPerWatt" }
        - name: focus
          value: { type: ":Quantity.binary64", value: "0.1", unit: ":meterPerWatt" }
        - name: full
          value: { type: ":Quantity.binary64", value: "0.05", unit: ":meterPerWatt" }
        - name: share
          value: { type: ":Percentage", value: "0.25" }
        - name: reach
          value: { type: ":Vector", x: "1000", y: "2000", z: "0", unit: ":meter" }
        - name: ratio
          value: { type: ":Vector", x: "0.5", y: "1", z: "0", unit: ":meterPerWatt" }
    local:
      - name: Runtime
        args:
          - name: perPower
            value: { type: ":Quantity.binary64", value: "0.05", unit: ":meterPerWatt" }
          - name: range
            value: { type: ":Quantity.int64", value: "100", unit: ":meter" }
          - name: rangeSwapped
            value: { type: ":Quantity.int64", value: "100", unit: ":meter" }
          - name: power
            value: { type: ":Quantity.int64", value: "2000", unit: ":watt" }
          - name: vectorPerPower
            value: { type: ":Vector", x: "0.5", y: "1", z: "0", unit: ":meterPerWatt" }
          - name: vector
            value: { type: ":Vector", x: "1000", y: "2000", z: "0", unit: ":meter" }
          - name: vectorSwapped
            value: { type: ":Vector", x: "1000", y: "2000", z: "0", unit: ":meter" }
          - name: sector
            value: { type: ":Quantity.int64", value: "125", unit: ":meter" }
          - name: computed
            value: { type: ":Quantity.int64", value: "125", unit: ":meter" }
      - name: Folded
        args:
          - name: perPower
            value: { type: ":Quantity.binary64", value: "0.05", unit: ":meterPerWatt" }
          - name: range
            value: { type: ":Quantity.int64", value: "100", unit: ":meter" }
          - name: rangeSwapped
            value: { type: ":Quantity.int64", value: "100", unit: ":meter" }
          - name: power
            value: { type: ":Quantity.int64", value: "2000", unit: ":watt" }
          - name: powerGrouped
            value: { type: ":Quantity.int64", value: "2000", unit: ":watt" }
          - name: vectorPerPower
            value: { type: ":Vector", x: "0.5", y: "1", z: "0", unit: ":meterPerWatt" }
          - name: vector
            value: { type: ":Vector", x: "1000", y: "2000", z: "0", unit: ":meter" }
          - name: vectorSwapped
            value: { type: ":Vector", x: "1000", y: "2000", z: "0", unit: ":meter" }
          - name: sector
            value: { type: ":Quantity.int64", value: "125", unit: ":meter" }
          - name: equal
            value: { type: ":Boolean", value: true }
          - name: back
            value: { type: ":Boolean", value: true }
```

---

## Test: the meter per watt derives nothing beyond its table

> **Since: Unreleased**

The three derivations are the only ones: every other product or quotient of a meter per watt, also a physically meaningful one such as `m/W × N`, and a sum with another unit are `nothing`, while the same-unit rules, scaling by a unitless number and percentages apply.

### Case description

```yaml
gesBlock: case
id: meter-per-watt-non-derivations
sources:
  - name: meter-per-watt-non-derivations.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Rejected(energy: 5m/W * 2J, intensity: 5m/W * 2W/m², speed: 6m/s / 3m/W, overMeter: 6m/W / 2m, force: 5m/W * 2N, time: 5m/W * 2s, squared: 2m/W * 3m/W, overPower: 6m/W / 2W, inverse: 6W / 2m, meterOverEnergy: 6m / 2J, meterTimesPower: 2m * 3W, area: 2m² / 1W, sum: 2m/W + 1m, integer: 10m div 2W)
  emit Kept(sum: 2m/W + 1m/W, difference: 5m/W - 2m/W, ratio: 4m/W / 2m/W, scaled: 2m/W * 3, divided: 6m/W / 4, percent: 200m/W * 50%, offset: 200m/W + 50%, larger: 3m/W > 2m/W)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    local:
      - name: Rejected
        args:
          - name: energy
            value: { type: ":Nothing" }
          - name: intensity
            value: { type: ":Nothing" }
          - name: speed
            value: { type: ":Nothing" }
          - name: overMeter
            value: { type: ":Nothing" }
          - name: force
            value: { type: ":Nothing" }
          - name: time
            value: { type: ":Nothing" }
          - name: squared
            value: { type: ":Nothing" }
          - name: overPower
            value: { type: ":Nothing" }
          - name: inverse
            value: { type: ":Nothing" }
          - name: meterOverEnergy
            value: { type: ":Nothing" }
          - name: meterTimesPower
            value: { type: ":Nothing" }
          - name: area
            value: { type: ":Nothing" }
          - name: sum
            value: { type: ":Nothing" }
          - name: integer
            value: { type: ":Nothing" }
      - name: Kept
        args:
          - name: sum
            value: { type: ":Quantity.int64", value: "3", unit: ":meterPerWatt" }
          - name: difference
            value: { type: ":Quantity.int64", value: "3", unit: ":meterPerWatt" }
          - name: ratio
            value: { type: ":Number.int64", value: "2" }
          - name: scaled
            value: { type: ":Quantity.int64", value: "6", unit: ":meterPerWatt" }
          - name: divided
            value: { type: ":Quantity.binary64", value: "1.5", unit: ":meterPerWatt" }
          - name: percent
            value: { type: ":Quantity.int64", value: "100", unit: ":meterPerWatt" }
          - name: offset
            value: { type: ":Quantity.int64", value: "300", unit: ":meterPerWatt" }
          - name: larger
            value: { type: ":Boolean", value: true }
```

---

## Test: `m/kW` is not a quantity type name

> **Since: Unreleased**

Like every prefixed spelling, `m/kW` names no quantity type.

### Case description

```yaml
gesBlock: case
id: meter-per-kilowatt-type-name-rejected
kind: compileError
sources:
  - name: meter-per-kilowatt-type-name-rejected.ges
    program: main
```

### Source code under test

```ges
module main
on Start(value) { emit Done(value: value as :Quantity(m/kW)) }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: compile, code: compile.unsupportedConstruct }
```

---

## Test: `5m/MW` is no literal

> **Since: Unreleased**

`m/kW` is the only prefixed spelling, so `5m/MW` is `5m` divided by the message name `MW`, a syntax error.

### Case description

```yaml
gesBlock: case
id: meter-per-megawatt-rejected
kind: compileError
sources:
  - name: meter-per-megawatt-rejected.ges
    program: main
```

### Source code under test

```ges
module main
on Start { emit Done(value: 5m/MW) }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.syntax }
```

---

## Test: unit operands use portable unit names in the assembler dump

The assembler dump writes every unit operand as `unit:` followed by the portable unit name.

### Case description

```yaml
gesBlock: case
id: assembler-unit-names
kind: bytecodeSnapshot
sources:
  - name: assembler-unit-names.ges
    program: main
```

### Source code under test

```ges
module units
on Start(value) {
  let speed be value as :Quantity(m/s)
  emit Done(speed: speed, accel: 2m/s², turn: 120°/s, force: 3N, frequency: 20Hz, temperature: 350K)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: units
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "units"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: assembler-unit-names.ges"

.segment source "assembler-unit-names.ges"

module units
on Start(value) {
  let speed be value as :Quantity(m/s)
  emit Done(speed: speed, accel: 2m/s², turn: 120°/s, force: 3N, frequency: 20Hz, temperature: 350K)
}

.region-end "Source: assembler-unit-names.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_value:			.text "value"
T_Start:			.text "Start"
T_speed:			.text "speed"
T_accel:			.text "accel"
T_turn:				.text "turn"
T_force:			.text "force"
T_frequency:		.text "frequency"
T_temperature:		.text "temperature"
T_Done:				.text "Done"
T_units:			.text "units"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
U16_2:				.u16 [2, 3, 4, 5, 6, 7]
Args_3:				.registers [r1, r2, r3, r4, r5, r6]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_value] entry=Start // "Start(value)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_speed, T_accel, T_turn, T_force, T_frequency, T_temperature] // "Done(speed, accel, turn, force, frequency, temperature)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "assembler-unit-names.ges" 2 | on Start(value) {
Start:				 // handler Start(value)
					RegisterLocals #6

.source-line "assembler-unit-names.ges" 3 |   let speed be value as :Quantity(m/s)
					CastUnit r1(speed), r0(value), unit:meterPerSecond

.source-line "assembler-unit-names.ges" 4 |   emit Done(speed: speed, accel: 2m/s², turn: 120°/s, force: 3N, frequency: 20Hz, temperature: 350K)
					LoadInteger r2, #2, unit:meterPerSecondSquared
					LoadInteger r3, #120, unit:degreePerSecond
					LoadInteger r4, #3, unit:newton
					LoadInteger r5, #20, unit:hertz
					LoadInteger r6, #350, unit:kelvin
					EmitMessage Outbound_Done, Args_3 // "Done(speed, accel, turn, force, frequency, temperature)"

.source-line "assembler-unit-names.ges" 2 | on Start(value) {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```
