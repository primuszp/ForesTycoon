# Konkurens erdészet: terv

2027-01-02 · mind a négy lépés megvalósítva.

## Szándék

A gépi erdész ma végig tud vinni egy birtokot, de csak a világ egyetlen birtokát. A 48 éves próbajátékban 115 000 eFt gyűlt össze, és nem volt mire költeni. A tulajdonos azt kérte, hogy a gépi erdész „konkurens erdészetként versenyezzen a játékossal”.

A cél egy második erdészet ugyanazon a térképen. Látszik, hogyan dolgozik, ugyanaz a szabály, ár és fejlődési fa vonatkozik rá, és ugyanazért a földért és felvásárlóért versenyez. A föld egyben az a dolog, amire a késői játékban érdemes gyűjteni.

## Mi van ma

- **A pénz, a fejlődési fa és az eredmény a világé.** `SimulationWorld.Balance`, `Expenses`, `Career`, `DeliveredTimber`, valamint `ForestryLogistics.Income` és `RunningCosts`: mindegyikből egy van.
- **A gépek, telephelyek, rakodók, vágások és üzemek közös listákban állnak, gazda nélkül.** A szimulációban kb. 400, a felületen kb. 220 helyen olvassuk őket.
- **Az út, a forgalom, az ütközés és az erdő eleve közös.** Ez így marad: a két cég gépei kerüljék ki egymást.
- **A gépi erdész ugyanazokat a parancsokat adja, mint a játékos** (`ComputerForester`), de a játék nem indítja el, csak a próba.
- **Erdő van bőven kettőnek.** A próbában 48 év alatt 937 m³ fogyott, közben az álló készlet 5 254-ről 7 805 m³-re nőtt.

## Célok

1. **Gazda.** Minden telephelynek, gépnek, rakodónak, vágásnak és saját üzemnek van gazdája. Külön pénz, fejlődési fa és éves mérleg jár hozzá.
2. **Föld.** A térkép 8×8 csempés földrészletekre oszlik (64×64-es pályán 64 darab). Egy részlet a játékosé, a riválisé vagy az államé. Vágni, ültetni és építeni csak saját földön lehet. Út és közelítőnyom állami földön is épülhet, idegen földön nem. A meglévő utakat mindenki használhatja.
3. **Földvásárlás.** Állami részlet vehető, ha a saját földdel szomszédos. Az ára a rajta álló fa rönkára, de legalább 500 eFt. Nyers rönkként így épp az árát hozza vissza; az nyer rajta, aki feldolgozza vagy tovább neveli.
4. **Közös piac.** A felvásárló évente csak egy keretig fizet teljes árat, fölötte a felét (ez a szabály már él). A versenypályán a keret kb. 30 m³ évente, és a két cég közösen meríti ki.
5. **Rangsor.** A birtokérték: pénz + a földön álló fa rönkára + a gépek és üzemek vételárának fele. Éves összevetés mindkét cégről, és a 25. év végén (kb. 6 óra 1×-en) kihirdetett győztes. Utána tovább lehet játszani.
6. **Csőd a riválisra is.** Ha két egymást követő évzáráskor a hitelkereten áll, feloszlik: a gépei eltűnnek, a földje az államé lesz, és megvehető.
7. **Új pálya: „Verseny – a Kettős-gerinc”**, három fokozattal. A mostani Pályafutás rivális nélkül, változatlanul marad.

## A rivális

- Ugyanannyi pénzzel, géppel és földdel indul, mint a játékos. Nem csal: ugyanaz a parancs, ugyanaz az ellenőrzés.
- A fokozat csak azt szabja meg, milyen gyakran dönt, és mit mer: **kezdő** havonta néz körül, üzemet nem alapít, földet csak végszükségben vesz; **haladó** a mostani gépi erdész, évente legfeljebb egy földrészlettel; **kemény** bármikor vesz földet, a hitelkeret feléig hitelből is, és először a legjobb feldolgozható fát viszi el.
- A telephelye a térkép másik felén, a meglévő út déli végénél áll, hogy a két cég gépei ne ugyanazon az egysávos úton éljenek.
- Saját színe van: a földhatáron, a telephely zászlóján és a felületen. Új járműmodell nem kell.
- A játékos rákattinthat a gépeire és üzemeire: látja a nevüket és a gazdát, parancsot nem adhat nekik.

## Képernyők

- **Térkép:** „Birtokok” nézet színezett földrészletekkel; a saját földhatár mindig látszik vékony vonallal.
- **Földrészlet kártyája:** gazda, álló fa, ár, „Megveszem” gomb. Ha nem vehető, az oka.
- **Rangsor ablak:** a két cég birtokértéke, pénze, földje, leszállított fája és erdőállapota; a birtokérték évenkénti vonala; hátralévő évek.
- **Hírek:** a rivális földet vett, üzemet alapított, kimerítette a keretet. Évi néhány, nem minden gépvásárlás.
- **Évzárás:** a meglévő éves kártyán egy sor a riválisról.

## Megközelítések

1. **Gazda minden elemen, egy közös logisztika (ajánlott).** A forgalom, az út és az ütközés változatlanul működik, minden látszik. Ára: sok helyen kell megkérdezni, kié az elem. Ezért az első lépés csak a gazda bevezetése, látható változás nélkül, a mostani tesztekkel védve.
2. **Két külön logisztika egy térképen.** A pénz és a gépek maguktól elválnának, de a forgalom visszahívásai, a foglaltság és a „mi áll ezen a csempén” kérdés ma egyetlen példányra épül. Minden ilyen helyen kettőt kellene kérdezni, és a hiba forgalmi dugó vagy egymásba lógó gép lenne.
3. **Láthatatlan rivális egy második világban.** A mai kóddal szinte kész, és csak a rangsorban jelenne meg. Kétszeres számítás, nincs közös föld, piac és forgalom, ezért nem igazi verseny.

## Felépítés (1. megközelítés)

- `Estate` (új): sorszám, név, szín, induló pénz, bevétel, kiadás, üzemeltetés, fejlődési fa, leszállított fa. `world.Estates`; a 0. a játékos.
- `world.Balance`, `Income`, `Career` stb. a játékosét adja, ezért a felület pénzt mutató részei nem változnak.
- `Depot`, `HarvestSite`, `TimberStack` és a saját `Sawmill` kap gazdát; a gép és a teherautó a telephelyéét örökli. Az idegen felvásárlónak nincs gazdája.
- Minden parancs viszi a kiadó birtok számát (alapérték 0, így a régi mentések és parancsnaplók érvényesek). A végrehajtás elején egyetlen kapu utasítja el azt, ami nem a kiadóé vagy nem az ő földjén van. A felület csak mutatja ezt.
- A szabad gép, szabad kocsi, várakozó rakodó és „saját üzem előbb” keresése a kiadó birtokra szűr.
- `TerrainMap` mellett `LandRegister` (új): földrészletenként a gazda, az ár és a szomszédság. Olyan pályán, ahol nincs, minden a játékosé.
- `ComputerForester(world, estate)`: a döntései a saját birtokát olvassák, a megjegyzett dolgai a mentésbe kerülnek. A játék minden világlépés után hívja, munkakerettel.

## Lépések

Mindegyik magában is kész, külön ellenőrizve és külön beolvasztva.

| | Lépés | Kész, ha |
|---|---|---|
| 1 | Gazda a szimulációban (kész) | minden mai teszt átmegy, régi mentés betöltődik, a játékban semmi sem változik |
| 2 | Földrészletek és földvásárlás (kész) | az új pályán egyedül, rivális nélkül játszható |
| 3 | Dugók feloldása, rivális a térképen (kész) | 12 órás próba két gépi erdésszel; mentés közben és után is ugyanaz történik |
| 4 | Verseny (kész) | közös piac, rangsor, hírek, győztes, csőd, három fokozat |

## Mérések, amelyeken a terv múlik

- **Fa a két induló birtokon.** A 2. lépés elején megmérjük, és a határt úgy húzzuk meg, hogy 10%-on belül egyforma legyen.
- **Dugók.** Az 1. lépés próbájában (két gépi erdész, a rivális telephelye a (42,36) csempe mellett) a 0,4. órában végleges dugó lett: a játékos teherautója és két vonszoló egymásra várt az egysávos úton, és a játékos onnantól egy köbmétert sem adott el. A kölcsönös kihátrálás („5. pont”) ezért a 3. lépés első feladata; kész, ha a 12 órás próbában egyik cég sem akad el tartósan.
- **Sebesség.** A rivális gondolkodása képkockánként legfeljebb 1 ms. Ma a vágáskeresés az egész térképet egyszerre nézi át, ezt darabolni kell.
- **Küszöbök.** A 30 m³-es keret, az 500 eFt-os alsó ár és a 25 év kiinduló érték, a próbák után módosulhat.

## Nem cél

- Szabotázs, lopás, árháború, részvény, a másik cég felvásárlása.
- Kettőnél több erdészet, többjátékos mód. A gazda száma ezt később megengedi.
- Földeladás, földcsere, közös üzem.
- A birtokhatár rajzolása a pályaszerkesztőben; a versenypálya induló földje a pályafájlban van.

## Kudarc volna

- A rivális elállja a játékos útját, és a játékos nem tehet ellene semmit.
- Csal, vagy úgy érződik, hogy csal: ezért látszik a pénze és a földje a rangsorban.
- A mostani Pályafutás vagy egy régi mentés másképp viselkedik.
- Érezhetően lassul a játék.
