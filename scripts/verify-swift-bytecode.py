#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Fail on drift between the explicit Swift and C# V1 enum/operand registries."""
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CS = ROOT / "implementation/csharp/GameEventScript.Runtime/src/Api"
SWIFT = ROOT / "implementation/swift/GameEventScriptRuntime/Sources/GameEventScriptRuntime"


def lower(name):
    return name[0].lower() + name[1:]


def enum_values(text, name, swift=False):
    # These registries contain numeric enum declarations. Documentation can
    # contain braces or example assignments and must not delimit the enum body.
    text = re.sub(r"//[^\n]*", "", text)
    match = re.search(r"enum " + name + r"\b[^\{]*\{([^}]+)\}", text, re.S)
    if not match:
        raise RuntimeError(f"Missing enum {name}")
    pattern = r"case `?(\w+)`?\s*=\s*(0x[\da-fA-F]+|\d+)" if swift else r"^\s*(\w+)\s*=\s*(0x[\da-fA-F]+|\d+)"
    return {(key if swift else lower(key)): int(value, 0) for key, value in re.findall(pattern, match[1], re.M)}


def main():
    csharp = "".join((CS / name).read_text() for name in ("GesBytecode.cs", "GesBinaryFormat.cs", "GesProgramSegments.cs", "GesProgramFormat.cs", "../../../GameEventScript.Syntax/src/Api/GesProgramFormatErrorCode.cs"))
    swift = (SWIFT / "Api/Program/Bytecode/Bytecode.swift").read_text() + (SWIFT / "Api/Program/Binary/ProgramFormat.swift").read_text()
    names = re.findall(r"public enum (\w+): (?:UInt\d+|Int),", swift)
    for name in names:
        expected, actual = enum_values(csharp, name), enum_values(swift, name, True)
        if not expected or expected != actual:
            raise RuntimeError(f"{name} identifier drift: C#={expected}; Swift={actual}")
    printer = (CS / "GesOpcodePrinter.cs").read_text()
    expected = {
        lower(op): [lower(part.strip()) for part in parts.split(",") if part.strip()]
        for op, parts in re.findall(r"GesBytecodeOpCode\.(\w+) => \[([^\]]*)\]", printer)
    }
    actual = {
        op: re.findall(r"\.(\w+)", parts)
        for op, parts in re.findall(r"case \.`?(\w+)`?:\s*\[([^\]]*)\]", (SWIFT / "Api/Program/Bytecode/BytecodeOperands.swift").read_text())
    }
    # Iterator operands depend on mode/output bits. Check both C# forms and
    # Swift's base operands here; executable binary fixtures check flag dispatch.
    iterator_forms = {
        "IteratorCreate": [["targetRegister", "collectionRegister"], ["targetRegister", "sourceRegisterList"]],
        "IteratorCreateOrJump": [["targetRegister", "collectionRegister", "jumpTarget"], ["targetRegister", "sourceRegisterList", "jumpTarget"]],
        "IteratorNext": [["targetRegister", "iteratorRegister", "jumpTarget"], ["targetRegisterList", "iteratorRegister", "jumpTarget"]],
    }
    for opcode, forms in iterator_forms.items():
        line = printer.split("GesBytecodeOpCode." + opcode + " =>", 1)[1].split("\n", 1)[0]
        found = [[lower(part.strip()) for part in form.split(",")] for form in re.findall(r"\[([^\]]*)\]", line)]
        if found != forms:
            raise RuntimeError(f"Changed dynamic iterator operands: {opcode}")
        expected[lower(opcode)] = forms[0]
    # CancelTimers reads a key register only in mode 0. Swift's base operands are
    # the other form; its validator adds the key register.
    line = printer.split("GesBytecodeOpCode.CancelTimers =>", 1)[1].split("\n", 1)[0]
    found = [[lower(part.strip()) for part in form.split(",")] for form in re.findall(r"\[([^\]]*)\]", line)]
    if "AU == 0" not in line or found != [["targetRegister", "sourceRegister", "countImmediate"], ["targetRegister", "countImmediate"]]:
        raise RuntimeError("Changed dynamic CancelTimers operands")
    expected["cancelTimers"] = found[1]
    # Failure reads a second register only when it makes a failure with details. Swift's base operands are the other form; its
    # validator adds the register.
    line = printer.split("GesBytecodeOpCode.Failure =>", 1)[1].split("\n", 1)[0]
    found = [[lower(part.strip()) for part in form.split(",")] for form in re.findall(r"\[([^\]]*)\]", line)]
    base = ["targetRegister", "failureMode", "sourceRegister"]
    if "GesFailureMode.CreateWithDetails" not in line or found != [[*base, "rightRegister"], base]:
        raise RuntimeError("Changed dynamic Failure operands")
    expected["failure"] = base
    # TransactionBegin reads a key register and a jump target only when Keyed. Swift's
    # base operands are empty; its validator adds the keyed form.
    line = printer.split("GesBytecodeOpCode.TransactionBegin =>", 1)[1].split("\n", 1)[0]
    found = [[lower(part.strip()) for part in form.split(",") if part.strip()] for form in re.findall(r"\[([^\]]*)\]", line)]
    if "GesInstructionFlag.Keyed" not in line or found != [["sourceRegister", "jumpTarget"], []]:
        raise RuntimeError("Changed dynamic TransactionBegin operands")
    expected["transactionBegin"] = found[1]
    # TransactionPath has no value register for RemoveFirst and two forms that teach a store the default records of a path.
    # Swift's base operands are the remaining form.
    line = printer.split("GesBytecodeOpCode.TransactionPath =>", 1)[1].split("\n            },", 1)[0]
    found = [[lower(part.strip()) for part in form.split(",")] for form in re.findall(r"\[([^\]]*)\]", line)]
    path = ["pathVerb", "storeName", "objectRegister", "changePath", "indexRegisterList"]
    defaults = ["pathVerb", "storeName", "changePath", "jumpTarget"]
    set_defaults = ["pathVerb", "storeName", "changePath", "recordRegisterList", "countImmediate"]
    if re.findall(r"(\S+) => \[", line) != ["(ushort)GesChangeVerb.RemoveFirst", "GesPathVerb.Defaults", "GesPathVerb.SetDefaults", "_"] \
            or found != [path, defaults, set_defaults, path[:3] + ["valueRegister"] + path[3:]]:
        raise RuntimeError("Changed dynamic TransactionPath operands")
    expected["transactionPath"] = found[3]
    if expected != actual:
        changed = sorted(k for k in expected.keys() | actual.keys() if expected.get(k) != actual.get(k))
        raise RuntimeError(f"Opcode operand drift: {changed}")
    # Pattern operand arity depends on the instruction payload. Verify the three
    # C# forms and the explicit Swift base plus CountAny/CountFace additions.
    for opcode in ("HasPattern", "TakePattern"):
        block = printer.split("GesBytecodeOpCode." + opcode + " =>", 1)[1].split(",\n\n", 1)[0]
        forms = re.findall(r"\[([^\]]*)\]", block)[:3]
        if forms != ["TargetRegister, IteratorRegister, PatternKind, CountImmediate, FaceRegister", "TargetRegister, IteratorRegister, PatternKind, CountImmediate", "TargetRegister, IteratorRegister, PatternKind"]:
            raise RuntimeError(f"Changed dynamic pattern operands: {opcode}")
    operands = (SWIFT / "Api/Program/Bytecode/BytecodeOperands.swift").read_text()
    validator = (SWIFT / "Api/Program/Validation/ProgramValidator.swift").read_text()
    if re.sub(r"\s+", "", "if opcode == .cancelTimers && a == 0 { return [.targetRegister, .sourceRegister, .countImmediate] }") not in re.sub(r"\s+", "", validator):
        raise RuntimeError("Swift dynamic CancelTimers operands changed")
    if re.sub(r"\s+", "", "case .transactionBegin: return modifiers & 0x40 != 0 ? [.sourceRegister, .jumpTarget] : []") not in re.sub(r"\s+", "", validator):
        raise RuntimeError("Swift dynamic TransactionBegin operands changed")
    forms = """case .transactionPath: switch d {
        case GesChangeVerb.removeFirst.pathVerb: return [.pathVerb, .storeName, .objectRegister, .changePath, .indexRegisterList]
        case GesPathVerb.defaults: return [.pathVerb, .storeName, .changePath, .jumpTarget]
        case GesPathVerb.setDefaults: return [.pathVerb, .storeName, .changePath, .recordRegisterList, .countImmediate]
        default: return opcode.operands }"""
    if re.sub(r"\s+", "", forms) not in re.sub(r"\s+", "", validator):
        raise RuntimeError("Swift dynamic TransactionPath operands changed")
    for required in ("case .hasPattern, .takePattern: [.targetRegister, .iteratorRegister, .patternKind]",):
        if re.sub(r"\s+", "", required) not in re.sub(r"\s+", "", operands):
            raise RuntimeError("Swift pattern base operands changed")
    for required in ("if a == 1 { return opcode.operands + [.countImmediate, .faceRegister] }", "if a == 0 { return opcode.operands + [.countImmediate] }"):
        if re.sub(r"\s+", "", required) not in re.sub(r"\s+", "", validator):
            raise RuntimeError("Swift dynamic pattern operands changed")
    # Result-bearing sends use the same eight flag-dependent layouts in both ports.
    send_block = printer.split("return (indirect, tags, after) switch", 1)[1].split("};", 1)[0]
    forms = re.findall(r"\((true|false), (true|false), (true|false)\) => \[([^\]]*)\]", send_block)
    if len(forms) != 8:
        raise RuntimeError("Missing result-send operand forms")
    for indirect, tags, after, parts in forms:
        layout = ["TargetRegister"] + (["MessageRegister"] if indirect == "true" else ["OutboundMessage", "ArgumentRegisterList"])
        if tags == "true": layout.append("TagRegisterList")
        if after == "true": layout.append("AuxBRegister")
        if [p.strip() for p in parts.split(",")] != layout:
            raise RuntimeError("Changed result-send operands")
    # Named sends always carry a duration and a name register after the optional tags.
    named_block = printer.split("if (IsNamedSend(instruction.OpCode))", 1)[1].split("};", 1)[0]
    forms = re.findall(r"\((true|false), (true|false)\) => \[([^\]]*)\]", named_block)
    if len(forms) != 4:
        raise RuntimeError("Missing named-send operand forms")
    for indirect, tags, parts in forms:
        layout = ["TargetRegister"] + (["MessageRegister"] if indirect == "true" else ["OutboundMessage", "ArgumentRegisterList"])
        if tags == "true": layout.append("TagRegisterList")
        layout += ["AuxBRegister", "AuxCRegister"]
        if [p.strip() for p in parts.split(",")] != layout:
            raise RuntimeError("Changed named-send operands")
    for required in (
        "var result: [GesOperand] = [.targetRegister]",
        "result += modifiers & 0x80 != 0 ? [.messageRegister] : [.outboundMessage, .argumentRegisterList]",
        "if modifiers & 0x40 != 0 { result.append(.tagRegisterList) }",
        "if opcode == .emitAfter || opcode == .publishAfter { result.append(.auxBRegister) }",
        "if opcode.isNamedSend { result += [.auxBRegister, .auxCRegister] }",
    ):
        if re.sub(r"\s+", "", required) not in re.sub(r"\s+", "", validator):
            raise RuntimeError("Swift result-send dynamic operands changed")
    print(f"Verified {len(names)} V1 enums and {len(expected) + 12} opcode operand definitions against C#.")


if __name__ == "__main__":
    main()
