using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace ForesTycoon;

internal static class StandTreatmentComparison
{
    // Both panels use actual stem positions and designation commands from the same saved stand.
    internal static void Run(string directory, string output)
    {
        XNamespace svg = "http://www.w3.org/2000/svg";
        var image = new XElement(svg + "svg", new XAttribute("viewBox", "0 0 1000 490"),
            new XAttribute("width", 1000), new XAttribute("height", 490),
            new XAttribute("font-family", "Helvetica, sans-serif"));
        image.Add(new XElement(svg + "rect", new XAttribute("width", 1000), new XAttribute("height", 490), new XAttribute("fill", "#f4eedc")));
        void Label(int x, int y, int size, string label) => image.Add(new XElement(svg + "text",
            new XAttribute("x", x), new XAttribute("y", y), new XAttribute("font-size", size), new XAttribute("fill", "#263e32"), label));
        Label(22, 35, 24, "Kezelési terv · a tölgyes törzstérképe");
        foreach (bool continuous in new[] { false, true }) {
            using var world = WorldLoader.CreateStart(Path.GetFullPath(Path.Combine(directory, "plot.project.json")), enableRendering: false);
            using (var input = File.OpenRead(Path.Combine(directory, "before-thinning.world.json"))) world.Load(input);
            var parcel = world.Logistics.Compartments.Single();
            world.QueueCompartmentOrder(parcel.Tiles[0], continuous ? CompartmentWork.PlanContinuousCover : CompartmentWork.PlanRotation, 25);
            world.ExecutePendingCommands();
            var predicted = new HashSet<ulong>();
            foreach (int tile in parcel.Tiles) predicted.UnionWith(world.Logistics.PreviewThinning(tile, 25).Marks);
            world.QueueCompartmentOrder(parcel.Tiles[0], CompartmentWork.ApplyTreatment);
            world.ExecutePendingCommands();
            var actual = world.Logistics.Sites.Where(site => site.CompartmentNumber == parcel.Number)
                .SelectMany(site => site.MarkedTrees).ToHashSet();
            if (!predicted.SetEquals(actual)) throw new InvalidDataException("Preview and work order differ.");
            int rows = world.Map.Settings.TileRows;
            int x0 = parcel.Tiles.Min(t => t / rows), y0 = parcel.Tiles.Min(t => t % rows);
            int width = parcel.Tiles.Max(t => t / rows) - x0 + 1, height = parcel.Tiles.Max(t => t % rows) - y0 + 1;
            double scale = Math.Min(454d / width, 320d / height);
            int offset = continuous ? 522 : 22;
            Label(offset, 76, 19, continuous ? "Örökerdő · szálankénti kivétel" : "Vágásos · gyérítés");
            foreach (int tile in parcel.Tiles) {
                double x = offset + (tile / rows - x0) * scale, y = 95 + (tile % rows - y0) * scale;
                image.Add(new XElement(svg + "rect", new XAttribute("x", x), new XAttribute("y", y),
                    new XAttribute("width", scale), new XAttribute("height", scale), new XAttribute("fill", "#e2e3c9"), new XAttribute("stroke", "#bec5a7")));
                if (!world.Forest.IndividualTrees.TryGet(tile, out var patch)) continue;
                foreach (var tree in patch.Trees.Take(patch.Count)) {
                    bool cut = actual.Contains(tree.Id);
                    image.Add(new XElement(svg + "circle", new XAttribute("cx", x + tree.U * scale), new XAttribute("cy", y + tree.V * scale),
                        new XAttribute("r", Math.Clamp(1 + tree.At(world.Forest.ForestYear).Diameter * 9, 1.5, 6)),
                        new XAttribute("fill", cut ? "none" : "#50704a"), new XAttribute("stroke", cut ? "#a54618" : "#375638")));
                }
            }
            string tally = $"{actual.Count} kijelölt törzs · {world.LastForestryArea.TimberVolume:F2} m³";
            Label(offset, 444, 17, tally);
            Console.WriteLine(tally);
        }
        Label(22, 477, 15, "Azonos induló állomány és 25% körlapkeret. Tömör zöld pont: meghagyás. Rozsdaszínű gyűrű: kivétel.");
        image.Save(output);
    }
}
