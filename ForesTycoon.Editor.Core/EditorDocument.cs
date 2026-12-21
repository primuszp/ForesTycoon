#nullable enable
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor.Core;

/// <summary>The authored state and its revision cache. UI selection and runtime state do not belong here.</summary>
internal sealed class EditorDocument
{
    internal string Name { get; set; } = "ForesTycoon szabályrendszer";
    internal WorldScenario? World { get; set; }
    internal PresentationBindings Presentation { get; set; } = new();
    internal EditorTuning Tuning { get; } = new();
    internal RuleAuthoring Authoring { get; set; } = new();
    internal BehaviorEditorState Behaviors { get; }
    internal DynamicsEditorState Dynamics { get; }
    internal RuleBookEditor RuleBook { get; }
    internal EditorDocumentHistory History { get; }
    internal EditorSceneCommands Scene { get; }
    internal EditorAuthoringCommands Library { get; }
    internal AlgorithmGraphReference? Algorithms { get; set; }
    internal List<WorldRule> Rules { get; set; } = new();
    internal List<RuleFieldDefinition> Fields { get; set; } = new();
    internal List<string> RemovedStarters { get; set; } = new();
    internal long Version { get; private set; }
    private string? revision;
    private string? previewMapKey, previewLookKey;

    internal EditorDocument()
    {
        void Execute(string summary, Action change) => History!.Execute(summary, change);
        Behaviors = new(Execute);
        Dynamics = new(CurrentProject, Execute);
        RuleBook = new(this);
        History = new(this);
        Scene = new(this);
        Library = new(this);
        Tuning.Changed += Invalidate;
        Behaviors.Changing += Invalidate; Behaviors.Replaced += Invalidate;
        Dynamics.Changing += Invalidate; Dynamics.Replaced += Invalidate;
    }

    internal void EditAuthoring(Action<RuleAuthoring> change) => History.Execute("sablontár módosítása", () => { change(Authoring); Invalidate(); });

    internal void Invalidate()
    {
        Version++;
        revision = null;
        previewMapKey = previewLookKey = null;
    }

    internal void Load(RuleProject project)
    {
        var copy = project.Clone();
        // Validate tuning before replacing any authored state.
        _ = GameTuning.FromOverrides(copy.Tuning);
        _ = new PresentationProfile(copy.Presentation);
        Presentation = copy.Presentation.Clone();
        Name = copy.Name; World = copy.World; Authoring = copy.Authoring ?? new();
        Tuning.Replace(copy.Tuning);
        Algorithms = copy.Algorithms; Rules = copy.Rules; Fields = copy.Fields; RemovedStarters = copy.RemovedStarters;
        Behaviors.LoadDraft(copy.Behaviors); Dynamics.Load(copy.Dynamics);
        Invalidate();
        History.Reset();
    }

    internal string Revision() => revision ??= RevisionOf(CurrentProject());

    internal string PreviewMapKey() => previewMapKey ??= World == null
        ? new RuleProject().ToJson()
        : EditorDocumentHistory.MapPart(new RuleProject { World = World }.ToJson());

    /// <summary>The scene parts the running world takes over without a rebuild; <see cref="EditorDocumentHistory.MapPart"/> leaves them out.</summary>
    internal string PreviewLookKey() => previewLookKey ??= World == null ? "" : JsonSerializer.Serialize(new {
        World.Missions, World.Springs, World.GroundMaterials, World.ProfileScale, World.ElevationZones, World.Biomes,
        Horizons = World.SoilTypes.ConvertAll(s => s.Horizons) });

    internal RuleProject Capture() => CurrentProject().Clone();

    // Borrowed for synchronous hashing and dependency queries. Captures always clone it.
    private RuleProject CurrentProject()
        => new RuleProject
        {
            Presentation = Presentation,
            Name = Name,
            Tuning = Tuning.Capture(),
            Behaviors = Behaviors.Draft,
            Dynamics = Dynamics.Draft,
            Algorithms = Algorithms,
            Rules = Rules,
            Fields = Fields,
            RemovedStarters = RemovedStarters,
            Authoring = Authoring,
            World = World
        };

    internal static string RevisionOf(RuleProject project) => project.ContentRevision() + ":"
        + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(project.Authoring ?? new()))));

    /// <summary>Only the preview uses the editor's compiled algorithms. The authored document keeps its reference.</summary>
    internal static RuleProject ForSandbox(RuleProject project)
    {
        var sandbox = project.Clone(); sandbox.Algorithms = null; return sandbox;
    }
}
