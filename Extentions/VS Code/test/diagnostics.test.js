'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const { groupDiagnostics, normalizeSeverity } = require('../diagnostics');

test('normalizeSeverity: только warning остаётся warning', () => {
  assert.equal(normalizeSeverity('warning'), 'warning');
  assert.equal(normalizeSeverity('error'), 'error');
  assert.equal(normalizeSeverity(undefined), 'error');
});

test('groupDiagnostics: группирует по файлам и переводит позиции в 0-based', () => {
  const root = path.join(process.cwd(), 'scripts');
  const result = groupDiagnostics(root, {
    diagnostics: [
      { file: path.join(root, 'a.cubic'), line: 3, column: 5, severity: 'error', code: 'x', message: 'bad' },
      { file: 'sub/b.cubic', line: 1, column: 2, severity: 'warning', code: 'w', message: 'warn' },
      { file: '', line: 1, column: 1, severity: 'error', message: 'no file' }
    ]
  });

  assert.equal(result.errors, 2);
  assert.equal(result.warnings, 1);
  assert.equal(result.files.length, 2);

  const a = result.files.find((f) => f.file.endsWith('a.cubic'));
  assert.deepEqual(a.diagnostics[0], {
    line: 2, column: 4, severity: 'error', code: 'x', message: 'bad'
  });

  const b = result.files.find((f) => f.file.endsWith('b.cubic'));
  assert.equal(b.file, path.resolve(root, 'sub/b.cubic'));
});

test('groupDiagnostics: файлы вне корня не подписываются', () => {
  const root = path.join(process.cwd(), 'scripts');
  const result = groupDiagnostics(root, {
    diagnostics: [
      { file: path.join(process.cwd(), 'other.cubic'), line: 1, column: 1, severity: 'error', message: 'x' }
    ]
  });

  assert.equal(result.files.length, 0);
  assert.equal(result.errors, 1);
});

test('TextMate-грамматика валидна и объявляет scope source.cubic', () => {
  const grammar = require('../syntaxes/cubic.tmLanguage.json');
  assert.equal(grammar.scopeName, 'source.cubic');
  assert.ok(grammar.patterns.length > 0);
  assert.ok(grammar.repository.strings);
});

test('манифест расширения объявляет язык cubic', () => {
  const pkg = require('../package.json');
  assert.equal(pkg.contributes.languages[0].id, 'cubic');
  assert.equal(pkg.contributes.grammars[0].scopeName, 'source.cubic');
});
