using System;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;
using OpenTK.Mathematics;
namespace ForesTycoon
{
    // Restricted GLB 2.0 loader for the selected, flattened, vertex-colour vehicle asset.
    // No external URIs, scripts, skins, or extension execution.
    internal sealed class GlbTruckModel : ITruckModel
    {
        private readonly RenderResourceOwner owner = new();
        internal sealed class Part
        {
            internal string Name,Category;
            internal Vector3 Pivot;
            internal Vertex[] Vertices;
            internal VertexBuffer Buffer;
        }
        internal readonly List<Part> Parts=new();
        private readonly List<Part> drawParts = new();
        private int cargoCount;
        private bool disposed;
        internal int DrawGroupCount => drawParts.Count;
        private void BuildDrawGroups()
        {
            var groups = new Dictionary<(string Category, Vector3 Pivot), List<Part>>();
            foreach (var part in Parts)
            {
                if (part.Category == "cargo") { drawParts.Add(part); cargoCount++; continue; }
                var key = (part.Category, part.Category == "wheel" ? part.Pivot : Vector3.Zero);
                if (!groups.TryGetValue(key, out var group)) groups.Add(key, group = new List<Part>());
                group.Add(part);
            }
            foreach (var group in groups.Values)
            {
                int count = 0;
                foreach (var part in group) count += part.Vertices.Length;
                var vertices = new Vertex[count]; int offset = 0;
                foreach (var part in group) { Array.Copy(part.Vertices, 0, vertices, offset, part.Vertices.Length); offset += part.Vertices.Length; }
                var first = group[0];
                drawParts.Add(new Part { Name = first.Name, Category = first.Category, Pivot = first.Pivot, Vertices = vertices });
            }
        }
        public TruckGeometry Geometry { get; private set; }
        public float Radius { get; private set; }
        public float Width { get; private set; }
        public float Wheelbase { get; private set; }
        public float AxleMidpoint { get; private set; }
        public float WheelTrack { get; private set; }
        public float WheelRadius { get; private set; } = .23f;
        internal static GlbTruckModel Load(string path)
        {
            using var document = GlbDocument.Load(path);
            try { return LoadCore(document); }
            catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException
                or ArgumentException or IndexOutOfRangeException or OverflowException)
            { throw new InvalidDataException("Malformed vehicle GLB structure or values.", error); }
        }
        private static GlbTruckModel LoadCore(GlbDocument document)
        {
            byte[] data = document.Bytes;
            var root = document.Root;
            Vector3 Read3(int id,int index)
            {
                var a=document.AccessorAt(id,3);if(a.Type!=5126 || index<0 || index>=a.Count)throw new InvalidDataException("Invalid vertex accessor.");
                int o=a.Offset+index*a.Stride;
                return new Vector3(BitConverter.ToSingle(data,o),BitConverter.ToSingle(data,o+4),BitConverter.ToSingle(data,o+8));
            }
            var model=new GlbTruckModel();
            long decodedPayload = 0;
            foreach(var node in root.GetProperty("nodes").EnumerateArray())
            {
                if (node.TryGetProperty("skin", out _) || node.TryGetProperty("matrix", out _) || node.TryGetProperty("translation", out _)
                    || node.TryGetProperty("rotation", out _) || node.TryGetProperty("scale", out _))
                    throw new NotSupportedException("Vehicle importer requires flattened unskinned nodes.");
                var extras=node.GetProperty("extras");var pivot=extras.GetProperty("pivot");
                if (pivot.GetArrayLength() != 3) throw new InvalidDataException("Vehicle pivot.");
                Vector3 partPivot = new(pivot[0].GetSingle(), pivot[1].GetSingle(), pivot[2].GetSingle());
                if (!Finite(partPivot)) throw new InvalidDataException("Non-finite vehicle pivot.");
                foreach(var primitive in root.GetProperty("meshes")[node.GetProperty("mesh").GetInt32()].GetProperty("primitives").EnumerateArray())
                {
                    if(primitive.GetProperty("mode").GetInt32()!=4)throw new InvalidDataException("Vehicle must use triangles.");
                    var attributes=primitive.GetProperty("attributes");
                    int positions=attributes.GetProperty("POSITION").GetInt32(),normals=attributes.GetProperty("NORMAL").GetInt32(),colours=attributes.GetProperty("COLOR_0").GetInt32();
                    var indices=document.AccessorAt(primitive.GetProperty("indices").GetInt32(),1);
                    if(indices.Type!=5125 || indices.Count%3!=0)throw new InvalidDataException("Invalid triangle indices.");
                    decodedPayload += (long)indices.Count * Vertex.Stride * 2; // Part data plus grouped draw copies.
                    if (decodedPayload > GlbDocument.MaxDecodedAssetBytes) throw new NotSupportedException("Vehicle exceeds the decoded asset budget.");
                    var vertices=new Vertex[indices.Count];var c=document.AccessorAt(colours,4);
                    if(c.Type!=5126 || c.Count != document.AccessorAt(positions, 3).Count)throw new InvalidDataException("Invalid colour accessor.");
                    for(int i=0;i<vertices.Length;i++){
                        int index=checked((int)BitConverter.ToUInt32(data,indices.Offset+i*indices.Stride));
                        Vector3 p=Read3(positions,index),n=Read3(normals,index),rgb=Read3(colours,index);
                        if(!Finite(p)||!Finite(n)||!Finite(rgb)||!float.IsFinite(n.LengthSquared)||n.LengthSquared<0.001f)throw new InvalidDataException("Invalid vehicle geometry.");
                        byte Channel(float value)=>(byte)Math.Clamp((int)(MathF.Pow(Math.Clamp(value,0,1),1/2.2f)*255+0.5f),0,255);
                        // Glass is deliberately opaque tinted geometry in this diorama asset.
                        uint color=(uint)(Channel(rgb.X)|(Channel(rgb.Y)<<8)|(Channel(rgb.Z)<<16)|unchecked((int)0xff000000));
                        if (extras.GetProperty("category").GetString() == "cargo") {
                            Vector3 wood = MathF.Abs(n.X) > 0.65f ? new Vector3(0.68f,0.48f,0.27f) : new Vector3(0.32f,0.19f,0.10f);
                            color = (uint)((byte)(wood.X*255) | ((byte)(wood.Y*255)<<8) | ((byte)(wood.Z*255)<<16) | unchecked((int)0xff000000));
                        }
                        vertices[i]=new Vertex(p,n.Normalized(),color);
                    }
                    model.Parts.Add(new Part{Name=node.GetProperty("name").GetString(),Category=extras.GetProperty("category").GetString(),
                        Pivot=partPivot,Vertices=vertices});
                }
            }
            float minY=float.MaxValue,maxY=float.MinValue;
            var body = BodyBounds.Empty;
            var logs = BodyBounds.Empty;
            foreach(var part in model.Parts)foreach(var vertex in part.Vertices){
                if (part.Category == "cargo") logs = logs.Include(vertex.Position);
                else body = body.Include(vertex.Position);
                model.Radius=Math.Max(model.Radius,vertex.Position.Length);
                minY=Math.Min(minY,vertex.Position.Y);maxY=Math.Max(maxY,vertex.Position.Y);
            }
            model.Width=maxY-minY;
            if(!float.IsFinite(model.Width)||model.Width<=0)throw new InvalidDataException("Invalid vehicle width.");
            float front=0,rear=0,frontSide=0,frontHeight=0;int frontCount=0,rearCount=0;
            foreach(var part in model.Parts)if(part.Category=="wheel"){
                if(part.Name.Contains("Front")){front+=part.Pivot.X;frontSide+=Math.Abs(part.Pivot.Y);frontHeight+=part.Pivot.Z;frontCount++;}
                else{rear+=part.Pivot.X;rearCount++;}
            }
            if(frontCount==0||rearCount==0)throw new InvalidDataException("Vehicle has no axle geometry.");
            front/=frontCount;rear/=rearCount;
            model.Wheelbase=front-rear;model.AxleMidpoint=(front+rear)*0.5f;
            model.WheelTrack=frontSide*2/frontCount;
            if(frontHeight>.001f)model.WheelRadius=frontHeight/frontCount;
            model.Geometry = new(body, BodyBounds.Empty, logs, model.Width, rear, model.Wheelbase, 0, 0,
                DioramaScale.Truck(model.Width));
            model.BuildDrawGroups();
            return model;
        }
        private static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
        public void Draw(Matrix4 transform,float cargoFill,float wheelAngle,float curvature=0,float scale=1,Matrix4? suspension=null,float outlineWidth=0,float articulation=0,float trailerPitch=0,RigModelFrames rigFrames=null,float logRadius=0)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            owner.Check();
            float loaded = Math.Clamp(cargoFill, 0, 1) * cargoCount;
            int cargoIndex = 0;
            foreach(var part in drawParts){
                float length = part.Category == "cargo" ? Math.Clamp(loaded - cargoIndex++, 0, 1) : 1;
                if (length == 0) continue;
                if(part.Buffer==null){
                    var candidate = new VertexBuffer(PrimitiveTopology.Triangles);
                    try { candidate.SetData(part.Vertices,false); part.Buffer = candidate; }
                    catch { candidate.Dispose(); throw; }
                }
                RenderDevice.PushModel();
                try{
                    float steer=part.Category=="wheel" && part.Name.Contains("Front")?
                        VehicleVisualMotion.Steering(curvature,Wheelbase*scale,part.Pivot.Y*scale):0;
                    Matrix4 local=part.Category=="wheel"?
                        Matrix4.CreateTranslation(-part.Pivot)*Matrix4.CreateRotationY(-wheelAngle)*Matrix4.CreateRotationZ(steer)*Matrix4.CreateTranslation(part.Pivot):
                        suspension ?? Matrix4.Identity;
                    if (length < 1)
                        local = Matrix4.CreateTranslation(-part.Pivot) * Matrix4.CreateScale(length, 1, 1) * Matrix4.CreateTranslation(part.Pivot) * local;
                    RenderDevice.SetModel(rigFrames != null && part.Category == "wheel"
                        ? Matrix4.CreateTranslation(-part.Pivot) * rigFrames.Wheel(part.Pivot, false)
                        : local * (rigFrames?.Tractor ?? transform));
                    var visuals = RenderDevice.Visuals;
                    SurfaceKind previousKind = visuals?.Kind ?? SurfaceKind.Vehicle;
                    if (visuals != null) visuals.Kind = part.Category == "cargo" ? SurfaceKind.Cargo : part.Category == "wheel" ? SurfaceKind.Rubber : SurfaceKind.Vehicle;
                    try {
                        part.Buffer.DrawArray();
                        if (outlineWidth > 0 && visuals?.Active == true && !visuals.ShadowPass)
                        {
                            using (RenderDevice.CreateStateScope().Cull(RenderCullFace.Front))
                            {
                                visuals.Use(outlineWidth); part.Buffer.DrawArray(false);
                            }
                        }
                    } finally { if (visuals != null) visuals.Kind = previousKind; }
                }finally{RenderDevice.PopModel();}
            }
        }
        public void Dispose(){if(disposed)return;owner.CheckIfBound();foreach(var part in drawParts)part.Buffer?.Dispose();disposed=true;}
    }
}
