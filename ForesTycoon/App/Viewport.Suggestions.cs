using System;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using OpenTK.Mathematics;
using ForesTycoon.Rules;

namespace ForesTycoon;

/// <summary>The forester's compartment proposals: listed in the compartment tool, outlined on the field, accepted one by one or all at once.</summary>
sealed partial class Viewport
{
    private List<CompartmentSuggestion> suggestions;
    private ForestBoundary.Span[][] suggestionEdges;
    private int suggestionMinTiles = CompartmentSuggester.DefaultMinTiles, hoveredSuggestion = -1, suggestionCompartments = -1;

    private void BuildSuggestions()
    {
        suggestions = CompartmentSuggester.Suggest(world, suggestionMinTiles);
        // The same straight convex outline a recorded compartment gets: no rounded, inset tile staircase.
        suggestionEdges = suggestions.Select(s => CompartmentSelection.Edges(s.Corners, s.Tiles, world)).ToArray();
        suggestionCompartments = world.Logistics.Compartments.Count;
    }

    private void DrawSuggestionTools()
    {
        ImGui.SeparatorText("Részletjavaslat termőhely alapján");
        ImGui.SetNextItemWidth(120);
        if (ImGui.SliderInt("Legkisebb részlet (csempe)", ref suggestionMinTiles, 3, 30) && suggestions != null) BuildSuggestions();
        if (ImGui.SmallButton(suggestions == null ? "Javaslatok készítése" : "Újratervezés")) BuildSuggestions();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A még nem kijelölt erdőt talaj (termékenység, nedvesség), fő fafaj és korosztály szerint részletekre bontja. Te döntöd el, melyiket veszed fel.");
        if (suggestions == null) return;
        ImGui.SameLine();
        if (ImGui.SmallButton("Elvetés")) { suggestions = null; suggestionEdges = null; return; }
        // A new compartment changes what is left to propose.
        if (suggestionCompartments != world.Logistics.Compartments.Count) BuildSuggestions();
        if (suggestions.Count == 0) { ImGui.TextDisabled("Nincs több javasolható terület."); return; }
        if (ImGui.SmallButton($"Mind a {suggestions.Count} felvétele"))
            foreach (var s in suggestions) world.QueueCompartment(s.Corners);
        hoveredSuggestion = -1;
        if (ImGui.BeginChild("suggestions", new System.Numerics.Vector2(0, Math.Min(220, suggestions.Count * 46 + 8)))) {
            for (int i = 0; i < suggestions.Count; i++) {
                var s = suggestions[i];
                ImGui.PushID(i);
                double ha = s.Tiles.Length * world.TileArea / 10000;
                var linkColour = s.Link == CompartmentLink.Connected ? HudTheme.Good : s.Link == CompartmentLink.TooFar ? HudTheme.AmberAccent : HudTheme.Bad;
                ImGui.TextUnformatted($"{i + 1}. {s.StandText} · {ha:0.##} ha");
                if (ImGui.IsItemHovered()) hoveredSuggestion = i;
                ImGui.TextDisabled(s.SiteText); ImGui.SameLine();
                ImGui.TextColored(linkColour, s.Link switch {
                    CompartmentLink.Connected => "bekötve", CompartmentLink.TooFar => "messze az erdészettől", _ => "nincs út mellett" });
                ImGui.SameLine();
                if (ImGui.SmallButton("Felvétel")) world.QueueCompartment(s.Corners);
                if (ImGui.IsItemHovered()) hoveredSuggestion = i;
                ImGui.SameLine();
                if (ImGui.SmallButton("Mutasd")) FocusSuggestion(i);
                ImGui.PopID();
            }
        }
        ImGui.EndChild();
    }

    private void FocusSuggestion(int i)
    {
        var min = new Vector3(float.PositiveInfinity); var max = new Vector3(float.NegativeInfinity);
        foreach (var edge in suggestionEdges[i]) {
            var p = world.SelectionPoint(edge.Tile, edge.U0, edge.V0);
            min = Vector3.ComponentMin(min, p); max = Vector3.ComponentMax(max, p);
        }
        if (float.IsFinite(min.X)) FocusBounds(min, max, Width * .5f, Height * .48f, 70);
    }

    private bool ShowSuggestions => suggestionEdges != null && interaction.ActiveTool == TerrainEditTool.Compartment;

    // Proposals lie on the ground like real compartments (Terrain.DrawCompartmentPlates), each in the colour it would get
    // as the next compartment, only paler; road access is told in the list, not by colour.
    private void AddSuggestionPlates(List<Terrain.CompartmentPlate> plates)
    {
        if (!ShowSuggestions) return;
        int next = world.Logistics.Compartments.Count + 1;
        for (int i = 0; i < suggestionEdges.Length; i++)
            plates.Add(new(suggestions[i].Tiles, suggestionEdges[i], CompartmentPanel.Colour(next + i),
                Proposed: i != hoveredSuggestion, Lit: i == hoveredSuggestion));
    }

    private void DrawSuggestionOutlines()
    {
        if (!ShowSuggestions || hoveredSuggestion < 0 || hoveredSuggestion >= suggestionEdges.Length) return;
        var top = OutlineTop(suggestionEdges[hoveredSuggestion]);
        if (float.IsFinite(top.Y))
            PlaceScreenLabel(top, $"{hoveredSuggestion + 1}. {suggestions[hoveredSuggestion].StandText}", SelectionStyle.Sand, out _);
    }
}
