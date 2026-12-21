using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon.Editor;

/// <summary>The biomes of the elevation zones and the ground materials they draw with.</summary>
internal sealed class BiomeEditorView(EditorPageContext context, MapEditorView map)
{
    private EditorSceneCommands scene => context.Scene;
    private ref int selectedBiome => ref context.Ui.Biomes.Selected;
    private ref int biomeTab => ref context.Ui.Biomes.Tab;
    private ref int selectedMaterial => ref context.Ui.Biomes.Material;
    internal void Show(int index = 0, int tab = 0) { selectedBiome = index; biomeTab = tab; context.Navigate(EditorPage.Biomes); }
    internal void Draw(GameWorld world)
    {
        EditorStyle.Tabs("biome-tab", new[] { "Biomok", "Felszínanyagok" }, ref biomeTab);
        if (biomeTab == 1) { GroundMaterialsTab(world); return; }
        EditorStyle.ListDetail("biome-list", "biome-form", ImGui.GetFontSize() * 15.5f, () =>
        {
            EditorStyle.Section("Biomok");
            selectedBiome = Math.Clamp(selectedBiome, 0, Math.Max(0, scene.World.Biomes.Count - 1));
            foreach (var zone in scene.World.ElevationZones)
            {
                EditorStyle.Text(HudTheme.Muted, zone.Name);
                for (int i = 0; i < scene.World.Biomes.Count; i++)
                    if (scene.World.Biomes[i].Zone == zone.Id && ColourSwatch(scene.World.Biomes[i].Name, Colour(scene.World.Biomes[i].Color), i == selectedBiome, "biome" + i)) selectedBiome = i;
                if (!scene.World.Biomes.Any(b => b.Zone == zone.Id)) EditorStyle.Text(HudTheme.Muted, "   (nincs biom)");
            }
            ImGui.Spacing();
            ImGui.BeginDisabled(scene.World.Biomes.Count >= 32);
            if (ImGui.Button("Új biom", new Vec2(-1, 0)))
            {
                var zone = scene.World.Biomes.Count > 0 ? scene.World.Biomes[selectedBiome].Zone : scene.World.ElevationZones[0].Id;
                scene.AddBiome(zone);
                selectedBiome = scene.World.Biomes.Count - 1;
            }
            ImGui.EndDisabled();
            ImGui.BeginDisabled(scene.World.Biomes.Count == 0);
            if (ImGui.Button("Törlés", new Vec2(-1, 0)))
            {
                resetAll = false;
                if (BiomeReaders().Count > 0) ImGui.OpenPopup(DeleteTitle);
                else DeleteSelected();
            }
            ImGui.EndDisabled();
            if (openDeleteForTest) { openDeleteForTest = false; ImGui.OpenPopup(DeleteTitle); }
            bool builtin = scene.World.Biomes.Count > 0 && EditorSceneCommands.HasBuiltIn(scene.World.Biomes[selectedBiome]);
            ImGui.BeginDisabled(!builtin);
            if (ImGui.Button("Alapértékek", new Vec2(-1, 0))) scene.RestoreBiome(scene.World.Biomes[selectedBiome]);
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Csak a kiválasztott beépített biomot állítja vissza. Saját biomnak nincs alapja.");
            if (ImGui.Button("Alapértelmezett biomok", new Vec2(-1, 0)))
            {
                resetAll = true;
                if (BiomeReaders().Count > 0) ImGui.OpenPopup(DeleteTitle);
                else ResetAll();
            }
            DeleteWarning();
        }, () =>
        {

            if (scene.World.Biomes.Count == 0) { EditorStyle.Text(HudTheme.Muted, "Nincs biom: minden csempe biom nélküli (tile.biome = -1)."); return; }
            var biome = scene.World.Biomes[selectedBiome];
            EditorStyle.Title(biome.Name);
            var counts = map.BiomeCounts(world); int tiles = world.TileGrid.Columns * world.TileGrid.Rows;
            EditorStyle.Text(HudTheme.Muted, $"A tesztvilágban {counts[selectedBiome]} csempe ({100.0 * counts[selectedBiome] / Math.Max(1, tiles):0}%) · szabályokban: tile.biome = {selectedBiome} · azonosító: {biome.Id}");
            EditorStyle.Section("Megjelenés");
            ParameterTable("biome-look", Row =>
            {
                Row("Név", "A térképen, a csempeadatoknál és a játékban.", () => { string n = biome.Name; if (ImGui.InputText("##name", ref n, 60) && n.Trim().Length > 0) scene.Edit(biome, edited => edited.Name = n.Trim()); });
                Row("Szín", "A Biom térképréteg színe.", () =>
                {
                    ColourField("##colour", biome.Color, hex => scene.Edit(biome, edited => edited.Color = hex));
                });
                Row("Leírás", "Jegyzet a pálya készítőjének; a játékban nem jelenik meg.", () =>
                {
                    string d = biome.Description ?? "";
                    if (ImGui.InputTextMultiline("##description", ref d, 400, new Vec2(-1, ImGui.GetTextLineHeight() * 3.4f))) scene.Edit(biome, edited => edited.Description = d.Trim());
                });
            });
            EditorStyle.Section("Előfordulás");
            int zoneTiles = Enumerable.Range(0, scene.World.Biomes.Count).Where(i => scene.World.Biomes[i].Zone == biome.Zone).Sum(i => counts[i]);
            ParameterTable("biome-place", Row =>
            {
                Row("Magassági öv", "Ebben az övben fordul elő. Az övek határa a Térkép · Magassági övek rétegen állítható.", () =>
                {
                    int zone = Math.Max(0, scene.World.ElevationZones.FindIndex(z => z.Id == biome.Zone));
                    if (ImGui.Combo("##zone", ref zone, scene.World.ElevationZones.Select(z => z.Name).ToArray(), scene.World.ElevationZones.Count)) scene.SetBiomeZone(biome, scene.World.ElevationZones[zone].Id);
                });
                Row("Részarány", $"Most az öv {100.0 * counts[selectedBiome] / Math.Max(1, zoneTiles):0}%-a, a pálya {100.0 * counts[selectedBiome] / Math.Max(1, tiles):0}%-a. Ha az övben több biom van, ekkora súllyal osztoznak rajta, kb. 16 csempés foltokban.", () =>
                    Number("##share", () => biome.Share, v => scene.Edit(biome, edited => edited.Share = v), .1, "%.2f", .01, 1000));
            });
            EditorStyle.Section("Felszín");
            ParameterTable("biome-ground", Row =>
            {
                string[] names = scene.World.GroundMaterials.Select(m => m.Name).ToArray();
                void Ground(string label, string help, Func<string> get, Action<string> set) => Row(label, help, () =>
                {
                    int i = Math.Max(0, scene.World.GroundMaterials.FindIndex(m => m.Id == get()));
                    if (ImGui.Combo("##" + label, ref i, names, names.Length)) set(scene.World.GroundMaterials[i].Id);
                });
                Ground("Száraz felszín", "Ez borítja a biom csempéit, ahol a talaj száraz vagy átlagos.", () => biome.DryGround, v => scene.SetBiomeGround(biome, BiomeGroundKind.Dry, v));
                Ground("Nedves felszín", "A nedves csempék (patak, mélyedés, tópart) felé erre vált át, fokozatosan.", () => biome.WetGround, v => scene.SetBiomeGround(biome, BiomeGroundKind.Wet, v));
                Ground("Meredek felszín", "A lejtős csempéken ez keveredik be: enyhe lejtőn kicsit, meredeken teljesen.", () => biome.SteepGround, v => scene.SetBiomeGround(biome, BiomeGroundKind.Steep, v));
            });
            ImGui.Spacing();
            ImGui.PushTextWrapPos(0);
            EditorStyle.Text(HudTheme.Muted, "A biom a csempe övéből adódik, ezért terepszerkesztéskor vele együtt változik; tárolni nem kell. "
                + "A szabályok a tile.zone, tile.biome és tile.slope mezőkből olvassák; a térképen a Biom réteg mutatja.");
            ImGui.PopTextWrapPos();
            TypeUsersFooter(context, "tile.biome", "tile.zone");
        });
    }

    private bool openDeleteForTest;
    internal void OpenDeleteForTest() => openDeleteForTest = true;
    private bool resetAll;
    private void ResetAll() { scene.ResetBiomes(); selectedBiome = 0; }
    private const string DeleteTitle = "Biomok sorszáma változik";
    private IReadOnlyList<ForesTycoon.Editor.Core.RuleUser> BiomeReaders() => context.TypeUsers?.Invoke(new[] { "tile.biome" }) ?? Array.Empty<ForesTycoon.Editor.Core.RuleUser>();
    private void DeleteSelected() { scene.DeleteBiome(scene.World.Biomes[selectedBiome]); selectedBiome = 0; }

    /// <summary>Rules know a biome by its number, so a deletion renumbers what they compare with.</summary>
    private void DeleteWarning()
    {
        if (!ImGui.BeginPopupModal(DeleteTitle, ImGuiWindowFlags.AlwaysAutoResize)) return;
        if (selectedBiome >= scene.World.Biomes.Count || BiomeReaders().Count == 0) { ImGui.CloseCurrentPopup(); ImGui.EndPopup(); return; }
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 28);
        string name = scene.World.Biomes[selectedBiome].Name;
        ImGui.TextUnformatted("Ezek a szabályok a biom sorszámát olvassák (tile.biome). " + (resetAll
            ? "Az alapértelmezett biomok a teljes listát lecserélik, a sorszámok mást jelenthetnek"
            : $"Most {RuleSentence.Article(name)} „{name}” sorszáma {selectedBiome}; törlés után a nagyobb sorszámok eggyel csökkennek") + ", ezért nézd át a szabályokat:");
        foreach (var user in BiomeReaders()) ImGui.TextUnformatted("  " + RuleCatalogPresentation.UserLabel(user));
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        if (ImGui.Button(resetAll ? "Lecserélés" : "Törlés")) { if (resetAll) ResetAll(); else DeleteSelected(); ImGui.CloseCurrentPopup(); }
        ImGui.SameLine();
        if (ImGui.Button("Mégse")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private static readonly string[] PatternNames = { "Fű", "Talaj, avar", "Homok", "Szikla", "Moha", "Kőtörmelék", "Hó" };
    /// <summary>The ground materials the biomes draw with: colour and detail pattern; a material a biome uses cannot be deleted.</summary>
    private void GroundMaterialsTab(GameWorld world)
    {
        var materials = scene.World.GroundMaterials;
        EditorStyle.ListDetail("material-list", "material-form", ImGui.GetFontSize() * 15.5f, () =>
        {
            EditorStyle.Section("Felszínanyagok");
            selectedMaterial = Math.Clamp(selectedMaterial, 0, materials.Count - 1);
            for (int i = 0; i < materials.Count; i++)
                if (ColourSwatch(materials[i].Name, Colour(materials[i].Color), i == selectedMaterial, "material" + i)) selectedMaterial = i;
            ImGui.Spacing();
            ImGui.BeginDisabled(materials.Count >= WorldScenario.MaximumGroundMaterials);
            if (ImGui.Button("Új felszínanyag", new Vec2(-1, 0)))
            {
                scene.AddMaterial(materials[selectedMaterial]);
                selectedMaterial = materials.Count - 1;
            }
            ImGui.EndDisabled();
            var material = materials[selectedMaterial];
            var users = scene.World.Biomes.Where(b => b.DryGround == material.Id || b.WetGround == material.Id || b.SteepGround == material.Id).Select(b => b.Name).ToList();
            ImGui.BeginDisabled(users.Count > 0 || materials.Count == 1);
            if (ImGui.Button("Törlés", new Vec2(-1, 0))) { scene.DeleteMaterial(material); selectedMaterial = 0; }
            ImGui.EndDisabled();
            if (users.Count > 0) ImGui.TextWrapped("Biom használja, ezért nem törölhető.");
            if (ImGui.Button("Alapértelmezett anyagok", new Vec2(-1, 0)))
            {
                if (context.Try(scene.ResetMaterials)) selectedMaterial = 0;
            }
        }, () =>
        {

            materials = scene.World.GroundMaterials; var material = materials[selectedMaterial];
            var users = scene.World.Biomes.Where(b => b.DryGround == material.Id || b.WetGround == material.Id || b.SteepGround == material.Id).Select(b => b.Name).ToList();
            EditorStyle.Title(material.Name);
            EditorStyle.Text(HudTheme.Muted, users.Count == 0 ? $"Nem használja biom · azonosító: {material.Id}" : $"Használja: {string.Join(", ", users)} · azonosító: {material.Id}");
            ParameterTable("material-fields", Row =>
            {
                Row("Név", "A biomok felszínválasztójában.", () => { string n = material.Name; if (ImGui.InputText("##name", ref n, 60) && n.Trim().Length > 0) scene.Edit(material, edited => edited.Name = n.Trim()); });
                Row("Szín", "A talaj alapszíne; a játék a szomszédos csempék színével keveri, és nagy foltokban kissé világosítja, sötétíti.", () =>
                {
                    ColourField("##colour", material.Color, hex => scene.Edit(material, edited => edited.Color = hex));
                });
                Row("Minta", "A felszín apró részletei a játékban: fűszálak, homokfodrok, sziklarepedések, kavicsok…", () =>
                {
                    int p = Math.Max(0, Array.IndexOf(GroundMaterialDefinition.Patterns, material.Pattern));
                    if (ImGui.Combo("##pattern", ref p, PatternNames, PatternNames.Length)) scene.Edit(material, edited => edited.Pattern = GroundMaterialDefinition.Patterns[p]);
                });
            });
            ImGui.Spacing();
            // A strip of the material next to the biomes' other grounds, as the map draws them.
            var draw = ImGui.GetWindowDrawList(); Vec2 at = ImGui.GetCursorScreenPos(); float size = ImGui.GetFontSize() * 3;
            draw.AddRectFilled(at, at + new Vec2(size * 4, size), EditorStyle.U(Colour(material.Color)), 4);
            draw.AddRect(at, at + new Vec2(size * 4, size), EditorStyle.U(EditorStyle.Hairline), 4);
            ImGui.Dummy(new Vec2(size * 4, size + 4));
            ImGui.PushTextWrapPos(0);
            EditorStyle.Text(HudTheme.Muted, "A játék ezt a színt és mintát rajzolja azokon a csempéken, ahol egy biom ezt az anyagot használja; a Térkép · Felszín réteg mutatja, hol.");
            ImGui.PopTextWrapPos();
        });
    }

}
