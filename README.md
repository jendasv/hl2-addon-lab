# AddonLab Povrchy

Aplikace pro Windows 11, která usnadňuje výměnu textur povrchů map v **Half-Life 2: MMod** (Source SDK 2013 SP).
Ve hře zmáčkneš **F7** na povrchu, aplikace z toho založí úkol. U úkolu vybereš novou texturu (vlastní obrázek z
generátoru, materiál Poly Haven nebo texturu z addonu workshopu), porovnáš ji s originálem a jedním tlačítkem nasadíš do hry.

- **GUI** `AddonLab.exe` (WPF + WebView2, UI ve Vue 3) a **CLI** `al.exe` nad společným jádrem (.NET 10)
- česky i anglicky (přepínání v aplikaci)
- nic se nemaže – přepsané a odebrané soubory se přesouvají do `removed\`, vše jde vrátit

![Hlavní okno – úkoly vlevo, detail vrstvy vpravo](docs/images/main.png)

## Rozhraní

- **Horní lišta** – menu (nastavení, materiály Poly Haven), stav hry, zámek nasazení, přepínač hlídače F7, odkaz
  na Události a spuštění hry (HL2 / Epizoda 1 / Epizoda 2).
- **Vlevo Úkoly** – složky vzorků F7 a jejich vrstvy se stavem a náhledem; filtr podle stavu a mapy, hledání.
  Nad seznamem lišta obrázků připravených k nasazení.
- **Vpravo detail vrstvy** – vše k vybrané vrstvě (viz níže).
- **Dole konzole agenta** – Claude Code CLI pro úsudek nad obrázkem a textem.
- **Flash zpráva** – výsledek každé akce (hotovo / pozor / chyba) se na 3 s ukáže pod lištou v barevném boxu
  s krátkým zvukem a zapíše se do **Událostí**.

## Úkol a jeho stavy

Jeden vzorek F7 = jedna složka úkolu, každý zasažený materiál (i vrstvy prolínání) = jedna vrstva. Stav vrstvy:

| stav | význam |
|---|---|
| čeká na obrázek | úkol založen, prompt připraven |
| zdroj hotový | obrázek zpracovaný na texturu, čeká na nasazení |
| čeká na zavření hry | nasazení proběhne až po zavření hry |
| nasazeno | textura je ve hře (ověřeno „lisi se 0“) |
| chyba zpracování / chyba nasazení | detail v logu vrstvy |

## Detail vrstvy

Detail je vidět vpravo na hlavním okně nahoře.

- **Záhlaví** – materiál, stav, mapa, `setpos` ke zkopírování (kam se ve hře postavit) a náhledy: originál HL2,
  co je nasazeno, záběr hry při F7, screenshot.
- **Instalované povrchy** – dlaždice všeho, co pro vrstvu existuje: vložené obrázky, Poly Haven, addony.
  Štítek **Nasazeno / Archiv / Nenasazeno**, tlačítka **Nasadit**, **Jen zpracovat**, **Znovu instalovat**.
  Obrázek vložíš přes Ctrl+V nebo přetažením. U textur 2:1 se z vloženého obrázku vybírá oblast v editoru.
- **Porovnání** – posuvník, vedle sebe nebo dlaždice 3×3 (je vidět opakování), tlačítko **Zvětšit (2k)**.
- **Prompt pro generátor** – hotové zadání pro generátor obrázků (měřítko, ráz, rozvržení), **Kopírovat** a
  **Upřesnit Claudem** (agent prohlédne screenshot a navrhne lepší prompt).

![Porovnání ve 2k](docs/images/compare.png)

![Prompt pro generátor a konzole agenta](docs/images/prompt.png)

## Zdroje nové textury

### Instalovat z addonu

![Instalovat z addonu](docs/images/addons.png)

Pravidlo „nejdřív addony“: tlačítko **Instalovat z addonu (N)** ukáže všechny addony workshopu (a rezervy), které
mají tento materiál. U každého je rozměr, shoda s originálem HL2, verdikt (lepší / bez přínosu / rozmazaná / jiný
obsah) a úplnost (chybí-li textura, instalovat nejde). **Porovnat** ukáže kandidáta ve 2048 px vedle toho, co je
teď ve hře, nebo vedle originálu. **Instalovat** zkopíruje soubory do `custom_src\hd_ws_<id>` a nasadí je.

### Poly Haven

![Poly Haven](docs/images/polyhaven.png)

Výběr CC0 materiálu z polyhaven.com seřazený podle velikosti, náhled ve stejném měřítku jako ve hře, otočení,
odrazy a lesk. Po nasazení jde v okně **Nasazený materiál** doladit masku lesku a reliéf (normálová mapa
s přepočtem osvětlení map). Přehled všech nasazených materiálů je v menu **Materiály Poly Haven**.

### Vlastní obrázek

Obrázek z generátoru (podle promptu) se vloží do Instalovaných povrchů. **Nasadit** ho převede na bezešvou texturu
(AI upscale, VTF) a nasadí.

## Nasazení

Nasazuje se jen se zavřenou hrou a pod zámkem `out\deploy.lock`, takže dvě nasazení nikdy neběží najednou. Pořadí:
kontrola před změnou → kontrola masek → opravy a měřítko → kontrola po změně → sestavení VPK → ověření, že hra
vidí totéž co zdroj („lisi se 0“). Průběh kroků je vidět u tlačítka.

## Sestavení

```
build.cmd          # vše: lint, typy, testy, build (Release)
build.cmd fast     # bez npm ci a dotnet format
```

Potřeba: .NET 10 SDK, Node.js, WebView2, Python z LibreOffice a nástroje v `C:\addonlab\tools\` (pipeline nasazení).
CLI: `al --help` (např. `al addons candidates <materiál>`, `al installed list <materiál>`).

Plán a stav vývoje: [PLAN.md](PLAN.md) · specifikace: [docs/spec](docs/spec) · pravidla pro Claude: [CLAUDE.md](CLAUDE.md)
