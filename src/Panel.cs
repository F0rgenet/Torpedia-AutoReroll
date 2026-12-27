using System;
using System.Collections.Generic;
using System.Globalization;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using Torpedia;
using Torpedia.App;
using Torpedia.Data;
using Torpedia.Ui;

namespace AutoReroll;

/// <summary>
/// The filter panel, drawn in its own window just above the auto-reroll button, in measured columns so that it
/// stays inside the screen however much is asked of it: the skill minimums, the traits split into positives and
/// negatives, and — when the setting asks for them — the gender and the tastes beside them. Everything the game
/// draws here is the game's own widgets, so the panel reads as part of the crew screen. A click anywhere outside
/// it shuts it, and the search with it; a click that only shuts one of its drop-downs does not.
/// </summary>
internal static class Panel
{
    internal static bool IsOpen;

    /// <summary>Where the toggle button sits, in screen pixels; the panel hangs from it. Refreshed every frame.</summary>
    internal static float2 Anchor;

    /// <summary>Whether the mouse was over the panel when it last drew; a click outside it shuts the panel.</summary>
    internal static bool WasHovered;

    /// <summary>Whether the mouse was over the toggle button when it last drew; its own click never shuts the panel.</summary>
    internal static bool ToggleHovered;

    /// <summary>Whether one of the panel's drop-downs was open when it last drew; the click that shuts the
    /// drop-down must not shut the panel with it.</summary>
    internal static bool PopupWasOpen;

    private const double GreenUpTo = 1_000_000;

    private const double YellowUpTo = 100_000_000;

    private const double InfinityBeyond = 100_000_000_000;

    internal static void Draw()
    {
        float scale = UiMetrics.UiScale;
        float valueWidth = 58f * scale;
        float skillNameWidth = WidestSkillName() + 4f * scale;
        float skillColumn = skillNameWidth + valueWidth + 8f * scale;
        float skillsWidth = skillColumn * 2f;
        float chipWidth = WidestTraitChip();
        float traitColumn = chipWidth + 10f * scale;
        float traitsWidth = traitColumn * 2f;
        float extrasWidth = 240f * scale;
        // The panes sit on one line, separated by the style's own item spacing, inside the window's padding.
        ImGuiStylePtr style = ImGui.GetStyle();
        float spacing = style.ItemSpacing.X;
        float width = style.WindowPadding.X * 2f + skillsWidth + spacing + traitsWidth
            + (Tuning.ExtraColumn ? spacing + extrasWidth : 0f);
        // Bottom-left pinned just above the button, so the panel grows upward over the vessel preview, the only
        // roomy spot on a fixed crew screen. ImGui keeps it on screen if it will not fit above.
        ImGui.SetNextWindowPos(new float2(Anchor.X, Anchor.Y - 6f * scale), ImGuiCond.Always, new float2(0f, 1f));
        ImGui.SetNextWindowSizeConstraints(new float2(width, 1f), new float2(width, float.MaxValue));
        ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.AlwaysAutoResize;
        if (!ImGui.Begin((ImString)"AutoReroll", flags))
        {
            ImGui.End();
            WasHovered = false;
            PopupWasOpen = false;
            return;
        }
        WasHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows);
        PopupWasOpen = false;
        DrawHeader(style);
        ImGui.Spacing();
        DrawEstimate();
        ImGui.Spacing();

        // The three columns, each its own pane so that their cursors cannot touch. The panes share one height,
        // computed from what each column actually holds — headings, their space-above, trailing flow spacings
        // included — so the panel is exactly as tall as its fullest column, and the skill grid spreads its rows
        // over that height, so every column ends on the same line.
        float frame = ImGui.GetFrameHeight();
        float labelLine = TextStyles.Line(TextStyle.Label);
        float bodyLine = TextStyles.Line(TextStyle.Body);
        float spacingY = style.ItemSpacing.Y;
        float spaceAbove = TextStyles.Size(TextStyle.Body) * (7f / 12f);
        // A heading at the top of a pane, and the row start after it: the heading's line, its trailing flow
        // spacing, and the little extra gap the grid adds.
        float headStart = labelLine + spacingY + 6f * scale;
        // A heading in mid-flow adds its space-above dummy before its line.
        float midHeading = MathF.Max(0f, spaceAbove - spacingY) + spacingY + labelLine + 6f * scale;
        float rowPitch = frame + 4f * scale;
        float skillsHeight = headStart + 7f * rowPitch;
        float traitsHeight = headStart + 7f * rowPitch + midHeading;
        float extrasHeight = headStart + 3f * (bodyLine + spacingY + frame + spacingY + 10f * scale);
        float contentHeight = MathF.Max(skillsHeight, traitsHeight);
        if (Tuning.ExtraColumn)
        {
            contentHeight = MathF.Max(contentHeight, extrasHeight);
        }
        // A little slack over the sums, for the flow spacings between the rows of the extras column.
        float paneHeight = contentHeight + 2f * style.WindowPadding.Y + 8f * scale;

        // The skill rows spread evenly over the column, no step in the middle, with the bottom edge let down a
        // few pixels so that the last row sits level with the traits' last one.
        float[] rowTops = new float[7];
        float bottom = contentHeight + 5f * scale;
        for (int i = 0; i < 7; i++)
        {
            rowTops[i] = headStart + i * ((bottom - headStart) / 7f);
        }

        PanelWidgets.BeginPane((ImString)"autoroll.skills", new float2(skillsWidth, paneHeight));
        DrawSkills(column: skillColumn, nameWidth: skillNameWidth, valueWidth, rowTops);
        PanelWidgets.EndPane();
        ImGui.SameLine();
        PanelWidgets.BeginPane((ImString)"autoroll.traits", new float2(traitsWidth, paneHeight));
        DrawTraits(traitColumn, scale);
        PanelWidgets.EndPane();
        if (Tuning.ExtraColumn)
        {
            ImGui.SameLine();
            PanelWidgets.BeginPane((ImString)"autoroll.extras", new float2(extrasWidth, paneHeight));
            DrawExtras(extrasWidth - style.WindowPadding.X * 2f, scale);
            PanelWidgets.EndPane();
        }

        ImGui.Spacing();
        HeadingWidgets.Divider();
        DrawFooter();
        ImGui.End();
    }

    /// <summary>Shuts the panel, and the search with it — every way of closing goes through here.</summary>
    internal static void Close()
    {
        IsOpen = false;
        Roller.Stop();
    }

    private static void DrawHeader(ImGuiStylePtr style)
    {
        float frame = ImGui.GetFrameHeight();
        float2 top = ImGui.GetCursorPos();
        HeadingWidgets.Heading((ImString)"Auto-Reroll");
        ImGui.SameLine();
        ImGui.SetCursorPos(new float2(ImGui.GetWindowWidth() - style.WindowPadding.X - frame, top.Y));
        if (IconButtonWidgets.IconButton((ImString)"autoroll.close", new IconSource(GlyphKind.Close), default, (ImString)"Close"))
        {
            Close();
        }
    }

    private static void DrawEstimate()
    {
        Estimate.Ensure();
        if (!Estimate.Available)
        {
            TextWidgets.TextDim((ImString)Estimate.Reason);
            return;
        }
        if (Estimate.Odds <= 0.0)
        {
            TextWidgets.TextBad((ImString)Estimate.Reason);
            return;
        }
        double rolls = 1.0 / Estimate.Odds;
        TextWidgets.TextDim((ImString)"Expected rolls");
        ImGui.SameLine();
        ImString number = (ImString)("≈ " + Estimate.Compact(rolls, InfinityBeyond));
        if (rolls <= GreenUpTo)
        {
            TextWidgets.TextGood(number);
        }
        else if (rolls <= YellowUpTo)
        {
            TextWidgets.TextWarning(number);
        }
        else
        {
            TextWidgets.TextBad(number);
        }
        TooltipWidgets.Tooltip((ImString)"One over the odds of a single roll matching. Green up to a million, "
            + "yellow up to a hundred million, red beyond, and an infinity past a hundred billion, which is where "
            + "an ask stops being worth rolling. Worked out from the game's own hire curve, speciality chance, "
            + "trait rules, taste dealing and gender list, not from practice.");
    }

    // The skills, in two columns of name and level box, inside their own pane: the heading in the natural flow,
    // each row at the very top of the trait row it belongs to, so that the level boxes line up with the chips.
    private static void DrawSkills(float column, float nameWidth, float valueWidth, float[] rowTops)
    {
        HeadingWidgets.Heading((ImString)"Skill minimums");
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 6f * UiMetrics.UiScale);
        float frame = ImGui.GetFrameHeight();
        float line = TextStyles.Line(TextStyle.Body);
        TradeSettingsDef? trade = TradeSettingsDef.Current;
        HireSkills? row = trade?.HireSkillsFor(0);
        int highest = Math.Clamp(row?.MostInOneSkill ?? 5, 1, 20);
        for (int row_ = 0; row_ < 7; row_++)
        {
            float top = rowTops[row_];
            for (int column_ = 0; column_ < 2; column_++)
            {
                int skill = column_ * 7 + row_;
                if (skill >= Spec.SkillCount)
                {
                    continue;
                }
                SkillDef def = Skills.Of((Skill)skill);
                float cell = column_ * column;
                int level = Spec.SkillMin(skill);
                ImGui.SetCursorPos(new float2(cell, top + (frame - line) * 0.5f));
                TextWidgets.Text((ImString)def.Name, TextStyle.Body,
                    level > 0 ? TextColourId.Body : TextColourId.Dim, nameWidth, false);
                TooltipWidgets.Tooltip((ImString)(def.Name + ": " + def.Description));
                ImGui.SetCursorPos(new float2(cell + nameWidth, top));
                ImString id = (ImString)("autoroll.skill" + skill);
                ImString label = level > 0 ? (ImString)(level + "+") : (ImString)"Any";
                if (ButtonWidgets.Button(id, label, new float2(valueWidth, 0f)))
                {
                    Spec.SetSkillMin(skill, (level + 1) % (highest + 1));
                }
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.None) && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                {
                    Spec.SetSkillMin(skill, (level + highest) % (highest + 1));
                }
                TooltipWidgets.Tooltip((ImString)(level > 0
                    ? def.Name + " must start at level " + level + " or better. Left-click raises it, right-click lowers it."
                    : def.Name + " stays random. Left-click asks for a higher starting level."));
            }
        }
    }

    // The traits, positives over negatives, each a grid of chips two across, the longest chips dealt first so
    // that the rows sit evenly. The heading's own space above is all that separates the two sections.
    private static void DrawTraits(float column, float scale)
    {
        List<TraitDef> positive = new(), negative = new();
        foreach (TraitDef trait in Trait.All)
        {
            if (!trait.Rolled)
            {
                continue; // the roll never deals it, so there is nothing to ask for
            }
            if (trait.IsPositive)
            {
                positive.Add(trait);
            }
            else
            {
                negative.Add(trait);
            }
        }
        positive.Sort((a, b) => ChipWidthOf(b).CompareTo(ChipWidthOf(a)));
        negative.Sort((a, b) => ChipWidthOf(b).CompareTo(ChipWidthOf(a)));
        HeadingWidgets.Heading((ImString)"Positive traits");
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 6f * scale);
        float y = ChipGrid(column, scale, positive);
        ImGui.SetCursorPosY(y);
        HeadingWidgets.Heading((ImString)"Negative traits");
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 6f * scale);
        ChipGrid(column, scale, negative);
    }

    private static float ChipGrid(float column, float scale, List<TraitDef> traits)
    {
        float frame = ImGui.GetFrameHeight();
        float y = ImGui.GetCursorPosY();
        for (int row = 0; row * 2 < traits.Count; row++)
        {
            for (int column_ = 0; column_ < 2; column_++)
            {
                int index = row * 2 + column_;
                if (index >= traits.Count)
                {
                    continue;
                }
                TraitDef trait = traits[index];
                ImGui.SetCursorPos(new float2(column_ * column, y));
                Spec.TraitFilter filter = Spec.TraitFilterOf(trait);
                ButtonColours colours = filter switch
                {
                    Spec.TraitFilter.Must => ColourSets.Button(ButtonColourId.Confirm),
                    Spec.TraitFilter.MustNot => ColourSets.Button(ButtonColourId.Destructive),
                    _ => ColourSets.Button(ButtonColourId.Plain),
                };
                ImString id = (ImString)("autoroll.trait." + trait.Id);
                if (ButtonWidgets.Button(id, (ImString)trait.Name, colours, default, true, TextSize.Small))
                {
                    Spec.CycleTrait(trait);
                }
                if (filter != Spec.TraitFilter.Any && ImGui.IsItemHovered(ImGuiHoveredFlags.None)
                    && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                {
                    Spec.SetTrait(trait, Spec.TraitFilter.Any);
                }
                TooltipWidgets.Tooltip((ImString)(trait.Description + "\n" + StateHint(filter)));
            }
            y += frame + 4f * scale;
        }
        return y;
    }

    private static string StateHint(Spec.TraitFilter filter) => filter switch
    {
        Spec.TraitFilter.Must => "Must have: rolled on until a sailor comes with it. Click asks for it to be absent instead; right-click clears.",
        Spec.TraitFilter.MustNot => "Must not have: rolled on until a sailor comes without it. Click clears; right-click clears too.",
        _ => "Left to chance. Click asks for the trait, click again asks for its absence.",
    };

    /// <summary>The second column, when the setting asks for it: the gender and the tastes, exactly as the game
    /// deals them. Everything here flows naturally inside its own pane.</summary>
    private static void DrawExtras(float comboWidth, float scale)
    {
        HeadingWidgets.Heading((ImString)"Extras");
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 6f * scale);

        TextWidgets.TextDim((ImString)"Gender");
        string[] genders = { "Any", "Masculine", "Feminine" };
        Combo("autoroll.gender", genders[(int)Spec.GenderAsk], new List<string>(genders),
            (int)Spec.GenderAsk, comboWidth, out int gender);
        Spec.SetGender((Spec.GenderFilter)gender);
        TooltipWidgets.Tooltip((ImString)"The sailor's gender. The game deals it fairly over its two, so an ask "
            + "here doubles the rolls on its own.");
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 10f * scale);

        List<IngredientDef> ingredients = Ingredients();
        TextWidgets.TextDim((ImString)"Likes");
        List<string> likedNames = TasteNames(ingredients, Spec.Disliked);
        List<IngredientDef?> likedValues = TasteValues(ingredients, Spec.Disliked);
        Combo("autoroll.liked", AskName(Spec.Liked), likedNames, IndexIn(likedValues, Spec.Liked),
            comboWidth, out int liked);
        Spec.SetLiked(likedValues[liked]);
        TooltipWidgets.Tooltip((ImString)"The ingredient the sailor is dealt to like, and any other ask can sit "
            + "beside it. The game deals the liked taste fairly over every ingredient, so an ask here costs as "
            + "many rolls as there are ingredients.");
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 10f * scale);

        TextWidgets.TextDim((ImString)"Dislikes");
        List<string> dislikedNames = TasteNames(ingredients, Spec.Liked);
        List<IngredientDef?> dislikedValues = TasteValues(ingredients, Spec.Liked);
        Combo("autoroll.disliked", AskName(Spec.Disliked), dislikedNames,
            IndexIn(dislikedValues, Spec.Disliked), comboWidth, out int disliked);
        Spec.SetDisliked(dislikedValues[disliked]);
        TooltipWidgets.Tooltip((ImString)"The ingredient the sailor is dealt to dislike, and any other ask can "
            + "sit beside it. Only the ingredient the Likes ask already holds is hidden here: the game deals the "
            + "disliked taste fairly over every ingredient but the liked one, so one sailor never likes and "
            + "dislikes the same thing.");
    }

    private static List<IngredientDef> Ingredients()
    {
        List<IngredientDef> ingredients = new(32);
        foreach (IngredientDef ingredient in GameBoot.Defs.All<IngredientDef>())
        {
            ingredients.Add(ingredient);
        }
        return ingredients;
    }

    // The taste drop-down's rows: "Any" first, then every ingredient but the one the other ask holds — the game
    // would never deal both on one sailor.
    private static List<string> TasteNames(List<IngredientDef> ingredients, IngredientDef? held)
    {
        List<string> names = new(ingredients.Count + 1) { "Any" };
        foreach (IngredientDef ingredient in ingredients)
        {
            if (ingredient != held)
            {
                names.Add(NameOf(ingredient));
            }
        }
        return names;
    }

    // The ask each row of the taste drop-down stands for, in the same order as its names.
    private static List<IngredientDef?> TasteValues(List<IngredientDef> ingredients, IngredientDef? held)
    {
        List<IngredientDef?> values = new(ingredients.Count + 1) { null };
        foreach (IngredientDef ingredient in ingredients)
        {
            if (ingredient != held)
            {
                values.Add(ingredient);
            }
        }
        return values;
    }

    private static int IndexIn(List<IngredientDef?> values, IngredientDef? ask)
    {
        for (int i = 0; i < values.Count; i++)
        {
            if (values[i] == ask)
            {
                return i;
            }
        }
        return 0;
    }

    private static string AskName(IngredientDef? ask) => ask is null ? "Any" : NameOf(ask);

    private static string NameOf(IngredientDef ingredient)
    {
        try
        {
            string? name = ingredient.Name?.ToString();
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }
        }
        catch
        {
        }
        return ingredient.Id;
    }

    // The drop-down, built here from the game's input colours: a button with the preview and an arrow, and a
    // popup with one selectable row per option. The game's own combo opener paints text of its own beside the
    // button however it is fed, so this does the whole thing itself and nothing else is drawn.
    private static void Combo(string id, string preview, List<string> options, int selected, float width,
        out int picked)
    {
        picked = selected;
        float frame = ImGui.GetFrameHeight();
        float2 cursor = ImGui.GetCursorScreenPos();
        ImGuiStylePtr style = ImGui.GetStyle();
        float2 framePadding = style.FramePadding;
        ImString popupId = (ImString)(id + "popup");
        bool pressed = ImGui.InvisibleButton((ImString)id, new float2(width, frame), ImGuiButtonFlags.MouseButtonLeft);
        bool hovered = ImGui.IsItemHovered(ImGuiHoveredFlags.None);
        bool open = ImGui.IsPopupOpen(popupId, ImGuiPopupFlags.None);
        if (pressed)
        {
            if (open)
            {
                ImGui.CloseCurrentPopup();
            }
            else
            {
                ImGui.OpenPopup(popupId);
            }
        }
        open = ImGui.IsPopupOpen(popupId, ImGuiPopupFlags.None);

        // the button's paint, straight from the game's combo colours
        InputColours.ComboState colours = ColourSets.Input(InputColourId.Combo).Combo;
        uint fill = hovered || open ? colours.HoverFill : colours.Fill;
        uint ink = colours.Label;
        uint arrow = hovered || open ? colours.HoverArrow : colours.Arrow;
        float rounding = style.FrameRounding;
        float hairline = UiMetrics.Hairline(1f);
        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        float2 max = cursor + new float2(width, frame);
        drawList.AddRectFilled(cursor, max, (ImColor8)fill, rounding, ImDrawFlags.None);
        drawList.AddRect(cursor, max, (ImColor8)colours.Border, rounding, ImDrawFlags.None, hairline);
        TextStyles.Push(TextStyle.Body);
        float line = ImGui.GetTextLineHeight();
        float textX = cursor.X + framePadding.X;
        float textMaxX = cursor.X + width - frame - framePadding.X;
        ImString text = Ellipsized(preview, textMaxX - textX);
        drawList.AddText(new float2(textX, cursor.Y + (frame - line) * 0.5f), (ImColor8)ink, text);
        float arrowCentreX = cursor.X + width - framePadding.X - frame * 0.28f;
        float arrowCentreY = cursor.Y + frame * 0.5f;
        float arrowSize = 4.5f * UiMetrics.UiScale;
        drawList.AddTriangleFilled(
            new float2(arrowCentreX - arrowSize, arrowCentreY - arrowSize * 0.7f),
            new float2(arrowCentreX + arrowSize, arrowCentreY - arrowSize * 0.7f),
            new float2(arrowCentreX, arrowCentreY + arrowSize * 0.7f), (ImColor8)arrow);
        TextStyles.Pop();

        ImGui.SetNextWindowSizeConstraints(new float2(width, 0f), new float2(width, 420f * UiMetrics.UiScale));
        if (ImGui.BeginPopup(popupId))
        {
            PopupWasOpen = true;
            for (int i = 0; i < options.Count; i++)
            {
                ImGui.PushID(i);
                if (TableWidgets.ListRow((ImString)"option", (ImString)options[i], i == selected, (ImGuiSelectableFlags)0))
                {
                    picked = i;
                }
                if (i == selected)
                {
                    ImGui.SetItemDefaultFocus();
                }
                ImGui.PopID();
            }
            ImGui.EndPopup();
        }
    }

    // The preview text, cut with an ellipsis when it will not fit the button beside its arrow.
    private static ImString Ellipsized(string text, float maxWidth)
    {
        if (ImGui.CalcTextSize((ImString)text, false, -1f).X <= maxWidth)
        {
            return (ImString)text;
        }
        float available = maxWidth - ImGui.CalcTextSize((ImString)"...", false, -1f).X;
        int length = text.Length;
        while (length > 0 && ImGui.CalcTextSize((ImString)text[..length], false, -1f).X > available)
        {
            length--;
        }
        while (length > 0 && char.IsWhiteSpace(text[length - 1]))
        {
            length--;
        }
        return (ImString)(text[..length] + "...");
    }

    private static float WidestSkillName()
    {
        float widest = 0f;
        for (int i = 0; i < Spec.SkillCount; i++)
        {
            widest = MathF.Max(widest, TextStyles.Measure(TextStyle.Body, (ImString)Skills.Of((Skill)i).Name).X);
        }
        return widest;
    }

    private static float ChipWidthOf(TraitDef trait)
    {
        return ButtonWidgets.ButtonWidth((ImString)trait.Name, 0f, TextSize.Small);
    }

    private static float WidestTraitChip()
    {
        float widest = 0f;
        foreach (TraitDef trait in Trait.All)
        {
            if (trait.Rolled)
            {
                widest = MathF.Max(widest, ChipWidthOf(trait));
            }
        }
        return widest;
    }

    private static void DrawFooter()
    {
        if (Roller.Rolling)
        {
            if (ButtonWidgets.DestructiveButton((ImString)"autoroll.stop", (ImString)"Stop", default))
            {
                Roller.Stop();
            }
            ImGui.SameLine();
            TextWidgets.TextDim((ImString)("Rolling… " + Roller.Done.ToString("N0", CultureInfo.InvariantCulture)));
            return;
        }
        bool possible = Estimate.Available && Estimate.Odds > 0.0;
        if (ButtonWidgets.Button((ImString)"autoroll.roll", (ImString)"Roll until match", default, possible))
        {
            Roller.Start();
        }
        if (!possible)
        {
            TooltipWidgets.Tooltip((ImString)Estimate.Reason);
        }
        ImGui.SameLine();
        if (ButtonWidgets.Button((ImString)"autoroll.reset", (ImString)"Reset"))
        {
            Spec.Reset();
        }
        if (Roller.FoundAt > 0)
        {
            ImGui.SameLine();
            TextWidgets.TextGood((ImString)("Found in " + Roller.FoundAt.ToString("N0", CultureInfo.InvariantCulture) + " rolls"));
        }
    }
}
