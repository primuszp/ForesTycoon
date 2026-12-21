using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor;

internal sealed class DynamicsEditorView
{
    private readonly DynamicsEditorState editorState;
    private DynamicsModel model => editorState.Draft;
    private readonly DynamicsViewUiState viewState;
    private ref string selectedStock => ref viewState.SelectedStock;
    private readonly BehaviorEditorView equation;
    internal DynamicsEditorView(DynamicsEditorState state = null, DynamicsViewUiState ui = null, BehaviorViewUiState equationUi = null)
    {
        editorState = state ?? new(); viewState = ui ?? new();
        equation = new(editorState.Equation, equationUi);
        editorState.Replaced += ResetSelection;
    }
    internal BehaviorEditorView EquationEditor => equation;
    /// <summary>Opens a rule list item, e.g. a flow named in a stock's diagram.</summary>
    internal Action<string> OpenItem;
    internal long Version => editorState.Version;
    internal IReadOnlyList<DynamicsStock> Stocks => editorState.Stocks;
    internal IReadOnlyList<DynamicsFlow> Flows => editorState.Flows;
    internal double Read(GameWorld world, string key) => editorState.ReadStock(key, world.ReadRuleValue, world.DynamicsValues);
    internal HashSet<string> NamedValues() => editorState.NamedValues();
    internal void ResetSelection()
    {
        selectedStock = model.Stocks.FirstOrDefault()?.Id;
        equation.ResetSelection();
    }
    internal string CreateStock()
    {
        selectedStock = editorState.CreateStock(); editorState.BindFlow(null); return selectedStock;
    }
    internal string CreateFlow()
    {
        string id = editorState.CreateFlow(selectedStock); equation.ResetSelection(); return id;
    }
    internal void DrawSelected(GameWorld world, string key, Func<string, double> read, Func<string, string, string[], Action<string>, bool> pick = null)
    {
        if (key.StartsWith("stock.", StringComparison.Ordinal)) key = "stock:" + key[6..];
        if (key.StartsWith("stock:", StringComparison.Ordinal)) {
            var stock = model.Stocks.Find(s => s.Id == key[6..]);
            if (stock == null) { ImGui.TextWrapped("A készlet már nem létezik."); return; }
            string name = stock.Name, unit = stock.Unit;
            if (ImGui.InputText("Készlet neve", ref name, 120)) { editorState.EditStock(stock, value => value.Name = name); }
            if (ImGui.InputText("Mértékegység", ref unit, 40)) { editorState.EditStock(stock, value => value.Unit = unit); }
            double initial = stock.Initial, min = stock.Minimum, max = stock.Maximum;
            if (ImGui.InputDouble("Kezdőérték", ref initial)) { editorState.EditStock(stock, value => value.Initial = initial); }
            if (ImGui.InputDouble("Minimum", ref min)) { editorState.EditStock(stock, value => value.Minimum = min); }
            if (ImGui.InputDouble("Maximum", ref max)) { editorState.EditStock(stock, value => value.Maximum = max); }
            StockDiagram(stock, $"{read("stock." + stock.Id):G6} {stock.Unit}".Trim());
            var consumers = editorState.StockConsumers(stock);
            ImGui.BeginDisabled(consumers.Length > 0);
            if (ImGui.Button("Készlet törlése")) { editorState.DeleteStock(stock); ImGui.EndDisabled(); return; }
            ImGui.EndDisabled();
            if (consumers.Length > 0) ImGui.TextWrapped("Törlés előtt szüntesd meg ezeket a hivatkozásokat: " + string.Join(", ", consumers));
            return;
        }
        var active = model.Flows.Find(f => f.Id == key[5..]);
        if (active == null) { ImGui.TextWrapped("Az áramlás már nem létezik."); return; }
        if (editorState.BoundFlow != active.Id) { editorState.BindFlow(active.Id); equation.ResetSelection(); }
        if (ImGui.Button("Áramlás törlése")) { editorState.DeleteFlow(active.Id); return; }
        string flowName = active.Name;
        if (ImGui.InputText("Áramlás neve", ref flowName, 120)) { editorState.EditFlow(active, value => value.Name = flowName); }
        Endpoint("Forráskészlet", active.From, v => editorState.EditFlow(active, flow => flow.From = v)); ImGui.SameLine();
        Endpoint("Célkészlet", active.To, v => editorState.EditFlow(active, flow => flow.To = v));
        ImGui.TextWrapped("Fix tick elején fut; a gráf másodpercenkénti átadást ad. Az áramlások az előző készletállapotból számolnak. Kevés készlet esetén arányosan osztoznak rajta; a sorrendjük nem ad elsőbbséget.");
        equation.Configure(new[] { DynamicsRuntime.FlowHook(active) }, DynamicsRuntime.Keys(model, GameWorld.RuleWorldFields), read);
        equation.PickField = pick; equation.DrawEquation(world);
    }

    /// <summary>A stock's flows split by direction, each labelled with the stock (or environment) on its other end.</summary>
    internal static ((string Id, string Label)[] In, (string Id, string Label)[] Out) StockFlows(DynamicsModel model, string stockId)
    {
        string Name(string id) => id.Length == 0 ? "Környezet" : model.Stocks.Find(s => s.Id == id)?.Name ?? id;
        return (model.Flows.Where(f => f.To == stockId).Select(f => (f.Id, Name(f.From) + ": " + f.Name)).ToArray(),
                model.Flows.Where(f => f.From == stockId).Select(f => (f.Id, Name(f.To) + ": " + f.Name)).ToArray());
    }

    /// <summary>Inflows, the stock and outflows as three boxes joined by arrows, then who reads the stock.</summary>
    private void StockDiagram(DynamicsStock stock, string value)
    {
        var (into, outOf) = StockFlows(model, stock.Id);
        var draw = ImGui.GetWindowDrawList();
        float gap = 36, line = ImGui.GetTextLineHeightWithSpacing(), pad = 8;
        float width = (ImGui.GetContentRegionAvail().X - 2 * gap) / 3;
        int rows = Math.Max(3, Math.Max(into.Length, outOf.Length) + 1);
        var origin = ImGui.GetCursorScreenPos(); float height = rows * line + 2 * pad;
        void Box(int column, string title, (string Id, string Label)[] flows, string centre)
        {
            var min = origin + new Vec2(column * (width + gap), 0); var max = min + new Vec2(width, height);
            draw.AddRectFilled(min, max, ImGui.GetColorU32(column == 1 ? HudTheme.PanelLight : HudTheme.Panel), 6);
            draw.AddRect(min, max, ImGui.GetColorU32(column == 1 ? HudTheme.AmberAccent : HudTheme.Moss), 6);
            ImGui.SetCursorScreenPos(min + new Vec2(pad, pad));
            EditorStyle.Text(HudTheme.Muted, title);
            if (centre != null) { ImGui.SetCursorScreenPos(min + new Vec2(pad, pad + line)); EditorStyle.Text(HudTheme.Parchment, centre); return; }
            if (flows.Length == 0) { ImGui.SetCursorScreenPos(min + new Vec2(pad, pad + line)); EditorStyle.Text(HudTheme.Muted, "nincs"); }
            for (int i = 0; i < flows.Length; i++) {
                ImGui.SetCursorScreenPos(min + new Vec2(pad, pad + (i + 1) * line));
                if (ImGui.Selectable(flows[i].Label + "##flow-" + flows[i].Id, false, ImGuiSelectableFlags.None, new Vec2(width - 2 * pad, 0))) OpenItem?.Invoke("flow:" + flows[i].Id);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Az áramlás megnyitása");
            }
        }
        void Arrow(int column)
        {
            float y = origin.Y + height / 2, x0 = origin.X + column * (width + gap) + width + 4, x1 = x0 + gap - 8;
            uint colour = ImGui.GetColorU32(HudTheme.Muted);
            draw.AddLine(new Vec2(x0, y), new Vec2(x1 - 6, y), colour, 2);
            draw.AddTriangleFilled(new Vec2(x1, y), new Vec2(x1 - 8, y - 5), new Vec2(x1 - 8, y + 5), colour);
        }
        Box(0, "BEÁRAMLÁS", into, null); Box(1, "KÉSZLET", null, stock.Name + "\n" + value); Box(2, "KIÁRAMLÁS", outOf, null);
        Arrow(0); Arrow(1);
        ImGui.SetCursorScreenPos(origin + new Vec2(0, height + pad));
        ImGui.Dummy(new Vec2(1, 0));
        EditorStyle.Section("Mi olvassa?");
        var readers = editorState.StockConsumers(stock);
        EditorStyle.Text(readers.Length == 0 ? HudTheme.Muted : HudTheme.Parchment, readers.Length == 0 ? "Semmi nem olvassa." : string.Join(", ", readers));
    }

    private string EndpointName(string id) => id.Length == 0 ? "Környezet" : model.Stocks.Find(s => s.Id == id)?.Name ?? id;
    private void Endpoint(string label, string id, Action<string> set)
    {
        ImGui.SetNextItemWidth(200);
        if (!ImGui.BeginCombo(label, EndpointName(id))) return;
        if (ImGui.Selectable("Környezet", id.Length == 0)) { set(""); }
        foreach (var stock in model.Stocks)
            if (ImGui.Selectable(stock.Name + "##" + stock.Id, stock.Id == id)) { set(stock.Id); }
        ImGui.EndCombo();
    }
}
