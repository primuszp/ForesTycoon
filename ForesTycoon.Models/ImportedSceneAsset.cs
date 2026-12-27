using System;
using System.Collections.Generic;
using System.IO;
using OpenTK.Mathematics;
using ForesTycoon.Engine;
namespace ForesTycoon.Models
{
    public sealed class ImportedSceneAsset : IDisposable
    {
        public readonly AnimatedGlbModel Model;
        public readonly AnimatedGlbModel.Pose Pose;
        private readonly AnimatedModelRenderer renderer;
        public readonly Matrix4 Normalization;
        /// <summary>Length, width and height after normalisation.</summary>
        public readonly Vector3 Size;
        private readonly Vector3 restCentre;
        private readonly float restRadius;
        private readonly bool opaqueRigid;
        private VertexBuffer shadowMesh;

        public static (Vector3 Min, Vector3 Max) Bounds(AnimatedGlbModel model, AnimatedGlbModel.Pose pose, Matrix4 axis,
            Dictionary<int, (Vector3 Min, Vector3 Max)> nodes = null)
        {
            Vector3 min=new(float.MaxValue),max=new(float.MinValue);
            foreach(var mesh in model.Meshes){
                Vector3 meshMin=new(float.MaxValue),meshMax=new(float.MinValue);
                for(int i=0;i<mesh.Vertices.Length;i+=16){var v=mesh.Vertices;Vector4 p=new(v[i],v[i+1],v[i+2],1),point=Vector4.Zero;
                    if(mesh.Skin<0)point=Vector4.TransformRow(p,pose.World[mesh.Node]);
                    else for(int j=0;j<4;j++)point+=Vector4.TransformRow(p,pose.JointMatrix(mesh.Skin,(int)v[i+8+j]))*v[i+12+j];
                    Vector3 q=Vector4.TransformRow(point,axis).Xyz;meshMin=Vector3.ComponentMin(meshMin,q);meshMax=Vector3.ComponentMax(meshMax,q);
                }
                min=Vector3.ComponentMin(min,meshMin);max=Vector3.ComponentMax(max,meshMax);
                if(nodes!=null&&mesh.Skin<0)nodes[mesh.Node]=nodes.TryGetValue(mesh.Node,out var b)
                    ?(Vector3.ComponentMin(b.Min,meshMin),Vector3.ComponentMax(b.Max,meshMax)):(meshMin,meshMax);
            }
            return (min,max);
        }

        /// <param name="width">Longest horizontal side after normalisation, in world units.</param>
        /// <param name="footprint">
        /// Building mode: the square side the asset must stay inside. The scale is then fitted to
        /// the tall core of the model (the building itself), not to low props scattered around
        /// it, and those props are pulled inward so nothing spills onto neighbouring tiles.
        /// </param>
        public ImportedSceneAsset(string path,float width,bool centerHeight=false,float footprint=0, IReadOnlySet<string> omitNodes=null)
            : this(Load(path, width, footprint), width, centerHeight, footprint, omitNodes) { }

        private static AnimatedGlbModel Load(string path, float width, float footprint)
        {
            ValidateScale(width, footprint);
            return AnimatedGlbModel.Load(path);
        }

        private static void ValidateScale(float width, float footprint)
        {
            if (!float.IsFinite(width) || width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (!float.IsFinite(footprint) || footprint < 0) throw new ArgumentOutOfRangeException(nameof(footprint));
        }

        public ImportedSceneAsset(AnimatedGlbModel model, float width, bool centerHeight=false, float footprint=0, IReadOnlySet<string> omitNodes=null)
        {
            ValidateScale(width, footprint);
            Model=model;
            if (omitNodes != null) {
                var omitted = new bool[Model.Nodes.Length];
                foreach (int i in Model.Order) {
                    var node = Model.Nodes[i];
                    omitted[i] = omitNodes.Contains(node.Name) || node.Parent >= 0 && omitted[node.Parent];
                }
                Model.Meshes = Array.FindAll(Model.Meshes, mesh => !omitted[mesh.Node]);
            }
            Pose=Model.CreatePose();Pose.Evaluate(null,0);
            Matrix4 axis=Matrix4.CreateRotationX(MathF.PI/2);
            var nodes=new Dictionary<int,(Vector3 Min,Vector3 Max)>();
            var (min,max)=Bounds(Model,Pose,axis,nodes);
            Vector3 fitMin=min,fitMax=max;
            if(footprint>0){
                // The core is everything that rises above a quarter of the full height.
                float tall=min.Z+(max.Z-min.Z)*0.25f;
                Vector3 coreMin=new(float.MaxValue),coreMax=new(float.MinValue);
                foreach(var b in nodes.Values)if(b.Max.Z>tall){coreMin=Vector3.ComponentMin(coreMin,b.Min);coreMax=Vector3.ComponentMax(coreMax,b.Max);}
                if(coreMin.X<=coreMax.X){fitMin=new(coreMin.X,coreMin.Y,min.Z);fitMax=new(coreMax.X,coreMax.Y,max.Z);}
            }
            float extent=Math.Max(fitMax.X-fitMin.X,fitMax.Y-fitMin.Y);
            if (!float.IsFinite(extent) || extent <= 0) throw new InvalidDataException("Imported scene has no finite horizontal extent.");
            float scale=width/extent;
            if (!float.IsFinite(scale)) throw new InvalidDataException("Imported scene scale is not finite.");
            Vector3 center=(fitMin+fitMax)*0.5f;center.Z=centerHeight?center.Z:min.Z;
            if(footprint>0){
                // Low props outside the footprint slide inward until they touch its edge.
                float half=footprint*0.5f/scale;
                Matrix4 toRaw=axis.Inverted();
                foreach(var (node,b) in nodes){
                    Vector2 offset=Vector2.Zero;
                    for(int k=0;k<2;k++){
                        float lo=b.Min[k]-center[k],hi=b.Max[k]-center[k];
                        if(hi-lo>=2*half)continue;
                        if(hi>half)offset[k]=half-hi; else if(lo<-half)offset[k]=-half-lo;
                    }
                    if(offset==Vector2.Zero)continue;
                    Vector3 raw=Vector3.TransformVector(new Vector3(offset.X,offset.Y,0),toRaw);
                    Pose.World[node]*=Matrix4.CreateTranslation(raw);
                    var delta = new Vector3(offset.X, offset.Y, 0);
                    min = Vector3.ComponentMin(min, b.Min + delta);
                    max = Vector3.ComponentMax(max, b.Max + delta);
                }
            }
            Normalization=axis*Matrix4.CreateTranslation(-center)*Matrix4.CreateScale(scale);   // one scale on every axis: a model keeps its own proportions
            Size = (max - min) * scale;
            restCentre = ((min + max) * .5f - center) * scale;
            restRadius = (max - min).Length * .5f * scale + .05f;
            if(centerHeight&&max.Y-min.Y>max.X-min.X) {
                var turn = Matrix4.CreateRotationZ(-MathF.PI/2);
                Normalization *= turn;
                restCentre = Vector3.TransformPosition(restCentre, turn);
            }
            opaqueRigid = Array.TrueForAll(Model.Meshes, m => m.Skin < 0 && m.Alpha == AnimatedGlbModel.AlphaMode.Opaque);
            renderer=new AnimatedModelRenderer(Model) { Crafted = !centerHeight }; // everything but the fish stands on the ground
        }
        public IModelRenderBatch BeginBatch()=>renderer.BeginBatch();
        public void Draw(Matrix4 placement,IShadingSettings settings,IModelRenderBatch sharedState=null)
            =>renderer.Draw(Pose,Normalization*placement,settings,sharedState:sharedState);
        public void DrawStatic(Vector3 position, IShadingSettings settings, IModelRenderBatch batch)
        {
            if (RenderDevice.Visuals?.ShadowPass == true && opaqueRigid) {
                shadowMesh ??= BuildStaticShadow();
                RenderDevice.PushModel();
                try {
                    RenderDevice.SetModel(Normalization * Matrix4.CreateTranslation(position));
                    shadowMesh.DrawElements();
                } finally { RenderDevice.PopModel(); }
                return;
            }
            // A building outside the colour view can still cast a shadow into it.
            if (RenderDevice.Visuals?.ShadowPass != true && !RenderDevice.Visibility.SphereVisible(position + restCentre, restRadius)) return;
            Draw(Matrix4.CreateTranslation(position), settings, batch);
        }

        private VertexBuffer BuildStaticShadow()
        {
            // Materials share a depth result only for rigid, fully opaque buildings.
            // Use the fitted pose so the silhouette includes the relocated yard props.
            var vertices = new List<Vertex>();
            var indices = new List<uint>();
            foreach (var mesh in Model.Meshes) {
                uint first = (uint)vertices.Count;
                var node = Pose.World[mesh.Node];
                for (int i = 0; i < mesh.Vertices.Length; i += 16) {
                    var p = new Vector3(mesh.Vertices[i], mesh.Vertices[i + 1], mesh.Vertices[i + 2]);
                    vertices.Add(new Vertex(Vector3.TransformPosition(p, node), Vector3.Zero, uint.MaxValue));
                }
                foreach (uint index in mesh.Indices) indices.Add(first + index);
            }
            var buffer = new VertexBuffer(PrimitiveTopology.Triangles);
            try {
                buffer.SetData(vertices.ToArray(), retainCpuCopy: false);
                buffer.SetElements(indices.ToArray());
                return buffer;
            } catch { buffer.Dispose(); throw; }
        }

        public void Dispose() { shadowMesh?.Dispose(); renderer.Dispose(); }
    }
}
