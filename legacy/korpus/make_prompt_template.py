"""Tabulky promptu (SLOVA, KAT, vychozi) z legacy\\povrch.py -> resource aplikace (spec prompts.md §1).

  "C:\\Program Files\\LibreOffice\\program\\python.exe" app\\legacy\\korpus\\make_prompt_template.py          -> zapise resource
  ... make_prompt_template.py --check   -> exit 1, kdyz se resource lisi od povrch.py (paritni test v C#)
"""
import json
import os
import sys

APP = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, r"C:\addonlab\tools")
sys.path.insert(0, os.path.join(APP, "legacy"))
import povrch  # noqa: E402

OUT = os.path.join(APP, "src", "AddonLab.Core", "Prompts", "prompt_template.cs.json")


def data():
    return {
        "slova": [[k, c] for k, c in povrch.SLOVA],
        "kat": {k: list(v) for k, v in povrch.KAT.items()},
        "vychozi": [None, "povrch poškozený počasím, skvrny od vody, prach a nečistota, vybledlé barvy", "nový čistý povrch"],
    }


def main():
    txt = json.dumps(data(), indent=1, ensure_ascii=False) + "\n"
    if "--check" in sys.argv:
        cur = open(OUT, encoding="utf-8").read() if os.path.exists(OUT) else ""
        if cur != txt:
            print("LISI SE: %s" % OUT)
            sys.exit(1)
        print("OK")
        return
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write(txt)
    print("zapsano %s" % OUT)


if __name__ == "__main__":
    main()
