using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForesTycoon.Audio;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor;

/// <summary>The Hangok és zene page: every mood, event, machine and ambience in one list, each with its own sound files.</summary>
internal sealed class SoundBookView(PresentationSession session, EditorPageContext context) : IDisposable
{
    internal const string MusicSettings = "music";
    private const string MusicGroup = "Zene", AmbientGroup = "Környezet", MachineGroup = "Járművek és gépek";

    /// <summary>The editor's names of the ambience cues and the looping machine sounds.</summary>
    internal static readonly Dictionary<string, string> LoopNames = new(StringComparer.Ordinal) {
        ["Wind"] = "Szél", ["Rain"] = "Eső", ["Spring"] = "Tavasz", ["Summer"] = "Nyár", ["Autumn"] = "Ősz", ["Winter"] = "Tél", ["Thunder"] = "Mennydörgés", ["Deer"] = "Szarvas",
        ["truck.driving"] = "Teherautó: menet", ["truck.loading"] = "Teherautó: rakodás", ["truck.unloading"] = "Teherautó: ürítés",
        ["harvester.driving"] = "Harveszter: menet", ["harvester.felling"] = "Harveszter: fakitermelés", ["harvester.unloading"] = "Harveszter: lerakás",
        ["forwarder.driving"] = "Forwarder: menet", ["forwarder.loading"] = "Forwarder: rakodás", ["forwarder.unloading"] = "Forwarder: ürítés",
        ["train.driving"] = "Vonat: menet", ["firetruck.driving"] = "Tűzoltóautó: menet", ["mill.working"] = "Üzem: feldolgozás", ["fire.burning"] = "Égő erdő" };

    private sealed record Entry(string Group, string Key, string Name);
    private static readonly Entry[] Entries = BuildEntries();
    private static Entry[] BuildEntries()
    {
        var list = new List<Entry> { new(MusicGroup, MusicSettings, "Beállítások") };
        list.AddRange(MusicMoods.All.Select(m => new Entry(MusicGroup, m.Key, m.Name)));
        list.AddRange(GameSounds.Events.Select(e => new Entry(e.Group, e.Key, e.Name)));
        list.AddRange(PresentationProfile.Default.MachineSounds.Keys.Select(k => new Entry(MachineGroup, k, LoopNames.GetValueOrDefault(k, k))));
        list.AddRange(PresentationProfile.Default.Sounds.Keys.Select(k => new Entry(AmbientGroup, k, LoopNames.GetValueOrDefault(k, k))));
        return list.GroupBy(e => e.Group).SelectMany(g => g).ToArray();
    }

    private Entry selected = Entries[1];
    private string filter = "", fileFilter = "", revision, playing, error;
    private PresentationProfile profile;
    private string[] library;
    private OpenAlPlayback playback;
    private OpenAlOneShotOutput player;

    internal bool IsPlaying => playing != null;
    internal string Error => error;
    /// <summary>Opens an entry; the smoke test and other pages use it.</summary>
    internal void Show(string key) => selected = Entries.First(e => e.Key == key);

    /// <summary>Leaving the page ends the sound.</summary>
    internal void Poll()
    {
        if (player == null) return;
        if (context.Ui.Page != EditorPage.Sounds) { StopAudio(); return; }
        try { player.Update(); if (player.Problem != null) error = player.Problem; if (!player.Busy) StopAudio(); }
        catch (InvalidOperationException e) { error = e.Message; StopAudio(); }
    }
    internal void StopAudio() { player?.Dispose(); player = null; playback?.Dispose(); playback = null; playing = null; }

    internal void Play(string file, double gain = 1)
    {
        StopAudio(); error = null;
        try {
            playback = new OpenAlPlayback();
            player = new OpenAlOneShotOutput(playback, file => AudioContent.Read(AudioContent.Root, file, AudioContent.MaxTrackBytes), _ => { });
            player.Play(file, (float)gain * .7f, null); playing = file;
        }
        catch (Exception e) when (e is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException or TypeInitializationException) { StopAudio(); error = "Nincs hangeszköz: " + e.Message; }
    }

    private bool Edit(Action<PresentationBindings> change)
    {
        bool done = context.Try(() => session.Edit(change)); revision = null;
        return done;
    }

    internal void Draw()
    {
        string current = context.Revision();
        if (profile == null || current != revision) { profile = session.Read(); revision = current; }
        if (ContentFiles.Root == null)
            EditorStyle.Text(HudTheme.AmberAccent, $"Nincs beállítva külső könyvtár ({ContentFiles.Variable}): a megvásárolt hangok és zenék nem érhetők el.");
        EditorStyle.ListDetail("sounds-list", "sounds-detail", ImGui.GetFontSize() * 19, List, Detail);
    }

    private void List()
    {
        string wanted = EditorStyle.Search("##sounds-search", "Keresés esemény szerint", ref filter);
        ImGui.BeginChild("sounds-entries");
        string group = null;
        foreach (var entry in Entries) {
            if (wanted.Length > 0 && !entry.Name.Contains(wanted, StringComparison.CurrentCultureIgnoreCase) && !entry.Group.Contains(wanted, StringComparison.CurrentCultureIgnoreCase)) continue;
            if (entry.Group != group) { group = entry.Group; EditorStyle.Section(group); }
            bool silent = entry.Key != MusicSettings && Read(entry) is var now && (!now.Enabled || now.Files.Length == 0);
            if (silent) ImGui.PushStyleColor(ImGuiCol.Text, HudTheme.Muted);
            if (ImGui.Selectable(entry.Name + (silent ? "  (néma)" : "") + "##" + entry.Key, entry == selected)) { if (entry != selected) StopAudio(); selected = entry; error = null; }
            if (silent) ImGui.PopStyleColor();
        }
        ImGui.EndChild();
    }

    private (string[] Files, bool Enabled, double Gain) Read(Entry e)
    {
        static string[] One(string file) => file.Length == 0 ? Array.Empty<string>() : new[] { file };
        if (profile.EventSounds.TryGetValue(e.Key, out var sound)) return (sound.Files, sound.Enabled, sound.Gain);
        if (profile.MachineSounds.TryGetValue(e.Key, out var machine)) return (One(machine.File), machine.Enabled, machine.Gain);
        if (profile.Sounds.TryGetValue(e.Key, out var ambient)) {
            string file = ambient.File.Length > 0 ? ambient.File : Installed(e.Key);
            return (One(file), ambient.Enabled, ambient.Gain);
        }
        var mood = profile.Music.Mood(e.Key);
        return (mood.Tracks, mood.Enabled, mood.Gain);
    }

    /// <summary>The installed package's own file of an ambience cue.</summary>
    private static string Installed(string cue) => AudioContent.Exists(AudioContent.Root, cue + ".wav") ? cue + ".wav" : "";

    /// <summary>One file for a looping sound; a list for events and moods.</summary>
    private bool Several(Entry e) => !profile.MachineSounds.ContainsKey(e.Key) && !profile.Sounds.ContainsKey(e.Key);

    private void Write(Entry e, string[] files, bool enabled, double gain)
    {
        gain = Math.Round(gain, 2);
        Edit(p => {
            if (profile.EventSounds.TryGetValue(e.Key, out var sound)) p.EventSounds[e.Key] = sound with { Files = files, Enabled = enabled, Gain = gain };
            else if (profile.MachineSounds.TryGetValue(e.Key, out var machine)) p.MachineSounds[e.Key] = machine with { File = files.LastOrDefault() ?? "", Enabled = enabled, Gain = gain };
            else if (profile.Sounds.TryGetValue(e.Key, out var ambient)) {
                string file = files.LastOrDefault() ?? "";
                p.Sounds[e.Key] = ambient with { File = file == Installed(e.Key) ? "" : file, Enabled = enabled, Gain = gain };
            }
            else p.Music.Moods[e.Key] = new() { Tracks = files, Enabled = enabled, Gain = gain };
        });
    }

    private void Restore(Entry e) => Edit(p => {
        var shipped = RuleProject.CreateDefault().Presentation;
        if (!p.EventSounds.Remove(e.Key) && !p.Music.Moods.Remove(e.Key)) {
            if (p.Sounds.ContainsKey(e.Key)) p.Sounds[e.Key] = shipped.Sounds[e.Key];
            else if (shipped.MachineSounds.TryGetValue(e.Key, out var machine)) p.MachineSounds[e.Key] = machine;
            else p.MachineSounds.Remove(e.Key);
        }
    });

    private static string Title(string file) => Path.GetFileNameWithoutExtension(file).Replace('_', ' ');

    private void Detail()
    {
        if (selected.Key == MusicSettings) { Settings(); return; }
        var (files, enabled, gain) = Read(selected);
        bool several = Several(selected), music = selected.Group == MusicGroup;
        EditorStyle.Title(selected.Name);
        ImGui.PushTextWrapPos();
        EditorStyle.Text(HudTheme.Muted, music ? MusicMoods.All.First(m => m.Key == selected.Key).When + " Ha a lista üres vagy kikapcsolt, a sorban következő érvényes hangulat szól."
            : several ? "Egyszeri hang. Több fájl közül minden alkalommal véletlenszerűen szól egy."
            : "Folyamatosan ismétlődő hang vagy időzített környezeti hang: egy fájl tartozik hozzá.");
        ImGui.PopTextWrapPos();
        if (ImGui.Checkbox("Bekapcsolva", ref enabled)) Write(selected, files, enabled, gain);
        float volume = (float)gain;
        ImGui.SetNextItemWidth(260);
        if (ImGui.SliderFloat("Hangerő", ref volume, 0, 1, "%.2f", ImGuiSliderFlags.AlwaysClamp)) Write(selected, files, enabled, volume);
        if (profile.EventSounds.TryGetValue(selected.Key, out var sound)) {
            float pause = (float)sound.Pause; string key = selected.Key;
            ImGui.SetNextItemWidth(260);
            if (ImGui.SliderFloat("Legalább ennyi idő két megszólalás közt (s)", ref pause, 0, 60, "%.1f", ImGuiSliderFlags.AlwaysClamp)) Edit(p => p.EventSounds[key] = sound with { Pause = Math.Round(pause, 1) });
        }
        if (ImGui.Button("Alapbeállítás visszaállítása")) Restore(selected);
        if (!several) {
            ImGui.SameLine();
            if (EditorStyle.QuietButton("Távolság és időzítés ›", "A finomhangolás a „Hang és animáció” oldalon van.")) context.Navigate(EditorPage.Presentation);
        }
        ImGui.SameLine(); ImGui.BeginDisabled(playing == null); if (ImGui.Button("Leállítás")) StopAudio(); ImGui.EndDisabled();
        if (error != null) EditorStyle.Text(HudTheme.Bad, "Nem játszható le: " + error);

        EditorStyle.Section(music ? "Lejátszási lista" : several ? "Hangok" : "Hang");
        if (files.Length == 0) EditorStyle.Text(HudTheme.Muted, "Nincs hozzárendelve fájl. Válassz egyet lent a könyvtárból.");
        string[] changed = null;
        for (int i = 0; i < files.Length; i++) {
            string file = files[i];
            ImGui.PushID(i);
            if (ImGui.Button(playing == file ? "Szól…" : "Lejátszás")) Play(file, gain);
            if (music) {
                ImGui.SameLine(); ImGui.BeginDisabled(i == 0); if (ImGui.Button("Fel")) changed = Swap(files, i, i - 1); ImGui.EndDisabled();
                ImGui.SameLine(); ImGui.BeginDisabled(i == files.Length - 1); if (ImGui.Button("Le")) changed = Swap(files, i, i + 1); ImGui.EndDisabled();
            }
            ImGui.SameLine(); if (ImGui.Button("Elvesz")) changed = files.Where((_, n) => n != i).ToArray();
            ImGui.SameLine(); ImGui.AlignTextToFramePadding();
            bool there = AudioContent.Exists(AudioContent.Root, file);
            EditorStyle.Text(there ? HudTheme.Parchment : HudTheme.Bad, Title(file) + (there ? "" : "  (nincs meg a fájl)"));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(file);
            ImGui.PopID();
        }
        if (changed != null) Write(selected, changed, enabled, gain);
        else Library(files, enabled, gain, several, music);
    }

    private static string[] Swap(string[] files, int a, int b) { var next = (string[])files.Clone(); (next[a], next[b]) = (next[b], next[a]); return next; }

    private void Library(string[] files, bool enabled, double gain, bool several, bool music)
    {
        EditorStyle.Section(several ? "Hozzáadás a könyvtárból" : "Csere a könyvtárból");
        if (library == null)
            try { library = ContentLibrary.Files(ContentGroup.Sounds, ContentFiles.Root).Concat(ContentLibrary.OwnSounds()).ToArray(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { library = Array.Empty<string>(); error = e.Message; }
        if (ImGui.Button("Újraolvasás")) library = null;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("A könyvtárba másolt új fájlok megjelenítése. A zenéket a sound_fx/Music mappába tedd, WAV formátumban.");
        ImGui.SameLine();
        string wanted = EditorStyle.Search("##sounds-files", music ? "Keresés a zenék között" : "Keresés név vagy mappa szerint", ref fileFilter);
        ImGui.BeginChild("sounds-library");
        foreach (string file in library ?? Array.Empty<string>()) {
            if (music != file.Contains("/Music/", StringComparison.Ordinal) || files.Contains(file)) continue;
            string shown = file.StartsWith(ContentFiles.Library, StringComparison.Ordinal) ? file[(ContentFiles.Library.Length + ContentFiles.Sounds.Length + 1)..] : file;
            if (wanted.Length > 0 && !shown.Replace('_', ' ').Contains(wanted.Replace('_', ' '), StringComparison.OrdinalIgnoreCase)) continue;
            ImGui.PushID(file);
            if (ImGui.SmallButton(playing == file ? "Szól…" : "Lejátszás")) Play(file, gain);
            ImGui.SameLine();
            if (ImGui.SmallButton(several ? "Hozzáad" : "Ez legyen")) Write(selected, several ? files.Append(file).ToArray() : new[] { file }, enabled, gain);
            ImGui.SameLine(); EditorStyle.Text(HudTheme.Parchment, shown);
            ImGui.PopID();
        }
        ImGui.EndChild();
    }

    private void Settings()
    {
        var music = profile.Music;
        EditorStyle.Title("Háttérzene");
        ImGui.PushTextWrapPos();
        EditorStyle.Text(HudTheme.Muted, "Hangulatonként külön lejátszási lista szól. Fentről lefelé az első érvényes hangulat nyer: dráma, vihar, eső, majd az évszak.");
        ImGui.PopTextWrapPos();
        bool enabled = music.Enabled, shuffle = music.Shuffle;
        if (ImGui.Checkbox("Szól háttérzene", ref enabled)) Edit(p => p.Music = p.Music with { Enabled = enabled });
        if (ImGui.Checkbox("Véletlen sorrend", ref shuffle)) Edit(p => p.Music = p.Music with { Shuffle = shuffle });
        Slider("Hangerő", music.Gain, 1, "%.2f", v => p => p.Music = p.Music with { Gain = v });
        Slider("Áttűnés (s)", music.Fade, 30, "%.1f", v => p => p.Music = p.Music with { Fade = v });
        Slider("Csend két szám közt (s)", music.Gap, 120, "%.0f", v => p => p.Music = p.Music with { Gap = v });
        Slider("Egy szám legalább ennyit szól (s)", music.MinimumPlay, 300, "%.0f", v => p => p.Music = p.Music with { MinimumPlay = v });
        EditorStyle.Text(HudTheme.Muted, "A dráma a legkisebb játékidőt nem várja meg. A játékos saját hangerőit a játék Környezet ablakában állíthatja.");
        EditorStyle.Section("Listák");
        if (EditorStyle.BeginFacts("music-moods")) {
            foreach (var (key, name, _, _) in MusicMoods.All) {
                var mood = music.Mood(key);
                EditorStyle.Fact(name, !mood.Enabled ? "kikapcsolva" : mood.Tracks.Length == 0 ? "üres" : string.Join(", ", mood.Tracks.Select(Title)));
            }
            ImGui.EndTable();
        }

        void Slider(string label, double value, float most, string format, Func<double, Action<PresentationBindings>> change)
        {
            float v = (float)value;
            ImGui.SetNextItemWidth(260);
            if (ImGui.SliderFloat(label, ref v, 0, most, format, ImGuiSliderFlags.AlwaysClamp)) Edit(change(Math.Round(v, 2)));
        }
    }

    public void Dispose() => StopAudio();
}
