#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Checks the language server of a CLI, `ges lsp`, over its standard streams (specs/LanguageServer.md).

- protocol: the life of a server, its errors, positions, unsaved texts, how it finds build files and what it says about files without one, and its help at a place
- build: every project of test-cli-build.py and seeded broken variants of it, given to the server as unsaved texts, give the findings of
  `ges build --check --keep-going`
- typing: files typed in pieces give what a fresh server gives for the finished texts
- client: the packaged VS Code extension with its real client library shows the findings of the server (needs Node.js)
- mutants: seeded broken sources neither end the server nor make it point outside a text, also in what it answers about a place

`--project DIR` compares server and build for a project of your own, which it only reads: the build runs in a copy of its sources.
`--self-test` qualifies the comparison with negative controls and starts no server.

Usage: test-lsp.py [--quick] [--mutants N] [--variants N] [--seed N] [--project DIR ...] [--self-test] [<executable> [prefix arguments ...]]
"""
import argparse
import importlib.util
import os
from pathlib import Path
import random
import re
import shutil
import subprocess
import sys
import time
import zipfile

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "scripts"))
from lsp_client import LspClient, LspError, SEVERITIES, path_of, units, uri_of  # noqa: E402
from verification_workspace import verification_workspace  # noqa: E402

TOOL = ROOT / "artifacts/csharp/tool/bin/Release/net8.0/GameEventScript.Tool.dll"
SOURCES = (".ges", ".gess", ".gesd")
HEADER = "// Copyright 2026 Stephan Schlöpke\n// SPDX-License-Identifier: Apache-2.0\n"
SUFFIX = re.compile(r" \((?:set|scripts|compile|documents) [A-Za-z0-9_]+(?: in [^,()]+)?(?:, (?:set|scripts|compile|documents) [A-Za-z0-9_]+(?: in [^,()]+)?)*\)$")
PLACED = re.compile(r"^(?P<path>.+?)\((?P<line>\d+),(?P<column>\d+)\): (?P<severity>error|warning) (?P<code>[a-zA-Z]+\.[a-zA-Z]+): (?P<text>.*)$")
UNPLACED = re.compile(r"^(?:(?P<path>.+?): )?(?P<severity>error|warning) (?P<code>[a-zA-Z]+\.[a-zA-Z]+): (?P<text>.*)$")
STEP = re.compile(r"^\s*(generate|layout|hash|schemas|documents|scripts|compile|export|headers) #([A-Za-z0-9_]+)(.*)$", re.MULTILINE)


class Failure(Exception):
    pass


def expect(actual, expected, what):
    if actual != expected:
        raise Failure(f"{what}:\n  expected {expected!r}\n  actual   {actual!r}")


# --- places

def place(text, position):
    """The one-based line and scalar column of a protocol position, as the commands write it."""
    lines = re.split(r"\r\n|\r|\n", text)
    line = lines[position["line"]]
    before = line.encode("utf-16-le", "surrogatepass")[:position["character"] * 2].decode("utf-16-le", "surrogatepass")
    return position["line"] + 1, len(before) + 1 - (1 if position["line"] == 0 and before.startswith("\ufeff") else 0)


def check_ranges(text, findings):
    lines = [units(line) for line in re.split(r"\r\n|\r|\n", text)]
    for finding in findings:
        start, end = finding["range"]["start"], finding["range"]["end"]
        for position in (start, end):
            if not (0 <= position["line"] < len(lines) and 0 <= position["character"] <= lines[position["line"]]):
                raise Failure(f"A finding stands outside its text: {finding}")
        if (start["line"], start["character"]) > (end["line"], end["character"]):
            raise Failure(f"A range ends before it starts: {finding}")


# --- comparison with the build

def build_findings(output, root):
    """The findings `ges build` printed, as (file, line, column, severity, code, text); those of `imports` and `open` name the build file."""
    found = set()
    lists = set()
    for line in output.split("\n"):
        match = PLACED.match(line) or UNPLACED.match(line)
        # What generated code, exports and their files are is the work of a step, not a finding in a source.
        if not match or match["code"] in ("cli.outdated", "build.stepFailed") or "is no store file; a store file starts" in match["text"]:
            continue
        values = match.groupdict()
        if values["path"] in ("imports", "open"):
            lists.add((values["severity"], values["code"], values["text"]))
            continue
        path = values["path"]
        found.add((None if path is None else os.path.relpath(os.path.join(root, path), root), int(values.get("line") or 1), int(values.get("column") or 1), values["severity"], values["code"], values["text"]))
    return found, lists


def server_findings(client, root, read):
    """The findings of the server in the same form. A text that quotes a line break counts up to it, because the build prints it as lines."""
    found = set()
    for uri, findings in client.findings.items():
        path = os.path.relpath(path_of(uri), root)
        text = client.texts.get(uri)
        if text is None:
            text = read(path)
        check_ranges(text, findings)
        for finding in findings:
            if finding["severity"] == 3:
                continue
            line, column = place(text, finding["range"]["start"])
            found.add((path, line, column, SEVERITIES[finding["severity"]], finding["code"], re.split(r"\r?\n", SUFFIX.sub("", finding["message"]))[0]))
    return found


def differences(build, lists, server, uncertain, is_partial):
    """What is wrong with the server's findings. Files in `uncertain` are checked with older schemas, which no build does; of a build that
    ended early only what it found has to be there."""
    problems = []
    server_lists = {(severity, code, text) for path, _, _, severity, code, text in server if path == "build.gesd"}
    for entry in sorted(lists - server_lists):
        problems.append(f"missing at imports or open: {entry}")
    build = {entry for entry in build if entry[0] not in uncertain}
    extra = {entry for entry in server if entry[0] not in uncertain} - build
    extra = {entry for entry in extra if not (entry[0] == "build.gesd" and entry[3:] in lists)}
    # An unreadable file has no path of its own in the build's line.
    unnamed = {entry[3:] for entry in build if entry[0] is None}
    for entry in sorted((entry for entry in build - server if entry[0] is not None), key=str):
        problems.append(f"missing: {entry}")
    for entry in sorted(unnamed - {entry[3:] for entry in server}):
        problems.append(f"missing: {entry}")
    if not is_partial:
        for entry in sorted(extra, key=str):
            if entry[3:] not in unnamed:
                problems.append(f"only from the server: {entry}")
    return problems


def sources_of(folder):
    return sorted(path for path in Path(folder).rglob("*") if path.suffix in SOURCES and path.is_file() and not any(part.startswith(".") for part in path.relative_to(folder).parts))


def compare(command, client, folder, texts, build_folder, environment=None):
    """Compares the server, which has `texts` open for the files below `folder`, with the build of the same texts in `build_folder`."""
    source = texts.get("build.gesd", "")
    steps = list(STEP.finditer(source))
    bodies = [source[match.start():steps[index + 1].start() if index + 1 < len(steps) else len(source)] for index, match in enumerate(steps)]
    names = [match[2] for match, body in zip(steps, bodies) if not (match[1] == "headers" and "tracked: true" in body)]
    run = subprocess.run([*command, "build", *names, "--check", "--keep-going"], cwd=build_folder, capture_output=True, text=True, encoding="utf-8", env={**os.environ, **(environment or {})}, stdin=subprocess.DEVNULL)
    if "build.unknownTarget" in run.stderr:
        run = subprocess.run([*command, "build", "--check", "--keep-going"], cwd=build_folder, capture_output=True, text=True, encoding="utf-8", env={**os.environ, **(environment or {})}, stdin=subprocess.DEVNULL)
    if not run.stdout.startswith("Check ") and not build_findings(run.stderr, build_folder)[0]:
        raise Failure(f"The build of {build_folder} gave no answer:\n{run.stdout}{run.stderr}")
    client.settle()
    build, lists = build_findings(run.stderr, build_folder)
    # Run and copy steps are the build's own business, which alone has no other step to ask for.
    build = {entry for entry in build if (entry[0] is None or entry[0].endswith(SOURCES)) and (names or entry[4] != "build.noMatch")}
    # The server does not look for the files of a headers step: it may need git for them, and they can be the whole repository.
    for match, body in zip(steps, bodies):
        if match[1] == "headers":
            first = source[:match.start(1)].count("\n") + 1
            build = {entry for entry in build if not (entry[4] == "build.noMatch" and first <= entry[1] <= first + body.count("\n"))}
    server = server_findings(client, folder, lambda path: (Path(folder) / path).read_text(encoding="utf-8", newline=""))
    uncertain = {os.path.relpath(path_of(uri), folder) for uri, status in client.status.items() if status["state"] in ("schemaErrors", "buildErrors", "noStep") and Path(path_of(uri)).name not in ("build.gesd", "build.local.gesd")
                 and not (path_of(uri).endswith(".gess") and status["state"] == "schemaErrors")}
    # A build that reports errors of its file, a file that is missing or steps of another system checks less than the editor shows.
    is_partial = not run.stdout.startswith("Check ") or any(entry[4] == "build.noMatch" for entry in build) or "systems:" in source
    # So are the entries of `imports` and `open`, which stand in the build file.
    if any(status["state"] == "schemaErrors" for status in client.status.values()):
        server = {entry for entry in server if not (entry[0] == "build.gesd" and entry[4].startswith(("validate.", "parse.")) and entry[3:] not in lists)}
    # The editor also shows errors of the schemas of a set that no step asks for.
    if set(re.findall(r"\bset #(\w+)", source)) - set(re.findall(r"\bset: (\w+)", source)):
        server = {entry for entry in server if not entry[0].endswith(".gess") or entry in build}
    return differences(build, lists, server, uncertain, is_partial), len(build) + len(lists)


def load_build_cases():
    specification = importlib.util.spec_from_file_location("test_cli_build", ROOT / "scripts/test-cli-build.py")
    module = importlib.util.module_from_spec(specification)
    specification.loader.exec_module(module)
    projects = {}
    for case in module.CASES:
        name, files = case[0], case[1]
        if isinstance(files, Path):
            texts = {str(path.relative_to(files)): path.read_text(encoding="utf-8", newline="") for path in sources_of(files)} if files.is_dir() else {}
            others = {}
        else:
            texts = {path: text for path, text in files.items() if isinstance(text, str) and path.endswith(SOURCES)}
            others = {path: text for path, text in files.items() if path not in texts}
        if "build.gesd" in texts and sum(map(len, texts.values())) < 500_000:
            projects[name] = (texts, others)
    return projects


WORDS = ["", "x", ":", ",", "{", "}", "]", "'", "\n", " as ", "#nope", ":Nope", "1m", "be", "emit ", "@", "é", "😀"]


def mutate(text, chance):
    """A text with a few small changes."""
    for _ in range(chance.choice([1, 1, 1, 2, 3])):
        start = chance.randrange(len(text) + 1)
        kind = chance.randrange(4)
        if kind == 0:
            text = text[:start] + text[start + chance.randrange(1, 6):]
        elif kind == 1:
            text = text[:start] + chance.choice(WORDS) + text[start:]
        elif kind == 2:
            lines = text.split("\n")
            lines.pop(chance.randrange(len(lines)))
            text = "\n".join(lines)
        else:
            words = [match.span() for match in re.finditer(r"[A-Za-z_]+", text)]
            if words:
                first, last = chance.choice(words)
                text = text[:first] + chance.choice(["Nope", "x1", "drone", text[first:last][::-1]]) + text[last:]
    return text


def put(folder, texts):
    for path, text in texts.items():
        target = folder / path
        target.parent.mkdir(parents=True, exist_ok=True)
        if isinstance(text, bytes):
            target.write_bytes(text)
        else:
            target.write_bytes(text.encode("utf-8", "surrogatepass"))


def build_checks(command, workspace, variants, quick, seed):
    projects = load_build_cases()
    chance = random.Random(seed)
    count = found = 0
    for name, (texts, others) in projects.items():
        if quick and name not in ("game", "import-errors", "imports", "invalid", "parameters", "schema-errors", "names", "messages"):
            continue
        folder = workspace / "build" / name / "server"
        built = workspace / "build" / name / "built"
        for target in (folder, built):
            put(target, texts)
            put(target, {path: text for path, text in others.items() if isinstance(text, (str, bytes))})
        with LspClient(command, [folder], delay=0) as client:
            uris = {path: client.open(folder / path) for path in texts}
            for variant in range(variants + 1):
                changed = dict(texts)
                if variant:
                    for path in chance.sample(sorted(texts), min(len(texts), chance.choice([1, 1, 2]))):
                        changed[path] = mutate(texts[path], chance)
                    put(built, changed)
                    for path, text in changed.items():
                        if client.texts[uris[path]] != text:
                            client.change(uris[path], text)
                problems, number = compare(command, client, folder, changed, built)
                count += 1
                found += number
                if problems:
                    kept = workspace / "build" / name / "failed"
                    shutil.rmtree(kept, ignore_errors=True)
                    put(kept, changed)
                    raise Failure(f"{name}, variant {variant}, differs from the build (texts in {kept}):\n  " + "\n  ".join(problems[:20]))
            fail_on_errors(client)
    expect(found > 0, True, "The build finds something")
    return f"{count} texts of {len(projects) if not quick else 8} projects, {found} findings of the build"


def fail_on_errors(client):
    wrong = [line for line in client.errors if line.startswith("error lsp.")]
    if wrong:
        raise Failure("The server had an error of its own:\n  " + "\n  ".join(client.errors[:30]))


# --- typing

def typing_checks(command, workspace, quick):
    projects = load_build_cases()
    chance = random.Random(11)
    count = 0
    for name in ("game", "imports") if quick else ("game", "imports", "names", "messages", "schema-errors"):
        texts, _ = projects[name]
        folder = workspace / "typing" / name
        put(folder, texts)
        finished = {path: text if index % 2 == 0 or path == "build.gesd" else mutate(text, chance) for index, (path, text) in enumerate(texts.items())}
        with LspClient(command, [folder], delay=0) as client:
            for path, text in finished.items():
                uri = client.open(folder / path, "")
                typed = ""
                position = {"line": 0, "character": 0}
                while len(typed) < len(text):
                    size = 1 if not quick or chance.random() < 0.3 else chance.randrange(1, 12)
                    piece = text[len(typed):len(typed) + size]
                    # A CRLF is one key.
                    if piece.endswith("\r") and text[len(typed) + size:len(typed) + size + 1] == "\n":
                        piece += "\n"
                    typed += piece
                    client.change(uri, typed, [{"range": {"start": position, "end": position}, "text": piece}])
                    lines = re.split(r"\r\n|\r|\n", typed)
                    position = {"line": len(lines) - 1, "character": units(lines[-1])}
                    count += 1
                    if chance.random() < 0.002:
                        client.settle()
            client.settle()
            fail_on_errors(client)
            with LspClient(command, [folder], delay=0) as fresh:
                for path, text in finished.items():
                    fresh.open(folder / path, text)
                fresh.settle()
                uncertain = {uri for uri, status in fresh.status.items() if status["state"] == "schemaErrors"}
                shown = {uri: findings for uri, findings in client.findings.items() if findings and uri not in uncertain}
                wanted = {uri: findings for uri, findings in fresh.findings.items() if findings and uri not in uncertain}
                expect(shown, wanted, f"{name}: the findings after typing")
    return f"{count} keys"


# --- mutants

def mutant_checks(command, workspace, number):
    projects = load_build_cases()
    chance = random.Random(13)
    extra = {}
    for path in sorted((ROOT / "examples").rglob("*.ges"))[:12]:
        extra[f"loose/{path.name}"] = path.read_text(encoding="utf-8", newline="")
    texts = {**{f"game/{path}": text for path, text in projects["game"][0].items()}, **{f"names/{path}": text for path, text in projects["names"][0].items()}, **extra}
    folder = workspace / "mutants"
    put(folder, texts)
    with LspClient(command, [folder], delay=0) as client:
        uris = {path: client.open(folder / path) for path in texts}
        client.settle()
        for index in range(number):
            path = chance.choice(sorted(texts))
            base = client.texts[uris[path]] if chance.random() < 0.5 else texts[path]
            client.change(uris[path], mutate(base if base else texts[path], chance))
            if chance.random() < 0.3:
                continue
            client.settle()
            for uri, findings in client.findings.items():
                text = client.texts.get(uri)
                check_ranges(text if text is not None else Path(path_of(uri)).read_text(encoding="utf-8", newline=""), findings)
            check_help(client, uris[path], chance)
            check_format(client, uris[path], chance)
            if client.errors:
                break
        fail_on_errors(client)
    return f"{number} mutants"


def check_help(client, uri, chance):
    """Asks for help at a place of a broken text; every range of an answer stands inside its text."""
    text = client.texts[uri]
    lines = re.split(r"\r\n|\r|\n", text)
    line = chance.randrange(len(lines))
    where = {"textDocument": {"uri": uri}, "position": {"line": line, "character": chance.randint(0, units(lines[line]))}}
    items = client.request("textDocument/completion", where)["items"]
    check_ranges(text, [{"range": item["textEdit"]["range"]} for item in items[:1]])
    hover = client.request("textDocument/hover", where)
    check_ranges(text, [hover] if hover else [])
    for place in client.request("textDocument/definition", where) + client.request("textDocument/references", {**where, "context": {"includeDeclaration": True}}):
        target = client.texts.get(place["uri"])
        check_ranges(target if target is not None else Path(path_of(place["uri"])).read_text(encoding="utf-8", newline=""), [place])


def apply(text, edits):
    """The text with the edits of an answer, which stand in order and apart."""
    check_ranges(text, edits)
    starts = [0] + [match.end() for match in re.finditer(r"\r\n|\r|\n", text)]

    def offset(position):
        line = text[starts[position["line"]]:]
        return starts[position["line"]] + len(line.encode("utf-16-le", "surrogatepass")[:position["character"] * 2].decode("utf-16-le", "surrogatepass"))

    result, last = "", 0
    for edit in edits:
        start, end = offset(edit["range"]["start"]), offset(edit["range"]["end"])
        if start < last:
            raise Failure(f"The edits overlap or have no order: {edits}")
        result += text[last:start] + edit["newText"]
        last = end
    return result + text[last:]


def words(text):
    return "".join(text.split())


def check_format(client, uri, chance):
    """Formats a text, which may be broken, and some of its lines: only white space changes, and a second time nothing."""
    text = client.texts[uri]
    document = {"textDocument": {"uri": uri}, "options": {"tabSize": 3, "insertSpaces": False}}
    edits = client.request("textDocument/formatting", document)
    if edits is None:
        return
    formatted = apply(text, edits)
    expect(words(formatted), words(text), "the words of a formatted text")
    lines = re.split(r"\r\n|\r|\n", text)
    start = chance.randrange(len(lines))
    end = chance.randrange(start, len(lines))
    chosen = client.request("textDocument/rangeFormatting", {**document, "range": {"start": {"line": start, "character": 0}, "end": {"line": end, "character": units(lines[end])}}})
    expect([edit for edit in chosen if edit not in edits], [], "the edits of a range")
    expect(words(apply(text, chosen)), words(text), "the words of a text with formatted lines")
    client.change(uri, formatted)
    expect(client.request("textDocument/formatting", document), [], "the edits of a formatted text")
    client.change(uri, text)


# --- the client of VS Code

def client_check(command, workspace):
    if not shutil.which("node"):
        return "skipped, no Node.js"
    if command[:1] != ["dotnet"]:
        return "skipped, it runs the built C# tool"
    folder = workspace / "client"
    with zipfile.ZipFile(ROOT / "tools/editors/VS Code/GameEventScript-VSCode.vsix") as archive:
        archive.extractall(folder)
    run = subprocess.run(["node", "--test", str(ROOT / "scripts/test-vscode-language-server.cjs")], capture_output=True, text=True, encoding="utf-8", timeout=120,
                         env={**os.environ, "GES_VSCODE_EXTENSION_ROOT": str(folder / "extension"), "GES_DOTNET_TOOL": str(Path(command[1]).resolve())})
    if run.returncode != 0:
        raise Failure(run.stdout + run.stderr)
    return "passed"


# --- protocol

SCHEMA = HEADER + "schema :Pose as { x: :Number, y: :Number }\nhandle @Drone of :Pose with id :Text max 8\n"
BUILD = HEADER + """:Schema(:GesBuild)
sets: [set #world, files: ['schemas/*.gess']]
steps: [
  schemas #worlds, set: world
  scripts #drones, set: world, files: ['drones/*.ges']
]
"""
PART = HEADER + ":Schema(:Item)\n"
SCRIPT = HEADER + "module drone\non Main(args) {\n  emit ConsoleOut(args is @Drone, 1)\n}\n"
STORY = {"build.gesd": BUILD, "schemas/World.gess": SCHEMA, "drones/a.ges": SCRIPT}


def codes(client, uri):
    return [(finding["range"]["start"]["line"] + 1, finding.get("code")) for finding in client.findings.get(uri, [])]


class Protocol:
    """Each method is one check with a folder of its own."""

    def __init__(self, command, workspace):
        self.command = command
        self.workspace = workspace

    def project(self, name, texts):
        folder = self.workspace / "protocol" / name
        shutil.rmtree(folder, ignore_errors=True)
        folder.mkdir(parents=True)
        put(folder, texts)
        return folder

    def client(self, *folders, **options):
        options.setdefault("delay", 0)
        return LspClient(self.command, folders, **options)

    def check_life(self):
        folder = self.project("life", STORY)
        client = self.client(folder)
        capabilities = client.initialized["capabilities"]
        expect(capabilities["positionEncoding"], "utf-16", "the position encoding")
        for name in ("completionProvider", "hoverProvider", "definitionProvider", "referencesProvider", "documentFormattingProvider", "documentRangeFormattingProvider", "codeActionProvider"):
            expect(bool(capabilities.get(name)), True, f"{name} is offered")
        expect("renameProvider" in capabilities, False, "renaming is offered")
        expect(bool(client.initialized["serverInfo"]["version"]), True, "a version")
        for method, code in (("textDocument/rename", -32601), ("textDocument/completion", -32602), ("initialize", -32600)):
            try:
                client.request(method, {})
                raise Failure(f"{method} was answered.")
            except LspError as error:
                expect(error.code, code, method)
        client.request("shutdown")
        try:
            client.request("ges/settled")
            raise Failure("A server that is shut down answers.")
        except LspError as error:
            expect(error.code, -32600, "a request after shutdown")
        client.notify("exit", None)
        expect(client.wait(), 0, "the exit code after shutdown")

    def check_ends(self):
        client = self.client()
        client.notify("exit", None)
        expect(client.wait(), 1, "the exit code without shutdown")
        client = self.client()
        client.process.stdin.close()
        expect(client.wait(), 1, "the exit code at the end of the input")
        for header, text in (("Content-Length: 99999999\r\n\r\n", "longer than"), ("Content-Length: x\r\n\r\n", "no length"), ("Nonsense\r\n\r\n", "no colon"), ("\r\n", "no Content-Length")):
            client = self.client()
            client.send_bytes(b"", header)
            expect(client.wait(), 1, f"the exit code after {header!r}")
            expect(any(text in line for line in client.errors), True, f"{text!r} on standard error, which has {client.errors}")

    def check_parent(self):
        parent = subprocess.Popen([sys.executable, "-c", "input()"], stdin=subprocess.PIPE)
        client = self.client(process_id=parent.pid)
        client.settle()
        parent.communicate(b"\n")
        expect(client.wait(), 1, "the exit code without the editor")

    def check_errors(self):
        client = self.client(capabilities=False)
        try:
            client.request("ges/settled")
            raise Failure("The server answers before initialize.")
        except LspError as error:
            expect(error.code, -32002, "a request before initialize")
        client.request("initialize", {"processId": None, "rootUri": None, "capabilities": {}})
        for body, code in ((b"{", -32700), (b"[]", -32600), (b"\xff", -32700), (b'{"jsonrpc":"2.0","id":null}', -32600)):
            client.send_bytes(body)
            message = client.receive()
            expect(message["error"]["code"], code, f"the error for {body!r}")
        client.notify("initialized", {})
        client.notify("textDocument/didOpen", {})
        client.notify("textDocument/didChange", {"textDocument": {"uri": "file:///nope.ges", "version": 2}, "contentChanges": [{"text": "x"}]})
        client.notify("$/unknown", {"a": 1})
        client.settle()
        expect(client.stop(), 0, "the exit code after wrong messages")

    def check_cancel(self):
        folder = self.project("cancel", STORY)
        with self.client(folder, delay=5000) as client:
            uri = client.open(folder / "drones/a.ges")
            client.change(uri, SCRIPT + "x")
            request = client.start("ges/settled")
            client.notify("$/cancelRequest", {"id": request})
            started = time.monotonic()
            try:
                client.answer(request)
                raise Failure("A cancelled request was answered.")
            except LspError as error:
                expect(error.code, -32800, "the cancelled request")
            expect(time.monotonic() - started < 4, True, "the cancelled request is answered at once")

    def check_unsaved(self):
        folder = self.project("unsaved", STORY)
        with self.client(folder) as client:
            script = client.open(folder / "drones/a.ges")
            client.settle()
            expect(codes(client, script), [], "a valid script")
            expect(client.status[script]["state"], "checked", "the state")
            expect(client.status[script]["checks"], ["scripts drones"], "the checks")
            client.change(script, SCRIPT.replace("Number", "x").replace("@Drone", "@Nope"))
            client.settle()
            expect([code for _, code in codes(client, script)], ["validate.unknownHandleType"], "an unsaved script")
            schema = client.open(folder / "schemas/World.gess", SCHEMA.replace("@Drone", "@Nope"))
            client.settle()
            expect(codes(client, script), [], "a script with an unsaved schema")
            client.change(schema, SCHEMA.replace("@Drone", "@Nope").replace("x: :Number", "x: :Nmber"))
            client.settle()
            expect(codes(client, script), [], "a script with the last schemas without errors")
            expect(client.status[script]["state"], "schemaErrors", "the state with broken schemas")
            expect(codes(client, schema), [(3, "schema.unknownName")], "the broken schema")
            client.close(schema)
            client.settle()
            expect([code for _, code in codes(client, script)], ["validate.unknownHandleType"], "a script after the schema was closed without saving")
            expect(codes(client, schema), [], "the closed schema")

    def check_disk(self):
        folder = self.project("disk", STORY)
        with self.client(folder) as client:
            script = client.open(folder / "drones/a.ges")
            client.settle()
            expect([request["method"] for request in client.requests], ["client/registerCapability"], "the requests of the server")
            schema = folder / "schemas/World.gess"
            put(folder, {"schemas/World.gess": SCHEMA.replace("as { x", "as { x x")})
            client.notify("workspace/didChangeWatchedFiles", {"changes": [{"uri": uri_of(schema), "type": 2}]})
            client.settle()
            expect(codes(client, uri_of(schema)), [(3, "schema.syntax")], "a closed schema that changed on disk")
            put(folder, {"schemas/World.gess": SCHEMA, "schemas/More.gess": HEADER + "schema :More as { a: :Nope }\n"})
            client.save(script)
            client.settle()
            expect(codes(client, uri_of(schema)), [], "the repaired schema after saving another file")
            expect(codes(client, uri_of(folder / "schemas/More.gess")), [(3, "schema.unknownName")], "a new schema")
            (folder / "schemas/More.gess").unlink()
            client.notify("workspace/didChangeWatchedFiles", {"changes": [{"uri": uri_of(folder / "schemas/More.gess"), "type": 3}]})
            client.settle()
            expect(codes(client, uri_of(folder / "schemas/More.gess")), [], "a schema that is gone")

    def check_build_file(self):
        folder = self.project("build-file", STORY)
        with self.client(folder) as client:
            script = client.open(folder / "drones/a.ges")
            build = client.open(folder / "build.gesd", BUILD.replace("set: world, files", "set: wrld, files"))
            client.settle()
            expect([code for _, code in codes(client, build)], ["document.unknownName"], "a broken build file")
            expect(client.status[script]["state"], "buildErrors", "the state beside it")
            client.change(build, BUILD)
            client.settle()
            expect((codes(client, build), client.status[script]["state"]), ([], "checked"), "the repaired build file")
            client.change(build, BUILD.replace("steps: [", "steps: [,"))
            client.change(script, SCRIPT.replace("@Drone", "@Nope"))
            client.settle()
            expect([code for _, code in codes(client, script)], ["validate.unknownHandleType"], "a script with the last build file")
            client.change(build, BUILD.replace("files: ['drones/*.ges']", "files: ['drones/*.ges'], imports: ['@Drone', '@Nope']"))
            client.settle()
            expect(codes(client, build), [(7, "validate.unknownImport")], "an import that the schemas do not declare")
            client.change(build, BUILD.replace("drones/*.ges", "other/*.ges"))
            client.settle()
            expect(codes(client, build), [(7, "build.noMatch")], "files that are not there")
            expect([(finding["severity"], finding["message"]) for finding in client.findings[script]], [(3, "No step of build.gesd checks this file")], "a script without a step")

    def check_variables(self):
        variables = BUILD.replace("sets: [", "variables: [variable #root, environment: 'GES_LSP_TEST_ROOT']\nsets: [").replace("drones/*.ges", "{folder}/*.ges").replace("#root", "#folder")
        folder = self.project("variables", {**STORY, "build.gesd": variables})
        with self.client(folder) as client:
            build = client.open(folder / "build.gesd")
            script = client.open(folder / "drones/a.ges", SCRIPT.replace("@Drone", "@Nope"))
            client.settle()
            expect(codes(client, build), [(8, "build.missingVariable")], "a variable without a value")
            expect(client.status[script]["state"], "noStep", "a script of a step without its variable")
            local = client.open(folder / "build.local.gesd", HEADER + ":Schema(:GesBuild_Local)\nvariables: [folder: 'drones']\n")
            client.settle()
            expect((codes(client, build), codes(client, local)), ([], []), "the variable in an unsaved build.local.gesd")
            expect([code for _, code in codes(client, script)], ["validate.unknownHandleType"], "the script with it")
            client.change(local, HEADER + ":Schema(:GesBuild_Local)\nvariables: [floder: 'drones']\n")
            client.settle()
            expect(codes(client, local), [(4, "build.unknownVariable")], "a variable that is not declared")
        with self.client(folder, environment={"GES_LSP_TEST_ROOT": "drones"}) as client:
            client.open(folder / "drones/a.ges")
            client.settle()
            expect(codes(client, uri_of(folder / "build.gesd")), [], "the variable in the environment")

    def check_several_steps(self):
        build = BUILD.replace("  scripts #drones", "  scripts #quiet, set: world, files: ['drones/*.ges'], messages: #off\n  scripts #drones")
        folder = self.project("steps", {**STORY, "build.gesd": build})
        with self.client(folder) as client:
            script = client.open(folder / "drones/a.ges")
            client.settle()
            messages = [finding["message"] for finding in client.findings[script]] if client.findings.get(script) else []
            client.change(script, SCRIPT.replace("@Drone", "@Nope"))
            client.settle()
            messages = [finding["message"] for finding in client.findings[script]]
            expect(len([message for message in messages if "@Nope" in message]), 1, "a finding of both steps")
            expect(all("(scripts" not in message for message in messages if "@Nope" in message), True, "a finding of both steps has no ending")
            client.change(script, SCRIPT + "on Lost(a) { emit Nowhere() }\n")
            build_uri = client.open(folder / "build.gesd", build.replace("drones/*.ges']\n", "drones/*.ges'], messages: #error\n"))
            client.settle()
            expect(codes(client, build_uri), [], "the build file")
            endings = {re.search(r"\(scripts [a-z, ]+\)$", finding["message"])[0] for finding in client.findings[script] if finding["code"].startswith("validate.un")}
            expect(endings, {"(scripts drones)"}, "the ending of findings that one step gives")

    def check_together(self):
        build = BUILD.replace("files: ['drones/*.ges']", "files: ['drones/*.ges'], together: true")
        folder = self.project("together", {**STORY, "build.gesd": build, "drones/b.ges": HEADER + "module drone\nfunction half(n) be n / 2\n"})
        with self.client(folder) as client:
            script = client.open(folder / "drones/a.ges", SCRIPT.replace(", 1)", ", half(n: 1))"))
            client.settle()
            expect(codes(client, script), [], "a function of another source")
            other = client.open(folder / "drones/b.ges", HEADER + "module drone\nfunction quarter(n) be n / nope\n")
            client.close(script)
            client.settle()
            expect([code for _, code in codes(client, other)], ["validate.unresolvedVariable"], "the open source")
            expect([code for _, code in codes(client, script)], [], "the closed source, which is valid on disk")
            client.change(other, HEADER + "module drone\nfunction half(n) be n / 2\nfunction half(n) be n\n")
            put(folder, {"drones/a.ges": SCRIPT.replace(", 1)", ", nope(1))")})
            client.save(other)
            client.settle()
            expect([code for _, code in codes(client, script)], ["validate.missingCallable"], "the closed source of the program")

    def check_projects(self):
        folder = self.project("projects", {
            "shared/Common.gess": HEADER + "schema :Common as { a: :Number, b: :Extra }\n",
            "one/build.gesd": HEADER + ":Schema(:GesBuild)\nsets: [set #s, files: ['../shared/*.gess', 'Extra.gess']]\nsteps: [schemas #c, set: s]\n",
            "one/Extra.gess": HEADER + "schema :Extra as { n: :Number }\n",
            "two/build.gesd": HEADER + ":Schema(:GesBuild)\nsets: [set #s, files: ['../shared/*.gess']]\nsteps: [schemas #c, set: s]\n",
            "shared/build.gesd": HEADER + ":Schema(:GesBuild)\nsteps: [scripts #x, files: [[optional: '*.ges']]]\n",
            "node_modules/three/build.gesd": HEADER + ":Schema(:GesBuild)\nsets: [set #s, files: ['../../shared/*.gess']]\nsteps: [schemas #c, set: s]\n",
        })
        with self.client(folder) as client:
            schema = client.open(folder / "shared/Common.gess")
            client.settle()
            expect([path_of(uri) for uri in client.status[schema]["buildFiles"]], [str(folder / "one/build.gesd"), str(folder / "two/build.gesd")], "the build files of a shared schema")
            expect([finding["message"].split(" (")[-1] for finding in client.findings[schema]], ["set s in ../two/build.gesd)"], "a finding of one build file")

    def check_alone(self):
        folder = self.project("alone", {"a.ges": HEADER + "on Go {\n  emit Went(x: :far.away(1))\n  let n be nope\n}\n", "a.gess": HEADER + "schema :A as { b: :B, c: :Number, c: :Number }\n",
                                        "a.gesd": HEADER + ":Schema(:Nope)\na: unknown\na: 1\n", "b.gesd": HEADER + ":Schema(:GesBuild)\nsteps: [scripts #x, fils: ['a']]\n"})
        with self.client(folder) as client:
            uris = [client.open(folder / name) for name in ("a.ges", "a.gess", "a.gesd", "b.gesd")]
            client.settle()
            found = [[(finding["severity"], finding.get("code")) for finding in client.findings[uri]] for uri in uris]
            expect([part[0] for part in found], [(3, None)] * 4, "the information about a file without a build")
            expect(client.findings[uris[0]][0]["message"], "No build.gesd checks this file", "its text")
            expect([[code for _, code in part[1:]] for part in found[:3]], [["validate.unresolvedVariable"], ["schema.duplicateName"], ["document.duplicateKey"]], "what is wrong with each file alone")
            expect(len(found[3]) > 1, True, "a document of a schema of GES is checked against it")
            text = client.open(None, "on Go {\n  let n be nope\n}\n", uri="untitled:Untitled-1", language="ges")
            client.settle()
            expect([finding["code"] for finding in client.findings[text]], ["validate.unresolvedVariable"], "a text without a file")
            client.close(text)
            client.close(uris[0])
            client.settle()
            expect((client.findings[text], client.findings[uris[0]]), ([], []), "closed texts")

    def check_stores(self):
        schema = HEADER + "schema :Item as { n: :Number }\nhandle @Item of :Item with id :Text max 8\n"
        build = HEADER + ":Schema(:GesBuild)\nsets: [set #s, files: ['*.gess']]\nsteps: [documents #stores, set: s, files: ['main.gesd']]\n"
        folder = self.project("stores", {"build.gesd": build, "s.gess": schema, "main.gesd": ":Store(@Item)\na: [n: 1]\nb: import 'parts/b.gesd'\n", "parts/b.gesd": PART + "n: 2\n"})
        with self.client(folder) as client:
            part = client.open(folder / "parts/b.gesd", PART + "n: #two\n")
            client.settle()
            expect(client.status[part]["checks"], ["documents stores"], "the check of an imported document")
            expect(len(client.findings[part]), 1, "an unsaved document that a store imports")
            client.change(part, PART + "n: 3\n")
            client.settle()
            expect(client.findings[part], [], "the repaired document")

    def check_headers(self):
        build = BUILD.replace("steps: [", "steps: [\n  headers #license, files: ['**/*.ges'], lines: ['Copyright 2026 Ada'], within: 3\n  headers #kept, files: ['**/*.ges'], lines: ['Never'], within: 3, tracked: true")
        folder = self.project("headers", {**STORY, "build.gesd": build, "other/b.ges": "// Copyright 2026 Ada\non Go { emit Went() }\n"})
        with self.client(folder) as client:
            script, other = client.open(folder / "drones/a.ges"), client.open(folder / "other/b.ges")
            client.settle()
            expect(codes(client, script), [(1, "build.missingHeader")], "a script without the header")
            expect([code for _, code in codes(client, other)], [None], "a script with it that no other step names")

    def check_header_edit(self):
        """A new empty file and a file without it get the header of every step that names it."""
        steps = ("headers #license, files: ['**/*.ges*'], lines: ['Copyright 2026 Ada', 'SPDX-License-Identifier: MIT'], exclude: ['free/**']",
                 "headers #owner, files: ['drones/*.ges'], lines: ['// Owner: Ada'], tracked: true")
        broken = "module c\r\n// The start.\r\non Go { emit Went( }\r\n"
        texts = {"build.gesd": BUILD.replace("steps: [", "steps: [\n  " + "\n  ".join(steps)), "schemas/World.gess": SCHEMA, "drones/new.ges": "", "free/new.ges": "", "drones/c.ges": broken, "new.gesd": "",
                 "drones/half.ges": "// SPDX-License-Identifier: MIT\nmodule half\n", "drones/full.ges": "module full\n", "other.txt": ""}
        header = "// Copyright 2026 Ada\n// SPDX-License-Identifier: MIT\n"
        folder = self.project("header-edit", texts)
        with self.client(folder, capabilities={"textDocument": {"codeAction": {"codeActionLiteralSupport": {"codeActionKind": {"valueSet": ["quickfix"]}}}}}) as client:
            for path, wanted in (("drones/new.ges", header + "// Owner: Ada\n"), ("new.gesd", header), ("free/new.ges", ""), ("drones/full.ges", ""), ("other.txt", ""), ("drones/gone.ges", header + "// Owner: Ada\n")):
                expect(client.request("ges/header", {"uri": uri_of(folder / path)}), {"text": wanted}, f"the header of {path}")
            for path, wanted in (("drones/c.ges", header.replace("\n", "\r\n") + "\r\n" + broken), ("drones/half.ges", None)):
                uri = client.open(folder / path)
                client.settle()
                findings = [finding for finding in client.findings[uri] if finding["code"] == "build.missingHeader"]
                expect(len(findings), 1, f"the findings of {path}")
                request = {"textDocument": {"uri": uri}, "range": findings[0]["range"], "context": {"diagnostics": client.findings[uri]}}
                actions = client.request("textDocument/codeAction", request)
                expect(len(actions), 0 if wanted is None else 1, f"the actions of {path}")
                if wanted is None:
                    continue
                expect((actions[0]["title"], actions[0]["kind"], actions[0]["diagnostics"]), ("Insert header", "quickfix", findings), "the action")
                expect(apply(texts[path], actions[0]["edit"]["changes"][uri]), wanted, "the text with the header")
                expect(client.request("textDocument/codeAction", {**request, "context": {"diagnostics": []}}), [], "an action without a finding")
                expect(client.request("textDocument/codeAction", {**request, "context": {**request["context"], "only": ["refactor"]}}), [], "an action of another kind")
                client.change(uri, wanted)
                client.settle()
                expect("build.missingHeader" in [code for _, code in codes(client, uri)], False, "a finding with the header")
                expect(client.request("ges/header", {"uri": uri}), {"text": ""}, "the header of an open text")
        expect((folder / "drones/new.ges").read_text(), "", "a file that only the editor changes")
        with self.client(folder) as client:
            uri = client.open(folder / "drones/c.ges")
            client.settle()
            expect(client.request("textDocument/codeAction", {"textDocument": {"uri": uri}, "range": client.findings[uri][0]["range"], "context": {"diagnostics": client.findings[uri]}}), [], "an action for a client that knows none")

    def check_formatting(self):
        folder = self.project("formatting", {**STORY, ".editorconfig": "root = true\n[*.ges]\nindent_size = 2\nend_of_line = crlf\n[wide/*]\nindent_size = 8\n", "wide/w.ges": "on A {\nemit B()\n}", "x.gesd": "a:1,b:  [1,2]\n"})
        source = "\ufeff on Main( args ) {\n\temit  A(\"😀  x\",1) // one\n\n\n\n  emit B( )}"
        with self.client(folder) as client:
            def edits(uri, chosen=None):
                return client.request("textDocument/rangeFormatting" if chosen else "textDocument/formatting", {"textDocument": {"uri": uri}, "options": {"tabSize": 7, "insertSpaces": False}, **({"range": chosen} if chosen else {})})

            def lines(first, last, character=0):
                return {"start": {"line": first, "character": 1}, "end": {"line": last, "character": character}}

            uri = client.open(folder / "new.ges", source)
            wanted = "\ufeffon Main(args) {\n  emit A(\"😀  x\", 1) // one\n\n  emit B() }\n"
            result = apply(source, edits(uri))
            expect(words(result), words(source), "the words")
            expect(result.split("\n")[:3], wanted.split("\n")[:3], "a formatted script")
            expect(apply(source, edits(uri, lines(1, 2))), source.replace("\temit  A(\"😀  x\",1)", "  emit A(\"😀  x\", 1)"), "one formatted line")
            client.change(uri, source.replace("\n", "\r\n"))
            expect(apply(client.texts[uri], edits(uri)), result.replace("\n", "\r\n"), "the line ends of the text")
            client.change(uri, result)
            expect(edits(uri), [], "the edits of a formatted script")
            client.change(uri, source + "}")
            expect(edits(uri), None, "a script with errors")
            wide = client.open(folder / "wide/w.ges")
            expect(apply(client.texts[wide], edits(wide)), "on A {\n        emit B()\n}\n", "a script with a section of its own")
            document = client.open(folder / "x.gesd")
            expect(apply(client.texts[document], edits(document)), "a: 1, b: [1, 2]\n", "a formatted document")
            untitled = client.open("Untitled-1", "on A {\nemit B()\n}\n", uri="untitled:Untitled-1", language="ges")
            expect(apply(client.texts[untitled], edits(untitled)), "on A {\n    emit B()\n}\n", "a text without a file")
            expect(client.request("textDocument/formatting", {"textDocument": {"uri": uri_of(folder / "closed.ges")}, "options": {}}), None, "a file that is not open")
            expect(client.request("textDocument/codeAction", {"textDocument": {"uri": uri}, "range": lines(0, 0), "context": {"diagnostics": []}}), [], "no action")

    def check_positions(self):
        folder = self.project("positions", STORY)
        with self.client(folder) as client:
            for name, newline, mark in (("lf", "\n", ""), ("crlf", "\r\n", ""), ("cr", "\r", ""), ("mark", "\n", "\ufeff")):
                text = mark + newline.join(["on Main(args) {", "  let a be '😀é' + nope", "  emit ConsoleOut(a)", "}", ""])
                uri = client.open(folder / f"drones/{name}.ges", text)
                client.settle()
                finding = client.findings[uri][0]
                expect((finding["code"], finding["range"]), ("validate.unresolvedVariable", {"start": {"line": 1, "character": 19}, "end": {"line": 1, "character": 23}}), f"the place with {name}")
                # A change in the middle of the text, in front of the finding on its line.
                client.change(uri, text.replace("'😀é'", "'é'"), [{"range": {"start": {"line": 1, "character": 12}, "end": {"line": 1, "character": 14}}, "text": ""}])
                client.settle()
                expect(client.findings[uri][0]["range"]["start"], {"line": 1, "character": 17}, f"the place after a change with {name}")
                expect(client.published[-1]["version"], 2, "the version of the text")
            uri = client.open(folder / "drones/half.ges", "on Main(args) { emit ConsoleOut('\ud83d') }\n")
            client.settle()
            expect(codes(client, uri), [(1, "cli.invalidEncoding")], "half a character")
            where = {"textDocument": {"uri": uri}, "position": {"line": 0, "character": 21}}
            answers = [client.request("textDocument/completion", where)["items"], client.request("textDocument/hover", where), client.request("textDocument/definition", where)]
            expect(answers, [[], None, []], "the help in a text with half a character")
            client.change(uri, "on Main(args) { emit ConsoleOut('\ud83d\ude00') }\n".encode("utf-16", "surrogatepass").decode("utf-16"), [{"range": {"start": {"line": 0, "character": 34}, "end": {"line": 0, "character": 34}}, "text": "\ude00"}])
            client.settle()
            expect(codes(client, uri), [], "the whole character")

    def check_paths(self):
        folder = self.project("paths ä #%&", {**STORY, "drones/ö #1%20.ges": SCRIPT.replace("@Drone", "@Nope")})
        with self.client(folder) as client:
            uri = client.open(folder / "drones/ö #1%20.ges")
            client.settle()
            expect([code for _, code in codes(client, uri)], ["validate.unknownHandleType"], "a file with unusual characters")
            linked = folder.parent / "linked"
            linked.unlink(missing_ok=True)
            linked.symlink_to(folder, target_is_directory=True)
            (folder / "drones/link").symlink_to(folder / "schemas", target_is_directory=True)
            schema = client.open(linked / "schemas/World.gess", SCHEMA.replace("@Drone", "@Nope"))
            client.settle()
            expect(codes(client, uri), [], "a schema that is open under another path")
            client.close(schema)
            if sys.platform == "darwin":
                schema = client.open(None, SCHEMA.replace("@Drone", "@Nope"), uri=uri_of(folder / "schemas/World.gess").replace("World", "wORLD"), language="gess")
                client.settle()
                expect(codes(client, uri), [], "a schema that is open in another case")

    def check_nothing_runs(self):
        marker = "marker.txt"
        build = BUILD.replace("steps: [", "steps: [\n  run #touch, program: 'touch', arguments: ['marker.txt'], checks: true").replace("  scripts #drones", "  generate #code, set: world, roots: ['Pose'], language: #csharp, output: 'code/Pose.cs'\n  compile #out, set: world, files: ['drones/*.ges'], folder: 'out'\n  scripts #drones")
        folder = self.project("nothing-runs", {**STORY, "build.gesd": build})
        with self.client(folder) as client:
            client.open(folder / "build.gesd")
            script = client.open(folder / "drones/a.ges")
            client.settle()
            expect(client.status[script]["checks"], ["compile out", "scripts drones"], "the checks")
            client.save(script)
            client.settle()
        expect((folder / marker).exists() or (folder / "out").exists() or (folder / "code").exists() or (folder / ".ges-build").exists(), False, "the server wrote or started something")


    def check_completion(self):
        folder = self.project("completion", HELP)
        for snippets in (True, False):
            with self.client(folder, capabilities=help_capabilities(snippets=snippets)) as client:
                uri = client.open(folder / "a/main.ges")
                text = client.texts[uri].replace("emit Hit(size: 3)", "emit ")
                client.change(uri, text)
                items = {item["label"]: item for item in client.request("textDocument/completion", at(client, uri, "emit |\n"))["items"]}
                expect((items["Hit"].get("insertTextFormat"), items["Hit"]["textEdit"]["newText"]), (2, "Hit(size: ${1:size})") if snippets else (None, "Hit"), "the message with its label")
                line = text[:text.index("emit \n")].count("\n")
                expect(items["Hit"]["textEdit"]["range"], {"start": {"line": line, "character": 7}, "end": {"line": line, "character": 7}}, "what it replaces")
                order = [item["label"] for item in sorted(items.values(), key=lambda item: item["sortText"])]
                expect(order, list(items), "the order of the list")
                # Both steps check the file, and only one of them imports the set with the message `Gone`.
                both = client.open(folder / "both.ges", HEADER + "module both\non Main(args) {\n  publish \n}\n")
                labels = [item["label"] for item in client.request("textDocument/completion", at(client, both, "publish |"))["items"]]
                expect(("Hit" in labels, "Gone" in labels), (True, False), "what every step of a file offers")
                expect(client.request("textDocument/completion", {"textDocument": {"uri": "file:///nowhere.ges"}, "position": {"line": 0, "character": 0}})["items"], [], "the list of an unknown document")
                client.open(folder / "build.gesd")
                build = uri_of(folder / "build.gesd")
                client.change(build, client.texts[build].replace("set: world, files: ['a", "set: , files: ['a"))
                expect([item["label"] for item in client.request("textDocument/completion", at(client, build, "set: |, files: ['a"))["items"]], ["world"], "the sets of a build file")
                labels = [item["label"] for item in client.request("textDocument/completion", at(client, build, "#main, |set: "))["items"]]
                expect(("files:" in labels, "set:" in labels, "messages:" in labels, "language:" in labels), (False, True, True, False), "the fields of its step")

    def check_hover(self):
        folder = self.project("hover", HELP)
        for markdown in (True, False):
            with self.client(folder, capabilities=help_capabilities(markdown=markdown)) as client:
                uri = client.open(folder / "a/main.ges")
                hover = client.request("textDocument/hover", at(client, uri, "emit Hi|t"))
                expected = "```gess\nmessage Hit(size: :Number)\n```\n\nSent \\*often\\*, see `size`." if markdown else "message Hit(size: :Number)\n\nSent *often*, see `size`."
                expect(hover["contents"], {"kind": "markdown" if markdown else "plaintext", "value": expected}, "a hover")
                expect(hover["range"]["end"]["character"] - hover["range"]["start"]["character"], 3, "its place")
                expect(client.request("textDocument/hover", at(client, uri, "em|it Hit")), None, "the hover of a keyword")
                expect("In: `:geometry`" in client.request("textDocument/hover", at(client, uri, "geometry.dis|tance"))["contents"]["value"], markdown, "a function of GES")

    def check_definition(self):
        folder = self.project("definition", HELP)
        for opens in (True, False):
            with self.client(folder, capabilities=help_capabilities(source=opens)) as client:
                uri = client.open(folder / "a/main.ges")
                places = lambda mark, of=uri, method="definition", **more: [(os.path.relpath(path_of(place["uri"]), folder) if place["uri"].startswith("file:") else place["uri"], place["range"]["start"]["line"] + 1, place["range"]["start"]["character"] + 1)
                                                                            for place in client.request(f"textDocument/{method}", {**at(client, of, mark), **more})]
                expect(places("emit Hi|t"), [("schemas/World.gess", 5, 9)], "a message in a schema")
                expect(places("be ha|lf("), [("a/other.ges", 4, 10)], "a function of a joint script")
                found = places("geometry.dis|tance")
                expect([place[0] for place in found], ["ges:/ges.geometry.gess"] if opens else [], "a function of GES")
                if opens:
                    text = client.request("ges/source", {"uri": found[0][0]})["text"]
                    expect(text.split("\n")[found[0][1] - 1][found[0][2] - 1:].startswith("distance("), True, "the source of GES")
                # An unsaved schema moves the declaration.
                schema = client.open(folder / "schemas/World.gess", "\n" + HELP["schemas/World.gess"])
                expect(places("emit Hi|t"), [("schemas/World.gess", 6, 9)], "a message in an unsaved schema")
                expect(places("message Hi|t", schema, "references", context={"includeDeclaration": True}),
                       [("schemas/World.gess", 6, 9), ("a/main.ges", 5, 8), ("a/other.ges", 5, 4), ("b/main.ges", 5, 11)], "the uses of a message in every step")
                expect(places("message Hi|t", schema, "references", context={"includeDeclaration": False})[0][0], "a/main.ges", "its uses without the declaration")
                build = client.open(folder / "build.gesd")
                expect(places("set: wor|ld, files: ['a", build), [("build.gesd", 4, 12)], "a set of a build file")
                expect([place[0] for place in places("scri|pts #main", build)], ["ges:/GesBuild.gess"] if opens else [], "the kind of its step")
                try:
                    client.request("ges/source", {"uri": "ges:/../secret"})
                    raise Failure("An unknown source was given.")
                except LspError as error:
                    expect(error.code, -32602, "an unknown source")


HELP = {
    "build.gesd": HEADER + """:Schema(:GesBuild)
sets: [set #world, files: ['schemas/*.gess']]
steps: [
  schemas #worlds, set: world
  scripts #main, set: world, files: ['a/*.ges', 'both.ges'], together: true, imports: ['outbound Hit', 'inbound Hit', 'ges.geometry']
  scripts #rest, set: world, files: ['b/*.ges', 'both.ges'], imports: ['outbound Hit, Gone']
]
""",
    "schemas/World.gess": HEADER + "\n// Sent *often*, see `size`.\nmessage Hit(size: :Number)\nmessage Gone()\n",
    "a/main.ges": HEADER + "module main\non Main(args) {\n  emit Hit(size: 3)\n  let far be half(:geometry.distance(args, args))\n}\n",
    "a/other.ges": HEADER + "module main\nfunction half(_ n) be n / 2\non Hit(size) { }\n",
    "b/main.ges": HEADER + "module rest\non Main(args) {\n  publish Hit(size: 1)\n}\n",
    "both.ges": HEADER + "module both\n",
}


def help_capabilities(snippets=True, markdown=True, source=True):
    return {"textDocument": {"completion": {"completionItem": {"snippetSupport": snippets}}, "hover": {"contentFormat": ["markdown", "plaintext"] if markdown else ["plaintext"]}}, "experimental": {"gesStatus": True, "gesSource": source}}


def at(client, uri, extract):
    """The place of the | in an extract that stands once in an open text, as a request names it."""
    before, after = extract.split("|")
    text = client.texts[uri]
    if text.count(before + after) != 1:
        raise Failure(f"{extract!r} does not stand once in {uri}.")
    head = text[:text.index(before + after) + len(before)]
    return {"textDocument": {"uri": uri}, "position": {"line": head.count("\n"), "character": units(head.rsplit("\n", 1)[-1])}}


def protocol_checks(command, workspace):
    protocol = Protocol(command, workspace)
    names = [name for name in dir(protocol) if name.startswith("check_")]
    failures = []
    for name in names:
        try:
            getattr(protocol, name)()
        except (Failure, LspError, EOFError, KeyError, IndexError, ValueError, TypeError) as error:
            failures.append(f"{name[6:]}: {type(error).__name__}: {error}")
    if failures:
        raise Failure("\n".join(failures))
    return f"{len(names)} checks"


# --- self-test

def self_test():
    root = "/p"
    build, lists = build_findings("a.ges(3,5): error validate.x: No 'x' (here).\nimports(2,1): error validate.y: Y.\nb.ges: error cli.invalidEncoding: Z.\nscripts a: failed.\nerror cli.outdated: c.\n", root)
    expect(build, {("a.ges", 3, 5, "error", "validate.x", "No 'x' (here)."), ("b.ges", 1, 1, "error", "cli.invalidEncoding", "Z.")}, "the findings of a build")
    expect(lists, {("error", "validate.y", "Y.")}, "the findings of its lists")
    server = build | {("build.gesd", 7, 2, "error", "validate.y", "Y.")}
    expect(differences(build, lists, server, set(), False), [], "equal findings")
    for entry in build:
        for index, value in enumerate(("z.ges", 9, 9, "warning", "validate.z", "Other.")):
            changed = (server - {entry}) | {entry[:index] + (value,) + entry[index + 1:]}
            expect(len(differences(build, lists, changed, set(), False)), 2, f"a changed {index}")
            expect(len(differences(build, lists, changed, set(), True)), 1, f"a changed {index} of a partial build")
        expect(len(differences(build, lists, server - {entry}, set(), False)), 1, "a missing finding")
        expect(differences(build, lists, server - {entry}, {entry[0]}, False), [], "an uncertain file")
    expect(len(differences(build, lists, build, set(), False)), 1, "a missing finding of a list")
    expect(SUFFIX.sub("", "Text (here). (scripts a in ../b/build.gesd, compile c)"), "Text (here).", "an ending")
    expect(SUFFIX.sub("", "Text (a scripts b)"), "Text (a scripts b)", "no ending")
    expect(place("\ufeffa😀b\r\nc", {"line": 0, "character": 4}), (1, 4 - 1), "a place behind a mark and a pair")
    expect(place("a\rb\r\nc", {"line": 2, "character": 1}), (3, 2), "a place in the third line")
    for finding in ({"start": {"line": 1, "character": 0}, "end": {"line": 1, "character": 1}}, {"start": {"line": 0, "character": 3}, "end": {"line": 0, "character": 3}}, {"start": {"line": 0, "character": 2}, "end": {"line": 0, "character": 1}}):
        try:
            check_ranges("ab", [{"range": finding}])
        except Failure:
            continue
        raise Failure(f"The range {finding} was accepted.")
    print("Language server comparison: controls passed.")


def project_check(command, folder, workspace, variants):
    """Compares a project, which stays as it is: the server gets broken variants as unsaved texts, the build a copy of the sources."""
    folder = folder.resolve()
    sources = {os.path.relpath(path, folder): path.read_text(encoding="utf-8", newline="") for path in sources_of(folder)}
    copy = workspace / folder.name
    put(copy, sources)
    chance = random.Random(17)
    failed = False
    for build in [path for path in sources if Path(path).name == "build.gesd"]:
        base = folder / Path(build).parent
        original = {os.path.relpath(folder / path, base): text for path, text in sources.items()}
        count = compared = different = 0
        keys = []
        with LspClient(command, [folder], delay=0) as client:
            uris = {path: client.open((base / path).resolve(), text) for path, text in original.items()}
            client.settle()
            own = [path for path, uri in uris.items() if uri_of(folder / build) in client.status[uri]["buildFiles"]]
            for variant in range(variants + 1):
                texts = dict(original)
                if variant:
                    for path in chance.sample(own, min(len(own), chance.choice([1, 1, 2]))):
                        texts[path] = mutate(original[path], chance)
                for path in own:
                    if client.texts[uris[path]] != texts[path]:
                        put(copy / Path(build).parent, {path: texts[path]})
                        started = time.monotonic()
                        client.change(uris[path], texts[path])
                        client.settle()
                        keys.append(time.monotonic() - started)
                problems, number = compare(command, client, base, texts, (copy / Path(build).parent).resolve())
                # Files of the other builds of the folder are not this build's.
                problems = [problem for problem in problems if not (problem.startswith("only") and not any(f"('{path}'," in problem for path in own))]
                count += number
                compared += 1
                for problem in problems:
                    print(f"  variant {variant}: {problem}")
                    different += 1
            fail_on_errors(client)
            put(copy, sources)
        failed |= different > 0
        keys.sort()
        timing = f", change to findings {keys[len(keys) // 2] * 1000:.0f} ms median, {keys[-1] * 1000:.0f} ms at most" if keys else ""
        print(f"{build}: {len(own)} files, {compared} texts, {count} findings of the build, {different} differences{timing}", flush=True)
    return not failed


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--quick", action="store_true")
    parser.add_argument("--mutants", type=int)
    parser.add_argument("--variants", type=int)
    parser.add_argument("--seed", type=int, default=7)
    parser.add_argument("--project", type=Path, action="append", default=[])
    parser.add_argument("--only", choices=["protocol", "build", "typing", "mutants", "client"], action="append")
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("command", nargs=argparse.REMAINDER)
    options = parser.parse_args()
    if options.self_test:
        self_test()
        return 0
    # The commands also run in other folders.
    command = [str(Path(part).resolve()) if os.path.exists(part) else part for part in options.command or ["dotnet", str(TOOL)]]
    quick = options.quick
    checks = {
        "protocol": lambda workspace: protocol_checks(command, workspace),
        "build": lambda workspace: build_checks(command, workspace, options.variants if options.variants is not None else 1 if quick else 12, quick, options.seed),
        "typing": lambda workspace: typing_checks(command, workspace, quick),
        "mutants": lambda workspace: mutant_checks(command, workspace, options.mutants if options.mutants is not None else 200 if quick else 2000),
    }
    if not quick:
        checks["client"] = lambda workspace: client_check(command, workspace)
    failed = False
    with verification_workspace(ROOT / "artifacts/cli/lsp-tests", "lsp-") as workspace:
        folder = workspace.resolve()
        if options.project:
            passed = [project_check(command, project, folder, options.variants or 0) for project in options.project]
            return 0 if all(passed) else 1
        for name, check in checks.items():
            if options.only and name not in options.only:
                continue
            started = time.monotonic()
            try:
                print(f"{name}: {check(folder)}, {time.monotonic() - started:.1f} s", flush=True)
            except (Failure, LspError, EOFError, KeyError) as error:
                print(f"{name}: FAILED\n{error}", file=sys.stderr, flush=True)
                failed = True
        if failed:
            raise SystemExit(1)
    return 0


if __name__ == "__main__":
    sys.exit(main())
