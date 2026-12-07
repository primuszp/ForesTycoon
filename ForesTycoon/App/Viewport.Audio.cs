using ImGuiNET;

namespace ForesTycoon;

sealed partial class Viewport
{
    private readonly WorldScenePresenter presenter = new(keepAudioCurrent: true);

    private void DrawAudioControls()
    {
        if (!ImGui.CollapsingHeader("Környezeti hangok")) return;
        if (!presenter.Audio.Available) { ImGui.TextDisabled("Nincs telepített hangcsomag vagy hangeszköz."); return; }
        ImGui.Checkbox("Némítás", ref presenter.Audio.Muted);
        ImGui.SliderFloat("Fő hangerő", ref presenter.Audio.Master, 0, 1, "%.2f");
        ImGui.SliderFloat("Környezet és gépek hangereje", ref presenter.Audio.Ambience, 0, 1, "%.2f");
        ImGui.SliderFloat("Vadállatok hangereje", ref presenter.Audio.Wildlife, 0, 1, "%.2f");
    }
}
