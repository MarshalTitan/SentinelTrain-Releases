using AutoHuntTrain.Core;
using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Localization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class HumanizerSettings
{
    private const float RangeSliderWidth = 130f;
    private const string RangeMinimumId = "##minimum";
    private const string RangeMaximumId = "##maximum";
    // Fetching a preset serializes it on the combat plugin's side, so the module check is refreshed only this often.
    private const long ModuleCheckIntervalMs = 5_000;

    private readonly record struct DelayRow(HumanAction Action, LocString Label, LocString Help, string Id);

    private static readonly DelayRow[] rows =
    [
        new(HumanAction.MoveOff, L.Humanizer.MoveOff, L.Humanizer.MoveOffHelp, "##aht_human_moveoff"),
        new(HumanAction.Teleport, L.Humanizer.Teleport, L.Humanizer.TeleportHelp, "##aht_human_teleport"),
        new(HumanAction.Engage, L.Humanizer.Engage, L.Humanizer.EngageHelp, "##aht_human_engage"),
        new(HumanAction.AcceptInvite, L.Humanizer.Invite, L.Humanizer.InviteHelp, "##aht_human_invite"),
        new(HumanAction.AcceptTeleport, L.Humanizer.TeleportOffer, L.Humanizer.TeleportOfferHelp, "##aht_human_teleportoffer"),
        new(HumanAction.LookingForGroup, L.Humanizer.Shout, L.Humanizer.ShoutHelp, "##aht_human_shout"),
        new(HumanAction.PartyFinder, L.Humanizer.PartyFinder, L.Humanizer.PartyFinderHelp, "##aht_human_partyfinder"),
    ];

    // Ordered like the combat plugin's options in DodgeTuning.
    private static readonly LocString[] delayLevelNames = [L.Humanizer.LevelNone, L.Humanizer.DelayShort, L.Humanizer.DelayLong];
    private static readonly LocString[] roomLevelNames = [L.Humanizer.LevelNone, L.Humanizer.RoomSmall, L.Humanizer.RoomMedium, L.Humanizer.RoomLarge];
    private static readonly string[] delayLabels = new string[delayLevelNames.Length];
    private static readonly string[] roomLabels = new string[roomLevelNames.Length];

    private static long moduleCheckAtMs;
    private static int presetMissingModule = -1;
    private static CachedText missingModuleNote;
    private static SliderFormat secondsFormat;

    public static void Draw(Configuration configuration)
    {
        DrawReactionGroup(configuration);
        DrawCombatMovementGroup(configuration);
    }

    private static void DrawReactionGroup(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Humanizer.Group)))
        {
            var enabled = configuration.HumanizerEnabled;
            if (SettingsControls.ToggleRow(Loc.T(L.Humanizer.Enabled), Loc.T(L.Humanizer.EnabledHelp), "##aht_human_enabled", ref enabled))
            {
                configuration.HumanizerEnabled = enabled;
                configuration.SaveDebounced();
            }

            using (var delays = Motion.PushSection("##aht_human_delays", configuration.HumanizerEnabled))
            {
                if (delays is not null)
                {
                    DrawDelayRows(configuration);
                }
            }
        }

        Gw.EndSection();
    }

    private static void DrawDelayRows(Configuration configuration)
    {
        var format = secondsFormat.For(Loc.T(L.Humanizer.SecondsFormat));
        var separator = Loc.T(L.Humanizer.RangeTo);
        for (var index = 0; index < rows.Length; index++)
        {
            DrawRange(configuration, rows[index], format, separator);
        }
    }

    private static void DrawCombatMovementGroup(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Humanizer.CombatMovement)))
        {
            var enabled = configuration.CombatMovementEnabled;
            if (SettingsControls.ToggleRow(Loc.T(L.Humanizer.CombatMovementEnable), Loc.T(L.Humanizer.CombatMovementEnableHelp), "##aht_human_combat_on", ref enabled))
            {
                configuration.CombatMovementEnabled = enabled;
                configuration.SaveDebounced();
            }

            using (Motion.PushSwitch("##aht_human_combat_body", configuration.CombatMovementEnabled))
            {
                DrawCombatMovementBody(configuration);
            }
        }

        Gw.EndSection();
    }

    private static void DrawCombatMovementBody(Configuration configuration)
    {
        if (!configuration.CombatMovementEnabled)
        {
            SettingsControls.Note(Loc.T(L.Humanizer.CombatMovementOff));
            return;
        }

        SettingsControls.Translate(delayLevelNames, delayLabels);
        SettingsControls.Translate(roomLevelNames, roomLabels);

        var dodgeLowest = configuration.DodgeDelayMinLevel;
        var dodgeHighest = configuration.DodgeDelayMaxLevel;
        if (SettingsControls.ComboRangeRow(Loc.T(L.Humanizer.DodgeDelay), Loc.T(L.Humanizer.DodgeDelayHelp), "##aht_human_dodge", ref dodgeLowest, ref dodgeHighest, delayLabels))
        {
            configuration.DodgeDelayMinLevel = dodgeLowest;
            configuration.DodgeDelayMaxLevel = dodgeHighest;
            configuration.SaveDebounced();
        }

        var moveLowest = configuration.MovementDelayMinLevel;
        var moveHighest = configuration.MovementDelayMaxLevel;
        if (SettingsControls.ComboRangeRow(Loc.T(L.Humanizer.MoveDelay), Loc.T(L.Humanizer.MoveDelayHelp), "##aht_human_move", ref moveLowest, ref moveHighest, delayLabels))
        {
            configuration.MovementDelayMinLevel = moveLowest;
            configuration.MovementDelayMaxLevel = moveHighest;
            configuration.SaveDebounced();
        }

        var roomLowest = configuration.DangerRoomMinLevel;
        var roomHighest = configuration.DangerRoomMaxLevel;
        if (SettingsControls.ComboRangeRow(Loc.T(L.Humanizer.DangerRoom), Loc.T(L.Humanizer.DangerRoomHelp), "##aht_human_room", ref roomLowest, ref roomHighest, roomLabels))
        {
            configuration.DangerRoomMinLevel = roomLowest;
            configuration.DangerRoomMaxLevel = roomHighest;
            configuration.SaveDebounced();
        }

        var missing = PresetMissingMovementModule();
        if (missing >= 0)
        {
            SettingsControls.Note(missingModuleNote.Get(missing, static index => Loc.T(L.Humanizer.CombatMovementNoModule, HuntCombatPreset.Names[index])), Styling.AccentAmber);
        }
    }

    // The first bundled preset without the module, or -1 when each has it or the combat plugin did not answer.
    private static int PresetMissingMovementModule()
    {
        var now = Environment.TickCount64;
        if (now < moduleCheckAtMs)
        {
            return presetMissingModule;
        }

        moduleCheckAtMs = now + ModuleCheckIntervalMs;
        presetMissingModule = -1;
        var presets = HuntCombatPreset.Names;
        for (var presetIndex = 0; presetIndex < presets.Length; presetIndex++)
        {
            if (DodgeTuning.PresetHasMovementModule(presets[presetIndex]) == false)
            {
                presetMissingModule = presetIndex;
                break;
            }
        }

        return presetMissingModule;
    }

    // The two ends move on their own, as they always have; the humanizer orders them when it rolls a delay.
    private static void DrawRange(Configuration configuration, in DelayRow row, string format, string separator)
    {
        var width = RangeSliderWidth * ImGuiHelpers.GlobalScale;
        var help = Loc.T(row.Help);
        var range = configuration.DelayFor(row.Action);
        var shortest = range.MinSeconds;
        var longest = range.MaxSeconds;

        Gw.BeginRow(Loc.T(row.Label), default, row.Id);
        var lineTop = ImGui.GetCursorPosY();
        ImGui.SetNextItemWidth(width);
        var changed = Gw.Slider(ref shortest, Humanizer.SecondsMin, Humanizer.SecondsMax, RangeMinimumId, Humanizer.SecondsStep, format);
        Gw.Tooltip(help);
        SettingsControls.DrawBetween(separator, lineTop, ImGui.GetItemRectSize().Y);
        ImGui.SetNextItemWidth(width);
        changed |= Gw.Slider(ref longest, Humanizer.SecondsMin, Humanizer.SecondsMax, RangeMaximumId, Humanizer.SecondsStep, format);
        Gw.Tooltip(help);
        Gw.EndRow();
        if (!changed)
        {
            return;
        }

        configuration.SetDelay(row.Action, new DelayRange(shortest, longest));
        configuration.SaveDebounced();
    }
}
