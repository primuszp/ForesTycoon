using System;
using System.IO;
using System.Text.Json;

namespace ForesTycoon.Rules;

/// <summary>Identifies the algorithms built into the running application for project and save compatibility.</summary>
public static class AlgorithmRuntimeManifest
{
    public const string FileName = "algorithm-runtime.json";

    public static AlgorithmGraphReference CurrentReference
    {
        get {
            string path = Path.Combine(AppContext.BaseDirectory, FileName);
            return File.Exists(path) ? JsonSerializer.Deserialize<AlgorithmGraphReference>(File.ReadAllText(path)) : null;
        }
    }

    public static string CurrentRevision => CurrentReference?.Revision ?? "";
}
