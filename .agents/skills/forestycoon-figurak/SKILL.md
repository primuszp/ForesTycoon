---
name: forestycoon-figurak
description: ForesTycoon embereinek és állatainak építése, javítása és animálása Blenderben, fizetős szolgáltatás nélkül. Használd, ha a játék man-*.glb figuráihoz vagy egy új mozgó szereplőhöz kell test, ruha, tartás, járás vagy más mozdulat, vagy ha ellenőrizni kell, hogy egy figura játékba való-e.
---

# ForesTycoon-figurák

A kinézet mintája a tulajdonos három koncepciórajza: `docs/figurak/` (karakterlap, modellezési lap, dioráma). **Új figura előtt nézd meg őket.**
Lapolt, lapos árnyalású modellvasúti figurák: 6–7 fej magasak, zömökek, nagy bakanccsal és felhajtott szárral, szakmánként erős ruhaszínekkel.
**Nincs szem és száj**; a személyiséget a mozgás adja. A test 800–1500 háromszög, a kézi szerszámmal együtt legfeljebb 1750: sok ember mozog
a pályán, és a játék mindet teljes részletességgel rajzolja.

Blender 5.3.1 (hordozható): `C:\Users\primuszpeter\Tools\blender-5.3.1-windows-x64\blender.exe`. Más gépen a hivatalos blender.org-letöltés is jó.
A parancsok a tároló gyökeréből futnak; lent `blender` ezt a programot, `S` a `.agents/skills/forestycoon-figurak/scripts` mappát jelenti.

## Menet

1. A forrás a `tools/figures/<név>.blend`. Ha nincs: `blender -b --factory-startup --python-exit-code 1 --python S/figure.py -- open <név>.glb <név>.blend`
2. Dolgozz **másolaton**, és csak a kész, ellenőrzött eredményt másold vissza.
3. Test: `blender -b be.blend --python-exit-code 1 --python S/build_man.py -- choker ki.blend` (vagy `faller`) – új testet épít a meglévő csontvázra; a mozdulatokhoz nem nyúl.
   A szakmák ruhája és színei a `LOOKS` táblában vannak, a felszerelés a testrészeknél. Új szakmához ezt bővítsd, ne új modellt kezdj.
4. Tartás: `blender -b ki.blend --python-exit-code 1 --python S/stance.py -- [mozdulat ...]` – fej egyenesen, álló láb majdnem nyújtva, talp, térd és szerszám nem megy a földbe.
   Új bakancs után a járásokra mindig kell. Ugyanarra a mozdulatra ne futtasd sokszor: minden futás kicsit egyenesebbre fordítja a fejet.
5. Kivitel: `blender -b ki.blend --python-exit-code 1 --python S/figure.py -- export <név>.glb`
6. Ellenőrzés: `blender -b --factory-startup --python-exit-code 1 --python S/figure.py -- check <név>.glb 1500` (favágó: 1750) – a végén `FIT` kell.
7. **Nézd meg**: `figure.py -- stills <név>.glb mappa [mozdulat kocka]` és `clips <név>.glb mappa`. A nehéz pózok: `choke 95`, `haul 20`, `wave 48`.
   A számok nem mutatják az átütést és a rossz színt.
8. A játék rajzolójával: `ForesTycoon.Diagnostics --play-clips jelenet.txt modellmappa kimenet` (a formátum a `ModelClipPreview.cs` elején).
9. Célzott tesztek: `dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~SkidderCrewTests|FullyQualifiedName~GlbValidationTests|FullyQualifiedName~AnimatedGlbTests"`.
   A teljes tesztsor nem kell.
10. Új kinézetet először **egy** figurán mutass meg a tulajdonosnak, előtte-utána képpel.

## A játék feltételei

- Részletesen: `docs/model-import-contract.md`. Röviden: legfeljebb 64 csont, pontonként 4; beágyazott PNG; csak alapszín; nincs morph, normal map, Draco.
- A figura +X felé néz, talpa z = 0, mérték a méter, 30 képkocka/mp.
- A mozdulatok neve kötött (`idle walk haul choke unhook wave`, favágónál még `walk-saw fell limb buck`); a `handR` csont fogja a kötelet.
- A járás üteme a `CrewRenderer.cs`-ből jön (`PACE` a `figure.py`-ban). Ha az egyik változik, a másik is.

## Tanulságok

- A ruha a test **színe** legyen, ne második réteg: a külön mellény guggoláskor átüt.
- Az árnyékolás a palettaképben van: minden színnek egy oszlopa van sötéttől világosig, és a `build_man.py` a lap takartsága szerint választ belőle.
- A favágó arcvédője a `visor`, fűrésze a `tool` csonton van: nyugalmi helyzetben az arc előtt lóg, a mozdulatok hajtják fel; a fűrész ott tűnik el, ahol a `tool` mérete nulla.
- Minden testrész zárt, gömbölyű végű darab, és az ízületben gömbként fordul; így semmilyen pózban nincs lyuk.
- A `knee groin elbow wrist delta` segédcsontok a szomszédjuk fordulatának felét teszik meg: a hajtás középső gyűrűje ezekhez tartozzon.
- Ha a talaj alá megy a láb, előbb a talp hosszát nézd, aztán `stance.py`.
- A bmesh új pont felvételekor átszámozhat: a pontot jegyezd meg, ne a sorszámát.
- 24 kocka/mp-en a mozdulatok vége két kocka közé esik; maradj 30-on.

## Átvett eszközök

`rig_check.py`, `loop_check.py`, `bake_action.py`, `_bpyx.py` (EL4CTEO/blender-skills, `b41afe2`) és `review_render.py`, `compose_review.py`, `validate.py`,
`roundtrip.py` (majidmanzarpour/blender-game-skills, `f5a1a73`), mindkettő MIT; a licencek a `licenses` mappában. Használatuk a fájlok elején.
Külső modell vagy mozgás átvételekor a szerzőt és a licencet írd be a `THIRD-PARTY-NOTICES.md` fájlba.

## Állatok

Ugyanez a menet; a `build_man.py` segédfüggvényei (`tube`, `ball`, `lathe`) állattesthez is jók. A `stance.py` és a `check` tartásszabályai csak két lábon járókra valók.
