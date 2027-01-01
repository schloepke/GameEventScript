// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// A place on a declaration for the one object that Runtime builds from it on first use. A linked schema set is shared by hosts on
/// other threads without locks: the slot publishes atomically, the first object stays, and an object built beside it is dropped.
@_spi(Syntax) public final class GesCacheSlot: @unchecked Sendable {
    private let storage: UnsafeMutablePointer<AnyObject?>

    init() {
        storage = .allocate(capacity: 1)
        storage.initialize(to: nil)
    }

    deinit {
        storage.deinitialize(count: 1)
        storage.deallocate()
    }

    /// The object, or nil before the first use.
    @_spi(Syntax) public var object: AnyObject? { _stdlib_atomicLoadARCRef(object: storage) }

    /// Keeps an object unless the slot holds one already, and returns the one it holds.
    @_spi(Syntax) public func publish(_ object: AnyObject) -> AnyObject {
        _stdlib_atomicInitializeARCRef(object: storage, desired: object) ? object : _stdlib_atomicLoadARCRef(object: storage)!
    }
}
