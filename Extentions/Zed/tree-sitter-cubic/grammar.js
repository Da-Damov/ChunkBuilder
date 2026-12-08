/**
 * Tree-sitter grammar for cubic script (ChunkBuilder).
 *
 * Whitespace, including newlines, is insignificant here on purpose: cubic
 * blocks are defined by indentation, which the runtime resolves, and the
 * highlighter only needs the tokens. This keeps multi-line calls working
 * without an indentation-aware external scanner.
 */
module.exports = grammar({
  name: 'cubic',

  extras: $ => [/[ \t\r\n]/, $.comment],

  word: $ => $.identifier,

  rules: {
    source_file: $ => repeat($._statement),

    _statement: $ => choice(
      $.decorator,
      $.import_statement,
      $.function_declaration,
      $.class_declaration,
      $.if_statement,
      $.else_clause,
      $.for_statement,
      $.while_statement,
      $.return_statement,
      $.parameter_declaration,
      $.mode_assignment,
      $.layers_assignment,
      $.assignment,
      $._expression
    ),

    comment: $ => token(seq('#', /.*/)),

    identifier: $ => /[\p{L}_][\p{L}\p{N}_]*/,
    number: $ => /\d+(\.\d+)?/,
    string: $ => choice(
      seq('"', repeat(choice($.escape_sequence, /[^"\\\n]+/)), '"'),
      seq("'", repeat(choice($.escape_sequence, /[^'\\\n]+/)), "'")
    ),
    escape_sequence: $ => token(seq('\\', /./)),

    // ------------------------------------------------------------------ words
    import_keyword: $ => kw('импорт', 'import'),
    as_keyword: $ => kw('как', 'as'),
    generator_keyword: $ => kw('генератор', 'generator'),
    function_keyword: $ => kw('функция', 'function'),
    class_keyword: $ => kw('класс', 'class'),
    parameter_keyword: $ => kw('параметр', 'parameter'),
    for_keyword: $ => kw('для', 'for'),
    in_keyword: $ => kw('в', 'in'),
    if_keyword: $ => kw('если', 'if'),
    else_keyword: $ => kw('иначе', 'else'),
    while_keyword: $ => kw('пока', 'while'),
    return_keyword: $ => kw('вернуть', 'return'),
    and_keyword: $ => kw('и', 'and'),
    or_keyword: $ => kw('или', 'or'),
    not_keyword: $ => kw('не', 'not'),
    true_keyword: $ => kw('истина', 'true'),
    false_keyword: $ => kw('ложь', 'false'),
    null_keyword: $ => kw('ничто', 'null'),
    self_keyword: $ => kw('себя', 'self'),
    use_keyword: $ => kw('использовать', 'use'),
    layers_keyword: $ => kw('слои', 'layers'),
    mode_keyword: $ => kw('режим', 'mode'),
    manual_keyword: $ => kw('ручной', 'manual'),
    auto_keyword: $ => kw('авто', 'auto'),
    with_keyword: $ => kw('с', 'with'),

    // ------------------------------------------------------------- statements
    // Right associativity: arguments belong to the decorator.
    decorator: $ => prec.right(seq(
      '@',
      choice($.identifier, $.generator_keyword),
      optional($.arguments)
    )),

    import_statement: $ => seq(
      $.import_keyword,
      $.string,
      optional(seq($.as_keyword, $.identifier))
    ),

    function_declaration: $ => seq(
      $.function_keyword,
      field('name', $.identifier),
      $.parameters,
      optional(':')
    ),

    class_declaration: $ => prec.right(seq(
      $.class_keyword,
      field('name', $.identifier),
      optional($.parameters),
      optional(':')
    )),

    if_statement: $ => seq($.if_keyword, $._expression, ':'),
    else_clause: $ => seq($.else_keyword, optional(':')),
    for_statement: $ => seq($.for_keyword, $.identifier, $.in_keyword, $._expression, ':'),
    while_statement: $ => seq($.while_keyword, $._expression, ':'),
    // Right associativity: a bare `вернуть` followed by an expression line is rare.
    return_statement: $ => prec.right(seq($.return_keyword, optional($._expression))),
    parameter_declaration: $ => seq(
      $.parameter_keyword,
      field('name', $.identifier),
      '=',
      $._expression
    ),

    mode_assignment: $ => seq($.mode_keyword, '=', choice($.manual_keyword, $.auto_keyword)),
    layers_assignment: $ => seq($.layers_keyword, '=', $.list),
    assignment: $ => seq($._assignable, '=', $._expression),
    _assignable: $ => choice($.identifier, $.member),

    parameters: $ => seq('(', commaSep($, choice($.identifier, $.self_keyword)), ')'),
    arguments: $ => seq('(', commaSep($, choice($._expression, $.named_argument)), ')'),
    named_argument: $ => seq(field('name', $.identifier), '=', $._expression),

    // ------------------------------------------------------------ expressions
    _expression: $ => choice(
      $.identifier,
      $.number,
      $.string,
      $.true_keyword,
      $.false_keyword,
      $.null_keyword,
      $.self_keyword,
      $.list,
      $.dictionary,
      $.call,
      $.member,
      $.index,
      $.unary,
      $.binary,
      $.parenthesized,
      $.use_expression
    ),

    list: $ => seq('[', commaSep($, $._expression), ']'),
    dictionary: $ => seq('{', commaSep($, $.dict_entry), '}'),
    dict_entry: $ => seq(field('key', choice($.identifier, $.string)), ':', $._expression),
    parenthesized: $ => seq('(', $._expression, ')'),

    call: $ => prec(8, seq(field('function', $.identifier), $.arguments)),

    index: $ => prec(10, seq($._expression, '[', $._expression, ']')),

    member: $ => prec.right(9, seq(
      $._expression,
      '.',
      field('name', $.identifier),
      optional($.arguments)
    )),

    unary: $ => prec(7, seq(choice($.not_keyword, '-'), $._expression)),

    binary: $ => choice(
      prec.left(1, seq($._expression, $.or_keyword, $._expression)),
      prec.left(2, seq($._expression, $.and_keyword, $._expression)),
      prec.left(3, seq($._expression, choice('==', '!=', '<', '>', '<=', '>='), $._expression)),
      prec.left(4, seq($._expression, '..', $._expression)),
      prec.left(5, seq($._expression, choice('+', '-'), $._expression)),
      prec.left(6, seq($._expression, choice('*', '/', '%'), $._expression))
    ),

    use_expression: $ => seq(
      $.use_keyword,
      $.string,
      optional(seq($.in_keyword, $.identifier)),
      optional(seq($.with_keyword, $.dictionary))
    )
  }
});

function kw(...words) {
  return choice(...words);
}

function commaSep($, rule) {
  return optional(seq(
    rule,
    repeat(seq(',', rule)),
    optional(',')
  ));
}
