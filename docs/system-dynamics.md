# Közös szabályprojekt és rendszerdinamika

A játék, az editor és az AI ugyanazt a `forest-rule-project` JSON-dokumentumot használja. Ez a leírás a
projektfájlról, a készletek számításáról és a parancssorról szól; a felületet az
[editor útmutató](rule-editor.md) írja le.

| Mező | Tartalom |
| --- | --- |
| `world` | A pálya: seed, méret, talajok, biomok, fafajok, festés, építmények, küldetések. |
| `rules`, `fields` | Az állapotot változtató szabályok és a saját tulajdonságok. |
| `behaviors` | A számítási gráfok és a gépek munkaciklusai. |
| `dynamics` | A globális készletek és áramlások. |
| `tuning` | A hangolható számok. |
| `presentation` | Az animációk és hangok kötései. |
| `authoring` | Témabesorolások, jegyzetek, sablonok. A játék nem futtatja. |

## A közös fájl

Alaphelye `%LOCALAPPDATA%/ForesTycoon/rules/project.json`; a `FORESTYCOON_RULE_PROJECT` környezeti
változóval a játék és az editor együtt más fájlra állítható. Ha a fájl hiányzik, a játék hozza létre a
futó világ szabályaiból.

Az editor **Mentés** gombja a `.draft.json` munkapéldányt és a jelenetfájlt írja. Az **Alkalmazás a
játékban** ellenőrzi és atomikusan közzéteszi a teljes projektet.

A futó játék fél másodpercenként nézi a fájlt. Egy változás egyetlen naplózott `SetRuleProject` parancs:
a szabályok, a számok és a készletek együtt lépnek érvénybe, szünetben is. Hibás fájl nem módosítja az
aktív szabályokat; az ok az F12-re nyíló **Fejlesztői eszközök → Szabálymodell** alatt és az editor
állapotsorában látszik. Javítás után a kapcsolat magától folytatódik.

## A futó világ katalógusa

A `project.json.world.json` a futó játék objektumait és azonosítóikat, a világmezőket, a készleteket és a
projekt lenyomatát tartalmazza. A játék az editor **Futó játék adatainak frissítése** kérésére, illetve
szüneteltetve magától írja ki, mert a teljes világ felmérése játék közben megakasztaná a képet.

Az objektumazonosító csak a hozzá tartozó világban érvényes. A katalógus megfigyelés, nem mentés; a
tesztvilág nem követi a futó játék állapotát. Valódi játékmentést a **Jelenet… → Mentett birtok
megnyitása** vagy a `--world` kapcsoló tölt a tesztvilágba.

## Készletek, áramlások, visszacsatolás

Az editor **Szabályok** oldalán a **Készlet** fajta alatt egy készletnek stabil ID-ja, neve, egysége, kezdőértéke,
minimuma és maximuma van. Egy áramlásnak forrása, célja és szerkeszthető
rátaképlete van. Az üres végpont a környezet: külső forrás vagy nyelő.
Két készlet közötti átadásnál az egységeknek egyezniük kell.

Az áramlás gráfja `flow.<áramlás-ID>` kötésű, `dynamics` típusú képlet.
Az áramlási ráta **készletegység / szimuláció-másodperc**; nem erdőév és nem
járműmásodperc. A `Delta` az aktuális lépés hossza, a `Time` az eltelt
szimulációs idő másodpercben. A gráfkimenet 0–10¹² közé korlátozott ráta.

A **Készlet / világmező** (`NamedValue`) csomópont `key` mezője például
`stock.wearMultiplier`, `world.rain`, `world.treeCount` vagy `world.balance`.
A fordító csak az adott projektben létező készletet és a játék által deklarált
világmezőt engedi. Ugyanez a csomópont a viselkedési képletekben is használható,
így a saját dinamika közvetlenül szabályozhatja például a növekedési tényezőt,
a rakodást vagy a gépek tempóját. A világmezők megfigyelések;
`world.time` erdőév, a többi mező a játék eredeti egységében értendő.
A képletek nem végeznek automatikus mértékegység-átváltást.

Minden fix tick elején az összes áramlás az előző készletállapotból és a tick
előtti világmezőkből számol. A megengedett átadások egyszerre kerülnek a
készletekbe, utána fut az ökológia, logisztika és a többi játékrendszer.
Ez valódi, tickkel késleltetett visszacsatolást enged, miközben egy képleten
belüli azonnali kör továbbra is hibás.

A közös forrásért versengő kiáramlások arányosan osztoznak az előző tickben
rendelkezésre álló készleten; a közös célt feltöltő áramlások arányosan
osztoznak annak szabad kapacitásán. Egy átadás mindkét végpont korlátozását
figyelembe veszi. Az ebben a tickben érkező anyag még nem adható tovább,
és az ebben a tickben felszabaduló kapacitás még nem tölthető fel újra.
Ez konzervatív, determinisztikus integráció, nem maximális átfolyást kereső
optimalizáló. A forrásból elvett mennyiség pontosan a célhoz adott mennyiség,
a lebegőpontos kerekítés szokásos pontosságán belül.

Számítási hibánál a dinamika teljes tickje megtartja a korábbi készleteket,
és hibát jelez. A tiszta számítási gráfok ilyenkor korlátozott biztonsági
értéket adnak, a többi (például a hangolási) kötés a beépített eredményt tartja
meg; mindkettő diagnosztikát ír. A készlet
állapota projektcserekor azonos ID és egység mellett megmarad, az új
határokhoz korlátozva; új készlet a kezdőértékével indul.

## Gazdasági visszacsatolás

A **Hitelkeret** (`CreditLimit`, eFt) és a **Faanyag piaci árszorzó**
(`TimberPriceFactor`, ×) hangolható érték és képletkötés (`tuning.CreditLimit`,
`tuning.TimberPriceFactor`). Ha az egyenleg túllépte a hitelkeretet, új út,
közelítőnyom és útjavítás nem indul; a parancs determinisztikusan elutasítódik,
a játék „Nincs fedezet” üzenetet ad. Az árszorzó a malomnál elszámolt bevételt
szorozza. Az alapérték 30 000 eFt keret és 1-es szorzó. A képletek olvashatják a `world.balance`, `world.income`, `world.expenses`
mezőket és saját készleteket, így a piac vagy az adósság készlet–áramlás
modellként is felépíthető. A hitelkeret-képlet olyan visszacsatolás, amelyben
a kiadás csökkenti a keretet, amely a további kiadást korlátozza.

A véghasználat téli munka (december–március), és a telepítésnek is idénye van
(`SeasonalForestry` = 1). A gépek ezért gyorsabbak: a járműidő szorzója 16
(korábban 4), a döntés, a processzor lerakodása és a kihordó rakodása négyszeres.
Egy 1,34 ha-os, 594 m³-es tölgyes egy gépsorral három tél alatt fogy el.
Az üzemek kopása és fenntartása is a járműidőt követi, ezért a másodpercre
vetített értékük arányosan kisebb lett.

Az árszint mért erdőévhez igazodik. A tölgyes-fuvar pályán egy gépsor egy teljes
év alatt (áprilistól márciusig):

| | Egész éves vágás, régi tempó | Téli vágás |
|---|---|---|
| szállított fa | kb. 95 m³ | 204 m³ |
| bevétel | kb. 5250 eFt | 11 250 eFt |
| gépköltség | kb. 1700 eFt (18 eFt/m³) | 3150 eFt (15 eFt/m³) |
| eredmény | kb. 3550 eFt | kb. 8100 eFt |
| gépsor ára | 10 500 eFt | 21 000 eFt, kb. 2,6 év alatt térül meg |

A mérés megismételhető; a végén `Kulcs=érték` párokkal más árszint is kipróbálható:

```powershell
dotnet run --project ForesTycoon.Diagnostics -c Release -- --measure-estate-year ForesTycoon/Content/Scenes/tolgyes-fuvar.project.json merleg.csv CreditLimit=20000
```

### Éves üzemi kereslet

Az uradalmi fűrészmalom évente 400 m³ fát vesz át teljes áron, a kereslet fölötti
részért fele árat ad. Ez két gépsor éves teljesítménye. A keret március 1-jén
újraindul. A keretet az `industry.demand`, a többlet árát az `economy.sale` szabály
`market.surplus` bemenete (a szállítmány kereten felüli aránya, 0–1) adja meg,
mindkettő szerkeszthető. A saját termelésű üzemekre nem vonatkozik: ott a
késztermék eladása hoz bevételt.

Az Erdőnaplóba március 1-jén bekerül az előző erdőév mérlege, a tél első napján
pedig a vágási terv: az esedékes véghasználatok választékbecsléssel (a sorra
kattintva kijelölhetők), és az, hogy mennyit vesznek még át teljes áron.

## AI-ügynök felülete

Ezek a parancsok grafika nélkül, ugyanazzal a fordítóval és GameWorlddel futnak:

```powershell
dotnet run --project ForesTycoon.Editor -- --new-project projekt.json
dotnet run --project ForesTycoon.Editor -- --export-rule-api rule-api.json
dotnet run --project ForesTycoon.Editor -- --export-system-model rendszermodell.json --project projekt.json
dotnet run --project ForesTycoon.Editor -- --export-world mentés.json objektumok.json
dotnet run --project ForesTycoon.Editor -- --validate-project projekt.json
dotnet run --project ForesTycoon.Editor -- --simulate-project projekt.json 300 eredmény.json
dotnet run --project ForesTycoon.Editor -- --simulate-project projekt.json 300 eredmény.json --world mentés.json
dotnet run --project ForesTycoon.Editor -- --compare-project projekt.json.draft.json 300 próba-mappa --world mentés.json
dotnet run --project ForesTycoon.Editor -- --project-file-revision projekt.json
# A kiolvasott fájlrevízióval (új fájlnál: missing):
dotnet run --project ForesTycoon.Editor -- --publish-project projekt.json.draft.json projekt.json --expected <fájlrevízió>
```

Az editor `--simulate-project` és a játék `--run-rule-project` parancsa azonos
formátumú idősorba (`trace`) menti a világmezőket (`fields`) és a készleteket
(`stocks`). A kezdőállapot után minden 30. lépésről és az utolsó állapotról készül minta.

A rendszermodell-export a mennyiségeket, folyamatokat (mit olvasnak és írnak,
melyik készlet áramlásai), hatásokat, összecsatolt csoportokat, fő köröket és nyitott
készleteket tartalmazza, a projekt saját készleteivel és képleteivel együtt.
A mennyiségszótár `ForesTycoon.Rules/Catalog/system-model.json`; új katalógusmezőhöz
bejegyzés kell, ezt teszt ellenőrzi.

Az API-leírás tartalmazza az összes támogatott kötést, korlátot, bemeneti
jelentést, ütemezést, műveletet és egy alapprojektet. Az ügynök szerkeszti a
JSON-t, ellenőrzi, teszteli, majd atomikus fájlcserével a közös projektútvonalra
menti. Nincs tetszőleges C#- vagy szkriptvégrehajtás a gráfban.
A szimuláció 30 Hz-en fut, másodpercenként és a végén készletidősort exportál,
a végső világkatalógussal együtt. Hiba esetén a parancs hibával tér vissza.

A publikálás írás előtt ismét ellenőrzi a célfájl revízióját. Eltérésnél
nem publikál. A revízió itt a fájl bájtjainak SHA-256 lenyomata; külön fogalom a
játék által visszaigazolt, normalizált runtime projekt tartalmi lenyomatától.

A projekt `authoring` mezőjében közös témabesorolások, jegyzetek és sablonok
tárolódnak. Az AI ezeket ugyanazzal az ID-val szerkeszti, mint a felület.
A szerkesztői metaadatot a runtime nem hajtja végre és kihagyja saját lenyomatából.

Betölthető példa: a `RuleEditorSmokeTest` minden futáskor az aktuális alapszabályokból generálja az
`artifacts/rule-editor/feedback-project.json` fájlt, így nem tér el a szállított projekttől. Ebben az útkopási szorzó saját készlet, amely 0,1/s sebességgel nő, és az
útkopás képlete a pillanatnyi készlettel szorozza az adapter eredményét.
300 tick után a szorzó 1-ről 2-re nő; a modell az editorban tovább szerkeszthető:

```powershell
dotnet run --project ForesTycoon.Editor -- --project artifacts/rule-editor/feedback-project.json
```

## Futtatási és mentési szerződés

A függőség iránya `Editor -> játék -> Rules`. A játék nem hivatkozik az editor
UI-jára. A GameWorld nem olvas fájlt szimulációs tick közben: a `RuleProjectLink`
a játékablakban végzi a fájlfigyelést és a katalóguspublikálást. A headless
tesztek és a visszajátszás ettől függetlenek.

A projekt minden támogatott folyamatához explicit típusszintű gráfot fordítunk.
A változatlan hangolási kötés egy `Native` csomópont; ezt lehet lecserélni saját
képletre. A futtató független, ellenőrzött pillanatképet használ. A dokumentum
utólagos módosítása nem változtatja meg az aktív világot.

A mentés a teljes aktív dokumentumot, projektnevet és dinamikai készleteket
is rögzíti. A checkpoint utáni függő projektváltás függőben marad. Checkpoint
nélküli visszajátszáskor a naplóban rögzített projektváltások az eredeti tickben
történnek; a külső fájl nem szól bele. Az élő játékban betöltés után a közös
projekt ismét naplózott váltással kerül alkalmazásra. A játék csak a saját
mentésverzióját tölti be; más verziónál érthető hibát ad.

## Ellenőrzés

```powershell
dotnet test ForesTycoon.sln
dotnet run --project ForesTycoon.Diagnostics -- --editor --smoke-test
```

A tesztek ellenőrzik a versengő átadások korlátait és készletmegőrzését,
a visszacsatolást, az élő mezőolvasást, a hibás modell elutasítását, az
atomikus projektcserét, a fájlkapcsolat helyreállását és a mentési/visszajátszási
útvonalakat. A grafikus próba készletet integrál, visszatölti, majd az editor
képletvásznát és inspectorát is kirajzolja. A lokális példa és képek:
`artifacts/rule-editor/feedback-project.json`, `dynamics.png`.
