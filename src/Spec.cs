using System;
using System.Collections.Generic;
using Torpedia;
using Torpedia.Data;

namespace AutoReroll;

/// <summary>
/// What the player asked the reroll to produce: the lowest level a skill must start at (0 leaves it to chance) and,
/// per trait, whether it must be there, must not be, or may come and go. Also the one place that says whether a
/// rolled sailor matches, which is what the roller loops on.
/// </summary>
internal static class Spec
{
    internal const int SkillCount = 14;

    internal enum TraitFilter : byte
    {
        Any,
        Must,
        MustNot
    }

    /// <summary>The gender ask: any, or one of the game's two.</summary>
    internal enum GenderFilter : byte
    {
        Any,
        Masculine,
        Feminine
    }

    private static readonly int[] _skillMin = new int[SkillCount];

    private static readonly Dictionary<TraitDef, TraitFilter> _traits = new();

    private static GenderFilter _gender;

    private static IngredientDef? _liked;

    private static IngredientDef? _disliked;

    /// <summary>Raised on every change, so the estimate knows when to rework its numbers.</summary>
    internal static int Revision { get; private set; } = 1;

    internal static int SkillMin(int skill) => _skillMin[skill];

    internal static void SetSkillMin(int skill, int level)
    {
        level = Math.Max(0, level);
        if (_skillMin[skill] == level)
        {
            return;
        }
        _skillMin[skill] = level;
        Revision++;
    }

    internal static TraitFilter TraitFilterOf(TraitDef trait) =>
        _traits.TryGetValue(trait, out TraitFilter filter) ? filter : TraitFilter.Any;

    internal static void CycleTrait(TraitDef trait) =>
        SetTrait(trait, (TraitFilter)(((byte)TraitFilterOf(trait) + 1) % 3));

    internal static void SetTrait(TraitDef trait, TraitFilter filter)
    {
        if (_traits.TryGetValue(trait, out TraitFilter current) && current == filter)
        {
            return;
        }
        if (filter == TraitFilter.Any)
        {
            _traits.Remove(trait);
        }
        else
        {
            _traits[trait] = filter;
        }
        Revision++;
    }

    internal static GenderFilter GenderAsk => _gender;

    internal static void SetGender(GenderFilter filter)
    {
        if (_gender == filter)
        {
            return;
        }
        _gender = filter;
        Revision++;
    }

    /// <summary>The taste the sailor must like, or null to leave it to chance.</summary>
    internal static IngredientDef? Liked => _liked;

    /// <summary>The taste the sailor must dislike, or null to leave it to chance.</summary>
    internal static IngredientDef? Disliked => _disliked;

    internal static void SetLiked(IngredientDef? ingredient)
    {
        if (_liked == ingredient)
        {
            return;
        }
        _liked = ingredient;
        if (_liked is not null && _disliked == _liked)
        {
            _disliked = null; // the game never deals both on one sailor
        }
        Revision++;
    }

    internal static void SetDisliked(IngredientDef? ingredient)
    {
        if (_disliked == ingredient)
        {
            return;
        }
        _disliked = ingredient;
        if (_disliked is not null && _liked == _disliked)
        {
            _liked = null;
        }
        Revision++;
    }

    internal static bool AnyConstraint
    {
        get
        {
            if (_traits.Count > 0 || _gender != GenderFilter.Any || _liked is not null || _disliked is not null)
            {
                return true;
            }
            for (int i = 0; i < SkillCount; i++)
            {
                if (_skillMin[i] > 0)
                {
                    return true;
                }
            }
            return false;
        }
    }

    internal static void Reset()
    {
        if (!AnyConstraint)
        {
            return;
        }
        Array.Clear(_skillMin);
        _traits.Clear();
        _gender = GenderFilter.Any;
        _liked = null;
        _disliked = null;
        Revision++;
    }

    /// <summary>Whether a rolled sailor is what was asked for. The roller calls this on every roll.</summary>
    internal static bool Matches(Persona persona)
    {
        for (int i = 0; i < SkillCount; i++)
        {
            int minimum = _skillMin[i];
            if (minimum > 0 && persona.SkillLevel((Skill)i) < minimum)
            {
                return false;
            }
        }
        if (_traits.Count > 0)
        {
            List<TraitDef> held = persona.Traits;
            foreach ((TraitDef trait, TraitFilter filter) in _traits)
            {
                bool has = held.Contains(trait);
                if (filter == TraitFilter.Must && !has)
                {
                    return false;
                }
                if (filter == TraitFilter.MustNot && has)
                {
                    return false;
                }
            }
        }
        if (_gender != GenderFilter.Any && (int)persona.Gender != (int)_gender - 1)
        {
            return false;
        }
        if (_liked is not null && persona.Liked != _liked)
        {
            return false;
        }
        if (_disliked is not null && persona.Disliked != _disliked)
        {
            return false;
        }
        return true;
    }
}
