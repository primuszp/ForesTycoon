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
        internal void DrawMills(Terrain terrain,ForestryLogistics logistics,GraphicsSettings settings,double seconds=0,ForesTycoon.Rules.PresentationProfile profile=null,float alpha=1)
        {
            if (logistics == null) return;
            ForestMachineRenderer.SetKind(SurfaceKind.Structure);
            railways.Draw(terrain, logistics, settings, seconds, profile, alpha);
            float width = DioramaScale.SawmillWidth(terrain.TileWidth, terrain.TileHeight);
            bool sawmills = false;
            foreach (var building in logistics.Mills) {
                if (building.Works is { Operational: false } works) {
                    ForestMachineRenderer.DrawWorks(building.Position, terrain.TileWidth, works.MaterialNeeded == 0, BuildProgress(logistics, works));
                    if (works.Condition >= 1) continue;
                }
                string role = building.Kind switch { ForestIndustry.PaperMill => ForesTycoon.Rules.SceneModels.PaperMill,
                    ForestIndustry.PowerPlant => ForesTycoon.Rules.SceneModels.PowerPlant, ForestIndustry.KaolinPit => ForesTycoon.Rules.SceneModels.KaolinPit,
                    ForestIndustry.ChemicalWorks => ForesTycoon.Rules.SceneModels.ChemicalWorks, ForestIndustry.CoalMine => ForesTycoon.Rules.SceneModels.CoalMine,
                    ForestIndustry.TimberMerchant => ForesTycoon.Rules.SceneModels.TimberMerchant, ForestIndustry.PrintWorks => ForesTycoon.Rules.SceneModels.PrintWorks,
                    _ => ForesTycoon.Rules.SceneModels.Sawmill };
                if (bound.Draw(profile, role, building.Position, new Vector2(width), settings) > 0) continue;
                if (building.Trades) {
                    int kind = building.Kind - ForestIndustry.KaolinPit;
                    bool library = settings.Enhanced && settings.Textures;
                    if (library && !sourceTried[kind]) { sourceModels[kind] = LoadLocal(sourceFiles[kind], width); sourceTried[kind] = true; }
                    if (library && sourceModels[kind] is { } source) { using var batch = source.BeginBatch(); source.DrawStatic(building.Position, settings, batch); }
                    else ForestMachineRenderer.DrawIndustrialBuilding(building, terrain.TileWidth);
                }
                else if (building.Kind is ForestIndustry.PaperMill or ForestIndustry.PowerPlant)
                    ForestMachineRenderer.DrawIndustrialBuilding(building, terrain.TileWidth);
                else sawmills = true;
            }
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
                    model.DrawStatic(building.Position,settings,state);
            }
        }
        // Construction (or repair) progress for the site model: the share of the build time already worked.
        private static float BuildProgress(ForestryLogistics logistics, IndustrialWorks works)
        {
            double total = logistics.Gameplay.Evaluate("industry.buildSeconds");
            return total > 0 ? (float)Math.Clamp(1 - works.WorkRemaining / total, 0, 1) : 1;
        }
        /// <summary>Outline the actual area reserved by the building command.</summary>
        internal void DrawBuildingPreview(Terrain terrain,ForestSystem forest,ForestryLogistics logistics,TerrainEditTool tool,int front=0)
        {
            if (tool is not (TerrainEditTool.PlaceSawmill or TerrainEditTool.PlaceDepot or TerrainEditTool.PlaceParking or TerrainEditTool.PlaceForestryOffice)
                || terrain.Map.HoveredTile == null) return;
            int side = tool == TerrainEditTool.PlaceDepot ? Depot.Side : 2;
            bool valid = terrain.Map.TryGetBuildingFootprint(terrain.Map.HoveredTile.Id, side, out int[] footprint, out var pad);
            foreach(int id in footprint)if(forest.HasPhysicalObjects(id)||logistics?.StackAt(id)!=null)valid=false;
            if (valid && tool is TerrainEditTool.PlaceDepot or TerrainEditTool.PlaceParking && terrain.Map.FindRoadDocks(footprint).Count == 0) valid = false;
            if (valid && tool == TerrainEditTool.PlaceParking && logistics?.HallBeside(footprint) == null) valid = false;
            if (valid && tool == TerrainEditTool.PlaceForestryOffice && terrain.Map.FindNetworkDocks(footprint).Count == 0) valid = false;
            using var state=RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false).StrokeWidthPoints(DioramaScale.ToolOutlinePoints);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.LineLoop,()=>{
                DynamicPrimitiveBatch.Color4(SelectionStyle.Line(SelectionStyle.Plan(valid)));
                var tile=terrain.Map.HoveredTile;float width=terrain.TileWidth*side,height=terrain.TileHeight*side;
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
            bool depot = tool is TerrainEditTool.PlaceDepot or TerrainEditTool.PlaceParking;
            var gates = terrain.Map.FindGates(footprint, depot ? front : tool == TerrainEditTool.PlaceForestryOffice ? TerrainMap.OneGate : TerrainMap.EverySide, tool == TerrainEditTool.PlaceParking ? logistics?.HallBeside(footprint)?.Footprint : null);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
                DynamicPrimitiveBatch.Color4(SelectionStyle.Line(SelectionStyle.Plan(true)));
                float half = terrain.TileWidth * .36f, z = pad.Z + .03f;
                foreach (int cell in gates.Select(gate => gate.Cell).Distinct()) {
                    if (!terrain.Map.TryGetTileCenter(cell, out var at)) continue;
                    foreach (var (x, y) in new[] { (-1, -1), (1, -1), (1, 1), (-1, -1), (1, 1), (-1, 1) })
                        DynamicPrimitiveBatch.Vertex3(at.X + x * half, at.Y + y * half, z);
                }
                if (!depot) return;
                // The bays open to this side.
                float angle = terrain.Map.FrontSide(footprint, front) * MathF.PI / 2 - MathF.PI / 2;
                Vector2 ahead = new(MathF.Cos(angle), MathF.Sin(angle)), across = new(-ahead.Y, ahead.X);
                foreach (var (forward, sideways) in new[] { (side / 2f - .15f, 0f), (side / 2f - .85f, .2f), (side / 2f - .85f, -.2f) }) {
                    var point = pad.Xy + (ahead * forward + across * sideways) * terrain.TileWidth;
                    DynamicPrimitiveBatch.Vertex3(point.X, point.Y, z);
                }
            });
        }
        public void Dispose(){fish?.Dispose();mill?.Dispose();localMill?.Dispose();foreach(var source in sourceModels)source?.Dispose();bound.Dispose();railways.Dispose();}
    }
}
