# PyFormat and PyJson – how Python formats numbers, text and JSON

Oracle outputs (JSON, prompt.txt, VMT, events) must be reproduced by C# **byte for byte**. This file lists every
formatting rule the oracle relies on. Implementation: `AddonLab.Core.PyFormat` and `AddonLab.Core.PyJson` (F2), tested
on corpus values (`app\parity\korpus\`) and on the edge cases below. Everything uses `CultureInfo.InvariantCulture`.

## 1. Writing files in Python text mode (Windows)
`open(p, "w", encoding=…)` **without** `newline=` converts every `\n` to `\r\n` (Windows). Therefore:

| file | oracle write | result on disk |
|---|---|---|
| `ukol_*.json`, `povrch_state.json`, `own_surfaces.json`, `scale_fix.json` | `json.dump(obj, open(p, "w", encoding="utf-8"), indent=1[, ensure_ascii=False])` | UTF-8 **without BOM**, **CRLF**, **no trailing newline** (last byte `}`/`]`) |
| `prompt.txt` | `open(p, "w", encoding="utf-8-sig", newline="\r\n")`, text ends with `\n` | BOM `EF BB BF`, CRLF, ends with `\r\n` |
| `zpracovani_<stem>.log` | `open(p, "w", encoding="utf-8").write(stdout + stderr)` | UTF-8 without BOM, `\n` → CRLF |
| VMT (own_surface) | `open(p, "w", encoding="latin-1", newline="")` + explicit `\r\n` | latin-1, CRLF, ends with `\r\n` (the `own_vmt` branch ends with whatever the HL2 VMT ended with) |
| `phase4_keep.txt` (append) | `open(p, "a", encoding="utf-8")` | lines `\n` → CRLF |

Note on the processing log: `subprocess.run(..., text=True)` reads output in universal-newline mode (`\r\n` → `\n`), so
`\r\r\n` never appears; the file has clean CRLF. Verified on `zpracovani_woodfloor007a.log` (43× CRLF).

**C#:** never `File.WriteAllText` with default behaviour. Helper `PyText.Write(path, text, Encoding, newline)`: replaces
`\n` with the chosen newline and writes bytes (`UTF8Encoding(false)`, `UTF8Encoding(true)`, `Encoding.Latin1`).

## 2. `json.dumps(obj, indent=1, ensure_ascii=False)` (and the `ensure_ascii=True` variant)
- Indent of 1 space per level; separators `",\n"` between items and `": "` between key and value (with `indent`, Python
  emits no space after the comma at the end of a line).
- Empty list `[]`, empty dict `{}` – on one line even with `indent`.
- Key order = insertion order (dict), no sorting. C# model: `JsonNode` / ordered dictionary.
- `True/False/None` → `true/false/null`.
- Strings: escape `"` → `\"`, `\` → `\\`, `\n`, `\r`, `\t`, `\b`, `\f`, other characters < 0x20 → `\u00XX` (lowercase hex).
  `/` is **not** escaped. With `ensure_ascii=False` non-ASCII characters (Czech, "–") are written **raw** in UTF-8.
  With `ensure_ascii=True` (`povrch_state.json`, `scale_fix.json` – default) → `\uXXXX` lowercase, surrogate pairs above BMP.
  `System.Text.Json` escapes differently (`+`, `<`, `>`, `&`, `'`, non-ASCII) → **custom writer**, not `JsonSerializer`.
- `int` → decimal without `.0`. `float` → `repr(float)` (§3). Note: data contains `-0.0` (ray normals) – it must stay `-0.0`.
- Loaded JSON values keep their type: `1.0` stays float (`1.0`), `1` stays int. A `ukol_*.json` round trip must therefore
  preserve int/float **according to the original text**, not the value.

## 3. `repr(float)` / `str(float)` (identical in Python 3)
Shortest string that round-trips to the same double (like .NET `"R"`), but with a different shape:
- integral value → with `.0`: `1.0`, `-0.0`, `2048.0`;
- exponent when the decimal exponent is < −4 or ≥ 16: `1e-05`, `1.5e-07`, `1e+16`, `1.2345e+20` (mantissa without
  `.0`, signed exponent with at least 2 digits);
- otherwise fixed point: `0.0001`, `123456789012345.6`;
- `nan`, `inf`, `-inf` (in JSON `NaN`, `Infinity`, `-Infinity`).

C#: `double.ToString("R", Invariant)` yields the shortest digits (correct since .NET Core 3.0); build the shape from them
using the rules above.

## 4. `%` formatting
| pattern | where | rule |
|---|---|---|
| `%d` | everywhere | `int`; for a float, Python `%d` truncates (`int(x)`) |
| `%.0f`, `%.1f`, `%.2f` | prompt.txt (`setpos`, `setang`, hits), VMT `$detailscale`, REZERVA, own output | the **exact** binary value rounded to N places, **ties to even** (C `printf`). Verified (Python 3.8): `%.0f` of `0.5` = `0`, `1.5` = `2`, `2.5` = `2`, `-0.4` = `-0`; `%.2f` of `2.675` = `2.67`. .NET `ToString("F0")` rounds ties away from zero (`2.5` → `3`) [estimate – verify with a test in F2] – helper `PyFormat.F(x, n)` with tests on these values |
| `%g` | VMT `scale %g %g`, own output `meritko %g` | 6 significant digits, strip trailing zeros and the dot, exponent when exp < −4 or ≥ 6 (`1e+06`), otherwise fixed. `4.0` → `4`, `5.33` → `5.33`, `0.5` → `0.5` |
| `%s` of a float | `"--meritko=%s" % k` | `str(k)` = `repr` (§3) – `--meritko=5.33`; but int `k` → `--meritko=4` |
| `%s` of `None`, `bool`, `list` | prompt.txt line "ve hře teď %s %s" | `None`, `True`, `[2048, 2048]` (Python list repr: `[a, b]` with a space, items via `repr`) |
| `%r` | `CHYBA vzorku %s: %r` | `repr(exception)` – C# only mimics the shape `Type('message')`; byte parity is not required for error texts |

## 5. `round()` and division
- `round(x, n)` (float) → nearest representation of the **exactly** rounded result to n decimals, ties to even
  (CPython: via correctly rounded `repr`). .NET `Math.Round(x, n, ToEven)` multiplies by 10ⁿ and may differ in edge
  cases (`2.675` → Python `2.67`). Helper `PyMath.Round(x, n)` = correctly rounded decimal conversion (`decimal` is not
  enough – `(decimal)double` rounds to 15 digits; use BigInteger, or `ToString("F"+n)` with custom tie handling) – tests
  on corpus values (`vzdalenost`, normals, `k` in the recipe). Verified: `round(2.675, 2)` = `2.67`, `round(-0.0, 1)` = `-0.0`.
- `round(x)` without n → `int`, ties to even (`Math.Round(x, ToEven)` is exact here).
- `int(x)` = truncation toward zero. `x // y` = floor, `x % y` takes the sign of the divisor (`Wrap` in pbrtool already does this manually).
- `sum(...)/float(n)` – left-to-right summation order (double); do not use parallel/SIMD sums.

## 6. Strings and regexes
- Python `re`: `\d` and `\w` are Unicode – inputs are latin-1 / ASCII so it does not matter, but in .NET still use
  `RegexOptions.CultureInvariant` and prefer `[0-9]` for `\d`. `(?i)`, `(?m)` map 1:1.
- `str.lower()` → `ToLowerInvariant()`.
- `sorted()` on strings → `StringComparer.Ordinal`; `sorted(names, key=str.lower)` (custom_addons) → ordinal on
  `ToLowerInvariant()`, stable sort (`OrderBy`, not `Array.Sort`).
- `dict.fromkeys(...)` = de-duplication preserving order.
- `str.splitlines()` also splits on `\r`, `\v`, `\f`, `\x1c-\x1e`, `\x85`, ` `, ` ` – for the latin-1 log the
  relevant ones are `\x85` (NEL) and `\x0c`. The C# `ConsoleLogParser` must split the same way (not just `\n`/`\r\n`).
