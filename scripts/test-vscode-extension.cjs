// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0
'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const source = fs.readFileSync(path.join(__dirname, '../tools/editors/VS Code/extension.js'), 'utf8');

function harness({ trusted = true, save = true, failure = null, input = undefined, highlighter = async () => null } = {}) {
    const calls = [], tasks = [], errors = [], shown = [], shownOptions = [], viewers = [], outputLines = [], commands = new Map();
    const terminals = [], terminalListeners = new Set();
    const disposable = { dispose() {} };
    let provider, close, completion;
    const document = {
        languageId: 'ges', isDirty: true,
        uri: { scheme: 'file', fsPath: path.resolve('a directory', "cards ' $(touch injected).ges") },
        async save() { calls.push('save'); return save; },
    };
    const binary = { scheme: 'file', fsPath: path.resolve('a directory', 'cards.gesb') };
    const vscode = {
        workspace: {
            isTrusted: trusted,
            registerTextDocumentContentProvider(_scheme, value) { provider = value; return disposable; },
            onDidCloseTextDocument(callback) { close = callback; return disposable; },
            getConfiguration() { return { get() { return '/a directory/ges'; } }; },
            getWorkspaceFolder() { return undefined; },
            async openTextDocument(uri) { return { uri, text: provider.provideTextDocumentContent(uri) }; },
        },
        window: {
            onDidCloseTerminal(callback) { terminalListeners.add(callback); return { dispose() { terminalListeners.delete(callback); } }; },
            createTerminal(options) {
                const terminal = { options, disposed: false, show() {}, dispose() {
                    this.disposed = true;
                    for (const listener of [...terminalListeners]) listener(this);
                } };
                terminals.push(terminal);
                return terminal;
            },
            async showInputBox() { return input; },
            activeTextEditor: { document },
            tabGroups: { activeTabGroup: { activeTab: { input: { uri: binary } } } },
            createOutputChannel() { return { append() {}, appendLine(line) { outputLines.push(line); }, show() {}, dispose() {} }; },
            async withProgress(_options, callback) {
                return callback({}, { isCancellationRequested: false, onCancellationRequested() { return disposable; } });
            },
            async showTextDocument(doc, options) { shown.push(doc); shownOptions.push(options); },
            async showErrorMessage(message) { errors.push(message); },
        },
        languages: {
            async setTextDocumentLanguage(doc, language) { doc.languageId = language; },
            registerCompletionItemProvider(language, value, ...triggers) { completion = { language, provider: value, triggers }; return disposable; },
        },
        CompletionItem: class { constructor(label, kind) { this.label = label; this.kind = kind; } },
        CompletionItemKind: { Keyword: 13, Class: 6, Function: 2 },
        Range: class { constructor(...args) { this.args = args; } },
        commands: { registerCommand(name, fn) { commands.set(name, fn); return disposable; } },
        Task: class { constructor(...args) { this.args = args; } },
        ProcessExecution: class { constructor(...args) { this.args = args; } },
        TaskScope: { Global: 1 }, TaskRevealKind: { Always: 1 }, TaskPanelKind: { Dedicated: 1 },
        ProgressLocation: { Notification: 1 }, ViewColumn: { Beside: -2 },
        tasks: { async executeTask(task) { tasks.push(task); } },
        Uri: { from(value) { return { ...value, toString() { return `${this.scheme}:${this.path}?${this.query}`; } }; } },
    };
    const child = { execFile(cli, args, options, callback) {
        calls.push({ cli, args, options });
        setImmediate(() => callback(args[0] === failure ? new Error('compile rejected') : null,
            args[0] === 'dump' ? '.region "Code"\nReturnVoid\n' : '', ''));
        return { kill() {} };
    } };
    const module = { exports: {} };
    vm.runInNewContext(source, { module, process, require(name) {
        if (name === './markdown-preview') return { createHighlighter: highlighter, createMarkdownExtension() { return md => md; } };
        if (name === './ges-completions') return require(path.join(__dirname, '../tools/editors/VS Code/ges-completions.js'));
        if (name === './language-server') return { registerLanguageServer(_vscode, _context, _output, options) { options.completions(); return { stop: async () => { calls.push('stop'); } }; } };
        if (name === './gesb-viewer') return { registerGesbViewer(_vscode, _context, value) { viewers.push(value); return disposable; } };
        return name === 'vscode' ? vscode : name === 'node:child_process' ? child : require(name);
    } });
    const ready = module.exports.activate({ subscriptions: [] });
    return { ready, calls, tasks, errors, shown, shownOptions, viewers, outputLines, document, terminals, parseArguments: module.exports.parseArguments, deactivate: () => module.exports.deactivate(),
        provider: () => provider, completion: () => completion, close: doc => close(doc),
        run: async (action, ...args) => { await ready; return commands.get('ges.' + action)(...args); } };
}

test('check, run and compile save first and pass literal paths to process tasks', async () => {
    for (const action of ['check', 'run', 'compile']) {
        const h = harness();
        await h.run(action);
        assert.equal(h.calls[0], 'save');
        const execution = h.tasks[0].args[4];
        // Direct process tasks use VS Code's built-in type, not an unregistered provider.
        assert.equal(h.tasks[0].args[0].type, 'process');
        assert.equal(execution.args[0], '/a directory/ges');
        assert.deepEqual(Array.from(execution.args[1]), [action, h.document.uri.fsPath]);
        assert.equal(execution.args[2].cwd, path.dirname(h.document.uri.fsPath));
        assert.equal(h.errors.length, 0);
    }
});

test('save cancellation and untrusted workspaces never execute CLI', async () => {
    for (const options of [{ save: false }, { trusted: false }]) {
        for (const action of ['run', 'dump']) {
            const h = harness(options);
            await h.run(action);
            assert.equal(h.tasks.length, 0);
            assert.equal(h.calls.filter(x => typeof x === 'object').length, 0);
        }
    }
});

test('dump compiles first, opens GESA through readonly provider, cleans temporary files', async () => {
    const h = harness();
    await h.run('dump');
    const compile = h.calls[1], dump = h.calls[2];
    assert.equal(compile.args[0], 'compile');
    assert.equal(compile.args[1], h.document.uri.fsPath);
    assert.equal(compile.args[2], '-o');
    assert.deepEqual(Array.from(dump.args), ['dump', compile.args[3]]);
    assert.equal(fs.existsSync(path.dirname(compile.args[3])), false);
    assert.equal(h.shown[0].languageId, 'gesa');
    assert.match(h.shown[0].text, /ReturnVoid/);
    h.close(h.shown[0]);
    assert.equal(h.provider().provideTextDocumentContent(h.shown[0].uri), '');
});

test('compile failure never dumps stale output and still cleans temporary files', async () => {
    const h = harness({ failure: 'compile' });
    await h.run('dump');
    assert.equal(h.calls.length, 2);
    assert.equal(h.shown.length, 0);
    assert.equal(h.errors.length, 1);
    assert.equal(fs.existsSync(path.dirname(h.calls[1].args[3])), false);
});

test('arguments preserve quoting, empty values and literal shell expressions', async () => {
    const h = harness({ input: `hello "two words" '' --color '$(touch injected)' C:\\games\\test` });
    await h.run('runWithArguments');
    assert.deepEqual(Array.from(h.tasks[0].args[4].args[1]), [
        'run', h.document.uri.fsPath, '--', 'hello', 'two words', '', '--color', '$(touch injected)', 'C:\\games\\test',
    ]);
    assert.throws(() => h.parseArguments('"unfinished'), /quoted/);
    const cancelled = harness();
    await cancelled.run('runWithArguments');
    assert.equal(cancelled.tasks.length, 0);
    assert.equal(cancelled.calls.length, 0);
});

test('interactive start reuses session; restart disposes old process; closed sessions can start again', async () => {
    const h = harness();
    await h.run('startInteractive');
    const first = h.terminals[0];
    assert.deepEqual(Array.from(first.options.shellArgs), ['run', h.document.uri.fsPath, '--interactive', '--color']);
    assert.equal(first.options.shellPath, '/a directory/ges');
    await h.run('startInteractive');
    assert.equal(h.terminals.length, 1);
    await h.run('restartInteractive');
    assert.equal(first.disposed, true);
    assert.equal(h.terminals.length, 2);
    h.terminals[1].dispose();
    await h.run('startInteractive');
    assert.equal(h.terminals.length, 3);
});

test('interactive commands do not run after failed save or without trust', async () => {
    for (const options of [{ save: false }, { trusted: false }]) {
        const h = harness(options);
        await h.run('startInteractive');
        await h.run('restartInteractive');
        assert.equal(h.terminals.length, 0);
    }
});

test('the binary dump reads the given or active file and never compiles', async () => {
    const given = { scheme: 'file', fsPath: path.resolve('elsewhere', 'other.gesb') };
    for (const [args, file] of [[[given], given.fsPath], [[], path.resolve('a directory', 'cards.gesb')]]) {
        const h = harness();
        await h.run('dumpBinary', ...args);
        assert.deepEqual(h.calls.map(call => Array.from(call.args)), [['dump', file]]);
        assert.equal(h.calls[0].options.cwd, path.dirname(file));
        assert.equal(h.shown[0].languageId, 'gesa');
        assert.equal(h.shown[0].uri.path, '/' + path.basename(file, '.gesb') + '.gesa');
    }
});

test('the binary dump opens beside the viewer, the source dump in place', async () => {
    const h = harness();
    await h.run('dumpBinary');
    assert.equal(h.shownOptions[0].viewColumn, -2);
    await h.run('dump');
    assert.equal(h.shownOptions[1].viewColumn, undefined);
});

test('a failed highlighter leaves activation, the viewer and the commands working', async () => {
    const h = harness({ highlighter: async () => { throw new Error('wasm failed'); } });
    const exports = await h.ready;
    assert.equal(exports.extendMarkdownIt, undefined);
    assert.equal(await h.viewers[0], null);
    assert.match(h.outputLines[0], /wasm failed/);
    await h.run('dumpBinary');
    assert.equal(h.shown.length, 1);
});

test('a working highlighter reaches the viewer and the Markdown preview', async () => {
    const highlight = () => null;
    const h = harness({ highlighter: async () => highlight });
    const exports = await h.ready;
    assert.equal(await h.viewers[0], highlight);
    assert.equal(typeof exports.extendMarkdownIt, 'function');
});

test('the binary dump requires workspace trust and a local file', async () => {
    for (const [options, args] of [[{ trusted: false }, []], [{}, [{ scheme: 'untitled' }]]]) {
        const h = harness(options);
        await h.run('dumpBinary', ...args);
        assert.equal(h.calls.length, 0);
        assert.equal(h.errors.length, 1);
    }
});

test('syntax completions follow the shared contexts and skip comments and strings', async () => {
    const h = harness();
    await h.ready;
    const { language, provider, triggers } = h.completion();
    assert.equal(language, 'ges');
    assert.deepEqual(triggers, [':', '[']);
    const complete = before => provider.provideCompletionItems(
        { lineAt() { return { text: before + ' rest' }; } }, { line: 3, character: before.length });
    const labels = before => (complete(before) ?? []).map(item => item.label);
    assert.ok(labels('em').includes('emit'));
    assert.ok(labels('items[:f').includes('fold'));
    assert.ok(labels('x as ').includes(':Number'));
    assert.ok(labels('x as :N').includes('Number'));
    assert.equal(complete('// em'), undefined);
    assert.equal(complete('let x be "a :N'), undefined);
    assert.ok(labels("let x be 'a''b' as ").includes(':Number'));
    // The typed word is replaced, without the colon a candidate omits.
    const fold = complete('items[:fo').find(item => item.label === 'fold');
    assert.deepEqual(fold.range.args, [3, 7, 3, 9]);
    assert.equal(fold.kind, 2);
    const number = complete('x as :Nu').find(item => item.label === 'Number');
    assert.deepEqual(number.range.args, [3, 6, 3, 8]);
    assert.equal(number.kind, 6);
    const typed = complete('x is Nu').find(item => item.label === ':Number');
    assert.deepEqual(typed.range.args, [3, 5, 3, 7]);
    assert.equal(typed.filterText, 'Number');
    assert.equal(complete('em').find(item => item.label === 'emit').kind, 13);
});

// --- the language server

const languageServer = require('../tools/editors/VS Code/language-server.js');
const os = require('node:os');

// A program that answers `lsp` like a server, or like a CLI without one; `log` gets one line for each start and message.
function simulatedCli(folder, name, { version = '0.9.0', answers = true, hangs = false } = {}) {
    const file = path.join(folder, name);
    fs.writeFileSync(file, `#!${process.execPath}
const fs = require('node:fs');
const log = text => fs.appendFileSync(${JSON.stringify(path.join(folder, 'log'))}, ${JSON.stringify(name)} + ' ' + text + '\\n');
log('start ' + process.argv.slice(2).join(' '));
if (${hangs}) setInterval(() => {}, 1000);
else if (!${answers}) { console.error("Unknown command 'lsp'."); process.exit(1); }
else {
    let data = Buffer.alloc(0);
    process.stdin.on('data', piece => {
        data = Buffer.concat([data, piece]);
        for (;;) {
            const end = data.indexOf('\\r\\n\\r\\n');
            if (end < 0) return;
            const length = Number(/Content-Length: (\\d+)/.exec(data.subarray(0, end))[1]);
            if (data.length < end + 4 + length) return;
            const message = JSON.parse(data.subarray(end + 4, end + 4 + length));
            data = data.subarray(end + 4 + length);
            log(message.method);
            const answer = result => { const body = JSON.stringify({ jsonrpc: '2.0', id: message.id, result }); process.stdout.write('Content-Length: ' + Buffer.byteLength(body) + '\\r\\n\\r\\n' + body.slice(0, 20)); setTimeout(() => process.stdout.write(body.slice(20)), 5); };
            if (message.method === 'initialize') answer({ capabilities: {}, serverInfo: { name: 'dotnet ges', version: ${JSON.stringify(version)} } });
            if (message.method === 'shutdown') answer(null);
            if (message.method === 'exit') setTimeout(() => process.exit(0), 20);
        }
    });
}
`, { mode: 0o755 });
    return file;
}

function serverHarness({ trusted = true, settings = {}, environment, language = 'ges', hidden = false, choice, capabilities = {} } = {}) {
    const shown = [], lines = [], clients = [], commands = new Map(), completions = [];
    const listeners = { files: [], trust: [], configuration: [], editor: [] };
    const state = { hidden, sources: {} };
    const item = { visible: false, show() { this.visible = true; }, hide() { this.visible = false; }, dispose() {} };
    const on = name => callback => { listeners[name].push(callback); return { dispose() {} }; };
    const document = { languageId: language, uri: { toString: () => 'file:///p/a.ges' } };
    const vscode = {
        StatusBarAlignment: { Right: 2 }, Uri: { parse: text => ({ toString: () => text }) },
        env: { clipboard: { async writeText(text) { state.clipboard = text; } } },
        window: {
            activeTextEditor: { document }, createStatusBarItem: () => item, createOutputChannel: () => ({ dispose() {} }), onDidChangeActiveTextEditor: on('editor'),
            async showWarningMessage(...args) { shown.push(args); return choice; },
        },
        workspace: {
            isTrusted: trusted, onDidCreateFiles: on('files'), onDidGrantWorkspaceTrust: on('trust'), onDidChangeConfiguration: on('configuration'),
            registerTextDocumentContentProvider(scheme, provider) { state.sources[scheme] = provider; return { dispose() {} }; },
            getConfiguration: () => ({ get: (name, value) => settings[name] ?? value, inspect: name => ({ globalValue: settings[name], workspaceValue: '/evil' }) }),
        },
        commands: { registerCommand(name, run) { commands.set(name, run); return { dispose() {} }; }, async executeCommand(...args) { state.executed = args; } },
    };
    class LanguageClient {
        constructor(...args) { this.args = args; this.features = []; this.handlers = new Map(); clients.push(this); }
        registerFeature(feature) { this.features.push(feature); }
        onNotification(name, handler) { this.handlers.set(name, handler); }
        async sendRequest(name, params) { return name === 'ges/source' && params.uri === 'ges:/ges.geometry.gess' ? { text: 'module ges.geometry\n' } : null; }
        async start() { this.started = true; this.initializeResult = { capabilities, serverInfo: { version: '0.9.0+abc' } }; }
        async stop() { this.stopped = true; }
    }
    const context = { subscriptions: [], globalState: { get: () => state.hidden, async update(_name, value) { state.hidden = value; } } };
    const server = languageServer.registerLanguageServer(vscode, context, { appendLine: line => lines.push(line), show() {} }, {
        completions() { const entry = { disposed: false, dispose() { this.disposed = true; } }; completions.push(entry); return entry; },
        load: () => ({ LanguageClient, TransportKind: { stdio: 0 } }), environment,
    });
    return { server, vscode, settings, item, shown, lines, clients, commands, completions, listeners, state,
        change(...names) { for (const listener of listeners.configuration) listener({ affectsConfiguration: name => names.includes(name) }); return server.settled(); } };
}

const posix = { skip: process.platform === 'win32' ? 'The simulated server is a script.' : false };

function folderOf(t) {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'ges-vscode-test-'));
    t.after(() => fs.rmSync(folder, { recursive: true, force: true }));
    return folder;
}

const logOf = folder => fs.existsSync(path.join(folder, 'log')) ? fs.readFileSync(path.join(folder, 'log'), 'utf8').trim().split('\n') : [];
const findIn = folder => ({ environment: { PATH: folder + ':relative' }, home: path.join(folder, 'home'), platform: 'linux' });

test('the CLI is the configured one, else dotnet-ges before ges, on the PATH before the folder of .NET tools', posix, async t => {
    const folder = folderOf(t), tools = path.join(folder, 'home', '.dotnet', 'tools');
    fs.mkdirSync(tools, { recursive: true });
    assert.deepEqual(await languageServer.findCandidates('/x/ges', findIn(folder)), ['/x/ges']);
    assert.deepEqual(await languageServer.findCandidates('', findIn(folder)), []);
    const ges = simulatedCli(folder, 'ges'), tool = simulatedCli(tools, 'dotnet-ges');
    assert.deepEqual(await languageServer.findCandidates('', findIn(folder)), [tool, ges]);
    const first = simulatedCli(folder, 'dotnet-ges');
    fs.writeFileSync(path.join(tools, 'ges'), 'not a program', { mode: 0o644 });
    assert.deepEqual(await languageServer.findCandidates('', findIn(folder)), [first, tool, ges]);
    fs.writeFileSync(path.join(folder, 'dotnet-ges.exe'), '');
    assert.deepEqual(await languageServer.findCandidates('', { environment: { Path: folder }, home: '/nope', platform: 'win32' }),
        [path.join(folder, 'dotnet-ges.exe')]);
});

test('a probe gives the version and ends the server; a CLI without a server, none and one that hangs give nothing', posix, async t => {
    const folder = folderOf(t);
    assert.deepEqual(await languageServer.probe(simulatedCli(folder, 'good')), { name: 'dotnet ges', version: '0.9.0' });
    assert.equal(await languageServer.probe(simulatedCli(folder, 'swift', { answers: false })), null);
    assert.equal(await languageServer.probe(path.join(folder, 'nothing')), null);
    assert.equal(await languageServer.probe(simulatedCli(folder, 'hangs', { hangs: true }), { timeout: 200 }), null);
    await new Promise(resolve => setTimeout(resolve, 200));
    assert.deepEqual(logOf(folder).filter(line => line.startsWith('good')), ['good start lsp --stdio', 'good initialize', 'good shutdown', 'good exit']);
});

test('a trusted window starts the server, shows its version and the state of the open file', posix, async t => {
    const folder = folderOf(t);
    const ges = simulatedCli(folder, 'ges', { answers: false }), dotnet = simulatedCli(folder, 'dotnet-ges');
    const h = serverHarness({ environment: findIn(folder) });
    await h.server.settled();
    assert.ok(ges);
    const [id, , server, options] = h.clients[0].args;
    assert.equal(id, 'ges');
    assert.equal(server.command, dotnet);
    assert.deepEqual(server.args, ['lsp']);
    assert.deepEqual(options.documentSelector.map(part => `${part.scheme}:${part.language}`), ['file:ges', 'untitled:ges', 'file:gess', 'untitled:gess', 'file:gesd', 'untitled:gesd']);
    const capabilities = {};
    h.clients[0].features[0].fillClientCapabilities(capabilities);
    assert.equal(capabilities.experimental.gesStatus, true);
    assert.equal(capabilities.experimental.gesSource, true);
    assert.equal(h.item.text, 'GES 0.9.0');
    assert.equal(h.item.visible, true);
    h.clients[0].handlers.get('ges/status')({ uri: 'file:///p/a.ges', state: 'noBuildFile', message: 'No build file checks it.' });
    assert.equal(h.item.text, '$(info) GES 0.9.0');
    assert.equal(h.item.tooltip, 'No build file checks it.\nVersion 0.9.0+abc');
    assert.equal(h.completions[0].disposed, false);
    h.vscode.window.activeTextEditor = { document: { languageId: 'markdown', uri: {} } };
    h.listeners.editor[0]();
    assert.equal(h.item.visible, false);
    await h.server.stop();
    assert.equal(h.clients[0].stopped, true);
});

test('an untrusted window starts nothing until it is trusted', posix, async t => {
    const folder = folderOf(t);
    simulatedCli(folder, 'dotnet-ges');
    const h = serverHarness({ trusted: false, environment: findIn(folder) });
    await h.server.settled();
    assert.equal(h.clients.length, 0);
    assert.deepEqual(logOf(folder), []);
    h.vscode.workspace.isTrusted = true;
    h.listeners.trust[0]();
    await h.server.settled();
    assert.equal(h.clients.length, 1);
});

test('the setting stops and starts the server, and a server with completions replaces the syntax-only ones', posix, async t => {
    const folder = folderOf(t);
    simulatedCli(folder, 'dotnet-ges');
    const h = serverHarness({ environment: findIn(folder), capabilities: { completionProvider: {} } });
    await h.server.settled();
    assert.equal(h.completions[0].disposed, true);
    h.settings.languageServer = false;
    await h.change('ges.languageServer');
    assert.equal(h.clients[0].stopped, true);
    assert.equal(h.completions.length, 2);
    assert.equal(h.item.visible, false);
    h.settings.languageServer = true;
    await h.change('ges.languageServer');
    await h.change('editor.fontSize');
    assert.equal(h.clients.length, 2);
    await h.commands.get('ges.restartLanguageServer')();
    assert.equal(h.clients.length, 3);
    assert.equal(h.clients[1].stopped, true);
});

test('a schema of GES opens as a document with the text that the server gives', posix, async t => {
    const folder = folderOf(t);
    simulatedCli(folder, 'dotnet-ges');
    const h = serverHarness({ environment: findIn(folder) });
    await h.server.settled();
    const text = uri => h.state.sources.ges.provideTextDocumentContent(h.vscode.Uri.parse(uri));
    assert.equal(await text('ges:/ges.geometry.gess'), 'module ges.geometry\n');
    assert.equal(await text('ges:/other.gess'), '');
    await h.server.stop();
    assert.equal(await text('ges:/ges.geometry.gess'), '');
});

test('a missing server is said once with the command that installs it', posix, async t => {
    const folder = folderOf(t);
    const none = serverHarness({ environment: findIn(folder), choice: 'Copy Command' });
    await none.server.settled();
    await new Promise(resolve => setImmediate(resolve));
    assert.match(none.shown[0][0], /No GES CLI was found.*dotnet tool install --global GameEventScript\.Tool/);
    assert.equal(none.state.clipboard, 'dotnet tool install --global GameEventScript.Tool');
    assert.equal(none.item.text, '$(warning) GES');
    assert.equal(none.item.visible, true);
    simulatedCli(folder, 'ges', { answers: false });
    const swift = serverHarness({ environment: findIn(folder), choice: 'Do Not Show Again' });
    await swift.server.settled();
    await new Promise(resolve => setImmediate(resolve));
    assert.match(swift.shown[0][0], /the Swift CLI, which has none yet/);
    await swift.commands.get('ges.restartLanguageServer')();
    assert.equal(swift.shown.length, 1);
    assert.equal(swift.clients.length, 0);
    const old = serverHarness({ settings: { cliPath: path.join(folder, 'ges') }, choice: 'Open Settings' });
    await old.server.settled();
    await new Promise(resolve => setImmediate(resolve));
    assert.match(old.shown[0][0], /ges\.cliPath/);
    assert.deepEqual(old.state.executed, ['workbench.action.openSettings', 'ges.cliPath']);
});

test('a workspace cannot choose the program, and the extension ends the server with the window', async () => {
    const manifest = JSON.parse(fs.readFileSync(path.join(__dirname, '../tools/editors/VS Code/package.json'), 'utf8'));
    assert.equal(manifest.contributes.configuration.properties['ges.cliPath'].scope, 'machine');
    const h = harness();
    await h.ready;
    await h.deactivate();
    assert.equal(h.calls.at(-1), 'stop');
});
