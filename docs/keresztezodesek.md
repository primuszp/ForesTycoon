# Elsőbbség négyirányú kereszteződésben

## Mit csinálnak a vizsgált szimulátorok?

Az előző tervben hivatkozott Godot-szimulátorban a megállási döntés többek között útlezárást, gyalogosokat és jelzőlámpát kezel. A vizsgált függvényben nem találtam külön szabályt a négyirányú, kölcsönös várakozás feloldására. [Godot Traffic Simulator, SimulationEngine.cs](https://github.com/AndreasBurbach/godot-traffic-simulator/blob/72555ef4018e87874180026c424c6e7c1f8d2994/simulation/Engine/SimulationEngine.cs#L102-L160)

A SUMO egyenrangú utaknál végigköveti az egymásra váró járműveket. Ha a lánc visszaér a kiinduló ponthoz, a jármű a manővertől függő valószínűséggel visszavonja a belépési igényét. [MSVehicle.cpp](https://github.com/eclipse-sumo/sumo/blob/82ccecb8bcffde1c7af523a77c9fd25f7834f5db/src/microsim/MSVehicle.cpp#L3021-L3044)

A minden irányból kötelező megállás külön eset. A SUMO összeveti a várakozási és érkezési időket, és az egybeeső érkezéseket véletlen eltéréssel választja szét. [MSLink.cpp](https://github.com/eclipse-sumo/sumo/blob/82ccecb8bcffde1c7af523a77c9fd25f7834f5db/src/microsim/MSLink.cpp#L1185-L1206), [MSVehicle.cpp](https://github.com/eclipse-sumo/sumo/blob/82ccecb8bcffde1c7af523a77c9fd25f7834f5db/src/microsim/MSVehicle.cpp#L5543-L5546)

Az A/B Street előrébb veszi a visszatorlódással fenyegető sorokat, és a várakozás kezdete szerint is rendez. A megállás utáni ütemezés lehetőséget ad a következőnek, ha a korábbi igénylő nem tud elindulni. [Sorba rendezés](https://github.com/a-b-street/abstreet/blob/0964f29315820c91b171b585eb51e300164e9197/sim/src/mechanics/intersection.rs#L212-L227), [megállás utáni döntés](https://github.com/a-b-street/abstreet/blob/0964f29315820c91b171b585eb51e300164e9197/sim/src/mechanics/intersection.rs#L845-L880)

## A ForesTycoon szabálya

1. A már belépett járműnek helyet kell hagyni a kijutáshoz. A kamionnál a pótkocsi helyigénye is számít.
2. A vegyes forgalom közös döntésénél az álló sor mögé be nem férő személyautó vagy furgon a vonalnál marad. A foglalt kijárat miatt nem tarthatja fel a szabad keresztirányt.
3. Az egymást akadályozó igények közül a meglévő rendezés választ. A vegyes forgalomban a várakozási érték, a rakomány, a távolság és a típus után végül a járműazonosító dönt. A kamionok saját zónafoglalása a tényleges várakozási időt is figyeli. Az autókhoz nem tartozik külön várakozási óra.
4. Ha a kamion legalább öt szimulációs másodperce vár, a kanyarodáshoz szükséges vonal előtt áll, és olyan autót engedne el, amely a saját kijáratán álló sor miatt nem indulhat, átmenetileg elengedi az előzetes foglalását. Ettől a keresztirány megkaphatja a csomópontot. A fizikailag bent lévő jármű elsőbbsége megmarad.
5. A két, egymással szemben egyenesen haladó jármű széles úton egyszerre is átmehet. Az összeérő íveket a rendszer külön engedi el. Foglalt kijáraton az udvariasság sem jogosít áthajtásra.

## Ellenőrzés

A `FourSimultaneousApproachesAllClearTheJunction` kilenc esetben vizsgálja a négy jármű beérkezését, az átfedést és a célba jutást. A `FourWayQueueYieldsWhenTheFirstCarsExitIsBlocked` két álló kocsisort helyez a kijáratokhoz. Először a szabad keresztirány jut át, majd a sorok eltávolítása után a másik kettő.

A `TruckWaitingForAQueuedCarReleasesItsApproachForCrossTraffic` a kanyarodásra váró kamion esetét ellenőrzi. Az eredeti hiba esetén a keresztező kamion a szabad útra várt, bár a kereszteződés üres volt.

A `--mixed-traffic-estate` próba a forgalomban és a terepi munkánál látható autókat is ellenőrzi. A `contacts.log` minden érintkező járműpárt lépésenként rögzít, így egyetlen hosszabb érintkezés több sort is eredményez.

## Sorok, fordulók és rakodók

A [részletes összehasonlítás](kozlekedesi-szimulacio.md) tartalmazza a szakirodalmat, a forráskódokat és a mérés megismétlését.

A megállás helyét a jármű referenciahelyétől számítjuk. A szolgálati autó középpontja fél csempe, egy fél autóhossz és további 75 cm távolságra áll a csomópont közepétől. A kamionnál a nyerges vontató hátsó tengelye a referencia. Széles úton a fülke orrának helyigénye és a legalább 1,05 csempés tengelytávolság közül a nagyobb érvényes. Több egymáshoz közeli csomópont foglalható együtt úgy, hogy a jármű az első vonalnál áll meg. A szemből beforduló pótkocsi, a szűkület és a közvetlen rakodókapcsolat több helyet igényelhet. A 2,7 csempés védőtáv általános lerövidítésekor az egyik pótkocsi kijutását elzárta egy szembejövő fülke.

A sorban álló személyautók között az alapbeállítás 2 m. A követési időből számított távolság a lassabb jármű sebességével nő, a fékezést a mozgásmodell külön számítja. A megforduló autó és a meghibásodott jármű körül több hely marad. A kétágú ívekben is egyeztetni kell a szembejövőkkel. Az ív elhagyása után az utolsó járműtest helyzete számít.

A rakodóhoz vezető utolsó csomópont elhagyása nem szünteti meg a behajtó szerelvény helyfoglalását. Útvonalváltozáskor két teherautó is az új belépési határ mögé kerülhet. A rakodó felé ugyanazon az úton haladó két jármű közül az elöl lévő kapja a helyet. A telepen belül tartózkodó üres visszatérő első percében a beérkező rakományok előnyt kapnak. Utána ismét számít a várakozás kora. A biztonsági feltételek és a már folyó rakodás védelme végig érvényben marad.

Átmenő úton, ha a rakodó mindkét oldalán egyenes útszakasz van, a telephelyi megfordulásnál a rendszer az induló irány két oldalán vizsgálja az épületek helyét és a térkép szélét. Ha a tervezett oldalt épület foglalja el és a másik oldal szabad, a kormányzás és a forgalmi előrejelzés ugyanazt a szabad oldalt választja. Ez helyi vizsgálat. Szűk vagy mindkét oldalon beépített udvaron a teljes szerelvény számára szabad pálya keresése még külön feladat.

A rakodóból már kihajtott kamion a fordulási ív ellenőrzésekor akkor is akadály marad, ha a foglalása egyetlen lépésre megváltozik. Ha egy mozgó pótkocsi belóg a visszakanyarodó szerelvény következő 90 centiméterének biztonsági sávjába, a forduló jármű kivárja, amíg az útja felszabadul.

A meghibásodott jármű kikerüléséhez a kamion a visszasorolás végétől a következő kanyar vagy csomópont védővonaláig is ellenőrzi a helyet. Így a sor elejére érve a kamion a saját sávjában tud várni.
