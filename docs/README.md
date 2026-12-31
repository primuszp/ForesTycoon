# Documentation / Dokumentáció

[English project overview](../README.md) | [Magyar projektáttekintés](../README.hu.md)

## Current guides / Aktuális útmutatók

| Topic / Téma | Document / Dokumentum |
| --- | --- |
| Project structure / Projektfelépítés | [Architecture](architecture.md) |
| Közúti forgalom és fuvarozás | [Szimulátorok, cikkek, mérés és fejlesztési hiányok](kozlekedesi-szimulacio.md) |
| Erdőgazdasági motor és mentett birtokok | [Képességek, üzemi ellenőrzés és nyitott kiadási feltételek](motor-allapot-2026-11-28.hu.md) |
| Műszaki motorfelülvizsgálat | [Réteghatárok, tick, világcsere és ellenőrzés](motor-keretrendszer.hu.md) |
| Engine systems / Motorrendszerek | [Engine architecture](engine-architecture.md) |
| World editor / Világszerkesztő | [Editor guide / Útmutató](rule-editor.md) |
| Játékfelület és játékosélmény | [A meglévő HUD olvashatósága, terepi kijelölések és figyelmeztetések](jatekfelulet-terv.hu.md) |
| Editor architecture / Editor architektúra | [Komponensek, szerkesztési parancsok és ellenőrzés](editor-architecture.md) |
| Executable rule project / Futtatható szabályprojekt | [System dynamics and AI interface](system-dynamics.md) |
| Model import / Modellimport | [Import contract](model-import-contract.md), [animation](animated-models.md) |
| Local purchased assets / Helyi megvásárolt modellek | [Asset guide](logging-facility-assets.md) |
| Known issues / Ismert hibák | [Nyitott hibák és nem ellenőrzött területek](ismert-hibak.hu.md) |
| Tree models / Famodellek | [Shape system](tree-shape-system.md), [generation literature](tree-generation-literature.md) |
| Forest and environment / Erdő és környezet | [Forest implementation](tree-individual-implementation.md), [environment coupling](environment-forest-coupling.md) |
| Vadgazdálkodás és csemetevédelem | [Magasles, etető, sózó, csemetevédő cső](vadgazdalkodas.hu.md) |
| Weather / Időjárás | [Rain, storms and snow research](rain-storm-cloud-research.md) |
| Performance / Teljesítmény | [Large-world plan and gates](large-world-performance.md) |
| Licensing / Licenc | [Current status](../LICENSING.md), [deferred generator replacement](own-tree-generator-plan.md) |

## Reviews and plans / Review-k és tervek

[A szállítóhálózat mint a játékhurok középpontja (2026-12-18)](halozat-jatekhurok-terv.hu.md)

[A szabály-, küldetés- és pályaszerkesztő vizsgálata (2026-12-15)](editor-review-2026-12-15.hu.md)

[Faanyagfuvar A és B között, részrakomány és közúti forgalom (2026-12-15)](superpowers/specs/2026-12-15-timber-routes-design.md)

[Az erdődioráma motor- és látványterve, két jelenet natív méréseivel és művészeti célképekkel (2026-11-27)](forest-diorama-architecture.hu.md)

[Editor–játék–motor felülvizsgálat és javítások (2026-11-13)](editor-game-review-2026-11-13.md)

[2026-10-10 engine review](engine-review-2026-10-10.md) and
[2026-09-13 engine review](engine-review-2026-09-13.md) describe the revisions reviewed
at those dates. Other `*-plan.md`, `*-design.md` and study documents record design
decisions and proposed work; their presence does not mean every item is implemented.

[2026-10-26 codebase and render review](codebase-render-review-2026-10-26.md)
records the duplicate-code cleanup, render preparation changes and their validation.

A dátumozott review-k az akkori revíziók ellenőrzését dokumentálják. A terv-, design-
és tanulmányfájlok döntéseket és tervezett munkát is tartalmaznak; nem helyettesítik
a jelenlegi forrás és CI állapotának ellenőrzését.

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
GitHub runner, recent work, seasonal reference captures, the latest engine-validation
directory, performance reports and solid-crown validation logs. It does not remove
build directories used by an open game or IDE. Review retained evidence periodically.

A takarítás a két óránál régebbi diagnosztikai kimeneteket törli. Megőrzi a helyi
GitHub-runnert, a friss munkát, az évszakos referenciaképeket, az engine-validation
könyvtárat, a teljesítményriportokat és a tömör koronák ellenőrzési naplóit.
A nyitott játék vagy IDE buildmappáit nem törli. A megtartott bizonyítékokat időnként
érdemes újra áttekinteni.

- [Animációk és hangesemények szerkesztése](presentation-bindings.md) — közös projektadat, natív előnézet és előhallgatás.

- [Megjelenítés és hang konszolidációja](consolidation-2026-11-13.md) — felelősségek, megszüntetett ismétlődések és mért korlátok.

- [Játékmotor alapjainak felülvizsgálata](engine-foundation-review-2026-11-13.md) — közös tickmag, parancsvégrehajtás, hosthatár és stabilitási javítások.

- [Hosszú szimuláció és tesztelakadás](stability-stress-2026-11-13.md) — GC-várakozás reprodukciója, anyagmérleg-javítás és újrafuttatható stresszpróbák.

- [Memória és teljesítmény](memory-performance-2026-11-13.md) — objektumélettartam, allokációcsökkentés és hosszú futású ellenőrzések.
- [Editor: karbantarthatósági teljesítménymérés](editor-maintenance-performance.md) – megismételhető CPU-/foglalásmérés és az optimalizálás eredményei.
