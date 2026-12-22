## Updating older programs

This patch removes old spellings. If a program stops parsing, change the instruction in the left column to the one on the right.

| Older syntax | Current Kaze |
|---|---|
| `function twice(n) { return n * 2 }` | `fn twice(n) { return n * 2 }` |
| `set constant limit 10` | `set ct limit 10` |
| `i from (1, 9, 2) { print i }` | `i from 1 9 step 2 { print i }` |
| `set age input("Age? ")` | `input age "Age? "` |
| `+"math"` | `+ math` |
| `sleep(250)` | `wait(250)` with `+ time` |

Keep quotes around local files such as `+ "helpers.kz"`. Use `inputText("Code? ")` to preserve leading zeros. Explicit conversions such as `number(value)` still work. Optional libraries and `wait` require the full distribution. The older `sleep` spelling was already unavailable in 1.0.0.
