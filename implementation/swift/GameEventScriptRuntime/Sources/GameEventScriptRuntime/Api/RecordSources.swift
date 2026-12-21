// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// How the runtime reads one field of a lazy Record (specs/PublicApi.md#lazy-records). The kind decides when the field
/// is read and whether its value is kept; it never changes what scripts and APIs observe.
public enum GesRecordFieldKind: UInt8, Sendable {
    /// Never a List, Map, Record, Message or handle, and cheap to read: read on every access and never kept, such as a
    /// Number, Quantity, Boolean or a value the source already holds.
    case plain = 0
    /// Never a List, Map, Record, Message or handle, but reading it may allocate, such as Text or a Point the source
    /// builds: read on first access and kept for every later one.
    case cached = 1
    /// A handle or absent: read once when the Record is created, so the Record knows whether it holds a handle, and on
    /// every access.
    case handle = 2
    /// Any value, such as a List, Map or another Record: read and kept when the Record is created, so its nesting depth
    /// and the handles it holds count like those of an eager Record.
    case nested = 3
}

/// The type name and the declared fields of the lazy Records of one type, checked and ordered once and shared by all
/// sources of that type (specs/PublicApi.md#lazy-records). Immutable.
public final class GesRecordShape: Sendable {
    /// The Record type name.
    public let typeName: String
    /// The field names in declared order.
    public let fieldNames: [String]
    /// The kind of each field in declared order.
    public let fieldKinds: [GesRecordFieldKind]
    // Declared indexes in canonical (scalar-sorted) name order, and the names in that order, shared by every full map.
    let canonicalOrder: [Int]
    let canonicalNames: [String]
    // Whether a field is read when a Record is created.
    let readsAtCreation: Bool

    /// Creates the shape of a Record type from its fields in declared order.
    ///
    /// - Parameters:
    ///   - typeName: The Record type name, as for an eager Record.
    ///   - fieldNames: The field names in declared order; each unique in its Unicode scalars.
    ///   - fieldKinds: The kind of each field, paired by position with `fieldNames`.
    /// - Throws: `GesApiError.invalidArgument` when a field name repeats or the lists differ in length.
    public init(typeName: String, fieldNames: [String], fieldKinds: [GesRecordFieldKind]) throws(GesApiError) {
        guard fieldNames.count == fieldKinds.count else { throw .invalidArgument("Every field needs one kind.") }
        let order = fieldNames.indices.sorted { GesText.scalarLess(fieldNames[$0], fieldNames[$1]) }
        for position in order.indices.dropFirst() where GesText.scalarEqual(fieldNames[order[position - 1]], fieldNames[order[position]]) {
            throw .invalidArgument("The field '\(fieldNames[order[position]])' is declared more than once.")
        }
        self.typeName = typeName
        self.fieldNames = fieldNames
        self.fieldKinds = fieldKinds
        canonicalOrder = order
        canonicalNames = order.map { fieldNames[$0] }
        readsAtCreation = fieldKinds.contains { $0 == .handle || $0 == .nested }
    }

    /// The number of declared fields.
    public var fieldCount: Int { fieldNames.count }

    /// Returns the declared index of a field, or nil when the shape declares no such field. Names compare by their
    /// Unicode scalars.
    public func index(of fieldName: String) -> Int? {
        var low = 0
        var high = canonicalNames.count
        while low < high {
            let middle = (low + high) / 2
            if GesText.scalarLess(canonicalNames[middle], fieldName) { low = middle + 1 } else { high = middle }
        }
        return low < canonicalNames.count && GesText.scalarEqual(canonicalNames[low], fieldName) ? canonicalOrder[low] : nil
    }
}

/// The immutable fields of one lazy Record (specs/PublicApi.md#lazy-records), which `GesValue.record(_:)` turns into a
/// Record value whose fields are read on demand. Scripts and APIs see an ordinary Record of the same fields; a field read
/// reads one field, and a use of the whole Record (equality, text, JSON, iteration, storing) builds the full map once.
///
/// A source must be an immutable snapshot: `field(_:)` must give the same value for the same index on every call, must not
/// fail and must agree with `shape` and `presentFieldCount`. Never wrap a mutable model object; copy what the Record shows
/// when the source is created. The runtime trusts the source, as it trusts the values given to an eager Record, and traps
/// when building the full map finds a source that breaks this contract.
public protocol GesRecordSource: AnyObject {
    /// The shape of the Record, shared by all sources of its type.
    var shape: GesRecordShape { get }

    /// The number of present fields, that is those for which `field(_:)` gives a value other than Nothing.
    var presentFieldCount: Int { get }

    /// Reads one field by its declared index in `shape`; Nothing when the field is absent, which a full map leaves out: a
    /// lazy Record has no field that holds Nothing.
    func field(_ index: Int) -> GesValue
}
