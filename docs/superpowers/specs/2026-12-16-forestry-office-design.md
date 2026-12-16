# Erdészet, bekötött részlet, részletstatisztika, buldózer és útlátvány

A részletek ma „lebegnek”: nincs térbeli oka annak, hol és mennyit lehet gazdálkodni. A városépítő játékokban az út és a szolgáltatóépület hatóköre adja ezt a feszültséget. Ezt vesszük át. Az erdészet épület, erdészei terepjáróval, az úthálózaton jutnak el a részletekhez, és a gépi munka csak az ő előkészítésük után indul. A részleteket a játék a termőhely alapján javasolja, a játékos dönt. A részlet adatlapja a mért múltat és az előrejelzést is mutatja. Az építést egy azonnali bontóeszköz és típusonként jól megkülönböztethető utak, vasút segíti.

## Döntések (a felhasználótól)

| Kérdés | Döntés |
|---|---|
| Mi az erdészet? | Épület. Úton éri el a részleteket. |
| Hatótáv vagy kapacitás? | Mindkettő, erdészekkel. |
| Elvont vagy látható erdészek? | Látható erdészek terepjáróval. |
| Részletkijelölés | A játék javasol, a játékos dönt. |
| Görbék | Múlt és előrejelzés is. |
| Buldózer | Azonnali bontás, a kivágott fa sarangra kerül. |
| Út és vasút | A típusok alig különböznek, a vasút egyszerű: látványban szét kell választani őket. |

## Célok, nem célok

**Célok.** Az erdészet nélküli birtokon nem lehet erdészeti munkát kiadni (ha a pálya ezt kéri). Egy új út szó szerint megnyit egy erdőt. A túlterhelt erdészet látható sorban áll. A részlet adatlapjáról eldönthető, mi a következő teendő és miért. Az építést nem állítja meg egy fa vagy egy üres sarang.

**Nem célok.** Erdészi képzettség, személyes tulajdonságok. Folyamatosan újraosztódó zónák. A teljes szimuláció előrefuttatása az előrejelzéshez. Íves, spline-alapú utak (a háló csempés marad).

**Anticélok.** A régi mentések és a meglévő próbák (malmi megrendelés, fuvar, tölgyes forduló) nem romolhatnak el. Az erdészet nem lehet olyan kötelező akadály, ami egy régi pályát játszhatatlanná tesz.

## Megközelítések

1. **Elvont kapacitás az erdészetben** (sor és szám, jármű nélkül). Olcsó, de az út csak számításként hat. Elvetve a felhasználó döntése szerint.
2. **Látható erdészek a meglévő flottajármű-rendszeren** (választott). Az erdész terepjárója a rönkszállító útkeresőjét és járműrendszerét használja, a parancs pedig a meglévő determinisztikus parancssoron keresztül fut le, amikor az erdész megérkezett és végzett. Kevés új mozgó rész, a mentés és visszajátszás változatlan logikával működik.
3. **Teljesen új ügynökrendszer** (saját mozgás, saját útvonal). Rugalmas, de megkettőzné a forgalmi és útvonal-logikát.

## 1. rész – Erdészet és erdészek

**Épület.** Az Épít menüben „Erdészet” eszköz, 2×2 alaprajz, ugyanazokkal a helyfeltételekkel, mint a telephely (sík, száraz, szabad, útkapcsolat). Építési ár és kezdő erdészlétszám a hangolásban (`ForestryOfficePrice`, `ForestryOfficeForesters` = 2). Egy erdész felvehető a panelről (`ForesterHirePrice`), legfeljebb `ForestryOfficeMaxForesters` = 5. Havi bér erdészenként (`ForesterWagePerMonth`), a futó költségek között könyvelve.

**Kötelező-e?** Új hangolás: `ForestryOfficeRequired` (0/1, alapértéke 0, hogy a régi pályák és próbák változatlanok maradjanak). Az erdészeti munka akkor megy az erdészen át, ha ez 1, *vagy* a birtokon már áll legalább egy erdészet. A nyitópálya projektje 1-re állítja.

**Bekötött részlet.** Bejárat: hálózati csempe (út vagy közelítőnyom), amely a részletben van vagy élszomszédos vele. Egy részlet bekötött, ha valamelyik erdészet útkapcsolatától van útvonal egy bejáratig, és a becsült menetidő legfeljebb `ForesterReachMinutes` (alap 20 játékperc). Állapotok: *Bekötve* (erdészet neve, távolság), *Túl messze*, *Nincs útkapcsolat*. Az erdészek a rönkszállító útvonaltervezőjét és járható felszíneit használják (aszfalt, makadám, földút; közelítőnyomon a bejáratig).

**Munkafolyamat.** Ha az erdészet érvényes, a részletparancs (telepítés, ápolás, gyérítés, véghasználat, kerítésépítés és -javítás, tervlépés kiadása) nem fut le azonnal, hanem *erdészi munkává* válik a legközelebbi bekötött erdészet sorában. A munka eltárolja az eredeti parancsrekordot. Egy szabad erdész terepjárón kimegy a bejárathoz, `ForesterWorkHours` (alap 4 játékóra) munkaidőt tölt el, ekkor az eredeti parancs a parancssoron át lefut, ugyanúgy, mint eddig azonnal, majd visszamegy. Ha a parancs az érkezéskor elutasul (idény, változott állomány), az ok a naplóba kerül, a munka lezárul. Évente egyszer minden bekötött részlet *felmérést* kap (statisztikai pont, 3. rész). A felmérés kézzel is kérhető.

**Nem bekötött részlet.** Az erdő tovább él. A munkagombok inaktívak, mellettük az ok és a teendő: „Nincs útkapcsolat · építs utat az erdészettől”.

**Felület.** Erdészet panel: erdészek és állapotuk (bent / úton / dolgozik / hazafelé), sor a várakozási idővel, felvétel gomb, bér. A részlet adatlapján az állapotsor. A Megfigyel menüben „Erdészeti lefedettség” réteg színezi a részleteket (zöld, sárga, piros). A terepen a terepjárók látszanak, kiválasztáskor a céljukkal együtt. Túlterhelésnél naplósor: „Az Északi erdészetnél 4 munka vár, átlagosan 2 hónapja.”

**Mentés.** Erdészetek, erdészek (állapot, jármű, aktuális munka, hátralévő munkaidő) és a sor a logisztikai mentésben. A régi mentésben nincs erdészet.

## 2. rész – Részletjavaslat

A Gondoz → Erdőrészlet alatt „Részletek javaslata”: a játékos téglalapot húz, a játék a szabad (részlethez nem tartozó) csempéket foltokra bontja. Egy foltba azok a szomszédos csempék kerülnek, amelyeknek azonos a termőhelyi osztálya (talajnedvesség három osztályban, lejtés két osztályban, a legalkalmasabb fafaj) és az állományuk (domináns fafaj, korosztály, vagy üres). A `CompartmentSuggestMinTiles`-nál (alap 6) kisebb foltok a leghosszabb közös határú szomszédba olvadnak. Minden folthoz rövid indoklás („nedves, sík · tölgy alkalmas”), javasolt fafaj és bekötési állapot tartozik. A játékos foltonként elfogad vagy elvet, két foltot összevonhat. Az elfogadott folt a meglévő részlethatár-paranccsal kerül be. Ahol nincs útkapcsolat, a javaslat a legrövidebb földútbekötést jelzi; az útépítés terve innen nyitható.

## 3. rész – Részletstatisztika és előrejelzés

**Mért pontok.** Felméréskor a részlet kap egy pontot: év, átlagmagasság (m), átlagos mellmagassági átmérő (cm), élőfakészlet (m³/ha), körlap (m²/ha), törzsszám (db/ha), egészség (átlagos vitalitás, 0–1), sérült fák aránya. A pontok mentésre kerülnek. Erdészet nélküli játékban a felmérés évente automatikusan történik.

**Előrejelzés.** Fafajonkénti Chapman–Richards növekedés: `H(t) = Hmax·s·(1 − e^(−k·t))^p`, ahol `s` a termőhelyi alkalmasság. A görbét az utolsó mért pontra illesztjük (a mért és a modell aránya szorzóként öregszik ki). Az átmérő hasonlóan, a sűrűség lassító hatásával. A készlet `G·H·f` (alaki tényező fafajonként). A görbe 40 évre előre fut. A „gyérítéssel” ág a javasolt körlapkivétellel indul, és a felszabadult növőtér miatt gyorsabb átmérő-növekedéssel számol.

**Javasolt művelet.** Egyszerű szabálylánc, sorrendben: egészség < 0,5 → egészségügyi termelés; kor ≥ érettségi kor → véghasználat; fiatalos és sűrű → ápolás; relatív sűrűség (körlap / fafajra jellemző maximum) > 0,7 → gyérítés ~ (sűrűség − 0,55) aránnyal; egyébként „nincs teendő, következő felmérés: év”. A kártya indoklást ír, és közvetlenül kiadja a munkát.

**Felület.** A részlet adatlapján négy kis görbe (magasság, átmérő, készlet, egészség). A múlt folytonos, az előrejelzés szaggatott, a „gyérítéssel” ág második színnel.

## 4. rész – Buldózer

Épít → Bontás (B). Kattintás egy elemre vagy téglalap húzása. Szűrők: utak, vasút, épületek (telephely, erdészet), sarangok, fák. Előnézet: agyagszínű sraff, darabszám és költség („3 fa · 1 sarang · 2 útcsempe · 14 eFt”). Felengedéskor azonnal lefut. A kivágott fa a legközelebbi út menti sarangra kerül, vagy ott keletkezik új sarang (az útépítés meglévő levágási szabálya szerint). Megerősítést kér, ha rakott sarangot, működő üzemet vagy futó fuvar útvonalát érinti. Malmot és ipari üzemet nem bont. Bejegyzett részletben a bontás nem számít gyérítésnek, a naplóban külön tétel.

*Változás a beszélgetéshez képest:* a visszavonást (Ctrl+Z) kihagytuk, mert a szimuláció determinisztikus parancssora nem tud parancsot visszavenni. A kockázatos esetekre a megerősítés véd.

## 5. rész – Út- és vasútlátvány

| Típus | Szélesség | Látvány |
|---|---|---|
| Aszfalt | széles | sötétszürke burkolat, fehér szélső vonal, szaggatott középvonal, keskeny kavicsos padka |
| Makadám | közepes | világos kőszórás pöttyözött mintával, domború keresztmetszet, füves útszél |
| Földút | keskeny | barna talaj két keréknyommal és füves középsávval |
| Közelítőnyom | legkeskenyebb | vályús, sáros nyom, gallyakkal |

A kopás típuson belül marad (kátyú, fakulás), a típus a vonalakról és a mintáról messziről is felismerhető. A vasút: zúzottkő ágyazat, keresztaljak, két sín; távolról az ágyazat és egy sötét sávpár. Az útépítő eszközben a típusválasztó gombok ikonnal és egységárral, előnézetben a választott típus mintájával.

## Megvalósítás sorrendje

1. Erdészet, erdészek, bekötés, kapuzás, panel, mentés, próbák.
2. Felmérési pontok, előrejelzés, javasolt művelet, görbék.
3. Részletjavaslat.
4. Buldózer.
5. Út- és vasútlátvány.

Mindegyik külön commit, saját egységpróbákkal. A meglévő próbák mindegyik lépés után zöldek maradnak.

## A kivitelezőre hagyva

Pontos panelelrendezés, a terepjáró modellje (első változatban a meglévő könnyű járműmodell kisebb, zöld változata), a színek a meglévő `HudTheme` és `SelectionStyle` palettájából, a Chapman–Richards paraméterek a fafajprofilokból becsülve.

## Eltérések a megvalósításban

- **Bér:** óradíjként (`ForesterWagePerHour`, eFt/jármű-óra) könyveljük, mert a futó költségek tickenként nőnek.
- **Nyitó pálya:** a `ForestryOfficeRequired` a nyitó pályán egyelőre 0 maradt. Az első erdészet felépítése így is bekapcsolja a felügyeletet. A kötelezővé tétel a nyitó pálya küldetéseit és ujjlenyomatát is érinti, ezért külön döntés.
- **Részletjavaslat:** a teljes szabad erdőre készül, nem húzott téglalapra. A legkisebb foltméret az eszköz csúszkája (alap 6), nem hangolási érték. A foltokat talaj (termékenység × nedvesség), domináns fafaj és 20 éves korosztály szerint képezzük. Összevonás és útbekötési javaslat nincs; a hiányzó kapcsolatot a lista és a térképi körvonal színe jelzi.
- **Buldózer:** téglalap húzásával dolgozik. Szűrők: fák, utak, nyomok, üres sarangok, erdészetek. A vasutat, a telephelyet, az üzemeket és a rakott sarangot nem bontja, ezeket az összegzés felsorolja. Megerősítést kér, ha utat, erdészetet vagy legalább 20 m³ álló fát érint. Ára `BulldozeCostPerTile` (alap 40 eFt/csempe).
