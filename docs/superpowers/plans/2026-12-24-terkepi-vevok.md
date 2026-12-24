# Térképi vevők Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Sawn timber and paper sell at buyer plants on the map, by road contract, at a premium.

**Architecture:** A buyer is a `Sawmill` of one of two new `ForestIndustry` kinds; its open demand is `Output − Shipped`, filled like a source's stock. Export contracts end at a buyer with demand and a road, else at the depot.

**Tech Stack:** C# / .NET 8, xUnit; targeted `--filter` tests only.

**Spec:** `docs/superpowers/specs/2026-12-24-terkepi-vevok-design.md`

## Global Constraints

- Append to `ForestIndustry` only. No new rule hook or tuning key. A map without buyers behaves as before.
- UI text Hungarian. Commits without a co-author trailer. Build stays clean with `-warnaserror`.

## Review Focus

- Export freight to a buyer whose road is cut: the reroute must not crash (`RefreshFreightRouteWork`).
- Buyer demolished with freight on the way; save and load in both states.
- A buyer must never take wood, supplies, a depot train or a source train.
- Demand reserved at dispatch: two orders must not oversell one buyer.
- Code that treats every kind from `KaolinPit` up as a source.

### Task 1: Buyer kinds, demand, export routing

**Files:** `ForesTycoon.Rules/ForestIndustry.cs`; `ForesTycoon.Simulation/World/Cargo/ForestIndustryProduction.cs`, `IndustryFreight.cs`, `ForestryLogistics.cs`, `ForestryLogistics.Stacks.cs`, `ForestryLogistics.DepotTrain.cs`; `Persistence/LogisticsCheckpoint.cs`; `ForesTycoon.Tests/IndustryBuyerTests.cs`.

**Interfaces — Produces:** `ForestIndustry.TimberMerchant, PrintWorks` („Fatelep”, „Nyomda”); `ForestIndustry? Sawmill.Buys`; `bool Sawmill.Trades` (source or buyer); `ForestryLogistics.BuyerPremium = 1.25`.

- [ ] Tests: `ABuyerOpensDemandAndTakesNothingElse`; `ASaleGoesToABuyerWithDemandAtAPremiumAndToTheDepotOtherwise` (sawmill + merchant, instant contract); `PaperFreightDrivesToTheBuyerAndSurvivesASaveARerouteAndTheBuyersDemolition`.
- [ ] Implement; run the tests plus `IndustrySourceTests`, `DepotTrainTests`, `ForestIndustryTests`. Commit.

### Task 2: Panel and models

**Files:** `ForesTycoon/UI/IndustryPanel.cs`, `Rendering/Scene/WorldContentRenderer.cs`, `ForesTycoon.Rules/SceneModels.cs`, `App/ContentManifest.cs`.

- [ ] Panel line for open demand; sale button tooltip; roles `timber-merchant`, `print-works`; library models `hangar_001.glb`, `factory_005.glb`, built-in block as fallback.
- [ ] Build, targeted tests, smoke test. Commit.
