using System;

namespace ForesTycoon.Ecology;

// The game year opens in spring. March is month 1 of the simulation and month 3 on the calendar.
internal readonly record struct ForestWorkCalendar(double ForestYear)
{
    // Thirty equal operational days per month keep shift boundaries aligned with simulation months.
    internal long Day => (long)Math.Floor(ForestYear * 360 + 1e-8);
    internal long YearNumber => Day / 360 + 1;
    internal int Month => (int)((Day / 30 + 2) % 12) + 1;
    internal int DayOfMonth => (int)(Day % 30) + 1;
    internal bool EvenShift => Day % 2 == 0;
    internal bool Allows(ForesTycoon.Rules.GameplayProgram rules, string hook) => rules.Evaluate(hook, Month) >= .5;
}
