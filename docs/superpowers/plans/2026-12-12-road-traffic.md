# Road traffic implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal** — Build a player-approved network on live terrain and move real timber through concurrent truck routes.

**Architecture** — The terrain planner checks road arms and uses existing queued construction. The vehicle system coordinates physical road traffic before updating each rig. The automatic track runs through the real simulation.

**Tech Stack** — .NET 8, C#, ImGui.NET, xUnit.

**Spec** — docs/superpowers/specs/2026-12-12-road-traffic-design.md

## Global Constraints
Preserve physical steering, real inventory, checkpoints, all single-vehicle operations and existing construction rules. No road U-turn. No mutation before confirmation.

## Review Focus
- Shared origin requires staggered departures.
- A blocked exit must leave room in the junction.
- Opposing vehicles need physical clearance.
- A changed map invalidates the plan.
- A shared loading point must never duplicate wood.

### Task 1: Physical traffic
- [ ] In ForesTycoon.Tests/RoadTrafficTests.cs exercise VehicleSystem.Update(double) on simultaneous crossing, following, blocked exit, opposed and curved routes. Verify separation and bounded arrival.
- [ ] Run dotnet test ForesTycoon.Tests -c Release --filter FullyQualifiedName~RoadTrafficTests and confirm missing separation.
- [ ] Add VehicleSystem.Traffic.cs in ForesTycoon.Simulation/World/Vehicles. Feed travel limits and lateral guidance into Vehicle.cs, VehicleSystem.cs and VehicleRoadRoute.cs using the existing rig integrator.
- [ ] Re-run with VehicleKinematicsTests and VehicleRoadPhysicsTests. Commit passing traffic logic.

### Task 2: Live road planner
- [ ] In ForesTycoon.Tests/RoadNetworkPlanTests.cs require two junctions, unchanged preview terrain, connected construction, rejection of stale plans and unsuitable land.
- [ ] Run dotnet test ForesTycoon.Tests -c Release --filter FullyQualifiedName~RoadNetworkPlanTests before implementing.
- [ ] Implement RoadNetworkPlan.Create(SimulationWorld world, RoadPaving paving) and bool TryQueue(SimulationWorld world) in ForesTycoon.Simulation/World/RoadNetworkPlan.cs. Integrate with ForesTycoon/App/Viewport.Hud.cs and Viewport.RoadBuffers.cs for cost, highlighted tiles and confirmation.
- [ ] Verify on flat and generated terrain, then commit planner and HUD.

### Task 3: Automatic transport track
- [ ] Exercise the planner and VehicleSystem in a repeatable traffic track. Check simultaneous journeys, restored traffic, extraction, shared stack and deliveries to different facilities.
- [ ] Run the new track with dotnet test ForesTycoon.Tests -c Release --filter FullyQualifiedName~RoadTraffic and identify failures.
- [ ] Provide the track through ForesTycoon.Diagnostics/DiagnosticsProgram.cs, document launch and controls. Resolve any issues in real orders and routes.
- [ ] Run dotnet build ForesTycoon.sln -c Release -warnaserror and dotnet test ForesTycoon.sln -c Release. Verify exit codes, commit and review.
