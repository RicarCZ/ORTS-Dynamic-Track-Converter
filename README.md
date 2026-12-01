# ORTS Dynamic Track Converter 1.2

**Čeština** · [English version](#english-version)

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

---

# English version

[Česká verze](#orts-dynamic-track-converter-12)

The program converts **Dynamic Track** (Dyntrack) in an MSTS / Open Rails route into regular
fixed track objects (**TrackObj**) with their own `.s` model – just like the original
DynaTrax. The track model is built from the selected profile: ballast, sleepers, rails,
fastenings and, where the profile has them, embankment, catenary or the LZB cable.

The output matches DynaTrax:

- binary **`.dpp`** profiles are generated the way **DynaTrax 0.62** does it,
- old text **`.profile`** profiles the way **DynaTrax 0.52** does it.

This was verified against models actually produced by DynaTrax – see
[DynaTrax compatibility](#dynatrax-compatibility).

The detailed user guide ([ORTS_Dynamic_Track_Converter_Navod_CZ.docx](ORTS_Dynamic_Track_Converter_Navod_CZ.docx))
and the change log ([CHANGELOG_CZ.txt](CHANGELOG_CZ.txt)) are in Czech. The program
itself is available in English, Czech and Russian.

## Requirements and building

- Windows with **.NET Framework 4.x** (no other libraries or NuGet packages).
- Build: run `build.bat`; it produces `ORTS_Dynamic_Track_Converter.exe`.

  | Command | Use |
  |---|---|
  | `build.bat` | waits for a key press at the end |
  | `build.bat nopause` | for automated builds |

  The full compiler output (including warnings) goes to `build_log.txt`. If the build
  fails, the previous `.exe` is left unchanged. Close the running program before building.
- **FFEDIT** is only needed when the route contains compressed binary WORLD/TDB files
  that the program cannot read by itself. The program always writes `.s` and `.sd`
  models on its own (binary, zlib compressed).

## Track profiles

| Format | Description |
|---|---|
| `*.dpp` | binary DynaTrax 0.6x packages (e.g. DBTracks `nr_db01b.dpp`, USTracks `nr_us01b.dpp`, NR Default Track `nrdt_01b.dpp`) |
| `*.profile` | old text DynaTrax 0.5x profiles (your own or third-party) |

- Files in the `profiles` folder next to the program are loaded automatically at start-up.
- More can be added with **Add profile…** (accepts both `.dpp` and `.profile`).
- **Package** = profileSet / DPP package, **Profile** = one track type in the package.

The **Profile** tab (right side) shows a cross-section preview and a summary of what
will be generated:

- for `.dpp`: the number of extruded layers (type 0), end shapes (type 1) and shape
  arrays along the track (type 2), plus special elements (catenary, LZB),
- for `.profile`: the number of `profile=` and `endshape=` lines.

<details>
<summary>Notes on old <code>.profile</code> files</summary>

- A dot between points `(a)(b).(c)` ends a strip; a change of `[MATERIAL]` without a dot
  does not end it (same as DynaTrax).
- `material=ID (texture,mipbias,shader,filter,lighting,alphatest,zbuffer,uscale,vscale)`
  - lighting `OptSpecular0/25/750`, `OptFullBright`, `Cruciform`, `CruciformLong`,
    `OptHalfBright`, `DarkShade`,
  - alpha test `none` / `trans`,
  - z-buffer `none` / `normal` / `write` / `test`.
- Supported: `material=`, `$variables`, `object { }`, `profile=LOD,…`, `endshape=`,
  `lods=`, `degrade=`, `minSegAngle`, `maxSegAngle`, `minSegLength`, `maxSegLength`,
  the tag `[MATERIAL,uscale,vscale,uoffset,voffset]`.
- Not supported: `cloneshape=` and points given as references into a `points=` table.

</details>

## Main window

**Route / Browse… / Load route** – choose the route folder and load all Dyntrack and
already converted TrackObj entries. Progress is shown in the Progress row; WORLD files
are read in parallel.

**Selecting tracks**

- **Select all / Unselect all** – the tracks currently shown by the filters.
- **Clear selection** – unselects every track in the whole route.
- Range: click the first track, hold **Shift** and click the last one.
- The number of selected tracks is shown as *Selected: X* at the bottom.

**Filters** (they only change what is shown; checked tracks stay checked)

| Filter | Meaning |
|---|---|
| Tile | tracks from one WORLD tile only (kept when the route is reloaded) |
| Status | All / Not converted / Converted |
| UID | search by the full UID or a part of it |
| Check | All / Problematic / Warnings / Errors / OK – preliminary check of geometry, UID, TDB and `.s` references |

**Track list** – Type (Dyntrack / TrackObj), UID, WORLD, Shape (name of the `.s` in use),
Current profile, Length, Direction, Check. Right-click a converted track to open its model
in Shape Viewer; double-click a row to see the track details.

**Track tab** – preview of the selected track and its details (WORLD, UID, SectionIdx,
profile, geometry source for Rebuild, TDB link).

**Settings ▼** – Set FFEDIT…, Set Shape Viewer… (default `SView.exe`), Language
(automatic by Windows / English / Čeština / Русский). Settings are stored in
`%AppData%\ORTS Dynamic Track Converter\settings.ini`.

## Actions

| Button | What it does |
|---|---|
| **Generate .S only** | Writes `.s` and `.sd` models into the route's `SHAPES` folder. WORLD is not changed – useful for checking a model before converting. |
| **Convert + write WORLD** | Safe Dyntrack → TrackObj conversion (steps below). |
| **Rebuild / change profile** | For already converted TrackObj: builds a new model with another (or the same) profile. The geometry comes from TDB + route `tsection.dat`, not from the old `.s`. The model name stays the same. |
| **Back to DynTrack** | Turns selected TrackObj (`DTC_` and `DynaTrax-`) back into Dyntrack. The geometry is rebuilt from TDB + route `tsection.dat`; needs a confirmed TDB link and at most 5 sections. `.s`/`.sd` models are not deleted. |
| **Restore last backup** | Puts WORLD files and models back to the state before the last operation. |
| **Route statistics** | Summary of the tracks in the route and of the profiles used. |

**Convert + write WORLD** works like this:

1. all models are generated into a working folder first,
2. WORLD files and affected models are backed up,
3. the models are copied to `SHAPES` and each Dyntrack in WORLD is replaced by a TrackObj
   with the same position, direction, UID and SectionIdx,
4. the written WORLD files are verified.

TDB and route `tsection.dat` are never changed.

## Output files

| What | Where / how |
|---|---|
| Models | `SHAPES\DTC_w<X><Z>_u<UID>.s` and `.sd`, e.g. `DTC_w-6132+4812_u24037.s`. The name depends only on the WORLD tile and the UID, not on the profile – Rebuild therefore overwrites the same file. The profile used is stored inside the `.s`. |
| `.sd` | Always created, like DynaTrax does: `ESD_Detail_Level ( 0 )`, `ESD_Alternative_Texture ( 2 )`, `ESD_No_Visual_Obstruction ()`. Winter textures must be in `TEXTURES\SNOW` under the same name. |
| Backups | `<route>\DynTrackConverter_Backup\<date_time>\` – original WORLD files, original models (`SHAPES`), prepared models (`STAGED_SHAPES`) and any warnings in `WARNINGS.txt`. |

## Recommended workflow

1. Work on a copy of the route (or keep a backup).
2. Load the route, choose a package and a profile.
3. Select one track and use **Generate .S only**; check the model in Shape Viewer
   (right-click → *Open .s in Shape Viewer*).
4. Only then use **Convert + write WORLD** for a larger selection.
5. Check the result in Open Rails / TSRE5. If something is wrong, use
   **Restore last backup** or **Back to DynTrack**.

## DynaTrax compatibility

Verified by comparing the position (within 1 mm), UV and normal of every vertex with
models produced by DynaTrax, using the real track geometry from TDB:

| Format | Route | DynaTrax model | Matching triangles |
|---|---|---|---|
| `.dpp` (0.62) | 042 | DynaTrax-5346, -6902 | 100 % |
| | | DynaTrax-1512 | 99.8 % |
| | | DynaTrax-2706 | 98.6 % |
| | | DynaTrax-2434 (USTracks) | 98.4 % |
| | | catenary with hangers (DynaTrax-40435, -40054, -40313) | 100 % |
| `.profile` (0.52) | Břeclav – Praha | DynaTrax-1011 (Track_BP-B) | same LODs, triangle counts and ballast, rails ±1 mm |

The rest up to 100 % are vertices sitting on the edge of the 1 mm comparison tolerance.
Shaders, textures, lighting, alpha test, z-buffer and the `.sd` file are the same too.

**Differences with no visual effect**

- DTC writes a single matrix (vertices in model coordinates) and one sub-object per
  material (at most 7,500 vertices for Open Rails); DynaTrax uses a matrix and
  sub-objects per profile object.
- Model name `DTC_w….s` instead of `DynaTrax-<SectionIdx>.s`.

**Intentional deviations (safeguards)**

- Where DynaTrax would write a zero normal, the face normal is used instead (Open Rails
  does not accept zero normals).
- `.dpp` tools without any points are skipped (DynaTrax would stop generating).
- Tunnel surfaces (`TUBUS` / `TUNFLOOR`) of old profiles are extended by 20 mm at the
  track ends so that no gap appears where tunnel pieces meet.
