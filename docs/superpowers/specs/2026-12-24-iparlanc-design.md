# Iparlánc: forrásüzemek a térképen — terv

## Szándék

A papírgyár és az erőmű kaolint, vegyszert és szenet kér. Ma ezeket a játék a telephelyen veszi meg, onnan
viszi bérfuvar vagy ellátóvonat. A telephely így egyszerre bánya és vegyiüzem, a térképen nincs honnan hozni.
A Transport Tycoon (és a FIRS iparkészlet) lényege, hogy az árunak helye van: a forrás valahol áll, termel, és
el kell hordani. Ez a kör a forrást teszi a térképre; a meglévő ellátás megmarad tartaléknak.

## Célok

1. **Három forrásüzem** új üzemfajtaként: Kaolinbánya, Vegyiüzem, Szénbánya. A pályaszerkesztő lerakhatja,
   a játékos megépítheti (a meglévő üzemépítéssel: ár, építőanyag, építési idő, fenntartás).
2. **Termelés véges készletig.** A forrás idővel termel a tárolási határig (`industry.storageLimit`); ha nem
   hordják el, megáll. Az ütem egyelőre rögzített érték a kódban (`SourceOutput`, egység/s).
3. **A közúti ellátás a forrásból indul**, ha van olyan működő forrás, amelynek készlete fedezi a rendelést:
   a fuvar a forrás rakodójától megy, a beszerzési ár elmarad, csak a fuvardíj marad. Ha nincs ilyen forrás,
   minden a régi: a telephelyről jön, beszerzési áron.
4. **Kisvasút a forrástól az üzemig.** Forrásüzem mellől indított vonal a forrás áruját viszi annak az üzemnek,
   amelynek receptje kéri; ingyen rakodik, a be nem fért maradék visszakerül a forrás készletébe. Készterméket
   nem hoz vissza (az a telephelyi vonat dolga).
5. **Látszik:** az üzempanel mutatja a forrás készletét és azt, ha megtelt, a fogadó üzem gombja megmondja, honnan jön
   az áru; a forrás saját modellt kap a modellkönyvtárból, tartalékformával.

## Nem cél

- Térképi vevők a késztermékre (C változat), saját flotta tetszőleges áruval (B változat).
- A forrás kimerülése, több termék egy forrásból, árváltozás.
- Új szabályképlet (hook): a meglévő `industry.*` képletek elegek. Hangolóérték sem készül: egy új kulcs öt helyen kérne bejegyzést.

## Kudarc volna

- Régi mentés vagy forrás nélküli pálya másképp viselkedik, mint eddig.
- A forrás lebontása betölthetetlen mentést hagy (úton lévő fuvar, vonal).
- A forrás fát fogad, vagy a rönkszállító célpontként kínálja.

## Megközelítések

- **A. Forrás = üzemfajta (választott).** A `ForestIndustry` három új értéke; a forrás a meglévő `Sawmill`
  osztály példánya üres recepttel. A készlet a már mentett `Output − Shipped`. Építés, bontás, mentés,
  szerkesztő, panel készen van. Ára: a vasúti kód „telephely” feltételeit „ellátó állomásra” kell tágítani.
- B. Külön `IndustrySource` osztály saját listával. Tisztább név, de új mentési rekord, új bontási ág, új
  szerkesztőlista, új rajzoló — ugyanazért a viselkedésért.
- C. A telephely „raktárrá” alakítása árufajtánként. Nem ad helyet az árunak a térképen, a cél elvész.

## Döntések a megvalósítónak

- Az enum csak a végén bővül (a mentés és a parancsnapló számként tárolja).
- A forrásból hozott áru beszerzési ára nulla, a saját és a pályán talált forrásnál is. Ez adja az ösztönzést.
- A bérfuvar `Freight.Depot` mezője forrásból indulva a forrás csempéje; a bontás az ilyen fuvart is kiveszi.
- A forrásvonal nem faanyagjárat: a járatmérleg listájában és az évzárón nem szerepel.
