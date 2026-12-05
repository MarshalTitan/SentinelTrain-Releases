using AutoHuntTrain.Core.Game.Ops;
using AutoHuntTrain.Core.Localization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Glasswork;
using Glasswork.Backend;
using System.Numerics;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class ConsumableSettings
{
    private const int RefreshMinutesMax = 29;
    private const float PickerWidth = 300f;
    private const string OrdinalSeparator = ".  ";
    // Bag contents change slowly next to the frame rate, so the picker reads them about once a second.
    private const long PickerRefreshMs = 1_000;

    private static readonly List<ConsumableEntry> pickerItems = [];
    private static readonly string removeGlyph = FontAwesomeIcon.Times.ToIconString();
    private static string[] pickerLabels = [];
    private static long pickerRefreshAtMs;
    private static int pickerSelection;

    private static LanguageInfo? buffLabelLanguage;
    private static string wellFedMissing = string.Empty;
    private static string medicatedMissing = string.Empty;
    private static string[] itemTitles = [];
    private static string[] itemSources = [];
    private static SliderFormat refreshFormat;

    public static void Draw(Configuration configuration)
    {
        DrawConsumableGroup(configuration);
        using var items = Motion.PushSection("##aht_consumables_items_section", configuration.AutoConsume);
        if (items is null)
        {
            return;
        }

        DrawItemsGroup(configuration);
    }

    private static void DrawConsumableGroup(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Safety.ConsumablesGroup)))
        {
            var autoConsume = configuration.AutoConsume;
            if (SettingsControls.ToggleRow(Loc.T(L.Safety.AutoConsume), Loc.T(L.Safety.AutoConsumeHelp), "##aht_consumables_on", ref autoConsume))
            {
                configuration.AutoConsume = autoConsume;
                configuration.SaveDebounced();
            }

            using (Motion.PushSwitch("##aht_consumables_body", configuration.AutoConsume))
            {
                DrawConsumableBody(configuration);
            }
        }

        Gw.EndSection();
    }

    private static void DrawConsumableBody(Configuration configuration)
    {
        if (!configuration.AutoConsume)
        {
            SettingsControls.Note(Loc.T(L.Safety.AutoConsumeOff));
            return;
        }

        var minutes = configuration.AutoConsumeMinMinutes;
        if (!SettingsControls.SliderRow(Loc.T(L.Safety.RefreshUnder), Loc.T(L.Safety.RefreshUnderHelp), "##aht_consumables_minutes", ref minutes,
                0, RefreshMinutesMax, refreshFormat.For(Loc.T(L.Safety.RefreshFormat), Loc.T(L.Safety.RefreshWornOff))))
        {
            return;
        }

        configuration.AutoConsumeMinMinutes = Math.Clamp(minutes, 0, RefreshMinutesMax);
        configuration.SaveDebounced();
    }

    private static void DrawItemsGroup(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Safety.ConsumablesItems)))
        {
            DrawAddRow(configuration);
            SettingsControls.HeaderRow(Loc.T(L.Safety.ActiveItems), "##aht_consumables_active_row");
            DrawItemList(configuration);
        }

        Gw.EndSection();
    }

    // Only what is in the bag right now: a session uses one or two items, so the whole game list is noise.
    private static void DrawAddRow(Configuration configuration)
    {
        RefreshPicker(configuration);
        if (pickerItems.Count == 0)
        {
            SettingsControls.HeaderRow(Loc.T(L.Safety.AddItem), "##aht_consumables_add_row");
            SettingsControls.Note(Loc.T(L.Safety.NoneInBag));
            return;
        }

        pickerSelection = Math.Clamp(pickerSelection, 0, pickerItems.Count - 1);
        var duplicate = IsQueued(configuration, pickerItems[pickerSelection].ItemId);
        Gw.BeginRow(Loc.T(L.Safety.AddItem), duplicate ? Loc.T(L.Safety.AlreadyAdded) : default, "##aht_consumables_add_row");
        ImGui.SetNextItemWidth(PickerWidth * ImGuiHelpers.GlobalScale);
        ImGui.PushID("aht_consumables_picker");
        Gw.ComboBox(ref pickerSelection, pickerLabels, default, true);
        ImGui.PopID();
        Gw.Tooltip(Loc.T(L.Safety.AddItemHelp));

        var picked = pickerItems[pickerSelection];
        duplicate = IsQueued(configuration, picked.ItemId);
        ImGui.SameLine();
        ImGui.BeginDisabled(duplicate);
        var clicked = Gw.Button(Loc.T(L.Safety.Add), ButtonStyle.Tinted, ButtonSize.Small, default, 0f, Styling.ToGlasswork(Styling.AccentMint));
        ImGui.EndDisabled();
        Gw.EndRow();
        if (!clicked || duplicate)
        {
            return;
        }

        configuration.AutoConsumeItems.Add(new ConsumableEntry
        {
            ItemId = picked.ItemId,
            Name = picked.Name,
            StatusId = picked.StatusId,
            CanBeHq = picked.CanBeHq,
        });
        configuration.SaveDebounced();
        pickerRefreshAtMs = 0;
    }

    private static void DrawItemList(Configuration configuration)
    {
        var items = configuration.AutoConsumeItems;
        if (items.Count == 0)
        {
            SettingsControls.Note(Loc.T(L.Safety.NoItemsAdded));
            return;
        }

        RefreshBuffLabels();
        var help = Loc.T(L.Safety.ActiveItemsHelp);
        var removeIndex = -1;
        for (var index = 0; index < items.Count; index++)
        {
            var entry = items[index];
            var inBag = FoodOps.IsAvailable(entry);
            ImGui.PushID(index);
            Gw.BeginRow(ItemTitle(index, entry.Name), default, "##aht_consumables_item");
            DrawStatus(inBag ? BuffName(entry.StatusId) : MissingLabel(entry.StatusId), inBag ? Styling.TextMuted : Styling.AccentRose, help);
            if (Gw.IconButton(removeGlyph, ButtonStyle.Plain, ButtonSize.Small, Loc.T(L.Safety.Remove), Styling.ToGlasswork(Styling.AccentRose)))
            {
                removeIndex = index;
            }

            Gw.EndRow();
            ImGui.PopID();
        }

        if (removeIndex < 0)
        {
            return;
        }

        items.RemoveAt(removeIndex);
        configuration.SaveDebounced();
        pickerRefreshAtMs = 0;
    }

    // The buff the item gives, or that none is left in the bag, centred on the remove button that follows it.
    private static void DrawStatus(string text, Vector4 color, string help)
    {
        var lineTop = ImGui.GetCursorPosY();
        var lineHeight = TextPaint.LineHeight(TextRole.Body, Frame.Look, Frame.Scale);
        ImGui.SetCursorPosY(lineTop + (GlassworkSizes.HitHeight(ButtonSize.Small) - lineHeight) * 0.5f);
        Gw.Text(text, TextRole.Body, Styling.ToGlasswork(color));
        Gw.Tooltip(help);
        ImGui.SameLine();
        ImGui.SetCursorPosY(lineTop);
    }

    // Numbered like the order the items are used in; rebuilt only when the item at that position changes.
    private static string ItemTitle(int index, string name)
    {
        if (index >= itemTitles.Length)
        {
            Array.Resize(ref itemTitles, Math.Max(index + 1, itemTitles.Length * 2));
            Array.Resize(ref itemSources, itemTitles.Length);
        }

        if (!ReferenceEquals(itemSources[index], name))
        {
            itemSources[index] = name;
            itemTitles[index] = string.Concat(NumberText.Of(index + 1), OrdinalSeparator, name);
        }

        return itemTitles[index];
    }

    private static void RefreshPicker(Configuration configuration)
    {
        var now = Environment.TickCount64;
        if (now < pickerRefreshAtMs)
        {
            return;
        }

        pickerRefreshAtMs = now + PickerRefreshMs;
        FoodOps.FillAvailable(pickerItems);
        if (pickerLabels.Length != pickerItems.Count)
        {
            pickerLabels = new string[pickerItems.Count];
        }

        var addedSuffix = string.Concat("  ", Loc.T(L.Safety.Added));
        for (var index = 0; index < pickerItems.Count; index++)
        {
            var entry = pickerItems[index];
            var kind = entry.StatusId == FoodOps.WellFedStatusId ? Loc.T(L.Safety.KindFood) : Loc.T(L.Safety.KindMedicine);
            var suffix = IsQueued(configuration, entry.ItemId) ? addedSuffix : string.Empty;
            pickerLabels[index] = Loc.T(L.Safety.ItemLabel, entry.Name, kind, suffix);
        }
    }

    private static bool IsQueued(Configuration configuration, uint itemId)
    {
        var items = configuration.AutoConsumeItems;
        for (var index = 0; index < items.Count; index++)
        {
            if (items[index].ItemId == itemId)
            {
                return true;
            }
        }

        return false;
    }

    private static string BuffName(uint statusId)
        => statusId == FoodOps.WellFedStatusId ? Loc.T(L.Safety.WellFed) : Loc.T(L.Safety.Medicated);

    private static string MissingLabel(uint statusId)
        => statusId == FoodOps.WellFedStatusId ? wellFedMissing : medicatedMissing;

    // Formatted once per language instead of on every frame.
    private static void RefreshBuffLabels()
    {
        if (ReferenceEquals(buffLabelLanguage, Loc.Current))
        {
            return;
        }

        buffLabelLanguage = Loc.Current;
        wellFedMissing = Loc.T(L.Safety.NoneInBagShort, Loc.T(L.Safety.WellFed));
        medicatedMissing = Loc.T(L.Safety.NoneInBagShort, Loc.T(L.Safety.Medicated));
    }
}
