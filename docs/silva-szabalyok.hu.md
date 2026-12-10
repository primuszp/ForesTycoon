# SILVA szabályai – kivonat a ForesTycoon szabálygráfjaihoz

## Forrás és jogi helyzet

- **Elsődleges forrás:** Pretzsch, Biber, Ďurský (2002). *The single tree-based stand simulator SILVA.* Forest Ecology and Management 162:3–21. A cikk zárt, nem tudtam letölteni.
- **Amit ténylegesen olvastam:** Vospernik, Monserud, Sterba (2010). *Do individual-tree growth models correctly represent height:diameter ratios of Norway spruce and Scots pine?* Forest Ecology and Management. Ez nyílt hozzáférésű (CC BY-NC-ND 3.0), és az 1–4. táblázata közli a SILVA részmodelljeinek **képletalakját**. Lelőhely: PMC2987550.
- **Együtthatókat egyik forrás sem közöl.** A fajonkénti értékek Pretzsch és Kahn (1998) zárójelentésében, illetve Pretzsch (2001) munkájában vannak, és egyik sem érhető el szabadon.
- **Jogi helyzet:** egy egyenlet matematikai alakja nem áll szerzői jogi védelem alatt, ezért saját kóddal és saját, hangolt együtthatókkal szabadon újraírhatjuk. A cikk szövegét és a táblázatait nem másoljuk be a játékba.

Időlépés a SILVA-ban: **5 év**. Mértékegységek: dbh cm-ben, h m-ben, ih m/5 évben, bai cm²/5 évben.

## 1. Termőhelyi potenciális magasság (felsőmagasság-görbe)

```
h100(age) = A · (1 − e^(−k·age))^p              (Chapman–Richards)
ihPot     = h100(age + 5) − h100(age)
```

`A`, `k` és `p` nem fafajállandók: a SILVA a termőhelyi tényezőkből számolja őket (hőösszeg, csapadék, tápanyag, víz). A pontos függvény Pretzsch és Kahn (1998) munkájában van, ezt **nem találtam meg**.

## 2. Magasságnövekedés = potenciál × versengési módosító

```
ih = ihPot · a5 · (1 − e^(−a0·csa)) · e^(−a4 · (1+KMA)^a1 · (1+NDIST)^a2 · (KKL + a3·ΔKKL))
```

- `csa`: a koronafelület (m²). Minél nagyobb a korona, annál többet tud megvalósítani a fa a potenciáljából; a tényező telítődő görbét követ.
- `KKL`: fénykúpos versengési index (lásd a 5. pontot).
- `ΔKKL`: a KKL változása egy gyérítés előtt és után. Ezzel kap a fa felszabadulási választ.
- `KMA`: a tűlevelűek részaránya a teljes koronafelületből, azaz a keverék hatása.
- `NDIST`: a versengés súlypontjának vízszintes távolsága a törzstől. Azt méri, mennyire egyoldalú a nyomás.

## 3. Átmérő- és körlapnövekedés

```
idPot = a0 · (1 − e^(−a1·dbh))^a2 · a1 · a2 · e^(−a1·dbh)          (a Chapman–Richards-görbe deriváltja)
bai   = baiPot · ESTO · a5 · (1 − e^(−a0·csa)) · e^(−a4 · (1+KMA)^a1 · (1+NDIST)^a2 · (KKL + a3·ΔKKL))
```

- A potenciált a mért növekedés **95. percentilise** adja minden dbh-osztályban, vagyis egy szabadon álló, azonos méretű fa növekedését.
- `ESTO`: a termőhelyi változók összevont szorzója.
- A versengési módosító **ugyanolyan alakú**, mint a magasságnál, csak más együtthatókkal.

## 4. Korona

```
cb = h · (1 − e^(a0 + a1·(h/dbh) + a2·dbh))          koronaalap (m)
cw = e^(a0 + a1·ln(dbh) + a2·h + a3·ln(h/dbh))        koronaszélesség (m)
```

A koronát a SILVA minden lépésben a pillanatnyi méretből számolja újra; a koronának nincs saját emlékezete. Az összehasonlító cikk szerint ezért a koronaarány szórása kicsi: lucnál 0,19–0,64, erdeifenyőnél 0,21–0,50.

## 5. KKL – fénykúpos versengés (Pretzsch 1995)

**A közölt képletet nem találtam meg.** Az összehasonlító cikk csak a nevét és a hivatkozását adja meg. A szakirodalomból ismert elv, amelyet a pontos paraméterek előtt még ellenőrizni kell:

- Az alanyfa koronájában, a koronahossz egy meghatározott részénél egy felfelé nyíló kúp csúcsa ül; a nyílásszög körülbelül 60°.
- Az a szomszéd versenytárs, amelynek a csúcsa a kúpba esik.
- Minden versenytárs hozzájárulása: a csúcsából a kúpcsúcsra mért **szög** szorozva a versenytárs és az alanyfa **koronavetületének arányával**. Ezeket összegezzük.

## 6. Mortalitás

A közölt képletet **nem találtam meg**. Annyi biztos, hogy a cikk változólistájában szerepel egy `pMort` nevű változó, az 5 éves elhalási valószínűség. A SILVA ezt a versengésből és a növekedési állapotból számolja. Ehhez a 2002-es eredeti cikk kell.

## 7. Felújulás

A SILVA-ban nincs felújulási modell.

---

## Leképezés a mi szabályainkra

| SILVA | ForesTycoon | Megjegyzés |
|---|---|---|
| KKL a fénykúppal | `forest.shading` páronkénti hook (`ForestCompetitionRules`) | A szükséges bemenetek már megvannak: `pair.distance`, `neighbor.height`, `neighbor.crownRadius`, `tree.height`. A páronkénti képlet = a szög × a koronavetület-arány, ha a szomszéd a kúpban van, különben 0. |
| NDIST | nincs | A gazda oldalon kellene páronkénti irányvektor és súlyozott összegzés. Kihagyható. |
| KMA (keverékhatás) | nincs | A fajcsoport alapján összegezhető. Opcionális. |
| ihPot (Chapman–Richards) | `TreeGrowthRule` | `A`, `k`, `p` fafajonként, a termőhely pedig szorzóként, ha van talaj- és vízváltozónk. |
| módosító `a5·(1−e^(−a0·csa))·e^(−a4·KKL)` | `forest.light` → a növekedés | A legegyszerűbb hű átvétel: `light = e^(−a4·KKL)`. |
| ΔKKL gyérítés után | nincs | Felszabadulási bónusz kivágás után. Játékmechanikailag értékes. |
| cb, cw allometria | `TreeCrownShape` és a koronasugár | A `cw`-képlet kiválthatja a mostani koronasugár-számítást. |
| pMort | `TreeVitalityRules` | Forrás nélkül: saját logisztikus függvény a KKL-ből és az ih/ihPot arányból. |

## Mivel nem rendelkezünk

- Fajonkénti együtthatók (`a0…a5`, `A/k/p`). Saját hangolás kell, olyan célértékekhez, mint a 100 éves felsőmagasság vagy a szabadon álló fa átmérője. Viszonyítási pontok az összehasonlító cikk 11. táblázatából: egy szabadon álló luc 100 évesen a SILVA szerint 68 / 59 / 42 cm dbh-jú, 38 / 26 / 14 m-es termőhelyi indexnél.
- A KKL pontos geometriája és a mortalitási képlet. Ehhez az eredeti, 2002-es cikk kell, például könyvtári hozzáféréssel.

---

# iLand – fénymező, szénmérleg, mortalitás

**Forrás:** Seidl, Rammer, Scheller, Spies (2012). *An individual-based process model to simulate landscape-scale forest ecosystem dynamics.* Ecological Modelling 231:87–100. Az USDA Treesearch oldalán elérhető (48133.pdf). Az iLand nyílt forrású, C++-ban írt modell, GPL-licenccel (iland-model.org). **A kódját nem vesszük át**, mert a projekt licenc nélküli vagy PolyForm-licencű iránya ezzel nem fér össze. A képleteket viszont saját kódban újraírhatjuk. Időlépése: a fénymező és a fák évente frissülnek, a GPP havonta.

**A különbség a SILVA-hoz képest:** az iLand nem fapárokat számol, hanem egy **folytonos fénymezőt** 2×2 m-es rácson. Nagy fatömegnél ez jobban skálázódik, mint a páronkénti szomszédsági keresés.

## 1. Fényinterferencia-minta (LIP), fánként előre kiszámolva
```
i(x,y) = 1 − Σ_{z ≤ z*} GLI(x,y,z) / z*(x,y),   ahol z*(x,y) = max(z | GLI(x,y,z) < 1)
```
Minden fafajra és méretosztályra **egyszer, előre** kiszámolnak egy kis árnyékbélyeget, egy sugárkövetéssel kapott 2D-s textúrát. Futás közben a fa csak a magassága és a koronája alapján megkapja a rá illő bélyeget.

## 2. Bélyegek egymásra rakása a lombkorona magasságával
```
i*_j(x,y) = i_j(x,y) · min(z_j(x,y) / Z*, 1)      Z* = a legmagasabb fa magassága 10×10 m-es cellában
I*(x,y)   = Π_j i*_j(x,y)                          szorzatos: [0,1]-ben marad, és a hatás csökkenő ütemben nő
```

## 3. Egy fa fényindexe (LRI)
```
LRI_j = 1 − Σ_{x,y ∈ A_j} I*(x,y) / i*_j(x,y) · p(x,y)
```
A fa a koronavetülete (`A_j`) alatt átlagolja a fénymezőt, a saját hozzájárulását kiosztja belőle, a cellák a fedett területarányukkal (`p`) számítanak. Az LRI 1, ha a fának nincs versenytársa, és 0 felé tart erős elnyomásnál. Ez közvetlenül megfeleltethető a mi `forest.light` hookunknak.

## 4. Termelés (3-PG-alapú, állományszinten, 100×100 m)
```
APAR = PAR · SA · (1 − e^(−kK · ΣLA/SA))           Beer-törvény
uAPAR = Σ_nap APAR · min(fT, fD, fW)                a legszigorúbb korlát érvényesül (hőmérséklet, páratelítési hiány, víz)
ε_eff = ε0 · fN · fC                                tápanyag és CO2
GPP = uAPAR · ε_eff ;  NPP = GPP · 0.47             (a cikk ezt a 0,47-et nevezi autotróf légzési rátának, és GPP-vel szorozza)
```
Az állomány összes termelését a fák **levélfelület × LRI** súllyal osztják fel egymás között.

## 5. Öregedés
```
AI = 1 − 2 / ((1−a_rel)^(−1) + (1−h_rel)^(−1))      a relatív kor és a relatív magasság harmonikus közepe
fA = 1 / (1 + (AI/kA1)^kA2)                         az NPP-t szorzó tényező
```

## 6. Magasság és átmérő közötti elosztás fény szerint
```
hd = hd_min · LRI + hd_max · (1 − LRI)
```
Az árnyékban álló fa a magasságba fektet (nyurgul), a szabadon álló vastagodik. A `hd_min` és a `hd_max` dbh-függő allometriák. **Ez nálunk hiányzik, és a fák alakján látszana.**

## 7. Mortalitás
```
μ_i = 1 − p_amax^(1/a_max)                       belső: a fák p_amax hányada éri el a max. kort (a_max)
SI  = max(1 − (NPP + w_s) / (2·(γf·Wf + γr·Wr)), 0)   szénéhezés: a nyereség a lomb- és gyökércsere fenntartási igényéhez mérve
μ_s = 1 − e^(−kM · SI)
μ   = min(μ_i + μ_s, 1) ;  a fa elpusztul, ha μ > U(0,1)
```
A `w_s` tartalékkészletet érdemes átvenni: a fa átvészel néhány rossz évet, és nem pusztul el azonnal, amint egy évben kevés a növekedése.

## Mi illik a ForesTycoonhoz

| iLand | Nálunk | Érték |
|---|---|---|
| Előre kiszámolt árnyékbélyeg és 2×2 m-es fényrács (LIP/LIF) | `forest.shading` páronkénti hook helyett | Nagy: skálázódik, és látványos fénytérkép-réteg is lehet belőle. Viszont nagyobb architekturális váltás. |
| LRI | `forest.light` | Ha megvan a fénymező, közvetlen. |
| `hd` allokáció LRI szerint | `TreeGrowthRule` | Kicsi, olcsó, látható hatású: a nyurga aljnövényzet magától kialakul. |
| Belső + stresszmortalitás tartalékkal | `TreeVitalityRules` | Jól illik a meglévő egészség/stressz változókhoz. |
| `min(fT, fD, fW)` korlát | `forest.resourceLimit` | Valószínűleg már most is hasonló. Ellenőrizni kell. |
| Fajparaméterek | `ForestSpecies` | Az iLand nyilvános fajparaméter-adatbázisa (például `a_max`, `hd_min`/`hd_max`, `kM`) adatként, forrásmegjelöléssel használható. A licencét ellenőrizni kell. |
