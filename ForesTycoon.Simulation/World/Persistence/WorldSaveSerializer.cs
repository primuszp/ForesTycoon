using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ForesTycoon
{
    static class WorldSaveSerializer
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };

        public static void Write(Stream destination, WorldSaveData save)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (save == null) throw new ArgumentNullException(nameof(save));
            save.Validate();
            JsonSerializer.Serialize(destination, save, Options);
        }

        public static WorldSaveData Read(Stream source, bool importLegacyJournal = false)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            WorldSaveData save = JsonSerializer.Deserialize<WorldSaveData>(source, Options)
                ?? throw new InvalidDataException("The save file is empty or invalid.");
            if ((save.Version, save.RuntimeRulesVersion) is (20, "forestycoon-simulation/2026-12-19.1") or (21, "forestycoon-simulation/2026-12-27.1") or (21, "forestycoon-simulation/2026-12-28.1") or (21, "forestycoon-simulation/2026-12-28.2") or (21, "forestycoon-simulation/2026-12-31.1") or (21, "forestycoon-simulation/2027-01-01.1") or (21, "forestycoon-simulation/2027-01-01.2")) {
                if (!importLegacyJournal && (save.Checkpoint == null || save.Checkpoint.Tick != save.Tick))
                    throw new NotSupportedException("A régi parancsnapló külön importálható a --import-legacy-save paranccsal. Az új szabályok miatt az eredmény eltérhet.");
                // The numbers of the skidder without a crew; what the player set himself stays.
                if (save.RuntimeRulesVersion is not ("forestycoon-simulation/2026-12-31.1" or "forestycoon-simulation/2027-01-01.1" or "forestycoon-simulation/2027-01-01.2") && save.Checkpoint?.Tuning is { } tuning) {
                    if (tuning.GetValueOrDefault("SkidderCapacity") == 2.5) tuning.Remove("SkidderCapacity");
                    if (tuning.GetValueOrDefault("SkidderHourCost") == .1) tuning.Remove("SkidderHourCost");
                }
                // The plant prices of before the career, likewise.
                if (save.Checkpoint?.Behaviors is { } behaviors) {
                    var defaults = WorldBehaviorPolicy.DefaultDocument();
                    void Renew(string hook, Func<BehaviorGraph, bool> old)
                    {
                        int at = behaviors.Graphs.FindIndex(g => g.Hook == hook && g.ObjectId == null && !g.Disabled && old(g));
                        if (at >= 0) behaviors.Graphs[at] = defaults.Graphs.Find(g => g.Hook == hook && g.ObjectId == null);
                    }
                    Renew("industry.payout", g => g.Output == "n8" && g.Nodes.Where(n => n.Operation == BehaviorOperation.Constant).Select(n => n.Value).SequenceEqual([2, 8, 4]));
                    Renew("industry.purchaseCost", g => g.Nodes.Count == 1 && g.Nodes[0].Key == "cargo.units" || g.Nodes.Exists(n => n.Id == "coal" && n.Value == 70));   // coal at half the price of its power
                }
                save = new WorldSaveData {
                    Checkpoint = save.Checkpoint, Tick = save.Tick, Commands = save.Commands,
                    Terrain = save.Terrain, Climate = save.Climate, SoilModel = save.SoilModel,
                    ForestYearSeconds = save.ForestYearSeconds, TickRate = save.TickRate
                };
            }
            else if (importLegacyJournal)
                throw new NotSupportedException("Csak ismert régi mentés importálható.");
            save.Validate();
            return save;
        }
    }

    static class SaveGamePath
    {
        public static string Default
        {
            get
            {
                // A play test keeps its saves beside its pictures: the player's own are not touched.
                string directory = Environment.GetEnvironmentVariable("FORESTYCOON_PLAY_DIR") is { Length: > 0 } play ? play : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForesTycoon");
                Directory.CreateDirectory(directory);
                return Path.Combine(directory, "quicksave.json");
            }
        }
    }
}
