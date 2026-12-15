'use strict';

const vscode = require('vscode');
const { execFile } = require('child_process');
const fs = require('fs');
const path = require('path');
const { groupDiagnostics } = require('./diagnostics');

let diagnostics;
let output;
let status;
let running = new Map(); // root → ChildProcess
let timers = new Map(); // file → timeout
let validatedRoots = new Map(); // root → Set<file>

function config() {
  return vscode.workspace.getConfiguration('cubic');
}

function workspaceFolder(document) {
  const folder = vscode.workspace.getWorkspaceFolder(document.uri);
  return folder ? folder.uri.fsPath : path.dirname(document.uri.fsPath);
}

function scriptsRoot(document) {
  const setting = String(config().get('scriptsRoot', '') || '').trim();
  if (!setting) return path.dirname(document.uri.fsPath);
  const folder = workspaceFolder(document);
  return setting
    .replace(/\$\{workspaceFolder\}/g, folder)
    .replace(/\$\{fileDirname\}/g, path.dirname(document.uri.fsPath));
}

function cliCommand(document) {
  let cliPath = String(config().get('cliPath', '') || '').trim();
  if (!cliPath) return null;
  if (!path.isAbsolute(cliPath)) cliPath = path.resolve(workspaceFolder(document), cliPath);

  const extra = config().get('cliArgs', []);
  const args = [...(Array.isArray(extra) ? extra : []), 'cubic', 'check'];
  if (cliPath.toLowerCase().endsWith('.dll')) {
    return { command: 'dotnet', args: [cliPath, ...args], cliPath };
  }
  return { command: cliPath, args, cliPath };
}

function activate(context) {
  diagnostics = vscode.languages.createDiagnosticCollection('cubic');
  output = vscode.window.createOutputChannel('cubic script');
  status = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Left, 50);
  status.command = 'cubic.showOutput';
  status.text = '$(check) cubic';
  status.tooltip = 'cubic script: проверка скриптов';
  status.show();
  context.subscriptions.push(diagnostics, output, status);

  const validate = (document) => {
    if (!document || document.languageId !== 'cubic' || document.uri.scheme !== 'file') return;
    const key = document.uri.fsPath;
    if (timers.has(key)) clearTimeout(timers.get(key));
    timers.set(key, setTimeout(() => {
      timers.delete(key);
      runCheck(document, false);
    }, 300));
  };

  context.subscriptions.push(vscode.workspace.onDidOpenTextDocument((document) => {
    if (config().get('validateOnOpen', true)) validate(document);
  }));
  context.subscriptions.push(vscode.workspace.onDidSaveTextDocument((document) => {
    if (config().get('validateOnSave', true)) validate(document);
  }));
  context.subscriptions.push(vscode.commands.registerCommand('cubic.check', () => {
    const editor = vscode.window.activeTextEditor;
    if (editor && editor.document.languageId === 'cubic') runCheck(editor.document, true);
    else vscode.window.showInformationMessage('Откройте файл .cubic.');
  }));
  context.subscriptions.push(vscode.commands.registerCommand('cubic.showOutput', () => {
    output.show(true);
    const editor = vscode.window.activeTextEditor;
    if (editor && editor.document.languageId === 'cubic') runCheck(editor.document, true);
  }));
  context.subscriptions.push(vscode.workspace.onDidChangeConfiguration((event) => {
    if (!event.affectsConfiguration('cubic')) return;
    diagnostics.clear();
    validatedRoots.clear();
    for (const editor of vscode.window.visibleTextEditors) {
      if (editor.document.languageId === 'cubic') validate(editor.document);
    }
  }));

  for (const document of vscode.workspace.textDocuments) {
    if (document.languageId === 'cubic' && config().get('validateOnOpen', true)) validate(document);
  }
}

function deactivate() {
  for (const child of running.values()) {
    try { child.kill(); } catch (_) { /* уже завершён */ }
  }
  running.clear();
  for (const timer of timers.values()) clearTimeout(timer);
  timers.clear();
}

function runCheck(document, manual) {
  if (!document || document.languageId !== 'cubic' || document.uri.scheme !== 'file') return;
  const root = scriptsRoot(document);
  const cli = cliCommand(document);
  if (!cli) {
    status.text = '$(circle-slash) cubic: проверка выключена';
    if (manual) {
      output.appendLine('cubic.cliPath не задан: подсветка работает, проверка выключена.');
      output.show(true);
    }
    return;
  }
  if (!fs.existsSync(root)) {
    status.text = '$(alert) cubic: нет папки скриптов';
    if (manual) output.appendLine('Папка скриптов не найдена: ' + root);
    return;
  }

  const previous = running.get(root);
  if (previous) {
    try { previous.kill(); } catch (_) { /* уже завершён */ }
    running.delete(root);
  }

  const args = [...cli.args, '--scripts', root, '--json'];
  const timeout = Math.max(1000, Number(config().get('timeoutMs', 30000)) || 30000);
  status.text = '$(sync~spin) cubic: проверка…';
  output.appendLine('> ' + cli.command + ' ' + args.join(' '));

  const child = execFile(cli.command, args, {
    cwd: workspaceFolder(document),
    timeout,
    maxBuffer: 16 * 1024 * 1024,
    windowsHide: true
  }, (error, stdout, stderr) => {
    running.delete(root);
    if (stderr && stderr.trim()) output.appendLine(stderr.trim());

    if (error && error.killed) {
      status.text = '$(x) cubic: остановлено';
      return;
    }

    let parsed;
    try {
      parsed = JSON.parse(String(stdout || '').trim());
    } catch (_) {
      status.text = '$(alert) cubic: ошибка CLI';
      output.appendLine('Не удалось разобрать JSON ответа CLI.');
      if (stdout) output.appendLine(String(stdout));
      if (error) output.appendLine(String(error.message || error));
      if (manual) output.show(true);
      return;
    }

    applyDiagnostics(root, parsed);
  });
  running.set(root, child);
}

function applyDiagnostics(root, result) {
  const grouped = groupDiagnostics(root, result);
  const previous = validatedRoots.get(root) || new Set();
  for (const file of previous) diagnostics.delete(vscode.Uri.file(file));

  const next = new Set();
  for (const group of grouped.files) {
    const uri = vscode.Uri.file(group.file);
    const items = group.diagnostics.map((item) => {
      const range = new vscode.Range(item.line, item.column, item.line, item.column + 1);
      const diagnostic = new vscode.Diagnostic(
        range,
        item.message,
        item.severity === 'warning'
          ? vscode.DiagnosticSeverity.Warning
          : vscode.DiagnosticSeverity.Error
      );
      diagnostic.source = 'cubic';
      diagnostic.code = item.code;
      return diagnostic;
    });
    diagnostics.set(uri, items);
    next.add(group.file);
  }
  validatedRoots.set(root, next);

  status.text = grouped.errors === 0 && grouped.warnings === 0
    ? '$(check) cubic: ok'
    : '$(alert) cubic: ' + grouped.errors + ' ошибок, ' + grouped.warnings + ' предупреждений';
  output.appendLine('cubic: ' + grouped.errors + ' ошибок, ' + grouped.warnings
    + ' предупреждений (' + root + ').');
}

module.exports = { activate, deactivate };
