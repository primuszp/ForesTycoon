# ForesTycoon

**English** | [Magyar](README.hu.md)

**A forestry management game in a living isometric diorama.** Grow a varied forest, follow the seasons, build roads, and organize harvesting and timber transport.

ForesTycoon is in active development, with a **paid game release planned**. GitHub hosts development, issue reporting, and technical documentation; a release date and price have not been announced. Financial support options are being prepared.

![ForesTycoon's current summer diorama](images/preview/current-summer.png)

| Autumn foliage | Winter forest |
| --- | --- |
| ![Solid autumn crowns with species-specific colors](images/preview/current-autumn.png) | ![Bare deciduous trees, snowy evergreens, and a gray grid](images/preview/current-winter.png) |

These screenshots come from the actual game window, using the same close-up view. Diorama rendering is enabled.

## Current gameplay and simulation

- **Living forest:** 16 tree and shrub species; individual tree IDs, age, trunk diameter, height, crown size, light, and water supply. Growth, canopy competition, natural regeneration, self-thinning, stumps, and deadwood.
- **Seasonal diorama:** species-specific crowns and surface patterns, with distinct gold, ochre, copper, and reddish autumn colors. Healthy spring and autumn crowns remain solid; foliage disappears when leaf fall finishes, revealing detailed winter branches. Evergreens retain their needles; larch is deciduous.
- **Weather and snow:** more frequent, sustained autumn rain; brief summer showers and severe storms; drifting, gently falling winter snowflakes. Snow storage varies by tile, wind redistributes snow, and meltwater enters the water system.
- **Terrain and water:** procedural maps, rivers and standing water, local soils and climate, and terrain editing. The tile grid is enabled by default and turns cool gray in winter and on snowy terrain.
- **Forestry and transport:** designated harvesting areas, row plantations, log stacks and landings, sawmills. The processor fells and bucks, the cable skidder takes a crew along that fells, hooks and winches, and drags whole stems to the landing, the forwarder carries over longer ones and the truck hauls on roads; none is forbidden elsewhere, only dearer. A narrow-gauge railway, source plants, processing plants and customers on the map form the industry chain. Vehicles follow the actual road network and retain their cargo if a route breaks.
- **Roads:** two-lane asphalt, single-lane macadam (3.5 m) and dirt road (3 m) on the 5 m crown, and skid trails; connections, wear and repair, and wet and snowy road surfaces. A dirt road is as quick as macadam for a forest machine and slower for a truck.
- **Wildlife:** deer movement adapted to habitat, walking and grazing animations, and fish swimming in the water.
- **Observation and saves:** estate map, management views, environmental data, game saves, and deterministic simulation continuation.

At the default 1× speed, deer and vehicles move at a natural pace. In a new world, one forest year spans 900 simulated seconds: approximately one real hour at 1×, or a theoretical 75 seconds at 48×. The speed steps are 1×, 4×, 16× and 48×, and every scene sets its own year length. Actual progress can also depend on machine load.

Close-up views retain detailed tree models while background geometry is prepared. Seasonal colors and leaflessness follow the calendar on the GPU. The recorded `0caaa28` check kept all visible chunks at Near detail for two years and 1,633 frames at 256×; it did not exercise mesh rebuilds. Actual model-transition checks are included in the [generator replacement plan](docs/own-tree-generator-plan.md).

## Playable demo

Started without a switch, the game opens with a **main menu**: Continue, New game, Load, Settings, About, Quit. New game offers seven scenarios with short descriptions; the recommended start is **Pályafutás** (Career): a skidder crew, an old truck and 3,000 eFt, and a development tree (J) that opens the other machines, buildings and plants for delivered timber. **Verseny** (Competition) is the same career on four parcels of land beside a computer-run rival that starts with the same money, machines and wood; the rest is the state's and is bought parcel by parcel (N). Both sell to one sawmill that pays the full price for 30 m³ a year, and the estate worth more at the end of year 25 wins (L); the rival plays at one of three levels. The tutorial is **Erdőév** (Forest year), where the **First steps** card at the lower left leads through the first road, planting, thinning, haul and save in six steps. In play, **Esc** opens the pause menu. With a switch (`--scene-project`, `--smoke-test` and the like) the game starts without the menu, as before. The game's own text is Hungarian.

- **Saves:** three named slots, the quick save (Ctrl+S, Ctrl+L) and a monthly autosave, in `%LOCALAPPDATA%\ForesTycoon`. A `.session.json` file beside each save keeps the scenario's name and the state of the yearly reviews and first steps; without it the save loads as free play.
- **Yearly review:** in scenarios with stakes, a card at the end of each forest year shows the financial result, delivered timber, the change in growing stock and the goals met. When the balance reaches the bottom of the credit line the estate is warned; if it is still there at the next year's close, it goes bankrupt. From there the player loads a save, restarts, or carries on without stakes. Once every estate goal is met, play continues freely.
- **Package:** `tools/publish-demo.ps1` builds a self-contained Windows package in `artifacts/demo` (no .NET install needed) and tries it unpacked outside the repository. The base package holds only content that is in git. `-WithLibrary` builds a separate `-library` package with exactly those purchased models and sounds the game lists for `--list-content`. The script uploads nothing. [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists the third-party parts; its "tisztázandó" (to be clarified) rows need a decision before any release.

## Development setup

Requirements: **.NET 8 SDK**, OpenGL 3.3 core support, and Windows, Linux, or macOS. On Linux, the bundled ImGui.NET native library requires glibc 2.38 or newer, for example Ubuntu 24.04. Current automated platform checks target Windows and Linux.

```sh
dotnet restore ForesTycoon.sln
dotnet run --project ForesTycoon -c Release
```

You can also open the solution in Visual Studio. Purchased models installed locally are optional: without them, the game uses repository models or fallback geometry. Purchased source models are excluded from the public repository; see the [local asset policy](docs/logging-facility-assets.md).

## Controls

| Action | Control |
| --- | --- |
| Rotate camera in observation mode | Left-drag; left/right arrow |
| Pan / zoom | Right-drag / mouse wheel |
| Camera tilt / reset view | Up/down arrow / Home |
| Pause / simulation speed | Space / HUD speed selector, 1×, 4×, 16×, 48× |
| Observe / tend / build | Q / W / R |
| Produce / transport | E / T |
| Vehicles / forestry | V / F |
| Environment / management / graphics | K / M / G |
| Save / load | Ctrl or Cmd + S / L |
| Help / developer tools | F1 / F12 |
| Turn a road or rail stroke round its corner | Tab while dragging |
| End a chain of road or rail strokes | Esc / right click |
| Bulldozer | B |
| Tile information under the cursor (click pins it) | I |

Quicksaves are stored in `ForesTycoon/quicksave.json` under the operating system's local application-data directory. The in-game help lists detailed tools and shortcuts.

## Engine and rule editor

C# and .NET 8, OpenTK 4.9.4, OpenGL 3.3 core, GLSL, and ImGui.NET. The fixed-step simulation can run without graphics; rendering uses separate resource environments and chunk geometry built in the background.

| Project | Responsibility |
| --- | --- |
| [ForesTycoon](ForesTycoon) | Game entry point and executable diagnostics |
| [ForesTycoon.Desktop](ForesTycoon.Desktop) | Shared desktop scene, graphics resources, input and sound |
| [ForesTycoon.Engine](ForesTycoon.Engine) | Clocks, fixed steps, systems, job scheduling, and animation timing |
| [ForesTycoon.Ecology](ForesTycoon.Ecology) | Forest, species, growth, soil, water, regional climate, and weather |
| [ForesTycoon.Map](ForesTycoon.Map) | Terrain data, generation, hydrology, roads, and editing rules |
| [ForesTycoon.TreeModels](ForesTycoon.TreeModels) | Species-specific skeletons, trunks, crowns, and levels of detail |
| [ForesTycoon.Rendering](ForesTycoon.Rendering) | GPU devices, shaders, buffers, and rendering environments |
| [ForesTycoon.Platform](ForesTycoon.Platform) | Window, frame clock, UI bridge and audio playback; runs without the game ([sample](samples/EngineSample)) |
| [ForesTycoon.Models](ForesTycoon.Models) | glTF/GLB models, skeletons, animation, and rendering |
| [ForesTycoon.Effects](ForesTycoon.Effects) | Precipitation, clouds, fog, lightning, and visual effects |
| [ForesTycoon.Rules](ForesTycoon.Rules) | Versioned rule catalog and editable rule models |
| [ForesTycoon.Editor](ForesTycoon.Editor) | Standalone rule-system editor |
| [ForesTycoon.Tests](ForesTycoon.Tests) | Simulation, architecture, save, and resource tests |

```sh
dotnet run --project ForesTycoon.Editor -c Release
```

The game runs the editor's [default rule project](ForesTycoon.Rules/GameRules/default.project.json). Its object rules and calculation graphs cover forest, water, transport, construction costs, timber sales, wildlife populations, and mission decisions. Deleted rules stay deleted; saves retain the complete rule book and all tuning values. New animal classes are discovered with their fields, display names, and population controls. In the game, **F12 → Fejlesztői eszközök → Szabálymodell → Szabálymodell alkalmazása** loads the project. See the [editor guide and code-discovered object model](docs/rule-editor.md).

## Validation and documentation

[Engine validation](https://github.com/primuszp/ForesTycoon/actions/workflows/engine-validation.yml) runs Windows/Linux builds, unit tests, and native graphics checks on Linux Mesa/Xvfb. The separate [hardware validation workflow](https://github.com/primuszp/ForesTycoon/actions/workflows/engine-hardware-validation.yml) provides Windows native and performance checks.

```sh
dotnet build ForesTycoon.sln -c Release -warnaserror
dotnet test ForesTycoon.Tests -c Release
dotnet run --project ForesTycoon -c Release -- --smoke-test
```

Tests that run longer than 10 seconds carry the `Slow` category. The quick pass is enough while working; run the full suite before committing and in CI:

```sh
dotnet test ForesTycoon.Tests --filter "Category!=Slow"
```

Run the complete validation suite in PowerShell:

```powershell
./tools/verify-engine.ps1 -Native
```

The actual in-game seasonal check runs for two forest years at 48× in close-up, verifies detail every frame, and saves screenshots:

```sh
dotnet run --project ForesTycoon -c Release -- --capture-seasons artifacts/seasonal-48x
```

The recorded `0caaa28` validation on 2026-10-10 passed **1,589 unit tests and the Windows native suite**, with no Release build warnings or errors. For later revisions, use the linked CI runs and the commands above. A performance-gate run with an otherwise idle GPU remains pending.

The [documentation index](docs/README.md) groups current guides, reviews, plans and generated-file cleanup. Preview or run the cleanup from the repository root:

```powershell
./tools/clean-generated.ps1 -WhatIf
./tools/clean-generated.ps1
```

## Support and feedback

A financial support page has not yet been created; its official link will be added here when available. For now, you can help by following the project, starring the repository, and submitting reproducible [bug reports and ideas](https://github.com/primuszp/ForesTycoon/issues). For bug reports, include your operating system, GPU, revision, and reproduction steps.

## Licensing and the planned paid release

The goal is to prevent others from using ForesTycoon's own code in commercial products or revenue-generating services without permission. An [unmodified proposal](docs/licensing/PolyForm-Noncommercial-1.0.0.md) for **PolyForm Noncommercial 1.0.0** has been prepared. **It is not yet the effective license for the integrated game.**

The current tree generator directly incorporates DendroKit/Arbaro GPL code and GPL-derived parameter sets. A commercial-use restriction therefore cannot simply be applied to the combined game: the GPL dependency must first be replaced appropriately or covered by sufficient separate permissions. Third-party licenses remain applicable; the proposal does not restrict rights granted by them.

For the current status, exceptions, and paid-release requirements, see **[LICENSING.md](LICENSING.md)**. Public availability of source code does not, by itself, grant unrestricted commercial-use permission.

Replacing the tree generator is a separate, deferred task. The [replacement plan](docs/own-tree-generator-plan.md) preserves the current species forms, detail, and diorama appearance. The existing generator and algorithm remain active while planning is completed.
