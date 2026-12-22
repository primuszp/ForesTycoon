using System.Drawing;
using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

internal static class VehicleCargoGeometry
{
    internal static void Draw(ITruckModel model, IndustrySupply? kind, float fill, Matrix4 frame)
    {
        if (kind == null || fill <= 0) return;
        // Palletised paper, bulk bags and sealed chemical containers travel on the load deck.
        var colour = Tint(kind.Value);
        float w = model.Width * .40f;
        float rear = model.Articulated ? model.TrailerAxle - w : -model.Wheelbase * .6f;
        float front = model.Articulated ? model.Kingpin : model.AxleMidpoint;
        float deck = model.KingpinHeight * 1.2f;
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => Pallets(frame, rear, front, w, deck, w, fill, colour));
    }

    internal static Color Tint(IndustrySupply kind) => kind switch {
        IndustrySupply.Export => Color.FromArgb(232, 224, 195),
        IndustrySupply.Kaolin => Color.FromArgb(196, 178, 151),
        IndustrySupply.Chemicals => Color.FromArgb(89, 144, 160),
        _ => Color.FromArgb(105, 133, 116)
    };

    // Four strapped pallets along the deck, filled from the rear.
    internal static void Pallets(Matrix4 frame, float rear, float front, float halfWidth, float deck, float height, float fill, Color colour)
    {
        float pitch = (front - rear) / 4;
        for (int n = 0; n < 4 && n < fill * 4; n++) {
            float x = rear + n * pitch;
            float top = deck + height * Math.Min(1, fill * 4 - n);
            Box(frame, new(x, -halfWidth, deck), new(x + .88f * pitch, halfWidth, top), colour);
            Box(frame, new(x + .4f * pitch, -halfWidth, top), new(x + .45f * pitch, halfWidth, top + .015f), Color.FromArgb(93, 90, 76));
        }
    }
    // An axis-aligned box in the machine frame: top lit, sides shaded, end faces showing the light cut wood. Closed on all
    // six sides: raised boxes (car bodies, cabs, posts) must not open to a low camera.
    internal static void Box(Matrix4 frame, Vector3 min, Vector3 max, Color colour)
    {
        Vector3 P(float x, float y, float z) => Vector3.TransformPosition(new Vector3(x, y, z), frame);
        Color Shade(float f) => Color.FromArgb(colour.A, (int)Math.Min(255, colour.R * f), (int)Math.Min(255, colour.G * f), (int)Math.Min(255, colour.B * f));
        void Face(Color c, Vector3 a, Vector3 b, Vector3 d, Vector3 e)
        {
            DynamicPrimitiveBatch.Color4(c);
            DynamicPrimitiveBatch.Vertex3(a); DynamicPrimitiveBatch.Vertex3(b); DynamicPrimitiveBatch.Vertex3(d); DynamicPrimitiveBatch.Vertex3(e);
        }
        Face(Shade(1.05f), P(min.X, min.Y, max.Z), P(max.X, min.Y, max.Z), P(max.X, max.Y, max.Z), P(min.X, max.Y, max.Z));
        Face(Shade(0.8f), P(min.X, min.Y, min.Z), P(max.X, min.Y, min.Z), P(max.X, min.Y, max.Z), P(min.X, min.Y, max.Z));
        Face(Shade(0.7f), P(min.X, max.Y, min.Z), P(max.X, max.Y, min.Z), P(max.X, max.Y, max.Z), P(min.X, max.Y, max.Z));
        Face(Shade(0.9f), P(max.X, min.Y, min.Z), P(max.X, max.Y, min.Z), P(max.X, max.Y, max.Z), P(max.X, min.Y, max.Z));
        Face(Shade(0.9f), P(min.X, min.Y, min.Z), P(min.X, max.Y, min.Z), P(min.X, max.Y, max.Z), P(min.X, min.Y, max.Z));
        Face(Shade(0.55f), P(min.X, min.Y, min.Z), P(min.X, max.Y, min.Z), P(max.X, max.Y, min.Z), P(max.X, min.Y, min.Z));
    }

    // A gable roof over min..max: eaves along X at min.Z, the ridge at max.Z. Same shading rule as Box.
    internal static void Gable(Matrix4 frame, Vector3 min, Vector3 max, Color colour)
    {
        Vector3 P(float x, float y, float z) => Vector3.TransformPosition(new Vector3(x, y, z), frame);
        Color Shade(float f) => Color.FromArgb(colour.A, (int)Math.Min(255, colour.R * f), (int)Math.Min(255, colour.G * f), (int)Math.Min(255, colour.B * f));
        float midY = (min.Y + max.Y) * .5f;
        void Quad(Color c, Vector3 a, Vector3 b, Vector3 d, Vector3 e)
        {
            DynamicPrimitiveBatch.Color4(c);
            DynamicPrimitiveBatch.Vertex3(a); DynamicPrimitiveBatch.Vertex3(b); DynamicPrimitiveBatch.Vertex3(d); DynamicPrimitiveBatch.Vertex3(e);
        }
        Quad(Shade(1.0f), P(min.X, min.Y, min.Z), P(max.X, min.Y, min.Z), P(max.X, midY, max.Z), P(min.X, midY, max.Z));
        Quad(Shade(0.78f), P(min.X, max.Y, min.Z), P(min.X, midY, max.Z), P(max.X, midY, max.Z), P(max.X, max.Y, min.Z));
        // Gable ends as degenerate quads (one vertex repeated) so they share the quad batch.
        Quad(Shade(0.88f), P(max.X, min.Y, min.Z), P(max.X, max.Y, min.Z), P(max.X, midY, max.Z), P(max.X, midY, max.Z));
        Quad(Shade(0.88f), P(min.X, min.Y, min.Z), P(min.X, midY, max.Z), P(min.X, midY, max.Z), P(min.X, max.Y, min.Z));
        // The soffit closes the roof underneath where it overhangs the walls.
        Quad(Shade(0.5f), P(min.X, min.Y, min.Z), P(min.X, max.Y, min.Z), P(max.X, max.Y, min.Z), P(max.X, min.Y, min.Z));
    }

    // An upright cylinder (silo, chimney) or, with tip > 0, a cone frustum (chip heap): side faces shaded by facing.
    internal static void Cylinder(Matrix4 frame, Vector3 baseCentre, float radius, float height, Color colour, float topRadius = -1, int sides = 10)
    {
        if (topRadius < 0) topRadius = radius;
        Vector3 P(Vector3 p) => Vector3.TransformPosition(p, frame);
        Vector3 top = baseCentre + new Vector3(0, 0, height);
        for (int i = 0; i < sides; i++)
        {
            float a0 = i * MathF.Tau / sides, a1 = (i + 1) * MathF.Tau / sides;
            Vector3 d0 = new(MathF.Cos(a0), MathF.Sin(a0), 0), d1 = new(MathF.Cos(a1), MathF.Sin(a1), 0);
            // Light from the camera-facing (-X, -Y) quarter, matching Box's brighter front faces.
            float f = .78f + .18f * -Vector2.Dot(((d0 + d1) * .5f).Xy.Normalized(), new Vector2(.6f, .8f));
            DynamicPrimitiveBatch.Color4(Color.FromArgb(colour.A, (int)Math.Min(255, colour.R * f), (int)Math.Min(255, colour.G * f), (int)Math.Min(255, colour.B * f)));
            DynamicPrimitiveBatch.Vertex3(P(baseCentre + d0 * radius)); DynamicPrimitiveBatch.Vertex3(P(baseCentre + d1 * radius));
            DynamicPrimitiveBatch.Vertex3(P(top + d1 * topRadius)); DynamicPrimitiveBatch.Vertex3(P(top + d0 * topRadius));
            if (topRadius > 0)
            {
                DynamicPrimitiveBatch.Color4(Color.FromArgb(colour.A, (int)Math.Min(255, colour.R * 1.06f), (int)Math.Min(255, colour.G * 1.06f), (int)Math.Min(255, colour.B * 1.06f)));
                DynamicPrimitiveBatch.Vertex3(P(top)); DynamicPrimitiveBatch.Vertex3(P(top));
                DynamicPrimitiveBatch.Vertex3(P(top + d0 * topRadius)); DynamicPrimitiveBatch.Vertex3(P(top + d1 * topRadius));
            }
            // The base cap: a wheel turned on its side shows it, and a raised silo must not open underneath.
            DynamicPrimitiveBatch.Color4(Color.FromArgb(colour.A, (int)(colour.R * .6f), (int)(colour.G * .6f), (int)(colour.B * .6f)));
            DynamicPrimitiveBatch.Vertex3(P(baseCentre)); DynamicPrimitiveBatch.Vertex3(P(baseCentre));
            DynamicPrimitiveBatch.Vertex3(P(baseCentre + d1 * radius)); DynamicPrimitiveBatch.Vertex3(P(baseCentre + d0 * radius));
        }
    }

}
