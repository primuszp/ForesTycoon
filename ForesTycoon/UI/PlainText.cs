using ImGuiNET;
using NVec4 = System.Numerics.Vector4;

namespace ForesTycoon;

/// <summary>ImGui's text calls read their argument as a printf format, so a "85%-a" in it prints garbage. Text put together at run time goes through here.</summary>
internal static class PlainText
{
    private static string Literal(string text) => text?.Replace("%", "%%") ?? "";
    internal static void Wrapped(string text) => ImGui.TextWrapped(Literal(text));
    internal static void Colored(NVec4 colour, string text) => ImGui.TextColored(colour, Literal(text));
    internal static void Disabled(string text) => ImGui.TextDisabled(Literal(text));
    internal static void Bullet(string text) => ImGui.BulletText(Literal(text));
    internal static void Tooltip(string text) => ImGui.SetTooltip(Literal(text));
}
