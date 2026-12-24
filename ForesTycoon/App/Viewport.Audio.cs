using System;
using System.Globalization;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;

namespace ForesTycoon;

sealed partial class Viewport
{
    private readonly WorldScenePresenter presenter = new(keepAudioCurrent: true, playsMusic: true);
    private bool audioLevelsRead;
    private static string AudioLevelsFile => DisplayPreference.PathFor("audio-levels.txt");

    private void DrawAudioControls()
    {
        if (ImGui.CollapsingHeader("Hangok és zene")) DrawAudioLevels();
    }

    private void DrawAudioLevels()
    {
        var audio = presenter.Audio;
        if (!audio.Available) { ImGui.TextDisabled("Nincs telepített hangcsomag vagy hangeszköz."); return; }
        bool changed = ImGui.Checkbox("Némítás", ref audio.Muted);
        Level("Fő hangerő", ref audio.Master);
        Level("Zene", ref audio.Music);
        Level("Események és kezelés", ref audio.Effects);
        Level("Környezet és gépek", ref audio.Ambience);
        Level("Vadállatok", ref audio.Wildlife);
        if (audio.NowPlaying is { } now)
            ImGui.TextDisabled($"{MusicMoods.All.First(m => m.Key == now.Mood).Name}: {Path.GetFileNameWithoutExtension(now.Track).Replace('_', ' ')}");
        if (changed && RememberDisplayPreferences) SaveAudioLevels();

        void Level(string label, ref float value)
        {
            ImGui.SliderFloat(label, ref value, 0, 1, "%.2f");
            changed |= ImGui.IsItemDeactivatedAfterEdit();
        }
    }

    private void SaveAudioLevels()
    {
        var a = presenter.Audio;
        try {
            RuleProject.WriteAtomic(AudioLevelsFile, string.Join(' ', new[] { a.Muted ? 1 : 0, a.Master, a.Music, a.Effects, a.Ambience, a.Wildlife }
                .Select(v => v.ToString("0.###", CultureInfo.InvariantCulture))));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine("Audio levels not saved: " + e.Message); }
    }

    /// <summary>The player's own levels, once per session; a missing or damaged file keeps the shipped ones.</summary>
    private void ReadAudioLevels()
    {
        if (audioLevelsRead) return;
        audioLevelsRead = true;
        if (!RememberDisplayPreferences) return;
        try {
            if (!File.Exists(AudioLevelsFile)) return;
            var values = File.ReadAllText(AudioLevelsFile).Split(' ')
                .Select(t => float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v is >= 0 and <= 1 ? v : -1).ToArray();
            if (values.Length != 6 || values.Contains(-1)) return;
            var a = presenter.Audio;
            a.Muted = values[0] > 0; (a.Master, a.Music, a.Effects, a.Ambience, a.Wildlife) = (values[1], values[2], values[3], values[4], values[5]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
