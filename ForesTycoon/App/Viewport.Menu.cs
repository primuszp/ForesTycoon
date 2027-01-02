using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ImGuiNET;
using NVec2 = System.Numerics.Vector2;

namespace ForesTycoon;

// The main menu and the pause menu: one panel over the stopped game.
sealed partial class Viewport
{
    private enum MenuPage { Closed, Main, NewGame, Load, Save, Settings, About, Unsaved }

    private static readonly string[] MonthNames = ["január", "február", "március", "április", "május", "június", "július", "augusztus",
        "szeptember", "október", "november", "december"];

    private MenuPage menuPage;
    private bool plainLaunch, menuAtStart, startMenu, resumeAfterMenu, menuSmoke;
    private int menuSmokeFrames, menuPagesDrawn;
    private Action menuPending, afterSave;
    private string menuPendingLoad;   // the save the pending action loads, if it loads one
    private IReadOnlyList<SaveEntry> menuSaves = Array.Empty<SaveEntry>();
    private readonly string[] slotNames = ["", "", ""];
    private int menuMapTiles;
    private string notices;

    /// <summary>
    /// A plain launch (no scene, world or diagnostic switch): only such a game shows the menu, autosaves and has stakes.
    /// The session follows the scene the menu started.
    /// </summary>
    internal void StartPlain(string scenePath, bool menu, bool smoke = false)
    {
        plainLaunch = true; menuAtStart = menu; menuSmoke = smoke;
        session = Scenarios.SessionFor(scenePath);
    }

    private void OpenMenu(bool atStart = false)
    {
        if (menuPage != MenuPage.Closed) return;
        startMenu = atStart;
        resumeAfterMenu = !simulationClock.IsPaused;
        simulationClock.IsPaused = true;
        ShowMenuPage(MenuPage.Main);
    }

    private void CloseMenu()
    {
        menuPage = MenuPage.Closed; startMenu = false; menuPending = null;
        if (resumeAfterMenu) simulationClock.IsPaused = false;
    }

    private void ShowMenuPage(MenuPage page)
    {
        menuPage = page;
        menuSaves = SaveSlots.List(SaveDirectory);
        if (page == MenuPage.NewGame) menuMapTiles = currentMapTiles;
        if (page != MenuPage.Save) return;
        for (int i = 0; i < slotNames.Length; i++)
            slotNames[i] = menuSaves.FirstOrDefault(entry => entry.Kind == SaveKind.Slot1 + i)?.Session.Name ?? session.Name ?? session.Scene ?? "Birtokom";
    }

    private void MenuBack()
    {
        if (menuPage != MenuPage.Main) { menuPending = null; ShowMenuPage(MenuPage.Main); }
        else if (!startMenu) CloseMenu();
    }

    /// <summary>New game, load and exit ask first when the simulation has stepped since the last save.</summary>
    private void Guarded(Action action)
    {
        // A bankrupt estate has nothing worth a warning.
        if (AsksBeforeLeaving) { menuPending = action; menuPage = MenuPage.Unsaved; }
        else action();
    }

    // A bankrupt estate has nothing worth a warning.
    private bool AsksBeforeLeaving => HasUnsavedProgress && !startMenu && yearReview?.Outcome != YearOutcome.Bankrupt;

    private void StartScenario(Scenario scenario) { menuPendingLoad = null; Guarded(() => { NextSceneProject = scenario.Path(); Close(); }); }

    private void LoadFromMenu(string file) { menuPendingLoad = file; Guarded(() => { CloseMenu(); QuickLoad(file); }); }

    private void DrawMenu()
    {
        if (menuAtStart && isLoaded) { menuAtStart = false; OpenMenu(atStart: true); }
        const string id = "##main-menu";
        // The smoke test draws every page once and then each review card: a page that breaks fails the run, not a player's evening.
        if (menuSmoke && isLoaded) {
            int step = menuSmokeFrames++ / 4;
            menuPage = step < 7 ? MenuPage.Main + step : MenuPage.Closed;
            if (step >= 11) {
                yearReview = null;
                session = session with { Scene = Scenarios.ForestYear.Title, FirstStepsClosed = false, FirstStepsDone = new[] { 0, 3, 6 }[step % 3] };
            }
            else if (step >= 7) yearReview = new(3, 5200, 6100, -30400, 42.5, 0.27, -180, step % 4 == 3 ? 5 : 2, 5, (YearOutcome)(step % 4 % 3), step % 4 == 3,
                EstateStakes.Verdict(step % 4 == 3 ? 5 : 2, 5, -900, (YearOutcome)(step % 4 % 3)), 30000) { Standings = step == 8 ? "Birtokérték: te 41 200 eFt, Hegyaljai Erdészet 36 900 eFt." : null, Won = step == 8 ? true : null };
        }
        if (menuPage == MenuPage.Closed && !ImGui.IsPopupOpen(id)) return;
        menuPagesDrawn |= 1 << (int)menuPage;
        if (menuPage != MenuPage.Closed && !ImGui.IsPopupOpen(id)) ImGui.OpenPopup(id);
        float width = menuPage is MenuPage.Main or MenuPage.Unsaved ? 420 : 640;
        ImGui.SetNextWindowPos(new NVec2(Width * 0.5f, Height * 0.5f), ImGuiCond.Always, new NVec2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new NVec2(Math.Min(width, Width - 24f), 0), ImGuiCond.Always);
        ImGui.SetNextWindowSizeConstraints(new NVec2(200, 0), new NVec2(Width - 24f, Height - 24f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 18f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new NVec2(28, 24));
        ImGui.PushStyleColor(ImGuiCol.PopupBg, HudTheme.Panel with { W = 0.97f });
        bool open = true;   // a modal without a title bar: Esc is ours (MenuBack), the flag only satisfies the overload
        if (ImGui.BeginPopupModal(id, ref open, ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings)) {
            switch (menuPage) {
                case MenuPage.Main: DrawMainPage(); break;
                case MenuPage.NewGame: DrawNewGamePage(); break;
                case MenuPage.Load: DrawLoadPage(); break;
                case MenuPage.Save: DrawSavePage(); break;
                case MenuPage.Settings: DrawSettingsPage(); break;
                case MenuPage.About: DrawAboutPage(); break;
                case MenuPage.Unsaved: DrawUnsavedPage(); break;
            }
            menuPopupOpen = ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup);
            if (closePopup) { closePopup = false; ImGui.SetWindowFocus(); }   // focus on the menu itself closes the list over it
            if (menuPage == MenuPage.Closed) ImGui.CloseCurrentPopup();   // closed by a button here or by Esc since the last frame
            ImGui.EndPopup();
        }
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(2);
    }

    private static bool MenuButton(string label, bool enabled = true)
    {
        ImGui.BeginDisabled(!enabled);
        bool clicked = ImGui.Button(label, new NVec2(ImGui.GetContentRegionAvail().X, 38));
        ImGui.EndDisabled();
        return clicked && enabled;
    }

    private void PageHeader(string title)
    {
        TitleText(title, large: true);
        ImGui.Spacing();
    }

    private void PageFooter()
    {
        ImGui.Spacing(); ImGui.Separator(); ImGui.Spacing();
        if (ImGui.Button("Vissza", new NVec2(120, 34))) MenuBack();
        ImGui.SameLine();
        ImGui.TextDisabled("Esc");
    }

    private void DrawMainPage()
    {
        PageHeader("ForesTycoon");
        PlainText.Colored(HudTheme.Muted, startMenu ? "Erdőgazdálkodási szimulátor" : "A játék áll" + (session.Scene == null ? "" : " · " + session.Scene));
        ImGui.Spacing(); ImGui.Spacing();
        var latest = menuSaves.Count > 0 ? menuSaves[0] : null;
        if (!startMenu) {
            if (MenuButton("Vissza a játékba")) CloseMenu();
            if (MenuButton("Mentés")) ShowMenuPage(MenuPage.Save);
        }
        else if (latest != null && MenuButton("Folytatás · " + SaveLine(latest))) LoadFromMenu(latest.File);
        if (MenuButton("Új játék")) ShowMenuPage(MenuPage.NewGame);
        if (MenuButton("Betöltés", latest != null)) ShowMenuPage(MenuPage.Load);
        if (MenuButton("Beállítások")) ShowMenuPage(MenuPage.Settings);
        if (MenuButton("Névjegy")) ShowMenuPage(MenuPage.About);
        if (!startMenu && FirstStepsEstate && session.FirstStepsClosed && session.FirstStepsDone < FirstSteps.Count && MenuButton("Első lépések")) {
            session = session with { FirstStepsClosed = false };
            CloseMenu();
        }
        if (MenuButton("Kilépés")) { menuPendingLoad = null; Guarded(Close); }
        ImGui.Spacing();
        PlainText.Disabled("v" + GameVersion.Text);
    }

    private static string SaveLine(SaveEntry entry) =>
        (entry.Session.Name ?? entry.Session.Scene ?? "ismeretlen birtok") +
        (entry.Session.Year > 0 ? $", {entry.Session.Year}. erdőév" : "");

    private void DrawNewGamePage()
    {
        PageHeader("Új játék");
        ImGui.BeginChild("##scenarios", new NVec2(0, Math.Min(430, Height - 220f)));
        float wrap = ImGui.GetContentRegionAvail().X - 130;
        foreach (var scenario in Scenarios.All) {
            ImGui.PushID(scenario.SceneFile);
            ImGui.BeginGroup();
            PlainText.Colored(HudTheme.Parchment, scenario.Title);
            if (scenario.Recommended) { ImGui.SameLine(); ImGui.TextColored(HudTheme.AmberAccent, "ajánlott kezdéshez"); }
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wrap);
            ImGui.TextUnformatted(scenario.Description);
            PlainText.Colored(HudTheme.Muted, scenario.StartsWith);
            ImGui.PopTextWrapPos();
            if (scenario.Rival) {
                ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted("A rivális:");
                foreach (var level in Enum.GetValues<RivalLevel>()) {
                    ImGui.SameLine();
                    if (ImGui.RadioButton(Scenarios.LevelName(level), Scenarios.RivalLevel == level)) Scenarios.RivalLevel = level;
                    if (ImGui.IsItemHovered()) PlainText.Tooltip(Scenarios.LevelTip(level));
                }
            }
            ImGui.EndGroup();
            ImGui.SameLine(ImGui.GetContentRegionAvail().X - 104);
            if (scenario.Recommended ? HudTheme.PrimaryButton("Indítás", new NVec2(96, 34)) : ImGui.Button("Indítás", new NVec2(96, 34))) StartScenario(scenario);
            ImGui.Separator();
            ImGui.PopID();
        }
        ImGui.TextColored(HudTheme.Parchment, "Véletlen térkép");
        ImGui.TextColored(HudTheme.Muted, "Új terep célok nélkül · szabad játék, csőd nélkül");
        foreach (int tiles in new[] { 64, 128, 256 }) {
            if (ImGui.RadioButton($"{tiles} × {tiles}", menuMapTiles == tiles)) menuMapTiles = tiles;
            ImGui.SameLine();
        }
        ImGui.NewLine();
        void Generate(string label, ForesTycoon.Ecology.ForestPattern? pattern)
        {
            if (ImGui.Button(label)) Guarded(() => { CloseMenu(); RegenerateTerrain(menuMapTiles, pattern); });
            ImGui.SameLine();
        }
        Generate("Vegyes táj", null);
        Generate("Fenyves és lombos erdő", ForesTycoon.Ecology.ForestPattern.LargeMixed);
        Generate("Nagy fenyves", ForesTycoon.Ecology.ForestPattern.LargeSpruce);
        Generate("Nagy lombos erdő", ForesTycoon.Ecology.ForestPattern.LargeBroadleaf);
        ImGui.NewLine();
        ImGui.EndChild();
        PageFooter();
    }

    private void SaveDetails(SaveEntry entry)
    {
        var s = entry.Session;
        PlainText.Colored(HudTheme.Parchment, SaveSlots.Title(entry.Kind) + " · " + (s.Name ?? s.Scene ?? "ismeretlen birtok"));
        string when = entry.WrittenUtc.ToLocalTime().ToString("yyyy. MM. dd. HH:mm");
        PlainText.Colored(HudTheme.Muted, s.Year > 0
            ? $"{s.Scene ?? "szabad játék"} · {s.Year}. erdőév, {MonthNames[Math.Clamp(s.Month, 1, 12) - 1]} · {s.Balance:N0} eFt · {when}"
            : when);
    }

    private void DrawLoadPage()
    {
        PageHeader("Betöltés");
        if (menuSaves.Count == 0) ImGui.TextDisabled("Még nincs mentés.");
        foreach (var entry in menuSaves) {
            ImGui.PushID((int)entry.Kind);
            ImGui.BeginGroup(); SaveDetails(entry); ImGui.EndGroup();
            ImGui.SameLine(ImGui.GetContentRegionAvail().X - 104);
            if (ImGui.Button("Betöltés", new NVec2(104, 34))) LoadFromMenu(entry.File);
            ImGui.Separator();
            ImGui.PopID();
        }
        PageFooter();
    }

    private void DrawSavePage()
    {
        PageHeader("Mentés");
        for (int i = 0; i < slotNames.Length; i++) {
            var kind = SaveKind.Slot1 + i;
            var entry = menuSaves.FirstOrDefault(saved => saved.Kind == kind);
            ImGui.PushID(i);
            if (entry != null) SaveDetails(entry);
            else PlainText.Colored(HudTheme.Muted, SaveSlots.Title(kind) + " · üres");
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 130);
            ImGui.InputText("##name", ref slotNames[i], 40);
            ImGui.SameLine();
            bool loadsThis = menuPending != null && !SaveSlots.MayOverwrite(SaveDirectory, kind, menuPendingLoad);
            ImGui.BeginDisabled(loadsThis);
            if (ImGui.Button(entry == null ? "Mentés ide" : "Felülírás", new NVec2(120, 0)) && Save(kind, string.IsNullOrWhiteSpace(slotNames[i]) ? null : slotNames[i].Trim())) {
                // Coming from the unsaved-progress question, what the player asked for goes on once the save is written.
                if (menuPending != null) { afterSave = menuPending; menuPending = null; ShowMenuPage(MenuPage.Main); }
                else CloseMenu();
            }
            ImGui.EndDisabled();
            if (loadsThis) ImGui.TextColored(HudTheme.Muted, "Ezt az állást készülsz betölteni.");
            ImGui.Separator();
            ImGui.PopID();
        }
        ImGui.TextDisabled("Gyorsmentés: Ctrl+S · gyorsbetöltés: Ctrl+L");
        PageFooter();
    }

    private void DrawSettingsPage()
    {
        PageHeader("Beállítások");
        ImGui.SeparatorText("Hang");
        DrawAudioLevels();
        ImGui.SeparatorText("Kép");
        DrawDetailControls();
        ImGui.SeparatorText("Játék");
        ImGui.Checkbox("Automatikus mentés minden erdőhónap elején", ref autosave);
        ImGui.Checkbox("Éves értékelő az évzáráskor", ref yearReviews);
        ImGui.Checkbox("Évszakkártyák", ref seasonCards);
        PageFooter();
    }

    private void DrawAboutPage()
    {
        PageHeader("Névjegy");
        ImGui.TextUnformatted("ForesTycoon " + GameVersion.Text + " – erdőgazdálkodási szimulátor");
        ImGui.Spacing();
        notices ??= ReadNotices();
        ImGui.BeginChild("##notices", new NVec2(0, Math.Min(360, Height - 260f)));
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(notices);
        ImGui.PopTextWrapPos();
        ImGui.EndChild();
        PageFooter();
    }

    private static string ReadNotices()
    {
        string file = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md");
        try { return File.Exists(file) ? File.ReadAllText(file) : "A felhasznált összetevők jegyzéke a játék mappájában, a THIRD-PARTY-NOTICES.md fájlban és a Licenses mappában található."; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return error.Message; }
    }

    private void DrawUnsavedPage()
    {
        PageHeader("Nem mentett állás");
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted("A legutóbbi mentés óta haladt a játék. Ha most továbblépsz, ez a haladás elvész.");
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        var pending = menuPending;
        // The player picks the slot: a silent quick save here could replace another estate's, or the very save being loaded.
        if (MenuButton("Mentés…")) ShowMenuPage(MenuPage.Save);
        if (MenuButton("Folytatás mentés nélkül")) { menuPending = null; pending?.Invoke(); }
        if (MenuButton("Mégse")) MenuBack();
    }
}
