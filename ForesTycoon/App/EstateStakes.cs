using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

internal enum YearOutcome { Fine, Warned, Bankrupt }

/// <summary>What the yearly review shows: the closed year's figures and what they mean for the estate.</summary>
internal sealed record YearReview(long Year, double Income, double Spent, double Balance, double Delivered, double PlantedHectares,
    double? StockChange, int GoalsReached, int Goals, YearOutcome Outcome, bool Completed, string Verdict, double CreditLimit,
    double OpeningDensity = 0, double HaulProfit = 0, double ExtractionMetres = 0)
{
    /// <summary>What both estates of a contest are worth.</summary>
    internal string Standings { get; init; }
    /// <summary>Set when this year close decided the contest.</summary>
    internal bool? Won { get; init; }
}

/// <summary>The stakes of an estate, decided at each year close. The simulation knows nothing of them.</summary>
internal static class EstateStakes
{
    /// <summary>A year close is judged once, even when a save made around it is loaded again.</summary>
    internal static bool Due(EstateSession session, long closedYear) => closedYear > session.StakesYear;

    /// <summary>At or beyond the credit line at a year close: a warning the first time, bankruptcy the next. Free play never warns.</summary>
    internal static (EstateSession Session, YearOutcome Outcome) AtYearClose(EstateSession session, double balance, double creditLimit)
    {
        if (session.FreePlay) return (session, YearOutcome.Fine);
        if (balance > -creditLimit) return (session with { Warned = false }, YearOutcome.Fine);
        return session.Warned ? (session, YearOutcome.Bankrupt) : (session with { Warned = true }, YearOutcome.Warned);
    }

    /// <summary>Shown once: the scene has missions and every one is reached at this year close.</summary>
    internal static (EstateSession Session, bool Completed) Completion(EstateSession session, IReadOnlyList<MissionState> missions)
    {
        bool completed = !session.CompletedShown && missions.Count > 0 && missions.All(state => state == MissionState.Reached);
        return (completed ? session with { CompletedShown = true } : session, completed);
    }

    internal static string Verdict(int reached, int goals, double balanceChange, YearOutcome outcome) => outcome switch {
        YearOutcome.Bankrupt => "A birtok csődbe ment: két egymást követő évzáráskor is a hitelkereten állt.",
        YearOutcome.Warned => "Az egyenleg elérte a hitelkeretet. Ha a következő évzáráskor is ott áll, a birtok csődbe megy.",
        _ when goals > 0 && reached == goals => balanceChange >= 0 ? "Kiváló év: minden cél teljesült, és a birtok gyarapodott." : "Minden cél teljesült, de a birtok többet költött, mint amennyit keresett.",
        _ when goals > 0 && reached * 2 >= goals => balanceChange >= 0 ? "Jó év: a célok többsége teljesült, a mérleg pozitív." : "A célok többsége teljesült, de a mérleg negatív.",
        _ when balanceChange >= 0 => goals > 0 ? "A mérleg pozitív, de a célok nagy része elmaradt." : "Nyereséges év.",
        _ => goals > 0 ? "Nehéz év: a célok nagy része elmaradt, és a birtok veszteséges volt." : "Veszteséges év."
    };
}
