#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Verify the naming rules shared by the C#, Swift and TypeScript library ports.

The rules are summarized in AGENTS.md and detailed in
implementation/PortConventions.md. This gate checks top-level library types, opcode
handler names and handler call sites:

- prefix: only the edge types use `GameEventScript`; every other type uses `Ges`.
- abbreviation: abbreviations are written as words (`Api`, `Vm`), also in
  namespaces and folders.
- only: after the idiomatic mappings, a type exists in both ports' module.
- handler: opcode handlers are named `Execute<OpCode>` (C# private members,
  Swift `execute<OpCode>`), optionally followed by a suffix.
- handler-call: Swift handlers are called only from dispatch and opcode files.
- handler-missing: every opcode has an `Execute<OpCode>` handler in each port,
  except the opcodes DISPATCH_INLINE keeps in dispatch in both ports.
- TypeScript: the client port is a subset. Every name the two packages export
  from their `src/index.ts`, and from the entry points `src/encode.ts` of
  the runtime and `src/lease.ts` of the network, follows the prefix and abbreviation rules and names
  a C# library type (after the idiomatic mappings), unless TYPESCRIPT_ONLY lists
  it with a rationale (`only`). An entry there that is no longer exported, or
  that now matches a C# type, is reported (`allowlist`), and so is an
  `export *`, which would hide names from the check (`export-star`).

Known accepted differences are listed in scripts/port-names-baseline.txt. The
baseline is a ratchet: a new difference fails, and so does a listed difference
that no longer exists. Regenerate it with --update-baseline after deliberately
removing differences.
"""

import argparse
import re
import sys
from dataclasses import dataclass
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
BASELINE = ROOT / "scripts/port-names-baseline.txt"

EDGE_TYPES = {"GameEventScriptHost", "GameEventScriptProgram", "GameEventScriptMessage"}

# (module, C# source root, Swift source root), relative to the repository root.
MODULES = (
    ("Runtime", "implementation/csharp/GameEventScript.Runtime/src", "implementation/swift/GameEventScriptRuntime/Sources"),
    ("Compiler", "implementation/csharp/GameEventScript.Compiler/src", "implementation/swift/GameEventScriptCompiler/Sources"),
    ("Bridge", "implementation/csharp/GameEventScript.CSharpBridge/src", "implementation/swift/GameEventScriptSwiftBridge/Sources"),
    ("Generator", "implementation/csharp/GameEventScript.Generator/src", "implementation/swift/GameEventScriptGenerator/Sources"),
    ("Syntax", "implementation/csharp/GameEventScript.Syntax/src", "implementation/swift/GameEventScriptSyntax/Sources"),
    ("Editing", "implementation/csharp/GameEventScript.Editing/src", "implementation/swift/GameEventScriptEditing/Sources"),
    ("Network", "implementation/csharp/GameEventScript.Network/src", "implementation/swift/GameEventScriptNetwork/Sources"),
    ("Sockets", "implementation/csharp/GameEventScript.Network.Sockets/src", "implementation/swift/GameEventScriptNetworkSockets/Sources"),
)

# Modules of which one port has more so far, each with its reason. A file of this port that declares a type of the other port too is shared, and all
# its types need their counterpart, as every type of the other port does. The entry has to go as soon as no other file is left.
AHEAD = {
    "Editing": ("csharp", "both ports have the formatter; the help of the language server starts in the C# tool and follows with the server of the Swift CLI"),
}

# The TypeScript client packages: (package, public entry point), relative to the repository root.
TYPESCRIPT_PACKAGES = (
    ("runtime", "implementation/typescript/packages/runtime/src/index.ts"),
    ("runtime/encode", "implementation/typescript/packages/runtime/src/encode.ts"),
    ("network", "implementation/typescript/packages/network/src/index.ts"),
    ("network/lease", "implementation/typescript/packages/network/src/lease.ts"),
)

# Deliberate TypeScript names without a C# type of the same name, keyed by (package, name). Temporary
# differences belong in the baseline instead.
TYPESCRIPT_ONLY = {
    ("runtime", "GesError"): "common base class of the port's errors for instanceof checks; C# throws BCL exceptions, Swift has one Error type per area",
    ("runtime", "GesApiError"): "idiomatic mapping as Swift GesApiError: C# throws BCL ArgumentException/InvalidOperationException",
    ("runtime", "GesApiErrorReason"): "string union of GesApiError's reasons; Swift spells them as enum cases",
    ("runtime", "GesMessageError"): "idiomatic mapping as Swift GesMessageError: C# throws BCL argument exceptions",
    ("runtime", "GesMessageErrorReason"): "string union of GesMessageError's reasons; Swift spells them as enum cases",
    ("runtime", "GesSeries"): "data-only descriptor of a built-in Series; C# and Swift keep the Series payload inside GesValue",
    ("runtime", "GesValueJson"): "tree-shakable home of message/value JSON V1; C# GesValue.ToJson/FromJson, Swift json()/init(json:)",
    ("runtime", "GesJsonNode"): "type of a parsed JSON node; C# and Swift parse JSON text internally",
    ("runtime", "GesLayoutHandleKey"): "public reading of the generation layout at run time; the C# Generator's internal GesLayoutHandle holds it as GesLayoutEncoding",
    ("runtime", "GesLayoutHandleType"): "public reading of the generation layout at run time; the C# Generator's internal GesLayoutHandle carries generation-only data",
    ("runtime/encode", "GesSchemaEncoder"): "tree-shakable home of C# GesSchemaValues.Encode in its own entry point, so a client that only receives does not bundle it",
    ("network", "GesNetworkCache"): "client cache of a server-owned store; C# and Swift keep store caches inside the host's store link",
    ("network", "GesStoreChange"): "how a store event changed entries for a GesStoreSource's listeners; hosts report changes through storeUpdated messages",
    ("network", "GesStaticStore"): "client reading of a `ges store export`; servers hold stores in the host",
    ("network", "GesNetworkMessageTransport"): "message-based transport of browsers and Node.js; C# and Swift sockets carry WebSocket messages internally",
    ("network", "GesNetworkMessageTransportState"): "string union of a message transport's states",
    ("network", "GesNetworkMessageConnector"): "connector over any GesNetworkMessageTransport; C# and Swift connect sockets with GesNetworkSocketConnector",
    ("network", "GesNetworkMemoryTransport"): "in-memory message transport pair; C# and Swift tests use GesNetworkPair over the session transport",
    ("network", "GesNetworkWebSocketConnector"): "connector over the platform's global WebSocket; C# and Swift use GesNetworkSocketConnector",
    ("network", "GesNetworkWebSocketTransport"): "message transport over the platform's global WebSocket",
    ("network", "GesNetworkReconnectOptions"): "options object of the GesNetworkReconnect constructor; C# and Swift take the policy's fields as named arguments with defaults",
    ("network", "GesWebSocketLike"): "structural type of the global WebSocket the transport accepts, so tests and Node.js can supply their own",
}

TYPESCRIPT_EXPORT = re.compile(r"\bexport\s+(?:type\s+)?\{(?P<names>[^}]*)\}")
TYPESCRIPT_EXPORT_STAR = re.compile(r"\bexport\s+(?:type\s+)?\*")

# Permanent, deliberate single-port types (normalized names). Temporary
# differences belong in the baseline instead.
PLATFORM_ONLY = {
    ("csharp", "Runtime", "IsExternalInit"): "C# compiler support type for init accessors on netstandard2.1",
    ("csharp", "Compiler", "IsExternalInit"): "C# compiler support type for init accessors on netstandard2.1",
    ("csharp", "Schema", "IsExternalInit"): "C# compiler support type for init accessors on netstandard2.1",
    ("swift", "Schema", "GesSchemaNodeInfo"): "Swift keeps the reference-free GesSchemaNode apart from its names, so the hot path counts no references",
    ("csharp", "Bridge", "IsExternalInit"): "C# compiler support type for init accessors on netstandard2.1",
    ("csharp", "Syntax", "IsExternalInit"): "C# compiler support type for init accessors on netstandard2.1",
    ("csharp", "Runtime", "GesReadOnlyArray"): "idiomatic mapping: Swift exposes [T]",
    ("csharp", "Runtime", "GesValueSlice"): "idiomatic mapping: zero-copy C# list view; Swift exposes [GesValue]",
    ("csharp", "Compiler", "GesProgramBuilderEntry"): "C# 14 static extension container; Swift extends GameEventScriptProgram directly",
    ("csharp", "Syntax", "GesScriptAnalysis"): "what the help for editors reads (AHEAD); it follows with the Swift language server",
    ("csharp", "Syntax", "GesQuantityUnits"): "C# extension container: C# enums cannot declare the members Swift GesQuantityUnit has",
    ("csharp", "Compiler", "GesTokenValues"): "C# extension container for token numbers; Swift reads them through GesCompilerSupport",
    ("swift", "Editing", "GesTextBytes"): "the formatter reads UTF-8 bytes; C# reads characters through GesText and GesEditTokens",
    ("swift", "Runtime", "GesValueError"): "idiomatic mapping: C# throws BCL argument exceptions for invalid values",
    ("swift", "Runtime", "GesApiError"): "idiomatic mapping: C# throws BCL ArgumentException/InvalidOperationException",
    ("swift", "Runtime", "GesMessageError"): "idiomatic mapping: C# throws BCL argument exceptions for invalid message input",
    ("swift", "Syntax", "GesHighlightingError"): "idiomatic mapping: C# throws BCL argument exceptions for invalid input",
    ("swift", "Runtime", "GesCompilerSupport"): "idiomatic mapping: @_spi(Compiler) surface; C# uses InternalsVisibleTo",
    ("csharp", "Bridge", "GesBridgeContextExtensions"): "C# extension-method container; Swift extends GesContext directly",
    ("csharp", "Bridge", "GesBridgeHostExtensions"): "C# extension-method container; Swift extends GameEventScriptHost directly",
    ("csharp", "Bridge", "GesBridgeMessage"): "C# tuple/dictionary message factories; Swift extends GameEventScriptMessage directly",
    ("csharp", "Bridge", "GesBridgeExtensionRegistryBuilder"): "C# incremental Reflection registration; Swift registries take closures in init",
    ("csharp", "Bridge", "GesBridgeOverlayExtensionRegistry"): "C# builder fallback implementation; Swift registry init takes the fallback",
    ("csharp", "Bridge", "GesBridgeDispatcher"): "C# worker-thread pump; Swift uses Dispatch",
    ("csharp", "Bridge", "GesBridgeExternalFieldBinding"): "C# Reflection field binding; Swift uses GesBridgeFieldBinding<Root>",
    ("csharp", "Bridge", "GesBridgeExternalTypeBinding"): "C# Reflection type binding; Swift uses GesBridgeTypeBinding<Root>",
    ("csharp", "Bridge", "GesBridgeExternalValue"): "C# CLR object wrapper; the Swift wrapper is file-private",
    ("csharp", "Bridge", "GesBridgeValueConverter"): "C# CLR value conversion for Reflection bindings",
    ("csharp", "Bridge", "GesExtension"): "C# attribute for Reflection-registered extensions; Swift registers closures",
    ("csharp", "Bridge", "GesFunction"): "C# attribute for Reflection-registered extensions; Swift registers closures",
    ("csharp", "Bridge", "GesParam"): "C# attribute for Reflection-bound constructor parameters; Swift uses explicit bindings",
    ("swift", "Bridge", "GesBridgeAnyTypeBinding"): "Swift type-erased descriptor; C# binds through Reflection",
    ("swift", "Bridge", "GesBridgeConstructorBinding"): "Swift explicit constructor descriptor; C# binds through Reflection",
    ("swift", "Bridge", "GesBridgeFieldBinding"): "Swift explicit KeyPath field descriptor; C# binds through Reflection",
    ("swift", "Bridge", "GesBridgeTypeBinding"): "Swift explicit type descriptor; C# binds through Reflection",
    ("swift", "Bridge", "GesBridgeExtension"): "Swift closure-backed extension; C# uses attributed methods",
    ("swift", "Bridge", "GesBridgeConversionError"): "Swift conversion error; C# throws BCL exceptions",
    ("swift", "Bridge", "GesBridgeValueConvertible"): "Swift protocol for native conversion; C# converts CLR values by Reflection",
    ("swift", "Bridge", "GesBridgeHostRunnerRegistration"): "Swift runner-gated handle; C# runner returns GesProgramInstance",
    ("swift", "Bridge", "GesBridgeMacroPlugin"): "Swift macro compiler plugin entry point",
    ("swift", "Bridge", "GesTypeMacro"): "Swift macro implementation; C# uses Reflection on attributes",
    ("swift", "Bridge", "GesFieldMacro"): "Swift macro implementation; C# uses Reflection on attributes",
    ("swift", "Bridge", "GesConstructMacro"): "Swift macro implementation; C# uses Reflection on attributes",
    ("swift", "Bridge", "GesExtensionMacro"): "Swift macro implementation; C# uses Reflection on attributes",
    ("swift", "Bridge", "GesFunctionMacro"): "Swift macro implementation; C# uses Reflection on attributes",
    ("swift", "Network", "GesNetworkSha256"): "Swift SHA-256 without Foundation/CryptoKit; C# uses the BCL HMACSHA256",
    ("swift", "Network", "GesNetworkHmacSha256"): "Swift HMAC-SHA256 without Foundation/CryptoKit; C# uses the BCL HMACSHA256",
    ("swift", "Sockets", "GesNetworkSocketClientUpgradeHandler"): "SwiftNIO client upgrade handler; C# uses ClientWebSocket",
    ("swift", "Sockets", "GesNetworkSocketEndpoint"): "Swift ws/wss URL parsing; C# uses System.Uri",
    ("swift", "Sockets", "GesNetworkSocketError"): "idiomatic mapping: C# ClientWebSocket throws WebSocketException for refused upgrades",
    ("swift", "Sockets", "GesNetworkSocketGateHandler"): "SwiftNIO pipeline internals; C# uses TcpListener, Stream and WebSocket.CreateFromStream",
    ("swift", "Sockets", "GesNetworkSocketInbox"): "SwiftNIO pipeline internals; C# uses TcpListener, Stream and WebSocket.CreateFromStream",
    ("swift", "Sockets", "GesNetworkSocketQueue"): "SwiftNIO pipeline internals; C# uses TcpListener, Stream and WebSocket.CreateFromStream",
    ("swift", "Sockets", "GesNetworkSocketServerUpgradeHandler"): "SwiftNIO server upgrade handler; C# answers the upgrade in GesNetworkSocketListener.Answer",
    ("swift", "Sockets", "GesNetworkSocketStreamHandler"): "SwiftNIO pipeline internals; C# uses TcpListener, Stream and WebSocket.CreateFromStream",
    ("swift", "Sockets", "GesNetworkSocketUpgrade"): "Swift RFC 6455 upgrade helpers; C# keeps them in GesNetworkSocketListener",
    ("swift", "Sockets", "GesNetworkSocketWebSocketHandler"): "SwiftNIO pipeline internals; C# uses TcpListener, Stream and WebSocket.CreateFromStream",
}

# Opcodes both ports deliberately execute in dispatch without an `Execute<OpCode>` handler: trivial loads, jumps,
# stages and returns, and families that dispatch shares through one helper with an operand (sends, random scopes,
# calls, constructors). Every other opcode needs a handler in each port.
DISPATCH_INLINE = frozenset({
    "Call", "ConstructData", "CreateRangeIteratorShort", "CreateRecord", "Default", "HasValue", "IsEmpty",
    "IteratorCreateOrJump", "Nop", "ParseLiteral", "RegisterLocals", "ReturnValue", "ReturnVoid", "SplitText",
    "EmitAfter", "EmitInstant", "EmitMessage", "EmitMessageValue", "EmitMessageValueWithTags", "EmitMessageWithTags", "EmitNamed",
    "PublishAfter", "PublishInstant", "PublishMessage", "PublishMessageValue", "PublishMessageValueWithTags",
    "PublishMessageWithTags", "PublishNamed",
    "Jump", "JumpIfFalse", "JumpIfNotTrue", "JumpIfNothing", "JumpIfTrue",
    "LoadFalse", "LoadFloat", "LoadInteger", "LoadNothing", "LoadPercentage", "LoadTag", "LoadText", "LoadTrue",
    "RandomPop", "RandomPush", "RandomPushConstant",
    "StageFalse", "StageFloat", "StageInteger", "StageNothing", "StagePercentage", "StageRegister", "StageTag", "StageText",
    "StageTrue",
})

# Technical types exempt from the prefix rule.
PREFIX_EXEMPT = {"IsExternalInit"}

# Capital runs that are accepted as words. `UInt16` and `CSharp` need no entry:
# the last capital of a run starts the next word, leaving a single letter.
ABBREVIATION_ALLOWED = set()

CSHARP_SKIP_DIRS = {"bin", "obj"}
SWIFT_SKIP_DIRS = {".build"}

CSHARP_TYPE = re.compile(
    r"^(?P<mods>(?:(?:public|internal|private|protected|file|static|sealed|abstract|readonly|partial|unsafe|ref|new)\s+)*)"
    r"(?:record\s+(?:struct|class)\s+|record\s+|class\s+|struct\s+|interface\s+|enum\s+|delegate\s+[\w<>\[\],?. ]+\s+)"
    r"(?P<name>[A-Za-z_]\w*)"
)
SWIFT_TYPE = re.compile(
    r"^(?P<mods>(?:@\w+(?:\([^)]*\))?\s+)*(?:(?:public|internal|package|fileprivate|private|open|final|indirect)\s+)*)"
    r"(?P<kind>class|struct|enum|protocol|actor|typealias|macro)\s+(?P<name>[A-Za-z_]\w*)"
)
CSHARP_NAMESPACE = re.compile(r"^\s*namespace\s+([\w.]+)", re.M)
CSHARP_EXTENSION_HANDLER = re.compile(r"static\s+void\s+(?P<name>\w+)\s*\(\s*this\s+GesVirtualMachine\b")
# Any return type counts, including nested generics and tuples, so a value-returning handler cannot escape the rule;
# statement keywords are no type.
CSHARP_EXECUTE = re.compile(
    r"^\s*(?P<mods>(?:\w+\s+)*?)(?:\([^()]*\)|(?!(?:return|await|throw|else|new|yield)\b)[\w.]+(?:<(?:[^<>()]|<(?:[^<>()]|<[^<>()]*>)*>)*>)?)\??(?:\[\])*\s+(?P<name>Execute[A-Z]\w*)\s*\(",
    re.M,
)
SWIFT_EXECUTE_DECL = re.compile(r"\bfunc\s+(?P<name>execute[A-Z]\w*)\s*[(<]")
SWIFT_EXECUTE_CALL = re.compile(r"(?<!func )\b(?P<name>execute[A-Z]\w*)\s*\(")
OPCODE_ENUM = re.compile(r"enum\s+(?:GameEventScript|Ges)BytecodeOpCode\b[^{]*\{(?P<body>[^}]*)\}", re.S)


@dataclass(frozen=True)
class Declaration:
    port: str
    module: str
    name: str
    path: str


def source_files(root, suffix, skip_dirs):
    if not root.is_dir():
        return []
    return sorted(
        path for path in root.rglob("*" + suffix)
        if not any(part in skip_dirs for part in path.relative_to(root).parts)
    )


def strip_comments(text):
    text = re.sub(r"/\*.*?\*/", lambda match: "\n" * match.group(0).count("\n"), text, flags=re.S)
    return re.sub(r"//[^\n]*", "", text)


def csharp_types(text):
    """Top-level C# type names; file-scoped namespaces keep them at column 0."""
    names = []
    block_namespace = re.search(r"^namespace\s+[\w.]+\s*\{", text, re.M) is not None
    for line in strip_comments(text).splitlines():
        candidate = line[4:] if block_namespace and line.startswith("    ") and not line.startswith("     ") else line
        if candidate[:1].isspace():
            continue
        match = CSHARP_TYPE.match(candidate)
        if match and not re.search(r"\b(private|file)\b", match["mods"]):
            names.append(match["name"])
    return names


def swift_types(text):
    """Top-level Swift type names; swift-format indents each enclosing `#if` by four spaces."""
    names = []
    depth = 0
    for line in strip_comments(text).splitlines():
        directive = line.strip()
        if directive.startswith("#if"):
            depth += 1
            continue
        if directive.startswith("#endif"):
            depth = max(depth - 1, 0)
            continue
        indent = " " * (4 * depth)
        if not line.startswith(indent) or line[len(indent):len(indent) + 1].isspace():
            continue
        line = line[len(indent):]
        match = SWIFT_TYPE.match(line)
        if match and not re.search(r"\b(private|fileprivate)\b", match["mods"]):
            names.append(match["name"])
    return names


def normalize(port, name):
    """Apply the idiomatic mappings so corresponding names compare equal."""
    if port == "csharp":
        if re.match(r"I(Ges|GameEventScript)[A-Z]", name):
            name = name[1:]
        if name.endswith("Attribute") and name != "Attribute":
            name = name[: -len("Attribute")]
        if name.endswith("Exception"):
            name = name[: -len("Exception")] + "Error"
    return name


def abbreviation(name):
    """Return the first capital-letter abbreviation (two or more letters) in a name."""
    for match in re.finditer(r"[A-Z]{2,}", name):
        run = match.group(0)
        end = match.end()
        word = run[:-1] if end < len(name) and name[end].islower() else run
        if len(word) >= 2 and word not in ABBREVIATION_ALLOWED:
            return word
    return None


def prefix_violation(name):
    if name in EDGE_TYPES or name in PREFIX_EXEMPT:
        return False
    base = name[1:] if re.match(r"I(Ges|GameEventScript)[A-Z]", name) else name
    return not (base.startswith("Ges") and (len(base) == 3 or base[3].isupper()))


def opcode_names(root):
    for path in source_files(root / "implementation/csharp/GameEventScript.Runtime/src", ".cs", CSHARP_SKIP_DIRS):
        match = OPCODE_ENUM.search(strip_comments(path.read_text(encoding="utf-8")))
        if match:
            return sorted(re.findall(r"^\s*(\w+)\s*=", match["body"], re.M), key=len, reverse=True)
    raise RuntimeError("Missing bytecode opcode enum in the C# Runtime")


def handler_opcode(name, prefix, opcodes):
    """The opcode a handler name executes (opcodes sorted longest first), or None."""
    if not name.startswith(prefix):
        return None
    rest = name[len(prefix):]
    for opcode in opcodes:
        if rest.startswith(opcode) and (len(rest) == len(opcode) or rest[len(opcode)].isupper() or rest[len(opcode)].isdigit()):
            return opcode
    return None


def handler_matches(name, prefix, opcodes):
    return handler_opcode(name, prefix, opcodes) is not None


def collect(root):
    """Return the set of findings as (category, port, module, detail) tuples."""
    findings = set()
    declarations = []
    for module, csharp_root, swift_root in MODULES:
        for port, base, suffix, skip, extract in (
            ("csharp", root / csharp_root, ".cs", CSHARP_SKIP_DIRS, csharp_types),
            ("swift", root / swift_root, ".swift", SWIFT_SKIP_DIRS, swift_types),
        ):
            for path in source_files(base, suffix, skip):
                relative = path.relative_to(root).as_posix()
                text = path.read_text(encoding="utf-8")
                for name in extract(text):
                    declarations.append(Declaration(port, module, name, relative))
                for part in path.relative_to(base).parent.parts:
                    word = abbreviation(part)
                    if word:
                        findings.add(("abbreviation", port, module, "folder " + part))
                if port == "csharp":
                    for namespace in CSHARP_NAMESPACE.findall(strip_comments(text)):
                        for part in namespace.split("."):
                            if abbreviation(part):
                                findings.add(("abbreviation", port, module, "namespace " + namespace))

    for declaration in declarations:
        if declaration.name in PREFIX_EXEMPT:
            continue
        if prefix_violation(declaration.name):
            findings.add(("prefix", declaration.port, declaration.module, declaration.name))
        if abbreviation(declaration.name):
            findings.add(("abbreviation", declaration.port, declaration.module, declaration.name))

    for module, _, _ in MODULES:
        own = [declaration for declaration in declarations if declaration.module == module]
        names = {port: {normalize(port, d.name) for d in own if d.port == port} for port in ("csharp", "swift")}
        if module in AHEAD:
            port = AHEAD[module][0]
            ahead = [d for d in own if d.port == port]
            shared = {d.path for d in ahead if normalize(port, d.name) in names["swift" if port == "csharp" else "csharp"]}
            if ahead and all(d.path in shared for d in ahead):
                findings.add(("only", port, module, "the module, which both ports have completely now; remove it from AHEAD"))
            unshared = {normalize(port, d.name) for d in ahead if d.path not in shared}
            names[port] -= unshared - {normalize(port, d.name) for d in ahead if d.path in shared}
        for port, other in (("csharp", "swift"), ("swift", "csharp")):
            for name in names[port] - names[other]:
                if (port, module, name) not in PLATFORM_ONLY:
                    findings.add(("only", port, module, name))

    findings |= typescript_findings(root, declarations)
    findings |= handler_findings(root)
    return findings


def typescript_exports(text):
    """The names a TypeScript entry point exports by name, and whether it uses `export *`."""
    text = strip_comments(text)
    names = []
    for match in TYPESCRIPT_EXPORT.finditer(text):
        for item in match["names"].split(","):
            item = re.sub(r"^type\s+", "", item.strip())
            if item:
                names.append(item.split(" as ")[-1].strip())
    return names, TYPESCRIPT_EXPORT_STAR.search(text) is not None


def typescript_findings(root, declarations):
    """Check the exported names of the TypeScript client packages against the C# library types."""
    findings = set()
    csharp = {normalize("csharp", d.name) for d in declarations if d.port == "csharp"}
    for package, entry in TYPESCRIPT_PACKAGES:
        path = root / entry
        if not path.is_file():
            continue
        names, star = typescript_exports(path.read_text(encoding="utf-8"))
        if star:
            findings.add(("export-star", "typescript", package, entry))
        for name in names:
            if prefix_violation(name):
                findings.add(("prefix", "typescript", package, name))
            if abbreviation(name):
                findings.add(("abbreviation", "typescript", package, name))
            if name not in csharp and (package, name) not in TYPESCRIPT_ONLY:
                findings.add(("only", "typescript", package, name))
        for listed_package, name in TYPESCRIPT_ONLY:
            if listed_package == package and (name not in names or name in csharp):
                findings.add(("allowlist", "typescript", package, name))
    return findings


def handler_findings(root):
    findings = set()
    opcodes = opcode_names(root)
    csharp_root = root / "implementation/csharp/GameEventScript.Runtime/src"
    covered = {"csharp": set(), "swift": set()}
    for path in source_files(csharp_root, ".cs", CSHARP_SKIP_DIRS):
        text = strip_comments(path.read_text(encoding="utf-8"))
        for match in CSHARP_EXTENSION_HANDLER.finditer(text):
            findings.add(("handler", "csharp", "Runtime", match["name"] + " (extension method)"))
        for match in CSHARP_EXECUTE.finditer(text):
            covered["csharp"].add(handler_opcode(match["name"], "Execute", opcodes))
            if not handler_matches(match["name"], "Execute", opcodes):
                findings.add(("handler", "csharp", "Runtime", match["name"]))
            if "private" not in match["mods"].split():
                findings.add(("handler", "csharp", "Runtime", match["name"] + " (not private)"))

    swift_root = root / "implementation/swift/GameEventScriptRuntime/Sources"
    swift_opcodes = [opcode[0].upper() + opcode[1:] for opcode in opcodes]
    for path in source_files(swift_root, ".swift", SWIFT_SKIP_DIRS):
        relative = path.relative_to(swift_root).as_posix()
        text = strip_comments(path.read_text(encoding="utf-8"))
        for match in SWIFT_EXECUTE_DECL.finditer(text):
            opcode = handler_opcode(match["name"], "execute", swift_opcodes)
            covered["swift"].add(opcode[0].lower() + opcode[1:] if opcode else None)
            if not handler_matches(match["name"], "execute", swift_opcodes):
                findings.add(("handler", "swift", "Runtime", match["name"]))
        allowed_caller = relative.endswith("/VirtualMachineDispatch.swift") or "/Opcodes/" in "/" + relative
        if not allowed_caller:
            for match in SWIFT_EXECUTE_CALL.finditer(text):
                findings.add(("handler-call", "swift", "Runtime", f"{match['name']} in {path.name}"))
    for port, names in covered.items():
        for opcode in opcodes:
            if opcode not in DISPATCH_INLINE and (opcode if port == "csharp" else opcode[0].lower() + opcode[1:]) not in names:
                findings.add(("handler-missing", port, "Runtime", opcode))
    return findings


def format_finding(finding):
    return "\t".join(finding)


def read_baseline(path):
    if not path.exists():
        return set()
    entries = set()
    for line in path.read_text(encoding="utf-8").splitlines():
        if line and not line.startswith("#"):
            parts = line.split("\t")
            if len(parts) != 4:
                raise RuntimeError(f"Malformed baseline line: {line!r}")
            entries.add(tuple(parts))
    return entries


def write_baseline(path, findings):
    header = [
        "# Copyright 2026 Stephan Schlöpke",
        "# SPDX-License-Identifier: Apache-2.0",
        "#",
        "# Known C#/Swift/TypeScript naming differences (implementation/PortConventions.md).",
        "# Generated by scripts/verify-port-names.py --update-baseline.",
        "# Format: category<TAB>port<TAB>module<TAB>detail",
    ]
    lines = sorted(format_finding(finding) for finding in findings)
    path.write_text("\n".join(header + lines) + "\n", encoding="utf-8")


def verify(root, baseline_path):
    """Return (new findings, stale baseline entries)."""
    findings = collect(root)
    baseline = read_baseline(baseline_path)
    return sorted(findings - baseline), sorted(baseline - findings)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--root", type=Path, default=ROOT)
    parser.add_argument("--baseline", type=Path, default=BASELINE)
    parser.add_argument("--update-baseline", action="store_true", help="Rewrite the baseline from the current sources")
    parser.add_argument("--list", action="store_true", help="Print all current findings, including baselined ones")
    args = parser.parse_args(argv)

    if args.update_baseline:
        findings = collect(args.root)
        write_baseline(args.baseline, findings)
        print(f"Wrote {len(findings)} baseline entries to {args.baseline}")
        return 0
    if args.list:
        for finding in sorted(collect(args.root)):
            print(format_finding(finding))
        return 0

    new, stale = verify(args.root, args.baseline)
    for finding in new:
        print("new difference: " + format_finding(finding), file=sys.stderr)
    for finding in stale:
        print("resolved difference still in baseline: " + format_finding(finding), file=sys.stderr)
    if new or stale:
        print("Fix the naming, or run scripts/verify-port-names.py --update-baseline after a deliberate change.", file=sys.stderr)
        return 1
    print(f"Port names verified ({len(read_baseline(args.baseline))} baselined differences remain).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
