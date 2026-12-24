# Kisvasút az üzemtől a vevőig Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A rail line from a plant to the buyer of its product carries the product and sells it at the premium.

**Architecture:** `SupplyYard` also answers for a plant; `Serves` pairs a buyer only with the plant it buys from; `LoadSupply` and `ExchangeAtPlant` get a product branch keyed on the destination being a buyer.

**Tech Stack:** C# / .NET 8, xUnit; targeted `--filter` tests only.

**Spec:** `docs/superpowers/specs/2026-12-24-uzem-vevo-vasut-design.md`

## Global Constraints

- No new save field, rule hook or tuning key. Existing lines build, run and load exactly as before.
- UI text Hungarian. Commits without a co-author trailer. Build clean with `-warnaserror`.

## Review Focus

- Station picking with both ends free: a plant must still become the receiving station, as before.
- A plant or buyer as origin towards a wood-taking plant must be rejected (the old fall-through assumed a stack).
- Save with the product on the train (`Supply == Export` while not returning).
- Buyer or plant demolished with a loaded train; an unfinished line left with a plant as origin must load.
- The product must not be sold twice (truck export while it rides the train).

### Task 1: Product line

**Files:** `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.DepotTrain.cs`, `.Railway.cs`, `.Track.cs`; `ForesTycoon/App/Viewport.Railway.cs`, `ForesTycoon.Editor/MapEditorView.Railways.cs`, `ForesTycoon/UI/IndustryPanel.cs`; `ForesTycoon.Tests/IndustryBuyerTests.cs`.

- [ ] Tests: `ATrainSellsThePlantsProductAtTheBuyerForThePremium`; `OnlyThePlantABuyerBuysFromPairsWithIt`; `TheBuyersStationIsPickedFirstAndAPlantAloneStaysAReceivingStation`; `ALoadedProductLineSurvivesASaveAndTheBuyersDemolition`.
- [ ] Implement; run with `IndustrySourceTests`, `DepotTrainTests`, `Rail`, `TransportMotionTests`, `DemolitionTests`. Build, smoke test. Commit.
