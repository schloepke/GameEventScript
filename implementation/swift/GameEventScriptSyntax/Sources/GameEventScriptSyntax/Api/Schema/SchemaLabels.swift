// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The label rules of messages that may leave out arguments (specs/Schemas.md#values-and-documents), on which reading and the message checks agree.
@_spi(Syntax) public enum GesSchemaLabels {
    /// The label of an argument; an unlabeled one has the label `_`.
    @_spi(Syntax) public static func label(_ field: GesResolvedField) -> String { field.unlabeled ? "_" : field.name }

    /// What a declared argument gets from the given ones: the next of them, its default, nothing because it is optional, or a fault.
    @_spi(Syntax) public enum Filling {
        case given
        case fallback(GesResolvedDefault)
        case nothing
        case missing
        case unknown
    }

    /// The label rule of the lenient read for one declared argument; `next` is the label of the next given one, nil after the last.
    /// An unknown label names its own argument (the message itself), as a label left over at the end does.
    @_spi(Syntax) public static func fill(_ fields: [GesResolvedField], _ argument: Int, _ next: String?) -> Filling {
        let field = fields[argument]
        if let next, next == label(field) { return .given }
        if let fallback = field.defaultValue { return .fallback(fallback) }
        if field.marker == .optional { return .nothing }
        if let next, !fields[argument...].contains(where: { label($0) == next }) { return .unknown }
        return .missing
    }

    /// Whether the lenient read finds no fault with these labels. The message that the envelope of a set with parameters carries is not judged.
    static func completes(_ schema: GesSchema, _ labels: [String]) -> Bool {
        let declaration = schema.declaration
        var count = labels.count
        if declaration.kind == .messages {
            guard labels.last == GesSchemaSet.messageLabel else { return false }
            count -= 1
        }
        var position = 0
        for argument in declaration.fields.indices {
            switch fill(declaration.fields, argument, position < count ? labels[position] : nil) {
            case .given: position += 1
            case .fallback, .nothing: break
            case .missing, .unknown: return false
            }
        }
        return position == count
    }
}
