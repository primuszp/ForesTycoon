# Az editor teljes átvizsgálása és új kezelési terve

2026. december 20. · alap: `ce5777d` · `ForesTycoon.Editor` 12 191 sor, `ForesTycoon.Editor.Core` 2 859 sor

Állapot: **a B megközelítés jóváhagyva. Az 1. szakasz (H1–H23), a 2. szakasz (K2, K3, K5–K7, K10, K11), a 3. szakasz (egységes alkalmazás, közös sáv) a 4a szakasz (egy Szabályok oldal, K4) a 4b szakasz (Számok, módosítottak, készletábra, objektumkötés) az 5. szakasz (Kapcsolatok, keresés, K12) a 6a szakasz (Számok, Hang és animáció, Járművek), a 6b szakasz (Térkép), a 6c szakasz (típusoldalak, Küldetések), a 6d szakasz (Próba) a 7. szakasz (K1, K8, K9) és a 8. szakasz (leírások) elkészült.**

## 1. Összkép

A motor oldala rendben van: egy dokumentum, egy mentési folyamat, ellenőrzött alkalmazás. A baj a felületen van.

- **A szabályok öt oldalra vannak szétvágva a megvalósításuk típusa szerint.** Aki azt kérdezi, „mi hat a fák növekedésére”, annak a Szabályok, Összefüggések, Folyamatkapcsolatok, Munkaciklusok, Készletek, Objektumok, Rendszertérkép, Mezőhasználat és Játékparaméterek oldalt kell végignéznie.
- **Ugyanaz a szám több helyen szerkeszthető, eltérő viselkedéssel.** Az egyik oldal azonnal alkalmaz, a másik külön gombbal, a harmadik sehogy.
- **Nem látszik, mi él már a tesztvilágban.** A „naprakész” felirat akkor is megjelenhet, ha a módosítás nem jutott el oda.
- **Három alapművelet hibás:** új készlet, be/ki paraméter húzása, munkaciklus megnyitása.

### Hogyan készült

Négy részterületi átolvasás és a saját átnézésem fedte le a kódot. A Release build 0 figyelmeztetéssel fordult, a `--smoke-test` sikeres volt, a nézeteket a próba képernyőképein néztem át. A lefedettségi ellenőrzés szerint 404 bekötési pont és 172 hangolható szám van, hiány nincs.

**[K]** = a hibát okozó kódot a review összeállításakor külön is ellenőriztem. A többi egy átolvasásból származik. Egyiket sem reprodukáltam futás közben; javítás előtt mindegyikhez bukó teszt készül.

## 2. Hibák

### Összeomlás és adatvesztés

| # | Hiba | Hol |
|---|---|---|
| H1 **[K]** | **Az „+ Készlet” gomb várhatóan bezárja az editort.** A nézet azonnal kiolvassa az új készletet a tesztvilágból, ahol még nincs meg. A dobott kivételtípust a rajzolás nem kapja el. | `DynamicsEditorView.cs:54`, `RuleProject.cs` `DynamicsRuntime.Read` |
| H2 **[K]** | **A 0/1-es paraméterek húzása kivételt dob** (idényhez kötött telepítés, erdész kiszállása). Tört érték keletkezik, a modell csak egészet fogad el. | `RuleTuningView.cs:96`, `GameTuning.cs:353` |
| H3 | **Hibás sablon importja után a mentett jelenet nem nyitható meg.** Az import és a mentés átengedi, a megnyitás elutasítja. | `EditorAuthoringCommands.cs:46`, `EditorProjectLoader.cs:15` |
| H4 | **A munkaciklus-szerkesztő túllépheti a korlátokat** (128 állapot, 64 átmenet, 16 feltétel). A mentett munkapéldány utána nem nyitható meg. | `BehaviorControllerEditor.cs:41` |
| H5 | Külső program írása a munkapéldányba a munkamenet végéig megakasztja a Ctrl+S-t, a jelenet mentését is. | `ProjectWorkflow.cs:123` |

### Rossz eredmény vagy néma mellékhatás

| # | Hiba | Hol |
|---|---|---|
| H6 **[K]** | **Egy munkaciklus puszta megnyitása módosítja a játékot:** létrehoz egy 5 másodperces indulási késleltetést. Visszavonás vagy törlés után magától visszajön. | `BehaviorEditorView.Controllers.cs:20` |
| H7 **[K]** | Az „Egyedi objektum/gép” jelölés a típusszabályt azonnal a 0-s azonosítóhoz köti át, így a saját típusszabály eltűnik. | `BehaviorEditorView.cs:305`, `.Controllers.cs:87` |
| H8 **[K]** | **A térképfestés némán kikapcsol** talajtípus, fafaj, öv vagy biom módosítása után, amíg a tesztvilág újra nem épül. | `MapEditorView.cs:134` |
| H9 **[K]** | Felszínanyag, biomfelszín és talajprofil módosítása nem jut el a tesztvilágba, a jelzés mégis „naprakész”. | `EditorDocumentHistory.cs:112` |
| H10 **[K]** | A „Visszaállítás a mintára” nem állítja vissza, mikor fusson a szabály. A hatókör cseréje után érvénytelen szabály marad. | `RuleBookEditor.cs:70` |
| H11 | Két helyen állítható a hatás módja, az egyik rosszul: a számítási nézetben érvénytelen szabály keletkezik. | `RuleBookView.Calculation.cs:66` |
| H12 | Új készlet vagy áramlás nem kerül a tesztvilágba a következő szerkesztésig. A sikertelen alkalmazás jelzése elvész. | `RuleWorkspaceView.CommonRules.cs:25,50` |
| H13 | Az egyedi objektumok listája a szokásos használatban üres. | `RuleEditorView.Project.cs:65` |
| H14 | Egy hibás hang- vagy modellfájl minden oldal alkalmazását blokkolja. | `RuleEditorView.Project.cs:129` |
| H15 | Az animációs oldalon egy kapcsoló elveszi a még be nem küldött szöveget. | `PresentationEditorView.cs:37` |
| H16 | Görbepontnál a szomszéd fölé gépelt X érték felülír egy másik pontot. | `RuleCurveEditorView.cs:87` |
| H17 **[K]** | A fafajok „Minden fázis” lapja (az alapértelmezett) magoncot mutat. | `TreeAppearancePresentation.cs:14` |
| H18 | Az építés zöld kerete nem vizsgálja az összes játékszabályt, ezért el nem helyezhető épületet is elfogad. | `MapEditorView.Structures.cs:113` |
| H19 | Érvénytelen talajérték minden későbbi térképépítést megállít, a hibás mező megjelölése nélkül. | `SoilEditorView.cs` |
| H20 **[K]** | Az „Utak és burkolatok” „Forgalmi kopás szorzója” sora halott: a kulcsai már nem léteznek. | `TuningEditorView.cs:57` |
| H21 | A legtöbb visszavonás neve csak „szerkesztés”, nem látszik, mi vonódik vissza. | `EditorHistoryService.cs:82` |
| H22 | A „Mind alapra” a szűrőn kívüli számokat is visszaállítja. A csoport feloldása keresés közben csak a látható szabályokra hat. | `RuleTuningView.cs:139`, `RuleBookView.RuleGroups.cs` |
| H23 | A magyarázatok a már nem létező „Típusok › Játékparaméterek” menüre mutatnak. Kevert nyelv: „Square root”, „Canopy water”, „Snow”. | több helyen |

## 2/a. A hibajavítások állapota (2026-12-20)

Mind a 23 hiba javítva az `editor-11-oldal` ágon.

| Hiba | Mi változott | Ellenőrzés |
|---|---|---|
| H1 | új készlet a kezdőértékét mutatja | `ANewStockReadsItsInitialValueUntilTheTestWorldKnowsIt` |
| H2 | kapcsoló és egész léptékű mező | `EveryTunableNumberAcceptsWhatItsFieldCanProduce`, `TheFieldFollowsTheParameter` |
| H3 | a hibás import egészében elutasítva | `AnImportThatCouldNotBeReopenedIsRejectedAsAWhole`, `AnImportedLibraryReopens` |
| H4 | közös korlátok, letiltott gombok | `AControllerAtItsLimitsStillReopens` |
| H5 | a jelenet elmentődik, a külső változat megmarad | `AnExternallyChangedDraftDoesNotBlockTheScene`, `AcceptingTheExternalDraftArchivesItOnTheNextSave` |
| H6 | csak kérésre jön létre munkaciklus | `LookingAtAWorkCycleDoesNotCreateOne` |
| H7 | az objektum másolatot kap | `BindingAWorkCycleToAMachineKeepsTheTypeRule`, `BindingAGraphToAnObjectKeepsTheTypeRule` |
| H8 | figyelmeztető sáv „Újraépítés” gombbal | képernyőkép: `world-map-structures.png` |
| H9 | a külső átkerül a tesztvilágba | `AColourReachesTheTestWorldWithoutARebuild`, `AColourChangedDuringABuildIsAppliedAfterwards` |
| H10 | az ütemezés is visszaáll | `ResetAlsoRestoresWhenTheRuleRuns` |
| H11 | egy közös módváltás | `ACalculatedEffectCanChangeToEveryMode` |
| H12 | az új készlet azonnal alkalmazódik, a hiba megmarad | `ARejectedCommonRuleStaysPendingUntilItIsRepaired` |
| H13 | a lista a tesztvilágból is feltöltődik | `LogisticsHooksListTheirMachines` |
| H14 | csak a közzétételt állítja meg | `AMissingSoundBlocksPublishingButNotTheTestWorld` |
| H15 | a be nem küldött szöveg megmarad | nincs önálló tesztje |
| H16 | a pont a szomszédai között marad | `AMovedPointCannotPassItsNeighbours` |
| H17 | érett fa látszik | `AllPhasesShowsAMatureTree` |
| H18 | egy közös építési vizsgálat | `TheEditorOffersExactlyTheTilesTheSimulationAccepts` |
| H19 | a hibás mező megnevezve | `SoilProblemsNameTheField` |
| H20 | a halott sor törölve | `EverySurfaceRowNamesExistingParameters` |
| H21 | a visszavonás megnevezi a változást | `AnUnnamedGestureIsNamedAfterItsFirstCommandOrItsContent` |
| H22 | a szűrt számokra, illetve az egész csoportra hat | nincs önálló tesztje |
| H23 | magyar szövegek, élő oldalnevek | `AuthorsReadHungarianTexts` |

## 3. Kódpárhuzamosság

| # | Párhuzamosság | Összevonás | Kockázat |
|---|---|---|---|
| K1 | **Két visszavonási rendszer.** A dokumentum előzménye mindent rögzít, mellette az `EditorBuffer` öt saját előzményt vezet. A felület csak az elsőt használja. | Csak a dokumentum előzménye marad. Kb. −130 sor. | közepes: sok teszt a helyi változatot ellenőrzi · **kész (7. szakasz)** |
| K2 | **Teljes JSON-másolat képkockánként** változásfigyeléshez és az oldalsáv számaihoz (kb. 780 KB gráf). | Olvasónézet és `document.Version`. Ez a H12-t is javítja. | alacsony · **kész (2. szakasz)** |
| K3 | **Négy számszerkesztő** eltérő egységgel, kerekítéssel, visszaállítással. | Egy `TuningField`: kapcsoló, lista, darabszám, szám. A H2-t is javítja. | alacsony · **kész (2. szakasz)** |
| K4 | **Két szabályűrlap.** Név, ütemezés, hatókör, cél és hatásmód a hatásgráf és a számítás nézetben külön. | Egy űrlap, egy `SetMode`. A H11-et is javítja. | közepes |
| K5 | **Öt lista+részletek váz** (talaj, biom, felszínanyag, fafaj, küldetés) és négy külön szabálylista. | Egy `ListDetail` és egy szabálysor. | alacsony · **kész (2. szakasz)** |
| K6 | Három azonos vászonkezelés (mozgatás, nagyítás, illesztés). | Egy közös segéd. | alacsony · **kész (2. szakasz)** |
| K7 | Színmező ×5, ecsetméret ×4, „saját érték + alap” ×3, burkolatnév ×4, fafajikon ×2, térképmagyarázat ×2. | Egy-egy közös elem. | alacsony · **kész (2. szakasz)** |
| K8 | Elhelyezhetőségi vizsgálat az editorban és a szimulációban. | Egy közös „lehet-e, és ha nem, miért” lekérdezés. A H18-at is javítja. | közepes · **kész (7. szakasz)** |
| K9 | **Próbakód az éles ablakban:** öt diagnosztikai objektum, hét duplán kezelt kapcsoló. | Átkerül a `ForesTycoon.Diagnostics` projektbe. | közepes · **kész (7. szakasz)** |
| K10 | `WorldTab`, `TypeTab` az `EditorPage` mellett; `RuleBookSession` továbbító réteg; `CurrentRulesView.Vehicles`. | Egy navigációs enum, közvetlen hívás. | alacsony · **kész (2. szakasz)** |
| K11 | Csak tesztből hívott vagy halott tagok: `AddInfluence`, `Instantiate`, `TemplateId`, `WorkshopVersions.Tested` stb. | Törlés, a tesztjeikkel együtt. | alacsony · **kész (2. szakasz)** |
| K12 | „Ki írja ezt?” két külön adatból: a kézi katalógusból és a mezőelemzésből. | Egy „mi használja” lekérdezés szabályokra, gráfokra, ciklusokra, készletekre, számokra. | közepes |

## 4. A terv

### Négy elv

1. **Egy dolognak egy helye van.** Minden szám és szabály egy oldalon szerkeszthető, máshol érték és hivatkozás látszik.
2. **Téma szerint keresünk.** Erdő, víz, kitermelés, utak, gazdaság, világ. Az, hogy valami gráf vagy állapotgép, csak egy ikon a sorában.
3. **Minden név kattintható.** Szabályból a mezőre, mezőből a szabályaira, számból a használójára.
4. **Egyféle alkalmazás.** A befejezett módosítás magától a tesztvilágba kerül. Ha újraépítés kell, egy közös sáv mondja meg és végzi el. A játékba csak az „Alkalmazás a játékban” gomb visz.

### Tizennyolc oldalból tizenegy

| Csoport | Új oldal | Mi kerül bele a mostaniakból |
|---|---|---|
| Világ | Térkép | Térkép |
| | Talajtípusok | Talajtípusok |
| | Biomok | Biomok |
| | Fafajok | Fafajok |
| Játék | Küldetések | Küldetések |
| | Járművek | Járművek |
| | Számok | Játékparaméterek, Utak és burkolatok |
| | Hang és animáció | a Játékparaméterek második füle |
| Szabályok | **Szabályok** | Szabályok, Összefüggések, Folyamatkapcsolatok, Munkaciklusok, Készletek és áramlások, Szabálytár |
| | **Kapcsolatok** | Rendszertérkép, Objektumok, Mezőhasználat |
| Ellenőrzés | Próba | Esős próba, szabálypróbák |

### Közös keret

```
┌ ForesTycoon │ Nyitójelenet ● mentetlen   [Keresés mindenben… Ctrl+K]   ↶ ↷  Jelenet  Mentés  [Alkalmazás a játékban] ┐
├ oldalsáv ┬ Oldalcím · egy mondat                                                                                   ┤
│          │ ⚠ A tesztvilág régebbi a pályánál. A festéshez építsd újra.                             [Újraépítés]     │
│          │ lista                    │ kijelölt elem                                                                 │
├──────────┴──────────────────────────┴───────────────────────────────────────────────────────────────────────────────┤
└ ▶ 1×  +1 óra  +1 nap │ Útkopás: mértéke 0,02 → 0,03 · a tesztvilágban él │ Élő dioráma │ játék: átvette             ┘
```

- **Keresés mindenben:** szabály, szám, mező, objektum, fafaj; Enterre megnyitja. Az oldalakon a saját keresőjük megmarad.
- A sárga sáv csak akkor látszik, ha teendő van. Hiba esetén megnevezi a hibás elemet, és odavisz.
- A visszavonás gombja kiírja, mit von vissza.
- Alapértéktől eltérő elem mindenhol ugyanazt a sárga pontot és „alap” gombot kapja.

### Szabályok

```
[+ Új ▾] [Keresés…]                  Fák növekedése                         ● be   ● módosítva  [Alap] [⋯]
Mind│Változtat│Számol│Géplépés│Készlet   Fa · növekedéskor
☐ csak módosított                    [Áttekintés] [Gráf] [Próba]
▾ Erdő és élővilág                   „A fa éves átmérő-növekedése a faj alaptempója,
   ↻ ● Fák növekedése                  a termőhely, a fény, az egészség és az évszak szerint változik.”
   ƒ ● Termőhelyi alkalmasság        MIBŐL                SZÁMOK                     MIRE
▸ Víz és talaj                       Termőhely ›          Alaptempó      2,0 ×       Átmérő-növekedés ›
▸ Kitermelés és szállítás            Egészség ›           Felső átmérő   1,25 m        └ Fák egészsége ›
▸ Utak és járművek                   Évszak ›
```

- **Egy lista, egy kártya mind a négy fajtához.** Az ikon jelzi a fajtát: változtat, számol, géplépés, készlet.
- **Az Áttekintés az alapnézet.** A leggyakoribb feladat, egy szám átírása, a gráf megnyitása nélkül elvégezhető: a „Számok” a szabály saját állandóit és hangolható értékeit sorolja fel, névvel és egységgel.
- **Gráf:** a mostani hatásgráf, számítási gráf vagy állapotábra. Ezek a motorok megmaradnak. Illesztés gomb mindenhol; az állapotábrán a feltétel szövege áll a nyílon, nem a sorszám.
- **Próba:** a mostani előnézet és a tönkpróba.
- Név, hatókör, ütemezés és saját mezők a `⋯` menüből nyíló Beállításokban, egyetlen űrlapon.
- **+ Új:** üres, mintából, sablonból, készlet, áramlás, munkaciklus. A létrehozás mindig külön kattintás. A sablon importja és exportja is ide kerül, célfolyamat megnevezésével.
- Munkaciklusnál, amíg nincs saját, ez olvasható: „A gép a beépített vezérléssel dolgozik.” Mellette választható kiindulás: teljes szállítási ciklus vagy indulási késleltetés.
- Egyedi objektumhoz kötés: előbb objektumválasztás, utána másolat. A típusszabály érintetlen marad.
- Készletnél kis ábra: beáramlás → készlet → kiáramlás, alatta „Mi olvassa?”.

### Kapcsolatok

Három nézet ugyanarról az adatról, közös kijelöléssel:

- **Térkép:** a mostani rendszertérkép. Csak a kijelölt rendszer vonalai erősek. A részletek magyar nevet mutatnak, a számok itt nem szerkeszthetők, hanem megnyithatók.
- **Objektumok:** objektumfa, mellette minden, ami az objektumra hat: szabály, számítás, munkaciklus, szám. Ma a teherautó szinte szabály nélkülinek látszik.
- **Mezők:** ki írja, ki olvassa, hol ír több szabály ugyanoda. Keresővel, minden fajtára, a számok használóival együtt. *(5. szakasz: a számok az Objektumok fülön látszanak; a Mezők táblában a számok használói még hiányoznak.)*

### Számok

- Egy táblázat téma szerint: név, érték, alap, egység, „mi használja ›”, alap gomb.
- Az Utak téma a mostani burkolatmátrix. A közös értékek egyetlen összevont cellát kapnak. A halott sor helyére az útkopás szabályának hivatkozása kerül.
- Be/ki érték kapcsoló, választás lista, darabszám egész. A módosítás magától alkalmazódik.
- Gráf által felülírt szám ezt jelzi, és a gráfra mutat.

### Járművek

- Felül a jármű, alatta: Méretek, Modell, Pályapróba, Üzemi adatok. Az üzemi adatok csak a kiválasztott járművet mutatják; a tűzoltóautó külön jármű.
- Alap gomb minden mérethez. Sablon betöltése egy visszavonható lépés.
- Hivatkozás a jármű munkaciklusára és szabályaira.

### Térkép

- **Balra csak a rétegek:** szerkeszthető (talaj, domborzat, övek, víz, erdő, utak és épületek) és csak nézet (biom, felszín, talajvíz, járhatóság). A csak nézet rétegnél hivatkozás mutat arra, hol szerkeszthető.
- **Pályabeállítások** külön összecsukható részben: név, méret, seed, domborzat. Rögzített jelenetnél egy mondat a letiltott mezők helyett.
- **Erdő:** egy módválasztó a három jelölőnégyzet helyett: Festés, Erdőrészletek, Egyes fák, Gyérítési próba.
- **Utak:** két külön fül: „Kezdőpálya” (mentődik) és „Tesztvilág” (nem mentődik). Induláskor a Kijelölés eszköz aktív, nem az útépítés.
- Az ecset sugara csempében szerepel, a körvonal a tényleg festett alakot mutatja. Teljes festés törlése a réteg menüjébe kerül.

### Talajtípusok, Biomok, Fafajok

- Azonos váz: lista, fejléc, csoportosított mezők (név, érték, egység, alap, magyarázat), lent „Mi használja ›”.
- **Talaj:** a hervadáspont < vízkapacitás < telítettség egyetlen közös sávon látszik, hibásan nem állítható be.
- **Biom:** a részarány mellett a tényleges százalék. Törlés előtt figyelmeztetés, ha szabály hivatkozik rá.
- **Fafaj:** az alap visszaállítása fülenként. A „Minden fázis” érett fát mutat. A hangolt érték mellett a belőle számolt növekedési görbe.

### Küldetések

- Mondatszerű űrlap: „Szállíts le **legalább** **80 m³** faanyagot a **3.** erdőév végéig.”
- Kereshető mérőszám egységgel; a nyers kulcs haladó mezőben. Az aktuális tesztvilágbeli érték és erdőév mellette.
- A listában látszik a teljesült, folyamatban lévő és nem kiértékelhető állapot.

### Próba

- Beállítás: eső, időtartam, összehasonlítás alapja. Eredmény: táblázat (alap, tiéd, különbség), alatta térképpár és különbségtérkép, magyarázattal.
- Módosítás után az eredmény megmarad „korábbi változat” jelöléssel.

## 5. Megközelítések

| | Mi történik | Előny | Hátrány |
|---|---|---|---|
| A | Hibajavítás és kódösszevonás, a 18 oldal marad | a legkisebb kockázat | a szabályok továbbra is szétszórtak |
| **B (javasolt)** | Hibajavítás, kódösszevonás, 11 oldal közös szabálykártyával. A gráfmotorok és a fájlformátum maradnak. | megoldja az áttekinthetőséget, a mentések érvényesek maradnak | a grafikus próbák navigációját is át kell írni |
| C | Egyetlen új szabálynyelv és gráfszerkesztő minden fajtához | elméletben a legegységesebb | formátumváltás, a szimuláció és minden mentés érintett |

## 6. Sorrend

Minden lépés külön fordítható és visszavonható, célzott tesztekkel és képernyőképes ellenőrzéssel.

1. **Hibák:** H1–H23, mindegyikhez bukó teszt, ahol lehet.
2. **Összevonás a viselkedés változása nélkül:** K2, K3, K5–K7, K10, K11.
3. **Egységes alkalmazás** és a közös figyelmeztető sáv. · **kész**
4. **Szabályok oldal:** K4, közös lista és kártya, Áttekintés, a hat régi oldal megszűnik. · **4a kész** (egy oldal, közös kártya, egy űrlap, + Új); a Számok, a készletábra és az objektumkötés a 4b-ben · **4b kész** (Számok, csak módosított, alap gomb, készletábra, objektumkötés)
5. **Kapcsolatok és keresés:** K12. · **kész**
6. **Számok, Járművek, Térkép, típusoldalak, Küldetések, Próba.** · **6a kész** (Számok a burkolatmátrixszal, „Használja” és gráffelülírás, Hang és animáció külön oldal, Járművek járművenként a tűzoltóautóval) · **6b kész** (csoportosított rétegek, Pályabeállítások, sugár csempében, erdő módválasztó, utak két fülön Kijelöléssel) · **6c kész** (csoportosított típusoldalak „Mi használja” sorral és alapértékekkel, talaj-vízsáv, biomtörlés figyelmeztetéssel, fatömeggörbe, küldetés mondatként és állapottal) · **6d kész** (választható összehasonlítási alap, eredménytáblázat, térképpár és különbségtérkép, a szerkesztés után megmaradó eredmény)
7. **Nagyobb szerkezeti összevonás:** K1, K8, K9. **Kész.**
8. Az elavult editorleírások frissítése vagy törlése. · **kész** (egyetlen útmutató, hat meghaladott terv törölve)

## 7. Nem cél

Új szabálynyelv, fájlformátum-váltás, a 20 motoroldali szabály gráffá alakítása, többfelhasználós szerkesztés, új fafajmodell.

## 8. Nincs ellenőrizve

Képkockaidő, kisebb ablakméret, más operációs rendszer, hallható hang. A kódcsökkenés becslés.
