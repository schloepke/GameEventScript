// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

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

/// Monotonic time source borrowed by a serial host or a network end. Values must be nonnegative and never decrease.
public protocol GesClock {
    /// Elapsed whole microseconds from a stable clock-local origin. Reading does not pump the host.
    var elapsedMicroseconds: Int64 { get }
}

// Keep the full protocol existential out of every Host. Only explicitly injected
// clocks need this box; default hosts read the system clock without allocating it.
final class GesClockSource {
    let value: any GesClock

    init(_ value: any GesClock) { self.value = value }
}

// The monotonic time a host reads: that of its clock, which stands still while a function call runs
// (specs/HostRuntime.md#function-calls-of-a-host).
final class GesCallClock {
    private let source: GesClockSource?
    // The time the running call read when it began.
    @exclusivity(unchecked) var callTime: Int64?

    init(_ source: GesClockSource? = nil) { self.source = source }

    var now: Int64 { callTime ?? source?.value.elapsedMicroseconds ?? GesSystemClock.read() }
}

/// The system monotonic clock, measured from the moment the value was created. Reading allocates nothing and is
/// unaffected by changes of the wall-clock time. A copy keeps the origin, so hosts and network ends that use one timeline
/// share one value.
public struct GesSystemClock: GesClock, Sendable {
    private let origin: Int64

    /// Creates a clock whose time starts at zero now.
    public init() { origin = Self.read() }

    /// The whole microseconds elapsed since the clock was created.
    public var elapsedMicroseconds: Int64 { Self.read() - origin }

    #if os(WASI)
        // WASILibc's CLOCK_MONOTONIC is the address of a C object, which Swift does not import; the standard library's
        // monotonic clock reads the same WASI clock. The origin is the first read in the process.
        private static let processOrigin = ContinuousClock.now

        static func read() -> Int64 {
            let elapsed = processOrigin.duration(to: .now).components
            return elapsed.seconds * 1_000_000 + elapsed.attoseconds / 1_000_000_000_000
        }
    #else
        static func read() -> Int64 {
            var value = timespec()
            clock_gettime(CLOCK_MONOTONIC, &value)
            return Int64(value.tv_sec) * 1_000_000 + Int64(value.tv_nsec) / 1_000
        }
    #endif
}

/// A virtual clock for deterministic simulation and tests: its time changes only through `advance(by:)`. Not `Sendable`;
/// one caller at a time, like the host or end that reads it.
public final class GesVirtualClock: GesClock {
    /// The current virtual time in whole microseconds.
    public private(set) var elapsedMicroseconds: Int64

    /// Creates a virtual clock at time zero.
    public init() { elapsedMicroseconds = 0 }

    /// Creates a virtual clock at a starting time.
    /// - Parameter elapsedMicroseconds: The starting time in whole microseconds.
    /// - Throws: `GesApiError.invalidArgument` when the time is negative.
    public init(elapsedMicroseconds: Int64) throws(GesApiError) {
        if elapsedMicroseconds < 0 { throw GesApiError.invalidArgument("The time cannot be negative.") }
        self.elapsedMicroseconds = elapsedMicroseconds
    }

    /// Moves the virtual time forward. Advancing reads no clock and pumps nothing.
    /// - Parameter microseconds: The whole microseconds to add.
    /// - Throws: `GesApiError.invalidArgument` when the amount is negative or the time would exceed `Int64.max`.
    public func advance(by microseconds: Int64) throws(GesApiError) {
        if microseconds < 0 { throw GesApiError.invalidArgument("Time does not go back.") }
        if microseconds > Int64.max - elapsedMicroseconds { throw GesApiError.invalidArgument("The time exceeds the Int64 range.") }
        elapsedMicroseconds += microseconds
    }
}

/// Supplies the wall-clock time that `:host.now()` of the standard host library (``GesHostLibrary``) reads
/// (specs/HostRuntime.md#wall-clock). Unlike ``GesClock`` it may jump and go back; delays, leases and deadlines never read it.
public protocol GesWallClock {
    /// Whole milliseconds since 1970-01-01T00:00Z, negative before it.
    var unixMilliseconds: Int64 { get }
}

/// The system's wall clock, the default of every host. Reading allocates nothing; a value may be shared.
public struct GesSystemWallClock: GesWallClock, Sendable {
    /// Creates the system's wall clock.
    public init() {}

    /// The system's current time in whole milliseconds since 1970-01-01T00:00Z.
    public var unixMilliseconds: Int64 {
        #if os(WASI)
            // WASILibc's CLOCK_REALTIME is the address of a C object, which Swift does not import; `time` reads whole seconds.
            return Int64(time(nil)) * 1_000
        #else
            var value = timespec()
            clock_gettime(CLOCK_REALTIME, &value)
            return Int64(value.tv_sec) * 1_000 + Int64(value.tv_nsec) / 1_000_000
        #endif
    }
}

/// A wall clock for deterministic simulation and tests, set by hand: its time changes only when ``unixMilliseconds`` is set, and
/// it may go back. Not `Sendable`; one caller at a time, like the host that reads it.
public final class GesVirtualWallClock: GesWallClock {
    /// The current time in whole milliseconds since 1970-01-01T00:00Z. Setting reads no clock and pumps nothing.
    public var unixMilliseconds: Int64

    /// Creates a virtual wall clock.
    /// - Parameter unixMilliseconds: The starting time in whole milliseconds since 1970-01-01T00:00Z.
    public init(unixMilliseconds: Int64 = 0) { self.unixMilliseconds = unixMilliseconds }
}
