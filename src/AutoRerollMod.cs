using System;
using TorpediaML;

namespace AutoReroll;

/// <summary>
/// TorpediaML entry point. Declares the two settings, installs the hooks that put the auto-reroll button beside
/// the game's Randomize button on the new game crew screen, open its filter panel, and roll starting sailors on
/// the spot until one matches what the player asked for. The game's own generator is left alone: the mod only
/// rerolls what the game would have offered anyway.
/// </summary>
public sealed class AutoRerollMod : ITorpediaMod
{
    private static AutoRerollMod? _instance;

    private ModContext _context = null!;

    public void OnLoad(ModContext context)
    {
        _context = context;
        _instance = this;
        Hooks.SetIconDirectory(context.ModDirectory);
        Tuning.Declare(context.Settings);
        int hooked = Hooks.Install(context.Harmony, context.LogError);
        string hooks = hooked == Hooks.Count
            ? $"loaded with {Hooks.Count} hooks"
            : $"loaded with {hooked} of {Hooks.Count} hooks, so parts of the mod may stay away";
        context.Log($"{hooks}; {Hooks.Describe()}");
    }

    internal static void Log(string message)
    {
        _instance?._context.Log(message);
    }

    internal static void ReportError(string message)
    {
        _instance?._context.LogError(message);
    }
}
