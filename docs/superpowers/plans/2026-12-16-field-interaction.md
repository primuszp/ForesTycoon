# Field interaction implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** Keep the affected terrain, quantity and consequence visible while working on the default estate.

**Architecture:** WorldInteractionController owns a frozen destructive gesture until ConfirmPending or CancelGesture. Reuse the road plan, compartment selection, terrain projection and HUD placement. Keep commands and save data unchanged.

**Tech Stack:** C#, OpenTK, ImGui.NET, xUnit.

### Task 1 — Guard commands and close boundaries
- [x] Add failing WorldInteractionControllerTests for frozen endpoints, one dispatch and invalidation. In CompartmentAndFreightTests click the start, move a corner and undo before saving. In RoadNetworkPlanTests compare the removal preview with actual changes at a crossing.
- [x] Run `dotnet test ForesTycoon.Tests -c Release --filter "WorldInteractionControllerTests|RoadNetworkPlanTests|CompartmentAndFreightTests"` before and after changes.
- [x] In WorldInteractionController.cs and GameSceneInput.cs handle final picks, confirmation and cancellation. In CompartmentSelection.cs close the ring on a start click. Filter removal edges in TerrainMap.Roads.cs and Terrain.RoadPreview.cs. Commit green tests with behavior.

### Task 2 — Show work and inspection on the map
- [x] Reproduce hidden corners and missing plate on the 35-tile default estate selection at 720p and 1080p.
- [x] In Viewport.cs and Viewport.Hud.cs wire pin, Enter and Escape. Share selection outlines and screen labels between inspection, forest scopes and road estimates. Use Viewport.Compartments.cs and CompartmentPanel.cs to label work, keep actions reachable and route direct felling through the same review.
- [x] Build Release and repeat the default map capture at both sizes. Verify cancellation, obstacles, invalid outlines, pinned inspection and removal. Commit UI changes after checking the images.

### Task 3 — Review
- [x] Run the targeted tests including RuntimeHudTests, review the entire change independently and address regressions. Rebuild the uninstrumented game and record results.

### Verification record

- On the default estate a 35-tile boundary closed on the starting point. The same selection read 0.85 ha and 52.8 m³. Captured the inspector, corner editing and the order plate at 1280×720 and 1920×1080 with the native renderer. Also captured a self-intersection, an obstacle and work previews.
- Applied a 36-tile road network. A removal crossing another road highlighted 11 tiles. Cancelling preserved the network. Confirming once and repeating confirmation left 26 road tiles, including the transverse crossing.
- Reproduced the pending harvest plus map-table boundary conflict. The fixed run reported the compartment tool with no pending command. Suppressed unrelated hover during stem editing and reused one outline across the same parcel.
- 91 focused Release tests passed. The OpenGL stroke test passed with empty terrain and a built road. Rebuilt Release without the temporary capture script. The full suite was not run.
