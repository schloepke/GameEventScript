// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesHandleKey {
    /// Whether a value is a key of this form: an integer Number in the range, a Text of at most `maxLength` UTF-8 bytes, or for
    /// an id of several values only the canonical text of such a value (specs/Schemas.md#ids-of-several-values).
    /// - Parameter value: The value.
    /// - Returns: Whether a handle may have the value as its id or part.
    public func takes(_ value: GesValue) -> Bool {
        if let form { return value.valueKind == .text && form.accepts(value.asText) }
        if isText { return value.valueKind == .text && Int64(value.asText.utf8.count) <= maxLength }
        return value.valueKind == .integer && value.asInteger >= minimum && value.asInteger <= maximum
    }
}

extension GesHandleType {
    /// Whether a handle of the type names an entry there can be: the id of several values is spelled canonically. Nothing else
    /// is checked, so a type with a Number or Text id takes every handle (specs/Schemas.md#ids-of-several-values).
    @_spi(Network) public func takesId(_ handle: GesHandle) -> Bool {
        guard let idForm else { return true }
        return handle.id.valueKind == .text && idForm.accepts(handle.id.asText)
    }

    // The state schema compiled for checking and normalizing, built on first use and shared by every host; nil without a state or
    // with more fields than a plan holds, for which the slot keeps the names of the set.
    var statePlan: GesStatePlan? {
        if let plan = statePlanSlot.object { return plan === names ? nil : unsafeDowncast(plan, to: GesStatePlan.self) }
        guard !isInternal, let state = resolved.state else { return nil }
        let plan = statePlanSlot.publish(GesStatePlan(state, declarations, names) ?? names)
        return plan === names ? nil : unsafeDowncast(plan, to: GesStatePlan.self)
    }

    /// Creates the handle of this type with an id of a value (specs/Schemas.md#ids-of-several-values): a List, whose order and
    /// repeats do not count, or a Record or Map of the fields, whose defaults are filled in, each number rounded to its step;
    /// for a Number or Text id that value. For a type with a root and without a part it is the root's id.
    /// - Parameter value: The value.
    /// - Returns: The handle, without a version; its `id` is the canonical text.
    /// - Throws: `GesApiError.invalidArgument` when the id does not take the value, or when the type has a part, which the
    ///   root's handle and the initializers of `GesHandle` with a root give.
    public func handle(_ value: GesValue) throws -> GesHandle {
        if part != nil { throw GesApiError.invalidArgument("@\(name) has a part, so a handle of it is created from one of its root.") }
        let id: GesValue
        if let idForm {
            do { id = .text(try idForm.text(value)) } catch let error as GesIdError {
                throw GesApiError.invalidArgument("The id of @\(name) does not take the value: \(error.message).")
            }
        } else {
            // A whole binary64 is an integer, as in an integer field.
            let whole = value.valueKind == .float && value.asNumber.magnitude < 1e18 ? GesNumber.exactInteger(value.asNumber) : nil
            id = whole.map { .integer($0, unit: value.unit) } ?? value
            if id.unit != .none || !self.id!.takes(id) { throw GesApiError.invalidArgument("The id of @\(name) does not take the value.") }
        }
        return isKeyed ? try GesHandle(typeName: name, keyedBy: GesHandle(typeName: root!.name, id: id)) : try GesHandle(typeName: name, id: id)
    }

    /// Gets the value of the id of a handle of this type (specs/Schemas.md#ids-of-several-values): the sorted List or the Record
    /// its text stands for, or the Number or Text id itself; for a type with a root the value of the root's id.
    /// - Parameter handle: The handle.
    /// - Returns: The value, from which `handle(_:)` gives the same id.
    /// - Throws: `GesApiError.invalidArgument` when the handle has another type or no id of it.
    public func idValue(_ handle: GesHandle) throws -> GesValue {
        if !GesText.scalarEqual(handle.typeName, name) { throw GesApiError.invalidArgument("\(handle) is no handle of @\(name).") }
        if !(root ?? self).id!.takes(handle.id) { throw GesApiError.invalidArgument("\(handle) has no id of @\(name).") }
        return try idForm?.value(handle.id.asText) ?? handle.id
    }
}
