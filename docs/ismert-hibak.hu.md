# Ismert hibák és nem ellenőrzött területek

Állapot: 2026-12-25, `main` = `44901de`. Ide kerül minden feltárt, de még ki nem javított hiba, és külön az, amit nem ellenőriztünk. Javítás után a tételt töröljük innen; a javítás a Git-történetben marad.

## Nyitott hibák

### Vonszoló traktor

- **Sematikus gém.** Ha a rönk a teleszkópos kinyúlással sem érhető el, a daru a modell helyett a sematikus (narancs-szürke) gémre vált (`ForestMachineRenderer.DrawCraneTransfer`, `ForwarderCraneRig.Telescope`). A kihordónál ugyanez a tartalék él, ott ritkább.
- **Átfedés a sarangnál.** A vonszoló és a processzor egymásba lóghat, amikor ugyanannál a sarangnál dolgoznak.
- **Egyszerű köteg.** A húzott rönkök egyenes hengerek a traktor mögött; nincs csörlőkötél vagy lánc, és a köteg nem követi a terep egyenetlenségét (`SkidFrame`).

### Látványgépek

- **Üzemudvar.** A rönkrakodó és a targonca helye az üzemhez képest rögzített; szomszédos fába vagy épületbe belelóghatnak, és lejtős telken is vízszintesen állnak. Nem mozognak.
- **Útépítők.** Csak ott jelennek meg, ahol az új út három egyenes, friss csempében végződik; rövidebb vagy kanyarban végződő szakasznál nem. A billencs dőlése az utolsó két csempe lejtéséből számolódik, törésponton eltérhet a tereptől. Hangjuk nincs.

## Hiányzó játékszabály (nem hiba, de eltér a szakirodalomtól)

- A vonszolás nem okoz több talajkárt, mint a kihordás.
- A vonszoló ugyanazt az 5 m-es rönköt húzza, amit a kihordó visz; hosszúfás (darabolatlan törzs) vonszolás nincs.
- A vonszolónak nincs külön lejtőszabálya.
- A vonszoló a kihordó tengelygeometriáját használja 2,5 m-es rögzített tengelytávval; az editor Járművek oldalán nincs külön profilja.
- A csomagban nincs kanalas kotró, ezért kotró nem került a játékba.
- Az útépítés azonnali; az építőgépek csak látvány.

## Nem ellenőrzött

- Az útépítő gépek dőlése valódi lejtős úton (csak mesterségesen megdöntött próbaképen láttuk).
- A tehergépkocsi első kerekeinek kormányzása és a pótkocsi követése éles kanyarban, közelről.
- Két mozgó tehergépkocsi találkozása makadámúton; az erdei gép kikerülése szembejövő forgalom mellett.
- A rakodók lejárói (az út és a rakodó csatlakozása) az új, keskeny útosztályokkal.
- A hosszabb szerelvény rövid vonalon, állomáson és ívben.
- A teljes, kb. 20 perces tesztkészlet: a fejlesztés közben csak célzott tesztek futnak.

## Tároló

- A GitHubon lévő `engine-slim` ág nincs beolvasztva a fő ágba.
- Két régi félretett mentés (stash) van helyben: „Safety backup before GitHub sync 2026-11-14” és „user local changes before worktree merge”.
