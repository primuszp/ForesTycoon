# Látványos zavarás-effektek és teszt-gombok – terv

## Cél és miért
A játékmotor zavarás-rendszere (tűz, széltörés, rovar) már szimulál, de a megjelenítése szegényes, és a hótörés, illetve a szélben hajladozó fák hiányoznak. Ízléses, a meglévő stílushoz illő, **olcsó** effekteket szeretnénk, mert még sok minden kerül a játékba. Nem cél a valósághű szimuláció. Teszteléshez gombok kellenek, amikkel bármikor elő lehet idézni az eseményeket.

## Célok
- Erdőtűz: lángok, parázs-szikrák, a talajon a tűz fénye, és szélben sodródó, gomolygó füst.
- Szélben hajladozó fák: az erősségük a `Environment.WindSpeed`-ből jön, a viharban látványosan, szélcsendben alig mozognak.
- Széltörés: a meglévő kidőlés marad, kidőléskor egy rövid porfelhő-csóva jelzi.
- Hótörés: új szimulációs ág a hóteher alapján, kettétört vagy kidőlt fákkal.
- Hóvihar: ferdén hulló, szélben sodródó pelyhek a meglévő fehér fátyol mellett.
- Teszt-gombok az induló pályán: Tűz, Vihar (széltörés), Hótörés, Hóvihar, Effektek törlése.

## Nem célok
- Fizikai füst- és lángszimuláció, árnyékot vető részecskék, egyedi ágtörés-modellezés.

## Anti-célok
- Mérhető FPS-esés: a részecskeszámtól ne függjön lineárisan a CPU-idő.
- A determinizmus megbontása: a gombok parancsként menjenek a szimulációba, ne közvetlen állapotírással.
- A meglévő stílustól idegen, fotorealisztikus kinézet.

## Megkötések
- OpenGL backend, a meglévő rendererek mintájára (`OpenGl*Renderer`), a renderelés a `TerrainRenderer`-en keresztül.
- A szimuláció determinisztikus (seed + parancsnapló), ezért a zavarásokat a `SimulationWorld` parancssorán át kell indítani (mint a `QueueWeather`).

## Megközelítések
1. **A meglévő CPU-s rajzolás feljavítása.** Kevés kód, de a CPU-költség a részecskék számával nő.
2. **Közös, instancelt GPU-részecske-rajzoló.** ← **Ezt választottuk.** A CPU csak forrásokat ad át, a mozgást és a formát a shader számolja. Egy rendszer szolgálja ki a tüzet, a füstöt, a szikrát, a port és a havat, és később más effektek is használhatják.
3. (elvetve) Compute shaderes, állapotot tartó részecskeszimuláció: túl sok munka a stílusos célhoz képest.

## Felépítés (döntések)
- **Részecske-rajzoló:** egy statikus quad és egy instance-buffer forrásokkal (pozíció, fajta, intenzitás, seed). A részecske életkorát és pályáját a shader számolja az `idő + seed` alapján, állapotmentesen. A forrásoknak, a fajtáknak és a darabszámnak felső korlátja van, a kamerától távoli források részecskéi ritkulnak.
- **Formák:** zajjal torzított, kamera felé néző billboardok. A füstnél soft-particle elhalványítás a mélységpuffer alapján, ha az elérhető, egyébként magasság szerinti halványítás.
- **A fák hajlása:** a fa vertex shaderében. A törzs a magasság négyzetével arányosan hajlik, a koronára kis zajos remegés jön, egy széllökés-hullám végigfut a tájon a szélirányban (`PrevailingWindAngle`). Ez a GPU Gems 3, 16. fejezetében leírt módszer.
- **Hótörés:** a `DisasterSystem`-ben a széltörés logisztikus görbéjének mintájára számolunk, a hóteher (`SnowWaterAt`) × korona × karcsúság alapján (Peltola és mtsai.). Hozzá új `disaster.snowbreak` tunable-ök kellenek. A kidőlt fák `Windthrown`-hoz hasonló jelölést kapnak, hogy a meglévő dőlés-animáció megjelenítse őket.
- **Teszt-gombok:** egy „Zavarás-teszt” blokk a meglévő HUD időjárás-panel mellett. Ide kerül a Tűz (begyújtás a képernyő közepéhez legközelebbi erdős csempén), a Vihar (Storm preset, maximális intenzitás), a Hóvihar (Snow + `ExperimentalSnow`), a Hótörés (hó és hóteher kényszerítése) és az Effektek törlése. Csak debug vagy teszt módban jelennek meg.

## A megvalósítóra bízva
- A pontos instance-elrendezés, a zajfüggvény és a színpaletta (a meglévő HUD és terep színeihez igazítva).
- A részecskeszám-korlátok értékei, a profilozás alapján.
- A hótörés tunable-jeinek alapértékei.
