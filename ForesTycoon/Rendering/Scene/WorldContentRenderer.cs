using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using OpenTK.Mathematics;
namespace ForesTycoon
{
    internal sealed class WorldContentRenderer : IDisposable
    {
        private ImportedSceneAsset mill, localMill, fish;
        private bool checkedLocalMill;
        // The library's models for the plants that only trade, in the order of their kinds: pit, chemical works, mine, merchant, print works.
        private static readonly string[] sourceFiles = ["factory_007.glb", "liquid_storage_001.glb", "factory_010.glb", "hangar_001.glb", "building_010.glb"];
        private readonly ImportedSceneAsset[] sourceModels = new ImportedSceneAsset[sourceFiles.Length];
        private readonly bool[] sourceTried = new bool[sourceFiles.Length];
        private readonly RailwayRenderer railways = new();
        private readonly BoundSceneModels bound = new();
        internal static ImportedSceneAsset LoadLocal(string file, float width, float footprint = 0)
        {
            string path = "Assets/Licensed/" + file;
            if (!File.Exists(ContentFiles.Find(path))) return null;
            try { return new ImportedSceneAsset(ContentFiles.Find(path), width, footprint: footprint); }
            catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException)
            {
                System.Diagnostics.Trace.WriteLine($"Skipping optional model {file}: {e.Message}");
                return null;
            }
        }

        // Detached stock props in the supplied mill model (two rows of logs and loose lumber).
        // The actual wood in the yard is drawn from the mill's published inventory.
        private static readonly HashSet<string> millStockProps = new(StringComparer.Ordinal) {
            "Cylinder.030_low", "Cylinder.042_low", "Cube.019_low", "Cube.060_low"
        };
        private readonly List<FishHabitat> habitats=new();
        private ulong fishRevision=ulong.MaxValue;
        internal int FishCount=>habitats.Count;
        internal void DrawFish(Terrain terrain,GraphicsSettings settings,RenderContext context)
        {
            if(fishRevision!=terrain.WeatherSurfaceRevision){terrain.Map.CollectFishHabitats(habitats, node => terrain.NodeWaterZ(node, 0));fishRevision=terrain.WeatherSurfaceRevision;}
            if(habitats.Count==0)return;
            fish??=new ImportedSceneAsset(ContentFiles.Find("Assets/Wildlife/fish.glb"),DioramaScale.FishLength,true);
            // All fish share one asset and draw consecutively: capture/restore GL state
            // once for the pass instead of querying it again for every instance.
            using var state=fish.BeginBatch();
            int index=0;
            foreach(var habitat in habitats){
                double phase=context.AnimationSeconds*0.22+habitat.Seed%628*0.01;
                float radius=Math.Min(terrain.TileWidth,terrain.TileHeight)*0.22f;
                Vector3 position=habitat.Position+new Vector3(MathF.Cos((float)phase)*radius,MathF.Sin((float)phase)*radius,MathF.Sin((float)phase*1.3f)*0.05f);
                if(!RenderDevice.Visibility.SphereVisible(position,2)){index++;continue;}
                fish.Pose.Evaluate("ArmatureAction",context.AnimationSeconds+index*0.71);
                fish.Draw(Matrix4.CreateRotationZ((float)phase+MathF.PI/2)*Matrix4.CreateTranslation(position),settings,state);index++;
            }
        }
        /// <summary>The smoke and steam of the plants at work, gathered as they are drawn.</summary>
        internal List<ParticleSource> Smoke { get; } = new();
        private readonly List<BoundSceneModels.Vent> vents = new();
        private readonly Dictionary<int, (float Draught, double Work, double At)> draughts = new();

        // Fires burn out and wheels run down over some seconds: nothing stops dead the moment a batch is short.
        private (float Draught, double Work, double At) Stoke(Sawmill plant, double seconds)
        {
            float target = plant.Running ? 1 : 0;
            // Two plants of one kind must not turn in step.
            var (draught, work, at) = draughts.TryGetValue(plant.TileId, out var last) ? last : (target, plant.TileId % 97, seconds);
            double passed = Math.Clamp(seconds - at, 0, 1); float step = (float)passed / 12;
            draught += Math.Clamp(target - draught, -step, step);
            return draughts[plant.TileId] = (draught, work + passed * draught, seconds);
        }

        private void Smoulder(Sawmill plant, float draught)
        {
            for (int i = 0; i < vents.Count && draught > 0; i++)
                Smoke.Add(new(vents[i].Position, vents[i].Radius, draught, plant.TileId % 997 + i * .37f, 0, (float)(vents[i].Steam ? ParticleKind.Steam : ParticleKind.Fume)));
            vents.Clear();
        }

        internal void DrawMills(Terrain terrain,ForestryLogistics logistics,GraphicsSettings settings,double seconds=0,ForesTycoon.Rules.PresentationProfile profile=null,float alpha=1)
        {
            Smoke.Clear();
            if (logistics == null) return;
            ForestMachineRenderer.SetKind(SurfaceKind.Structure);
            railways.Draw(terrain, logistics, settings, seconds, profile, alpha);
            float width = DioramaScale.SawmillWidth(terrain.TileWidth, terrain.TileHeight);
            bool sawmills = false;
            float plot = width;
            foreach (var building in logistics.Mills) {
                int side = building.Footprint == null ? 2 : (int)Math.Round(Math.Sqrt(building.Footprint.Length));
                var site = TimberFrames.Site(terrain.Map, building.Position);
                width = plot + (side - 2) * terrain.TileWidth;
                if (building.Works is { Operational: false } works) {
                    ForestMachineRenderer.DrawWorks(site, terrain.TileWidth * side / 2, works.MaterialNeeded == 0, BuildProgress(logistics, works));
                    if (works.Condition >= 1) continue;
                }
                string role = building.Kind switch { ForestIndustry.PaperMill => ForesTycoon.Rules.SceneModels.PaperMill,
                    ForestIndustry.PowerPlant => ForesTycoon.Rules.SceneModels.PowerPlant, ForestIndustry.KaolinPit => ForesTycoon.Rules.SceneModels.KaolinPit,
                    ForestIndustry.ChemicalWorks => ForesTycoon.Rules.SceneModels.ChemicalWorks, ForestIndustry.CoalMine => ForesTycoon.Rules.SceneModels.CoalMine,
                    ForestIndustry.TimberMerchant => ForesTycoon.Rules.SceneModels.TimberMerchant, ForestIndustry.PrintWorks => ForesTycoon.Rules.SceneModels.PrintWorks,
                    _ => ForesTycoon.Rules.SceneModels.Sawmill };
                var fire = Stoke(building, seconds);
                if (bound.Draw(profile, role, building.Position, new Vector2(width), settings, placement: site, own: OwnModel(building.Kind, side), vents: vents, work: fire.Work) > 0) { Smoulder(building, fire.Draught); continue; }
                if (building.Trades) {
                    int kind = building.Kind - ForestIndustry.KaolinPit;
                    bool library = settings.Enhanced && settings.Textures;
                    if (library && !sourceTried[kind]) { sourceModels[kind] = LoadLocal(sourceFiles[kind], plot); sourceTried[kind] = true; }
                    if (library && sourceModels[kind] is { } source) { using var batch = source.BeginBatch(); source.DrawStatic(Matrix4.CreateScale(width / plot) * site, settings, batch); }
                    else ForestMachineRenderer.DrawIndustrialBuilding(building, site, terrain.TileWidth * side / 2);
                }
                else if (building.Kind is ForestIndustry.PaperMill or ForestIndustry.PowerPlant)
                    ForestMachineRenderer.DrawIndustrialBuilding(building, site, terrain.TileWidth * side / 2);
                else sawmills = true;
            }
            width = plot;
            if (!sawmills) return;
            float footprint = DioramaScale.SawmillFootprint(terrain.TileWidth, terrain.TileHeight);
            bool detailed = settings.Enhanced && settings.Textures;
            if (detailed && !checkedLocalMill) {
                localMill = LoadLocal("building_009.glb", width, footprint);
                checkedLocalMill = true;
            }
            var model = detailed ? localMill : null;
            model ??= mill ??= new ImportedSceneAsset(ContentFiles.Find("Assets/Buildings/sawmill.glb"), width,
                footprint: footprint, omitNodes: millStockProps);
            using var state = model.BeginBatch();
            foreach(var building in logistics.Mills){
                if (building.Kind is (ForestIndustry.Sawmill or ForestIndustry.EstateSawmill) && building.Works is not { Operational: false, Condition: >= 1 })
                    model.DrawStatic(TimberFrames.Site(terrain.Map, building.Position),settings,state);
            }
        }
        // The front of these models is their -Y side; wood-using plants keep the strip of MillPile free.
        internal static string OwnModel(ForestIndustry kind, int side) => kind switch {
            ForestIndustry.EstateSawmill => "water-sawmill", ForestIndustry.Sawmill => "sawmill", ForestIndustry.PaperMill => "paper-factory",
            // On the two-tile plot of an older save the coal station would be a toy.
            ForestIndustry.PowerPlant => side > 2 ? "power-station" : "biomass-plant", ForestIndustry.KaolinPit => "kaolin-quarry", ForestIndustry.ChemicalWorks => "chemical-works",
            ForestIndustry.CoalMine => "coal-mine", ForestIndustry.TimberMerchant => "timber-yard", ForestIndustry.PrintWorks => "print-works", _ => null };

        // Construction (or repair) progress for the site model: the share of the build time already worked.
        private static float BuildProgress(ForestryLogistics logistics, IndustrialWorks works)
        {
            double total = logistics.Gameplay.Evaluate("industry.buildSeconds");
            return total > 0 ? (float)Math.Clamp(1 - works.WorkRemaining / total, 0, 1) : 1;
        }
        /// <summary>The siding a click would build at the hovered tile, and where its landing stands; the bare tile in red where none fits.</summary>
        internal void DrawSidingPreview(Terrain terrain, ForestryLogistics logistics)
        {
            if (logistics == null || terrain.Map.HoveredTile is not { } tile || logistics.StackAt(tile.Id)?.Siding != null) return;
            var plan = logistics.FindSiding(tile.Id);
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false).StrokeWidthPoints(DioramaScale.ToolOutlinePoints);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.LineLoop, () => {
                DynamicPrimitiveBatch.Color4(SelectionStyle.Line(SelectionStyle.Plan(plan != null)));
                terrain.Map.GetSurfaceCorners(terrain.Map.Tiles[plan?.Landing ?? tile.Id], out var w, out var s, out var e, out var n);
                foreach (var corner in new[] { w, s, e, n }) DynamicPrimitiveBatch.Vertex3(corner.X, corner.Y, corner.Z + .03f);
            });
            if (plan is not { } siding) return;
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
                DynamicPrimitiveBatch.Color4(SelectionStyle.Line(SelectionStyle.Plan(true)));
                LaneArrows(terrain, siding.Tiles, siding.To);
            });
        }

        private static void LaneArrows(Terrain terrain, int[] lane, int to)
        {
            for (int i = 0; i < lane.Length; i++) {
                terrain.Map.TryGetTileCenter(lane[i], out var at);
                terrain.Map.TryGetTileCenter(i + 1 < lane.Length ? lane[i + 1] : to, out var next);
                Vector2 ahead = (next - at).Xy.Normalized() * terrain.TileWidth, across = new(-ahead.Y, ahead.X);
                foreach (var (forward, sideways) in new[] { (.4f, 0f), (-.34f, .13f), (-.34f, -.13f) }) {
                    var point = at.Xy + ahead * forward + across * sideways;
                    DynamicPrimitiveBatch.Vertex3(point.X, point.Y, (terrain.Map.TryGetSurfaceZ(point.X, point.Y, out float z) ? z : at.Z) + .03f);
                }
            }
        }

        /// <summary>Outline the actual area reserved by the building command.</summary>
        internal void DrawBuildingPreview(Terrain terrain,ForestSystem forest,ForestryLogistics logistics,TerrainEditTool tool,int front=0,int plantSide=2)
        {
            if (tool is not (TerrainEditTool.PlaceSawmill or TerrainEditTool.PlaceDepot or TerrainEditTool.PlaceParking or TerrainEditTool.PlaceForestryOffice)
                || terrain.Map.HoveredTile == null) return;
            int side = tool == TerrainEditTool.PlaceDepot ? Depot.Side : tool == TerrainEditTool.PlaceSawmill ? plantSide : 2;
            int site = tool == TerrainEditTool.PlaceSawmill && logistics != null ? logistics.PlantSite(terrain.Map.HoveredTile.Id, side) : terrain.Map.HoveredTile.Id;
            bool valid = terrain.Map.TryGetBuildingFootprint(site, side, out int[] footprint, out var pad);
            foreach(int id in footprint)if(forest.HasPhysicalObjects(id)||logistics?.StackAt(id)!=null)valid=false;
            if (valid && tool is TerrainEditTool.PlaceDepot or TerrainEditTool.PlaceParking && terrain.Map.FindRoadDocks(footprint).Count == 0) valid = false;
            if (valid && tool == TerrainEditTool.PlaceParking && logistics?.HallBeside(footprint) == null) valid = false;
            if (valid && tool == TerrainEditTool.PlaceForestryOffice && terrain.Map.FindNetworkDocks(footprint).Count == 0) valid = false;
            using var state=RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false).StrokeWidthPoints(DioramaScale.ToolOutlinePoints);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.LineLoop,()=>{
                DynamicPrimitiveBatch.Color4(SelectionStyle.Line(SelectionStyle.Plan(valid)));
                var tile=terrain.Map.Tiles[site];float width=terrain.TileWidth*side,height=terrain.TileHeight*side;
                if (!valid && terrain.CurvedEstate) {
                    for (int i=0;i<8;i++) Edge(i/8f,0);
                    for (int i=0;i<8;i++) Edge(1,i/8f);
                    for (int i=0;i<8;i++) Edge(1-i/8f,1);
                    for (int i=0;i<8;i++) Edge(0,1-i/8f);
                }
                else { Edge(0,0); Edge(1,0); Edge(1,1); Edge(0,1); }
                void Edge(float u,float v) {
                    float x=tile.W.xPos+u*width, y=tile.W.yPos+v*height, z=valid ? pad.Z : tile.W.zPos;
                    if (!valid && terrain.CurvedEstate && terrain.TryGetVisualGround(x,y,out var ground)) z=ground;
                    DynamicPrimitiveBatch.Vertex3(x,y,z);
                }
            });
            if (!valid) return;
            if (tool == TerrainEditTool.PlaceSawmill && logistics?.FindLane(footprint, front) is { } lane) {
                // Its receiving lane, with arrows the way lorries drive, and the side its front looks to.
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
                    DynamicPrimitiveBatch.Color4(SelectionStyle.Line(SelectionStyle.Plan(true)));
                    LaneArrows(terrain, lane.Tiles, lane.To);
                    Facing(lane.Side);
                });
                return;
            }
            bool depot = tool is TerrainEditTool.PlaceDepot or TerrainEditTool.PlaceParking;
            var gates = terrain.Map.FindGates(footprint, depot ? front : tool == TerrainEditTool.PlaceForestryOffice ? TerrainMap.OneGate : TerrainMap.EverySide, tool == TerrainEditTool.PlaceParking ? logistics?.HallBeside(footprint)?.Footprint : null, front);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
                DynamicPrimitiveBatch.Color4(SelectionStyle.Line(SelectionStyle.Plan(true)));
                float half = terrain.TileWidth * .36f, z = pad.Z + .03f;
                foreach (int cell in gates.Select(gate => gate.Cell).Distinct()) {
                    if (!terrain.Map.TryGetTileCenter(cell, out var at)) continue;
                    foreach (var (x, y) in new[] { (-1, -1), (1, -1), (1, 1), (-1, -1), (1, 1), (-1, 1) })
                        DynamicPrimitiveBatch.Vertex3(at.X + x * half, at.Y + y * half, z);
                }
                Facing(tool == TerrainEditTool.PlaceSawmill && front > 0 ? front - 1 : terrain.Map.FrontSide(footprint, front));
            });

            void Facing(int toward)
            {
                float angle = toward * MathF.PI / 2 - MathF.PI / 2;
                Vector2 ahead = new(MathF.Cos(angle), MathF.Sin(angle)), across = new(-ahead.Y, ahead.X);
                foreach (var (forward, sideways) in new[] { (side / 2f - .15f, 0f), (side / 2f - .85f, .2f), (side / 2f - .85f, -.2f) }) {
                    var point = pad.Xy + (ahead * forward + across * sideways) * terrain.TileWidth;
                    DynamicPrimitiveBatch.Vertex3(point.X, point.Y, pad.Z + .03f);
                }
            }
        }
        public void Dispose(){fish?.Dispose();mill?.Dispose();localMill?.Dispose();foreach(var source in sourceModels)source?.Dispose();bound.Dispose();railways.Dispose();}
    }
}
