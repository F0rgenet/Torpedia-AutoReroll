using System;
using System.Reflection;
using TorpediaML;

namespace AutoReroll;

/// <summary>
/// The two settings, and the rows of the Settings window kept in step while the player edits them. The window
/// holds an edit until Apply and tells no one, so after it draws this mod's section, the mod applies what each
/// row shows at once: the roll speed and the extra filter column take effect the moment they are moved, and an
/// edit that is later discarded takes the row back with it.
/// </summary>
internal static class Tuning
{
    /// <summary>How many milliseconds a frame spends rolling while the search runs.</summary>
    internal static double FrameBudgetMs { get; private set; } = 5.0;

    /// <summary>Whether the filter panel carries the second column, with the gender and taste filters.</summary>
    internal static bool ExtraColumn { get; private set; } = false;

    private static ModSettings? _settings;

    private static Row<int>? _budget;

    private static Row<bool>? _extra;

    private static int? _budgetShown;

    private static bool? _extraShown;

    internal static void Declare(ModSettings settings)
    {
        _settings = settings;
        _budget = new Row<int>(settings.Slider("frameBudget", "Roll speed, ms per frame (default: 5)", 5, 1, 20));
        _extra = new Row<bool>(settings.Toggle("extraColumn", "Extra filter column: gender and tastes (default: off)", false));
        Apply(_budget.Value, _extra.Value, log: false);
    }

    /// <summary>Postfix of TorpediaML.ModSettingsTabs.DrawSection, run for each section the tab draws.</summary>
    internal static void AfterDraw(ModSettings section)
    {
        if (_settings is null || !ReferenceEquals(section, _settings))
        {
            return;
        }
        try
        {
            int budget = _budget!.Shown;
            bool extra = _extra!.Shown;
            if (budget == _budgetShown && extra == _extraShown)
            {
                return;
            }
            bool seen = _budgetShown is not null || _extraShown is not null;
            _budgetShown = budget;
            _extraShown = extra;
            // Not at the first look, which only learns what the window shows.
            Apply(budget, extra, log: seen);
        }
        catch (Exception e)
        {
            // Nothing here may reach the window: an exception would break the drawing of the Settings.
            AutoRerollMod.ReportError("the rows of the Settings window could not be kept in step: " + e.Message);
        }
    }

    private static void Apply(int budgetMs, bool extraColumn, bool log)
    {
        double budget = Math.Clamp(budgetMs, 1, 50);
        bool changed = budget != FrameBudgetMs || extraColumn != ExtraColumn;
        FrameBudgetMs = budget;
        ExtraColumn = extraColumn;
        if (changed && log)
        {
            AutoRerollMod.Log($"roll speed set to {budgetMs} ms per frame, the extra filter column is {(extraColumn ? "on" : "off")}");
        }
    }

    // One row of the window: the value in effect, and what it shows, which is an edit held on it or else that value.
    private sealed class Row<T>
    {
        private readonly ModSetting<T> _setting;

        private readonly Func<T> _shown;

        internal Row(ModSetting<T> setting)
        {
            _setting = setting;
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            MethodInfo? shown = typeof(ModSetting<T>).GetProperty("Shown", hidden)?.GetGetMethod(nonPublic: true);
            if (shown is null)
            {
                throw new MissingMemberException(typeof(ModSetting<T>).Name, "Shown");
            }
            _shown = shown.CreateDelegate<Func<T>>(setting);
        }

        internal T Value => _setting.Value;

        internal T Shown => _shown();
    }
}
