using AutoHuntTrain.Core.Localization;
using Dalamud.Bindings.ImGui;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class UpkeepSettings
{
    private const int QuietSecondsMax = 120;
    private const int QuietSecondsStep = 5;

    private static ValueText quietText;

    public static void Draw(Configuration configuration)
    {
        DrawTimingGroup(configuration);
        RepairSettings.Draw(configuration);
        ConsumableSettings.Draw(configuration);
        var controller = Plugin.Instance.Controller;
        if (controller.RidesFlags || controller.SpendingBreak)
        {
            DrawSpendingBreak(controller);
        }
    }

    private static void DrawSpendingBreak(Core.Tasks.AutoHuntController controller)
    {
        if (Gw.BeginSection(Loc.T(L.Conductor.SpendingSection)))
        {
            ImGui.TextWrapped(Loc.T(L.Conductor.SpendingHelp));
            if (!controller.SpendingBreak)
            {
                ImGui.BeginDisabled(!controller.CanBeginSpendingBreak);
                if (ImGui.Button(Loc.T(L.Conductor.SpendingPauseButton))) controller.BeginSpendingBreak();
                ImGui.EndDisabled();
            }
            else
            {
                ImGui.TextWrapped(Loc.T(L.Conductor.SpendingWaiting));
                ImGui.BeginDisabled(!controller.CanResumeSpendingBreak);
                if (ImGui.Button(Loc.T(L.Conductor.SpendingResumeButton))) controller.ResumeSpendingBreak();
                ImGui.EndDisabled();
                ImGui.SameLine();
                if (ImGui.Button(Loc.T(L.Conductor.SpendingStopButton))) controller.StopByPlayer();
            }
            ImGui.TextWrapped(Plugin.Instance.ConductorBoard.CurrencyPreview());
        }
        Gw.EndSection();
    }

    private static void DrawTimingGroup(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Safety.UpkeepTiming)))
        {
            var seconds = configuration.UpkeepQuietSeconds;
            if (SettingsControls.StepperRow(Loc.T(L.Safety.UpkeepQuiet), quietText.For(seconds, Loc.T(L.Safety.SecondsFormat)), Loc.T(L.Safety.UpkeepQuietHelp),
                    "##aht_upkeep_quiet", ref seconds, Configuration.UpkeepQuietSecondsMin, QuietSecondsMax, QuietSecondsStep))
            {
                configuration.UpkeepQuietSeconds = seconds;
                configuration.SaveDebounced();
            }
        }

        Gw.EndSection();
    }
}
