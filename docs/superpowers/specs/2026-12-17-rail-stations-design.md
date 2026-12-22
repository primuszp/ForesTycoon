# Vasútállomás bármilyen létesítménynél — terv

> Állapot (2026-12-22): az erdőrészlet-állomás és a telephely ↔ üzem járat is kész (`ForestryLogistics.DepotTrain.cs`).
> A terv az `engine-slim` ág vasútjára készült; a `main` ágon a járat a `RailLine`, a hálózat a `LinkLines`. Eltérések:
>
> - A visszafelé vitt késztermék `Supply` mezője `Export`, nem üres. Így az `InTransit` ezt is beszámítja, és a teherautó
>   nem adhatja el még egyszer. A `Supply` telephely-járatnál pontosan akkor van megadva, ha `Cargo > 0`.
> - Odafelé a `Value` nulla; a beszerzési ár az üzem elszámolásában (`Accounts.Purchases`) látszik.
> - Ha az üzem tárolói tele vannak, de van eladható késztermék, a vonat üresen megy érte.
> - Fedezet nélkül (hitelkeret) a vonat nem vásárol.
> - A vagonon az alapanyag és a késztermék raklapként látszik, a teherautókéval közös rajzolással.
> - A szerkesztőben is felvehető telephelyről induló vonal a jelenetbe.

## Cél és indok

Ma a vasút csak fát visz, és csak két helyen lehet állomás: rakodónál (sarang) és fát fogadó üzemnél. A játékos azt kérte, hogy állomás bármilyen létesítmény mellé épülhessen: rakodó, ipari üzem, telephely és erdőrészlet. Így a vasút nemcsak a fát hordja, hanem az üzemek ellátását és a késztermék elszállítását is, ahogy egy menedzselős városépítő játékban elvárható.

## Amit a játékos lát

Az állomás bármelyik szomszédos létesítményhez köthető. A pálya két végén álló létesítmény dönti el, mit visz a vonat:

| Kiinduló állomás (From) | Célállomás (To) | Oda | Vissza |
|---|---|---|---|
| rakodó | fát fogadó üzem | fa (ahogy ma) | üresen |
| erdőrészlet | fát fogadó üzem | fa egy automatikusan lerakott sarangról | üresen |
| telephely | bármely ipari üzem | a hiányzó alapanyag | késztermék eladásra |

- **Erdőrészlet:** az állomás a pályavég melletti erdőrészlet-csempére automatikusan sarangot rak. Onnantól rakodóként működik, a gépek oda hordhatják a fát.
- **Telephely ↔ üzem:**
  - Odafelé a vonat azt az alapanyagot viszi, amelyből az üzemnek a legkevesebb van: szén, kaolin, vegyszer vagy munkaerő. Építés alatt álló üzem először építőanyagot kap.
  - A vonat csak annyit visz, amennyi még befér az üzem tárolójába (`industry.storageLimit`). Ha semmi nem fér be, nem indul.
  - Az alapanyag árát (`industry.purchaseCost`) ugyanúgy kifizeted, mint teherautós fuvarnál. Teherautós fuvardíj nincs, csak a vonat üzemanyaga.
  - Visszafelé a vonat felveszi az üzem eladható késztermékét (`Output − Shipped`), legfeljebb egy szerelvénynyit. A telephelyre érve a bevétel ugyanaz, mint a teherautós exportnál (`Payout`).
  - A szerelvény mérete `RailService.Capacity` (12) egység.
- **Indulás:** a vonat magától indul, ahogy a favonat. Akkor fordul, ha van mit vinnie, és megáll, ha nincs.
- **Hálózat:** a közös pálya, a kitérő, a vágánykeresztezés, a térközfoglalás és a sorompó minden vonatra ugyanúgy érvényes.

## Nem célok

- Üzemből üzembe nem jár vonat, mert a receptekben nincs köztes termék.
- Az erdőrészlet tábora nem kap élelmet vasúton.
- A teherautós szerződéses fuvar megmarad változatlanul.
- Nincs új járműtípus, és nincs külön kocsi az alapanyagnak: a kirajzolt rakomány marad a mostani.

## Anti-célok (ezek kudarcnak számítanak, akkor is, ha működik)

- Régi mentés betöltése után másképp viselkedik a meglévő favonat.
- A térközfoglalás vagy a sorompó nem vonatkozik egy új fajta vonatra.
- A vonat olyan alapanyagot visz, amit az üzem nem fogad, vagy túltölti a tárolót.

## Megközelítések

1. **Állomásszerep a létesítményből, járat a pálya két végéből (választott).** A `RailLine.From/To` marad a létesítmény csempéje. A szerepet a csempén álló létesítmény adja: `StackAt`, `MillAt`, `DepotAt`. A `RebuildServices` a kiinduló állomás fajtája szerint párosít: rakodó → fát fogadó üzem, telephely → ipari üzem. A mentés alakja nem változik.
2. **Kifejezett rakománytípus az állomáson.** Rugalmasabb, de mentésformátum-váltással jár, és a játékosnak választania is kell. Erre ma nincs igény.
3. **Teherautós szerződés vasúti útvonallal.** Kevesebb új kód, de manuális rendeléssel járna, és nem illik a már önjáró favonathoz.

## Döntések

- **Az erdőrészlet-állomás egyszerű rakodó.** Létrehozáskor `PlaceStack` fut a pályavég melletti, erdőrészletbe eső csempén. Ha ott nem rakható sarang, az állomás nem épül meg, és a játék ezt írja: „Ide nem rakható sarang.”
- **A telephely-járat a kiinduló állomás.** Telephelyenként egy vonat jár, ahogy rakodónként is egy. A célja a hozzá kötött vagy a legközelebbi elérhető üzem-állomás. Ugyanaz a „megtartja az üzemét, amíg elérhető” szabály érvényes rá, mint a favonatra.
- **Egy üzem-állomás egyszerre lehet fa és ellátás célja.** Ha fát fogad, oda futhat favonat és telephely-vonat is.
- **A mentés alakja nem változik.** A `RailCheckpoint` mezőit (`From`, `To`, `Mill`, `Cargo`, `Value`) a telephely-járat is használja. Hogy milyen rakomány van a vonaton, azt egy új, opcionális mező mondja meg: `Supply` (az `IndustrySupply` neve). Ha nincs megadva, a rakomány fa. A régi mentések így változatlanul betölthetők.

### Az építői ellenőrzés után hozott döntések (saját döntés, a meglévő minta szerint)

- **A telephely azonosítója a `Depot.TileId`.** Ugyanígy kanonikus csempe, mint az üzemnél a `MillAt(..).TileId`. Telephelyenként egy vonat jár, ugyanazzal az ellenőrzéssel, mint a rakodónál: `!Tracks.Any(r => r.From == ...)`. A betöltéskori ellenőrzés a `From` csempén rakodót vagy telephelyet fogad el.
- **A mezők jelentése a telephely-járatnál:**
  - A `Cargo` az egységek száma.
  - Odafelé a `Value` a már kifizetett beszerzési ár, kizárólag kijelzésre. A beszerzési árat indulás előtt, rakodáskor fizeted, mint a teherautós rendelésnél.
  - Visszafelé a `Value` a várható bevétel, amely a telephelyre érkezéskor jóváírásra kerül (`Payout`).
  - Ha érkezéskor nem fér be minden az üzembe, csak annyi kerül le, amennyi befér. A maradék visszautazik a telephelyre, és ott elvész, a pénzt nem kapod vissza.
  - Ha az üzem eltűnik, a járat a mai szabály szerint megszűnik.
- **A vonaton csak ezek az alapanyagok utazhatnak:** munkaerő, kaolin, vegyszer, szén és építőanyag, és mindig csak az, amelyiket az üzem `Accepts()` alapján fogad. Élelem és export alapanyagként nem kerülhet a vonatra. A munkaerő ma is teherautós rakomány.
- **A teherautó és a vonat nem tölti túl együtt az üzemet.** Az `InTransit` a vonaton utazó alapanyagot is beszámítja. Így egy teherautós rendelés sem tölti túl a tárolót, és a vonat is figyelembe veszi az úton lévő teherautókat.
- **Az erdőrészlet-állomás sarangja közönséges sarang.** Ugyanazok a szabályok vonatkoznak rá, mint a rakodó sarangjára: bontás, ürülés, mentés. Az állomás bontása ugyanúgy történik, mint ma a rakodó-állomásé.
- **A `Supply` mező csak akkor van megadva, ha a vonaton alapanyag van.** Ha `Cargo > 0` és nincs `Supply`, a rakomány fa. Ha `Cargo == 0`, a mező nincs a mentésben.
- **A „legközelebbi” a pályán mért távolság.** Ugyanaz a `TraceRail` keresés dönti el, mint a fánál. A vonat megtartja a célját, amíg az elérhető.

## Az építőre hagyott részletek

- A felület szövegei és az állomásválasztó tippjei. A ma használt „A pályavég mellé szabad sarang vagy fát fogadó üzem kell.” üzenet általánosítandó.
- A rakományválasztás pontos sorrendje, ha két alapanyag szintje egyenlő.
- A járatlista megjelenítése a telephely-vonatokra („Szén → Papírüzem”, „Papír → telephely”).
