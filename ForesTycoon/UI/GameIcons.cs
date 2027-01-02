using System;
using ImGuiNET;
using NVec2 = System.Numerics.Vector2;
using NVec4 = System.Numerics.Vector4;

namespace ForesTycoon
{
    internal enum GameIcon
    {
        GameMenu, Save, Load, Exit, NewMap,
        Pause, Play, Fast, Faster,
        Inspect, Raise, Lower, Road, RoadRemove, Plant, Harvest, Sawmill, Truck, TruckAdd,
        Vehicles, Forestry, Environment, Graphics, Developer, Help, Camera, Deer,
        Spruce, Birch, Oak, Beech,
        Sun, Cloud, Rain, Storm, Thermometer, Calendar, Timber, Lightning, Speedometer,
        RoadRepair, Macadam, SkidTrail, SkidTrailRemove, Depot, Forwarder, TimberRemove, Canal, Thin, Tend,
        Office, Bulldoze, DirtRoad, Info, Compartments, Development, Land, Ranking
    }

    /// <summary>
    /// Shared game icon entry point. The painted atlas supplies the first 46 icons; the few newer ones are drawn as vectors.
    /// </summary>
    internal static class GameIcons
    {
        /// <summary>The icon of a tree species, alike on the HUD and on the editor's forest map.</summary>
        internal static GameIcon ForSpecies(ForesTycoon.Ecology.ForestSpecies species) => species switch
        {
            ForesTycoon.Ecology.ForestSpecies.Birch => GameIcon.Birch,
            ForesTycoon.Ecology.ForestSpecies.Oak or ForesTycoon.Ecology.ForestSpecies.SessileOak or ForesTycoon.Ecology.ForestSpecies.TurkeyOak => GameIcon.Oak,
            ForesTycoon.Ecology.ForestSpecies.Beech or ForesTycoon.Ecology.ForestSpecies.Maple or ForesTycoon.Ecology.ForestSpecies.Ash => GameIcon.Beech,
            _ => ForesTycoon.Ecology.ForestSpeciesTraits.For(species).Conifer ? GameIcon.Spruce
                : ForesTycoon.Ecology.ForestSpeciesTraits.For(species).Shrub ? GameIcon.Birch : GameIcon.Beech
        };
        internal static readonly uint Leaf = Rgb(118, 176, 72);
        internal static readonly uint DarkLeaf = Rgb(62, 118, 58);
        internal static readonly uint Wood = Rgb(170, 118, 66);
        internal static readonly uint DarkWood = Rgb(110, 74, 44);
        internal static readonly uint Water = Rgb(92, 160, 220);
        internal static readonly uint Amber = Rgb(240, 186, 78);
        internal static readonly uint Earth = Rgb(150, 122, 82);

        internal static uint Rgb(int r, int g, int b, int a = 255) =>
            (uint)(r | (g << 8) | (b << 16) | (a << 24));

        internal static uint Color(NVec4 color) => ImGui.ColorConvertFloat4ToU32(color);

        /// <summary>Draws an icon inside the square at <paramref name="origin"/> with side <paramref name="size"/>.</summary>
        internal static void Draw(ImDrawListPtr dl, GameIcon icon, NVec2 origin, float size, uint ink)
        {
            if (GameIconAtlas.Draw(dl, icon, origin, size, ink)) return;
            if (icon is GameIcon.Thin or GameIcon.Tend)
            {
                // The felling and planting art with a badge, so the four forestry tools never share one picture.
                Draw(dl, icon == GameIcon.Thin ? GameIcon.Harvest : GameIcon.Plant, origin, size, ink);
                DrawToolBadge(dl, origin, size, ink, icon == GameIcon.Thin);
                return;
            }
            if (icon == GameIcon.TimberRemove)
            {
                Draw(dl, GameIcon.Timber, origin, size, ink);
                DrawRemovalBadge(dl, origin, size, ink);
                return;
            }
            var c = new Canvas(dl, origin, size, ink);
            switch (icon)
            {
                case GameIcon.Canal:
                    // An isometric meadow tile, like the painted road and trail icons, cut by a water-filled trench.
                    c.Poly(Rgb(118, 94, 62), 0.06f, 0.42f, 0.50f, 0.66f, 0.50f, 0.86f, 0.06f, 0.62f);
                    c.Poly(Earth, 0.50f, 0.66f, 0.94f, 0.42f, 0.94f, 0.62f, 0.50f, 0.86f);
                    c.Poly(Leaf, 0.50f, 0.18f, 0.94f, 0.42f, 0.50f, 0.66f, 0.06f, 0.42f);
                    c.Poly(Water, 0.17f, 0.36f, 0.39f, 0.24f, 0.83f, 0.48f, 0.61f, 0.60f);
                    c.Poly(Rgb(56, 112, 168), 0.61f, 0.60f, 0.83f, 0.48f, 0.83f, 0.56f, 0.61f, 0.68f);
                    break;
                case GameIcon.DirtRoad:
                    // An earth road in perspective: brown bed, two darker ruts and a grass strip between them.
                    c.Poly(Rgb(145, 108, 70), 0.38f, 0.12f, 0.62f, 0.12f, 0.90f, 0.88f, 0.10f, 0.88f);
                    c.Poly(Rgb(104, 78, 50), 0.42f, 0.12f, 0.46f, 0.12f, 0.36f, 0.88f, 0.26f, 0.88f);
                    c.Poly(Rgb(104, 78, 50), 0.54f, 0.12f, 0.58f, 0.12f, 0.74f, 0.88f, 0.64f, 0.88f);
                    c.Poly(Rgb(104, 140, 64), 0.485f, 0.12f, 0.515f, 0.12f, 0.56f, 0.88f, 0.44f, 0.88f);
                    break;
                case GameIcon.Office:
                    // A log lodge with a green roof and a small fir beside it.
                    c.RectFilled(0.14f, 0.50f, 0.70f, 0.86f, Wood);
                    c.Poly(Rgb(52, 104, 60), 0.06f, 0.52f, 0.42f, 0.22f, 0.78f, 0.52f);
                    c.RectFilled(0.36f, 0.62f, 0.50f, 0.86f, DarkWood);
                    c.Poly(DarkLeaf, 0.84f, 0.26f, 0.72f, 0.62f, 0.96f, 0.62f);
                    c.Poly(Leaf, 0.84f, 0.42f, 0.70f, 0.80f, 0.98f, 0.80f);
                    c.Line(0.04f, 0.86f, 0.96f, 0.86f, Earth, 1.2f);
                    break;
                case GameIcon.Bulldoze:
                    // A dozer blade pushing a stump.
                    c.RectFilled(0.30f, 0.40f, 0.78f, 0.66f, Amber);
                    c.RectFilled(0.50f, 0.24f, 0.72f, 0.42f, Rgb(80, 84, 90));
                    c.RectFilled(0.30f, 0.66f, 0.82f, 0.82f, Rgb(40, 40, 42));
                    c.Poly(Rgb(110, 114, 120), 0.10f, 0.36f, 0.24f, 0.36f, 0.24f, 0.84f, 0.06f, 0.84f);
                    c.RectFilled(0.00f, 0.70f, 0.06f, 0.84f, Wood);
                    break;
                case GameIcon.Compartments:
                    // An isometric meadow tile split into two compartments, each with its own coloured border.
                    c.Poly(Leaf, 0.50f, 0.14f, 0.96f, 0.44f, 0.50f, 0.74f, 0.04f, 0.44f);
                    c.Poly(DarkLeaf, 0.04f, 0.44f, 0.50f, 0.74f, 0.50f, 0.84f, 0.04f, 0.54f);
                    c.Poly(Earth, 0.50f, 0.74f, 0.96f, 0.44f, 0.96f, 0.54f, 0.50f, 0.84f);
                    c.Line(0.20f, 0.44f, 0.50f, 0.25f, Amber, 1.4f); c.Line(0.50f, 0.25f, 0.62f, 0.33f, Amber, 1.4f);
                    c.Line(0.62f, 0.33f, 0.32f, 0.52f, Amber, 1.4f); c.Line(0.32f, 0.52f, 0.20f, 0.44f, Amber, 1.4f);
                    c.Line(0.68f, 0.37f, 0.80f, 0.44f, Water, 1.4f); c.Line(0.80f, 0.44f, 0.50f, 0.63f, Water, 1.4f);
                    c.Line(0.50f, 0.63f, 0.38f, 0.56f, Water, 1.4f); c.Line(0.38f, 0.56f, 0.68f, 0.37f, Water, 1.4f);
                    break;
                case GameIcon.Development:
                    // One element, and the two it opens.
                    c.Line(0.34f, 0.50f, 0.52f, 0.50f, Amber, 1.6f); c.Line(0.52f, 0.22f, 0.52f, 0.78f, Amber, 1.6f);
                    c.Line(0.52f, 0.22f, 0.66f, 0.22f, Amber, 1.6f); c.Line(0.52f, 0.78f, 0.66f, 0.78f, Amber, 1.6f);
                    c.RectFilled(0.06f, 0.36f, 0.34f, 0.64f, Leaf); c.RectFilled(0.66f, 0.08f, 0.94f, 0.36f, Leaf); c.RectFilled(0.66f, 0.64f, 0.94f, 0.92f, DarkLeaf);
                    break;
                case GameIcon.Land:
                    // A parcel of meadow with its boundary post.
                    c.Poly(Leaf, 0.50f, 0.34f, 0.96f, 0.60f, 0.50f, 0.86f, 0.04f, 0.60f);
                    c.Poly(Earth, 0.04f, 0.60f, 0.50f, 0.86f, 0.50f, 0.95f, 0.04f, 0.69f);
                    c.Poly(DarkWood, 0.50f, 0.86f, 0.96f, 0.60f, 0.96f, 0.69f, 0.50f, 0.95f);
                    c.RectFilled(0.42f, 0.20f, 0.56f, 0.64f, Rgb(236, 232, 218)); c.RectFilled(0.42f, 0.06f, 0.56f, 0.22f, Amber);
                    break;
                case GameIcon.Ranking:
                    // A winners' stand: first, second, third.
                    c.RectFilled(0.36f, 0.22f, 0.64f, 0.90f, Amber); c.RectFilled(0.06f, 0.44f, 0.34f, 0.90f, Leaf); c.RectFilled(0.66f, 0.58f, 0.94f, 0.90f, Earth);
                    break;
                case GameIcon.Info:
                    c.Circle(0.50f, 0.50f, 0.36f, ink, 1.1f);
                    c.Text("i", 0.50f, 0.50f, ink);
                    break;
            }
        }

        internal static void DrawRemovalBadge(ImDrawListPtr dl, NVec2 origin, float size, uint ink)
        {
            var center = origin + new NVec2(0.79f, 0.25f) * size;
            uint alpha = ink & 0xff000000;
            uint red = (Color(HudTheme.Bad) & 0x00ffffff) | alpha;
            uint dark = (Rgb(48, 61, 53) & 0x00ffffff) | alpha;
            dl.AddCircleFilled(center, size * 0.20f, red, 24);
            float arm = size * 0.073f;
            float stroke = MathF.Max(1.3f, size * 0.057f);
            dl.AddLine(center - new NVec2(arm, arm), center + new NVec2(arm, arm), dark, stroke);
            dl.AddLine(center + new NVec2(-arm, arm), center + new NVec2(arm, -arm), dark, stroke);
        }

        /// <summary>Thinning: amber badge with a gap in a row of stems. Tending: moss badge with a plus.</summary>
        private static void DrawToolBadge(ImDrawListPtr dl, NVec2 origin, float size, uint ink, bool thinning)
        {
            var center = origin + new NVec2(0.79f, 0.25f) * size;
            uint alpha = ink & 0xff000000;
            uint fill = (Color(thinning ? HudTheme.AmberAccent : HudTheme.MossBright) & 0x00ffffff) | alpha;
            uint dark = (Rgb(48, 61, 53) & 0x00ffffff) | alpha;
            dl.AddCircleFilled(center, size * 0.20f, fill, 24);
            float arm = size * 0.085f, stroke = MathF.Max(1.3f, size * 0.057f);
            if (thinning) {
                dl.AddLine(center + new NVec2(-arm, -arm), center + new NVec2(-arm, arm), dark, stroke);
                dl.AddLine(center + new NVec2(arm, -arm), center + new NVec2(arm, arm), dark, stroke);
            } else {
                dl.AddLine(center - new NVec2(arm, 0), center + new NVec2(arm, 0), dark, stroke);
                dl.AddLine(center - new NVec2(0, arm), center + new NVec2(0, arm), dark, stroke);
            }
        }




        /// <summary>Unit-square drawing surface: every coordinate is a fraction of the icon size.</summary>
        private readonly struct Canvas
        {
            private readonly ImDrawListPtr dl;
            private readonly NVec2 origin;
            private readonly float size;
            private readonly float stroke;

            internal Canvas(ImDrawListPtr dl, NVec2 origin, float size, uint ink)
            {
                this.dl = dl; this.origin = origin; this.size = size;
                stroke = MathF.Max(1.2f, size * 0.06f);
            }

            private NVec2 P(float x, float y) => origin + new NVec2(x * size, y * size);

            internal void Line(float x0, float y0, float x1, float y1, uint color, float weight) =>
                dl.AddLine(P(x0, y0), P(x1, y1), color, stroke * weight);

            internal void RectFilled(float x0, float y0, float x1, float y1, uint color, float rounding = 0f) =>
                dl.AddRectFilled(P(x0, y0), P(x1, y1), color, rounding * size);

            internal void Circle(float x, float y, float r, uint color, float weight) =>
                dl.AddCircle(P(x, y), r * size, color, 0, stroke * weight);


            /// <summary>Filled polygon from x,y pairs. Concave outlines are fanned from their centroid.</summary>
            internal void Poly(uint color, params float[] xy)
            {
                int count = xy.Length / 2;
                if (count < 3) return;
                float cx = 0, cy = 0;
                for (int i = 0; i < count; i++) { cx += xy[i * 2]; cy += xy[i * 2 + 1]; }
                NVec2 centre = P(cx / count, cy / count);
                for (int i = 0; i < count; i++)
                {
                    int j = (i + 1) % count;
                    dl.AddTriangleFilled(centre, P(xy[i * 2], xy[i * 2 + 1]), P(xy[j * 2], xy[j * 2 + 1]), color);
                }
            }

            internal void Text(string text, float x, float y, uint color)
            {
                NVec2 extent = ImGui.CalcTextSize(text);
                dl.AddText(P(x, y) - extent * 0.5f, color, text);
            }
        }
    }
}
