using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon.Editor;

internal sealed class SoilEditorView(EditorPageContext context)
{
    private EditorSceneCommands scene => context.Scene;
    private void ApplyScenario(GameWorld world, string text) => context.ApplyScenario(world, text);
    private string message { set => context.SetMessage(value); }
    private ref int selectedSoilType => ref context.Ui.Soils.Selected;
    private ref bool scrollToSoilProfile => ref context.Ui.Soils.ScrollToProfile;
    internal void Draw(GameWorld world)
    {
        EditorStyle.ListDetail("types-list", "type-form", ImGui.GetFontSize() * 15.5f, () =>
        {
            EditorStyle.Section("Talajtípusok");
            selectedSoilType = Math.Clamp(selectedSoilType, 0, scene.World.SoilTypes.Count - 1);
            for (int i = 0; i < scene.World.SoilTypes.Count; i++)
                if (SoilSwatch(scene.World.SoilTypes[i], i == selectedSoilType, "type" + i)) selectedSoilType = i;
            ImGui.Spacing();
            ImGui.BeginDisabled(scene.World.SoilTypes.Count >= WorldScenario.MaximumSoilTypes);
            if (ImGui.Button("Új talajtípus", new Vec2(-1, 0)))
            {
                scene.CopySoil(scene.World.SoilTypes[selectedSoilType]); selectedSoilType = scene.World.SoilTypes.Count - 1;
                message = "Új talajtípus. Festéssel kerül a térképre.";
            }
            ImGui.EndDisabled();
            var type = scene.World.SoilTypes[selectedSoilType];
            bool used = scene.World.SoilPaint.ContainsValue(type.Id) || (scene.World.InitialState != null &&
                Enumerable.Range(0, world.Map.Tiles.Count).Any(t => world.Soils.Profile(t).Id == type.Id));
            ImGui.BeginDisabled(scene.World.SoilTypes.Count == 1 || used);
            if (ImGui.Button("Törlés", new Vec2(-1, 0))) { scene.DeleteSoil(type, used); selectedSoilType = 0; ApplyScenario(world, "Talajtípus törölve."); }
            ImGui.EndDisabled();
            if (used) ImGui.TextWrapped("Használatban van a térképen, ezért nem törölhető.");
            type = scene.World.SoilTypes[selectedSoilType];
            ImGui.BeginDisabled(!EditorSceneCommands.HasBuiltIn(type));
            if (ImGui.Button("Alapértékek", new Vec2(-1, 0))) { scene.RestoreSoil(type); ApplyScenario(world, scene.World.SoilTypes[selectedSoilType].Name + ": a beépített értékek."); }
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("A kiválasztott beépített talajtípus minden adatát visszaállítja. Saját típusnak nincs alapja.");
        }, () =>
        {

            var type = scene.World.SoilTypes[selectedSoilType];
            EditorStyle.Title(type.Name);
            int count = 0, tiles = world.TileGrid.Columns * world.TileGrid.Rows;
            for (int t = 0; t < tiles; t++) if (world.SoilIndex(t) == selectedSoilType) count++;
            EditorStyle.Text(HudTheme.Muted, $"A tesztvilágban {count} csempe ({100.0 * count / Math.Max(1, tiles):0}%) · azonosító: {type.Id}");
            EditorStyle.Section("Megjelenés");
            bool changed = ParameterTable("soil-look", Row =>
            {
                Row("Név", "Megjelenik a térképen és a játékban.", () => { string n = type.Name; if (ImGui.InputText("##name", ref n, 80) && n.Trim().Length > 0) scene.Edit(type, edited => edited.Name = n.Trim()); });
                Row("Szín", "A térkép színe.", () => ColourField("##colour", type.Color, hex => scene.Edit(type, edited => edited.Color = hex)));
            });
            EditorStyle.Section("Termőhely és teherbírás");
            changed |= ParameterTable("soil-site", Row =>
            {
                Row("Teherbírás (0–1)", "Földút és közelítőnyom járhatósága átázva: talaj.teherbírás a járhatósági szabályban.", () => Unit("##bearing", () => type.BearingCapacity, v => scene.Edit(type, edited => edited.BearingCapacity = v)));
                Row("Termékenység (0–1)", "Termőhelyi alkalmasság: a fák növekedése és egészsége.", () => Unit("##fertility", () => type.Fertility, v => scene.Edit(type, edited => edited.Fertility = v)));
            });
            EditorStyle.Section("Víz");
            WaterBar(type);
            changed |= ParameterTable("soil-water", Row =>
            {
                void Level(string label, string help, SoilWaterLevel level, Func<double> get, double step) =>
                    Row(label, help, () => Number("##" + level, get, v => scene.SetSoilWater(type, level, v), step, "%.0f"));
                Level("Hervadáspont (mm)", "Ez alatt a fák nem jutnak vízhez: aszály.", SoilWaterLevel.WiltingPoint, () => type.WiltingPoint, 1);
                Level("Szabadföldi vízkapacitás (mm)", "E fölött a víz elszivárog a mélybe.", SoilWaterLevel.FieldCapacity, () => type.FieldCapacity, 5);
                Level("Telítettség (mm)", "A talaj teljes víztartása; e fölött pangó víz.", SoilWaterLevel.Saturation, () => type.Saturation, 5);
                Row("Beszivárgás (mm/óra)", "Milyen gyorsan nyeli el a csapadékot; a többi lefolyik.", () => Number("##inf", () => type.InfiltrationPerHour, v => scene.Edit(type, edited => edited.InfiltrationPerHour = v), 1, "%.1f"));
                Row("Drénezés (mm/óra)", "Milyen gyorsan szivárog a többletvíz a mélybe.", () => Number("##dr", () => type.DrainagePerHour, v => scene.Edit(type, edited => edited.DrainagePerHour = v), .1, "%.2f"));
            });
            EditorStyle.Section("Generálás");
            changed |= ParameterTable("soil-generation", Row =>
            {
                Row("Nedvesség (0–1)", "Hová teszi a generátor: nedvesebb vagy szárazabb helyekre.", () => Unit("##pm", () => type.PreferredMoisture, v => scene.Edit(type, edited => edited.PreferredMoisture = v)));
                Row("Textúra (0–1)", "Durva (homok) vagy finom (agyag) foltokba kerül.", () => Unit("##pt", () => type.PreferredTexture, v => scene.Edit(type, edited => edited.PreferredTexture = v)));
            });
            string problem = EditorSceneCommands.SoilProblem(type);
            if (problem != null) EditorStyle.Text(HudTheme.Bad, problem + " Addig a tesztvilág nem épül újra.");
            else if (changed) ApplyScenario(world, $"{type.Name} módosítva.");
            DrawProfile(type);
            ImGui.Spacing();
            ImGui.PushTextWrapPos(0);
            EditorStyle.Text(HudTheme.Muted, "A típusok új világ létrehozásakor kerülnek a játékba; a futó játék világa a régi talajjal fut tovább. A szerkesztőben a tesztvilág minden módosításkor újraépül.");
            if (scene.World.InitialState != null) EditorStyle.Text(HudTheme.Muted, "A meglévő talajfoltok a helyükön maradnak; kisebb telítettségnél a többletvíz a felszínre kerül.");
            ImGui.PopTextWrapPos();
            // Rule-book rules read the same data as fields of the tile.
            TypeUsersFooter(context, "soil.", "tile.fieldCapacity", "tile.wiltingPoint", "tile.saturation", "tile.infiltration", "tile.drainage", "tile.bearingCapacity");
        });
    }

    /// <summary>The three water levels on one scale: what the trees cannot reach, what they can, and what drains away.</summary>
    private static void WaterBar(SoilTypeDefinition type)
    {
        if (!(type.WiltingPoint >= 0 && type.WiltingPoint < type.FieldCapacity && type.FieldCapacity < type.Saturation)) return;   // SoilProblem names the fault
        double full = Math.Max(1, type.Saturation), wilting = Math.Clamp(type.WiltingPoint, 0, full), field = Math.Clamp(type.FieldCapacity, wilting, full);
        Vec4 dry = new(.55f, .42f, .28f, 1), usable = new(.30f, .56f, .88f, 1), excess = new(.20f, .32f, .62f, 1);
        var draw = ImGui.GetWindowDrawList();
        Vec2 at = ImGui.GetCursorScreenPos(); float width = Math.Min(ImGui.GetContentRegionAvail().X, 620), height = ImGui.GetFrameHeight();
        float X(double mm) => at.X + (float)(mm / full) * width;
        void Part(double from, double to, Vec4 colour) => draw.AddRectFilled(new Vec2(X(from), at.Y), new Vec2(X(to), at.Y + height), EditorStyle.U(colour));
        Part(0, wilting, dry); Part(wilting, field, usable); Part(field, full, excess);
        foreach (double mark in new[] { wilting, field }) draw.AddLine(new Vec2(X(mark), at.Y - 3), new Vec2(X(mark), at.Y + height + 3), EditorStyle.U(1, 1, 1, .9f), 2);
        ImGui.Dummy(new Vec2(width, height + 4));
        Legend(new[] { (dry, $"nem felvehető: 0–{wilting:0} mm"), (usable, $"a fáké: {wilting:0}–{field:0} mm"), (excess, $"elszivárog: {field:0}–{full:0} mm") });
    }

    /// <summary>
    /// The soil's horizons from the surface down, as the diorama's sides show them: a drawn column next to the editable list.
    /// The built-in profile is shown until the first edit, which copies it into the soil.
    /// </summary>
    internal void DrawProfile(SoilTypeDefinition type)
    {
        EditorStyle.Section("Rétegrend · a dioráma oldala");
        if (scrollToSoilProfile) { scrollToSoilProfile = false; ImGui.SetScrollHereY(0.1f); }
        var shown = type.Profile();
        bool builtin = type.Horizons is not { Count: > 0 };

        // The column: true thicknesses times the diorama scale, bedrock below, a depth scale on the left.
        float columnWidth = ImGui.GetFontSize() * 5, height = ImGui.GetFontSize() * 16;
        double total = shown.Sum(h => h.Depth);
        float perMetre = height / (float)Math.Max(.5, total * 1.15);
        Vec2 at = ImGui.GetCursorScreenPos() + new Vec2(ImGui.GetFontSize() * 2.4f, 4);
        var draw = ImGui.GetWindowDrawList();
        float y = at.Y;
        foreach (var h in shown)
        {
            float next = y + (float)h.Depth * perMetre;
            draw.AddRectFilled(new Vec2(at.X, y), new Vec2(at.X + columnWidth, next), EditorStyle.U(Colour(h.Color)));
            y = next;
        }
        draw.AddRectFilled(new Vec2(at.X, y), new Vec2(at.X + columnWidth, at.Y + height), EditorStyle.U(Colour(SoilHorizon.Bedrock)));
        draw.AddRect(at, at + new Vec2(columnWidth, height), EditorStyle.U(EditorStyle.Hairline));
        for (double m = 0; m <= total * 1.15; m += .5)
        {
            float ty = at.Y + (float)m * perMetre;
            draw.AddLine(new Vec2(at.X - 5, ty), new Vec2(at.X, ty), EditorStyle.TextMuted);
            draw.AddText(new Vec2(at.X - ImGui.GetFontSize() * 2.3f, ty - ImGui.GetFontSize() / 2), EditorStyle.TextMuted, $"{m:0.#} m");
        }
        Vec2 start = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new Vec2(at.X + columnWidth + 16, start.Y));
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
        EditorStyle.Text(HudTheme.Muted, builtin ? "A talaj beépített szelvénye; az első módosítás a talajtípushoz másolja." : "Saját szelvény. A sorrend felülről lefelé.");
        ImGui.PopTextWrapPos();
        int remove = -1, up = -1;
        for (int i = 0; i < shown.Count; i++)
        {
            var h = shown[i];
            ImGui.PushID("horizon" + i);
            ColourField("##colour", h.Color, hex => scene.SetHorizonColour(type, i, hex));
            ImGui.SameLine();
            string name = h.Name; ImGui.SetNextItemWidth(ImGui.GetFontSize() * 11);
            if (ImGui.InputText("##name", ref name, 40) && name.Trim().Length > 0) scene.SetHorizonName(type, i, name);
            ImGui.SameLine();
            float depth = (float)h.Depth; ImGui.SetNextItemWidth(ImGui.GetFontSize() * 6);
            if (ImGui.DragFloat("##depth", ref depth, .01f, .01f, 5, "%.2f m")) scene.SetHorizonDepth(type, i, depth);
            ImGui.SameLine();
            ImGui.BeginDisabled(i == 0); if (EditorStyle.QuietButton("Fel")) up = i; ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Egy szinttel feljebb.");
            ImGui.SameLine();
            ImGui.BeginDisabled(shown.Count == 1); if (EditorStyle.QuietButton("Törlés")) remove = i; ImGui.EndDisabled();
            ImGui.PopID();
        }
        if (up > 0) scene.MoveHorizonUp(type, up);
        if (remove >= 0) scene.DeleteHorizon(type, remove);
        ImGui.BeginDisabled(shown.Count >= 8);
        if (ImGui.Button("Új szint alulra")) scene.AddHorizon(type);
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(builtin);
        if (ImGui.Button("Beépített szelvény")) scene.ResetHorizons(type);
        ImGui.EndDisabled();
        float scale = (float)scene.World.ProfileScale; ImGui.SetNextItemWidth(ImGui.GetFontSize() * 10);
        if (ImGui.SliderFloat("Nagyítás a dioráma oldalán", ref scale, 1, 30, "%.0f×")) scene.EditWorld(scene => scene.ProfileScale = Math.Round(scale));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("A vékony szintek a valóságos vastagságuknál ennyiszer mélyebbre rajzolódnak, hogy a terepasztal oldalán látszódjanak. Minden talajra közös.");
        ImGui.EndGroup();
        ImGui.SetCursorScreenPos(new Vec2(start.X, Math.Max(ImGui.GetCursorScreenPos().Y, at.Y + height + 8)));
        ImGui.Dummy(new Vec2(1, 1));
    }

}
