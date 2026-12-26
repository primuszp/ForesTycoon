using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text.Json;
using OpenTK.Mathematics;
namespace ForesTycoon.Models
{
    // CPU asset/pose layer. One AnimatedModelRenderer shares its GPU buffers across poses.
    public sealed partial class AnimatedGlbModel
    {
        public enum AlphaMode { Opaque, Mask, Blend }
        public sealed class Node {
            public string Name;
            public Vector3 Translation, Scale=Vector3.One;
            public Quaternion Rotation=Quaternion.Identity;
            public Matrix4? Matrix;
            public int Parent=-1;
        }
        public sealed class Mesh {
            public int Node, Skin=-1, Image=-1;
            public float[] Vertices; // position3, normal3, uv2, joints4, weights4
            public uint[] Indices;
            public Vector4 Color=Vector4.One;
            public AlphaMode Alpha;
            public float AlphaCutoff=0.5f;
            public bool DoubleSided;
            public Vector3 Center;
            public Vector3? FlatColor;

            // Keep the material, skin and UVs when a rigid part is given its own pivot.
            public Mesh Part(int node, List<uint> indices, Vector3 pivot)
            {
                var part = (Mesh)MemberwiseClone();
                part.Node = node;
                part.Indices = new uint[indices.Count];
                var vertices = new List<float>();
                var local = new Dictionary<uint, uint>();
                for (int i = 0; i < indices.Count; i++) {
                    uint source = indices[i];
                    if (!local.TryGetValue(source, out uint index)) {
                        local[source] = index = (uint)local.Count;
                        for (int j = 0; j < 16; j++) vertices.Add(Vertices[16 * source + j] - (j < 3 ? pivot[j] : 0));
                    }
                    part.Indices[i] = index;
                }
                part.Vertices = vertices.ToArray();
                part.Center = Vector3.Zero;
                return part;
            }
        }
        public sealed class Skin { public int[] Joints; public Matrix4[] InverseBind; }
        public sealed class Clip { public string Name; public float Duration; public Channel[] Channels; }
        public Node[] Nodes;
        public Skin[] Skins;
        public Mesh[] Meshes;
        public PngImage[] Images;
        public readonly Dictionary<string,Clip> Clips=new(StringComparer.Ordinal);
        public int[] Order;
        public static Vector4 QuaternionVector(Quaternion q)=>new(q.X,q.Y,q.Z,q.W);
        public Pose CreatePose()=>new(this);
        private static readonly ConcurrentDictionary<string, Task<AnimatedGlbModel>> prepared = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Decodes the files in the background, so their first appearance does not hold up a frame. Each result serves one
        /// <see cref="Load"/>, as callers may change their model; only the decoded pictures are shared between files.
        /// </summary>
        public static void Prepare(IEnumerable<string> paths)
        {
            var pictures = new ConcurrentDictionary<string, Lazy<PngImage>>();
            foreach (string path in paths)
                if (File.Exists(path)) prepared.TryAdd(Path.GetFullPath(path), Task.Run(() => Read(path, pictures)));
        }

        public static AnimatedGlbModel Load(string path) =>
            prepared.TryRemove(Path.GetFullPath(path), out var ready) ? ready.GetAwaiter().GetResult() : Read(path, null);

        private static AnimatedGlbModel Read(string path, ConcurrentDictionary<string, Lazy<PngImage>> pictures)
        {
            using var document = GlbDocument.Load(path);
            try { return LoadCore(document, pictures); }
            catch (Exception error) when (error is JsonException or EndOfStreamException or KeyNotFoundException or InvalidOperationException
                or ArgumentException or IndexOutOfRangeException or OverflowException)
            { throw new InvalidDataException("Malformed GLB structure or values.", error); }
        }
        private static AnimatedGlbModel LoadCore(GlbDocument document, ConcurrentDictionary<string, Lazy<PngImage>> pictures)
        {
            byte[] bytes = document.Bytes;
            int binaryStart = document.BinaryOffset, binarySize = bytes.Length - binaryStart;
            var root = document.Root;
            if(root.TryGetProperty("extensionsRequired",out var required))foreach(var extension in required.EnumerateArray())
                if(extension.GetString()!="KHR_materials_pbrSpecularGlossiness")throw new NotSupportedException("Required GLB extension: "+extension.GetString());
            var accessors=root.GetProperty("accessors");var views=root.GetProperty("bufferViews");
            var cache=new Dictionary<int,float[]>();
            long decodedBytes = 0;
            void ReservePayload(long payload) {
                if (payload < 0 || payload > GlbDocument.MaxDecodedAssetBytes - decodedBytes) throw new NotSupportedException("GLB exceeds the 256 MiB decoded asset budget.");
                decodedBytes += payload;
            }
            float[] Read(int id) {
                if(cache.TryGetValue(id,out var result))return result;
                var a = document.AccessorAt(id);
                int count = a.Count, arity = a.Arity, type = a.Type, size = type is 5121 or 5120 ? 1 : type is 5122 or 5123 ? 2 : 4;
                bool normalized = a.Normalized;
                long payload = (long)count * arity * sizeof(float);
                ReservePayload(payload);
                result=new float[checked(count*arity)];
                for(int i=0;i<count;i++)for(int c=0;c<arity;c++) {
                    int at=a.Offset+i*a.Stride+c*size;
                    float value=type switch {5126=>BitConverter.ToSingle(bytes,at),5125=>BitConverter.ToUInt32(bytes,at),5123=>BitConverter.ToUInt16(bytes,at),5121=>bytes[at],5122=>BitConverter.ToInt16(bytes,at),5120=>(sbyte)bytes[at],_=>throw new NotSupportedException("Component type.")};
                    if(normalized)value=type switch {5121=>value/255,5123=>value/65535,5120=>Math.Max(-1,value/127),5122=>Math.Max(-1,value/32767),_=>value};
                    if(!float.IsFinite(value))throw new InvalidDataException("Non-finite accessor.");result[i*arity+c]=value;
                }
                cache.Add(id,result);return result;
            }
            Matrix4 Matrix(float[] m,int offset=0)=>new(m[offset],m[offset+1],m[offset+2],m[offset+3],m[offset+4],m[offset+5],m[offset+6],m[offset+7],m[offset+8],m[offset+9],m[offset+10],m[offset+11],m[offset+12],m[offset+13],m[offset+14],m[offset+15]);
            Vector4 Vector(JsonElement value)=>new(value[0].GetSingle(),value[1].GetSingle(),value[2].GetSingle(),value.GetArrayLength()>3?value[3].GetSingle():0);
            var model=new AnimatedGlbModel();var nodes=root.GetProperty("nodes");model.Nodes=new Node[nodes.GetArrayLength()];
            for(int i=0;i<model.Nodes.Length;i++) {
                var n=nodes[i];var node=new Node();model.Nodes[i]=node;
                node.Name=n.TryGetProperty("name",out var nodeName)?nodeName.GetString():null;
                if(n.TryGetProperty("translation",out var v))node.Translation=Vector(v).Xyz;
                if(n.TryGetProperty("scale",out v))node.Scale=Vector(v).Xyz;
                if(n.TryGetProperty("rotation",out v)){var q=Vector(v);node.Rotation=new Quaternion(q.X,q.Y,q.Z,q.W).Normalized();}
                if(n.TryGetProperty("matrix",out v)){var m=new float[16];for(int j=0;j<16;j++)m[j]=v[j].GetSingle();node.Matrix=Matrix(m);}
            }
            for(int i=0;i<model.Nodes.Length;i++)if(nodes[i].TryGetProperty("children",out var children))foreach(var child in children.EnumerateArray()) {
                int c=child.GetInt32();if(c<0||c>=model.Nodes.Length||model.Nodes[c].Parent!=-1)throw new InvalidDataException("Node hierarchy.");model.Nodes[c].Parent=i;
            }
            var order=new List<int>();var visited=new byte[model.Nodes.Length];
            var ancestors = new List<int>();
            for(int i=0;i<model.Nodes.Length;i++) {
                int current = i; ancestors.Clear();
                while (current >= 0 && visited[current] != 2) {
                    if (visited[current] == 1) throw new InvalidDataException("Node cycle.");
                    visited[current] = 1; ancestors.Add(current); current = model.Nodes[current].Parent;
                }
                for (int j = ancestors.Count - 1; j >= 0; j--) { visited[ancestors[j]] = 2; order.Add(ancestors[j]); }
            }
            model.Order=order.ToArray();
            HashSet<int> activeNodes = null;
            if (root.TryGetProperty("scenes", out var scenes)) {
                int sceneIndex = root.TryGetProperty("scene", out var defaultScene) ? defaultScene.GetInt32() : 0;
                if (sceneIndex < 0 || sceneIndex >= scenes.GetArrayLength()) throw new InvalidDataException("Default scene index.");
                activeNodes = new HashSet<int>(); var pending = new Stack<int>();
                foreach (var sceneRoot in scenes[sceneIndex].GetProperty("nodes").EnumerateArray()) {
                    int id = sceneRoot.GetInt32();
                    if (id < 0 || id >= model.Nodes.Length || model.Nodes[id].Parent >= 0) throw new InvalidDataException("Scene root node.");
                    pending.Push(id);
                }
                while (pending.Count > 0) {
                    int id = pending.Pop(); if (!activeNodes.Add(id)) continue;
                    if (nodes[id].TryGetProperty("children", out var children)) foreach (var child in children.EnumerateArray()) pending.Push(child.GetInt32());
                }
            }
            var skins=new List<Skin>();
            if(root.TryGetProperty("skins",out var skinList))foreach(var skin in skinList.EnumerateArray()) {
                var joints=skin.GetProperty("joints");if(joints.GetArrayLength()>64)throw new NotSupportedException("Maximum 64 joints per skin.");
                var data=new Skin {Joints=new int[joints.GetArrayLength()],InverseBind=new Matrix4[joints.GetArrayLength()]};
                float[] bind=skin.TryGetProperty("inverseBindMatrices",out var v)?Read(v.GetInt32()):null;
                for(int j=0;j<data.Joints.Length;j++) {data.Joints[j]=joints[j].GetInt32();if(data.Joints[j]<0||data.Joints[j]>=model.Nodes.Length)throw new InvalidDataException("Joint node.");data.InverseBind[j]=bind==null?Matrix4.Identity:Matrix(bind,j*16);}
                skins.Add(data);
            }
            model.Skins=skins.ToArray();var imageList=new List<PngImage>();
            if(root.TryGetProperty("images",out var images))foreach(var image in images.EnumerateArray()) {
                if(image.GetProperty("mimeType").GetString()!="image/png")throw new NotSupportedException("Embedded PNG required.");
                var view=views[image.GetProperty("bufferView").GetInt32()];int offset=view.TryGetProperty("byteOffset",out var v)?v.GetInt32():0,size=view.GetProperty("byteLength").GetInt32();
                if(offset<0||size<24||(long)offset+size>binarySize)throw new InvalidDataException("Image bounds.");
                int width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(binaryStart + offset + 16, 4));
                int height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(binaryStart + offset + 20, 4));
                if (width < 1 || height < 1 || width > 4096 || height > 4096) throw new InvalidDataException("Image dimensions.");
                ReservePayload((long)width * height * 8 + size); // RGBA result plus bounded decoder scratch and source.
                var png = bytes.AsSpan(binaryStart+offset,size).ToArray();
                imageList.Add(pictures == null ? PngImage.Decode(png)
                    : pictures.GetOrAdd(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(png)), _ => new(() => PngImage.Decode(png))).Value);
            }
            model.Images=imageList.ToArray();var meshList=new List<Mesh>();
            for(int i=0;i<model.Nodes.Length;i++)if((activeNodes == null || activeNodes.Contains(i)) && nodes[i].TryGetProperty("mesh",out var meshId))foreach(var primitive in root.GetProperty("meshes")[meshId.GetInt32()].GetProperty("primitives").EnumerateArray()) {
                if(primitive.TryGetProperty("mode",out var mode)&&mode.GetInt32()!=4)throw new NotSupportedException("Triangle meshes required.");
                var a=primitive.GetProperty("attributes");float[] p=Read(a.GetProperty("POSITION").GetInt32()),n=Read(a.GetProperty("NORMAL").GetInt32());
                float[] uv=a.TryGetProperty("TEXCOORD_0",out var v)?Read(v.GetInt32()):new float[p.Length/3*2];
                int skin=nodes[i].TryGetProperty("skin",out v)?v.GetInt32():-1;
                if(skin>=model.Skins.Length)throw new InvalidDataException("Mesh skin.");
                float[] joints=skin>=0?Read(a.GetProperty("JOINTS_0").GetInt32()):null,weights=skin>=0?Read(a.GetProperty("WEIGHTS_0").GetInt32()):null;
                ReservePayload((long)p.Length / 3 * 16 * sizeof(float));
                var mesh=new Mesh{Node=i,Skin=skin,Vertices=new float[p.Length/3*16]};
                for(int vertex=0;vertex<p.Length/3;vertex++) {
                    Array.Copy(p,vertex*3,mesh.Vertices,vertex*16,3);Array.Copy(n,vertex*3,mesh.Vertices,vertex*16+3,3);Array.Copy(uv,vertex*2,mesh.Vertices,vertex*16+6,2);
                    if(skin>=0){double sum=0;for(int j=0;j<4;j++){int joint=(int)joints[vertex*4+j];if(joint<0||joint>=model.Skins[skin].Joints.Length||weights[vertex*4+j]<0)throw new InvalidDataException("Vertex joint/weight.");mesh.Vertices[vertex*16+8+j]=joint;sum+=weights[vertex*4+j];}if(sum<=0)throw new InvalidDataException("Zero skin weights.");for(int j=0;j<4;j++)mesh.Vertices[vertex*16+12+j]=(float)(weights[vertex*4+j]/sum);}
                }
                Vector3 min=new(float.MaxValue),max=new(float.MinValue);
                for(int vertex=0;vertex<p.Length;vertex+=3) {
                    Vector3 point=new(p[vertex],p[vertex+1],p[vertex+2]);
                    min=Vector3.ComponentMin(min,point);max=Vector3.ComponentMax(max,point);
                }
                mesh.Center=(min+max)*0.5f;
                float[] indices=Read(primitive.GetProperty("indices").GetInt32());ReservePayload((long)indices.Length * sizeof(uint));mesh.Indices=new uint[indices.Length];
                if(indices.Length%3!=0)throw new InvalidDataException("Triangle indices.");
                for(int j=0;j<indices.Length;j++){if(indices[j]<0||indices[j]>=p.Length/3||indices[j]!=(int)indices[j])throw new InvalidDataException("Index bounds.");mesh.Indices[j]=(uint)indices[j];}
                if(primitive.TryGetProperty("material",out var materialId)) {
                    var material=root.GetProperty("materials")[materialId.GetInt32()];JsonElement diffuse=default;
                    mesh.Alpha=material.TryGetProperty("alphaMode",out v)?v.GetString() switch {
                        "OPAQUE"=>AlphaMode.Opaque,"MASK"=>AlphaMode.Mask,"BLEND"=>AlphaMode.Blend,
                        _=>throw new InvalidDataException("Unknown material alpha mode.")}:AlphaMode.Opaque;
                    if(material.TryGetProperty("alphaCutoff",out v))mesh.AlphaCutoff=v.GetSingle();
                    if(!float.IsFinite(mesh.AlphaCutoff)||mesh.AlphaCutoff<0)throw new InvalidDataException("Invalid alpha cutoff.");
                    mesh.DoubleSided=material.TryGetProperty("doubleSided",out v)&&v.GetBoolean();
                    if(material.TryGetProperty("extensions",out v)&&v.TryGetProperty("KHR_materials_pbrSpecularGlossiness",out var spec))diffuse=spec;
                    else if(material.TryGetProperty("pbrMetallicRoughness",out v))diffuse=v;
                    if(diffuse.ValueKind!=JsonValueKind.Undefined) {
                        if(diffuse.TryGetProperty("diffuseFactor",out v)||diffuse.TryGetProperty("baseColorFactor",out v)) {
                            if (v.GetArrayLength() != 4) throw new InvalidDataException("Material color must contain four components.");
                            mesh.Color=Vector(v);
                            for (int c = 0; c < 4; c++) if (!float.IsFinite(mesh.Color[c]) || mesh.Color[c] < 0 || mesh.Color[c] > 1) throw new InvalidDataException("Material color range.");
                        }
                        if(diffuse.TryGetProperty("diffuseTexture",out v)||diffuse.TryGetProperty("baseColorTexture",out v))mesh.Image=root.GetProperty("textures")[v.GetProperty("index").GetInt32()].GetProperty("source").GetInt32();
                    }
                    if(mesh.Image < -1 || mesh.Image >= model.Images.Length)throw new InvalidDataException("Material image bounds.");
                }
                meshList.Add(mesh);
            }
            model.Meshes=meshList.ToArray();
            if(root.TryGetProperty("animations",out var animations))foreach(var animation in animations.EnumerateArray()) {
                var channels=new List<Channel>();float duration=0;var samplers=animation.GetProperty("samplers");
                foreach(var channel in animation.GetProperty("channels").EnumerateArray()) {
                    var sampler=samplers[channel.GetProperty("sampler").GetInt32()];var target=channel.GetProperty("target");
                    int node=target.GetProperty("node").GetInt32();
                    AnimationPath pathId=target.GetProperty("path").GetString() switch {
                        "translation"=>AnimationPath.Translation,"rotation"=>AnimationPath.Rotation,
                        "scale"=>AnimationPath.Scale,_=>throw new NotSupportedException("Morph animation not supported.")};
                    if(node<0||node>=model.Nodes.Length||model.Nodes[node].Matrix.HasValue)throw new InvalidDataException("Animated node must use TRS.");
                    string interpolation=sampler.TryGetProperty("interpolation",out var v)?v.GetString():"LINEAR";
                    int input = sampler.GetProperty("input").GetInt32(), output = sampler.GetProperty("output").GetInt32();
                    if (accessors[input].GetProperty("type").GetString() != "SCALAR" || accessors[input].GetProperty("componentType").GetInt32() != 5126
                        || accessors[output].GetProperty("type").GetString() != (pathId == AnimationPath.Rotation ? "VEC4" : "VEC3")
                        || accessors[output].GetProperty("componentType").GetInt32() != 5126)
                        throw new InvalidDataException("Animation accessor shape/component type.");
                    var c=new Channel{Node=node,Path=pathId,Arity=pathId==AnimationPath.Rotation?4:3,
                        Interpolation=interpolation switch {
                            "LINEAR"=>AnimationInterpolation.Linear,"STEP"=>AnimationInterpolation.Step,
                            "CUBICSPLINE"=>AnimationInterpolation.CubicSpline,_=>throw new NotSupportedException("Animation interpolation.")},
                        Times=Read(input),Values=Read(output)};
                    if(c.Values.Length!=c.Times.Length*c.Arity*(c.Interpolation==AnimationInterpolation.CubicSpline?3:1))throw new InvalidDataException("Animation values.");
                    if (channels.Exists(existing => existing.Node == node && existing.Path == pathId)) throw new InvalidDataException("Duplicate animation target.");
                    if (pathId == AnimationPath.Rotation) for (int key = 0; key < c.Times.Length; key++) {
                        int at = (key * (c.Interpolation == AnimationInterpolation.CubicSpline ? 3 : 1) + (c.Interpolation == AnimationInterpolation.CubicSpline ? 1 : 0)) * 4;
                        double norm = 0; for (int component = 0; component < 4; component++) norm += (double)c.Values[at + component] * c.Values[at + component];
                        if (Math.Abs(norm - 1) > .001) throw new InvalidDataException("Animation quaternion must have unit length.");
                    }
                    for(int j=0;j<c.Times.Length;j++)if(c.Times[j]<0||(j>0&&c.Times[j]<=c.Times[j-1]))throw new InvalidDataException("Animation times.");
                    duration=Math.Max(duration,c.Times[^1]);channels.Add(c);
                }
                var clip=new Clip{Name=animation.TryGetProperty("name",out var name)?name.GetString():"clip-"+model.Clips.Count,Duration=duration,Channels=channels.ToArray()};model.Clips.Add(clip.Name,clip);
            }
            return model;
        }
    }
}
