'use strict';

// Чистые функции без зависимости от vscode: их можно тестировать node --test.
const path = require('path');

/** Severity CLI: "error" | "warning"; всё остальное считаем ошибкой. */
function normalizeSeverity(value) {
  return value === 'warning' ? 'warning' : 'error';
}

function isInside(root, file) {
  const normalizedRoot = path.resolve(root).replace(/[\\/]+$/, '');
  const normalizedFile = path.resolve(file);
  const comparison = process.platform === 'win32'
    ? normalizedFile.toLowerCase()
    : normalizedFile;
  const rootComparison = process.platform === 'win32'
    ? normalizedRoot.toLowerCase()
    : normalizedRoot;
  return comparison === rootComparison
    || comparison.startsWith(rootComparison + path.sep);
}

/**
 * JSON `cubic check --json` → файлы с диагностикой.
 * Позиции CLI 1-based, здесь переводятся в 0-based для VS Code.
 */
function groupDiagnostics(root, result) {
  const files = new Map();
  const diagnostics = Array.isArray(result && result.diagnostics) ? result.diagnostics : [];
  let errors = 0;
  let warnings = 0;

  for (const diagnostic of diagnostics) {
    const severity = normalizeSeverity(diagnostic && diagnostic.severity);
    if (severity === 'warning') warnings++;
    else errors++;

    if (!diagnostic || typeof diagnostic.file !== 'string' || diagnostic.file.length === 0) {
      continue;
    }

    const full = path.isAbsolute(diagnostic.file)
      ? path.normalize(diagnostic.file)
      : path.resolve(root, diagnostic.file);
    if (!isInside(root, full)) {
      continue; // не подписываем файлы вне проверяемого корня
    }

    const list = files.get(full) || [];
    list.push({
      line: Math.max(0, Number(diagnostic.line || 1) - 1),
      column: Math.max(0, Number(diagnostic.column || 1) - 1),
      severity,
      code: String(diagnostic.code || ''),
      message: String(diagnostic.message || diagnostic.code || 'cubic')
    });
    files.set(full, list);
  }

  return {
    files: [...files.entries()].map(([file, list]) => ({ file, diagnostics: list })),
    errors,
    warnings
  };
}

module.exports = { groupDiagnostics, normalizeSeverity, isInside };
