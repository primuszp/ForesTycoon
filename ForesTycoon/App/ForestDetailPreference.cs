using System;
using System.IO;

namespace ForesTycoon
{
    internal static class ForestDetailPreference
    {
        internal static ForestDetailMode Read(string path = null) =>
            DisplayPreference.Read(path ?? DisplayPreference.PathFor("forest-detail.txt"), ForestDetailMode.Adaptive);
        internal static bool Save(ForestDetailMode mode, string path = null) =>
            DisplayPreference.Save(path ?? DisplayPreference.PathFor("forest-detail.txt"), mode);
    }

    internal enum TerrainGeneration { Classic, Curved }

    internal static class DisplayPreference
    {
        internal static string PathFor(string file) => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForesTycoon", file);
        internal static string TerrainFile => PathFor("terrain-generation.txt");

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
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(temporary, mode.ToString());
                File.Move(temporary, path, overwrite: true);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            finally {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
