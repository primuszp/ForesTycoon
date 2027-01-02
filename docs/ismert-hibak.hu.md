# Ismert hibák és nem ellenőrzött területek

A lista 2027. január 2-án frissült. Ide kerül minden feltárt, de még ki nem javított hiba, és külön az, amit nem ellenőriztünk. Javítás után a tételt töröljük innen; a javítás a Git-történetben marad.

## Nyitott hibák

### Vonszoló traktor

- **Átfedés a sarangnál.** A vonszoló és a processzor egymásba lóghat, amikor ugyanannál a sarangnál dolgoznak.
- **Egyenes szálfa.** A vonszolt szálfa merev, nem hajlik a domborulatokon. A gallyazás és a darabolás mozdulata minden törzsvastagságnál ugyanaz.
- **Ágak a favágó útjában.** A favágó a saját fájának ágait menet közben levágja, a szomszéd fák lelógó ágain viszont átsétál.

### Kihordó

- **Sematikus gém.** Ha a rönk a teleszkópos kinyúlással sem érhető el, a daru a modell helyett a sematikus (narancs-szürke) gémre vált (`ForestMachineRenderer.DrawCraneTransfer`, `ForwarderCraneRig.Telescope`).

### Közúti forgalom

- **Kiforduló kamion és várakozó autó.** A malomból induláskor kiforduló tehergépkocsi hozzáérhet az út szélén álló szolgálati autóhoz. A `--mixed-traffic-estate` próba 10 800 lépésében öt járműpárnál, összesen 51 lépésen át fordult elő, ezért a próba hibával áll le.

- **Útról letért kocsi.** Ha egy szerelvény annyira letér az útról, hogy kormányzással nem jut vissza, nyolc perc várakozás után lassan, oldalra csúszva áll vissza a sávjába (`SettleOnLane`). Addig a mögötte jövők várnak.

### Látványgépek

- **Üzemudvar.** A rönkrakodó és a targonca helye az üzemhez képest rögzített; szomszédos fába vagy épületbe belelóghatnak, és lejtős telken is vízszintesen állnak. Nem mozognak.
- **Útépítők.** Csak ott jelennek meg, ahol az új út három egyenes, friss csempében végződik; rövidebb vagy kanyarban végződő szakasznál nem. A billencs dőlése az utolsó két csempe lejtéséből számolódik, törésponton eltérhet a tereptől. Hangjuk nincs.

## Hiányzó játékszabály (nem hiba, de eltér a szakirodalomtól)

- A vonszolónak nincs külön lejtőszabálya.
- A vonszoló a kihordó tengelygeometriáját használja 2,5 m-es rögzített tengelytávval; az editor Járművek oldalán nincs külön profilja.
- A csomagban nincs kanalas kotró, ezért kotró nem került a játékba.
- Az útépítés azonnali; az építőgépek csak látvány.
- Egy csempén a természetes újulat és az értékelés egyetlen fafajjal számol; elegyes állományhoz a felújulást, a leltárt és az árazást együtt kell bővíteni.

## Nem ellenőrzött

- **Verseny.** A nehézséget csak gépi játékossal mértük, emberi játékos még nem játszotta végig a 25 évet. Induláskor a rivális birtokértéke kb. 7%-kal nagyobb, az első év végére kiegyenlítődik. A rivális csődje a próbákban magától nem fordult elő, csak eladósított mentésen láttuk.
- A nyitott szerkesztő faelőzményeinek memóriája nagy pályán (2026 novemberében 128×128 csempén kb. 137 MiB volt).
- Az útépítő gépek dőlése valódi lejtős úton (csak mesterségesen megdöntött próbaképen láttuk).
- A tehergépkocsi első kerekeinek kormányzása és a pótkocsi követése éles kanyarban, közelről.
- A rakodók lejárói (az út és a rakodó csatlakozása) az új, keskeny útosztályokkal.
- A hosszú szerelvény illeszkedése az állomási peronhoz játék közben. A rövid pályán használt alapmodelleket és az ívben forduló forgóvázakat automatizált teszt ellenőrzi.

## Tároló

- A GitHubon lévő `engine-slim` ág nincs beolvasztva a fő ágba.
