// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime

/// How a client end connects again after its session lost the transport (specs/Network.md#reconnecting): the delay
/// before each attempt, how it grows, its jitter and how many attempts the end makes. Times are whole microseconds.
public struct GesNetworkReconnect: Sendable, Equatable {
    /// The largest delay of an attempt: one hour in microseconds.
    public static let maximumDelayMicroseconds: Int64 = 3_600_000_000

    /// The delay before the first attempt in microseconds.
    public let firstDelayMicroseconds: Int64
    /// How much each further delay grows, in percent of the previous one.
    public let factorPercent: Int
    /// The largest delay in microseconds.
    public let maxDelayMicroseconds: Int64
    /// The attempts after one drop before the end gives up; 0 for no limit.
    public let maxAttempts: Int
    /// The largest random addition to a delay in percent of it.
    public let jitterPercent: Int
    /// Whether an attempt asks the server to resume the session with the key of its last welcome; a server without a resume
    /// window, or whose host does not resume it, starts a new session (specs/Network.md#resuming).
    public let resume: Bool

    /// Creates a reconnect policy.
    /// - Parameters:
    ///   - firstDelayMicroseconds: The delay before the first attempt, 0 to one hour. The default is 500 milliseconds.
    ///   - factorPercent: How much each further delay grows, in percent of the previous one, 100 to 1000. The default is
    ///     200.
    ///   - maxDelayMicroseconds: The largest delay, from the first delay to one hour. The default is 30 seconds.
    ///   - maxAttempts: The attempts after one drop before the end gives up, or 0 for no limit. The default is 0.
    ///   - jitterPercent: The largest random addition to a delay in percent of it, 0 to 20. The default is 20.
    ///   - resume: Whether an attempt asks the server to resume the session with the key of its last welcome
    ///     (specs/Network.md#resuming). The default is true.
    /// - Throws: `GesApiError.invalidArgument` when a value is outside its range.
    public init(
        firstDelayMicroseconds: Int64 = 500_000,
        factorPercent: Int = 200,
        maxDelayMicroseconds: Int64 = 30_000_000,
        maxAttempts: Int = 0,
        jitterPercent: Int = 20,
        resume: Bool = true
    ) throws {
        if firstDelayMicroseconds < 0 || firstDelayMicroseconds > Self.maximumDelayMicroseconds {
            throw GesApiError.invalidArgument("The first delay is 0 to one hour.")
        }
        if factorPercent < 100 || factorPercent > 1000 { throw GesApiError.invalidArgument("The factor is 100 to 1000 percent.") }
        if maxDelayMicroseconds < firstDelayMicroseconds || maxDelayMicroseconds > Self.maximumDelayMicroseconds {
            throw GesApiError.invalidArgument("The largest delay is the first delay to one hour.")
        }
        if maxAttempts < 0 || maxAttempts > Int(Int32.max) { throw GesApiError.invalidArgument("The attempts are 0 to 2^31-1.") }
        if jitterPercent < 0 || jitterPercent > 20 { throw GesApiError.invalidArgument("The jitter is 0 to 20 percent.") }
        self.firstDelayMicroseconds = firstDelayMicroseconds
        self.factorPercent = factorPercent
        self.maxDelayMicroseconds = maxDelayMicroseconds
        self.maxAttempts = maxAttempts
        self.jitterPercent = jitterPercent
        self.resume = resume
    }

    // The delay of an attempt, 1 or later, without jitter: the first delay, each further one the previous times the factor
    // in percent, truncated, at most the largest delay.
    func baseDelay(_ attempt: Int) -> Int64 {
        var delay = firstDelayMicroseconds
        var step = 1
        while step < attempt && delay < maxDelayMicroseconds {
            delay = min(maxDelayMicroseconds, delay * Int64(factorPercent) / 100)
            step += 1
        }
        return delay
    }

    // The delay of an attempt with its jitter: a whole number from 0 to the delay times the jitter percent, truncated. A
    // test seed draws it from SHA-256("GESR", seed, draw), each 8 bytes Little Endian, as the first 8 digest bytes Little
    // Endian modulo the span plus 1; otherwise the system's random generator draws it.
    func delay(_ attempt: Int, seed: UInt64?, draw: Int64) -> Int64 {
        let delay = baseDelay(attempt)
        let span = delay * Int64(jitterPercent) / 100
        if span == 0 { return delay }
        guard let seed else { return delay + Int64.random(in: 0...span) }
        var input: [UInt8] = [0x47, 0x45, 0x53, 0x52]
        for shift in stride(from: 0, to: 64, by: 8) { input.append(UInt8(truncatingIfNeeded: seed >> UInt64(shift))) }
        for shift in stride(from: 0, to: 64, by: 8) { input.append(UInt8(truncatingIfNeeded: UInt64(bitPattern: draw) >> UInt64(shift))) }
        var digest = [UInt8](repeating: 0, count: GesSha256.digestBytes)
        let sha = GesSha256()
        input.withUnsafeBytes { sha.update($0) }
        digest.withUnsafeMutableBytes { sha.finish(into: $0) }
        var value: UInt64 = 0
        for index in 0..<8 { value |= UInt64(digest[index]) << UInt64(8 * index) }
        return delay + Int64(value % UInt64(span + 1))
    }
}
