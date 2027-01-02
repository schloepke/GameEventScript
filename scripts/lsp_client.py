# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""A small synchronous client of a language server for the checks in this folder."""
import json
import os
from pathlib import Path
import queue
import subprocess
import threading
import urllib.parse

SEVERITIES = {1: "error", 2: "warning", 3: "information", 4: "hint"}


def uri_of(path):
    return "file://" + urllib.parse.quote(str(path), safe="/-_.~")


def path_of(uri):
    return urllib.parse.unquote(uri[len("file://"):]) if uri.startswith("file://") else uri


def units(text):
    """The length of a text in UTF-16 units."""
    return len(text.encode("utf-16-le", "surrogatepass")) // 2


class LspError(Exception):
    def __init__(self, error):
        super().__init__(f"{error['code']}: {error['message']}")
        self.code = error["code"]


class LspClient:
    """Starts a server and keeps the findings and states it sends by file."""

    def __init__(self, command, folders=(), cwd=None, environment=None, capabilities=None, process_id=True, timeout=60, delay=None):
        self.timeout = timeout
        self.process = subprocess.Popen([*map(str, command), "lsp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, cwd=cwd,
                                        env={**os.environ, **(environment or {})})
        self.messages = queue.Queue()
        self.findings = {}
        self.published = []
        self.status = {}
        self.requests = []
        self.errors = []
        self.next = 0
        self.texts = {}
        self.versions = {}
        threading.Thread(target=self._read, daemon=True).start()
        self._stderr = threading.Thread(target=self._read_errors, daemon=True)
        self._stderr.start()
        self.initialized = None
        if capabilities is not False:
            self.initialized = self.request("initialize", {
                "processId": os.getpid() if process_id is True else process_id, "rootUri": None,
                "capabilities": capabilities or {"workspace": {"didChangeWatchedFiles": {"dynamicRegistration": True}},
                                                 "textDocument": {"publishDiagnostics": {"relatedInformation": True}}, "experimental": {"gesStatus": True}},
                "initializationOptions": {} if delay is None else {"delay": delay}, "workspaceFolders": [{"uri": uri_of(folder), "name": Path(folder).name} for folder in folders]})
            self.notify("initialized", {})

    def _read(self):
        stream = self.process.stdout
        try:
            while True:
                length = None
                while True:
                    line = stream.readline()
                    if not line:
                        self.messages.put(None)
                        return
                    if line == b"\r\n":
                        break
                    name, _, value = line.partition(b":")
                    if name.lower() != b"content-length" or not line.endswith(b"\r\n"):
                        self.messages.put(ValueError(f"The server wrote {line!r} outside a message."))
                        return
                    length = int(value)
                self.messages.put(json.loads(stream.read(length)))
        except (ValueError, TypeError, OSError) as error:
            self.messages.put(ValueError(f"The server wrote no message: {error}"))

    def _read_errors(self):
        for line in self.process.stderr:
            self.errors.append(line.decode("utf-8", "replace").rstrip("\n"))

    def send_bytes(self, body, header=None):
        self.process.stdin.write((header or f"Content-Length: {len(body)}\r\n\r\n").encode("ascii") + body)
        self.process.stdin.flush()

    def send(self, message):
        self.send_bytes(json.dumps({"jsonrpc": "2.0", **message}, ensure_ascii=not isinstance(message, dict) or _has_surrogate(message)).encode("utf-8"))

    def notify(self, method, params):
        self.send({"method": method, "params": params})

    def start(self, method, params=None):
        """Sends a request without waiting and returns its id."""
        self.next += 1
        self.send({"id": self.next, "method": method, **({} if params is None else {"params": params})})
        return self.next

    def receive(self):
        """Takes the next message; notifications are kept and None is the end of the output."""
        message = self.messages.get(timeout=self.timeout)
        if isinstance(message, Exception):
            raise message
        if message is None or "method" not in message:
            return message
        params = message.get("params", {})
        if message["method"] == "textDocument/publishDiagnostics":
            self.findings[params["uri"]] = params["diagnostics"]
            self.published.append(params)
        elif message["method"] == "ges/status":
            self.status[params["uri"]] = params
        elif "id" in message:
            self.requests.append(message)
            self.send({"id": message["id"], "result": None})
        return message

    def answer(self, identifier):
        while True:
            message = self.receive()
            if message is None:
                raise EOFError("The server ended: " + "\n".join(self.errors[-20:]))
            if "method" not in message and message.get("id") == identifier:
                if "error" in message:
                    raise LspError(message["error"])
                return message["result"]

    def request(self, method, params=None):
        return self.answer(self.start(method, params))

    def settle(self):
        """Waits until the server has checked every change."""
        self.request("ges/settled")

    def open(self, path, text=None, uri=None, language=None):
        uri = uri or uri_of(path)
        if text is None:
            text = Path(path).read_text(encoding="utf-8", newline="")
        self.texts[uri] = text
        self.versions[uri] = 1
        self.notify("textDocument/didOpen", {"textDocument": {"uri": uri, "languageId": language or Path(str(path)).suffix[1:], "version": 1, "text": text}})
        return uri

    def change(self, uri, text, ranges=None):
        """Replaces the whole text, or sends the given changes, which must lead to it."""
        self.texts[uri] = text
        self.versions[uri] += 1
        self.notify("textDocument/didChange", {"textDocument": {"uri": uri, "version": self.versions[uri]}, "contentChanges": ranges or [{"text": text}]})

    def save(self, uri):
        self.notify("textDocument/didSave", {"textDocument": {"uri": uri}})

    def close(self, uri):
        self.notify("textDocument/didClose", {"textDocument": {"uri": uri}})
        self.texts.pop(uri, None)

    def stop(self):
        """Ends the server as an editor does and returns its exit code."""
        if self.process.poll() is None:
            try:
                self.request("shutdown")
                self.notify("exit", None)
            except (EOFError, OSError, ValueError, queue.Empty):
                pass
        return self.wait()

    def wait(self):
        try:
            return self.process.wait(timeout=20)
        finally:
            if self.process.poll() is None:
                self.process.kill()
                self.process.wait()
            self._stderr.join(timeout=5)
            for stream in (self.process.stdin, self.process.stdout, self.process.stderr):
                try:
                    stream.close()
                except OSError:
                    pass

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.stop()


def _has_surrogate(value):
    try:
        json.dumps(value, ensure_ascii=False).encode("utf-8")
        return False
    except UnicodeEncodeError:
        return True
