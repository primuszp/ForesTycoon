# Figurakészítő környezet és a két erdőmunkás javítása – terv

**Állapot:** jóváhagyva · 2027. január 2.

**Módosítás (2027. január 2., a tulajdonos döntése):** a régi testek javítása helyett új, lapolt testek készülnek a tulajdonos koncepciórajzai szerint
(`docs/figurak/`), a meglévő csontvázra és mozdulatokra (`build_man.py`). Ahol a lentiek a régi test megtartásáról szólnak, ez érvényes. Cél: 800–1500
háromszög, 6–7 fejmagasság, lapos árnyalás, szem és száj nélkül, cserélhető felszerelés. Kész: kötöző (rakodásirányító) és favágó (fakitermelő).
Hátravan: erdész és mozdonyvezető – ezekhez előbb szerep kell a játékban. A csontváz egyelőre 51 csontos marad a javasolt 18–24 helyett, mert a
mozdulatok erre készültek. A `run_in_blender` és a `stress_poses` kimaradt: a szkriptek közvetlenül futnak, az utóbbi a csontjaink nevét nem ismeri.

## Cél

A Claude és a ChatGPT (Codex) ugyanazzal a skillel, ingyenes eszközökkel tudjon mozgó figurát javítani és készíteni a játékhoz. Az első feladat a két meglévő ember, a kötöző (`man-choker.glb`) és a favágó (`man-faller.glb`) rendbetétele.

Nem cél: fizetős generátor vagy API-kulcs, fotórealisztikus ember, arcmimika, új mozdulat, a motor bővítése. Állat és új ember csak ezután, külön kérésre.

Hibának számít, ha a figurák elvesztik a mostani, barátságos makettjellegüket, vagy ha a munkájuk a játékban elcsúszik a fától, kötéltől.

## Amit a két figurán mértünk

Blender 5.3.1, klipenként 25 időpont. A szerkeszthető forrásuk nem került elő, csak a GLB van meg.

| Hiba | Kötöző | Favágó |
|---|---|---|
| A fej oldalra billen | `idle`: végig 18–47°, sosem egyenes; `walk`, `wave`: 10–13° | `idle`: −23–10°; `wave`: 10–13° |
| A térd állva is be van hajlítva | legalább 22° | legalább 22° |
| A fűrész a talajszint alá ér | – | `buck` 20 cm, `limb` 12 cm |
| A térd vagy talp a talajba süllyed | `haul` 2,4 cm, `walk` 1,8 cm | `fell` 5,7 cm, járás 2,8 cm |
| Felület | szakadt gallér az állnál; csipkés mellényszél; a kesztyű átüt a mandzsettán; összeolvadt ujjak; töredezett szemöldök | gyűrött fényvisszaverő csík és öv; a sisakrostély elválik a sisaktól |

Ami jó, és marad: a klipek varrata (legfeljebb 9 mm eltérés), a járás sebessége, a súlyozás (legfeljebb 4 csont, súlyozatlan csúcs nincs), az arányok és a színek.

## Megközelítések

**A figurák**

1. **Javítás a meglévő modellen (javasolt).** Marad a csontváz, a klipnevek és a stílus; csak a rossz részeket építjük újra. A kötöző keze a favágó jobb kezéből készülhet.
2. Új test szabad emberalapból (például MakeHuman). Tisztább háló, de más stílus, és minden mozdulatot újra kell illeszteni.
3. Teljes újraépítés nulláról. A legtöbb munka, és a jó részek is elvesznek.

**A környezet**

1. **Egy saját skill a repóban, a két csomag bevált szkriptjeivel (javasolt).** Rövid, a játék szabályait ismeri, és mindkét asszisztens ugyanazt látja.
2. A két csomag teljes telepítése. Gyors, de 29 skillből néhány kell, és egyik sem ismeri a játék korlátait.
3. Élő Blender-kapcsolat (MCP). Kézi közös munkához jó, de nem ismételhető, és nincs rá szükség.

## A környezet

- **Blender 5.3.1**, hordozható, a hivatalos oldalról, ellenőrzött összeggel: `%USERPROFILE%\Tools\blender-5.3.1-windows-x64`. A szkriptek a `BLENDER_EXE` változóból találják meg.
- **Skill:** `.agents/skills/forestycoon-figurak/`, ezt olvassa a Codex. A Claude a `.claude/skills/forestycoon-figurak/SKILL.md` rövid fájlból jut ugyanoda, hogy ne legyen két eltérő példány.
- **Átvett szkriptek**, a licencükkel (MIT) és a `THIRD-PARTY-NOTICES.md` bejegyzésével:
  - EL4CTEO: `run_in_blender`, `_bpyx`, `rig_check`, `loop_check`, `stress_poses`, `bake_action`;
  - majidmanzarpour: `review_render`, `compose_review`, `validate`, `roundtrip`.
- **Saját szkript:** egyetlen ellenőrző. A GLB-t a játék korlátaihoz méri (64 csont, 4 hatás, beágyazott PNG, nincs morph), és méri a fej dőlését, a térdet, a talajt, a varratot és a talp sebességét.
- **Források:** `tools/figures/*.blend`, verziókezelve, hogy többé ne vesszenek el. 30 képkocka/másodperc: a klipek hossza erre jön ki egészre, 24-nél a varratvizsgálat hamis hibát jelez.

Kipróbálva a kötözőn: `validate`, `roundtrip`, `loop_check`, `bake_action --list` fut. A többi még nem.

## A javítás menete

1. A GLB-kből szerkeszthető `.blend` készül. Változtatás nélkül visszaexportálva ugyanazt a pózt kell adnia.
2. **Kötöző, mozgás:** egyenes fej, természetes térd, talaj.
3. **Kötöző, felület:** gallér, mellény, mandzsetta, kéz, szemöldök.
4. Előtte–utána képek és játékbeli felvétel. **Itt a tulajdonos dönt, mielőtt a favágó következik.**
5. **Favágó:** ugyanez, továbbá a fűrész, a rostély, a csík és az öv.

## Kész, ha

- a fej álló és járó klipben legfeljebb 5°-ot dől oldalra, a körbenézés forgatás marad;
- a térd állva 5–10°;
- a test legfeljebb 1 cm-rel, a fűrész legfeljebb 2 cm-rel megy a talaj alá, és a vágás továbbra is a rönköt éri;
- a talp a `CrewRenderer` sebességeihez illik (1,435; 1,26; 0,822 m/s);
- a klip- és csontnevek, köztük a kötelet fogó `handR`, változatlanok;
- a háromszögszám nem nő (17 352 és 25 278);
- a közeli képeken nincs átütés vagy szakadás, a `--play-clips` felvételen pedig jól mozognak;
- a figurákat érintő célzott tesztek átmennek. A teljes tesztsor nem fut.

## Kockázat

A test és a ruha több tucat különálló, egymásba csúszó darab (34, illetve 121). A gallér és a mellény pereme ezért valószínűleg újraépítést kér, nem simítást. Ha a kötözőnél ez nem hoz elég jó eredményt, a 4. lépésnél a 2. megközelítés még választható.
