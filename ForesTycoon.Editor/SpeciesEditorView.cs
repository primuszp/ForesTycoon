using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon.Editor;

internal sealed class SpeciesEditorView(EditorPageContext context, TreeShapeEditorView appearance)
{
    private EditorSceneCommands scene => context.Scene;
    private bool Try(Action action) => context.Try(action);
    private string message { set => context.SetMessage(value); }
    private ref int selectedSpecies => ref context.Ui.Species.Selected;
    private ref int speciesTab => ref context.Ui.Species.Tab;
    internal void Draw(GameWorld world)
    {
        EditorStyle.ListDetail("species-list", "species-form", ImGui.GetFontSize() * 15.5f, () =>
        {
            EditorStyle.Section("Fafajok");
            selectedSpecies = Math.Clamp(selectedSpecies, 0, scene.World.Species.Count - 1);
            for (int i = 0; i < scene.World.Species.Count; i++)
                if (ColourSwatch(scene.World.Species[i].Name, SpeciesColour(scene.World.Species[i].Id), i == selectedSpecies, "sp" + i)) selectedSpecies = i;
            ImGui.Spacing();
            if (ImGui.Button("Minden alapérték", new Vec2(-1, 0)))
            {
                var builtin = GameWorld.DefaultScenario().Species.Find(x => x.Id == scene.World.Species[selectedSpecies].Id);
                if (builtin != null) { scene.RestoreSpecies(scene.World.Species[selectedSpecies]); message = builtin.Name + ": a beépített értékek."; }
            }
            ImGui.TextWrapped("Új fafajhoz famodell is kell; ezek a meglévő fajok paraméterei.");
        }, () =>
        {

            var sp = scene.World.Species[selectedSpecies];
            EditorStyle.Title(sp.Name);
            int count = 0, tiles = world.TileGrid.Columns * world.TileGrid.Rows;
            for (int t = 0; t < tiles; t++) if (world.TileSpecies(t).ToString() == sp.Id) count++;
            EditorStyle.Text(HudTheme.Muted, $"A tesztvilágban {count} csempén áll ({100.0 * count / Math.Max(1, tiles):0}%) · azonosító: {sp.Id}");
            ImGui.Spacing();
            EditorStyle.Tabs("species-tab", new[] { "Élettan és gazdaság", "Megjelenés", "Színek és kéreg" }, ref speciesTab);
            if (EditorStyle.QuietButton("A fül alapértékei", "Csak ennek a fülnek az adatait állítja vissza a beépített fafajra."))
            {
                context.Try(() => { scene.RestoreSpecies(sp, (SpeciesPart)speciesTab); message = scene.World.Species[selectedSpecies].Name + ": a fül beépített értékei."; });
                sp = scene.World.Species[selectedSpecies];
            }
            if (speciesTab == 1) { appearance.DrawShape(world, sp); return; }
            if (speciesTab == 2) { appearance.DrawColours(world, sp); return; }
            EditorStyle.Section("Leírás");
            bool changed = ParameterTable("species-text", Row =>
            {
                Row("Név", "Megjelenik a játékban és a listákban.", () => { string n = sp.Name; if (ImGui.InputText("##name", ref n, 80) && n.Trim().Length > 0) scene.Edit(sp, edited => edited.Name = n.Trim()); });
                Row("Leírás", "A játék fafajleírása (súgó és erdőnézet).", () => { string d = sp.Description ?? ""; if (ImGui.InputTextMultiline("##description", ref d, 600, new Vec2(-1, ImGui.GetTextLineHeight() * 3.4f))) scene.Edit(sp, edited => edited.Description = d.Trim()); });
            });
            EditorStyle.Section("Gazdaság");
            changed |= ParameterTable("species-economy", Row =>
            {
                Row("Faanyagár (eFt/m³)", "Gazdaság: ennyit ér a kitermelt fa a malomban (a piaci árszorzóval).", () => Number("##price", () => sp.TimberPrice, v => scene.Edit(sp, edited => edited.TimberPrice = v), 1, "%.1f", 0, 10000));
                Row("Fasűrűség", "Kinyerhető faanyag a fatömegből (lucfenyőhöz viszonyítva).", () => Number("##density", () => sp.WoodDensity, v => scene.Edit(sp, edited => edited.WoodDensity = v), .05, "%.2f", .01, 5));
            });
            EditorStyle.Section("Növekedés");
            changed |= ParameterTable("species-growth", Row =>
            {
                Row("Legnagyobb fatömeg", "Ennyi fatömeget érhet el egy teljes állomány (relatív egység).", () => Number("##biomass", () => sp.MaximumBiomass, v => scene.Edit(sp, edited => edited.MaximumBiomass = v), .05, "%.2f", .01, 10));
                Row("Érett kor (év)", "Ekkortól termel magot és ad kitermelhető fát.", () => Number("##mature", () => sp.MatureAgeYears, v => scene.Edit(sp, edited => edited.MatureAgeYears = v), 1, "%.0f", 1, 1999));
                Row("Legnagyobb kor (év)", "Elöregedés és elhalás.", () => Number("##maxage", () => sp.MaximumAgeYears, v => scene.Edit(sp, edited => edited.MaximumAgeYears = v), 5, "%.0f", 2, 2000));
                Row("Éves növekedési ráta", "Jelenleg semmi sem olvassa. A növekedést a „Fák növekedése” szabály számolja.", () => Number("##growth", () => sp.AnnualGrowthRate, v => scene.Edit(sp, edited => edited.AnnualGrowthRate = v), .005, "%.3f", .001, 1));
            });
            GrowthCurve(world, sp);
            EditorStyle.Section("Termőhely");
            changed |= ParameterTable("species-site", Row =>
            {
                Row("Kedvelt nedvesség (0–1)", "Termőhelyi alkalmasság: a talaj nedvessége szerint.", () => Unit("##pm", () => sp.PreferredMoisture, v => scene.Edit(sp, edited => edited.PreferredMoisture = v)));
                Row("Nedvességtűrés (0–1)", "Mennyire tér el a kedvelttől, amit még elvisel.", () => Unit("##mt", () => sp.MoistureTolerance, v => scene.Edit(sp, edited => edited.MoistureTolerance = Math.Max(.01, v))));
                Row("Kedvelt magasság (0–1)", "Termőhelyi alkalmasság: síkság vagy hegyvidék.", () => Unit("##pe", () => sp.PreferredElevation, v => scene.Edit(sp, edited => edited.PreferredElevation = v)));
                Row("Magasságtűrés (0–1)", "Mennyire tér el a kedvelttől, amit még elvisel.", () => Unit("##et", () => sp.ElevationTolerance, v => scene.Edit(sp, edited => edited.ElevationTolerance = Math.Max(.01, v))));
                Row("Árnyéktűrés (0–1)", "Fény- és koronatér-versengés: 0 fényigényes úttörő, 1 zárt lomb alatt is újul.", () => Unit("##shade", () => sp.ShadeTolerance, v => scene.Edit(sp, edited => edited.ShadeTolerance = v)));
                Row("Szárazságérzékenység", "A vízválasz kitevője: kisebb érték, jobb aszálytűrés.", () => Number("##dry", () => sp.DrySensitivity, v => scene.Edit(sp, edited => edited.DrySensitivity = v), .05, "%.2f", .01, 5));
            });
            EditorStyle.Section("Méret");
            changed |= ParameterTable("species-size", Row =>
            {
                Row("Érett magasság (m)", "A kifejlett fa jellemző magassága.", () => Number("##mh", () => sp.MatureHeight, v => scene.Edit(sp, edited => edited.MatureHeight = v), 1, "%.1f", .5, 100));
                Row("Legnagyobb magasság (m)", "Eddig nőhet; a növekedés itt áll meg.", () => Number("##xh", () => sp.MaxHeight, v => scene.Edit(sp, edited => edited.MaxHeight = v), 1, "%.1f", .5, 100));
                Row("Egyedszám csempénként", "Ennyi fa fér el egy teljes állományban.", () => EditorFields.Number("##cap", sp.Capacity, new(1, 64, null, TuningInputKind.Count, "%d", [], .1), v => scene.Edit(sp, edited => edited.Capacity = (int)v)));
            });
            if (changed)
            {
                scene.Edit(sp, edited => edited.MaxHeight = Math.Max(sp.MaxHeight, sp.MatureHeight)); scene.Edit(sp, edited => edited.MaximumAgeYears = Math.Max(sp.MaximumAgeYears, sp.MatureAgeYears + 1));
                message = sp.Name + " módosítva.";
            }
            ImGui.Spacing();
            ImGui.TextWrapped("A fafajok paraméterei a futó világra is hatnak: a fák ezután ezekkel nőnek. A kezdő erdő kiosztása új világnál változik.");
            // Rule-book rules read the same data as fields of the tree.
            TypeUsersFooter(context, "species.", "forest.species", "tree.maximumAge", "tree.relativeAge", "tree.relativeHeight", "tree.shadeTolerance",
                "tree.radialRate", "tree.heightRate", "tree.crownRatio", "tree.crownSpread");
        });
    }

    /// <summary>The starting stand's biomass by age, by the game's own rule, from the numbers being edited.</summary>
    private void GrowthCurve(GameWorld world, SpeciesDefinition sp)
    {
        const int steps = 60;
        Span<float> values = stackalloc float[steps + 1];
        float top = .001f;
        for (int i = 0; i <= steps; i++)
            top = Math.Max(top, values[i] = (float)world.Forest.Gameplay.Evaluate("forest.initialBiomass", sp.MaximumBiomass, sp.MaximumAgeYears * i / steps, sp.MatureAgeYears, 1));
        ImGui.Spacing();
        ImGui.TextUnformatted("Kezdő fatömeg a kor szerint");
        float line = ImGui.GetTextLineHeight(), left = ImGui.GetFontSize() * 3, height = ImGui.GetFontSize() * 7;
        Vec2 at = ImGui.GetCursorScreenPos() + new Vec2(left, 4);
        float width = Math.Min(ImGui.GetContentRegionAvail().X - left - 20, 560);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRect(at, at + new Vec2(width, height), EditorStyle.U(EditorStyle.Hairline));
        Vec2 Point(double age, float value) => at + new Vec2((float)(age / sp.MaximumAgeYears) * width, height * (1 - value / (top * 1.05f)));
        for (int i = 1; i <= steps; i++)
            draw.AddLine(Point(sp.MaximumAgeYears * (i - 1) / steps, values[i - 1]), Point(sp.MaximumAgeYears * i / steps, values[i]), EditorStyle.Selection, 2);
        float mature = Point(Math.Min(sp.MatureAgeYears, sp.MaximumAgeYears), 0).X;
        draw.AddLine(new Vec2(mature, at.Y), new Vec2(mature, at.Y + height), EditorStyle.TextMuted, 1);
        draw.AddText(new Vec2(mature + 5, at.Y + height - line - 2), EditorStyle.TextMuted, $"érett kor: {sp.MatureAgeYears:0} év");
        draw.AddText(new Vec2(at.X - left, at.Y), EditorStyle.TextMuted, $"{top:0.##}");
        draw.AddText(new Vec2(at.X, at.Y + height + 2), EditorStyle.TextMuted, "0");
        string end = $"{sp.MaximumAgeYears:0} év";
        draw.AddText(new Vec2(at.X + width - ImGui.CalcTextSize(end).X, at.Y + height + 2), EditorStyle.TextMuted, end);
        ImGui.Dummy(new Vec2(left + width, height + line + 10));
        ImGui.PushTextWrapPos(0);
        EditorStyle.Text(HudTheme.Muted, "Egészséges kezdő állomány, a legnagyobb fatömegből és az érett korból. A játék közbeni növekedést a „Fák növekedése” szabály adja.");
        ImGui.PopTextWrapPos();
        if (context.OpenUser != null && ImGui.SmallButton("Fák növekedése ›")) context.OpenUser("rule:forest.growth");
    }

}
