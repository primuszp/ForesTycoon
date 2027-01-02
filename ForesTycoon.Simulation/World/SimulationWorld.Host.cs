using System.Collections.Generic;

namespace ForesTycoon;

/// <summary>Owner-thread lifetime of an optional view over one world. Both hosts use the same implementation.</summary>
internal interface IWorldScene
{
    bool Attached { get; }
    void VerifyAccess();
    void BindQueries();
    void Attach();
    IEnumerable<int> PrepareWork();
    void ExchangeResources(IWorldScene candidate);
    IEnumerable<int> DisposeWork();
}

partial class SimulationWorld : ISimulationFrameTarget
{
    int ISimulationFrameTarget.ContinueFrameCommands() => ContinueCommands();
    bool ISimulationFrameTarget.ContinueFrameTick(double seconds)
    {
        if (!ContinueUpdate(seconds)) return false;
        ContinueRivals();
        return true;
    }
    bool ISimulationFrameTarget.ForegroundPending => ForegroundPending;
    // Optional host lifecycle hooks. A standalone world never creates presentation resources.
    protected virtual SimulationWorld CreateCandidate(TerrainMap map, double yearSeconds, SoilLandscapeDefinition soils,
        ClimateDefinition climate, Ecosystem preparedEcosystem = null, bool deferRules = false,
        EcologyResponseProgram initialResponses = null, WorldScenario scene = null)
        => new(map, yearSeconds, soils, climate, preparedEcosystem, deferRules, initialResponses, scene);

    protected IWorldScene SceneResources { get; init; }
    private void VerifyPresentationAccess() => SceneResources?.VerifyAccess();

    internal VehicleSystem VehicleState => vehicles;
    internal WorldEffectSystem EffectState => effects;
    protected object SpeciesContext => worldSpecies;
    protected WorldScenario PresentationScene => ruleProjectWorld;
    protected static WorldScenario DefaultPresentationScene => BuiltinZones;
}
