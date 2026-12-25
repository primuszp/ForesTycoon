# Erdőfeltárás: három szállítási szakasz, rakodókkal összekötve

2026-12-25 · a [hálózat-játékhurok terv](../../halozat-jatekhurok-terv.hu.md) folytatása; a [fuvarszervezés](2026-12-24-fuvarszervezes-design.md) kör kihagyott tételét (gépek mérlege) is pótolja.

## Szándék

A fának három különböző úton kell kijutnia az erdőből, és mindegyiken más gép a jó. A processzor kivágja a fát, és rövid távon maga is kiviszi. A forwarder (kihordó) hosszabban visz, de nagyon hosszan már nem. A teherautó terepen rossz, úton jó. A játékban ma ez a munkamegosztás nem látszik és nem is működik: a brigád processzora hord mindent, a forwarder áll, a teherautó a közelítőnyomra is bemegy. A cél, hogy a lánc az erdőfeltárás elvei szerint álljon össze, és a játékos a hálózat építésével döntsön arról, melyik gép mekkora távon dolgozik.

## Az elvek (Kosztka, Péterfalvi)

Forrás: Kosztka M.: *Erdőfeltárás a természetközeli, többcélú, többtulajdonosú erdőgazdálkodás feltételei között* (Sopron, 2000; lektor Péterfalvi J.) és a *Segédlet erdészeti utak tervezéséhez* (MMK, 2015; témavezető Péterfalvi J.). A zárójelben a fejezet.

1. **Három szakasz** (Kosztka 5.2, 9.1): *közelítés* a termőterületen, *kiszállítás* időjárásfüggő pályán, *szállítás* időjárástól független pályán. A közelítés fajlagos költsége a legnagyobb, a forgalma a legkisebb, ezért a feltárás ezt a szakaszt rövidíti.
2. **Három hálózati szint** (9.1): fő feltáróhálózat (feltáróutak), mellék feltáróhálózat (kiszállítóutak), finom feltárás (közelítőnyom, épített közelítőnyom, kötélpálya). A kiépítés színvonala a forgalommal arányos.
3. **Rakodók kötik össze a szakaszokat** (9.2). Minden átrakás idő és pénz, ezért szakaszt össze lehet vonni, de csak két szomszédosat. Terepi géppel burkolt úton hosszan szállítani ugyanúgy hiba, mint közúti autóval a termőterületre menni.
4. **Pálya vagy vontatás** (6.2.2): az olcsó vontatást drága pálya adja. Pályát addig érdemes építeni, amíg a terepi mozgatás fajlagos költsége nagyobb, mint az úti szállítás és az útépítés fajlagos költségének összege; ez a kihozott fatömegtől függ.
5. **Nincs egyetlen optimális útsűrűség** (8.2): feltárási egységenként egyensúly. Viszonyítás: Magyarország 8,86 fm/ha, Ausztria 30–60 fm/ha.
6. **Útosztályok** (9.3.1.1, Segédlet 1.2.5): I. osztályú feltáróút 25 000 m³/év fölött, két sáv, egész évben járható; II. osztályú 5 000–25 000 m³/év, egy sáv kitérőkkel (300–500 m-enként); kiszállítóút tervezési sebesség nélkül („akár lépésben"), 3,5–4 m korona, földút vagy javított földút, forgalma a fahasználat idejére esik.
7. **A közelítőnyom nem út** (9.3.1.2): a termőterület része, a közelítőeszközé. A nyom és az út csatlakozását úgy kell kialakítani, hogy felső rakodó is legyen (Segédlet 1.3).
8. **Lejtő** (9.3): 25% alatt a kerekes gép szabadon jár, 25–45% között épített közelítőnyom kell, 45% fölött kötélpálya.

## Mit talált a felmérés

| Elv | A játék ma |
|---|---|
| Három szakasz, három gép | A brigád processzora vág és maga hord a sarangig; a forwardert a brigád nem használja, és csak sarangról sarangra tud hordani a hálózaton. |
| A nyom a gépeké, az út az autóé | A teherautó a közelítőnyomon is jár (lassan). A gépnek a földút lassabb (0,8), mint a nyom (1,0). |
| Rakodó köti össze a szakaszokat | Egyféle sarang van, út vagy nyom mellett, ingyen. Nem látszik, melyik erdei rakás és melyik úti rakodó. |
| A közelítés a legdrágább, ezt rövidítjük | Sehol sem látszik távolságfüggő költség. A gépeknek nincs mérlege, a gépidőnek nincs ára (csak üzemanyag és kopás). Az évzáró fm/ha-t mutat, átlagos közelítési távolságot nem. |
| Útosztály a forgalom szerint | A három burkolat megvan (aszfalt 650, makadám 200, földút 70 eFt/csempe), a földút és a nyom egysávos. Forgalmi tanács nincs. |
| Lejtőhatárok | Nincs lejtőhatár. Az állományban a gép nem károsít talajt. |

A mostani hangolásból számolt fajlagos menetidő (oda-vissza, m³-re és csempére; 1 csempe ≈ 15,6 m):

| Gép | Rakomány | s / m³·csempe | Átrakás, s/m³ |
|---|---|---|---|
| Processzor | 3 m³ | 1,48 | 3,8 (lerakás) |
| Forwarder | 14 m³ | 0,30 | 6,4 (fel- és lerakás) |
| Teherautó, földúton | 25 m³ | 0,12 | 1,8 |
| Teherautó, makadámon / aszfalton | 25 m³ | 0,07 / 0,05 | 1,8 |

A hatótávok tehát a számokban már benne vannak: a forwarder beiktatása 6,4 s/m³ átrakásba kerül és csempénként 1,18 s/m³-t hoz, vagyis nagyjából **5 csempe (80 m) fölött** éri meg. Ami hiányzik: a lánc, amely ezt kihasználja, és a felület, amely megmutatja.

## Gépadatok a szakirodalomból (2026-12-25)

| Gép | Mit tud | Meddig gazdaságos | Költség | Forrás |
|---|---|---|---|---|
| Harveszter (processzor) | Dönt, gallyaz, darabol; 20–30 m³/gépóra gyérítésben, tarvágásban ennél több. Nem hordógép. | A nyomról 10 m körüli gémkinyúlással dolgozik; a harveszteres közelítőnyomok 20–30 m-re futnak egymástól. | kb. 81 USD/gépóra (USDA CTL-mérés), új gép 500 000 EUR fölött; 3–11 EUR/m³ | USDA; Horváth A. L. 2010; MDPI Forests |
| Forwarder (kihordó) | 10–15 t rakomány; 500 m átlagos távon 16–23 m³/gépóra, +200 m kb. −6%; 1 780 m-en 10 m³/gépóra | kb. 600 m-ig, elszórtan 1 200 m-ig; optimális úttávolság 600–740 m | kb. 53 USD/gépóra; 2,55–6,72 EUR/m³ | Cadei és mtsai 2020; Ghaffarian és mtsai 2007; Lakehead |
| Vonszoló (csörlős, markolós) | Hosszúfát húz | kb. 300 m-ig | — | Lakehead |
| Rönkszállító teherautó | kb. 27 t rakomány; a sebességet az ív és a burkolat érdessége szabja meg | Úton korlátlan; a rakodás és a várakozás állandó költség | A költség egy része állandó (törlesztés, biztosítás), más része távfüggő | BBER 2023; Svensson–Fjeld 2016 |

Az átlagos közelítési táv az úttávolság negyede (FAO). Magyar mért Ft/m³ adatot forwarderre nem találtam; a hazai források a harveszter teljesítményét és a nyomtávolságot adják meg.

**A játékban.** A térkép és az idő sűrített (egy csempe 15,6 m, a pálya 1 km), ezért a valós méterek nem vihetők át egy az egyben; az arányokat vittem át. A gépidő ára: processzor 0,30, forwarder 0,20, teherautó 0,15 eFt/jármű-s (a 81:53 arány szerint). Ezekkel a szabálykönyv „Gépidő ára és gazdaságos hordási táv" bejegyzése számolja:

| | Érték a kezdő hangolással |
|---|---|
| A forwarder megéri a rakástól | 3,2 csempe (50 m) fölött |
| Processzor hordása 10 csempén | 9,0 eFt/m³ |
| Forwarder kihordása 10 / 30 csempén | 3,2 / 5,7 eFt/m³ (a fa árának 3–6%-a, az irodalmi 2,55–6,72 EUR/m³ sávjában) |
| Teherautó 30 csempén makadámon | 0,6 eFt/m³ (üzemanyag nélkül) |
| Kiszállítóút / makadámút megtérül | 383 / 1 523 m³ fa után csempénként |

Egy teljes brigádmunkán (18,9 m³, út melletti vágás) a gépidő árával a futó költség 274 eFt az 1 814 eFt bevételből (15%).

**Próbajáték egy évig, 137 m³-es állomány 18 csempére az úttól (2026-12-25).**

| Munkarendszer | Behozott fa | Költség a bevételhez |
|---|---|---|
| Brigád, a nyom az állomány közepéig ér (processzor → erdei rakás → forwarder → felső rakodó → teherautó) | 107 m³ + 25 m³ a rakodón | 66% |
| Brigád, a nyom csak az állomány széléig ér | 75 m³ | 69% |
| A processzor maga hord az üzembe | 42 m³ | 89% |

A mérés két hibát hozott ki, mindkettő javítva: a processzor az ideje felében arra várt, hogy a még úton lévő forwarder „befejezze a rakodást" (most csak a rakás 3 csempés körzetében adnak utat egymásnak, és a forwarder egy csempével a rakás előtt várja ki a processzor lerakását); a várakozó gép is fizette a gépidőt. A brigád szól, ha a processzor átlagos hordása a rakásig 4 csempénél hosszabb.

## Célok

### 1. kör — Három szakasz a brigádban

1. **Terel, nem tilt.** A játék az irodalmi munkarendszert kínálja fel és azt teszi olcsóvá; a játékos kézi megbízással mást is kérhet, csak drágább lesz.
   - A teherautó kézi megbízással továbbra is bemehet közelítőnyomra (lassan, nagy kopással, a nyomot rongálva, mint ma). A brigád magától nem küldi oda.
   - A processzor kézi megbízással az üzemig is elviheti a rönköt (új: a processzor lerakodási célja üzem is lehet). 3 m³-es rakománnyal ez nagyon drága; a becslés és a mérleg megmutatja.
   - Tiltó üzenet egyik esetben sincs; a megbízás visszajelzése kiírja a várható eFt/m³-t és az olcsóbb láncot (a 2. körtől számmal, az 1. körben szöveggel).
2. **Kétféle sarang, új mentésmező nélkül.** *Felső rakodó*: van úti dokkja, a teherautó úton éri el. *Erdei rakás*: csak nyom mellett áll. A fajta a terepből számolódik (a sarang hálózati dokkjai között van-e útcsempe), a felületen a sarang neve mutatja. A vasúti rakodó sarangja marad, ami volt.
3. **A brigád a hálózatból rakja össze a láncot.**
   - Ha a vágáshoz legközelebbi sarangszél **út mellett** van: processzor → felső rakodó → teherautó (két szakasz összevonva, mint ma).
   - Ha **nyom mellett** van: processzor → erdei rakás; a brigád felső rakodót tesz (vagy újrahasznál) oda, ahol a nyom az útba torkollik, és szabad forwardert küld az erdei rakás és a felső rakodó közé (a meglévő `AssignForwarderWork` sarang → sarang megbízással, nem `TimberHaulOrder`-rel); a teherautó a felső rakodót hordja.
   - A torkolat a forwarder hálózati útján az első útcsempe; a felső rakodó az ehhez legközelebbi sarangnak alkalmas csempe az út mentén. Ha 8 csempén belül nincs ilyen, a brigád nem indul, az üzenet helyet kér az út mellett.
   - Nincs szabad forwarder: a processzor dolgozik, a fa az erdei rakáson marad, az üzenet megmondja, mi hiányzik; a „Brigád indítása" később ugyanúgy pótolja, mint ma a teherautót.
4. **A földút a kiszállítóút.** A felületen „Kiszállítóút (földút)" néven; erdei gépnek ugyanolyan gyors, mint a nyom (0,8 → 1,0, csak a gépekre; a teherautó útköltsége nem változik).
5. **Figyelmeztetés hosszú processzoros hordásra.** Ha a vágás közepe és a sarang között a processzor útja 5 csempénél hosszabb, a brigád üzenete kiírja a távot, és azt, hogy közelebb húzott nyom vagy út rövidítené. Nem tiltás.
6. A Kitermelés súgószövege azt írja, ami történik (ma forwardert említ, miközben a processzor hord).

### 2. kör — A költség látszik

7. **Üzemóra-költség (kész, 2026-12-25).** Processzor, forwarder és teherautó munkaidejének ára van (kezelő és amortizáció), géptípusonként egy hangolható érték; a futó költségek közé könyvelődik. Akkor jár, amikor a gép halad, dönt vagy rakodik; a várakozás ingyenes (a próbajáték szerint a rakodónál álló teherautó és a rakásra váró forwarder fizetése a játékost büntette olyasmiért, amit nem ő irányít). Kezdőérték: processzor 0,5, forwarder 0,3, teherautó 0,2 eFt/jármű-s — *az én becslésem*, a 10 éves próbajátékhoz kell igazítani (lásd Ellenőrzés).
8. **Gépek mérlege (kész, 2026-12-26).** A „Járatok eredménye" listában a processzor és a forwarder is sort kap: idei m³, átlagos hordási táv (m), költség eFt/m³ (üzemanyag, javítás, szerviz, üzemóra). Bevétele nincs, „közelítés" felirattal áll, ahogy a gyűjtőjárat. A gép saját mérleget kap (a `HaulLedger` mintájára, távval kiegészítve), a gépköltség könyvelése ehhez gépazonosítót visz; az évzáró „Fuvar eredménye" sorába nem számít bele.
9. **Becslés a brigád indításakor (kész, 2026-12-26; egy sorban, légvonalban mért szakaszokkal).** Az üzenet három sorban kiírja a láncot: szakasz, gép, táv, várható eFt/m³, alatta az összeg a fa árához mérve. Egy tiszta függvény adja (gépfajta, táv, burkolat → eFt/m³), amely üzemanyagot és üzemórát számol sík, ép pályán; a javítás, a lejtő, a keréknyom és a várakozás csak a mérlegben jelenik meg.
10. **Évzáró (kész, 2026-12-26).** Új sor a Feltártság mellett: **átlagos közelítési távolság** (m), a gépek mérlegéből, m³-rel súlyozva.

## Nem cél (későbbi körök, ebben a sorrendben javaslom)

- Lejtőkategóriák (25% / 45%), épített közelítőnyom, kötélpálya.
- A földút időjárási lezárása, olvadási korlátozás.
- Útosztály-tanács a szakasz éves forgalmából (5 000 és 25 000 m³/év), kitérők és fordulók.
- Talajkár az állományban, nyomon kívüli mozgás büntetése.
- A nyom- és útelőnézetben a közelítési távolság várható változása.
- A teherautó apró fuvarjai (`loading.depart`): a forwarder 14 m³-es adagjai várhatóan javítanak rajta; a 2. kör mérése után döntünk.

## Ami kudarc lenne

- Régi mentés nem tölt be, vagy egy benne lévő megbízás (például teherautó nyom melletti sarangra) a kör után nem működik tovább.
- A játék megtilt valamit, ami eddig ment: teherautó a nyomon, processzor hosszú hordása. A rossz választás drága legyen, ne lehetetlen.
- A brigád egy kattintásra ezután nem indul el ott, ahol eddig elindult (kezdő gépudvar: egy processzor, egy forwarder, egy teherautó).
- A birtok a kezdő felállással veszteségessé válik az üzemóra-költségtől.
- A becslés sík, ép pályán 15%-nál jobban eltér attól, amit a mérleg ugyanarra a munkára üzemanyagból és üzemórából könyvel.

## Megkötések

- A meglévő rendszer marad: `TimberStack`, a forwarder sarang → sarang megbízása, `HaulLedger`, a szabálygráfok. Új gépfajta, új építmény nem készül.
- Új mentésmezők elhagyhatók (`WhenWritingDefault`); a sarang fajtája nem mentett adat.
- A szimuláció a `ForesTycoon.Simulation`-ben, a lista és az üzenetek a `ForesTycoon/UI` és `ForesTycoon/App` alatt; a felület magyar.
- Célzott tesztek `--filter`-rel; `dotnet build -c Release -warnaserror` és `--smoke-test` hibátlan.

## Megközelítések

**A. Csak megmutatni.** A lánc marad (a processzor hord), a gépek mérleget és üzemóra-költséget kapnak. Olcsó, de a forwarder továbbra is áll, és a teherautó a nyomon jár: az elvek 1., 3. és 7. pontja nem teljesül.

**B. Három szakasz, rakodókkal — ezt választom.** A brigád a hálózat alapján beiktatja a forwardert és a teherautót úton tartja, a sarang kétféle; kézi megbízással minden más is megy, drágábban; utána a költség láthatóvá válik. Szinte mindent meglévő részből rak össze (a forwarder ma is hord sarangról sarangra), és a hatótávok a mostani számokból adódnak, nem kemény tiltásból. A játékos döntése az lesz, amit Kosztka leír: nyomot húzok (olcsó, a forwarder hosszan hord), vagy utat építek közelebb (drága, de a teherautó veszi át).

**C. Teljes feltárási szimuláció.** B, plusz lejtőhatárok, kötélpálya, időjárási útlezárás, forgalom szerinti útosztály, kitérők. A leghűbb, de több független rendszer egyszerre; a „Nem cél" lista ezeket külön körökre hagyja.

Kemény tiltást (a processzor nem mehet 80 m-nél messzebb, a teherautó nem mehet nyomra) nem alkalmazunk: az elv költségről szól, és a megrendelő döntése (2026-12-25), hogy a játék tereljen, ne korlátozzon.

## A kivitelezőre marad

- Az üzenetek pontos szövege és a mérlegsorok elrendezése a meglévő lista mintájára.

## Ellenőrzés

- **Próbák:** (1) nyom melletti vágásnál a brigád erdei rakást, felső rakodót, forwardert és teherautót állít, és a fa megérkezik az üzembe; (2) út melletti vágásnál nincs forwarder; (3) kézi megbízással a teherautó nyom melletti sarangot is hord, és a processzor üzembe is lerak; (4) nincs szabad forwarder: üzenet, a fa az erdei rakáson marad; (5) a költségfüggvény a kezdő hangolással 3 csempén a processzort, 10 csempén a forwarderes láncot adja olcsóbbnak; (6) mentés–visszatöltés után a gépek mérlege azonos; régi mentés betölt.
- **Próbajáték:** a 10 éves bot a kettős gerincen. Mérce: a legutóbbi 544 m³ és +19 503 eFt; a kör után a leszállított fa ne legyen kevesebb, az eredmény maradjon pozitív. Az üzemóra-költséget ehhez igazítjuk.
- Fordítás figyelmeztetés nélkül, füstpróba hibátlan.
