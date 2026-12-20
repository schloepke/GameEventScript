#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Keep the Swift VM's hot dispatch loop small and its fetch and register accesses inlined.

`GesVirtualMachine.runSlice` inlines `executeSlice`, whose switch holds only the frequent, cheap
opcodes; everything else goes through the out-of-line `dispatchColdOpcode`. When the function
grows past an optimizer threshold, Swift stops folding the instruction fetch's bounds check and
calls register and instruction accessors out of line on every instruction
(docs/development/HostDataReadPerformance.md). This gate disassembles `runSlice` in a Release
binary and requires its size within the budget, the cold dispatch call present and none of the
forbidden accessors called out of line. Calls through the symbol stubs are named by the binary's
indirect symbol table. Values hold their payloads as native Swift class references, so the loop
retains and releases them through the native entry points; an unknown-object retain or release
means an `AnyObject` reference crept back (step 15). It runs on macOS, where the budget was measured,
and fails only for Swift 6.4 and later, whose optimizer it was measured with: older compilers leave some
accessors out of line, which the gate then only prints.
"""

import argparse
from pathlib import Path
import platform
import re
import subprocess
import sys

ROOT = Path(__file__).resolve().parent.parent
DEFAULT_BINARY = ROOT / "artifacts/swift/conformance/release/ges-conformance-adapter"
SYMBOL = re.compile(r"\b(\S*GesVirtualMachineC8runSlice7context6budget\S*)$")
# Measured 2354 instructions after the hot/cold split (5290 before); the bounds-check folding
# stopped at about 5300 between 0.5.0 and step 13, so the budget leaves headroom below it.
INSTRUCTION_BUDGET = 3000
REQUIRED_CALLS = ("dispatchColdOpcode",)
FORBIDDEN_CALLS = (
    "_checkSubscript",
    "GesVirtualMachine.value(",
    "GesBytecodeInstruction.",
    "GesInstructionStore.",
    "GesRegisterFile.",
)
# The prologue retains and releases the optional instrumentation observer, a class-constrained
# existential, once per slice before it enters the loop; no other unknown-object call is allowed.
UNKNOWN_OBJECT_LIMITS = {"swift_unknownObjectRetain": 1, "swift_unknownObjectRelease": 1}
INSTRUCTION_LINE = re.compile(r"^\s*[0-9a-f]+:\s")
CALL_LINE = re.compile(r"\bbl\s+(0x[0-9a-f]+)\s+<([^>]+)>")
STUB_LINE = re.compile(r"^0x([0-9a-f]+)\s+\d+\s+_?(\S+)$")


def analyze(disassembly, demangle, stubs=None):
    """Return (instruction count, demangled call targets, errors) for one disassembled function.

    `stubs` maps a stub address to the imported symbol it calls.
    """
    stubs = stubs or {}
    lines = disassembly.splitlines()
    count = sum(1 for line in lines if INSTRUCTION_LINE.match(line))
    targets = [stubs.get(int(match.group(1), 16), match.group(2)) for line in lines for match in [CALL_LINE.search(line)] if match]
    names = demangle(targets)
    errors = []
    if count == 0:
        errors.append("runSlice has no disassembled instructions")
    elif count > INSTRUCTION_BUDGET:
        errors.append(f"runSlice has {count} instructions, budget {INSTRUCTION_BUDGET}")
    for required in REQUIRED_CALLS:
        if not any(required in name for name in names):
            errors.append(f"runSlice does not call {required}")
    for name in sorted(set(names)):
        if any(forbidden in name for forbidden in FORBIDDEN_CALLS):
            errors.append(f"runSlice calls {name} out of line")
    for name, limit in UNKNOWN_OBJECT_LIMITS.items():
        calls = names.count(name)
        if calls > limit:
            errors.append(f"runSlice calls {name} {calls} times, limit {limit}")
    return count, names, errors


def is_measured(version):
    """Whether a `swift --version` names Swift 6.4 or later; an unknown version counts as measured."""
    match = re.search(r"Swift version (\d+)\.(\d+)", version)
    return match is None or (int(match.group(1)), int(match.group(2))) >= (6, 4)


def swift_demangle(symbols):
    if not symbols:
        return []
    process = subprocess.run(["xcrun", "swift-demangle", "--simplified"], input="\n".join(symbols), capture_output=True, text=True, check=True)
    return process.stdout.splitlines()


def disassemble(binary):
    symbols = subprocess.run(["nm", str(binary)], capture_output=True, text=True, check=True).stdout
    names = sorted({match.group(1) for line in symbols.splitlines() for match in [SYMBOL.search(line)] if match and line.split()[-2] in ("t", "T")})
    if len(names) != 1:
        raise ValueError(f"expected one runSlice symbol in {binary}, found {len(names)}")
    process = subprocess.run(["xcrun", "objdump", "-d", "--no-show-raw-insn", f"--disassemble-symbols={names[0]}", str(binary)], capture_output=True, text=True, check=True)
    return process.stdout, stub_symbols(binary)


def stub_symbols(binary):
    """Map each symbol stub address of `binary` to the imported symbol, from `otool -Iv`."""
    table = subprocess.run(["xcrun", "otool", "-Iv", str(binary)], capture_output=True, text=True, check=True).stdout
    stubs, in_stubs = {}, False
    for line in table.splitlines():
        if line.startswith("Indirect symbols for"):
            in_stubs = "__stubs)" in line
        elif in_stubs and (match := STUB_LINE.match(line.strip())):
            stubs[int(match.group(1), 16)] = match.group(2)
    if not stubs:
        raise ValueError(f"no symbol stubs found in {binary}")
    return stubs


def self_test():
    def identity(symbols):
        return list(symbols)

    good = "\n".join(["0000 <runSlice>:", "  10: add x0, x0, #1", "  14: bl 0x20 <GesVirtualMachine.dispatchColdOpcode(_:_:_:)>", "  18: ret"])
    count, _, errors = analyze(good, identity)
    assert count == 3 and errors == [], errors
    bad = good + "\n  1c: bl 0x40 <specialized Array._checkSubscript(_:wasNativeTypeChecked:)>\n  20: bl 0x44 <GesBytecodeInstruction.a.getter>"
    _, _, errors = analyze(bad, identity)
    assert len(errors) == 2 and all("out of line" in error for error in errors), errors
    missing = "\n".join(["0000 <runSlice>:", "  10: ret"])
    _, _, errors = analyze(missing, identity)
    assert errors == ["runSlice does not call dispatchColdOpcode"], errors
    large = "\n".join(["0000 <runSlice>:", "  0: bl 0x20 <GesVirtualMachine.dispatchColdOpcode(_:_:_:)>"] + [f"  {index:x}: nop" for index in range(4, 4 * (INSTRUCTION_BUDGET + 2), 4)])
    _, _, errors = analyze(large, identity)
    assert len(errors) == 1 and "budget" in errors[0], errors
    stubbed = good + "\n  1c: bl 0x90 <_write+0x90>\n  20: bl 0x94 <_write+0x94>\n  24: bl 0x94 <_write+0x94>"
    stubs = {0x90: "swift_unknownObjectRetain", 0x94: "swift_unknownObjectRelease"}
    _, names, errors = analyze(stubbed, identity, stubs)
    assert "swift_unknownObjectRetain" in names and errors == ["runSlice calls swift_unknownObjectRelease 2 times, limit 1"], errors
    assert STUB_LINE.match("0x000000010059e778 105024 _swift_unknownObjectRelease").group(2) == "swift_unknownObjectRelease"
    assert analyze("", identity)[2] == ["runSlice has no disassembled instructions", "runSlice does not call dispatchColdOpcode"]
    assert not is_measured("Apple Swift version 6.1.2 (swiftlang-6.1.2.1.2 clang-1700.0.13.5)")
    assert is_measured("Apple Swift version 6.4 (swiftlang-6.4.0.34.1)") and is_measured("Swift version 7.0-dev") and is_measured("")
    print("verify-swift-dispatch self-test passed")


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("binary", nargs="?", type=Path, default=DEFAULT_BINARY, help="Release binary that links GameEventScriptRuntime")
    parser.add_argument("--self-test", action="store_true", help="check the analysis against synthetic disassembly")
    parser.add_argument("--verbose", action="store_true", help="list the out-of-line call targets")
    arguments = parser.parse_args()
    if arguments.self_test:
        self_test()
        return 0
    if platform.system() != "Darwin":
        print("verify-swift-dispatch: skipped, the budget is measured on macOS")
        return 0
    disassembly, stubs = disassemble(arguments.binary)
    count, names, errors = analyze(disassembly, swift_demangle, stubs)
    if arguments.verbose:
        for name in sorted(set(names)):
            print(f"  {names.count(name):3} {name}")
    if errors:
        for error in errors:
            print(f"verify-swift-dispatch: {error}", file=sys.stderr)
        if is_measured(subprocess.run(["swift", "--version"], capture_output=True, text=True, check=True).stdout):
            return 1
        print("verify-swift-dispatch: reported only, the gate is measured with Swift 6.4 and later")
        return 0
    print(f"verify-swift-dispatch: runSlice {count} instructions (budget {INSTRUCTION_BUDGET}), {len(names)} out-of-line calls")
    return 0


if __name__ == "__main__":
    sys.exit(main())
