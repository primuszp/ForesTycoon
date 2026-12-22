# Természeti katasztrófák: széldöntés, erdőtűz, rovargradáció

Ez a dokumentum a `DisasterSystem` (`ForesTycoon.Simulation/World/Disasters`) mögötti szakirodalmat foglalja össze. Azt is leírja, hogy a szabálykönyv `disaster.*` és `vehicle.fireTruck` hangolási paraméterei honnan kapták az alapértéküket. A paraméterek a szabálykönyv `tuning` szakaszában és az Editorban szerkeszthetők (`ForesTycoon.Rules/GameRules/default.project.json`, `GameTuning.Specs`).

## Determinizmus

- **Sorsolások:** minden véletlen döntés a világ seedjéből, a csempe azonosítójából és a lépésszámból képzett hash. Egy fánál a fa azonosítója is beleszámít, a rovaroknál pedig az év. Nincs `Random` állapot.
- **Lépésköz:** a rendszer fix, 0,25 szimulált másodperces lépésekben halad. A lépések az erdő naptárát követik, mint az időjárás: a tűz, a szél, a hó és a tűzoltás minden naptársebességnél ugyanúgy zajlik.
- **Mentés:** a teljes állapot bekerül a mentésbe (`DisasterCheckpoint`). A tűzoltóautó kiküldése naplózott parancs (`DispatchFireTruck`), a vásárlás a meglévő `BuyFleetVehicle` parancson megy át, `FireTruck` típussal.
- **Visszajátszás:** ugyanaz a seed és parancsnapló bitre ugyanazt a katasztrófa-lefolyást adja. Ezt a `NaturalDisasterTests.DisastersReplayIdenticallyAndSurviveSaveAndLoad` teszt ellenőrzi.

## 1. Szélvihar, széldöntés

**Irodalom**
- **A modell szerkezete:** a ForestGALES hibrid-mechanisztikus modell (Gardiner, Peltola & Kellomäki 2000; Gardiner & Quine 2000; Hale et al. 2015) két lépésben számol:
  1. a fa kritikus szélsebessége (CWS), amelynél kidől vagy eltörik;
  2. annak valószínűsége, hogy a helyi szél ezt meghaladja.
- **A kritikus szélsebesség jelentése:** a CWS az a szélsebesség, amelynél a károsodás névleges valószínűsége 50%.
- **Mi befolyásolja:**
  - A karcsúság (famagasság / mellmagassági átmérő, H/D) és az állományszél ronthatja a stabilitást. A 80 feletti H/D arány a gyakorlatban instabilnak számít (Peltola et al. 1999).
  - A sekély gyökerű lucfenyő a legérzékenyebb. Átázott talajon csökken a lehorgonyzás (Peltola et al. 1999).

**Játékmodell**
- **Kritikus széllökés:**
  `U_krit = WindthrowCriticalGust · gyökérzet(faj) · √(80 / (H/D)) · (1 − WindthrowWetSoilPenalty · talajnedvesség)`
- **Kidőlési valószínűség:** `p = 1 / (1 + e^{−(lökés − U_krit)/WindthrowSpread})` logisztikus görbe; a kidőlés óránkénti hazárdja `WindthrowHazardPerHour · p`.
- **Széllökés:** `lökés = átlagszél · WindGustFactor`.
  - A játék időjárás-szabálya viharban legfeljebb kb. 10 m/s átlagszelet ad.
  - Ezért a lökéstényező alapértéke 2,0, a viharos erdőfelszín feletti lökéstényezők felső sávja. Így egy kétórás, ázott talajú vihar egy idős lucosnak kb. ötödét dönti ki, ami a súlyos európai viharok helyi kárainak nagyságrendje.
- **Fiatal fák:** a 4 m alatti fák nem dőlnek ki, mert hajlékonyak.
- **A kidöntött fa:** a fa holtfa lesz `Windthrown` jelzővel. A shader rögtön fekvő fatörzsként rajzolja; az álló holtfa csak két év után dől el.
- **Kapcsolat a szúkárral:** a friss, széldöntött lucfa szaporítóanyag a betűzőszúnak (lásd 3. pont).

## 2. Erdőtűz

**Irodalom**
- **Terjedési modell:** Rothermel (1972) félempirikus terjedési modellje a felszíni tűz terjedési sebességét (ROS) egy alapsebesség és két szorzó szorzataként írja fel:
  - szélszorzó: φw, a széllel közel exponenciálisan nő;
  - lejtőszorzó: φs = 5,275·β^−0,3·tan²φ.
- **A nedvesség hatása:** a nedvesség lineárisan csillapítja a terjedést; az égés a kioltási nedvességnél (Mx, holt avar esetén kb. 0,25–0,40) leáll (Rothermel 1972; Andrews 2018, BehavePlus).
- **A holt avar nedvessége:** a levegő relatív páratartalmát követi. Az egyensúlyi nedvesség száraz levegőben kb. 3%, telített levegőben kb. 28% (Simard 1968).

**Játékmodell**
- **Rácsmodell:** a tűz csempéről csempére terjed (cellás automata). Egy égő csempe tűzintenzitása 0–1 közötti, és nyilvántartja, mennyi égett már el a tüzelőanyagából.
- **Terjedési ráta a szomszéd csempére (1/óra):**
  `FireSpreadMetresPerMinute · 60 / csempetávolság · intenzitás · csillapítás · e^{FireWindCoefficient · szél · cos(szélirány)} · (1 + FireSlopeCoefficient · tan²)`
  - A terjedési sebesség alapértéke 1,5 m/perc: avaros felszíni tűz, szélcsend, sík terep.
  - A szélirány az uralkodó szélirány (`ForestTreeSites.PrevailingWindAngle`).
- **Tüzelőanyag-nedvesség:**
  - `0,03 + 0,25·páratartalom + 0,08·talajvíz + 0,1·eső(mm/h)`
  - A csillapítás `max(0, 1 − nedvesség / FireExtinctionMoisture)`, az Mx alapértéke 0,35.
- **Gyulladás:** az évi `FireIgnitionPerYear` várható gyulladásszám szárazsággal arányosan sorsolódik.
- **Oltás:**
  - Az eső `FireRainQuench · mm/h` mértékben csökkenti az intenzitást, ezért az eső eloltja a tüzet.
  - A tűzoltóautó `FireTruckSuppression` mértékben oltja a hatótávján (`FireTruckReach`, alapból 3 csempe, kb. 47 m tömlő) belüli csempéket.
- **Aszály:** a nyári időjárásváltások egy része aszályt hoz (`weather.eventType`, 5-ös típus): hőhullám, 20% páratartalom, eső nélkül, 150–300 alaptempójú másodpercig; az évszakon is átnyúlhat.
  - A levegő sokszorosan szárítja a talajt (`weather.evaporation`), ezért kisebb a tüzelőanyag nedvessége, nagyobb a gyulladás esélye és gyorsabb a terjedés.
  - A `tree.drought` szabály száraz talajon rontja a fák egészségét. A 6 évnél fiatalabb csemeték gyorsan gyűjtik a stresszéveket, ezért sokkal nagyobb arányban pusztulnak, mint az idős fák.
- **Égett fakészlet:** a tűzben elpusztult törzsek térfogata (m³) és faanyagáron számolt értéke (eFt) összegződik, és a mentésbe is bekerül.
- **Leégés:** a teljesen leégett csempén a fák `FireMortality` aránya elpusztul. Az égett talaj `ScorchFadeYears` év alatt gyógyul be.

**Tűzoltóautó**
- **Beszerzés és kiküldés:** a telephelyen vásárolható (`FleetVehicleType.FireTruck`). A „Kiküldés a legközelebbi tűzhöz” gomb a `DispatchFireTruck` parancsot adja ki.
- **Útvonal:** a meglévő logisztikai útkeresővel (`ForestryLogistics.FireRouteWork`) halad az út- és közelítőnyom-hálózaton.
- **Oltás és visszatérés:** a tűz közelében olt, amíg van víz. Ezután a következő tűzhöz indul, vagy visszatér a telephelyre tölteni. Feltöltés után magától újra kiindul, amíg elérhető csempe ég.

## 3. Rovargradáció

**Irodalom**
- **Gyapjaslepke (*Lymantria dispar*):**
  - A populációk világszerte 8–12 éves periódussal oszcillálnak. Észak-Amerikában a fő periódus 8–10 év, mellette 4–5 éves mellékperiódus is van (Johnson, Liebhold, Bjørnstad & McManus 2005; Johnson, Liebhold & Bjørnstad 2006).
  - A gradációk kontinensen belül akár kb. 1200 km-en át szinkronban futnak (Moran-hatás).
  - A periódus hosszát a természetes ellenségek (ragadozók, kórokozók, pl. NPV-vírus) eltartóképessége szabja meg (Bjørnstad, Robinet & Liebhold 2010; Dwyer, Dushoff & Yee 2004; Berryman 1996).
  - Magyarországon a gradációk 4–10 évente, jellemzően száraz évek után jönnek. A legutóbbi nagy gradáció 2003–2006 között volt, a legerősebb lombrágás 2005-ben (McManus & Csóka 2007; Csóka et al.).
- **Betűzőszú (*Ips typographus*):**
  - Lucfenyőn károsít.
  - A gradációk széldöntés és aszály után indulnak, mert a frissen kidőlt fa szaporítóanyag (Wermelinger 2004; Hlásny et al. 2019, „Living with bark beetles”, EFI).

**Játékmodell**
- **Gazda–természetes ellenség modell, évenként léptetve** (`DisasterSystem.PestStep`):
  - `x' = x·e^{r(1−x) − y + évjárat} + bevándorlás`
  - `y' = s·y + c·x`
  - Alapértékek: r = 2, c = 5, s = 0,7. Ezekkel a modell kb. 9–10 éves ciklust ad, két gradáció között összeomló populációval (`HostEnemyModelCyclesEveryEightToTwelveYears`).
- **Évjárathatás:** egy közös, normális eloszlású évjárattag (`MothWeatherVariance`) szinkronizálja a régiót. A csempénkénti termőhelyi zaj miatt a szomszédos állományok nem lépnek teljesen egyszerre.
- **Terjedés:** a szétterjedés (`MothDispersal`) csak azonos gazdafajú szomszéd csempékre történik.
- **Lombvesztés és pusztulás:**
  - A tarrágás mértéke `(x − 0,25·küszöb)/(0,75·küszöb)`, 0 és 1 közé szorítva.
  - Gyapjaslepke esetén a fák egészséget (`DefoliationHealthLoss`) és stresszévet (`DefoliationStress`) veszítenek. A meglévő `forest.health` szabály kb. két év alatt visszanöveszti a lombot. Az ismétlődő tarrágás a `forest.mortality` szabályon keresztül pusztulást okoz, ahogy a szakirodalom is leírja.
  - Betűzőszú esetén a lucok `BeetleKillRate · tarrágás` aránya elpusztul. A friss széldöntés `BeetleBreedingBoost` mértékben növeli r-t.

## Megjelenítés

| Jelenség | Megvalósítás |
|---|---|
| Dőlt fák | Holtfa `Windthrown` jelzővel, a meglévő `forestFallen` shaderágon azonnal fekszik |
| Égett talaj | Faszén-színű csemperéteg (`Terrain.DrawScorchedGround`), az égés után elhalványul |
| Lángok, füst | Keresztezett, villódzó lángnyelvek a koronáig; széllel sodródó füstpamacsok (`Terrain.DrawDisasterEffects`) |
| Lerágott lombkorona | A fa egészsége csökken; a meglévő koronashader a rossz egészséget barnára színezi |
| Rajzó rovarok | Nyáron a lerágott csempék felett köröző pontfelhő (lepke: világosbarna, szú: sötét) |
| Tűzoltóautó | Piros jármű kék villogóval, oltás közben vízsugár-ív |

## Ellenőrzés

- **xUnit:** `ForesTycoon.Tests/NaturalDisasterTests.cs`
- **Fej nélküli forgatókönyv (CSV):** `ForesTycoon.Diagnostics --disaster-scenario`
- **Képernyőkép-előnézet:** `ForesTycoon.Diagnostics --disaster-render-smoke-test`, a képek az `artifacts/disasters/` alá kerülnek.

## Források

- Andrews, P. L. (2018): *The Rothermel surface fire spread model and associated developments.* USDA Forest Service RMRS-GTR-371.
- Berryman, A. A. (1996): What causes population cycles of forest Lepidoptera? *Trends in Ecology & Evolution* 11: 28–32.
- Bjørnstad, O. N., Robinet, C. & Liebhold, A. M. (2010): Geographic variation in North American gypsy moth cycles: subharmonics, generalist predators, and spatial coupling. *Ecology* 91(1): 106–118. https://ento.psu.edu/files/geographic-variation-in-north-american-gypsy-moth-cycles-subharmonics-generalist-predators-and-spatial-coupling
- Dwyer, G., Dushoff, J. & Yee, S. H. (2004): The combined effects of pathogens and predators on insect outbreaks. *Nature* 430: 341–345.
- Gardiner, B., Peltola, H. & Kellomäki, S. (2000): Comparison of two models for predicting the critical wind speeds required to damage coniferous trees. *Ecological Modelling* 129: 1–23.
- Gardiner, B. & Quine, C. (2000): Management of forests to reduce the risk of abiotic damage. *Forest Ecology and Management* 135: 261–277.
- Forest Research: ForestGALES technical support és 2.5 felhasználói kézikönyv. https://www.forestresearch.gov.uk/tools-and-resources/fthr/forestgales/forestgales-technical-support, https://cdn.forestresearch.gov.uk/2022/02/forestgales_2.5_user_manual.pdf
- Hale, S. E. et al. (2015): Comparison and validation of three versions of a forest wind risk model. *Environmental Modelling & Software* 68: 27–41.
- Hlásny, T. et al. (2019): *Living with bark beetles: impacts, outlook and management options.* European Forest Institute, From Science to Policy 8.
- Johnson, D. M., Liebhold, A. M., Bjørnstad, O. N. & McManus, M. L. (2005): Circumpolar variation in periodicity and synchrony among gypsy moth populations. *Journal of Animal Ecology* 74: 882–892. https://ento.psu.edu/files/johnson-al2005.pdf/@@download/file/johnson&al2005.pdf
- Johnson, D. M., Liebhold, A. M. & Bjørnstad, O. N. (2006): Geographical variation in the periodicity of gypsy moth outbreaks. *Ecography* 29: 367–374. https://research.fs.usda.gov/treesearch/15587
- McManus, M. & Csóka, G. (2007): History and impact of gypsy moth in North America and comparison to the recent outbreaks in Europe. *Acta Silvatica & Lignaria Hungarica* 3: 47–64. https://portal.ct.gov/-/media/deep/forestry/spongymoth/historyandimpactofgypsymoth2007pdf.pdf
- Erdészeti Lapok 1995/11 (tölgyesek lombrágása Magyarországon): https://erdeszetilapok.oszk.hu/01376/pdf/EL_1995_130_11_331-337.pdf
- Peltola, H., Kellomäki, S., Väisänen, H. & Ikonen, V.-P. (1999): A mechanistic model for assessing the risk of wind and snow damage to single trees and stands of Scots pine, Norway spruce, and birch. *Canadian Journal of Forest Research* 29: 647–661.
- Rothermel, R. C. (1972): *A mathematical model for predicting fire spread in wildland fuels.* USDA Forest Service Research Paper INT-115.
- Simard, A. J. (1968): *The moisture content of forest fuels – I.* Canadian Department of Forestry, Information Report FF-X-14.
- Wermelinger, B. (2004): Ecology and management of the spruce bark beetle *Ips typographus* – a review of recent research. *Forest Ecology and Management* 202: 67–82.
