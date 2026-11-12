# PyFormat a PyJson – jak Python formátuje čísla, texty a JSON

Výstupy orákula (JSON, prompt.txt, VMT, události) musí C# napodobit **bajtově**. Tady jsou všechna formátovací pravidla,
na která orákulum spoléhá. Implementace: `AddonLab.Core.PyFormat` a `AddonLab.Core.PyJson` (F2), testy na hodnotách z
korpusu (`app\parity\korpus\`) i na hraničních hodnotách níže. Vše `CultureInfo.InvariantCulture`.

## 1. Zápis souborů v textovém režimu Pythonu (Windows)
`open(p, "w", encoding=…)` **bez** `newline=` převádí každé `\n` na `\r\n` (Windows). Proto:

| soubor | zápis v orákulu | výsledek na disku |
|---|---|---|
| `ukol_*.json`, `povrch_state.json`, `own_surfaces.json`, `scale_fix.json` | `json.dump(obj, open(p, "w", encoding="utf-8"), indent=1[, ensure_ascii=False])` | UTF-8 **bez BOM**, **CRLF**, **bez koncového konce řádku** (poslední bajt `}`/`]`) |
| `prompt.txt` | `open(p, "w", encoding="utf-8-sig", newline="\r\n")`, text končí `\n` | BOM `EF BB BF`, CRLF, končí `\r\n` |
| `zpracovani_<stem>.log` | `open(p, "w", encoding="utf-8").write(stdout + stderr)` | UTF-8 bez BOM, `\n` → CRLF (i `\r\n` z výstupu procesu → `\r\r\n`, viz pozn.) |
| VMT (own_surface) | `open(p, "w", encoding="latin-1", newline="")` + explicitní `\r\n` | latin-1, CRLF, končí `\r\n` (větev `own_vmt` končí tím, čím končil VMT HL2) |
| `phase4_keep.txt` (append) | `open(p, "a", encoding="utf-8")` | řádky `\n` → CRLF |

Pozn. k logu zpracování: `subprocess.run(..., text=True)` čte výstup v univerzálním režimu (`\r\n` → `\n`), takže
`\r\r\n` nevznikne; soubor má čisté CRLF. Ověřeno na `zpracovani_woodfloor007a.log` (43× CRLF).

**C#:** nikdy `File.WriteAllText` s výchozím chováním. Helper `PyText.Write(path, text, Encoding, newline)`:
nahradí `\n` → zvolený konec řádku a zapíše bajty (`UTF8Encoding(false)`, `UTF8Encoding(true)`, `Encoding.Latin1`).

## 2. `json.dumps(obj, indent=1, ensure_ascii=False)` (a varianta s `ensure_ascii=True`)
- Odsazení 1 mezera na úroveň; oddělovače `",\n"` mezi položkami a `": "` mezi klíčem a hodnotou (s `indent` Python
  nedává mezeru za čárkou na konci řádku).
- Prázdný seznam `[]`, prázdný dict `{}` – na jednom řádku i s `indent`.
- Pořadí klíčů = pořadí vložení (dict), žádné řazení. Model v C#: `JsonNode` / uspořádaný slovník.
- `True/False/None` → `true/false/null`.
- Řetězce: escapuje se `"` → `\"`, `\` → `\\`, `\n`, `\r`, `\t`, `\b`, `\f`, ostatní znaky < 0x20 → `\u00XX` (malá hex).
  `/` se **neescapuje**. S `ensure_ascii=False` jdou ne-ASCII znaky (čeština, „–“) **přímo** v UTF-8.
  S `ensure_ascii=True` (`povrch_state.json`, `scale_fix.json` – výchozí) → `\uXXXX` malými písmeny, mimo BMP páry surrogate.
  `System.Text.Json` escapuje jinak (`+`, `<`, `>`, `&`, `'`, ne-ASCII) → **vlastní writer**, ne `JsonSerializer`.
- `int` → dekadicky bez `.0`. `float` → `repr(float)` (§3). Pozor: v datech bývá `-0.0` (normály paprsku) – musí
  zůstat `-0.0`.
- Načtené JSON hodnoty si drží typ: `1.0` zůstane float (`1.0`), `1` int. Při round-tripu `ukol_*.json` se proto
  musí zachovat rozlišení int/float **podle původního textu**, ne podle hodnoty.

## 3. `repr(float)` / `str(float)` (Python 3: stejné)
Nejkratší řetězec, který se převede zpět na stejný double (jako .NET `"R"`), ale jiný tvar:
- celé číslo → s `.0`: `1.0`, `-0.0`, `2048.0`;
- exponent, když desítkový exponent < −4 nebo ≥ 16: `1e-05`, `1.5e-07`, `1e+16`, `1.2345e+20` (mantisa bez `.0`,
  exponent se znaménkem a aspoň 2 číslicemi);
- jinak pevná čárka: `0.0001`, `123456789012345.6`;
- `nan`, `inf`, `-inf` (v JSON `NaN`, `Infinity`, `-Infinity`).

C#: `double.ToString("R", Invariant)` dává nejkratší číslice (od .NET Core 3.0 správně); z nich sestavit tvar podle pravidel výše.

## 4. `%`-formátování
| vzor | kde | pravidlo |
|---|---|---|
| `%d` | všude | `int`; u floatu Python `%d` usekne (`int(x)`) |
| `%.0f`, `%.1f`, `%.2f` | prompt.txt (`setpos`, `setang`, zásahy), VMT `$detailscale`, REZERVA, own výpisy | **přesná** binární hodnota zaokrouhlená na N míst, **remíza na sudou** (C `printf`). Ověřeno (Python 3.8): `%.0f` z `0.5` = `0`, z `1.5` = `2`, z `2.5` = `2`, z `-0.4` = `-0`, `%.2f` z `2.675` = `2.67`. .NET `ToString("F0")` zaokrouhluje remízu od nuly (`2.5` → `3`) [odhad – ověřit testem v F2] – helper `PyFormat.F(x, n)` s testy na těchto hodnotách |
| `%g` | VMT `scale %g %g`, own výpisy `meritko %g` | 6 platných číslic, odstranit koncové nuly a tečku, exponent když exp < −4 nebo ≥ 6 (`1e+06`), jinak pevná čárka. `4.0` → `4`, `5.33` → `5.33`, `0.5` → `0.5` |
| `%s` z floatu | `"--meritko=%s" % k` | `str(k)` = `repr` (§3) – `--meritko=5.33`, ale `k` int → `--meritko=4` |
| `%s` z `None`, `bool`, `list` | prompt.txt řádek „ve hře teď %s %s“ | `None`, `True`, `[2048, 2048]` (Python `repr` seznamu: `[a, b]` s mezerou, prvky přes `repr`) |
| `%r` | `CHYBA vzorku %s: %r` | `repr(výjimky)` – C# napodobí jen tvar `Typ('zpráva')`; bajtová parita se u chybových textů nevyžaduje |

## 5. `round()` a dělení
- `round(x, n)` (float) → nejbližší reprezentace výsledku **přesného** zaokrouhlení na n desetinných míst, remíza na
  sudou (CPython: přes `repr` s přesností). `Math.Round(x, n, ToEven)` v .NET násobí 10ⁿ a může se lišit v hraničních
  případech (`2.675` → Python `2.67`). Helper `PyMath.Round(x, n)` = správně zaokrouhlený dekadický převod
  (`decimal` nestačí – `(decimal)double` zaokrouhluje na 15 číslic; použít BigInteger nebo `ToString("F"+n)` s vlastní
  remízou) – testy na hodnotách z korpusu (`vzdalenost`, normály, `k` v receptu).
- `round(x)` bez n → `int`, remíza na sudou (`Math.Round(x, ToEven)` je tu přesný).
- `int(x)` = useknutí k nule. `x // y` = floor, `x % y` znaménko dělitele (`Wrap` v pbrtool už to dělá ručně).
- `sum(...)/float(n)` – pořadí sčítání zleva doprava (double); paralelní/SIMD součty nepoužívat.

## 6. Řetězce a regexy
- Python `re`: `\d`, `\w` jsou Unicode – vstupy jsou latin-1 / ASCII, rozdíl nehraje roli, přesto v .NET
  `RegexOptions.CultureInvariant` a pro `\d` raději `[0-9]`. `(?i)`, `(?m)` se mapují 1:1.
- `str.lower()` → `ToLowerInvariant()`.
- `sorted()` řetězců → `StringComparer.Ordinal`; `sorted(names, key=str.lower)` (custom_addons) → ordinal nad
  `ToLowerInvariant()`, stabilní řazení (`OrderBy`, ne `Array.Sort`).
- `dict.fromkeys(...)` = odstranění duplicit se zachováním pořadí.
- `str.splitlines()` dělí i na `\r`, `\v`, `\f`, `\x1c-\x1e`, `\x85`, ` `, ` ` – u latin-1 logu je
  podstatné `\x85` (NEL) a `\x0c`. C# `ConsoleLogParser` musí dělit stejně (ne jen `\n`/`\r\n`).
