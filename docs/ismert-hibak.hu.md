# Ismert hibák és nem ellenőrzött területek

A lista 2027. január 1-jén frissült. Ide kerül minden feltárt, de még ki nem javított hiba, és külön az, amit nem ellenőriztünk. Javítás után a tételt töröljük innen; a javítás a Git-történetben marad.

## Nyitott hibák

### Vonszoló traktor

- **Átfedés a sarangnál.** A vonszoló és a processzor egymásba lóghat, amikor ugyanannál a sarangnál dolgoznak.
- **Egyenes szálfa.** A vonszolt szálfa merev, nem hajlik a domborulatokon. A gallyazás és a darabolás mozdulata minden törzsvastagságnál ugyanaz.
- **Ágak a favágó útjában.** A favágó a saját fájának ágait menet közben levágja, a szomszéd fák lelógó ágain viszont átsétál.

### Kihordó

- **Sematikus gém.** Ha a rönk a teleszkópos kinyúlással sem érhető el, a daru a modell helyett a sematikus (narancs-szürke) gémre vált (`ForestMachineRenderer.DrawCraneTransfer`, `ForwarderCraneRig.Telescope`).

### Közúti forgalom

- **Kiforduló kamion és várakozó autó.** A malomból induláskor kiforduló tehergépkocsi hozzáérhet az út szélén álló szolgálati autóhoz. A `--mixed-traffic-estate` próba 10 800 lépésében öt járműpárnál, összesen 51 lépésen át fordult elő, ezért a próba hibával áll le.

### Látványgépek

- **Üzemudvar.** A rönkrakodó és a targonca helye az üzemhez képest rögzített; szomszédos fába vagy épületbe belelóghatnak, és lejtős telken is vízszintesen állnak. Nem mozognak.
- **Útépítők.** Csak ott jelennek meg, ahol az új út három egyenes, friss csempében végződik; rövidebb vagy kanyarban végződő szakasznál nem. A billencs dőlése az utolsó két csempe lejtéséből számolódik, törésponton eltérhet a tereptől. Hangjuk nincs.

## Hiányzó játékszabály (nem hiba, de eltér a szakirodalomtól)

- A vonszolónak nincs külön lejtőszabálya.
- A vonszoló a kihordó tengelygeometriáját használja 2,5 m-es rögzített tengelytávval; az editor Járművek oldalán nincs külön profilja.
- A csomagban nincs kanalas kotró, ezért kotró nem került a játékba.
- Az útépítés azonnali; az építőgépek csak látvány.

## Nem ellenőrzött

- Az útépítő gépek dőlése valódi lejtős úton (csak mesterségesen megdöntött próbaképen láttuk).
- A tehergépkocsi első kerekeinek kormányzása és a pótkocsi követése éles kanyarban, közelről.
- A rakodók lejárói (az út és a rakodó csatlakozása) az új, keskeny útosztályokkal.
- A hosszú szerelvény illeszkedése az állomási peronhoz játék közben. A rövid pályán használt alapmodelleket és az ívben forduló forgóvázakat automatizált teszt ellenőrzi.

## Tároló

- A GitHubon lévő `engine-slim` ág nincs beolvasztva a fő ágba.
- Két régi félretett mentés (stash) van helyben: „Safety backup before GitHub sync 2026-11-14” és „user local changes before worktree merge”.
