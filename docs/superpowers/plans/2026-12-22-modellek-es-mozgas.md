# Modellek, mozgás és mozgáspróba – végrehajtás

**Terv:** `docs/superpowers/specs/2026-12-22-modellek-es-mozgas-design.md`. Minden feladat célzott teszttel és saját mentéssel zárul;
a teljes tesztkészlet nem fut.

1. **Ívkövetés.** `World/Vehicles/MachineGuide.cs`: `Sample(points, position)` → pont és irány, lekerekített sarkokkal.
   `VehicleKinematics.Follow(next, yaw, gear)`: a vezető váz a pontra kerül, a másik követ. Bekötés: `AdvanceWork`,
   `ReachProcessorStem`, `UnloadStep`. Tesztek: folytonos irány a sarkon; hajló csukló; visszaforduláskor nincs ugrás; mentés utáni azonos folytatás.
2. **Mozgáspróba.** `ForesTycoon.Editor/MotionTrial.cs` (tesztvilág, idő, tekerés), `MotionTrialRenderer.cs` (képkockapuffer, kamera),
   `VehicleGeometryView.Motion.cs` (fül). Tesztek: minden helyzet lefut; visszatekerés ugyanazt az állapotot adja; szabályváltozás látszik.
3. **Összerendelés.** `ModelRoles`: szerep → csontnév, géptípusonként, a `PresentationBindings` része. Teszt: hiányzó csont megnevezése, mentés és betöltés.
4. **Daruk.** `TimberSway`: ingakitérés; a markoló és a rönk együtt fordul. A rönkrakodó ugyanezt az útvonalat járja. Tesztek: fogáskor és letételkor nulla; csillapodik; korlátos.
5. **Processzor.** Áthúzás és darabolás: a törzs a fejen át csúszik, hosszonként vágás. Teszt: a térfogat változatlan.
6. **CAD-modellek.** `tools/cad/*.py` → `Assets/Models/*.glb` + `.step`: kerítés, vasúti elemek, épületek, kisebb gépek. Teszt: minden modell betöltődik, mérete helyes.
7. **Vonat.** Forgóvázak a sín érintőjén, a megtett úttal gördülő kerekek. Teszt: a forgóváz iránya ívben, a gördülés hossza.
