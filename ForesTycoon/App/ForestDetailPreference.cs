using System;
using System.IO;

namespace ForesTycoon
{
    internal enum TerrainGeneration { Classic, Curved }

    internal static class DisplayPreference
    {
        internal static string PathFor(string file) => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForesTycoon", file);
        internal static string TerrainFile => PathFor("terrain-generation.txt");
        internal static string ForestDetailFile => PathFor("forest-detail.txt");

        internal static T Read<T>(string path, T fallback) where T : struct, Enum
        {
            try {
                if (!File.Exists(path)) return fallback;
                return Enum.TryParse(File.ReadAllText(path).Trim(), out T mode) && Enum.IsDefined(mode) ? mode : fallback;
            }
            catch (IOException) { return fallback; }
            catch (UnauthorizedAccessException) { return fallback; }
        }

        internal static bool Save<T>(string path, T mode) where T : struct, Enum
        {
            try { ForesTycoon.Rules.RuleProject.WriteAtomic(path, mode.ToString()); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
