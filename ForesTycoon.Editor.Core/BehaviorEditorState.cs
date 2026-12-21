#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor.Core;

/// <summary>Owns behavior drafts and validation; the document owns the history. It has no dependency on a UI or a sandbox clock.</summary>
internal sealed class BehaviorEditorState
{
    private readonly EditorBuffer<BehaviorModel> buffer = new(new(), model => model.ToJson(), BehaviorModel.FromJson);
    private Func<string, double> read = _ => 0;
    private long validatedVersion = -1;
    internal BehaviorModel Draft => buffer.Value;
    /// <summary>Grows on every change and replacement, layout drags included; readers compare it instead of copying the draft.</summary>
    internal long Version { get; private set; }
    internal BehaviorHook[] Hooks { get; private set; } = WorldBehaviorPolicy.Hooks;
    internal HashSet<string> NamedKeys { get; private set; } = new(SimulationWorld.RuleWorldFields);
    internal CompiledBehaviorModel? Compiled { get; private set; }
    internal string? Error { get; private set; }
    internal BehaviorGraphEditor Graphs { get; }
    internal BehaviorControllerEditor Controllers { get; }
    internal event Action? Changing;
    internal event Action? Replaced;
    private readonly Action<string, Action> execute;

    /// <param name="execute">Records a named step and rolls it back when it fails; without a document the change just runs.</param>
    internal BehaviorEditorState(Action<string, Action>? execute = null)
    {
        this.execute = execute ?? ((_, change) => change());
        Graphs = new(this); Controllers = new(this);
        buffer.Changing += () => { Version++; Changing?.Invoke(); };
        buffer.Replaced += () => { Version++; ClearValidation(); Replaced?.Invoke(); };
    }

    internal void Configure(BehaviorHook[] hooks, HashSet<string> keys, Func<string, double> reader)
    {
        if (!NamedKeys.SetEquals(keys) || !Hooks.SequenceEqual(hooks)) {
            Hooks = (BehaviorHook[])hooks.Clone(); NamedKeys = new(keys); ClearValidation();
        }
        // Compiled expressions read through this indirection, so switching the value source needs no recompilation.
        read = reader;
    }

    internal BehaviorModel Capture() => buffer.Capture();
    internal void LoadDraft(BehaviorModel value) => buffer.Load(value);
    internal void Load(BehaviorModel value)
    {
        _ = new CompiledBehaviorModel(value, Hooks, NamedKeys, key => read(key));
        var copy = value.Clone(); copy.Version = 3; buffer.Load(copy);
    }
    internal void Edit(string summary, Action change) => execute(summary, () => { change(); buffer.Touch(); });

    internal RuleTemplate Instantiate(RuleTemplate template, ulong? objectId)
    {
        // Clone and check the template before changing the draft or discarding the redo history.
        var instance = AuthoringOperations.PrepareInstance(template, objectId);
        Edit("sablon beillesztése", () => AuthoringOperations.InstallInstance(Draft, instance)); return instance;
    }

    internal void Validate()
    {
        // A layout drag announces itself through Changing as well, so the version covers every mutation.
        if (validatedVersion == Version) return;
        validatedVersion = Version;
        try { Compiled = new(Draft, Hooks, NamedKeys, key => read(key)); Error = null; }
        catch (Exception error) { Compiled = null; Error = error.Message; }
    }

    private void ClearValidation() { validatedVersion = -1; Compiled = null; Error = null; }
}
