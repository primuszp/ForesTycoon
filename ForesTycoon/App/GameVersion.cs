using System.Reflection;

namespace ForesTycoon;

/// <summary>The game's version as set in Directory.Build.props: the menu shows it and the package is named by it.</summary>
internal static class GameVersion
{
    internal static string Text { get; } = (typeof(GameVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];
}
