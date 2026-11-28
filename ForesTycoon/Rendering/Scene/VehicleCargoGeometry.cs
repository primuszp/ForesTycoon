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
        var colour = kind switch {
            IndustrySupply.Export => Color.FromArgb(232, 224, 195),
            IndustrySupply.Kaolin => Color.FromArgb(196, 178, 151),
            IndustrySupply.Chemicals => Color.FromArgb(89, 144, 160),
            _ => Color.FromArgb(105, 133, 116)
        };
        float w = model.Width * .40f;
        float rear = model.Articulated ? model.TrailerAxle - w : -model.Wheelbase * .6f;
        float front = model.Articulated ? model.Kingpin : model.AxleMidpoint;
        float pitch = (front - rear) / 4, deck = model.KingpinHeight * 1.2f;
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
            for (int n = 0; n < 4 && n < fill * 4; n++) {
                float x = rear + n * pitch;
                float top = deck + w * Math.Min(1, fill * 4 - n);
                Box(frame, new(x, -w, deck), new(x + .88f * pitch, w, top), colour);
                Box(frame, new(x + .4f * pitch, -w, top), new(x + .45f * pitch, w, top + .015f), Color.FromArgb(93, 90, 76));
            }
        });
    }
    // An axis-aligned box in the machine frame: top lit, sides shaded, end faces showing the light cut wood.
    internal static void Box(Matrix4 frame, Vector3 min, Vector3 max, Color colour)
    {
        Vector3 P(float x, float y, float z) => Vector3.TransformPosition(new Vector3(x, y, z), frame);
        Color Shade(float f) => Color.FromArgb(colour.A, (int)(colour.R * f), (int)(colour.G * f), (int)(colour.B * f));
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
    }

}
