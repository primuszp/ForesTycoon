# Field interaction implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Keep the affected terrain, quantity and consequence visible while working on the default estate.

**Architecture:** WorldInteractionController owns a frozen destructive gesture until ConfirmPending or CancelGesture. Reuse the road plan, compartment selection, terrain projection and HUD placement. Keep commands and save data unchanged.

**Tech Stack:** C#, OpenTK, ImGui.NET, xUnit.

### Task 1 — Guard commands and close boundaries
- [ ] Add failing WorldInteractionControllerTests for frozen endpoints, one dispatch and invalidation. In CompartmentAndFreightTests click the start, move a corner and undo before saving. In RoadNetworkPlanTests compare the removal preview with actual changes at a crossing.
- [ ] Run `dotnet test ForesTycoon.Tests -c Release --filter "WorldInteractionControllerTests|RoadNetworkPlanTests|CompartmentAndFreightTests"` before and after changes.
- [ ] In WorldInteractionController.cs and GameSceneInput.cs handle final picks, confirmation and cancellation. In CompartmentSelection.cs close the ring on a start click. Filter removal edges in TerrainMap.Roads.cs and Terrain.RoadPreview.cs. Commit green tests with behavior.

### Task 2 — Show work and inspection on the map
- [ ] Reproduce hidden corners and missing plate on the 35-tile default estate selection at 720p and 1080p.
- [ ] In Viewport.cs and Viewport.Hud.cs wire pin, Enter and Escape. Share selection outlines and screen labels between inspection, forest scopes and road estimates. Use Viewport.Compartments.cs and CompartmentPanel.cs to label work, keep actions reachable and route direct felling through the same review.
- [ ] Build Release and repeat the default map capture at both sizes. Verify cancellation, obstacles, invalid outlines, pinned inspection and removal. Commit UI changes after checking the images.

### Task 3 — Review
- [ ] Run the targeted tests including RuntimeHudTests, review the entire change independently and address regressions. Rebuild the uninstrumented game and record results.
