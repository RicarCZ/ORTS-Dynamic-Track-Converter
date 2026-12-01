# ORTS Dynamic Track Converter 1.2

Program převádí **Dynamic Track** (Dyntrack) v trati pro MSTS / Open Rails na běžné pevné
kolejové objekty **TrackObj** s vlastním modelem `.s` – stejně jako původní DynaTrax.
Model koleje se vytvoří podle zvoleného profilu: štěrk, pražce, kolejnice, upevnění,
případně násep, trolej nebo kabel LZB.

Výsledek odpovídá DynaTraxu:

- binární profily **`.dpp`** se generují podle **DynaTrax 0.62**,
- staré textové profily **`.profile`** podle **DynaTrax 0.52**.

Shoda byla ověřena porovnáním s modely, které DynaTrax skutečně vytvořil – viz
[Shoda s DynaTraxem](#shoda-s-dynatraxem).

Podrobný návod: [ORTS_Dynamic_Track_Converter_Navod_CZ.docx](ORTS_Dynamic_Track_Converter_Navod_CZ.docx) ·
Přehled změn: [CHANGELOG_CZ.txt](CHANGELOG_CZ.txt)

---

## Požadavky a kompilace

- Windows s **.NET Framework 4.x** (žádné další knihovny ani NuGet balíčky).
- Kompilace: spusť `build.bat`, vznikne `ORTS_Dynamic_Track_Converter.exe`.

  | Příkaz | Použití |
  |---|---|
  | `build.bat` | na konci počká na klávesu |
  | `build.bat nopause` | pro automatické sestavení |

  Výstup kompilátoru (i varování) je v `build_log.txt`. Při chybě zůstane předchozí
  `.exe` beze změny. Běžící program je potřeba před kompilací zavřít.
- **FFEDIT** je potřeba jen tehdy, když trať obsahuje komprimované binární WORLD/TDB
  soubory, které program neumí přečíst sám. Modely `.s` a `.sd` program zapisuje vždy
  sám (binární, zlib komprimované).

## Profily

| Formát | Popis |
|---|---|
| `*.dpp` | binární balíčky DynaTraxu 0.6x (např. DBTracks `nr_db01b.dpp`, USTracks `nr_us01b.dpp`, NR Default Track `nrdt_01b.dpp`) |
| `*.profile` | staré textové profily DynaTraxu 0.5x (vlastní i převzaté) |

- Soubory ve složce `profiles` vedle programu se načtou automaticky při startu.
- Další lze přidat tlačítkem **Přidat profil…** (přijímá `.dpp` i `.profile`).
- **Balíček** = profileSet / DPP balíček, **Profil** = konkrétní kolej v balíčku.

V záložce **Profil** (vpravo) je náhled čelního řezu a souhrn toho, co se vygeneruje:

- u `.dpp` počty vytažených vrstev (typ 0), koncových ploch (typ 1) a klonů podél
  koleje (typ 2) a případné zvláštní prvky (trolej, LZB),
- u `.profile` počet řádků `profile=` a `endshape=`.

<details>
<summary>Poznámky ke starým <code>.profile</code></summary>

- Tečka mezi body `(a)(b).(c)` ukončuje pás; změna `[MATERIÁLU]` bez tečky pás
  nepřeruší (stejně jako v DynaTraxu).
- `material=ID (textura,mipbias,shader,filtr,osvětlení,alphatest,zbuffer,uscale,vscale)`
  - osvětlení `OptSpecular0/25/750`, `OptFullBright`, `Cruciform`, `CruciformLong`,
    `OptHalfBright`, `DarkShade`,
  - alphatest `none` / `trans`,
  - zbuffer `none` / `normal` / `write` / `test`.
- Podporováno: `material=`, `$proměnné`, `object { }`, `profile=LOD,…`, `endshape=`,
  `lods=`, `degrade=`, `minSegAngle`, `maxSegAngle`, `minSegLength`, `maxSegLength`,
  tag `[MATERIÁL,uscale,vscale,uoffset,voffset]`.
- Nepodporováno: `cloneshape=` a body ve tvaru odkazu do tabulky `points=`.

</details>

## Hlavní okno

**Trať / Vybrat… / Načíst trať** – výběr složky tratě a načtení všech Dyntrack i již
převedených TrackObj. Průběh je vidět v řádku Průběh, WORLD soubory se čtou vícevláknově.

**Výběr kolejí**

- **Označit vše / Odznačit vše** – koleje, které jsou právě zobrazené podle filtrů.
- **Zrušit výběr** – odznačí všechny koleje v celé trati.
- Rozsah: klikni na první kolej, podrž **Shift** a klikni na poslední.
- Počet označených kolejí ukazuje *Vybráno: X* dole.

**Filtry** (mění jen zobrazení, zaškrtnutí kolejí zůstává zachované)

| Filtr | Význam |
|---|---|
| Čtverec | jen koleje z jednoho WORLD čtverce (výběr se pamatuje i po opětovném načtení) |
| Stav | Vše / Nepřevedené / Převedené |
| UID | hledání podle celého UID nebo jeho části |
| Kontrola | Vše / Problémové / Varování / Chyby / OK – předběžná kontrola geometrie, UID, TDB a odkazů na `.s` |

**Seznam kolejí** – Typ (Dyntrack / TrackObj), UID, WORLD, Shape (název použitého `.s`),
Aktuální profil, Délka, Směr, Kontrola. Pravým tlačítkem na převedené koleji lze model
otevřít v Shape Vieweru, dvojklikem se otevřou podrobnosti koleje.

**Záložka Kolej** – náhled tvaru vybrané koleje a podrobnosti (WORLD, UID, SectionIdx,
profil, zdroj geometrie pro Rebuild, vazba na TDB).

**Nastavení ▼** – Nastavit FFEDIT…, Nastavit Shape Viewer… (výchozí `SView.exe`),
Jazyk (automaticky podle Windows / English / Čeština / Русский). Nastavení se ukládá do
`%AppData%\ORTS Dynamic Track Converter\settings.ini`.

## Akce

| Tlačítko | Co dělá |
|---|---|
| **Pouze vygenerovat .S** | Vytvoří modely `.s` a `.sd` do složky `SHAPES` tratě. WORLD se nemění – vhodné pro kontrolu modelu před převodem. |
| **Převést + zapsat WORLD** | Bezpečný převod Dyntrack → TrackObj (postup níže). |
| **Rebuild / změnit profil** | Pro již převedené TrackObj: nový model s jiným (nebo stejným) profilem. Geometrie se bere z TDB + route `tsection.dat`, ne z původního `.s`. Název modelu zůstává stejný. |
| **Zpět na DynTrack** | Vrátí vybrané TrackObj (`DTC_` i `DynaTrax-`) zpět na Dyntrack. Geometrie se rekonstruuje z TDB + route `tsection.dat`; vyžaduje potvrzenou vazbu na TDB a nejvýše 5 úseků. Modely `.s`/`.sd` se nemažou. |
| **Obnovit poslední zálohu** | Vrátí WORLD soubory a modely do stavu před poslední operací. |
| **Statistika tratě** | Souhrn kolejí v trati a přehled použitých profilů. |

Postup **Převést + zapsat WORLD**:

1. všechny modely se nejdřív vygenerují do pracovní složky,
2. vytvoří se záloha WORLD souborů a dotčených modelů,
3. modely se zkopírují do `SHAPES` a ve WORLD se Dyntrack nahradí za TrackObj se stejnou
   polohou, směrem, UID a SectionIdx,
4. zápis WORLD se po uložení ověří.

TDB ani route `tsection.dat` se nemění.

## Výstupní soubory

| Co | Kde / jak |
|---|---|
| Modely | `SHAPES\DTC_w<X><Z>_u<UID>.s` a `.sd`, např. `DTC_w-6132+4812_u24037.s`. Název závisí jen na WORLD čtverci a UID, ne na profilu – Rebuild proto přepíše stejný soubor. Použitý profil je uložen uvnitř `.s`. |
| `.sd` | Vytváří se vždy, stejně jako v DynaTraxu: `ESD_Detail_Level ( 0 )`, `ESD_Alternative_Texture ( 2 )`, `ESD_No_Visual_Obstruction ()`. Zimní textury musí být v `TEXTURES\SNOW` pod stejným názvem. |
| Zálohy | `<trať>\DynTrackConverter_Backup\<datum_čas>\` – původní WORLD, původní modely (`SHAPES`), připravené modely (`STAGED_SHAPES`) a případná upozornění `WARNINGS.txt`. |

## Doporučený postup

1. Pracuj na kopii tratě (nebo měj zálohu).
2. Načti trať, vyber balíček a profil.
3. Označ jednu kolej a použij **Pouze vygenerovat .S**; zkontroluj model v Shape Vieweru
   (pravé tlačítko → *Otevřít .s v Shape Vieweru*).
4. Teprve potom použij **Převést + zapsat WORLD** pro větší výběr kolejí.
5. Výsledek ověř v Open Rails / TSRE5. Při problému použij **Obnovit poslední zálohu**
   nebo **Zpět na DynTrack**.

## Shoda s DynaTraxem

Ověřeno porovnáním poloh (do 1 mm), UV a normál všech vrcholů s modely, které vytvořil
DynaTrax, se skutečnou geometrií kolejí z TDB:

| Formát | Trať | Model DynaTraxu | Shoda trojúhelníků |
|---|---|---|---|
| `.dpp` (0.62) | 042 | DynaTrax-5346, -6902 | 100 % |
| | | DynaTrax-1512 | 99,8 % |
| | | DynaTrax-2706 | 98,6 % |
| | | DynaTrax-2434 (USTracks) | 98,4 % |
| | | trolej s věšáky (DynaTrax-40435, -40054, -40313) | 100 % |
| `.profile` (0.52) | Břeclav – Praha | DynaTrax-1011 (Track_BP-B) | shodné LOD, počty trojúhelníků a štěrk, kolejnice ±1 mm |

Zbytek do 100 % tvoří vrcholy na hraně 1mm tolerance porovnání. Shodné jsou i shadery,
textury, osvětlení, alpha test, z-buffer a soubor `.sd`.

**Rozdíly bez vlivu na vzhled**

- DTC zapisuje jednu matici (vrcholy v souřadnicích modelu) a sub-objekty podle materiálu
  (nejvýše 7 500 vrcholů kvůli Open Rails); DynaTrax má matici a sub-objekty pro každý
  objekt profilu.
- Název modelu `DTC_w….s` místo `DynaTrax-<SectionIdx>.s`.

**Záměrné odchylky (pojistky)**

- Kde by DynaTrax zapsal nulovou normálu, použije se normála plochy (Open Rails nulovou
  normálu nepřijme).
- Nástroje `.dpp` bez bodů se přeskočí (DynaTrax by generování přerušil).
- Tunelové plochy (`TUBUS` / `TUNFLOOR`) starých profilů se na koncích prodlouží o 20 mm,
  aby na stycích tunelových dílů nevznikala štěrbina.
