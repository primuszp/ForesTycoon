# Erdőbirtok játékfelület, 2026. december 15.

## Feladat és megfigyelés

A nagy pálya első 18 m³-es szállítmányához a játékos utat épít, üzemet és telephelyet helyez el, majd sarangot, célt és járművet választ. A tíz építőikon felirata egérrel kereshető meg. A Szállít menü rögtön megnyitja a géplistát, az A–B járat indítása egy másik eszközben van. A hosszú napló elviszi a figyelmet az 50 m³-es célról.

A [Cities Skylines II útépítése](https://www.paradoxinteractive.com/games/cities-skylines-ii/features/road-tools) az építéshez kapcsolja a térkép adatait. A [Transport Fever 2](https://www.wiki.transportfever2.com/gamemanual/userinterface.html) elkülöníti a járatkezelést a járműparktól. Az [Anno 117](https://www.anno-union.com/devblog-the-user-interface-team-and-a-deeper-dive-into-the-visuals/) következetes színnel jelöli a választást. Saját ikonokkal és az erdőbirtok színeivel alkalmazzuk ezeket.

## Döntés

A két, azonos pályán bemutatott változat közül a játékos B-t választotta. Az A bal oldali oszlopa több függőleges helyet hagyna. A B alsó sávja szabadon hagyja a pálya oldalait és rövid utat ad a főművelet és eszközei között. Egyetlen elrendezést tartunk karban.

## Amit játék közben látunk

- Egy felső sávban marad a menü, az évszak és időjárás, a fakészlet, szállítás, egyenleg, erdőállapot és a gyorsgombok. Megőrizzük a trendeket, pénzügyi részleteket, dátumot és az idővezérlést.
- Jobb fent az első aktív küldetés címe, tényleges értéke, célja és haladása látszik. Az éves célokkal működő pályák a saját céljaikat használják. A napló lenyitható, elérhető marad minden cél, az erdőév teendői és az eseményekre ugrás. Ha nincs cél, a napló akkor is működik. Oldalablak vagy forgalmi nézet elől félreáll.
- Alul az öt fő művelet ikonja, neve és Q–T billentyűje, mellettük balra az idő, jobbra a kistérkép. A művelet fölött feliratos eszköztár, színnel és kerettel kiemelt választással, közvetlenül hozzá tartozó beállításokkal. Zárt állapotban a térképé a hely.
- Építéskor látszik a burkolat, a terv hossza, csomópontjai, becsült ára és következménye. A jóváhagyás kiemelt, a visszalépés külön gomb. A kamera a szabad térképrészbe komponálja a nyomvonalat. A gondozás, faanyagtermelés és megfigyelés megőrzi a meglévő eszközöket, előnézetet és visszajelzést.
- Szállításkor közvetlen A–B járat, részletről induló fuvar, járműpark és kisvasút érhető el. A géplista külön kérésre nyílik. A felület jelzi, melyik pont vagy ellenőrzés következik. A térképi és listás választás, gépek, ismétlés, hibák, indítás és követés megmarad. A járat követésekor az eddigi kijelölt járat és teljes hálózat nézet, torlódási adatok és fejlesztés megmarad.
- Tervezői döntés a sötét fenyőzöld alap, világos szöveg, borostyán választás és kiemelt főgomb. 1920×1080 és 1280×720 a két ellenőrzési méret. A keskenyebb sávban rövid címkék, szükség esetén tördelés és görgetés biztosítja az elérhetőséget. A panel fölötti kattintás nem építhet a térképre.

## Megvalósítás határai és elfogadás

A jelenlegi ImGui, HudTheme, GameIcons, térképi címkekerülés, küldetésértékelés és fuvarvázlat közös használata. A kivitelező választja meg a méreteket és a szövegeket. A változás a futó játék kezelőfelületére vonatkozik. A szimuláció, mentésformátum, pályaszerkesztő, árak, irányítás és billentyűk változatlanok, a T az új szállítási választót nyitja. Az eredeti parancsok végzik a munkát. A kijelzéshez nem indul képkockánként új útkeresés.

Ellenőrzés a nagy pályán mindkét méreten, terv és fuvar megnyitásával, a napló és a forgalom ellenőrzésével. Regressziós tesztek az elrendezés geometriájára, a célválasztásra és az érintett játékszabályokra. Független kódellenőrzés és képek a tényleges játékból.
