using System;
using System.Collections.Generic;
using ForesTycoon.Ecology;

namespace ForesTycoon;

/// <summary>One forecast year of a stand.</summary>
internal readonly record struct StandForecastPoint(double Year, float MeanHeight, float MeanDiameterCm, float VolumePerHa, float StemsPerHa);

/// <summary>What the forester recommends for a compartment, and why.</summary>
internal readonly record struct StandRecommendation(CompartmentWork? Work, string Title, string Reason, int Urgency);

/// <summary>
/// The yield forecast of a compartment: Chapman–Richards curves H(t) = A·(1 − e^(−k·t))^p for height and diameter,
/// with the species' mature size as asymptote and k fitted through the last survey. Stem number follows a
/// stand-density limit, so the forecast thins itself as the trees grow; volume is a form factor times basal area
/// times height. The thinned branch removes a share of the stems now and lets the remaining trees thicken faster.
/// </summary>
internal static class StandForecast
{
    internal const float HeightShape = 1.3f, DiameterShape = 1.15f, FormFactor = .45f;
    /// <summary>Stand density index: most stems per hectare at 25 cm mean diameter (Reineke).</summary>
    internal const float DensityIndex = 1000, DensityExponent = 1.605f;
    internal const float ThinShare = .25f, ThinRelease = 1.12f;

    internal static float MaxStems(float diameterCm) =>
        diameterCm <= 1 ? float.MaxValue : DensityIndex * MathF.Pow(25 / diameterCm, DensityExponent);

    private static (float Height, float DiameterCm) Asymptotes(ForestSpecies species)
    {
        if (species != ForestSpecies.None && ForestSpeciesBook.TryTraits(species, out var traits))
            return (Math.Max(2, traits.MatureHeight), Math.Max(5, traits.MatureDiameter * 100));
        return (28, 45);
    }

    /// <summary>Rate k of a Chapman–Richards curve through (age, value); a default when the survey cannot fit one.</summary>
    internal static double FitRate(double value, double asymptote, double age, double shape, double fallback)
    {
        if (age <= .5 || value <= 0) return fallback;
        double share = Math.Pow(Math.Min(value / asymptote, .985), 1 / shape);
        double k = -Math.Log(1 - share) / age;
        return double.IsFinite(k) && k > 0 ? Math.Clamp(k, .004, .3) : fallback;
    }

    internal static double Curve(double asymptote, double k, double age, double shape) =>
        asymptote * Math.Pow(1 - Math.Exp(-k * Math.Max(0, age)), shape);

    /// <summary>Forecasts <paramref name="years"/> years from the survey, one point per year; <paramref name="thinned"/> thins now.</summary>
    internal static List<StandForecastPoint> Forecast(StandSurvey survey, int years, bool thinned = false)
    {
        var points = new List<StandForecastPoint>(years + 1);
        if (survey == null || survey.StemsPerHa <= 0) return points;
        var (topHeight, topDiameter) = Asymptotes(survey.MainSpecies);
        double age = Math.Max(1, survey.MeanAge);
        double kh = FitRate(survey.MeanHeight, topHeight, age, HeightShape, .03);
        double kd = FitRate(survey.MeanDiameterCm, topDiameter, age, DiameterShape, .025) * (thinned ? ThinRelease : 1);
        // Offsets keep the curve exactly on the survey at year 0, even when the stand is ahead or behind its species.
        double h0 = Curve(topHeight, kh, age, HeightShape), d0 = Curve(topDiameter, kd, age, DiameterShape);
        float stems = survey.StemsPerHa * (thinned ? 1 - ThinShare : 1);
        // The thinning takes the thinner trees: the mean diameter of what stays rises a little at once.
        double diameterLift = thinned ? 1.06 : 1;
        for (int i = 0; i <= years; i++) {
            double a = age + i;
            float height = (float)Math.Max(0, survey.MeanHeight + Curve(topHeight, kh, a, HeightShape) - h0);
            float diameter = (float)Math.Max(0, (survey.MeanDiameterCm + Curve(topDiameter, kd, a, DiameterShape) - d0) * diameterLift);
            stems = Math.Min(stems, MaxStems(diameter));
            float basal = stems * MathF.PI * diameter * diameter / 40000;
            points.Add(new(survey.Year + i, height, diameter, FormFactor * basal * height, stems));
        }
        return points;
    }

    /// <summary>How close the stand stands to its density limit: above about .7 the crowns close and thinning pays.</summary>
    internal static float RelativeDensity(StandSurvey s) =>
        s == null || s.MeanDiameterCm <= 1 ? 0 : s.StemsPerHa / MaxStems(s.MeanDiameterCm);

    /// <summary>The forester's recommendation, a short rule chain from the last survey.</summary>
    internal static StandRecommendation Recommend(StandSurvey s, bool fenced, bool fenceWorn, bool hasPlantation)
    {
        if (s == null) return new(null, "Felmérés kell", "Még nincs adat a részletről: kérj felmérést az erdészettől.", 1);
        if (s.StemsPerHa < 50)
            return hasPlantation
                ? new(null, "Telepítés folyamatban", "A csemeték még nem érik el a mérhető magasságot.", 0)
                : new(CompartmentWork.Plant, "Erdősítés", $"Csak {s.StemsPerHa:0} tő/ha él a részleten: újra kell telepíteni.", 3);
        if (s.DamagedShare > .3f && !fenced)
            return new(CompartmentWork.BuildFence, "Vadkerítés", $"A fák {s.DamagedShare:P0}-a sérült vagy rágott: a kerítés megvédi a felújulást.", 3);
        if (fenceWorn) return new(CompartmentWork.RepairFence, "Kerítésjavítás", "A vadkerítés elhasználódott, a vad bejuthat.", 2);
        if (s.MeanHeight < 4 && s.StemsPerHa > 2500)
            return new(CompartmentWork.Tend, "Tisztítás, ápolás", "Fiatal, sűrű állomány: a gyomok és a túl sűrű újulat elnyomja a jövő fáit.", 2);
        float density = RelativeDensity(s);
        if (s.MeanDiameterCm >= 32 && s.MeanAge >= 60 || s.Health < .35f && s.VolumePerHa > 80)
            return new(CompartmentWork.Harvest, "Véghasználat",
                s.Health < .35f ? $"Az állomány egészsége {s.Health:P0}: a fa értéke gyorsan csökken." :
                $"Átlagosan {s.MeanDiameterCm:0} cm-es, {s.MeanAge:0} éves fák: elérték a vágásérettséget.", 2);
        if (density > .7f && s.MeanHeight >= 6)
            return new(CompartmentWork.Thin, "Gyérítés", $"A sűrűség a határ {density:P0}-a: a fák egymás elől veszik el a fényt, a gyérítés gyorsítja a vastagodást.", density > .85f ? 3 : 2);
        return new(null, "Nincs teendő", $"Egészséges állomány ({s.Health:P0}), a sűrűség a határ {density:P0}-a.", 0);
    }
}
