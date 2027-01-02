// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0
'use strict';
// The packaged extension with its real client library against the real server; only the `vscode` module is a stand-in.
// GES_VSCODE_EXTENSION_ROOT is the extracted VSIX, GES_DOTNET_TOOL the built GameEventScript.Tool.dll.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const Module = require('node:module');
const os = require('node:os');
const path = require('node:path');
const root = process.env.GES_VSCODE_EXTENSION_ROOT;
const tool = process.env.GES_DOTNET_TOOL;
const skip = process.platform === 'win32' ? 'The CLI is started through a script.' : !root || !tool ? 'The extension and the CLI are needed.' : false;

const disposable = { dispose() {} };
const later = milliseconds => new Promise(resolve => setTimeout(resolve, milliseconds));
class Position { constructor(line, character) { Object.assign(this, { line, character }); } }
class Range { constructor(a, b, c, d) { Object.assign(this, typeof a === 'number' ? { start: new Position(a, b), end: new Position(c, d) } : { start: a, end: b }); } }
class Diagnostic { constructor(range, message, severity) { Object.assign(this, { range, message, severity }); } }
class CodeActionKind { constructor(value) { this.value = value; } append(part) { return new CodeActionKind(this.value ? this.value + '.' + part : part); } }
CodeActionKind.Empty = new CodeActionKind('');
class WorkspaceEdit { constructor() { this.edits = []; } insert(uri, position, text) { this.edits.push({ uri, position, text }); } }
class EventEmitter {
    constructor() {
        this.listeners = new Set();
        this.event = (callback, self) => {
            const listener = callback.bind(self);
            this.listeners.add(listener);
            return { dispose: () => this.listeners.delete(listener) };
        };
    }
    fire(value) { for (const listener of [...this.listeners]) listener(value); }
    dispose() { this.listeners.clear(); }
}
class Uri {
    constructor(file) { Object.assign(this, { scheme: 'file', path: file, fsPath: file }); }
    toString() { return 'file://' + encodeURI(this.path); }
    static file(file) { return new Uri(file); }
    static parse(text) { return new Uri(decodeURI(text.replace('file://', ''))); }
}
class CancellationTokenSource { constructor() { this.token = { isCancellationRequested: false, onCancellationRequested: () => disposable }; } cancel() {} dispose() {} }

// The module with what the client needs for findings; an event it asks for exists, a class is empty and a registration does nothing.
function createVscode(folder, document, cli) {
    const events = new Map(), findings = new Map(), watchers = [], messages = [], providers = {}, sources = {}, edits = [];
    const event = name => { if (!events.has(name)) events.set(name, new EventEmitter()); return events.get(name).event; };
    const open = (known, name) => new Proxy(known, { get(target, key) {
        if (key in target || typeof key === 'symbol') return target[key];
        if (/^on[A-Z]/.test(key)) return event(name + key);
        if (/^[A-Z]/.test(key)) return target[key] = class { dispose() {} };
        return /^(register|create)/.test(key) ? () => disposable : undefined;
    } });
    const workspaceFolder = { uri: Uri.file(folder), name: 'project', index: 0 };
    const item = { show() {}, hide() {}, dispose() {} };
    const provide = kind => (_selector, provider) => { providers[kind] = provider; return disposable; };
    const say = async (...args) => { messages.push(args); };
    const vscode = open({
        version: '1.94.0', Position, Range, Diagnostic, EventEmitter, Uri, CancellationTokenSource, CodeActionKind, WorkspaceEdit,
        StatusBarAlignment: { Right: 2 }, DiagnosticSeverity: { Error: 0, Warning: 1, Information: 2, Hint: 3 }, DiagnosticTag: {},
        env: { language: 'en', appName: 'Test', onDidChangeTelemetryEnabled: () => disposable },
        workspace: open({
            isTrusted: true, textDocuments: [document], notebookDocuments: [], workspaceFolders: [workspaceFolder], getWorkspaceFolder: () => workspaceFolder,
            getConfiguration: () => ({ get: (_name, value) => value, inspect: () => ({ globalValue: cli }) }),
            registerTextDocumentContentProvider(scheme, provider) { sources[scheme] = provider; return disposable; },
            async openTextDocument(uri) { return { getText: () => fs.readFileSync(uri.fsPath, 'utf8') }; },
            async applyEdit(edit) { edits.push(...edit.edits); return true; },
            createFileSystemWatcher(pattern) { watchers.push(pattern.pattern ?? pattern); return { onDidCreate: () => disposable, onDidChange: () => disposable, onDidDelete: () => disposable, dispose() {} }; },
        }, 'workspace.'),
        window: open({
            activeTextEditor: { document }, visibleTextEditors: [], tabGroups: open({ all: [] }, 'tabs.'), createStatusBarItem: () => item,
            createOutputChannel: () => ({ append() {}, appendLine() {}, show() {}, dispose() {} }), showWarningMessage: say, showErrorMessage: say, showInformationMessage: say,
        }, 'window.'),
        languages: open({
            registerCompletionItemProvider: provide('completion'), registerHoverProvider: provide('hover'), registerDefinitionProvider: provide('definition'), registerReferenceProvider: provide('uses'),
            registerDocumentFormattingEditProvider: provide('formatting'), registerDocumentRangeFormattingEditProvider: provide('rangeFormatting'), registerCodeActionsProvider: provide('actions'),
            match: (selector, text) => selector.some?.(part => part.language === text.languageId && (!part.scheme || part.scheme === text.uri.scheme)) ? 10 : 0,
            createDiagnosticCollection: () => ({ set(uri, value) { findings.set(uri.toString(), value); }, delete(uri) { findings.delete(uri.toString()); }, clear() {}, dispose() {} }),
        }, 'languages.'),
        commands: open({ registerCommand: () => disposable }, 'commands.'),
    }, '');
    return { vscode, events, findings, watchers, messages, item, providers, sources, edits };
}

test('the packaged client shows the findings and the help of the real server while the user types', { skip }, async t => {
    const folder = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), 'ges vscode-')));
    t.after(() => fs.rmSync(folder, { recursive: true, force: true }));
    const cli = path.join(folder, 'dotnet-ges');
    fs.writeFileSync(cli, `#!/bin/sh\nexec dotnet '${tool}' "$@"\n`, { mode: 0o755 });
    fs.writeFileSync(path.join(folder, 'build.gesd'), ":Schema(:GesBuild)\nsteps: [scripts #all, files: ['*.ges'], headers #license, files: ['new/*'], lines: ['Copyright 2026 Ada']]\n");
    fs.writeFileSync(path.join(folder, 'a.ges'), 'on Main(args) { emit ConsoleOut(1) }\n');
    const document = { languageId: 'ges', version: 1, isDirty: true, uri: Uri.file(path.join(folder, 'a.ges')), text: "on Main(args) {\n  emit ConsoleOut('é😀', nope)\n}\n", getText() { return this.text; } };
    const h = createVscode(folder, document, cli);
    const load = Module._load;
    Module._load = function (name, ...rest) { return name === 'vscode' ? h.vscode : load.call(this, name, ...rest); };
    t.after(() => { Module._load = load; });
    const found = async expected => {
        const wanted = JSON.stringify(expected);
        let actual;
        for (let waited = 0; waited < 20000; waited += 50) {
            actual = JSON.stringify((h.findings.get(document.uri.toString()) ?? []).map(finding => [finding.code, finding.range.start.line, finding.range.start.character]));
            if (actual === wanted) return;
            await later(50);
        }
        assert.equal(actual, wanted);
    };
    const type = (start, end, text) => {
        const lines = document.text.split('\n');
        lines[1] = lines[1].slice(0, start) + text + lines[1].slice(end);
        document.text = lines.join('\n');
        document.version++;
        h.events.get('workspace.onDidChangeTextDocument').fire({ document, contentChanges: [{ range: new Range(1, start, 1, end), rangeLength: end - start, text }], reason: undefined });
    };
    let isSyntaxOnly = true;
    const context = { subscriptions: [], globalState: { get() {}, async update() {} } };
    const server = require(path.join(root, 'language-server.js')).registerLanguageServer(h.vscode, context, { append() {}, appendLine() {}, show() {} },
        { completions: () => ({ dispose() { isSyntaxOnly = false; } }) });
    await server.settled();
    assert.deepEqual(h.messages, []);
    await found([['validate.unresolvedVariable', 1, 25]]);
    assert.match(h.item.text, /^GES \d+\.\d+\.\d+/);
    assert.match(h.item.tooltip, /scripts all/);
    assert.deepEqual(h.watchers, ['**/*.{ges,gess,gesd}']);
    type(25, 29, '12');
    await found([]);
    type(18, 23, 'nix');
    await found([['validate.unresolvedVariable', 1, 18]]);
    // The server's completion stands in for that of the syntax, and a source of GES has a text.
    assert.equal(isSyntaxOnly, false);
    assert.deepEqual(Object.keys(h.providers).sort(), ['actions', 'completion', 'definition', 'formatting', 'hover', 'rangeFormatting', 'uses']);
    const source = h.sources.ges.provideTextDocumentContent({ toString: () => 'ges:/ges.geometry.gess' });
    assert.match(await source, /^module ges\.geometry$/m);
    // Only a new file that is empty gets the header, and only as an edit of the editor.
    fs.mkdirSync(path.join(folder, 'new'));
    const files = [['a.ges', ''], ['b.gess', 'schema :A as {}\n'], ['c.txt', ''], ['d.gesd', '']].map(([name, text]) => {
        fs.writeFileSync(path.join(folder, 'new', name), text);
        return Uri.file(path.join(folder, 'new', name));
    });
    h.events.get('workspace.onDidCreateFiles').fire({ files });
    for (let waited = 0; waited < 20000 && h.edits.length < 2; waited += 50) await later(50);
    assert.deepEqual(h.edits.map(edit => [path.basename(edit.uri.fsPath), edit.position.line, edit.text]), [['a.ges', 0, '// Copyright 2026 Ada\n'], ['d.gesd', 0, '// Copyright 2026 Ada\n']]);
    assert.equal(fs.readFileSync(files[0].fsPath, 'utf8'), '');
    await server.stop();
});
