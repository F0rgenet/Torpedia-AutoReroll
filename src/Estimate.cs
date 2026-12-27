using System;
using System.Collections.Generic;
using System.Globalization;
using Torpedia;
using Torpedia.Data;
using Torpedia.App;
using Torpedia.ModSystem;

namespace AutoReroll;

/// <summary>
/// Turns the game's own hire and trait numbers, and what the player asked for, into one number: how many rolls it
/// should take to find a sailor who matches. Recomputed when the filters change. When a filter cannot come up at
/// all, it says why instead.
/// </summary>
internal static class Estimate
{
    private static int _revision = -1;

    private static TradeSettingsDef? _trade;

    private static bool _computed;

    /// <summary>The numbers behind the estimate were in reach.</summary>
    internal static bool Available { get; private set; }

    /// <summary>The odds of one roll matching everything asked for; 1 / this is the expected roll count.</summary>
    internal static double Odds { get; private set; } = 1.0;

    /// <summary>When the odds are zero, why no roll can match.</summary>
    internal static string Reason { get; private set; } = "";

    internal static void Ensure()
    {
        TradeSettingsDef? trade = TradeSettingsDef.Current;
        if (_computed && _revision == Spec.Revision && ReferenceEquals(_trade, trade))
        {
            return;
        }
        _revision = Spec.Revision;
        _trade = trade;
        Compute(trade);
        _computed = true;
    }

    private static void Compute(TradeSettingsDef? trade)
    {
        Available = false;
        Reason = "";
        Odds = 1.0;
        if (!Spec.AnyConstraint)
        {
            Available = true;
            return;
        }
        double traits = TraitOdds();
        if (traits <= 0.0)
        {
            Odds = 0.0;
            Reason = "The traits asked for cannot come up together";
            return;
        }
        double skills = SkillOdds(trade, out bool numbersReady);
        if (!numbersReady)
        {
            Reason = "The game's hire numbers are not loaded, so no estimate yet";
            return;
        }
        if (skills <= 0.0)
        {
            Odds = 0.0;
            Reason = "No sailor on this coast can start with a skill that high";
            return;
        }
        double tastes = TasteOdds();
        if (tastes <= 0.0)
        {
            Odds = 0.0;
            Reason = "A sailor never likes and dislikes the same thing";
            return;
        }
        Odds = traits * skills * tastes * GenderOdds();
        Available = true;
    }

    /// <summary>The odds of the trait roll, averaged over the species that can be rolled: each spreads its trait
    /// count over its own range, from its own TraitCount row.</summary>
    private static double TraitOdds()
    {
        List<TraitDef> rolled = new();
        foreach (TraitDef trait in Trait.All)
        {
            if (trait.Rolled)
            {
                rolled.Add(trait);
            }
        }
        List<int> must = new(), mustNot = new();
        (int, int)[] conflicts = ConflictPairs(rolled);
        for (int i = 0; i < rolled.Count; i++)
        {
            switch (Spec.TraitFilterOf(rolled[i]))
            {
                case Spec.TraitFilter.Must:
                    must.Add(i);
                    break;
                case Spec.TraitFilter.MustNot:
                    mustNot.Add(i);
                    break;
            }
        }
        if (must.Count == 0 && mustNot.Count == 0)
        {
            return 1.0;
        }
        List<(int Min, int Max)> ranges = new();
        foreach (SpeciesDef species in GameBoot.Defs.All<SpeciesDef>())
        {
            SpeciesTraitCount? count = species.TraitCount;
            int min = Math.Clamp(count?.Min ?? 1, 0, 8);
            int max = Math.Clamp(count?.Max ?? 3, min, 8);
            ranges.Add((min, max));
        }
        if (ranges.Count == 0)
        {
            ranges.Add((1, 3));
        }
        double sum = 0.0;
        foreach ((int min, int max) in ranges)
        {
            sum += EstimateMath.TraitsProbability(rolled.Count, conflicts, must.ToArray(), mustNot.ToArray(), min, max);
        }
        return sum / ranges.Count;
    }

    /// <summary>The odds of the taste roll, from the ingredient list the game deals from.</summary>
    private static double TasteOdds()
    {
        IngredientDef? liked = Spec.Liked;
        IngredientDef? disliked = Spec.Disliked;
        if (liked is null && disliked is null)
        {
            return 1.0;
        }
        int count = 0;
        int likedIndex = -1, dislikedIndex = -1;
        foreach (IngredientDef ingredient in GameBoot.Defs.All<IngredientDef>())
        {
            if (liked == ingredient)
            {
                likedIndex = count;
            }
            if (disliked == ingredient)
            {
                dislikedIndex = count;
            }
            count++;
        }
        return EstimateMath.TasteOdds(count, likedIndex, dislikedIndex);
    }

    /// <summary>The odds of the gender roll, from the game's own gender list.</summary>
    private static double GenderOdds()
    {
        return EstimateMath.GenderOdds(EnumCollections.Genders.Length, (int)Spec.GenderAsk - 1);
    }

    private static (int, int)[] ConflictPairs(List<TraitDef> rolled)
    {
        List<(int, int)> pairs = new();
        for (int i = 0; i < rolled.Count; i++)
        {
            foreach (DataRef<TraitDef> conflict in rolled[i].Conflicts)
            {
                TraitDef other = conflict.Def;
                if (other is null)
                {
                    continue;
                }
                int j = rolled.IndexOf(other);
                if (j >= 0)
                {
                    pairs.Add((i, j));
                }
            }
        }
        return pairs.ToArray();
    }

    /// <summary>The odds of the skill roll, from the game's tier 0 hire numbers, which is where the new game's
    /// sailors come from.</summary>
    private static double SkillOdds(TradeSettingsDef? trade, out bool numbersReady)
    {
        numbersReady = trade is not null;
        if (trade is null)
        {
            return 1.0;
        }
        int[] minimums = new int[Spec.SkillCount];
        bool asked = false;
        for (int i = 0; i < Spec.SkillCount; i++)
        {
            minimums[i] = Spec.SkillMin(i);
            asked |= minimums[i] > 0;
        }
        if (!asked)
        {
            return 1.0;
        }
        HireSkills row = trade.HireSkillsFor(0);
        int most = Math.Clamp(row?.MostInOneSkill ?? 5, 1, 99);
        double untrained = Math.Clamp(row?.UntrainedChance ?? 0.6, 0.0, 1.0);
        HireSpeciality? speciality = trade.HireSpeciality;
        double chance = Math.Clamp(speciality?.Chance ?? 0.5, 0.0, 1.0);
        double shareMin = speciality is null ? 0.8 : Math.Min(speciality.ShareMin, speciality.ShareMax);
        double shareMax = speciality is null ? 1.0 : Math.Max(speciality.ShareMin, speciality.ShareMax);
        double[] odds = LevelOdds(trade, most, untrained);
        return EstimateMath.SkillsProbability(odds, chance, shareMin, shareMax, most, minimums);
    }

    private static double[] LevelOdds(TradeSettingsDef trade, int most, double untrained)
    {
        List<HireSkillCurvePoint> curve = trade.HireSkillCurve;
        if (curve.Count < 2)
        {
            // No curve to read: fall back to a level spread evenly, so the estimate still means something.
            double[] even = new double[most + 1];
            Array.Fill(even, 1.0 / (most + 1));
            return even;
        }
        double[] shares = new double[curve.Count];
        double[] weights = new double[curve.Count];
        for (int i = 0; i < curve.Count; i++)
        {
            shares[i] = curve[i].Share;
            weights[i] = curve[i].Weight;
        }
        Array.Sort(shares, weights);
        return EstimateMath.LevelProbabilities(shares, weights, most, untrained);
    }

    /// <summary>The expected roll count as a short string for the panel: compact up to billions, an infinity past
    /// the point where an ask stops being worth rolling.</summary>
    internal static string Compact(double rolls, double infinityBeyond)
    {
        if (rolls >= infinityBeyond)
        {
            return "∞";
        }
        CultureInfo culture = CultureInfo.InvariantCulture;
        if (rolls < 1000.0)
        {
            return Math.Max(1.0, Math.Round(rolls)).ToString("N0", culture);
        }
        if (rolls < 1_000_000.0)
        {
            return (rolls / 1000.0).ToString("0.#", culture) + "k";
        }
        if (rolls < 1_000_000_000.0)
        {
            return (rolls / 1_000_000.0).ToString("0.##", culture) + "M";
        }
        return (rolls / 1_000_000_000.0).ToString("0.##", culture) + "B";
    }
}
