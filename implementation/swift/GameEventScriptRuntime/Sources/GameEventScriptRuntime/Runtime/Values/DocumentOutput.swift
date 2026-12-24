// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesDocumentFormatter {
    // The text a document is printed to, as UTF-8. It measures a value written straight to its end, so an attempt that does not
    // fit its line costs no text of its own and is taken back by its length.
    struct Output {
        private var bytes: [UInt8] = []

        // The running measurement: where it started, how many Unicode scalars it admits, and the bytes counted so far with the
        // continuation bytes among them. One count per byte keeps a long value linear.
        private var isMeasuring = false
        private var start = 0
        private var limit = 0
        private var counted = 0
        private var continuations = 0

        var count: Int { bytes.count }

        var text: String { String(decoding: bytes, as: UTF8.self) }

        static func += (output: inout Output, text: String) { output.bytes.append(contentsOf: text.utf8) }

        mutating func append(_ text: [UInt8]) { bytes.append(contentsOf: text) }

        // Fixed punctuation of a document, without a String.
        mutating func literal(_ text: StaticString) { bytes.append(contentsOf: UnsafeBufferPointer(start: text.utf8Start, count: text.utf8CodeUnitCount)) }

        mutating func append(_ value: Int64) {
            if value >= 0 && value < 10 { bytes.append(48 + UInt8(value)) } else { bytes.append(contentsOf: String(value).utf8) }
        }

        // A text literal, as GesText.quoted; false when a measured text holds a line feed, which no line fits.
        @discardableResult
        mutating func appendQuoted(_ text: String) -> Bool {
            bytes.append(34)
            let from = bytes.count
            bytes.append(contentsOf: text.utf8)
            if holds(34, from: from) {
                bytes.removeLast(bytes.count - from)
                for byte in text.utf8 {
                    if byte == 34 { bytes.append(34) }
                    bytes.append(byte)
                }
            }
            let fits = !isMeasuring || !holds(10, from: from)
            bytes.append(34)
            return fits
        }

        mutating func indent(_ level: Int, _ format: GesDocumentFormat) { bytes.append(contentsOf: repeatElement(32, count: level * format.spaces)) }

        // The Unicode scalars written from a position on.
        func scalars(from position: Int) -> Int { bytes.count - position - continuations(from: position) }

        // The Unicode scalars of the current line written so far.
        var lineColumn: Int { scalars(from: (bytes.lastIndex(of: 10) ?? -1) + 1) }

        // Starts measuring what is written from here on against a limit of Unicode scalars; false when there is no room at all.
        mutating func startMeasuring(_ limit: Int) -> Bool {
            if limit < 0 { return false }
            isMeasuring = true
            self.limit = limit
            start = bytes.count
            counted = start
            continuations = 0
            return true
        }

        // Ends measuring, and takes the measured text back unless it is kept.
        mutating func endMeasuring(keep: Bool) {
            isMeasuring = false
            if !keep { bytes.removeLast(bytes.count - start) }
        }

        // Whether the measured text is within its limit so far; always without a measurement. A text has no more scalars than
        // bytes, so only one with more bytes than the limit is counted, each byte once.
        mutating func fits() -> Bool {
            if !isMeasuring || bytes.count - start <= limit { return true }
            continuations += continuations(from: counted)
            counted = bytes.count
            return bytes.count - start - continuations <= limit
        }

        private func continuations(from position: Int) -> Int {
            bytes.withUnsafeBufferPointer { bytes in
                var count = 0
                for byte in bytes[position...] { count &+= byte & 0xC0 == 0x80 ? 1 : 0 }
                return count
            }
        }

        // Whether the text from a position on holds a byte. The loop never ends early, which lets the compiler vectorize it.
        private func holds(_ sought: UInt8, from position: Int) -> Bool {
            bytes.withUnsafeBufferPointer { bytes in
                var found: UInt8 = 0
                for byte in bytes[position...] { found |= byte == sought ? 1 : 0 }
                return found != 0
            }
        }
    }
}

extension GesDocumentFormat {
    // The indentation within 0...maximumIndentation, so nesting cannot overflow a column.
    var spaces: Int { min(max(indentation, 0), Self.maximumIndentation) }
}
