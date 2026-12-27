using System;
using System.Collections.Generic;

namespace AutoReroll;

/// <summary>
/// The odds of the game's own generator dealing what the player asked for, worked out from its numbers. Pure math
/// over primitive inputs, so the check harness can drive it against a Monte Carlo of the game's algorithm without
/// any game type in sight.
///
/// What the game does, per Persona.CreateNewPersona: every skill rolls independently (the untrained chance deals 0,
/// otherwise a level is rejection-sampled so that its weight follows the hire curve, rounded out of most); then,
/// with the speciality chance, one skill of the fourteen is raised to at least a share of most, if that beats what
/// it rolled. Traits: the sailor draws k of them, k spread evenly over the species' range, each draw uniform over
/// the traits that neither already hold nor conflict with a held one.
/// </summary>
public static class EstimateMath
{
    /// <summary>The odds of each starting level of one skill, index 0..most, from the game's hire curve. The curve
    /// is the game's piecewise-linear (share, weight) table; the untrained share is dealt straight to level 0 and
    /// the rest share the curve's weight, exactly as the game's rejection sampler lands it.</summary>
    public static double[] LevelProbabilities(double[] shares, double[] weights, int most, double untrainedChance)
    {
        double[] odds = new double[most + 1];
        double total = Integrate(shares, weights, 0.0, 1.0);
        for (int level = 0; level <= most; level++)
        {
            double lo = Math.Max(0.0, (level - 0.5) / most);
            double hi = Math.Min(1.0, (level + 0.5) / most);
            odds[level] = total > 0.0 ? Integrate(shares, weights, lo, hi) / total : 1.0 / (most + 1);
        }
        double trained = Math.Clamp(1.0 - untrainedChance, 0.0, 1.0);
        odds[0] = Math.Clamp(untrainedChance, 0.0, 1.0) + trained * odds[0];
        for (int level = 1; level <= most; level++)
        {
            odds[level] *= trained;
        }
        return odds;
    }

    /// <summary>The odds that every asked-for skill reaches its minimum at once. minLevels holds one entry per
    /// skill of the fourteen, 0 for skills left to chance. The speciality boost is taken in exactly: one skill of
    /// the fourteen, picked fairly, gets the raise, so the odds are the average over the fifteen cases of which
    /// skill, if any, it lands on.</summary>
    public static double SkillsProbability(double[] levelOdds, double specialityChance, double shareMin, double shareMax,
        int most, int[] minLevels)
    {
        int skills = minLevels.Length;
        List<int> indices = new(skills);
        List<double> minimums = new(skills);
        for (int skill = 0; skill < skills; skill++)
        {
            if (minLevels[skill] >= 1)
            {
                indices.Add(skill);
                minimums.Add(minLevels[skill]);
            }
        }
        if (indices.Count == 0)
        {
            return 1.0;
        }
        double[] atLeast = new double[indices.Count];
        for (int c = 0; c < indices.Count; c++)
        {
            int level = (int)minimums[c];
            if (level > most)
            {
                return 0.0;
            }
            double odds = 0.0;
            for (int l = level; l <= most; l++)
            {
                odds += levelOdds[l];
            }
            atLeast[c] = odds;
        }
        double speciality = Math.Clamp(specialityChance, 0.0, 1.0);
        double oddsAll = 1.0 - speciality;
        for (int c = 0; c < indices.Count; c++)
        {
            oddsAll *= atLeast[c];
        }
        for (int skill = 0; skill < skills; skill++)
        {
            if (speciality <= 0.0)
            {
                break;
            }
            double factor = 1.0;
            for (int c = 0; c < indices.Count; c++)
            {
                double odds = atLeast[c];
                if (indices[c] == skill)
                {
                    odds += (1.0 - odds) * SpecialityAtLeast((int)minimums[c], most, shareMin, shareMax);
                }
                factor *= odds;
            }
            oddsAll += speciality / skills * factor;
        }
        return oddsAll;
    }

    /// <summary>The odds that the speciality raise reaches the level asked for: it rounds out of a share drawn
    /// evenly between shareMin and shareMax.</summary>
    public static double SpecialityAtLeast(int level, int most, double shareMin, double shareMax)
    {
        double threshold = (level - 0.5) / most;
        if (shareMax <= threshold)
        {
            return 0.0;
        }
        if (shareMin >= threshold)
        {
            return 1.0;
        }
        return (shareMax - threshold) / (shareMax - shareMin);
    }

    /// <summary>The odds that the trait roll ends with every asked-for trait on the sailor and none of the refused
    /// ones. Traits are indexes into the rolled ones; conflicts are pairs that cannot sit together. The sailor
    /// draws k traits, k spread evenly from minK to maxK, each draw uniform over the traits that neither hold nor
    /// conflict with a held one, exactly as Persona.AssignTraits deals it.</summary>
    public static double TraitsProbability(int traitCount, (int A, int B)[] conflicts, int[] must, int[] mustNot,
        int minK, int maxK)
    {
        if (must.Length == 0 && mustNot.Length == 0)
        {
            return 1.0;
        }
        if (traitCount <= 0)
        {
            return 0.0;
        }
        ulong mustMask = MaskOf(must, traitCount);
        ulong mustNotMask = MaskOf(mustNot, traitCount);
        if (Popcount(mustMask) > maxK || Overlaps(mustMask, conflicts))
        {
            return 0.0;
        }
        int from = Math.Max(0, minK);
        if (from > maxK)
        {
            return Popcount(mustMask) == 0 && mustNotMask == 0 ? 1.0 : 0.0;
        }
        double sum = 0.0;
        for (int k = from; k <= maxK; k++)
        {
            sum += OddsOfOneDrawCount(traitCount, conflicts, mustMask, mustNotMask, k);
        }
        return sum / (maxK - from + 1);
    }

    /// <summary>The odds of the gender roll: the game deals the gender fairly over all of its values.</summary>
    public static double GenderOdds(int genderCount, int asked)
    {
        if (asked < 0)
        {
            return 1.0;
        }
        return genderCount > 0 ? 1.0 / genderCount : 0.0;
    }

    /// <summary>The odds of the taste roll, exactly as the game deals it: the liked ingredient first, fairly over
    /// all of them; then the disliked one, fairly over all but the liked, so a sailor never likes and dislikes the
    /// same thing. liked and disliked are indexes into the ingredient list, -1 for a taste left to chance.</summary>
    public static double TasteOdds(int ingredientCount, int liked, int disliked)
    {
        if (liked < 0 && disliked < 0)
        {
            return 1.0;
        }
        if (ingredientCount < 2)
        {
            return 0.0;
        }
        if (liked >= 0 && disliked >= 0)
        {
            return liked == disliked ? 0.0 : 1.0 / ((double)ingredientCount * (ingredientCount - 1));
        }
        if (liked >= 0)
        {
            return 1.0 / ingredientCount;
        }
        return 1.0 / (ingredientCount - 1);
    }

    /// <summary>The integral of a piecewise-linear curve between two of its share values. The game's hire curve is
    /// such a table, and its rejection sampler lands levels with this weight.</summary>
    public static double Integrate(double[] shares, double[] weights, double lo, double hi)
    {
        if (shares.Length == 0 || hi <= lo)
        {
            return 0.0;
        }
        lo = Math.Max(lo, shares[0]);
        hi = Math.Min(hi, shares[shares.Length - 1]);
        if (hi <= lo)
        {
            return 0.0;
        }
        double sum = 0.0;
        for (int i = 1; i < shares.Length && shares[i - 1] < hi; i++)
        {
            double x0 = shares[i - 1], x1 = shares[i];
            double y0 = weights[i - 1], y1 = weights[i];
            double a = Math.Max(lo, x0), b = Math.Min(hi, x1);
            if (b <= a || x1 <= x0)
            {
                continue;
            }
            double ya = y0 + (y1 - y0) * (a - x0) / (x1 - x0);
            double yb = y0 + (y1 - y0) * (b - x0) / (x1 - x0);
            sum += (ya + yb) * 0.5 * (b - a);
        }
        return sum;
    }

    private static double OddsOfOneDrawCount(int traitCount, (int A, int B)[] conflicts, ulong mustMask,
        ulong mustNotMask, int draws)
    {
        // The odds of each held set, dealt draw by draw. Only sets of up to k traits are reachable, so the states
        // stay few even for a trait list much longer than the game's.
        Dictionary<ulong, double> current = new() { [0] = 1.0 };
        for (int draw = 0; draw < draws; draw++)
        {
            Dictionary<ulong, double> next = new();
            foreach ((ulong held, double weight) in current)
            {
                int allowed = 0;
                for (int t = 0; t < traitCount; t++)
                {
                    if (!HeldOrConflicting(held, t, conflicts))
                    {
                        allowed++;
                    }
                }
                if (allowed == 0)
                {
                    Add(next, held, weight);
                    continue;
                }
                double share = weight / allowed;
                for (int t = 0; t < traitCount; t++)
                {
                    if (!HeldOrConflicting(held, t, conflicts))
                    {
                        Add(next, held | 1ul << t, share);
                    }
                }
            }
            current = next;
        }
        double odds = 0.0;
        foreach ((ulong held, double weight) in current)
        {
            if ((held & mustMask) == mustMask && (held & mustNotMask) == 0)
            {
                odds += weight;
            }
        }
        return odds;
    }

    private static bool HeldOrConflicting(ulong held, int trait, (int A, int B)[] conflicts)
    {
        if ((held & (1ul << trait)) != 0)
        {
            return true;
        }
        foreach ((int a, int b) in conflicts)
        {
            if ((a == trait && (held & (1ul << b)) != 0) || (b == trait && (held & (1ul << a)) != 0))
            {
                return true;
            }
        }
        return false;
    }

    private static void Add(Dictionary<ulong, double> states, ulong mask, double weight)
    {
        states[mask] = states.TryGetValue(mask, out double current) ? current + weight : weight;
    }

    private static ulong MaskOf(int[] traits, int traitCount)
    {
        ulong mask = 0;
        foreach (int trait in traits)
        {
            if (trait >= 0 && trait < traitCount)
            {
                mask |= 1ul << trait;
            }
        }
        return mask;
    }

    private static int Popcount(ulong mask)
    {
        int count = 0;
        while (mask != 0)
        {
            mask &= mask - 1;
            count++;
        }
        return count;
    }

    private static bool Overlaps(ulong mask, (int A, int B)[] conflicts)
    {
        foreach ((int a, int b) in conflicts)
        {
            if ((mask & (1ul << a)) != 0 && (mask & (1ul << b)) != 0)
            {
                return true;
            }
        }
        return false;
    }
}
