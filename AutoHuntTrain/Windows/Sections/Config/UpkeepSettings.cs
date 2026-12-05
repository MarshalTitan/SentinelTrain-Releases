using AutoHuntTrain.Core.Localization;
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
