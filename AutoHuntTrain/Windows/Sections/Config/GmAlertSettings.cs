using AutoHuntTrain.Core.Game.Watchers;
using AutoHuntTrain.Core.Localization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class GmAlertSettings
{
    private const int BeepCountMin = 1;
    private const int BeepCountMax = 20;
    private const int BeepLengthMinMs = 50;
    private const int BeepLengthMaxMs = 1000;
    private const int BeepPitchMinHz = 100;
    private const int BeepPitchMaxHz = 5000;
    private const int CommandMaxLength = 200;
    private const string CommandHint = "/logout";
    private const string OrdinalSeparator = ".  ";

    private static readonly string removeGlyph = FontAwesomeIcon.Times.ToIconString();

    private static string commandDraft = string.Empty;
    private static string[] commandTitles = [];
    private static string[] commandSources = [];
    private static SliderFormat beepCountFormat;
    private static SliderFormat beepLengthFormat;
    private static SliderFormat beepPitchFormat;

    public static void Draw(Configuration configuration)
    {
        DrawAlertsGroup(configuration);
        DrawActionsGroup(configuration);
    }

    private static void DrawAlertsGroup(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Safety.GmAlerts)))
        {
            var stopRun = configuration.GmAlertStopRun;
            if (SettingsControls.ToggleRow(Loc.T(L.Safety.GmStopRun), Loc.T(L.Safety.GmStopRunHelp), "##aht_gm_stop", ref stopRun))
            {
                configuration.GmAlertStopRun = stopRun;
                configuration.SaveDebounced();
            }

            var toast = configuration.GmAlertToast;
            if (SettingsControls.ToggleRow(Loc.T(L.Safety.GmToast), Loc.T(L.Safety.GmToastHelp), "##aht_gm_toast", ref toast))
            {
                configuration.GmAlertToast = toast;
                configuration.SaveDebounced();
            }

            var chat = configuration.GmAlertChat;
            if (SettingsControls.ToggleRow(Loc.T(L.Safety.GmChat), Loc.T(L.Safety.GmChatHelp), "##aht_gm_chat", ref chat))
            {
                configuration.GmAlertChat = chat;
                configuration.SaveDebounced();
            }

            var sound = configuration.GmAlertSound;
            if (SettingsControls.ToggleRow(Loc.T(L.Safety.GmSound), Loc.T(L.Safety.GmSoundHelp), "##aht_gm_sound", ref sound))
            {
                configuration.GmAlertSound = sound;
                configuration.SaveDebounced();
            }

            using (var beep = Motion.PushSection("##aht_gm_beep", configuration.GmAlertSound))
            {
                if (beep is not null)
                {
                    DrawBeepRows(configuration);
                }
            }
        }

        Gw.EndSection();
    }

    private static void DrawBeepRows(Configuration configuration)
    {
        var count = configuration.GmAlertBeepCount;
        if (SettingsControls.SliderRow(Loc.T(L.Safety.BeepCount), Loc.T(L.Safety.BeepCountHelp), "##aht_gm_beep_count", ref count,
                BeepCountMin, BeepCountMax, beepCountFormat.For(Loc.T(L.Safety.BeepCountFormat))))
        {
            configuration.GmAlertBeepCount = Math.Clamp(count, BeepCountMin, BeepCountMax);
            configuration.SaveDebounced();
        }

        var length = configuration.GmAlertBeepDurationMs;
        if (SettingsControls.SliderRow(Loc.T(L.Safety.BeepLength), Loc.T(L.Safety.BeepLengthHelp), "##aht_gm_beep_length", ref length,
                BeepLengthMinMs, BeepLengthMaxMs, beepLengthFormat.For(Loc.T(L.Safety.BeepLengthFormat))))
        {
            configuration.GmAlertBeepDurationMs = Math.Clamp(length, BeepLengthMinMs, BeepLengthMaxMs);
            configuration.SaveDebounced();
        }

        var pitch = configuration.GmAlertBeepFrequencyHz;
        if (SettingsControls.SliderRow(Loc.T(L.Safety.BeepPitch), Loc.T(L.Safety.BeepPitchHelp), "##aht_gm_beep_pitch", ref pitch,
                BeepPitchMinHz, BeepPitchMaxHz, beepPitchFormat.For(Loc.T(L.Safety.BeepPitchFormat))))
        {
            configuration.GmAlertBeepFrequencyHz = Math.Clamp(pitch, BeepPitchMinHz, BeepPitchMaxHz);
            configuration.SaveDebounced();
        }

        Gw.BeginRow(Loc.T(L.Safety.Test), default, "##aht_gm_beep_test");
        if (Gw.Button(Loc.T(L.Safety.Preview), ButtonStyle.Tinted, ButtonSize.Small, default, 0f, Styling.ToGlasswork(Styling.AccentAmber)))
        {
            GmAlertWatcher.PlayBeeps(configuration.GmAlertBeepCount, configuration.GmAlertBeepFrequencyHz, configuration.GmAlertBeepDurationMs);
        }

        Gw.EndRow();
    }

    private static void DrawActionsGroup(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Safety.GmActions)))
        {
            DrawCommandInput(configuration);
            DrawCommandList(configuration);

            var kill = configuration.GmAlertKillGame;
            if (SettingsControls.ToggleRow(Loc.T(L.Safety.GmKill), Loc.T(L.Safety.GmKillHelp), "##aht_gm_kill", ref kill))
            {
                configuration.GmAlertKillGame = kill;
                configuration.SaveDebounced();
            }
        }

        Gw.EndSection();
    }

    private static void DrawCommandInput(Configuration configuration)
    {
        var input = commandDraft;
        Gw.BeginRow(Loc.T(L.Safety.GmCommands), default, "##aht_gm_commands_row");
        ImGui.SetNextItemWidth(SettingsControls.FieldWidth * ImGuiHelpers.GlobalScale);
        ImGui.PushID("aht_gm_command_input");
        var entered = Gw.TextField(ref input, CommandHint, default, CommandMaxLength, false, default, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.PopID();
        Gw.TooltipFor(ImGui.IsItemHovered() && !ImGui.IsItemActive(), Loc.T(L.Safety.GmCommandsHelp));
        commandDraft = input;
        ImGui.SameLine();
        var added = Gw.Button(Loc.T(L.Safety.Add), ButtonStyle.Tinted, ButtonSize.Small, default, 0f, Styling.ToGlasswork(Styling.AccentMint));
        Gw.EndRow();
        if (!entered && !added)
        {
            return;
        }

        AddCommand(configuration, commandDraft);
        commandDraft = string.Empty;
    }

    private static void DrawCommandList(Configuration configuration)
    {
        var commands = configuration.GmAlertCommands;
        if (commands.Count == 0)
        {
            SettingsControls.Note(Loc.T(L.Safety.NoCommands));
            return;
        }

        var removeIndex = -1;
        for (var index = 0; index < commands.Count; index++)
        {
            ImGui.PushID(index);
            Gw.BeginRow(CommandTitle(index, commands[index]), default, "##aht_gm_command");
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

        commands.RemoveAt(removeIndex);
        configuration.SaveDebounced();
    }

    // Numbered like the order the commands run in; rebuilt only when the command at that position changes.
    private static string CommandTitle(int index, string command)
    {
        if (index >= commandTitles.Length)
        {
            Array.Resize(ref commandTitles, Math.Max(index + 1, commandTitles.Length * 2));
            Array.Resize(ref commandSources, commandTitles.Length);
        }

        if (!ReferenceEquals(commandSources[index], command))
        {
            commandSources[index] = command;
            commandTitles[index] = string.Concat(NumberText.Of(index + 1), OrdinalSeparator, command);
        }

        return commandTitles[index];
    }

    private static void AddCommand(Configuration configuration, string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
        {
            return;
        }

        var command = trimmed.StartsWith('/') ? trimmed : string.Concat("/", trimmed);
        if (configuration.GmAlertCommands.Contains(command))
        {
            return;
        }

        configuration.GmAlertCommands.Add(command);
        configuration.SaveDebounced();
    }
}
