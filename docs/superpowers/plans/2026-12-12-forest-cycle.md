# Seasonal estate implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal** — Make the seasonal forestry cycle playable, guided and dependent on maintained roads.

**Architecture** — The simulation shares road access and calendar decisions across commands, fire routes and the overview. ImGui opens existing orders from the overview. A versioned editor project supplies the playable world.

**Tech Stack** — .NET 8, xUnit, ImGui.NET and the current rule editor.

**Spec** — docs/superpowers/specs/2026-12-12-forest-cycle-design.md

## Global Constraints
Player confirmation, actual inventory, real network edges, existing seasonal rules and natural growth. Old projects retain unrestricted planting. Saved states remain loadable.

## Review focus
Bypasses through treatment plans, road breaks during a fire, unreachable jobs obscuring playable ones, season transitions, and editor parity.

## Task 1. Work access
- [ ] Write ForestCycleTests for missing, damaged and repaired roads, mixed areas, seasons and saved projects. Verify red with dotnet test ForesTycoon.Tests -c Release --filter FullyQualifiedName~ForestCycleTests.
- [ ] Add ForestWorkReach and MinimumServiceCondition in GameTuning, default.project.json and RuleProjectMigrations. Implement a bounded reachability search in ForestAccess.cs and use it in SimulationWorld.CommandWork.cs, including scheduled orders. Refresh the catalog and runtime version.
- [ ] Verify ForestCycleTests, CurrentGameRulesTests, ForestIndustryTests and commit.

## Task 2. Fire response
- [ ] Exercise inaccessible fires and interrupted journeys in ForestFireRouteTests. Confirm failure with the matching filter.
- [ ] In DisasterSystem and ForestryLogistics.Machines share the condition test, select reachable targets and reroute or wait on both legs.
- [ ] Run ForestFireRouteTests and NaturalDisasterTests and commit.

## Task 3. Guided season
- [ ] Exercise next jobs, calendar, full timber delivery and regeneration in ForestYearTests. Verify red with the matching filter.
- [ ] Implement the read-only overview and route players to confirmed orders through Viewport.Lodge and Viewport.ForestYear. Add an authored scene under Content/Scenes and game menu entry. Document launch and rules.
- [ ] Validate with editor and game previews, verify delivery and full test suite, then commit and review.
