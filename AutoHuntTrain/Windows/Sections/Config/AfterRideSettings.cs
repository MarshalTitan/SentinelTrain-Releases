using AutoHuntTrain.Core.Localization;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class AfterRideSettings
{
    private static readonly AfterRunAction[] afterRunOrder =
        [AfterRunAction.StayLoggedIn, AfterRunAction.WaitInUldah, AfterRunAction.ReturnToInn, AfterRunAction.Logout, AfterRunAction.CloseGame];

    // Ordered like afterRunOrder, because the picked index reads all three.
    private static readonly LocString[] AfterRunNames = [L.Train.AfterStayName, L.Train.AfterUldahName, L.Train.AfterInnName, L.Train.AfterLogoutName, L.Train.AfterCloseName];
    private static readonly LocString[] AfterRunDetails = [L.Train.AfterStayDetail, L.Train.AfterUldahDetail, L.Train.AfterInnDetail, L.Train.AfterLogoutDetail, L.Train.AfterCloseDetail];
    private static readonly string[] afterRunLabels = new string[AfterRunNames.Length];

    public static void Draw(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Train.WhenDone)))
        {
            DrawAfterRunRow(configuration);
            if (configuration.AfterRun != AfterRunAction.WaitInUldah)
            {
                DrawTravelOptions(configuration);
            }
        }

        Gw.EndSection();
    }

    private static void DrawTravelOptions(Configuration configuration)
    {
        var returnHome = configuration.ReturnHomeAfterRide;
        if (SettingsControls.ToggleRow(Loc.T(L.Train.ReturnHome), Loc.T(L.Train.ReturnHomeHelp), "##aht_general_returnhome", ref returnHome))
        {
            configuration.ReturnHomeAfterRide = returnHome;
            configuration.SaveDebounced();
        }

        var stayForNext = configuration.StayForNextTrain;
        if (SettingsControls.ToggleRow(Loc.T(L.Train.StayForNext), Loc.T(L.Train.StayForNextHelp), "##aht_general_stayfornext", ref stayForNext))
        {
            configuration.StayForNextTrain = stayForNext;
            configuration.SaveDebounced();
        }
    }

    private static void DrawAfterRunRow(Configuration configuration)
    {
        SettingsControls.Translate(AfterRunNames, afterRunLabels);
        var selected = Math.Max(0, Array.IndexOf(afterRunOrder, configuration.AfterRun));
        if (!SettingsControls.ComboRow(Loc.T(L.Train.WhenDone), Loc.T(AfterRunDetails[selected]), Loc.T(L.Train.WhenDoneHelp), "##aht_general_afterride",
                ref selected, afterRunLabels))
        {
            return;
        }

        configuration.AfterRun = afterRunOrder[selected];
        configuration.SaveDebounced();
    }
}
