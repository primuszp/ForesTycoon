using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ForesTycoon;

/// <summary>Host IO only. A file change becomes one validated journal command, never an unscheduled world mutation.</summary>
internal sealed class RuleProjectLink
{
    private readonly string path;
    private readonly Guid sessionId = Guid.NewGuid();
    private (SetRuleProjectCommand Command, string Revision) pendingApplication;
    private string appliedRevision, attemptedRevision, applicationError;
    private ulong? appliedTick;
    private double statusRefresh;
    private string installed;
    private (string Text, string Revision) lastRead;
    private readonly bool backgroundFileReads;
    private Task<(string Text, string Revision)> reading;
    private TerrainMap lastMap;
    private double poll, publish;
    private string rejectedJson;
    private readonly bool adoptRunning;
    private Task<string> exportSerialization;
    private Task exportWriting;
    private bool exportCapturing;
    private bool exportRequested;
    private TerrainMap exportMap;
    internal bool ExportPending => exportCapturing || exportSerialization != null || exportWriting != null;
    internal string Error { get; private set; }
    internal string Path => path;
    internal RuleProjectLink(string path = null, bool adoptRunning = false, bool backgroundFileReads = false) {
        // adoptRunning: the world already runs its scene's rules; only projects published after it started replace them.
        this.adoptRunning = adoptRunning;
        this.backgroundFileReads = backgroundFileReads;
        this.path = System.IO.Path.GetFullPath(path ?? RuleProject.DefaultPath);
    }
    internal void Poll(GameWorld world, double elapsed, bool allowAutomaticWorldExport = true)
    {
        if (lastMap != world.Map) BeginMap(world.Map, null);
        ObserveApplication(world);
        PollProject(world, elapsed, allowAutomaticWorldExport);
        PublishStatus(elapsed);
    }

    private void BeginMap(TerrainMap map, string observedPublication)
    {
        // An outstanding sample belongs to the previous map's publication epoch.
        if (reading != null) {
            _ = reading.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            reading = null;
        }
        lastMap = map;
        installed = observedPublication;
        poll = publish = statusRefresh = 0;
        pendingApplication = default;
        appliedRevision = attemptedRevision = applicationError = rejectedJson = null;
        appliedTick = null;
    }

    internal void ResumeCheckpoint(GameWorld world)
    {
        // The file seen before loading belongs to the previous session. A later editor publication
        // still has to pass the ordinary revision, validation and journal checks.
        BeginMap(world.Map, lastRead.Text ?? installed);
        Error = null;
    }

    private bool TryReadPublication()
    {
        if (!backgroundFileReads || lastRead.Text == null) {
            lastRead = ReadIfChanged(lastRead);
            return true;
        }
        if (reading == null) {
            var previous = lastRead;
            reading = Task.Run(() => ReadIfChanged(previous));
        }
        if (!reading.IsCompleted) return false;
        var completed = reading;
        reading = null;
        lastRead = completed.GetAwaiter().GetResult();
        return true;
    }

    // Each worker observes only the file. The host thread alone validates and applies
    // published commands. Content hashing also detects equal-length, equal-timestamp edits.
    private (string Text, string Revision) ReadIfChanged((string Text, string Revision) previous) =>
        previous.Text != null && RuleProjectFile.Revision(path) == previous.Revision ? previous : RuleProjectFile.Read(path);

    private void PollProject(GameWorld world, double elapsed, bool allowAutomaticWorldExport)
    {
        PollExport(world);
        if (world.BoundaryPending) return;
        if (world.ForegroundPending || pendingApplication.Command != null) return;
        poll -= Math.Max(0, elapsed); publish -= Math.Max(0, elapsed);
        if (poll <= 0 || reading?.IsCompleted == true) {
            poll = .5;
            try {
                if (File.Exists(path + ".world.request")) {
                    File.Delete(path + ".world.request"); exportRequested = true;
                }
                if (TryReadPublication()) ProcessPublication(world);
            } catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException) {
                Error = applicationError = e.Message;
                statusRefresh = 0;
            }
        }
        // Capturing the entire object catalog owns a world boundary. Never do that periodically
        // during gameplay: it stalls every simulated animation, even when no editor is open.
        if ((exportRequested || allowAutomaticWorldExport && publish <= 0) && !ExportPending && !world.ForegroundPending && !world.BoundaryPending) {
            publish = 3;
            exportRequested = false;
            exportCapturing = true; exportMap = world.Map;
            world.RequestRuleWorldExport("Futó játék", Error, task => { exportCapturing = false; exportSerialization = task; });
        }
    }

    private void ProcessPublication(GameWorld world)
    {
        string json = lastRead.Text;
        if (json == null) {
            var runningProject = world.RuleProjectDocument;
            json = runningProject.ToJson();
            RuleProjectFile.Write(path, json, expected: null);
            installed = json;
            RecordApplied(runningProject.ContentRevision(), world.SimulationTick);
        }
        if (installed == null && adoptRunning) installed = json;
        if (json == installed) {
            if (applicationError != null) statusRefresh = 0;
            Error = applicationError = rejectedJson = null;
        }
        if (json != installed && json != rejectedJson) {
            attemptedRevision = applicationError = null;
            RuleProject project;
            // A project the game cannot run is reported once and kept out; the running rules continue.
            try {
                project = RuleProject.FromJson(json);
                attemptedRevision = project.ContentRevision();
                GameWorld.ValidateRuleProject(project);
            }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException) { rejectedJson = json; throw; }
            var command = world.QueueRuleProject(project);
            pendingApplication = (command, attemptedRevision);
            installed = json; rejectedJson = null;
            Error = null;
        }
    }

    private void ObserveApplication(GameWorld world)
    {
        if (pendingApplication.Command?.AppliedTick is ulong tick && !world.BoundaryPending) {
            RecordApplied(pendingApplication.Revision, tick);
            pendingApplication = default;
        }
    }

    private void RecordApplied(string revision, ulong tick)
    {
        appliedRevision = revision;
        appliedTick = tick;
        statusRefresh = 0;
    }

    private void PublishStatus(double elapsed)
    {
        statusRefresh -= Math.Max(0, elapsed);
        if (statusRefresh > 0) return;

        statusRefresh = 3;
        try {
            new RuleProjectStatus(sessionId, appliedRevision, appliedTick,
                applicationError == null ? null : attemptedRevision, applicationError, DateTimeOffset.UtcNow).Write(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Error = error.Message; }
    }

    private void PollExport(GameWorld world)
    {
        if (exportCapturing && !ReferenceEquals(exportMap, world.Map)) exportCapturing = false;
        if (exportWriting?.IsCompleted == true) {
            try { exportWriting.GetAwaiter().GetResult(); }
            catch (Exception e) { Error = e.Message; }
            exportWriting = null;
        }
        if (exportSerialization?.IsCompleted == true) {
            try {
                string json = exportSerialization.GetAwaiter().GetResult();
                if (ReferenceEquals(exportMap, world.Map))
                    exportWriting = Task.Run(() => RuleProject.WriteAtomic(path + ".world.json", json));
            }
            catch (Exception e) { Error = e.Message; }
            exportSerialization = null;
        }
    }
}
