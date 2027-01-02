# Documentation / Dokumentáció

[English project overview](../README.md) | [Magyar projektáttekintés](../README.hu.md)

Only documents that describe the current game, or plans still open, are kept here. Finished plans, dated
reviews and measurement logs are in the Git history.

Itt csak a mai játékot leíró dokumentumok és a még nyitott tervek vannak. A lezárt tervek, a dátumozott
felülvizsgálatok és a mérési naplók a Git-történetben maradtak meg.

## Game / Játék

| Topic / Téma | Document / Dokumentum |
| --- | --- |
| Fejlődési fa és játékhurok | [Terv](superpowers/specs/2027-01-01-jatekhurok-fejlodes-design.md) |
| Verseny, földvásárlás, rivális erdészet | [Terv](superpowers/specs/2027-01-01-konkurens-erdeszet-design.md) |
| Erdőgazdálkodás és erdőrészlet | [Tevékenységek](erdogazdalkodasi-tevekenysegek.hu.md), [részlet](erdoreszlet-terv.hu.md), [játékhurka](erdoreszlet-jatekhurok-terv.hu.md), [erdészet épület](superpowers/specs/2026-12-16-forestry-office-design.md) |
| Gazdálkodási nézet és felület | [Menedzsmentnézet](management-view-design.md), [UI/UX](ui-ux-design.md) |
| Erdei gépek | [Gépek és rönkmozgatás](erdei-daruk.hu.md), [csörlős vonszoló és brigádja](superpowers/specs/2026-12-31-csorlos-vonszolo-brigad-design.md), [telephely](vehicle-depot-design.md), [férőhelyek](superpowers/specs/2026-12-28-telephely-ferohelyek-design.md) |
| Szállítóhálózat | [A hálózat szerepe](halozat-jatekhurok-terv.hu.md), [erdőfeltárás](superpowers/specs/2026-12-25-erdofeltaras-design.md), [fuvarszervezés](superpowers/specs/2026-12-24-fuvarszervezes-design.md), [útkategóriák](superpowers/specs/2026-12-28-utkategoriak-design.md), [udvarok és nyomok](superpowers/specs/2026-12-28-udvarok-es-kozelitonyomok-design.md), [vasútállomás](superpowers/specs/2026-12-17-rail-stations-design.md) |
| Forgalom | [Forgalmi szimuláció](kozlekedesi-szimulacio.md), [kereszteződések](keresztezodesek.md), [járműmozgás](superpowers/specs/2026-12-27-jarmumozgas-es-forgalom-design.md) |
| Üzemek | [Fogadóutak](fogadoutak-terv.hu.md), [a lánc modelljei](szallitasi-lanc-modellek.hu.md) |
| Természet | [Állóvizek és talajvíz](allovizek-talajviz-terv.hu.md), [katasztrófák](termeszeti-katasztrofak.hu.md), [vadgazdálkodás](vadgazdalkodas.hu.md) |
| Ismert hibák | [Nyitott hibák és nem ellenőrzött területek](ismert-hibak.hu.md) |

## Engine / Motor

| Topic / Téma | Document / Dokumentum |
| --- | --- |
| Project structure / Projektfelépítés | [Architecture](architecture.md), [engine as a product](superpowers/specs/2026-12-24-egyseges-motor-design.md) |
| Engine systems / Motorrendszerek | [Engine architecture](engine-architecture.md), [render environments](render-environments.md) |
| Ecosystem / Ökoszisztéma | [Simulation design](ecosystem-simulation-design.md), [environment coupling](environment-forest-coupling.md), [rain, storms and snow](rain-storm-cloud-research.md), [SILVA](silva-szabalyok.hu.md) |
| Vehicles / Járművek | [Kinematics](vehicle-kinematics-model.md) |
| Tree models / Famodellek | [Shape system](tree-shape-system.md), [literature](tree-generation-literature.md), [Arbaro sets](arbaro-parameter-sets.md), [EZ-Tree](ez-tree-integration.md), [asset review](tree-asset-candidates.md) |
| Models, sound / Modellek, hang | [Import contract](model-import-contract.md), [animated models](animated-models.md), [purchased assets](logging-facility-assets.md), [content library](superpowers/specs/2026-12-23-kulso-tartalomkonyvtar-design.md), [sound and music](superpowers/specs/2026-12-23-hangok-es-zene-design.md), [nature audio](nature-audio.md) |
| Performance / Teljesítmény | [Large-world gate](large-world-performance.md), [effect budgets](effect-budgets.md) |
| Licensing / Licenc | [Current status](../LICENSING.md), [deferred generator replacement](own-tree-generator-plan.md) |

## Editor and rules / Szerkesztő és szabályok

| Topic / Téma | Document / Dokumentum |
| --- | --- |
| World editor / Világszerkesztő | [Guide / Útmutató](rule-editor.md), [architecture](editor-architecture.md), [animations and sound events](presentation-bindings.md) |
| Rule project / Szabályprojekt | [System dynamics and AI interface](system-dynamics.md), [rule coverage](rule-runtime-audit.md) |
| Forest rules / Erdő | [Initial size](tree-initial-size-rules.md), [growth](tree-growth-rules.md), [competition](tree-competition-rules.md), [vitality](tree-vitality-rules.md), [regeneration](natural-regeneration-rules.md), [plantations](forest-plantation-dynamics.md), [site and water](site-water-response-rules.md) |
| Environment and transport / Környezet és szállítás | [Environment](environment-rules.md), [logistics](logistics-rules.md), [vehicles](vehicle-response-rules.md), [traffic wear](traffic-rules.md) |

## Generated files / Generált fájlok

`artifacts/` contains local captures, exports, logs and validation reports. It is
ignored by Git. `bin/`, `obj/`, `TestResults/` and Python caches are also generated.
Source, game assets, third-party notices and this documentation remain in version control.

Az `artifacts/` helyi képeket, exportokat, naplókat és mérési riportokat tartalmaz;
nem kerül Gitbe. A `bin/`, `obj/`, `TestResults/` és Python-cache szintén generált.
A forrás, játékassetek, licencnyilatkozatok és dokumentáció verziózott fájlok.

From the repository root / A repó gyökeréből:

```powershell
./tools/clean-generated.ps1 -WhatIf
./tools/clean-generated.ps1
```

The cleanup removes diagnostic outputs older than two hours, preserving the local
GitHub runner, recent work, the latest engine-validation directory and performance
reports. It does not remove build directories used by an open game or IDE. Review retained
evidence periodically.

A takarítás a két óránál régebbi diagnosztikai kimeneteket törli. Megőrzi a helyi
GitHub-runnert, a friss munkát, az engine-validation könyvtárat és a teljesítményriportokat.
A nyitott játék vagy IDE buildmappáit nem törli. A megtartott bizonyítékokat időnként
érdemes újra áttekinteni.
