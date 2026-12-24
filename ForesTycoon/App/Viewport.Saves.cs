using System;
using System.IO;

namespace ForesTycoon
{
    // The estate's session and its saves: named slots, the monthly autosave and what counts as unsaved progress.
    partial class Viewport
    {
        private EstateSession session = new();
        private (SaveKind Kind, string Name) saving;
        private string loadingFile;
        private ulong? savedTick;
        private bool autosave = true, yearReviews = true;
        private long autosaveMonth = -1;

        private static string SaveDirectory => Path.GetDirectoryName(SaveGamePath.Default);

        private double ForestYears => world.Environment is { } environment ? environment.Time / environment.ForestYearSeconds : 0;

        /// <summary>The simulation has stepped since the last save, load or new world.</summary>
        private bool HasUnsavedProgress => world != null && savedTick is ulong saved && world.SimulationTick != saved;

        private void AutosaveIfDue()
        {
            if (!isLoaded || world?.Environment == null || worldLoad.Pending) return;
            savedTick ??= world.SimulationTick;   // the first frame of a started estate has nothing to lose
            if (!plainLaunch || !autosave || smokeTestFrameLimit.HasValue) return;
            long month = new ForesTycoon.Ecology.ForestWorkCalendar(ForestYears).Day / 30;
            if (autosaveMonth < 0) { autosaveMonth = month; return; }
            if (month == autosaveMonth) return;
            autosaveMonth = month;
            Save(SaveKind.Auto);
        }
    }
}
