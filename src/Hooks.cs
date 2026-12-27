using System;
using System.IO;
using System.Reflection;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using HarmonyLib;
using Torpedia;
using Torpedia.App;
using Torpedia.Rendering;
using TorpediaML;
using Torpedia.Ui;

namespace AutoReroll;

/// <summary>
/// The three hooks. A prefix and a postfix on NewGameUi.DrawSetUp: the prefix runs where clicks and rolls belong
/// (before the game window draws, so the toggle button reads the up-to-date state), the postfix runs outside the
/// setup window's Begin/End, where the panel may open its own window. A postfix on NewGameUi.DrawName, which ends
/// by drawing the game's Randomize button: the mod draws its own button beside it there, so that it sits inside
/// the crew card with the game's widgets.
/// </summary>
internal static class Hooks
{
    internal const int Count = 4;

    private const string HarmonyId = "autoroll";

    private static FieldInfo? _editing;

    private static bool _broken;

    private static string? _error;

    private static int _session = -1;

    private static string _iconDirectory = "";

    private static TextureRef _icon;

    private static bool _iconResolved;

    /// <summary>The mod folder, from TorpediaML, so the button can find its icon file beside the DLL.</summary>
    internal static void SetIconDirectory(string directory)
    {
        _iconDirectory = directory ?? "";
    }

    /// <summary>The infinity icon, loaded from the mod folder the first time the crew screen draws, when the
    /// renderer is up. The game registers any image file it is given a full path to.</summary>
    private static TextureRef Icon
    {
        get
        {
            if (!_iconResolved)
            {
                _iconResolved = true;
                if (_iconDirectory.Length > 0)
                {
                    TextureRef.TryLoad(Path.Combine(_iconDirectory, "assets", "AutoRerollIcon.png"), out _icon);
                }
            }
            return _icon;
        }
    }

    /// <summary>Returns how many of the hooks are in place. Each that is not is one ERROR line in the log.</summary>
    internal static int Install(Harmony harmony, Action<string> logError)
    {
        _editing = AccessTools.Field(typeof(NewGameUi), "_editing");
        int hooked = Patch(harmony, AccessTools.Method(typeof(NewGameUi), "DrawName"),
            "NewGameUi.DrawName", nameof(AfterDrawName), logError);
        hooked += Patch(harmony, AccessTools.Method(typeof(NewGameUi), nameof(NewGameUi.DrawSetUp)),
            "NewGameUi.DrawSetUp", nameof(BeforeDrawSetUp), logError);
        hooked += Patch(harmony, AccessTools.Method(typeof(NewGameUi), nameof(NewGameUi.DrawSetUp)),
            "NewGameUi.DrawSetUp", nameof(AfterDrawSetUp), logError);
        // The Settings window's sections, so that the rows of this mod's own apply while the player moves them,
        // before Apply.
        Type? tabs = typeof(ModContext).Assembly.GetType("TorpediaML.ModSettingsTabs");
        hooked += Patch(harmony, tabs is null ? null : AccessTools.Method(tabs, "DrawSection", new[] { typeof(ModSettings) }),
            "TorpediaML.ModSettingsTabs.DrawSection", nameof(AfterSettingsSection), logError);
        return hooked;
    }

    internal static string Describe() =>
        "the new game crew screen carries an auto-reroll button beside Randomize, with a panel that picks the "
        + "skill levels and the traits a sailor must or must not have, and rolls until one matches; the Settings "
        + "window carries its roll speed and extra filter column, applied as they are moved";

    // Patch selects prefix or postfix by the patch's own name.
    private static int Patch(Harmony harmony, MethodInfo? target, string what, string patch, Action<string> logError)
    {
        if (target is null)
        {
            logError($"{what} is not in this version of the game, so parts of the mod stay away.");
            return 0;
        }
        bool prefix = patch == nameof(BeforeDrawSetUp);
        try
        {
            HarmonyMethod method = new(typeof(Hooks), patch);
            harmony.Patch(target, prefix: prefix ? method : null, postfix: prefix ? null : method);
            return 1;
        }
        catch (Exception e)
        {
            logError($"{what} could not be hooked, so parts of the mod stay away: {e.Message}");
            return 0;
        }
    }

    private static void AfterSettingsSection(ModSettings section)
    {
        try
        {
            Tuning.AfterDraw(section);
        }
        catch (Exception e)
        {
            // Nothing here may reach the window: an exception would break the drawing of the Settings.
            AutoRerollMod.ReportError("the Settings rows could not be followed: " + e);
        }
    }

    // Whether the crew screen is the one drawn right now, with a sailor on it to roll.
    private static bool Guard()
    {
        return NewGameManager.ShowGameSetUp
            && NewGameManager.SetupStep == NewGameSetupStep.Characters
            && NewGameManager.StartingCharactersView.Length > 0;
    }

    // Each hook guards itself, as an exception here would break the crew screen.

    private static void BeforeDrawSetUp()
    {
        if (_broken)
        {
            return;
        }
        try
        {
            // A new crew screen is not the one the search was rolling on: drop it, and shut the panel with it.
            if (NewGameManager.SetupSession != _session)
            {
                _session = NewGameManager.SetupSession;
                Panel.Close();
                Roller.FreshSession();
            }
            if (!Guard())
            {
                Roller.Cancel();
                return;
            }
            // A click anywhere but the panel, its button and its open drop-downs shuts the panel, and the search
            // with it. The hover flags are the last frame's, which is one frame of grace and never wrong about
            // the button's own click.
            if (Panel.IsOpen && ImGui.IsMouseClicked(ImGuiMouseButton.Left)
                && !Panel.WasHovered && !Panel.ToggleHovered && !Panel.PopupWasOpen)
            {
                Panel.Close();
            }
            Roller.Tick();
        }
        catch (Exception e)
        {
            Disable(e);
        }
    }

    private static void AfterDrawSetUp()
    {
        if (_broken)
        {
            return;
        }
        try
        {
            if (Guard() && Panel.IsOpen)
            {
                Panel.Draw();
            }
        }
        catch (Exception e)
        {
            Disable(e);
        }
    }

    private static void AfterDrawName()
    {
        if (_broken || !Guard())
        {
            return;
        }
        try
        {
            DrawToggleButton();
        }
        catch (Exception e)
        {
            Disable(e);
        }
    }

    private static void Disable(Exception e)
    {
        _broken = true;
        _error = e.ToString();
        AutoRerollMod.ReportError("the auto-reroll button stopped drawing itself, and the crew screen carries on without it: " + e);
    }

    /// <summary>For the check harness: the mod draws nothing once its drawing has thrown.</summary>
    internal static bool Broken => _broken;

    internal static string? Error => _error;

    /// <summary>The button, to the left of Randomize, with the mod's infinity icon. One step further left while
    /// the name is being edited, where the game parks the rename button.</summary>
    private static void DrawToggleButton()
    {
        // The game's Randomize button is the last item its DrawName submitted.
        float2 min = ImGui.GetItemRectMin();
        float2 max = ImGui.GetItemRectMax();
        float2 size = max - min;
        if (size.X < 8f || size.Y < 8f)
        {
            return;
        }
        float gap = 8f * UiMetrics.UiScale;
        float2 pos = new float2(min.X - size.X - gap, min.Y);
        if (_editing is not null && _editing.GetValue(null) is true)
        {
            pos = new float2(pos.X - size.X - gap, pos.Y);
        }
        ImGui.SetCursorPos(pos - ImGui.GetWindowPos());
        Panel.Anchor = min;
        TextureRef icon = Icon;
        bool lit = Panel.IsOpen || Roller.Rolling;
        ImString tooltip = (ImString)"Auto-reroll: pick skill levels and traits, then roll until a sailor matches";
        bool pressed;
        if (icon.IsValid)
        {
            pressed = IconButtonWidgets.IconButton((ImString)"autoroll.toggle", new IconSource(icon), size, tooltip, lit);
        }
        else
        {
            // The icon file is missing; keep a hand-painted loop so the button is still there and visible.
            pressed = ImGui.InvisibleButton((ImString)"autoroll.toggle", size, ImGuiButtonFlags.MouseButtonLeft);
            PaintLoopIcon(ImGui.GetWindowDrawList(), min, max, lit, ImGui.IsItemHovered(ImGuiHoveredFlags.None));
            TooltipWidgets.Tooltip(tooltip);
        }
        Panel.ToggleHovered = ImGui.IsItemHovered(ImGuiHoveredFlags.None);
        if (pressed)
        {
            if (Panel.IsOpen)
            {
                Panel.Close();
            }
            else
            {
                Panel.IsOpen = true;
            }
        }
    }

    // A loop of two arrows with heads, hand-painted so that the button does not depend on which of the game's
    // textures happen to be loaded. Ink is the theme's own text colour, green while the search runs.
    private static void PaintLoopIcon(ImDrawListPtr drawList, float2 min, float2 max, bool lit, bool hovered)
    {
        float2 centre = new((min.X + max.X) * 0.5f, (min.Y + max.Y) * 0.5f);
        float radius = MathF.Min(max.X - min.X, max.Y - min.Y) * 0.30f;
        uint ink = ColourSets.Text(lit ? TextColourId.Good : TextColourId.Body).Ink;
        float thickness = (hovered ? 2.4f : 2.0f) * UiMetrics.UiScale;
        const float Degree = MathF.PI / 180f;
        Arc(drawList, centre, radius, -155f * Degree, -25f * Degree, ink, thickness);
        ArrowHead(drawList, centre, radius, -25f * Degree, ink);
        Arc(drawList, centre, radius, 25f * Degree, 155f * Degree, ink, thickness);
        ArrowHead(drawList, centre, radius, 155f * Degree, ink);
    }

    private static void Arc(ImDrawListPtr drawList, float2 centre, float radius, float from, float to, uint ink,
        float thickness)
    {
        drawList.PathClear();
        drawList.PathArcTo(centre, radius, from, to, 16);
        drawList.PathStroke((ImColor8)ink, ImDrawFlags.None, thickness);
    }

    private static void ArrowHead(ImDrawListPtr drawList, float2 centre, float radius, float at, uint ink)
    {
        float2 tip = Point(centre, radius * 1.22f, at + 0.52f);
        float2 base1 = Point(centre, radius * 0.80f, at - 0.14f);
        float2 base2 = Point(centre, radius * 0.80f, at + 0.30f);
        drawList.AddTriangleFilled(tip, base1, base2, (ImColor8)ink);
    }

    private static float2 Point(float2 centre, float radius, float angle)
    {
        return new float2(centre.X + MathF.Cos(angle) * radius, centre.Y + MathF.Sin(angle) * radius);
    }
}
