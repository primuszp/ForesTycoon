# Csörlős vonszoló és brigádja

**Állapot:** jóváhagyva · 2026. december 31.

## Cél

A játékos a vonszolót egy vágásra jelölt erdőbe küldi. Amikor a gép odaér, a fakitermelők maguktól elkezdenek dolgozni. A gép egész törzseket húz ki drótkötélen, és a rakodóra vonszolja őket, ahol feldarabolják.

**Miért.** Legyen a birtoknak valósághű, olcsó kezdő munkamódja, amit jó nézni. A processzor és a forwarder a drágább, gyorsabb, gépesített út.

**Akkor jó, ha**
- egy kattintással elindul, és onnan a kijelölt vágás végéig magától megy;
- a képernyőn látszik, ki mit csinál és miért vár;
- a favágó tovább dolgozik, amíg a gép a rakodón jár.

**Akkor rossz, ha**
- az emberek ugrálnak, egymásba, fába vagy gépbe lógnak;
- a rönk magától kerül át valahová, amit a játékos látna;
- egy munka némán, magyarázat nélkül megáll.

**Nem része:** a brigád külön bérlése, neve, képzése, balesete; dagvány- és ágfa-feldolgozás; a kötéldaru; lejtő szerinti külön vonszolási szabály; a teherautó fuvarja (marad, ahogy most van).

## Ezt Péter döntötte el

- A célpont a vágásra jelölt erdő, a faanyag a rakodóra megy.
- A brigád automatikusan kezd, amikor a vonszoló odaér.
- **Vegyes bejárás:** ha van közelítőnyom, a gép azon dolgozik. Ha nincs, magától behajt annyira, hogy a kötél elérje a fát, de így jobban rongálja a talajt.
- Egy kattintás; a legközelebbi rakodót a játék választja, és ha nincs, újat nyit az út mellett.
- A brigád a géphez tartozik, bére a gép óradíjában van.
- A processzor és a forwarder megmarad. A vonszoló régi, sarangtól sarangig tartó munkája megszűnik.
- Nincs daru a vonszolón. A kötélfizika, a Timberjack modellje és a barázda marad.

## Megközelítések

1. **A brigád valódi szereplő a szimulációban** (választott). Párhuzamosan dolgoznak, menthető, és minden várakozásnak oka van. Ez a legtöbb munka.
2. Csak látvány a gép állapota alapján. Gyorsabb, de a favágó nem dolgozhatna a gép nélkül, és a figurák ugrálnának.
3. A meglévő processzor láthatatlanul. A legkevesebb munka, de a gép daruval nyúl a fához, ezért a munkarend hamis lenne.

## Ahogy a játékos látja

```
 út ═══════╦════════════════════════════
           ║        [rakodó]  5 m-es rönkök
           ║  darabolja a törzseket
           ╎
           ╎  közelítőnyom (rajzolt vagy a gép nyitotta)
           ╎
     ╭─────▣─────╮   ▣ vonszoló áll, a kötél legfeljebb 45 m
     │  ╱  │  ╲  │
     │ ━━  ━━  ━━│   kidöntött, legallyazott törzsek
     ╰──🌲──🌲──╯   itt dönt a favágó, a géptől távolabb
```

1. **Küldés.** A vonszoló „Küldés” gombja után a jelölt vágások világítanak. Az egér alatt látszik az útvonal, a leendő nyom szaggatva és a választott rakodó. Egy kattintás elég. Nem jelölt erdőn: „Előbb jelöld ki vágásra.”
2. **Érkezés.** A gép megáll a nyom azon pontján, ahonnan a kötél a legtöbb jelölt fát eléri. A favágó és a kötöző a gép mellől indul.
3. **Döntés.** A favágó odasétál a legközelebbi jelölt fához, letérdel, dönt, majd a törzs mellett haladva legallyazza. Ezután megy a következőhöz.
4. **Bekötés.** Ha összegyűlt egy fordulónyi törzs, a kötöző kihúzza a kötelet, és sorban beköti a törzseket a géphez közelebbi végüknél. Aztán félreáll.
5. **Behúzás.** A csörlő a géphez húzza az összes bekötött törzset, a végüket megemeli.
6. **Vonszolás.** A gép a rakodóra megy, mögötte mélyül a barázda. A favágó közben tovább dönt.
7. **Lerakás.** A darabolónál a gép leteszi a törzseket, a daraboló leoldja a kötelet, a gép visszaindul.
8. **Darabolás.** A daraboló 5 m-es rönköket vág, ezek a rakásra gördülnek. Innen a teherautó viszi őket, mint eddig.
9. **Továbbállás.** Ha a mostani álláspontról nincs több elérhető fa, a gép a következőre áll. Ha a vágás elfogyott, a brigád felszáll, a gép hazamegy.

**Állapotfelirat a géplapon:** „A vágásba tart”, „Döntésre vár · 3/5 törzs”, „Bekötés · 2/5”, „Behúzás”, „A rakodóra vonszol · 5,8 m³”, „A rakodó megtelt, ürítésre vár”, „Idényen kívül szünetel”.

**„Brigád indítása” gomb:** processzort küld, mint eddig. Ha nincs szabad processzor, de van szabad vonszoló, azt küldi, és a teherautót is hozzárendeli.

## Szabályok

**Bejárás**
- A gép csak úton és nyomon jár. Ha a vágásból nincs a kötél hatókörén belül nyom, a játék a legközelebbi úttól vagy nyomtól közelítőnyomot nyit odáig, ugyanazzal az eszközzel, amivel a játékos húz. A nyom sávjába eső fák ugyanúgy a rakodóra kerülnek.
- A gép nyitotta nyom ingyenes, de kitaposott állapotból indul (0,3 kopás), ezért hamarabb sárosodik és lassít. Ez az ára annak, hogy nem terveztél nyomot.
- Csak annyi nyílik, amennyi a következő állásponthoz kell. Ha víz vagy épület miatt nem lehet, a gép az elérhető fát viszi ki, és kiírja, mennyi maradt bent.
- A kötél hatóköre 45 m, a géptől a törzs közelebbi végéig. Szabályszerkesztőben állítható.

**Rakomány**
- Egy forduló 7 m³. A gép annyi egész törzset köt be, amennyi ebbe belefér, de egyet mindig, akkor is, ha az egymaga több.
- Akkor indul a bekötés, ha megvan a teli rakomány, vagy az álláspontról nincs több dönthető fa.
- Törzset nem vágnak el az erdőben.
- Ami már a földön fekszik, azt idényen kívül is kihordják. Régi mentésben lehet törzshöz nem köthető fa a vágásban; ezt az utolsó forduló viszi ki 5 m-es rönkként, hogy a vágás befejeződhessen.

**Emberek**
- Vonszolónként három fő: favágó, kötöző, daraboló. A favágó és a daraboló a fűrészes figura, a kötöző a mellényes. A daraboló az első rakománnyal jelenik meg a rakodón.
- Gyalog mennek, kb. 1,4 m/s-mal. A fákat, a fekvő törzset és a gépet kikerülik.
- **Veszélyzóna:** a favágó csak olyan irányba dönt, ahol a dőlés felőli félkörben a famagasság + 5 m-en belül nincs ember vagy gép. A valóságban ez a teljes, kétszeres famagasságú kör. Azzal a 45 m-es kötél mellett a brigád sosem dolgozhatna egyszerre.
- Ha egy fának nincs szabad iránya, a favágó másikat keres. Ha egyiknek sincs, a gép egy csempét hátrál a nyomon, így a várakozás nem ragadhat be.
- A döntés iránya lehetőleg olyan, hogy a törzs egyik vége a nyom felé nézzen. Zárt állományban a korona súrolhatja a szomszéd fákat, mint most a processzornál.
- A csörlőzés alatt senki nem áll a kötél és a törzsek útjában.

**Idő** (alaptempón, a mozdulatok hosszából)

| Munka | Idő |
|---|---|
| Döntés | 9 s + a fa dőlése |
| Gallyazás | 3 fogás × 3,8 s és séta a törzs mellett |
| Bekötés törzsenként | 6,4 s + séta |
| Behúzás | 1 m/s |
| Darabolás vágásonként | 4,2 s |

Becslésem szerint ez kb. 40 s egy fára és 30–40 s egy m³-re, vagyis a brigád három-négyszer lassabb a processzornál. A meglévő „rakodás gyorsasága” szorzó az egész brigádra hat.

**Pénz.** Az ár marad 3000 eFt. Az óradíj 0,1-ről 0,15-re nő a brigád miatt. Cél, amit méréssel kell beállítani: rövid távon (5 csempéig) a vonszoló m³-enként ne legyen drágább a processzor és a forwarder láncánál. A költségbecslés és a szabálykönyv számai kövessék az új munkarendet.

**Meglévő korlátok érvényesek maradnak:** idény és ellátás, gyérítésnél csak a jelölt fák, erdészeti iroda hatóköre, rakodó befogadóképessége, meghibásodás, szerviz, hazahívás. Hazahíváskor a gép leteszi, amit húz, a brigád felszáll. Ha a gép elromlik, a favágó egy rakománnyal előre dolgozik, aztán vár.

**Két vonszoló** dolgozhat egy vágásban. Mindkettőnek saját brigádja van, a kiválasztott fát és törzset lefoglalják.

## Megvalósítási keret

- **Készlet:** a húzott törzs továbbra is `CutLog` darabokból áll (azonos `TreeId`, egymás utáni `Start`). Egy törzsnek rajzoljuk, a darabolás pedig sorban elengedi a darabokat. Így a sarang, a teherautó és a mentés formátuma nem változik.
- **Szimuláció:** új rész-osztály a `ForestryLogistics` mellett. A brigád adatai a vonszolóhoz tartoznak: feladat, hely, irány, eltelt idő, kiválasztott fa, bekötött törzsek. A gép vezetése, kopása, üzemanyaga, forgalmi viselkedése a mostani, szabálygráfokkal együtt. A sarangok közti fordulókat vezérlő gráf (`machine.workflow`) viszont a vonszolóra nem érvényes többé.
- **Rajz:** a figurák mozdulatait a szimuláció feladata és ideje választja ki. A kidöntött, még gallyas fa rajza megvan (`HarvestedTree`), azt kell a favágóhoz kötni. A `WinchLoad` kapja meg az útba eső álló fákat akadálynak, és a kötöző kezében lévő kötélvéget. A rakás mögötti oszlop és csiga kikerül.
- **Modellek:** a négy `man-*.glb` a játék `Assets/Models` mappájába kerül (saját készítés, közölhető). Ha hiányoznak, a munka figurák nélkül is megy.
- **Régi mentés:** betölthető. A sarangtól sarangig járó vonszoló leteszi, ami nála van, és hazamegy; erről üzenet szól.
- **Érintett helyek:** küldés a térképen, fuvarlista (a vonszoló kikerül belőle), géplap, brigádgomb, mozgáspróba a szerkesztőben, forgalmi próbapálya, költségbecslés, szabálykatalógus, README, `erdei-daruk`, `vehicle-depot-design`, `ismert-hibak`.
- **Teljesítmény:** tíz látható brigád (30 ember) legfeljebb 3 ms képkockánként. Távolról az emberek nem rajzolódnak.

## Lépések

Mindegyik végén játszható és tesztelt állapot van, és készül egy rövid film.

1. **Küldés és bejárás:** célválasztás, nyomnyitás, álláspont, rakodó, okok kiírása.
2. **Favágó:** döntés, gallyazás, veszélyzóna, mentés. A törzsek a földön maradnak.
3. **Kötöző és csörlő:** bekötés, behúzás, egész törzsek vonszolása.
4. **Rakodó:** leoldás, darabolás, rakásra gördülés, teli rakodó.
5. **Beillesztés:** brigádgomb, két vonszoló, idény és hazahívás, költség beállítása, teljesítmény, dokumentáció.

## Ellenőrzés

- Kis vágás nyom nélkül: egy parancs után minden jelölt fa a rakodóra kerül, és a térfogat m³-re egyezik a készlettel.
- Ugyanez rajzolt nyommal: a játék nem nyit újat.
- Gyérítés: jelöletlen fa állva marad (a gép nyitotta sávot kivéve).
- Mentés és visszatöltés minden munkaszakasz közepén ugyanazt az eredményt adja.
- A veszélyzónában döntéskor sosincs ember vagy gép, és olyan vágás sem áll le, ahol minden fa a gép közelében van.
- Két vonszoló egy vágásban nem kap össze ugyanazon a fán, és nem áll le.
- Régi mentés betöltése dolgozó vonszolóval.
- A teljes tesztcsomag, és filmen: senki nem lóg bele semmibe.

## Kockázatok

- **Hosszú törzs a rakodón.** Egy 20–25 m-es törzs túllóg a 15,6 m-es csempén. A gép ezért a rakás mellett, az úttal párhuzamosan teszi le. Új rakodónál a játék olyan helyet keres, ahol ehhez van szabad sáv. Régi, szűk rakodónál a törzs vége fák közé lóghat; ezt a 4. lépésben, filmen kell megnézni.
- **Gyérítés sűrű állományban.** A behúzott törzs álló fának ütközhet. A bekötés a szabad vonalban fekvő törzset veszi előre, a többit a kötélfizika vezeti el a fa mellett.
- **A rakásra gördülés egyszerűsítés.** A valóságban a gép tolólapja vagy rakodó rendezi a rönköket.
