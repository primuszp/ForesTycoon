namespace ForesTycoon
{
    internal enum YearOutcome { Fine, Warned, Bankrupt }

    /// <summary>
    /// Money feeding back into the world: new investment needs funds within the credit line, and the sale price follows a
    /// tunable (formula-driven) market factor. The prices follow the pacing measured with --measure-estate-year.
    /// </summary>
    internal static class Economy
    {
        internal const double UnlimitedCredit = 1e9;
        /// <summary>A sawmill, an access road and the fleet's costs until the first sale, with room for one mistake.</summary>
        internal const double StartingCredit = 30000;
        internal const string NoFunds = "Nincs fedezet: az egyenleg elérte a hitelkeretet. Előbb adj el faanyagot.";

        /// <summary>The player and the rivals alike: at or beyond the credit line at a year close is a warning the first time, bankruptcy the next.</summary>
        internal static YearOutcome JudgeYear(bool warned, double balance, double creditLimit) =>
            balance > -creditLimit ? YearOutcome.Fine : warned ? YearOutcome.Bankrupt : YearOutcome.Warned;
    }
}
