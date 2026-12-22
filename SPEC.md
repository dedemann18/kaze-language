# Kaze 1.0.1 language specification

## Source and execution

A UTF-8 .kz or .kaze file runs from top to bottom. A newline ends a statement outside a nested expression. A closing brace can end the last statement of a block. Spaces and tabs separate tokens. A comment starts with `>>` outside a string and ends at the newline. Names are case-sensitive, begin with an ASCII letter or underscore, and continue with word characters. Put library names on one line after `+`. The only built-in group guaranteed across all distributions is core.

A line such as `+ "helpers.kz"` includes a file relative to the importer. `use shapes` loads shapes.kz from the local package directory. The loader expands each absolute file path once and rejects circular imports. Included code shares the enclosing scope and has the privileges of the running program. Review all imports before running.

## Grammar outline

Square brackets here mark optional grammar elements. Quoted punctuation represents literal tokens. NL is a line break.

~~~ebnf
program    = { statement [ NL ] | NL }
block      = "{" { statement [ NL ] | NL } "}"
binding    = "set" [ "ct" ] name [ type ] [ "=" ] expression
type       = "int" | "number" | "bool" | "text" | "list" | "map"
input      = "input" name [ string ] { name [ string ] }
function   = [ "async" ] "fn" name "(" [ param { "," param } ] ")" block
param      = name [ "=" literal ]
return     = "return" [ expression { "," expression } ]
call       = name "(" [ expression { "," expression } ] ")"
loop       = [ "set" ] name "from" expression expression [ "step" expression ] block
           | "repeat" expression "times" block | "while" expression block
           | "for" "each" name "in" expression block
branch     = "if" expression block [ "else" ( block | branch ) ]
match      = "match" expression "{" { expression block } [ "else" block ] "}"
record     = ( "struct" | "enum" ) name "{" name { "," name } "}"
~~~

## Values and expressions

Decimal numbers support fractions and scientific notation. Arithmetic uses finite binary64 values. The checked int range is −9007199254740991 through 9007199254740991. Division by zero and nonfinite results raise errors. Text uses double quotes. Enclose an expression starting with a name in braces for interpolation. Double braces display literal braces. Other literals include true, false, null and comma-separated lists in square brackets.

From low to high, binary precedence is OR, AND, equality, ordering, addition and subtraction, multiplication/division/remainder, power. Accepted spellings include `or ||`, `and &&`, `is == = !=`, `< <= > >=`, `+ -`, `* / % mod`, and `**`. Power groups right, the other binary operators group left. Boolean AND and OR short-circuit. Parentheses override grouping. Use `not` for negation. List and text indices start at zero. Text indexing counts Unicode scalar units for valid input. A field access such as `player.score` addresses a text key. `&x` references a cell and `*p` follows a reference.

## Statements

- `set` binds a new local or updates a visible value. A type on first declaration checks assignments. `ct` fixes the binding. Nested objects can still be mutable. A variable also supports +=, -=, *=, /= and %=.
- `input age "Age? "` reads a line and infers numbers, booleans and null. Several names can have individual prompts. `print` concatenates expressions without automatic spaces. `endl` adds a line break.
- Numeric ranges include both ends. Use a negative step for descending ranges. A step of zero is invalid. The set form declares the loop name. Use break to exit or continue to advance. Match selects a matching arm or the optional fallback.
- Function defaults are trailing literals. Returning several values produces a list. Unpack with `set a, b pair()`. Struct constructors follow declaration order. Enum values are text. Async calls produce isolated jobs with scalar arguments. Use `set answer await job` to collect the result and buffered output before program exit. Workers cannot call other user functions or read console input.
- `try { ... } catch problem { ... }` handles runtime failures. Use `throw "message"` or `assert condition, "message"`. Parsing and name resolution happen before execution.

## Core functions

| Call | Result |
| --- | --- |
| len(value) | Number of characters, list elements or keys |
| number(value) | Numeric conversion or an error |
| string(value) | Printable text |
| input name "Prompt" | Statement reading one automatically typed line per name |
| inputText(prompt) | One line kept as text, including leading zeroes |

See the example programs for complete source. This document describes the common language. Compiler limits and diagnostic wording can evolve in subsequent releases.
