using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor;

/// <summary>
/// Which rules read and write each field of the object model, in run order. Two rules writing the same field are
/// flagged: the later one sees (or, when it sets the value, overwrites) the earlier one's result. Native causes come
/// from the [RuleCause] declarations next to the fields the game computes itself.
/// </summary>
internal sealed class RuleOverviewView(RuleBookEditor book, RuleWorkspaceUiState state, Action openOverview,
    Func<ForesTycoon.Editor.Core.RuleUsage> usage, Action<string> openUser)
{


    /// <summary>Under the rule's header: one line when other rules write the same fields; the run order is in its tooltip.</summary>
    internal void DrawSharedWriters(WorldRule rule)
    {
        int self = book.IndexOf(rule);
        var shared = book.FieldUses().Where(u => u.Writers.Any(w => w.Rule == self) && u.Writers.Any(w => w.Rule != self && w.Enabled)).ToArray();
        if (shared.Length == 0) return;
        var orders = shared.Select(use => $"{KeyDisplay(use.Key)}: " + string.Join("; ", use.Writers.Where(w => w.Enabled || w.Rule == self).OrderBy(w => w.Rule)
            .Select(w => $"{w.Rule + 1}. {(w.Rule == self ? "ez a szabály" : w.Name)} ({ScheduleLabel(w.Schedule)})")));
        EditorStyle.Text(HudTheme.AmberAccent, $"(!) {shared.Length} célmezőt más szabály is ír: {string.Join(", ", shared.Select(u => KeyDisplay(u.Key)))} · futási rend »");
        if (ImGui.IsItemClicked()) openOverview();
        if (ImGui.IsItemHovered()) {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SetTooltip(string.Join("\n", orders) + "\n\nAzonos indításnál a szabálykönyv sorrendjében futnak; külön eseményeknél a tényleges időrend dönt.\nKattintás: Kapcsolatok › Mezők.");
        }
    }

    /// <summary>The fields the last frame listed, after the object and the shared filter.</summary>
    internal IReadOnlyList<ForesTycoon.Editor.Core.FieldUsage> Visible { get; private set; } = Array.Empty<ForesTycoon.Editor.Core.FieldUsage>();
    internal int DrawnRows { get; private set; }
    private readonly Dictionary<string, float> rowHeights = new(StringComparer.Ordinal);
    internal void Draw()
    {
        EditorStyle.BeginPanel("rule-overview", Vec2.Zero);
        ImGui.PushTextWrapPos(0);
        EditorStyle.Text(HudTheme.Muted, "Az azonos eseményre vagy időlépésre induló szabályok a szabálykönyv sorrendjében futnak. " +
            "Az áthaladási és időszakos szabályok a saját indításukkor futnak; a későbbi végrehajtás az addig kialakult állapotot látja.");
        string only = state.FieldsOfObject;
        if (only != null) {
            if (ImGui.SmallButton($"Csak: {ForesTycoon.Editor.Core.RuleFieldCatalog.Objects.Find(only)?.Name ?? only}  ×##fields-object")) state.FieldsOfObject = only = null;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Az Objektumok fülön kijelölt objektum mezői. Kattintás: minden mező.");
        }
        ImGui.SetNextItemWidth(320);
        ImGui.InputTextWithHint("##field-search", "Keresés: mező vagy objektum…", ref state.FieldSearch, 80);
        string query = ForesTycoon.Editor.Core.EditorSearch.Plain(state.FieldSearch.Trim());
        var uses = usage().Fields.Where(u => (only == null || u.Entity == only)
            && (query.Length == 0 || ForesTycoon.Editor.Core.EditorSearch.Plain(KeyDisplay(u.Field) + " " + u.Field).Contains(query, StringComparison.Ordinal))).ToList();
        int shared = uses.Count(u => u.Shared);
        if (shared > 0) EditorStyle.Text(HudTheme.AmberAccent, $"Figyelem: {shared} mezőt több bekapcsolt szabály is ír.");
        else EditorStyle.Text(HudTheme.Good, "Minden mezőt legfeljebb egy bekapcsolt szabály ír.");
        EditorStyle.Text(HudTheme.Muted, "Sz: szabály · Gr: számítás · Gc: géplépés · Ár: áramlás · Játék: a játék saját szabálya.");
        ImGui.Checkbox("Csak a több szabály által írt mezők", ref state.OverviewOnlyShared);
        ImGui.PopTextWrapPos();
        var flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp;
        DrawnRows = 0;
        if (ImGui.BeginTable("field-uses", 4, flags)) {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("Objektum · tulajdonság", ImGuiTableColumnFlags.WidthStretch, 1.1f);
            ImGui.TableSetupColumn("Írja", ImGuiTableColumnFlags.WidthStretch, 1.4f);
            ImGui.TableSetupColumn("Olvassa", ImGuiTableColumnFlags.WidthStretch, 1.2f);
            ImGui.TableSetupColumn("A játék maga számolja", ImGuiTableColumnFlags.WidthStretch, 1.3f);
            ImGui.TableHeadersRow();
            Visible = uses.Where(u => !state.OverviewOnlyShared || u.Shared).ToList();
            // Rows wrap to different heights, so no list clipper: a row out of view takes its height from the last frame it was drawn.
            float top = ImGui.GetScrollY(), bottom = top + ImGui.GetWindowHeight();
            string measuring = null; float measuredFrom = 0;
            foreach (var use in Visible) {
                bool known = rowHeights.TryGetValue(use.Field, out float h);
                ImGui.TableNextRow(ImGuiTableRowFlags.None, known ? h : 0);
                ImGui.TableNextColumn();
                float y = ImGui.GetCursorPosY();   // the top of this row's first cell, so the bottom of the row before
                if (measuring != null) rowHeights[measuring] = y - measuredFrom;
                measuring = null;
                if (known && (y + h < top || y > bottom)) continue;
                measuring = use.Field; measuredFrom = y; DrawnRows++;
                ImGui.PushTextWrapPos(0);
                ImGui.PushStyleColor(ImGuiCol.Text, use.Shared ? HudTheme.AmberAccent : HudTheme.Parchment);
                if (ImGui.Selectable((use.Shared ? "(!) " : "") + KeyDisplay(use.Field) + "##field" + use.Field, state.SelectedField == use.Field)) state.SelectedField = use.Field;
                ImGui.PopStyleColor();
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(FieldHelp(use.Entity, use.Field[(use.Field.IndexOf('.') + 1)..]));
                ImGui.PopTextWrapPos();
                ImGui.TableNextColumn();
                foreach (var w in use.Writers) UserLink(w, use.Field, "w");
                if (use.Writers.Count == 0) EditorStyle.Text(HudTheme.Muted, "—");
                ImGui.TableNextColumn();
                foreach (var r in use.Readers) UserLink(r, use.Field, "r");
                if (use.Readers.Count == 0) EditorStyle.Text(HudTheme.Muted, "—");
                ImGui.TableNextColumn();
                ImGui.PushTextWrapPos(0);
                foreach (string n in use.Native) EditorStyle.Text(HudTheme.Muted, n);
                ImGui.PopTextWrapPos();
            }
            if (measuring != null) { ImGui.TableNextRow(); ImGui.TableNextColumn(); rowHeights[measuring] = ImGui.GetCursorPosY() - measuredFrom; }
            ImGui.EndTable();
        }
        ImGui.EndChild();

        // A rule-book writer keeps its place in the run order and its schedule: that is what the rule card's link promises.
        void UserLink(ForesTycoon.Editor.Core.RuleUser user, string field, string column)
        {
            string label = RuleCatalogPresentation.UserLabel(user);
            if (column == "w" && user.Kind == ForesTycoon.Editor.Core.UserKind.Rule) {
                int at = book.Entries.Select((r, i) => (r, i)).FirstOrDefault(x => "rule:" + x.r.Id == user.Key, (null, -1)).Item2;
                if (at >= 0) label = $"{at + 1}. {label} · {ScheduleLabel(book.Entries[at].Schedule)}";
            }
            ImGui.PushStyleColor(ImGuiCol.Text, user.Enabled ? HudTheme.Parchment : HudTheme.Muted);
            if (ImGui.Selectable(label + "##" + column + field + user.Key)) openUser(user.Key);
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Kattintás: megnyitás.");
        }
    }
}
