# Loading capacity implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal** — More delivered timber from additional trucks and a legible way to diagnose, expand and measure a landing.

**Architecture** — Keep one road network, reservation pass, route scorer, receipt path and renderer. Feed the HUD from completed simulation ticks.

**Tech Stack** — .NET 8, C#, xUnit, OpenTK and ImGui.

**Spec** — [Jóváhagyott terv](../specs/2026-12-15-loading-capacity-design.md)

## Global Constraints

- No new dependencies. Preserve custom rules, cargo bands, trailer motion, industry, commands, editor and snapshot import. Keep Hungarian UI.
- World = ForesTycoon.Simulation/World, tests = ForesTycoon.Tests, game = ForesTycoon.
- Run each group with `dotnet test ForesTycoon.Tests -c Release --filter FullyQualifiedName~RoadTraffic` or the named fixture. Run benchmarks with `dotnet run --project ForesTycoon.Diagnostics -c Release -- --haul-benchmark`.

## Review Focus

- A short link may need exclusive passage even after the loading tile clears.
- A waiting empty rig must let delivery through, including a forwarder.
- Two approaches may lead to one bay. Road pricing or occupancy can change after preview.
- A departing truck cannot create negative receipts. Selection and zoom cannot advance time.
- Checkpoint during a queue must preserve priority, grades and money.

### Task 1 — Release usable approaches

**Files** — World/Vehicles/VehicleSystem.{RightOfWay,Traffic}.cs, tests/RoadTraffic{Track,}Tests.cs.

**Interfaces** — Keep ReserveRoadSpace() and the common per-tile requests.

- [x] Add a short approach case with `Assert.True(second.CargoAmount > 0)` before the first rig returns. Preserve the existing adjacent crossing and opposing convoy cases.
- [x] Run RoadTraffic tests, expect premature waiting.
- [x] Gate entry on actual clearance, including the first safe stopping point past turns, retaining right of way and priority.
- [x] Run RoadTraffic tests and unchanged control. Both mills must progress after tick 900.
- [x] Commit the reservation fix.

### Task 2 — Choose available access and build it

**Files** — World/Cargo/ForestryLogistics.{Navigation,Fleet,Machines}.cs, World/Vehicles/VehicleSystem.RightOfWay.cs, World/RoadNetworkPlan.cs, game/App/Viewport.{RoadBuffers,TimberHaul}.cs, tests/{RoadNetworkPlan,RoadTrafficTrack,Fleet}Tests.cs.

**Interfaces** — Use DestinationDocks(int), TruckJourneyWork, RerouteTruckWork, RoadNetworkPlan.Inspect and QueueRoadPath. Expose candidates by endpoint and whether adding a bay.

- [x] Test simultaneous demands, `Assert.NotEqual(first.Route[0], second.Route[0])` on independent bays. Check same tile remains exclusive. Test empty and full exchange with a forwarder, stale road estimate and cancellation.
- [x] Observe contention and missing preview in focused tests.
- [x] Share access scoring and final physical arbitration. Keep permitted load first, penalize committed approaches, switch active routes at 15% advantage after 5 s with 10 s cooldown. Preserve a displaced empty truck's order.
- [x] Use existing road tool with endpoint candidates, projected access and cost, confirmation and revalidation. Test the groups above plus TimberHaulTests.
- [x] Commit access and construction.

### Task 3 — Prove throughput

**Files** — ForesTycoon.Desktop/Diagnostics/RoadTrafficTrack.cs, ForesTycoon.Diagnostics/TrafficRuleBenchmark.cs, tests/RoadTrafficTrackTests.cs.

**Interfaces** — Extend the same Create/AddTraffic fixture with road upgrades and RunHauls comparison.

- [x] Add `Assert.True(upgraded12 >= Math.Max(upgraded3, original12) + 25)` over 1800 ticks, with 1000 m³ added per stack. Assert both mills progress.
- [x] Confirm the original layout misses the target.
- [x] Build real connections, record wait reasons, reroutes, simultaneous loading and per-mill deliveries for 3/12/40. Resolve any remaining bottleneck in shared movement.
- [x] Run benchmark and tests. Preserve 264.44 m³ control within 0.01 m³.
- [x] Commit reproducible evidence.

### Task 4 — Render and compare

**Files** — World/SimulationWorld.Tick.cs, World/Cargo/ForestryLogistics.Fleet.cs, game/UI/DepotPanel.cs, game/App/Viewport.TimberHaul.cs, game/Terrain/Render/Terrain.{OrderOverlay,RoadRender}.cs, tests/TimberHaulTests.cs.

**Interfaces** — Shared A–B membership and selected route samples at tick publication. Reuse DrawHauls, BuildTimberHaulOverlay and DrawOrderOverlay.

- [x] Test `Assert.Equal(1800, window.Samples)`, no negative receipts on recall, scope and queue counts.
- [x] Run TimberHaulTests, expect missing data.
- [x] Connect selection, network and estate views, accurate labels and obstacle focus, adjacent 1800-step windows. Draw road material details, loading equipment, legible vehicles, arrows and hatched queues using shared visible geometry.
- [x] Run tests and inspect 1280 × 720 and 1920 × 1080 captures and render cost.
- [x] Commit presentation.

### Task 5 — Save and long run

**Files** — World/Persistence/{WorldSaveData,WorldCheckpointData,LogisticsCheckpoint}.cs, tests/RoadTrafficTrackTests.cs, ForesTycoon.Diagnostics/TrafficRuleBenchmark.cs.

**Interfaces** — Existing Save/Load, runtime rules and checkpoint defaults.

- [x] Test snapshot import, rejection of earlier replay tails, `Assert.Equal(original.DeliveredTimber, restored.DeliveredTimber)` and positions, priority, fuel and income across waiting and loading.
- [x] Verify missing state or version fails first.
- [x] Persist only new non-derived decisions and bump simulation rules.
- [x] Run 7200 steps with 40 rigs and 2000 m³ extra per stack. Require balance error ≤ 0.01 m³, full Release tests, editor and road smoke checks, independent review.
- [x] Commit verified results.

## Játékbeli használat és ellenőrzés

A gépudvar vagy a Faanyagfuvar panel járatsorát lenyitva a **Forgalom és fejlesztés** gomb a kiválasztott kapcsolatot mutatja. A **Teljes úthálózat** réteg a többi járatot is rárajzolja. A panel számai továbbra is a kiválasztott fuvarra vonatkoznak. A sorra kattintva a kamera a várakozás helyéhez ugrik. A **Birtok** gombbal ugyanaz a kameraállás marad meg a jelölések nélkül.

A **Második bekötés** egy meglévő rakodó másik megközelítéséhez ad új utat. A **Külön rakodóhely** egy új csempét kapcsol a telephez. A sárga keret jelöli a lehetséges helyeket. A burkolat kiválasztása és az út meghúzása után az ár és a fakivágás még jóváhagyás előtt látható. A két lehetőség közös útépítési parancsot használ.

A kiválasztás után hagyjunk lefutni legalább 1800 szimulációs lépést a fejlesztés előtt. Újabb 1800 lépés után a panel a két időszakban ténylegesen átadott fát és az átlagos sort hasonlítja össze. Flottacsere, újabb hálózatváltozás és betöltés esetén új minta indul. Az utánpótlás és a többi járat is befolyásolja az eredményt.

### Mérési eredmények

A `--haul-benchmark` próbában mindkét változaton ugyanaz a két üzem, sarangonként további 1000 m³ fa és 1800 lépés áll rendelkezésre. A bővítés három útépítési parancsból áll. Az egy kamionra jutó várakozás a forgalom miatt álló járművek szimulációs idejét összesíti.

| Kamion | Eredeti hálózat, m³ | Bővített hálózat, m³ | Várakozás, s/kamion | Bővített fűrésztelep / papírgyár, m³ |
| ---: | ---: | ---: | ---: | ---: |
| 3 | 264,44 | 264,44 | 58,8 → 58,8 | 75 / 189,44 |
| 12 | 350 | 425 | 183,5 → 155,1 | 150 / 275 |
| 40 | 350 | 525 | 223,0 → 212,7 | 200 / 325 |

A változtatások előtti közös kontroll 264,44 m³ volt mindhárom flottával. Az új forgalmi szabályok mellett 12 kamionnal az útépítés további 75 m³-t, három normál rakományt jelentett. A bővített pályán két kamion egyszerre is rakodott ugyanannál a sarangnál. A próba egy adott elrendezést mér. Két megközelítés ugyanahhoz az állóhelyhez továbbra is egy helyet ad.

A 40 járműves hosszú próba 7200 lépése alatt a 430., 1300. és 3600. lépésnél mentettük és visszatöltöttük a világ másolatát. A járműpozíciók, a rakomány, a választék, a várakozás, az akadályozó jármű, az üzemanyag-elszámolás, a költségek és a bevétel minden további lépésben egyeztek. A famérleg eltérése 0,01 m³-en belül maradt, mindkét üzem kapott fát a második félidőben is.

A `--capture-traffic <könyvtár>` a játék OpenGL nézetéről készít képeket 1280 × 720 és 1920 × 1080 felbontásban. A próba nézetenként 30 képkocka idejéből számít 95. percentilist. Ellenőrzi a várakozási helyre ugrást és az építés megszakítása után a kijelölést, a szimulációs lépést és az útváltozatot. A `--export-traffic-track <pálya.json>` kimenete az editor `--project-smoke-test <pálya.json> --live-preview` parancsával próbálható ki.

| Nézet | 1280 × 720, p95 | Rajzolási hívás | 1920 × 1080, p95 | Rajzolási hívás |
| --- | ---: | ---: | ---: | ---: |
| Birtok | 62,68 ms | 752 | 123,33 ms | 753 |
| Kijelölt járat | 61,21 ms | 755 | 119,11 ms | 756 |
| Teljes úthálózat | 60,60 ms | 755 | 190,09 ms | 756 |

Ez helyi, rejtett ablakos mérés ugyanazzal a szüneteltetett jelenettel. A viszonyítás a mostani Birtok nézet. A képidő erősen gépfüggő és az ismétlések között is ingadozik. A 1080p-s teljes hálózat ennél a mérésnél lassú. A teljes hálózat és a kijelölt járat egyaránt három további rajzolási hívást igényelt.

A szimuláció lépésidejének 95. percentilise külön futásban a bővített hálózaton 3, 12 és 40 kamionnal rendre 0,797, 1,036 és 1,306 ms volt. A 12 kamionos bővített próbában egy útvonalváltás történt. A rakodóra várakozás 2075,5-ről 1715,6 járműmásodpercre csökkent.

### A független ellenőrzés nyomán

- A járatsor a járműcsere közben is eléri a járművet. A félbeszakítható munka minden lépésében teszteljük.
- A teljes sarang mellől a kihordó a markolóban lévő fa megőrzésével félreállhat a másik kihordónak is. A rakodó megközelítésekor a korábban váró kamionnak elsőbbsége van.
- A lezárt kihajtásnál a fizikailag bent lévő jármű megtartja a helyét. Az út helyreállításakor a forgalom folytatódik.
- A forgalmas megközelítést az útkeresésben vesszük figyelembe. A jármű ugyanahhoz az állóhelyhez is választhat hosszabb szabad ágat. A sikeres építéshez tartozó úthálózat-változat indít összehasonlítást.
- A panel a tényleges rakodásokat számolja. A még kihajtó jármű foglalása tovább élhet a kijelzett rakodásnál. A térképi sorjel az akadály helyére mutat, a várakozó járművek ettől távolabb is állhatnak.

A Release-összeállítás figyelmeztetés nélkül elkészült. Mind a 2427 teszt átment hét egymást kizáró csoportban. A három logikai processzorra korlátozott folyamatban az egyik erdőlekérdezési teszt nem indított párhuzamos munkát. A teljes érintett csoport nyolc logikai processzorral újrafuttatva 1763/1763 eredményt adott. A közúti és járműrajzolási próba és az editor élő előnézete is sikeres volt.
