ORTS Dynamic Track Converter 1.1

NOVĚ 1.1 – ZPĚTNÝ DYNTRACK / WORLD POŘADÍ
- obnovené Dyntrack bloky se znovu seskupují u hranice TrackObj
- zachována opravená MSTS struktura 5× TrackSection(...) z verze 1.0.32
- tlačítko Zpět na DynTrack používá novou ikonu šipky zpět
- geometrie Shape a optimalizace .s zůstávají beze změny

NOVĚ 1.0.32 – OPRAVA ZPĚTNÉHO DYNTRACK
- Zpětný převod nyní zapisuje kanonickou MSTS strukturu TrackSections -> TrackSection -> SectionCurve.
- Obnovené Dyntrack bloky se nevkládají do jedné skupiny; vracejí se podle pořadí top-level UiD ve WORLD.
- Pět DynTrack slotů je obnoveno ve standardním pořadí 0/1/0/1/0 (rovina/oblouk/rovina/oblouk/rovina).
- Kontrola po zápisu ověřuje i přítomnost přesně 5 bloků TrackSection.

NOVĚ 1.0.31 – TRACKOBJ → DYNTRACK
- Nové tlačítko Zpět na DynTrack pro již převedené DTC_/DynaTrax TrackObj.
- Původní TrackSections se rekonstruují z TDB + route tsection.dat; geometrie se neodhaduje ze .s.
- Zachovávají se UID, SectionIdx, Position, QDirection, Elevation, CollideFlags a VDbId.
- FileName se odstraní a StaticFlags se vrátí na Dyntrack hodnotu 00100000.
- Operace je povolena jen s potvrzenou TDB vazbou a maximálně 5 aktivními TrackSections.
- WORLD se před změnou bezpečně zálohuje a po zápisu ověřuje.
- Původní .s/.sd se automaticky nemažou.
- Funkce je lokalizována pro English / Čeština / Русский.

NOVĚ 1.0.30 – COMPACT SHAPE COLUMN
- Výchozí sloupec Shape je užší, aby byl bez posunu vidět i sloupec Kontrola.
- Dlouhé názvy Shape zůstávají dostupné přes horizontální posuvník a tooltip.

PŘEDCHOZÍ 1.0.29 – CURRENT SHAPE COLUMN + HORIZONTAL SCROLL
- Hlavní seznam obsahuje nový sloupec Shape se skutečným názvem aktuálně použitého .s souboru.
- Je tak přímo vidět, zda kolej používá DTC_... Shape, DynaTrax-... Shape nebo jiný existující model.
- Nepřevedené Dyntrack zobrazují ve sloupci Shape znak —.
- Hlavní seznam má horizontální posuvník a stabilní šířky sloupců; sloupce se už nemačkají do šířky okna.
- Plný Shape odkaz je dostupný jako tooltip.


NOVĚ 1.0.28 – SHARED POINT / UV / NORMAL TABLES
- výsledná geometrie a počet polygonů zůstávají stejné jako v 1.0.27
- identické Points, UV a Normals se ve výsledném MSTS Shape ukládají pouze jednou
- vrcholy používají nezávislé indexy Point / Normal / UV
- deduplikace je přesná po převodu na float32, bez aproximace geometrie
- cílem je menší .s při stejném vizuálním výsledku

NOVĚ 1.0.27 – DYNATRAX minSegLength / maxSegLength
===================================================
- Generování používá vedle TessellationAngle také délkové limity DynaTraxu.
- DPP Param35 = minSegLength, Param36 = maxSegLength, Param37 = minSegAngle.
- Ostré oblouky se už nepřesegmentují jen proto, že mají malý poloměr.
- minSegLength omezuje příliš krátké podélné pásy; maxSegLength hlídá příliš dlouhé pásy.
- Délkové limity se degradují společně s LOD Quality.
- Staré textové .profile nyní načítají minSegLength/maxSegLength místo jejich ignorování.
- Každé primitivum si dál zachovává vlastní parametry, 3D efekt pražců a UV.
- LOD zůstává 500 / 800 / 2000 m u DynaTrax DB schématu.


NOVĚ 1.0.22 – DYNATRAXOVÉ POLYGONY + 3D PRAŽCE
================================================
- generátor už nepoužívá vynucené velmi jemné dělení 0,10° a 0,286/0,5 m,
- počet podélných segmentů vychází z DPP TessellationAngle + LOD Quality stejně jako v DynaTraxu,
- layer_t / sleeper vrstvy jsou znovu opakované 3D pražce v těch LOD, kde je profil skutečně používá; horní sleeper vrstva tak zůstává plastická,
- shodné vrcholy se před zápisem slučují do indexované geometrie a OR-safe split je znovu nerozbaluje,
- ostatní podélná geometrie používá DynaTraxové řídnutí; výsledné .s tak zachovávají 3D pražce bez návratu k extrémně jemnému chord gridu.

Referenční DynaTrax-1512.s (DB1b w.shoulders, cca 132 m):
  LOD 500 m  = 1044 trojúhelníků
  LOD 800 m  = 288 trojúhelníků
  LOD 2000 m = 4 trojúhelníky

NOVĚ – ANGLIČTINA JAKO ZÁKLADNÍ JAZYK
=======================================
- English je nyní základní a fallback jazyk programu.
- Čeština a ruština zůstávají plnohodnotné překlady.
- Pokud v překladu některý řetězec chybí, použije se angličtina, nikoli čeština.
- Automatická volba jazyka podle Windows zůstává zachovaná:
    české Windows -> Čeština
    ruské Windows -> Русский
    ostatní Windows -> English
- Ruční volba jazyka v Nastavení má nad automatikou přednost.
- Do lokalizace byly doplněny také technické dialogy, diagnostika, TDB/Rebuild hlášky,
  načítání DPP/.profile a důležité Shape/WORLD chybové zprávy.

ORTS Dynamic Track Converter 1.0.16

AKTUÁLNÍ ŘADA ORTS
==================
ORTS 1.0 je nově pojmenovaná hlavní řada programu a funkčně navazuje na poslední
MSTS DTC 1.1.18. Převodní formát a názvy vytvořených Shape DTC_w... zůstávají
kvůli kompatibilitě beze změny.

Kompilace vytvoří:
  ORTS_Dynamic_Track_Converter.exe

Ikona:
  ORTS_DTC.ico

Nastavení se nově ukládá do AppData\ORTS Dynamic Track Converter. Pokud nové
nastavení ještě neexistuje, program umí načíst původní settings.ini z MSTS DTC.


NOVINKY ORTS 1.0.16
------------------
- řádek FFEDIT byl odstraněn z hlavního UI, aby nezabíral místo,
- v horním řádku je nové kompaktní tlačítko Nastavení,
- nabídka Nastavení obsahuje Nastavit FFEDIT... a Nastavit Shape Viewer...,
- stav načítání byl přesunut do stejného řádku jako progress bar a procenta,
- uložené cesty k FFEDITu i SView.exe zůstávají zachované v settings.ini.

HISTORIE PŮVODNÍ ŘADY MSTS DTC
==============================
Následující poznámky zachovávají původní číslování 0.x / 1.1.x pouze jako historii.

NOVINKY 1.1.2
------------
- při načítání tratě je zobrazen skutečný progress bar 0–100 %,
- samostatně jsou vidět fáze WORLD, tsection.dat TrackPath, tsection.dat SectionCurve, TDB/TrVectorSections a dokončení seznamu,
- během parsování velkého tsection.dat se stav průběžně aktualizuje,
- checkbox komprese .s byl odstraněn; Shape je vždy zapisován jako binární JINX0s1b a automaticky zlib-komprimován interním writerem,
- FFEDIT zůstává pouze pro vstupní/ výstupní SIMIS soubory, které jej skutečně potřebují (např. některé WORLD/TDB).

==========================================

MSTS Dynamic Track Converter 1.0.2 US EMBANKMENT FIX
==================================================

Účel
----
Vývojová verze převodníku Dynamic Track -> běžný TrackObj pro MSTS/OpenRails/TSRE5.
Podporuje podepsané úhly TSRE5, tedy levé i pravé oblouky, a DynaTrax .dpp profily.

HLAVNÍ ZMĚNA 1.0 BINARY CORE
----------------------------
Shape se už negeneruje jako zjednodušený textový Unicode JINX0s1t.
Program zapisuje přímo komprimovaný binární MSTS Shape:

  SIMISA@F
      zlib
          JINX0s1b______

Binární writer byl postaven podle skutečných souborů vytvořených DynaTraxem:
  DynaTrax-6902.s/.sd (DB3)
  DynaTrax-2706.s/.sd (DR2)
a standardního pevného kolejového dílu:
  a1t10mstrt.s (DB4 rodina)

Nový writer používá:
- platné SortVectorIdx a VolIdx pro každý sub_object,
- volume 0 pro celý Shape + samostatný volume pro každý sub_object,
- platné geometry_info / geometry_node_map,
- JINX vtx_state  (0, matrix 0, LightMat -5, LightCfg 0, LightFlags 2),
- prim_state s DPP shaderem, texturou, AlphaTest a DynaTrax-like ZBufMode,
- barvy vertexů ff969696 / ff808080 podle referenčních DynaTrax Shape,
- skutečné LOD z DPP,
- binární zlib kompresi přímo v programu bez FFEDITu pro .s.

FFEDIT
------
FFEDIT se již NEPOUŽÍVÁ pro generování/kompresi Shape .s.
Zůstává pouze pro načtení a případný zpětný zápis komprimovaných binárních WORLD .w,
protože ty zatím program nepřepisuje vlastním JINX writerem.

.SD
---
Při zapnuté volbě se vytváří .sd přesně ve stylu reálného DynaTraxu:

  shape ( DTC_xxxxx.s
        ESD_Detail_Level ( 0 )
        ESD_Alternative_Texture ( 2 )
        ESD_No_Visual_Obstruction ()
  )

ESD_Bounding_Box se již nepřidává. Zimní textura musí existovat pod stejným názvem
v TEXTURES\SNOW.

DPP / LOD
---------
Zůstává opravená mezprofilová dědičnost DR2 / DB3 / DB4, Disabled vrstvy a skutečné
LOD distance levels. Běžné 3D pražce jsou generované. Speciální OHW/LZB/patch prvky
mohou být stále neúplné a jsou v normálním režimu bezpečnostně blokované.

WORLD
-----
Zůstává funkční logika z 0.8/0.9:
- TrackObj se zapisuje až za Dyntrack,
- FileName používá DynaTrax route-local cestu,
- zachovává se Position, QDirection, UiD a další položky původního bloku,
- TDB ani route tsection.dat se při převodu nemění,
- před změnou vzniká záloha a staging.

Kompilace
---------
1. Rozbal projekt do zapisovatelné složky ve Windows.
2. Spusť build.bat.
3. Vznikne ORTS_Dynamic_Track_Converter.exe.

Použit je klasický C# WinForms / .NET Framework 4.x, bez NuGet balíčků.

Doporučený test
---------------
1. Použij kopii tratě.
2. Načti trať a vyber DB1 nebo DB3.
3. Označ jednu krátkou rovnou dynamickou kolej.
4. Nejdřív použij Pouze vygenerovat .S + .SD.
5. Ověř .s v Shape Vieweru, TSRE5 a OpenRails jako Static.
6. Potom proveď převod do WORLD.
7. Následně otestuj jeden levý a jeden pravý oblouk.

Stav
----
Binární writer používá strukturu odvozenou z reálných výstupů DynaTraxu.
Další dolaďování se bude týkat hlavně přesnějšího seskupování DPP group -> matrix/sub_object
u složitých profilů, nikoli základního SIMIS/JINX kontejneru.


OPRAVA 1.0.1 - OPENRAILS TRACKOBJ
----------------------------------
WORLD FileName se nyní zapisuje přesně jako DynaTrax/STF quoted string:
  FileName ( "..\\..\\routes\\NAZEV_TRATE\\shapes\\DTC_x.s" )

Interní logická cesta zůstává ..\..\routes\...; zdvojení je pouze escapování
ve fyzickém textu WORLD. OpenRails pak ReadString() získá normální Windows cestu.


OPRAVA 1.0.2 - USTRACKS NÁSPY / US1HE
=======================================
- Referenční DynaTrax-2434.s: profil US1 w.h.shoulders+embankment (us1he_1t).
- Zelené těleso náspu mt_embgreen / US_Emb1.ace používá smooth normály přes zlomy průřezu.
- Vnitřní normála se počítá jako normalizovaný součet normál sousedních hran (úhlová bisektora).
- Ballastová ramena mb_embankment zůstávají plošná stejně jako v DynaTraxu.
- DPP tag 23 se nově používá jako ZBufMode; explicitní hodnota profilu má přednost.
- US1HE tak používá ZBufMode 1 jako skutečný DynaTrax výstup, DB profily mohou dál používat 3 podle DPP.
- Binární JINX writer, WORLD TrackObj cesta, pravé/levé oblouky, LOD a .sd zůstávají z 1.0.1.


NOVĚ V 1.1.2
- Živý čítač Vybráno: X.
- Shift + levé kliknutí označí souvislý rozsah řádků k převodu/rebuildu.
- Pročištěné UI bez pomocného ALPHA/Shape textu.

VÝBĚR VÍCE KOLEJÍ
------------------
1. Klikni levým tlačítkem na první požadovanou kolej.
2. Podrž Shift a klikni levým tlačítkem na poslední požadovanou kolej.
3. Všechny použitelné řádky mezi nimi se automaticky zaškrtnou.
4. Počet je okamžitě vidět dole jako "Vybráno: X".


NOVĚ V 1.1.3
----------------
- Nová ikona programu ve stylu obnoveného DynaTraxu.
- Stabilní názvy Shape podle WORLD tile + UID, bez profilu v názvu.
  Příklad: DTC_w-6132+4812_u24037.s / .sd
- Úvodní nuly WORLD souřadnic se odstraňují.
- Rebuild používá vždy stejný název pro stejný tile + UID a přepisuje existující .s/.sd.
- Staré DTC názvy s profilem se při prvním Rebuild bezpečně migrují na stabilní název.
- Aktuální profil se nově ukládá do interního matrix labelu binárního .s, takže zůstává rozpoznatelný i bez profilu v názvu souboru.


NOVĚ V 1.1.4
-------------
- Oprava kompilace ShapeWriter.cs: volání WriteMstsShape nyní předává parametr resolved (DppProfile) místo neexistující proměnné p.
- Funkce stabilních názvů DTC_w-6132+4812_u24037.s/.sd zůstává beze změny.
- Interní matrix label nadále uchovává identitu zvoleného DPP profilu.


NOVĚ V 1.1.5
---------------
- Zkráceno okno po dokončení převodu.
- Dialog už nevypisuje podrobnosti o každém převedeném díle ani cestu k záloze.
- Případná diagnostická upozornění se nadále ukládají do WARNINGS.txt v bezpečnostních datech.


NOVĚ V 1.1.6
---------------
- Dokončovací dialog převodu je vrácen do původní podoby.
- Znovu zobrazuje počet převedených kolejí, ověření WORLD a cestu k záloze.
- Nezobrazuje podrobné diagnostické řádky pro každý jednotlivý převedený Shape (LOD, .sd, počet pražců apod.).
- Důležitá upozornění z přepisu WORLD/FFEDIT zůstávají v dialogu viditelná.
- Kompletní diagnostika je nadále uložena v WARNINGS.txt.


NOVĚ V 1.1.7
---------------
- Přidán filtr podle jednotlivých WORLD čtverců.
- Rozbalovací seznam Čtverec nabízí všechny nalezené tile ve tvaru např. w-6132+4812 a volbu Všechny čtverce.
- Označit vše při aktivním filtru označí pouze koleje právě zobrazeného čtverce.
- Zaškrtnuté koleje se při přepnutí filtru zachovají, takže lze postupně vybrat koleje z více čtverců.
- Vedle filtru je zobrazen počet aktuálně viditelných kolejí vůči celkovému počtu.
- Nová zjednodušená ikona má výrazně větší nápisy DTC a MSTS a je čitelnější v 16/32/48px velikostech.
- Ikona obsahuje více rozlišení od 16x16 do 256x256.
- Ostatní funkce 1.1.6, včetně kompaktnějšího dokončovacího dialogu bez podrobností jednotlivých dílů, zůstávají zachovány.

NOVĚ V 1.1.9
------------
- Vícevláknové načítání WORLD souborů s automatickým využitím více jader CPU.
- Program používá podle procesoru až 8 pracovních vláken a ponechává rezervu pro UI/Windows.
- Plynulý průběh načítání z 1.1.7 je zachovaný; není použit skokový režim seznamu z 1.1.8.
- Výsledné pořadí kolejí je stejné jako při původním jednovláknovém načítání.
- Vícevláknově se zpracovávají také již převedené TrackObj při detekci profilu a rekonstrukci geometrie.



NOVĚ V 1.1.11
----------------
- Filtr Čtverec je řazen podle čísel viditelných v názvu WORLD od nižších k vyšším.
- U záporných souřadnic tedy například: w-6132..., w-6133..., w-6134...
- Změna se týká pouze rozbalovacího filtru čtverců. Pořadí kolejí a MULTICORE načítání 1.1.9 zůstává beze změny.


NOVĚ V 1.1.12
--------------
- Přímá podpora starých textových DynaTrax profilů *.profile (formát DynaTrax 0.x).
- Tlačítko Přidat profil... přijímá *.dpp i *.profile.
- Soubory *.profile lze také vložit do podsložky profiles a načtou se automaticky při startu.
- profileSet se zobrazí jako balíček a každý blok profile NAME { ... } jako samostatný profil.
- Podporovány jsou material=, proměnné $name, object/subobject, profile=LOD,$geometry, lods= a degrade=.
- Poslední dvě hodnoty material= jsou mapovány na podélné UV RepeatA/RepeatB; druhá hodnota je použita jako MipBias.
- Starý profil se převádí pouze v paměti na interní DPP model; původní *.profile se nijak nemění.


NOVĚ V 1.1.13
-------------
- Vybraný filtr Čtverec se zachová při opětovném načtení tratě.
- Po převodu, Rebuild i obnovení zálohy zůstane stejný čtverec aktivní, pokud v trati stále existuje.
- Pokud původně vybraný čtverec po novém načtení neexistuje, filtr se bezpečně vrátí na „Všechny čtverce“.


NOVĚ V 1.1.15
----------------
- Shape Viewer nyní standardně používá název spustitelného souboru SView.exe.
- Ruční výběr jiného .exe zůstává podporovaný.
- Již uložená cesta ShapeViewerPath z předchozí verze zůstává kompatibilní.

NOVĚ V 1.1.14
- nový filtr Stav: Vše / Nepřevedené / Převedené; lze kombinovat s filtrem Čtverec
- živé vyhledávání podle UID; lze zadat celé UID i jeho část
- kontextová akce nad převedenou kolejí: Otevřít .s v Shape Vieweru
- při prvním použití se standardně vybírá SView.exe a jeho cesta se uloží do settings.ini
- nový 2D náhled profilu v záložce Profil; kreslí skutečný čelní řez aktivní geometrie nejbližšího LOD
- náhled funguje pro moderní .dpp i staré .profile
- filtry nemění uložené zaškrtnutí kolejí a po rescanu zůstává zachován filtr Čtverec z 1.1.13