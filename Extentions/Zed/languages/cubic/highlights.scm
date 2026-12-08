; cubic script: подсветка (ru/en ключевые слова)

(comment) @comment
(string) @string
(escape_sequence) @string.escape
(number) @number

; ключевые слова
[
  (import_keyword)
  (as_keyword)
  (generator_keyword)
  (function_keyword)
  (class_keyword)
  (parameter_keyword)
  (for_keyword)
  (in_keyword)
  (if_keyword)
  (else_keyword)
  (while_keyword)
  (return_keyword)
  (use_keyword)
  (layers_keyword)
  (mode_keyword)
  (manual_keyword)
  (auto_keyword)
  (with_keyword)
] @keyword

[
  (and_keyword)
  (or_keyword)
  (not_keyword)
] @keyword.operator

[
  (true_keyword)
  (false_keyword)
] @boolean

(null_keyword) @constant.builtin
(self_keyword) @variable.special

; объявления
(function_declaration name: (identifier) @function)
(class_declaration name: (identifier) @type)
(parameter_declaration name: (identifier) @variable.parameter)
(call function: (identifier) @function.call)
(member name: (identifier) @property)
(named_argument name: (identifier) @variable.parameter)
(dict_entry key: (identifier) @property)
(decorator "@" @punctuation.special)

(identifier) @variable

; операторы и пунктуация
[
  "==" "!=" "<" ">" "<=" ">="
  "+" "-" "*" "/" "%"
  "=" ".."
] @operator

[
  "(" ")"
  "[" "]"
  "{" "}"
] @punctuation.bracket

[
  ","
  ":"
  "."
] @punctuation.delimiter
