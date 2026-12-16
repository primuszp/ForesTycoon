using System.Linq;

namespace ForesTycoon;

/// <summary>Where a compartment stands in the management loop: what blocks it, or what it needs next.</summary>
internal enum CompartmentState { NoRoad, TooFar, Working, NeedsSurvey, Due, Resting }

partial class SimulationWorld
{
    /// <summary>The forester's recommendation from the compartment's last survey (the annual survey keeps it current).</summary>
    internal StandRecommendation DueWork(ForestCompartment parcel)
    {
        var l = Logistics;
        var history = l.SurveysOf(parcel.Number);
        bool fenced = l.FencedCompartments.Contains(parcel.Number);
        return StandForecast.Recommend(history.Count > 0 ? history[^1] : null, fenced, fenced && l.FenceDamage(parcel.Number) > .3,
            parcel.Tiles.Any(t => forest.TryGetPlantation(t, out _)));
    }

    /// <summary>Blocking conditions first (road, office reach, running work), then what the stand asks for.</summary>
    internal CompartmentState StateOf(ForestCompartment parcel, StandRecommendation due)
    {
        var l = Logistics;
        var access = l.AccessOf(parcel);
        if (access.Entrance < 0) return CompartmentState.NoRoad;
        if (l.SupervisionActive && access.Link == CompartmentLink.TooFar) return CompartmentState.TooFar;
        if (l.Sites.Any(s => s.CompartmentNumber == parcel.Number)) return CompartmentState.Working;
        if (l.SurveysOf(parcel.Number).Count == 0) return CompartmentState.NeedsSurvey;   // no data, no advice
        if (due.Work != null) return CompartmentState.Due;
        return CompartmentState.Resting;
    }
}
