# A futó játék alsó eszköztárának megvalósítása

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans.

**Cél** A nagy pálya első útépítése és fuvarja követhető maradjon a térkép mellett.
**Felépítés** A meglevő Viewport rajzolja az új felosztást. A küldetés és fuvar egyetlen adatforrása a MissionProgress és a TimberHaulDraft.
**Eszközök** .NET 8, ImGui.NET, OpenTK, xUnit.
**Terv** [Jóváhagyott B változat](../specs/2026-12-15-runtime-hud-design.md)

## Korlátok

A mentés, szimuláció és szabályok érintetlenek. Minden szakasz egy munkamenetben készül, a végén független ellenőrzéssel.

## 1. Képernyőfelosztás és cél

- [x] A ForesTycoon.Tests/RuntimeHudTests.cs ellenőrizze 1280 és 1920 szélességen a tíz eszköz helyét, a sarokpanelekkel közös határokat, az üres és többféle cél kiválasztását.
- [x] Futtasd a `dotnet test ForesTycoon.Tests -c Release --filter FullyQualifiedName~RuntimeHudTests` parancsot a hiányzó funkció igazolására.
- [x] A ForesTycoon/UI/RuntimeHud.cs számolja a rendelkezésre álló helyet és válasszon aktív célt. A Viewport.Lodge.cs és Viewport.Hud.cs egyesítse a felső sort, a jobb oldali napló használja a GoalNumbers és EstateGoals.Fraction függvényeket.
- [x] Futtasd újra a tesztet a küldetés- és céltesztekkel. A működő egység kerüljön külön commitba.

## 2. Feliratos eszköztár

- [x] A korábbi pályaképen ellenőrizd a tíz névtelen gombot és a terv alatti takarást.
- [x] A HudTheme, Viewport.Lodge, Viewport.Hud, Viewport.Railway és Viewport.RoadBuffers használjon közös gombrajzolást, célzott térképkivágást, külön építési megerősítést. Azonos eszközválasztást használjon a billentyű és az egér.
- [x] Ellenőrizd a két szélességet, a hálózatterv és az interakció tesztjeit. Rögzítsd a módosítást.

## 3. Szállítás és ellenőrzés

- [x] Ellenőrizd, hogy a jelenlegi T megnyitja a flottát, az A–B gombhoz még egy menü kell.
- [x] A Viewport.Lodge és Viewport.TimberHaul kínálja közvetlenül a két fuvartípust, a Járműveket és a Vasút gombot. A meglévő HaulStop állapot és visszaigazolás adja a következő lépést.
- [x] Teszteld a fuvarvázlatot, a forgalmat és a teljes felületet a nagy pályán, képekkel mindkét méreten. Futtasd a Release fordítást, majd független ellenőrzést és javítás után új tesztet.

## Kiemelt ellenőrzések

1. Éves és hagyományos küldetés együttesen, lezárt vagy üres lista.
2. A kistérkép és az időgombok mellett elfér az öt művelet.
3. Az útterv teljesen látszik, a költség és jóváhagyás elérhető.
4. A részletről és sarangról induló fuvar váltása törli az előző vázlatot.
5. A követésben a kijelölt és teljes hálózat nézete is elérhető.

## Eredmény

A nagy nyitópályán a játék parancsaival végzett próba 36 útcsempét, két sarangot, egy telephelyet és egy malmot eredményezett. A szállítási terv 18 m³-t és egy fordulót jelzett. A szüneteltetett játék elfogadta a megbízást. Az ellenőrzés az indításra és a követésre terjedt ki. A független ellenőrzés után korlátoztuk a nyitott eszköztár magasságát, megőriztük a fontos üzeneteket a naplót eltakaró ablakok mellett, és megőriztük a látómezőt az ablak átméretezésekor.

125 kapcsolódó teszt ment át, a javításokat követő célzott futásban 68. A kiadási fordítás hibák és figyelmeztetések nélkül lezárult. A teljes hálózat nézetében, a nagy pálya egy működő járatával, mozgó kamerával és 1920×1080 felbontással az NVIDIA T1200 laptopon a képkockaidő mediánja 7,02 ms, a 95. percentilis 11,28 ms volt. A 240 képkockából az első 30 bemelegítés, a maradék 210-ből 4 lépte túl a 16,67 ms-os keretet. A rövid próba nagyobb flottákra nem ad eredményt.
