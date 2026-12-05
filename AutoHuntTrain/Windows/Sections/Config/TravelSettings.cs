using AutoHuntTrain.Core.Localization;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class TravelSettings
{
    private const int TeleportWaitSecondsMin = 0;
    private const int TeleportWaitSecondsStep = 15;
    private const int LandingDistanceStep = 10;

    private static readonly FlagTeleportMode[] teleportModeOrder = [FlagTeleportMode.TeleportMyself, FlagTeleportMode.WaitForTeleport];

    // Ordered like teleportModeOrder, because the picked index reads all three.
    private static readonly LocString[] TeleportModeNames = [L.Ride.TeleportMyselfName, L.Ride.WaitForTeleportName];
    private static readonly LocString[] TeleportModeDetails = [L.Ride.TeleportMyselfDetail, L.Ride.WaitForTeleportDetail];
    private static readonly string[] teleportModeLabels = new string[TeleportModeNames.Length];

    private static ValueText teleportWaitText;
    private static ValueText landingDistanceText;

    public static void Draw(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Ride.TravelGroup)))
        {
            DrawTeleportModeRow(configuration);

            using (var wait = Motion.PushSection("##aht_travel_teleportwait", configuration.FlagTeleportMode == FlagTeleportMode.WaitForTeleport))
            {
                if (wait is not null)
                {
                    DrawTeleportWaitStepper(configuration);
                }
            }

            var acceptTeleports = configuration.AcceptPartyTeleports;
            if (SettingsControls.ToggleRow(Loc.T(L.Ride.AcceptTeleports), Loc.T(L.Ride.AcceptTeleportsHelp), "##aht_travel_acceptteleports", ref acceptTeleports))
            {
                configuration.AcceptPartyTeleports = acceptTeleports;
                configuration.SaveDebounced();
            }

            var landEarly = configuration.LandBeforeFlag;
            if (SettingsControls.ToggleRow(Loc.T(L.Ride.LandEarly), Loc.T(L.Ride.LandEarlyHelp), "##aht_travel_landearly", ref landEarly))
            {
                configuration.LandBeforeFlag = landEarly;
                configuration.SaveDebounced();
            }

            using (var distance = Motion.PushSection("##aht_travel_landearly_distance", configuration.LandBeforeFlag))
            {
                if (distance is not null)
                {
                    DrawLandingDistanceStepper(configuration);
                }
            }
        }

        Gw.EndSection();
    }

    private static void DrawTeleportModeRow(Configuration configuration)
    {
        SettingsControls.Translate(TeleportModeNames, teleportModeLabels);
        var selected = Math.Max(0, Array.IndexOf(teleportModeOrder, configuration.FlagTeleportMode));
        if (!SettingsControls.ComboRow(Loc.T(L.Ride.FlagTeleport), Loc.T(TeleportModeDetails[selected]), Loc.T(L.Ride.FlagTeleportHelp), "##aht_travel_flagteleport",
                ref selected, teleportModeLabels))
        {
            return;
        }

        configuration.FlagTeleportMode = teleportModeOrder[selected];
        configuration.SaveDebounced();
    }

    private static void DrawLandingDistanceStepper(Configuration configuration)
    {
        var meters = configuration.LandBeforeFlagMeters;
        if (!SettingsControls.StepperRow(Loc.T(L.Ride.LandEarlyDistance), landingDistanceText.For(meters, Loc.T(L.Ride.YalmsFormat)), Loc.T(L.Ride.LandEarlyDistanceHelp),
                "##aht_travel_landearly_meters", ref meters, Configuration.LandBeforeFlagMetersMin, Configuration.LandBeforeFlagMetersMax, LandingDistanceStep))
        {
            return;
        }

        configuration.LandBeforeFlagMeters = meters;
        configuration.SaveDebounced();
    }

    private static void DrawTeleportWaitStepper(Configuration configuration)
    {
        var seconds = configuration.FlagTeleportWaitSeconds;
        if (!SettingsControls.StepperRow(Loc.T(L.Ride.TeleportWait), teleportWaitText.For(seconds, Loc.T(L.Safety.SecondsFormat)), Loc.T(L.Ride.TeleportWaitHelp),
                "##aht_travel_teleportwait_seconds", ref seconds, TeleportWaitSecondsMin, Configuration.FlagTeleportWaitSecondsMax, TeleportWaitSecondsStep))
        {
            return;
        }

        configuration.FlagTeleportWaitSeconds = seconds;
        configuration.SaveDebounced();
    }
}
