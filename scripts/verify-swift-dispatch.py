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
forbidden accessors called out of line. It runs on macOS, where the budget was measured.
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
INSTRUCTION_LINE = re.compile(r"^\s*[0-9a-f]+:\s")
CALL_LINE = re.compile(r"\bbl\s+\S+\s+<([^>]+)>")


def analyze(disassembly, demangle):
    """Return (instruction count, demangled call targets, errors) for one disassembled function."""
    lines = disassembly.splitlines()
    count = sum(1 for line in lines if INSTRUCTION_LINE.match(line))
    targets = [match.group(1) for line in lines for match in [CALL_LINE.search(line)] if match]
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
    return count, names, errors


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
    return process.stdout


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
    assert analyze("", identity)[2] == ["runSlice has no disassembled instructions", "runSlice does not call dispatchColdOpcode"]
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
    count, names, errors = analyze(disassemble(arguments.binary), swift_demangle)
    if arguments.verbose:
        for name in sorted(set(names)):
            print(f"  {names.count(name):3} {name}")
    if errors:
        for error in errors:
            print(f"verify-swift-dispatch: {error}", file=sys.stderr)
        return 1
    print(f"verify-swift-dispatch: runSlice {count} instructions (budget {INSTRUCTION_BUDGET}), {len(names)} out-of-line calls")
    return 0


if __name__ == "__main__":
    sys.exit(main())
