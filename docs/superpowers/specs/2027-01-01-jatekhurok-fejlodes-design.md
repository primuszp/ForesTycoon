# Játékhurok és fejlődési fa: terv

2027-01-01 · jóváhagyta a tulajdonos („Igen mehet”).

## Szándék

A szimuláció kész, de nincs benne mire gyűjteni. A játék végigjátszásakor ezt láttuk:

- Az első telephely ingyen hozza a processzort, a kihordót és a teherautót; a malom, a papírgyár és az erőmű ingyen lerakható.
- A saját üzem veszteséges: 1 m³ rönkből 4 eFt értékű áru lesz, az idegen malom ugyanezt 90–220 eFt-ért veszi át.
- Az ajánlott pályán 600 m³ fa áll. Egy 10 000 eFt-os gép ott aligha térül meg.
- A naptár gyorsítása a gépeket nem gyorsítja, ezért elviszi az idényt: májustól decemberig 0 m³ ért be.
- A gépvásárlás összecsukott sorban, kép nélkül van, az építés gombjain nincs ár.

A cél a teljes kör: **vágás → eladás → új gép → több fa → saját üzem → drágább termék**, olcsó gépekkel indulva, fejlődési fával.

## Célok

1. **Fejlődési fa.** Minden elemhez kell az előző elem, egy teljesítmény és egy megnyitási díj. Öt ág: Kitermelés, Szállítás, Telephely, Erdő, Feldolgozás.
2. **Induló birtok és pénz.** Új „Pályafutás” pálya a Kettős-gerinc terepén: csörlős vonszoló brigáddal, régi teherautó, rakodógépes rakodó, 3 000 eFt, 5 000 eFt hitelkeret. Az ajánlott pálya ez lesz.
3. **Működő árak.** A saját üzem nyereséges; minden üzemfajtának saját ára van; ingyen üzem a pályafutásban nem építhető.
4. **Négy képernyő** a jóváhagyott látványtervek szerint: Fejlődés ablak, Gépek (vásárlás képekkel), Építés fülekkel és árakkal, „Következő fejlesztés” kártya.
5. **Ugrás az idényig:** a naptár 48×-ra vált, és a következő ültetési, gyérítési vagy döntési idény első napján magától visszaáll 1×-re.
6. **Két új kocsi:** a régi kék teherautó (6 m³, daru nélkül) és a hátsódarus kocsi (12 m³, saját daruval), a saját modelljükkel, méretükkel és mozgásukkal.

## A fa

| Ág | Elem | Előző | Teljesítmény | Díj (eFt) | Megnyit |
|---|---|---|---|---|---|
| Kitermelés | Csörlős vonszoló | – | induló | – | vonszoló 3 000 |
| | Processzor | vonszoló | 50 m³ átadott fa | 1 500 | 10 000 |
| | Kihordó | processzor | 120 m³ | 1 000 | 7 000 |
| Szállítás | Régi teherautó | – | induló | – | 1 500, rakodógép 2 000 |
| | Hátsódarus kocsi | régi teherautó | 20 m³ | 500 | 2 800 |
| | Darus pótkocsis | hátsódarus | 100 m³ | 1 000 | 4 000 |
| | Nyerges szerelvény | pótkocsis | 250 m³ | 1 000 | 3 000 |
| | Erdei kisvasút | nyerges | 400 m³ | 2 000 | pálya, állomás |
| Telephely | Telephely, földút | – | induló | – | földút, nyom, sarang |
| | Makadám, kitérő, parkoló | telephely | 25 m³ | 300 | parkoló 1 500 |
| | Aszfaltút | makadám | 150 m³ | 500 | aszfalt, közút |
| | 2. telephely, tűzoltó | makadám | 250 m³ | 500 | 4 000, tűzoltóautó 6 000 |
| Erdő | Ültetés, ápolás | – | induló | – | |
| | Erdészház | ültetés | 0,5 ha ültetés | 500 | 4 000 |
| | Vadgazdálkodás | erdészház | 2 ha ültetés | 300 | les, etető, sózó |
| Feldolgozás | Eladás idegen malomnak | – | induló | – | |
| | Saját fűrészüzem | eladás | 180 m³ | 1 500 | 10 000 |
| | Fatelep | fűrészüzem | 40 egység fűrészáru eladva | 1 000 | 4 000 |
| | Hőerőmű, szénbánya | fűrészüzem | 350 m³ | 2 000 | 17 500; 7 500 |
| | Papírgyár | hőerőmű | 550 m³ | 3 000 | 30 000 |
| | Nyomda, segédüzemek | papírgyár | 20 egység papír eladva | 1 500 | 12 500; 7 500 |

A küszöbök és díjak kiinduló értékek; a próbajáték mérése után módosulhatnak, hogy a teljes fa nagyjából 4–6 óra legyen 1×-en.

## Árak (alapértelmezett szabályok)

- Termék: fűrészáru 260, papír 400, áram 150 eFt egységenként. Vevőnél +25%.
- Beszerzés a telephelyről: munkaerő 10, építőanyag 40, kaolin 60, vegyszer 80, szén 140, élelem 1 eFt egységenként. A térképi forrásból továbbra is csak a fuvar kerül pénzbe; a szénbánya fele annyit termel, mint a többi forrás, hogy az erőmű erdő nélkül ne legyen pénzgép.
- Üzemek ára a szabály alapárának (20 000, a Pályafutás pályán 10 000) szorzata: fűrészüzem 1; erőmű 1,75; papírgyár 3; bányák és vegyiüzem 0,75; fatelep 0,4; nyomda 1,25.

## Nem cél

- Rönkasztal, kérgező, fűrészsor, aprító az üzemekben (külön terv).
- Gépek eladása, több hitel, kamat, évszám szerinti megjelenés.
- A fa szerkesztése a pályaszerkesztőben.

## Kudarc volna

- Régi mentés vagy a többi pálya zárolva indul, vagy nem tölthető be.
- Megkerülhető zár: a szabályt a szimuláció mondja ki, a felület csak mutatja.
- Zsákutca: a játékosnak nincs pénze és gépe sem a folytatáshoz. Az induló gépek nem vehetők el, a hitelkeret fedezi a fuvart.
- A megvásárolt modellek fájlja a nyilvános tárolóba kerül.

## Megközelítések

1. **Teljesítmény + díj (választott).** A díj döntést ad: melyik ágon haladok.
2. Csak teljesítmény: idővel minden magától megnyílik, kevés a döntés.
3. Évszám szerint: a naptár pörgetése elég volna.

## Felépítés

- **Szimuláció.** `DevelopmentTree` az elemek állandó listája. A `WorldState.Career` az állapot (induló pénz, megnyitott elemek, összes ültetett csempe); null = szabad játék, minden nyitva. A megnyitás parancs, így visszajátszható. A zárat a vásárló és építő parancsok kérdezik meg.
- **Pálya.** A `WorldScenario.Career` mező (pénz, induló gépek, rakodógépes rakodók) kapcsolja be.
- **Mentés.** Elhagyható `Career` mező. Az üzemárak szabálya a kódban változik, ezért a futásidejű szabályverzió lép, a régi mentések átveszik.
- **Felület.** A portrékat a saját modellekből előre rajzolt képlap adja (`Assets/UI/portraits.png`), a diagnosztika `--portraits` kapcsolójával újragyártható.

## A megvalósítóra bízva

Fájlnevek, a kártyák pontos mérete keskeny ablakban, a hangok, a bemérés utáni végleges számok.

## Ellenőrzés

Egységtesztek (fa, zárak, pénz, mentés, régi mentés, ugrás), a teljes tesztsor, próbajáték a valódi ablakban képekkel, és egy mért pályafutás-próba.
