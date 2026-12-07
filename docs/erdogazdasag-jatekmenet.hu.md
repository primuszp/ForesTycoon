# Játékmeneti javaslat – a tölgyes és az első malmi megrendelés

A játékos egy erdőgazdaságot vezet. A birtok évtizedek alatt nevel faanyagot, miközben a gépeknek ma kell eldönteniük, hol dolgoznak és melyik rakodót szolgálják ki. A Transport Tycoonból az állandó járatok szervezését érdemes átvenni. A sajátos erdészeti döntés az, hogy mennyi fát lehet most kivenni úgy, hogy a következő vágáskor is értékes állomány maradjon.

Ez a malmi megrendelés részterve. A teljes birtok fejlesztési sorrendje az erdőrészlet kezelésével indul. [Erdőgazdálkodási tevékenységek és kapcsolataik](erdogazdalkodasi-tevekenysegek.hu.md)

## Első játszható helyzet

A játékos a meglévő 8×6-os tölgyest a 45. évében kapja meg. A fűrészmalom határidős ajánlatot tesz tölgyfára. Elfogadás előtt a térképen látszik az érintett részlet, a gyérítéssel várhatóan kitermelhető térfogat, a szabad gépek és az út. A játékos vállalhat egy kisebb tételt, dönthet nagyobb vállalás mellett, vagy folytathatja a gazdálkodást a szokásos malmi áron. A birtok korábbi gyérítési jegyzőkönyvében 240 kijelölt tölgyből 237-et termeltek ki, és 27,02 m³ érkezett a malomba. Ez alapján első próbára 20 m³-es biztosabb és 26 m³-es szorosabb vállalást javaslok. A határidőt a tényleges kitermelési és szállítási időből kell belőni. A fuvarút terhelési próbájában sarangra helyezett fa külön mérési készlet. A hozammérés a repó gyökeréből a `dotnet run --project ForesTycoon.Diagnostics -c Release -- --compare-oak-area artifacts/oak-transport/8x6 8 6` paranccsal ismételhető meg.

**Az első tíz perc célja**, hogy egy új játékos segítség nélkül eljusson az ajánlattól az első malmi átvételig, majd eldönthesse, hogy érdemes-e folytatni a járatot. A játékidő gyorsítható. A feladat induljon azonnal játszható állományból, a telepítéstől induló hosszú pálya külön választható kezdés maradjon.

| Sorrend | Játékosi döntés | Első megvalósítás | Mikor tekinthető késznek? |
|---|---|---|---|
| 1. Malmi megrendelés | Mennyi tölgyet vállalok, melyik részletből és milyen határidőre? | Egy vevő, egy fafaj, rögzített ajánlat. A részlet paneljéről gyérítés indítható. A malom mutatja a vállalt, átvett és hátralévő m³-t, az árat és a határidőt. | A részletből ténylegesen kitermelt rönk a processzoron, kihordón, sarangon és teherautón át eljut a megadott malomba. Más eredetű fa vagy másik címzetthez érkező rakomány nem teljesíti ezt a vállalást. |
| 2. Állandó fuvarjárat | Melyik rakodót és vevőt kössem össze? Várjak teljes rakományra, vagy induljon a gép a maradékkal? | A meglévő járműutasítások fölé menthető rakodó–malom járat kerül. A játékos gépet rendel hozzá. Látszik a várakozás oka és az utolsó forduló eredménye. | Két egymás utáni tétel külön indítás nélkül célba ér. Az utolsó résztétel is kiszállítható. Útbontáskor a rakomány megmarad, az összeköttetés helyreállítása után a járat folytatható. |
| 3. Üzemi eredmény | Még egy gép, jobb út vagy másik munkasorrend hozna többet? | Járatonkénti fuvaridő, gépenkénti várakozás, üzemanyag és szerviz; birtokszinten a közösen használt út tényleges fenntartási költsége. | Az eredmény visszavezethető a könyvelt tételekre. Két azonos úton járó teherautóval a közös javítás egyszer jelenik meg a birtok kiadásában. Esős és száraz futás összehasonlítható. |
| 4. Több vágásforduló és piac | Most gyérítsek, várjak a vastagabb fára, vagy más üzemhez irányítsam az anyagot? | Ugyanannak a részletnek két gazdálkodási terve a 80. évig. Ezután fűrészrönk, papírfa és energetikai fa az üzemi átvételhez, átmérő és minőség szerinti választékolással. | A két tervnél látszik a közbenső bevétel, a maradó állomány, a véghasználati hozam és a teljes eredmény. A különböző választékok összege visszaadja a kitermelt térfogatot. |

## Két időlépték egy birtokon

A sebességválasztó az erdőnaptárt gyorsítja. Az alapvilágban 1×-en egy valós óra, 100×-on 36, 200×-on 18, 300×-on 12 másodperc egy erdőév, ha a gép tartja az ütemet. A növekedés, az évszakok és a havi elhalási szabályok ezzel a naptárral haladnak. A járművek, a gépmunka és az animáció órája végig az 1× ütemét követi.

Az **Állomány** nézet csempetérképén kattints egy törzsre. A részlet gyérítési előnézetében jobb kattintással választható ki a követett fa. A terepen egy felirat mutatja a helyét, az állománypanelen az azonosítóját, korát, magasságát, törzsátmérőjét és vitalitását látod. Amikor a processzor a követett fához ér és dolgozik rajta, a naptár 1×-re vált. Amikor a processzor lerakta a fát az erdei sarangra, a választott fokozat folytatódik. A mentés megőrzi a követett egyedet és a naptár fokozatát.

A két kimenet a repó gyökeréből a `dotnet run --project ForesTycoon.Diagnostics -c Release -- --verify-oak-lifetimes` paranccsal ellenőrizhető. A próba a tölgyes-fuvar pálya 208-as fáját egy évig növeszti 200×-os naptárral. Ugyanabból a mentésből indul a malomig tartó kitermelés és az a futás, amelyben a fa állva marad a természetes elhalásig. A parancs végén megadott mappába a próba elmenti a közös kezdőállapotot, a döntést, a malmi átvételt és az elhalást.

A malmi vállalás határidejét a pálya naptárában mutassuk. A fuvart követő játékos megállíthatja az időt az első átvételnél vagy egy elakadásnál. Az erdőnevelési nézetben a következő beavatkozás ideje és a gyérítés után megmaradó állomány legyen látható. Így az első pályán egy műszak megszervezését lehet megtanulni, ugyanazt a részletet később a véghasználatig lehet követni.

## Az első mérföldkő szabályai

- **A fa követhetősége.** A szerződéshez elszámolható tételek a részlet azonosítóját és a fafajt az erdei sarang, a rakodó, a jármű és a malom között is viszik. Vegyes sarangból csak az alkalmas mennyiség írható jóvá. A régebbi, ismeretlen eredetű készlet a normál piacon értékesíthető.
- **Elszámolás.** A szerződésben vállalt mennyiségig a szerződéses ár jár, az ezen felüli fa a normál árat kapja. Egy lerakodás egy könyvelési esemény. Határidőkor az addig átvett rész elszámolt marad, és csak a hiányzó mennyiségre vonatkozhat levonás. A játékos a feltételeket az ajánlat elfogadása előtt látja.
- **Közös szimuláció.** A játék és az editor ugyanazokat az ajánlatelfogadási és részletkezelési parancsokat használja. A szabályprojektben szerkeszthető az árumennyiség, fafaj, ár, határidő és a részleges teljesítés következménye. Az elfogadott ajánlat megőrzi a feltételeit. A szabály későbbi módosítása az új ajánlatokra hat.
- **Látható akadály.** A játékos a térképen a fennakadás helyét kapja meg. Teli rakodónál a kiszállító járatot, üres rakodónál a kihordót, megszakadt kapcsolatnál az utolsó elérhető útszakaszt tudja megvizsgálni.

## Első átadási próba

Ugyanazon a 8×6-os birtokon először mérjük meg a gyérítés tényleges hozamát a meglévő gépparkkal. Ebből állítsunk be egy több fordulót és egy utolsó résztételt igénylő, teljesíthető első ajánlatot. A játékos adja ki a részlet és a járművek utasításait. A próba közben, rakott teherautónál mentsünk és töltsünk vissza. Az átvett térfogatnak és az egyenlegnek egyeznie kell a megszakítás nélküli futással. Második ágban a határidő járjon le részleges teljesítésnél. Az editorban módosított egységárral ismételjük meg az ajánlat elfogadását és az első lerakodást. Az első kiadás mércéje egy érthető, végigjátszható malmi vállalás, amelyből a játékos a következő fuvarjáratáról dönteni tud.
