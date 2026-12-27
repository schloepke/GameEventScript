// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesVirtualMachine {
    func executeLoadType(_ destination: Int, _ stringIndex: UInt16) { registers[frameStart + destination].setTypeReference(linked!.typeReference(stringIndex)) }

    // `type of x`: a type value, a Message's signature as a Handler, or Nothing for Nothing (specs/Language.md#type-values).
    func executeTypeOf(_ destination: Int, _ x: Int) {
        let value = self.value(x)
        if let message = value.messageValue {
            setHandler(destination, GesMessageSignature(normalizedName: message.name, parameters: message.arguments.signatureLabels))
            return
        }
        if let reference = Self.runtimeTypeOf(value) { registers[frameStart + destination].setTypeReference(reference) } else { registers.setNothing(frameStart + destination, frameStart + x) }
    }

    static func runtimeTypeOf(_ value: GesValue) -> GesValueObject<GesTypeReference>? {
        switch value.kind {
        case .integer, .float: GesTypeReference.quantity(value.unit)
        case .boolean: GesTypeReference.builtIn("Boolean")
        case .percentage: GesTypeReference.builtIn("Percentage")
        case .tag: GesTypeReference.builtIn("Tag")
        case .text: GesTypeReference.builtIn("Text")
        case .vector: GesTypeReference.builtIn("Vector")
        case .point: GesTypeReference.builtIn("Point")
        case .integerRange, .floatRange: GesTypeReference.builtIn("Range")
        case .series: GesTypeReference.builtIn("Series")
        case .bytes: GesTypeReference.builtIn("Bytes")
        case .handler: GesTypeReference.builtIn("Handler")
        case .type: GesTypeReference.builtIn("Type")
        case .handlerSet: GesTypeReference.builtIn("HandlerSet")
        case .list: GesTypeReference.builtIn("List")
        case .dice: GesTypeReference.builtIn("Dice")
        case .map: GesTypeReference.builtIn("Map")
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration: GesTypeReference.builtIn(GesValue.temporalTypeName(value.kind))
        case .record, .external: value.customTypeName.map { GesValueObject(GesTypeReference.custom($0)) }
        case .handle: GesValueObject(GesTypeReference.handleType(handleTypeName(value.handleValue!), projection: nil))
        case .nothing, .message: nil
        }
    }

    // The handle type of a handle without a version mark.
    private static func handleTypeName(_ handle: GesHandle) -> String {
        var name = handle.typeName
        while name.utf8.last == UInt8(ascii: "~") { name.removeLast() }
        return name
    }

    // `x is Name(labels)`: a Message or a Handler of exactly that signature.
    func executeCheckSignature(_ destination: Int, _ x: Int, _ shape: UInt16) {
        let value = self.value(x)
        let matches: Bool
        if let message = value.messageValue {
            matches = matchesShape(message.name, message.arguments.signatureLabels, list(shape))
        } else if let handler = value.signatureValue {
            matches = matchesShape(handler.name, handler.parameters, list(shape))
        } else {
            matches = false
        }
        setBoolean(destination, matches)
    }

    private func matchesShape(_ name: String, _ labels: [String], _ shape: [UInt16]) -> Bool {
        if shape.isEmpty || labels.count != shape.count - 1 { return false }
        if !GesText.scalarEqual(name, text(shape[0])) { return false }
        for index in 1..<shape.count where !GesText.scalarEqual(labels[index - 1], text(shape[index])) { return false }
        return true
    }
}
