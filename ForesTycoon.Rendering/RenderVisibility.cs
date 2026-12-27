using OpenTK.Mathematics;
namespace ForesTycoon.Rendering
{
    public readonly struct RenderVisibility
    {
        private readonly ClipPlane left, right, bottom, top, near, far;

        // Extract once per camera, rather than six square roots per object. Retain the
        // homogeneous equations so edge comparisons have the original rounding behavior.
        public RenderVisibility(Matrix4 camera)
        {
            Vector4 x = camera.Column0, y = camera.Column1, z = camera.Column2, w = camera.Column3;
            left = new(w + x); right = new(w - x);
            bottom = new(w + y); top = new(w - y);
            near = new(w + z); far = new(w - z);
        }

        public bool SphereVisible(Vector3 center, float radius)
        {
            Vector4 point = new Vector4(center, 1);
            return left.Contains(point, radius) && right.Contains(point, radius)
                && bottom.Contains(point, radius) && top.Contains(point, radius)
                && near.Contains(point, radius) && far.Contains(point, radius);
        }

        // Reject only if the caster and its entire projection down to the lowest
        // receiver lie outside the same plane. A long shadow can cross both edges.
        public bool ShadowCasterVisible(Vector3 center, float radius, Vector3 sun, float floor, float filterMargin)
        {
            if (sun.Z <= 0.0001f) return true;
            radius += filterMargin;
            Vector4 start = new(center, 1);
            Vector4 end = new(center - sun * (System.MathF.Max(0, center.Z + radius - floor) / sun.Z), 1);
            return left.Intersects(start, end, radius) && right.Intersects(start, end, radius)
                && bottom.Intersects(start, end, radius) && top.Intersects(start, end, radius)
                && near.Intersects(start, end, radius) && far.Intersects(start, end, radius);
        }

        private readonly struct ClipPlane
        {
            private readonly Vector4 equation;
            private readonly float normalLength;
            public ClipPlane(Vector4 equation) { this.equation = equation; normalLength = equation.Xyz.Length; }
            public bool Intersects(Vector4 start, Vector4 end, float radius) =>
                Contains(start, radius) || Contains(end, radius);
            public bool Contains(Vector4 point, float radius) => Vector4.Dot(point, equation) >= -radius * normalLength;
        }
    }
}
