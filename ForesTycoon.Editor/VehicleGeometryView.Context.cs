using System;
using ForesTycoon.Rules;
namespace ForesTycoon.Editor;
internal sealed record VehicleGeometryContext(EditorTuning Tuning, VehicleGeometryUiState Ui,
    Func<GameRuleCatalog> Catalog, Action<string, double> SetValue, Action<GameWorld> EnsureCatalog,
    Action<GameWorld, Func<string, bool>> DrawTuning, Action<string, Action> Batch,
    Func<ForesTycoon.Editor.Core.RuleUsage> Usage, Action<string> OpenUser,
    Func<RuleProject> Draft, Func<string> Revision,
    Func<Action<PresentationBindings>, bool> EditPresentation);
internal sealed partial class VehicleGeometryView(VehicleGeometryContext context) : IDisposable;
