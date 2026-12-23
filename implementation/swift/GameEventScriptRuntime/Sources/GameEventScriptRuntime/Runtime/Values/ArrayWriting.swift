// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Elements that write themselves into the new storage of an Array at once (Array.init(writing:)).
protocol GesArrayWriter {
    associatedtype Element

    var count: Int { get }

    // Initializes exactly `count` elements.
    func write(to storage: UnsafeMutablePointer<Element>)
}

extension Array {
    // The elements of a writer. `init(unsafeUninitializedCapacity:)` would do the same, but calls the unspecialized allocation of
    // the standard library, which looks up the metadata of the element type each time (a third of a short array's cost), and
    // appending checks the storage for every element. Copying a Collection does neither.
    @inline(__always)
    init<Writer: GesArrayWriter>(writing writer: Writer) where Writer.Element == Element { self.init(GesWrittenElements(writer: writer)) }
}

private struct GesWrittenElements<Writer: GesArrayWriter>: Collection {
    let writer: Writer

    var startIndex: Int { 0 }
    var endIndex: Int { writer.count }

    func index(after index: Int) -> Int { index + 1 }

    // Array reads the elements with `_copyContents` only; this stays correct for whoever else would.
    subscript(position: Int) -> Writer.Element {
        [Writer.Element](unsafeUninitializedCapacity: writer.count) { storage, written in
            writer.write(to: storage.baseAddress!)
            written = writer.count
        }[position]
    }

    @inline(__always)
    func _copyContents(initializing buffer: UnsafeMutableBufferPointer<Writer.Element>) -> (Iterator, UnsafeMutableBufferPointer<Writer.Element>.Index) {
        if let storage = buffer.baseAddress, writer.count > 0 { writer.write(to: storage) }
        // The iterator stands behind what was written, which a Debug build checks.
        return (Iterator(_elements: self, _position: writer.count), writer.count)
    }
}
