// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0
'use strict';

// Starts the language server of the installed CLI, `dotnet ges lsp`, and shows its state in the status bar.
const { spawn } = require('node:child_process');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');

const LANGUAGES = ['ges', 'gess', 'gesd'];
const INSTALL = 'dotnet tool install --global GameEventScript.Tool';
const UPDATE = 'dotnet tool update --global GameEventScript.Tool';
const HIDDEN = 'ges.languageServer.hideMissing';

// The programs to try: the configured one alone, otherwise dotnet-ges and then ges, each on the PATH and in the folder of .NET tools.
async function findCandidates(configured, { environment = process.env, home = os.homedir(), platform = process.platform } = {}) {
    if (configured) return [configured];
    const windows = platform === 'win32';
    const variable = Object.keys(environment).find(name => windows ? name.toUpperCase() === 'PATH' : name === 'PATH');
    const folders = (environment[variable] ?? '').split(windows ? ';' : ':').filter(folder => path.isAbsolute(folder));
    folders.push(path.join(home, '.dotnet', 'tools'));
    const found = [];
    for (const name of ['dotnet-ges', 'ges']) {
        for (const folder of folders) {
            const file = path.join(folder, windows ? name + '.exe' : name);
            try {
                await fs.access(file, windows ? fs.constants.F_OK : fs.constants.X_OK);
                if ((await fs.stat(file)).isFile() && !found.includes(file)) found.push(file);
            } catch {
                // Not here.
            }
        }
    }
    return found;
}

// Asks a program for its language server: its name and version, or null if it gives no answer to `initialize`.
function probe(command, { timeout = 10000 } = {}) {
    return new Promise(resolve => {
        const child = spawn(command, ['lsp', '--stdio'], { stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true });
        let received = Buffer.alloc(0);
        let settled = false;
        const finish = value => {
            if (settled) return;
            settled = true;
            clearTimeout(timer);
            if (value) {
                send({ jsonrpc: '2.0', id: 2, method: 'shutdown' });
                send({ jsonrpc: '2.0', method: 'exit' });
                child.stdin.end();
                // A server that stays is not wanted anymore.
                const end = setTimeout(() => child.kill(), 2000);
                child.once('exit', () => clearTimeout(end));
            } else {
                child.kill();
            }
            resolve(value);
        };
        const send = message => {
            const body = Buffer.from(JSON.stringify(message));
            child.stdin.write(`Content-Length: ${body.length}\r\n\r\n`);
            child.stdin.write(body);
        };
        const timer = setTimeout(() => finish(null), timeout);
        child.on('error', () => finish(null));
        child.on('exit', () => finish(null));
        child.stdin.on('error', () => {});
        child.stdout.on('data', data => {
            received = Buffer.concat([received, data]);
            const end = received.indexOf('\r\n\r\n');
            const length = end < 0 ? null : /^Content-Length: *(\d+)/im.exec(received.subarray(0, end).toString('latin1'));
            if (end < 0 ? received.length > 8192 : !length || Number(length[1]) > 1 << 20) return finish(null);
            if (end < 0 || received.length < end + 4 + Number(length[1])) return undefined;
            try {
                const answer = JSON.parse(received.subarray(end + 4, end + 4 + Number(length[1])).toString('utf8'));
                return finish(answer.result?.capabilities ? { name: answer.result.serverInfo?.name ?? 'GES', version: answer.result.serverInfo?.version ?? '' } : null);
            } catch {
                return finish(null);
            }
        });
        send({ jsonrpc: '2.0', id: 1, method: 'initialize', params: { processId: process.pid, rootUri: null, capabilities: {} } });
    });
}

// `load` gives the client library, which needs a running VS Code.
function registerLanguageServer(vscode, context, output, { completions, load = () => require('vscode-languageclient/node'), environment } = {}) {
    const states = new Map();
    const item = vscode.window.createStatusBarItem('ges.languageServer', vscode.StatusBarAlignment.Right, 100);
    item.name = 'GES Language Server';
    item.command = 'ges.showLanguageServerLog';
    let client = null, version = '', problem = '', isStarting = false, traceOutput = null;
    let syntaxOnly = completions?.();
    // Starts and stops follow each other, so that two changes of the settings never run two servers.
    let work = Promise.resolve();

    const settings = () => vscode.workspace.getConfiguration('ges');

    function show() {
        const document = vscode.window.activeTextEditor?.document;
        if (!document || !LANGUAGES.includes(document.languageId) || !settings().get('languageServer', true)) return item.hide();
        const state = client && states.get(document.uri.toString());
        if (!vscode.workspace.isTrusted) {
            item.text = '$(circle-slash) GES';
            item.tooltip = 'The GES language server starts in trusted workspaces only.';
        } else if (isStarting) {
            item.text = '$(loading~spin) GES';
            item.tooltip = 'The GES language server is starting.';
        } else if (!client) {
            item.text = '$(warning) GES';
            item.tooltip = problem;
        } else {
            const icon = state?.state === 'searching' ? '$(loading~spin) ' : !state || state.state === 'checked' ? '' : '$(info) ';
            // The part behind the plus sign is the commit of a build.
            item.text = `${icon}GES ${version.split('+')[0]}`;
            item.tooltip = `${state?.message || 'The GES language server is running.'}\nVersion ${version}`;
        }
        return item.show();
    }

    async function missing(configured, tried) {
        problem = tried.length === 0 ? 'No GES CLI was found, so GES files are not checked.'
            : `${tried.join(' and ')} ${tried.length === 1 ? 'has' : 'have'} no language server: it is older, or the Swift CLI, which has none yet.`;
        output.appendLine(problem);
        show();
        if (context.globalState.get(HIDDEN)) return;
        const command = tried.some(file => path.basename(file).startsWith('dotnet-ges')) ? UPDATE : INSTALL;
        const buttons = configured ? ['Open Settings', 'Do Not Show Again'] : ['Copy Command', 'Do Not Show Again'];
        const hint = configured ? 'Change ges.cliPath, or remove it to look for dotnet-ges.' : `Run: ${command}`;
        const choice = await vscode.window.showWarningMessage(`${problem} ${hint}`, ...buttons);
        if (choice === 'Copy Command') await vscode.env.clipboard.writeText(command);
        if (choice === 'Open Settings') await vscode.commands.executeCommand('workbench.action.openSettings', 'ges.cliPath');
        if (choice === 'Do Not Show Again') await context.globalState.update(HIDDEN, true);
    }

    async function start() {
        if (client || !vscode.workspace.isTrusted || !settings().get('languageServer', true)) return show();
        isStarting = true;
        show();
        try {
            const inspected = settings().inspect('cliPath');
            const configured = (inspected?.globalValue ?? '').trim();
            const candidates = await findCandidates(configured, environment);
            let command = null, server = null;
            for (const candidate of candidates) {
                server = await probe(candidate);
                if (server) {
                    command = candidate;
                    break;
                }
            }
            if (!server) {
                isStarting = false;
                // The message waits for the user, which must not hold up a later start.
                missing(configured, candidates).catch(error => output.appendLine(error.message));
                return undefined;
            }
            const { LanguageClient, TransportKind } = load();
            const started = new LanguageClient('ges', 'GES Language Server', { command, args: ['lsp'], transport: TransportKind.stdio }, {
                documentSelector: LANGUAGES.flatMap(language => ['file', 'untitled'].map(scheme => ({ language, scheme }))),
                outputChannel: output,
                traceOutputChannel: traceOutput ??= vscode.window.createOutputChannel('GES Language Server Trace'),
                diagnosticCollectionName: 'ges',
            });
            started.registerFeature({
                fillClientCapabilities(capabilities) { capabilities.experimental = { ...capabilities.experimental, gesStatus: true, gesSource: true }; },
                initialize() {}, getState() { return { kind: 'static' }; }, clear() {},
            });
            started.onNotification('ges/status', state => {
                states.set(vscode.Uri.parse(state.uri).toString(), state);
                show();
            });
            await started.start();
            client = started;
            version = started.initializeResult?.serverInfo?.version ?? server.version;
            output.appendLine(`The language server is ${command}, version ${version}.`);
            if (started.initializeResult?.capabilities?.completionProvider) {
                syntaxOnly?.dispose();
                syntaxOnly = null;
            }
        } catch (error) {
            problem = `The GES language server did not start. ${error.message}`;
            output.appendLine(problem);
        } finally {
            isStarting = false;
            show();
        }
        return undefined;
    }

    async function stop() {
        const stopped = client;
        client = null;
        states.clear();
        if (!stopped) return;
        try {
            await stopped.stop();
        } catch (error) {
            output.appendLine(error.message);
        }
        syntaxOnly ??= completions?.();
    }

    // A file that the user creates in VS Code gets the header of its `headers` step, as an edit that is not saved. Only an empty one does.
    async function insertHeaders(files) {
        for (const uri of files) {
            if (uri.scheme !== 'file' || !LANGUAGES.includes(path.extname(uri.fsPath).slice(1).toLowerCase())) continue;
            if (!client?.initializeResult?.capabilities?.experimental?.gesFeatures?.includes('header')) return;
            try {
                const document = await vscode.workspace.openTextDocument(uri);
                if (document.getText() !== '') continue;
                const text = (await client.sendRequest('ges/header', { uri: uri.toString() }))?.text;
                if (!text || document.getText() !== '') continue;
                const edit = new vscode.WorkspaceEdit();
                edit.insert(uri, new vscode.Position(0, 0), text);
                await vscode.workspace.applyEdit(edit);
            } catch (error) {
                output.appendLine(error.message);
            }
        }
    }

    const queue = (...steps) => work = steps.reduce((before, step) => before.then(step), work);
    context.subscriptions.push(item,
        // The schemas of GES have no file. A definition in one opens its text, which the server gives, as a read-only document.
        vscode.workspace.registerTextDocumentContentProvider('ges', {
            provideTextDocumentContent: async uri => (await client?.sendRequest('ges/source', { uri: uri.toString() }))?.text ?? '',
        }),
        { dispose() { syntaxOnly?.dispose(); traceOutput?.dispose(); } },
        vscode.window.onDidChangeActiveTextEditor(show),
        vscode.workspace.onDidCreateFiles(event => insertHeaders(event.files)),
        vscode.workspace.onDidGrantWorkspaceTrust(() => queue(start)),
        vscode.workspace.onDidChangeConfiguration(event => {
            if (event.affectsConfiguration('ges.languageServer') || event.affectsConfiguration('ges.cliPath')) queue(stop, start);
        }),
        vscode.commands.registerCommand('ges.restartLanguageServer', () => queue(stop, start)),
        vscode.commands.registerCommand('ges.showLanguageServerLog', () => output.show(true)));
    queue(start);
    return { stop: () => queue(stop), settled: () => work };
}

module.exports = { registerLanguageServer, findCandidates, probe };
