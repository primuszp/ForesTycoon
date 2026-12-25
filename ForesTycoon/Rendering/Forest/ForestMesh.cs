using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    /// <summary>Per-tree state (scale, growth rate, season), read by the forest shader.</summary>
    internal interface IForestStateBuffer : IDisposable
    {
        void SetData(Vector4[] data, int count);
    }

    internal interface IForestMeshBackend : IGeometryBufferBackend
    {
        float ElapsedYears { get; set; }
        float CurrentYear { get; set; }
        IForestStateBuffer State { get; set; }
        void SetGrowth(ForestVertexGrowth[] data);
        IEnumerable<bool> UploadPages(MeshPages<Vertex> data, ForestGrowthRuns growth);
    }

    /// <summary>What every tree of the frame shares: the wind, the speed of a fall and the spring colours.</summary>
    internal sealed class ForestShaderFrame
    {
        internal static ForestShaderFrame Current => RenderDevice.GetState(static () => new ForestShaderFrame());
        internal float[] SpringTints = Enumerable.Repeat(1f, 18 * 3).ToArray();
        internal Vector3 Wind;
        internal float FallYears = .004f;
        /// <summary>One byte per tile, row by row: where the canopy thins so that what it hides shows through. Null switches it off.</summary>
        internal byte[] Reveal;
        internal int RevealColumns, RevealRows, RevealRevision;
        /// <summary>World XY (and 1) to the mask's texture coordinates; the direction from the scene toward the camera.</summary>
        internal Vector3 RevealU, RevealV, View;
    }

    /// <summary>A triangle mesh of trees: ordinary vertices plus the growth of the tree each one belongs to.</summary>
    internal sealed class ForestMesh : VertexBuffer
    {
        private readonly IForestMeshBackend mesh;
        internal ForestMesh() : this(SceneRenderBackends.Current.CreateForestMesh()) { }
        internal ForestMesh(IForestMeshBackend backend) : base(backend, RenderDevice.Environment) => mesh = backend;
        internal float ElapsedYears { get => mesh.ElapsedYears; set { CheckOwner(); mesh.ElapsedYears = value; } }
        internal float CurrentYear { get => mesh.CurrentYear; set { CheckOwner(); mesh.CurrentYear = value; } }
        internal IForestStateBuffer State { get => mesh.State; set { CheckOwner(); mesh.State = value; } }
        internal void SetGrowth(ForestVertexGrowth[] data)
        { CheckOwner(); mesh.SetGrowth(data); extraBytes = (long)data.Length * ForestVertexGrowth.Stride; }
        internal IEnumerable<bool> UploadPages(MeshPages<Vertex> data, ForestGrowthRuns growth)
        {
            CheckOwner();
            // Account for the reserved buffers while their bounded upload is still in progress.
            vertexBytes = (long)data.Count * Vertex.Stride;
            extraBytes = (long)growth.Count * ForestVertexGrowth.Stride;
            using var pages = mesh.UploadPages(data, growth).GetEnumerator();
            while (true) {
                // MoveNext performs the upload, so ownership must be checked before it.
                CheckOwner();
                if (!pages.MoveNext()) yield break;
                yield return pages.Current;
            }
        }
    }
}
