using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Editor.Core;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
namespace ForesTycoon.Editor;

/// <summary>"Keresés mindenben": rules, numbers, fields, objects and species from the top bar; Enter opens the chosen hit.</summary>
internal sealed partial class RuleEditorView
{
    private string searchText = "";
    private int searchSelected;
    private (long Version, SearchHit[] All) searchable = (-1, Array.Empty<SearchHit>());
    private (string Text, long Version, IReadOnlyList<SearchHit> Hits) searchHits = ("", -1, Array.Empty<SearchHit>());

    private SearchHit[] Searchable()
    {
        if (searchable.Version == document.Version) return searchable.All;
        var all = RuleItems().Select(i => new SearchHit(i.Name, "Szabály", i.Key))
            .Concat(GameTuning.Specs.Select(s => new SearchHit(s.Name, "Szám", "number:" + s.Id)))
            .Concat(Usage().Fields.Select(f => new SearchHit(RuleFieldCatalog.KeyDisplay(f.Field), "Mező", "field:" + f.Field)))
            .Concat(RuleFieldCatalog.Objects.Entities.Select(e => new SearchHit(e.Name, "Objektum", "object:" + e.Id)))
            .Concat((document.World?.Species ?? new()).Select((s, i) => new SearchHit(s.Name, "Fafaj", "species:" + i)));
        searchable = (document.Version, all.ToArray());
        return searchable.All;
    }

    private IReadOnlyList<SearchHit> SearchHits()
    {
        if (searchHits.Text != searchText || searchHits.Version != document.Version)
            searchHits = (searchText, document.Version, EditorSearch.Find(searchText, Searchable()));
        return searchHits.Hits;
    }

    /// <summary>The field in the top bar and, under it while there is text, the hits; Ctrl+K focuses it.</summary>
    private void SearchField(float width)
    {
        if (ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.K)) searchFocus = true;
        if (searchFocus) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(width);
        string before = searchText;
        // An active InputText keeps its own copy of the text: a new id after a reset makes it read searchText again.
        bool enter = ImGui.InputTextWithHint("##everywhere" + searchReset, "Keresés mindenben… Ctrl+K", ref searchText, 120, ImGuiInputTextFlags.EnterReturnsTrue);
        if (searchText != before) searchSelected = 0;
        bool active = ImGui.IsItemActive() || ImGui.IsItemDeactivated();
        if (ImGui.IsItemActive()) searchFocus = false;
        Vec2 below = new(ImGui.GetItemRectMin().X, ImGui.GetItemRectMax().Y + 2);
        if (enter) SearchKey(ImGuiKey.Enter);
        else if (active) foreach (var key in new[] { ImGuiKey.UpArrow, ImGuiKey.DownArrow })
            if (ImGui.IsKeyPressed(key)) SearchKey(key);
        if ((active || searchShown) && ImGui.IsKeyPressed(ImGuiKey.Escape)) SearchKey(ImGuiKey.Escape);
        // The list belongs to the field: it shows while the field is in use or the pointer is on the list.
        searchShown = searchText.Trim().Length > 0 && (active || searchFocus || searchHovered);
        searchHovered = false;
        if (!searchShown) return;
        var hits = SearchHits();
        ImGui.SetNextWindowPos(below);
        ImGui.SetNextWindowSizeConstraints(new Vec2(360, 0), new Vec2(560, 420));
        ImGui.Begin("##search-hits", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.Tooltip);
        searchHovered = ImGui.IsWindowHovered();
        if (hits.Count == 0) EditorStyle.Text(HudTheme.Muted, "Nincs találat.");
        for (int i = 0; i < hits.Count; i++)
            if (ImGui.Selectable($"{hits[i].Kind} · {hits[i].Label}##hit{i}", i == searchSelected)) { searchSelected = i; SearchKey(ImGuiKey.Enter); }
        ImGui.End();
    }

    /// <summary>The keys of the search field: arrows choose, Enter opens the chosen hit, Esc clears; nothing changes the document.</summary>
    private void SearchKey(ImGuiKey key)
    {
        var hits = SearchHits();
        switch (key) {
            case ImGuiKey.Escape: searchText = ""; searchSelected = 0; searchReset++; break;
            case ImGuiKey.UpArrow: searchSelected = Math.Max(0, searchSelected - 1); break;
            case ImGuiKey.DownArrow: searchSelected = Math.Min(Math.Max(0, hits.Count - 1), searchSelected + 1); break;
            case ImGuiKey.Enter:
                if (hits.Count == 0) return;
                Open(hits[Math.Clamp(searchSelected, 0, hits.Count - 1)]);
                searchText = ""; searchSelected = 0; searchReset++;
                break;
        }
    }

    private void Open(SearchHit hit)
    {
        string target = hit.Target;
        if (target.StartsWith("number:", StringComparison.Ordinal)) OpenNumber(target[7..]);
        else if (target.StartsWith("field:", StringComparison.Ordinal)) { ui.Rules.SelectedField = target[6..]; ui.Rules.FieldsOfObject = null; ShowRelations(RelationsTab.Fields); }
        else if (target.StartsWith("object:", StringComparison.Ordinal)) ShowObject(target[7..]);
        else if (target.StartsWith("species:", StringComparison.Ordinal)) Show(EditorPage.Species, index: int.Parse(target[8..]));
        else OpenUser(target);
    }

    private bool searchShown, searchFocus, searchHovered;
    private int searchReset;
    internal void SearchForTest(string text, bool focus = true) { searchText = text; searchSelected = 0; searchFocus = focus; searchReset++; }
    internal void SearchKeyForTest(ImGuiKey key) => SearchKey(key);
}
