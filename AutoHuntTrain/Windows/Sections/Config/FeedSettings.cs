using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Core.Travel;
using Dalamud.Bindings.ImGui;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class FeedSettings
{
    private const int LeadSecondsMin = 0;
    private const int LeadSecondsMax = 900;
    private const int LeadSecondsStep = 30;
    private const int SnoozeMinutesMin = 5;
    private const int SnoozeMinutesMax = 180;
    private const int SnoozeMinutesStep = 5;
    private const string DataCenterToggleId = "##aht_feed_datacenter";

    private static readonly GroupRow[] groupRows =
    [
        new(ExpansionGroup.Centurio, L.Feed.AutoJoinCenturio, "##aht_feed_centurio"),
        new(ExpansionGroup.Shadowbringers, L.Feed.AutoJoinShadowbringers, "##aht_feed_shb"),
        new(ExpansionGroup.Endwalker, L.Feed.AutoJoinEndwalker, "##aht_feed_ew"),
        new(ExpansionGroup.Dawntrail, L.Feed.AutoJoinDawntrail, "##aht_feed_dt"),
    ];

    private static ValueText leadText;
    private static ValueText snoozeText;

    public static void Draw(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Feed.AutoJoinGroup)))
        {
            for (var index = 0; index < groupRows.Length; index++)
            {
                DrawGroupToggle(configuration, groupRows[index]);
            }

            SettingsControls.HeaderRow(Loc.T(L.Feed.DataCenters), "##aht_feed_datacenters_row");
            DrawDataCenterList(configuration);

            var catchUp = configuration.UseSonarCatchUp;
            if (SettingsControls.ToggleRow("Catch up with Sonar", "While waiting for the first conductor link, travel to the latest A-rank death map for this world and expansion. Requires Sonar A-rank death alerts.", "##sentinel_sonar_catchup", ref catchUp))
            {
                configuration.UseSonarCatchUp = catchUp;
                configuration.SaveDebounced();
            }

            var guest = configuration.UseFaloopCatchUp;
            if (SettingsControls.ToggleRow("Catch up with Faloop", "Check faloop.app for recent A-rank resets when searching for a conductor and on ride links. Guest checks request the data center at most once every 30 seconds. Travel never waits for a new report on a verified link.", "##sentinel_faloop_catchup", ref guest))
            {
                configuration.UseFaloopCatchUp = guest;
                configuration.SaveDebounced();
            }

            var crossDataCenter = configuration.AllowCrossDataCenterRides;
            if (SettingsControls.ToggleRow(Loc.T(L.Feed.CrossDataCenter), Loc.T(L.Feed.CrossDataCenterHelp), "##aht_feed_crossdc", ref crossDataCenter))
            {
                configuration.AllowCrossDataCenterRides = crossDataCenter;
                configuration.SaveDebounced();
            }

            var lead = configuration.MinimumLeadSeconds;
            if (SettingsControls.StepperRow(Loc.T(L.Feed.MinimumLead), leadText.For(lead, Loc.T(L.Safety.SecondsFormat)), Loc.T(L.Feed.MinimumLeadHelp),
                    "##aht_feed_lead", ref lead, LeadSecondsMin, LeadSecondsMax, LeadSecondsStep))
            {
                configuration.MinimumLeadSeconds = lead;
                configuration.SaveDebounced();
            }

            var snooze = configuration.SnoozeMinutes;
            if (SettingsControls.StepperRow(Loc.T(L.Feed.SnoozeLength), snoozeText.For(snooze, Loc.T(L.Safety.MinutesFormat)), Loc.T(L.Feed.SnoozeLengthHelp),
                    "##aht_feed_snooze", ref snooze, SnoozeMinutesMin, SnoozeMinutesMax, SnoozeMinutesStep))
            {
                configuration.SnoozeMinutes = snooze;
                configuration.SaveDebounced();
            }
        }

        Gw.EndSection();
    }

    private static void DrawGroupToggle(Configuration configuration, in GroupRow row)
    {
        var enabled = configuration.IsGroupEnabled(row.Group);
        if (!SettingsControls.ToggleRow(Loc.T(row.Label), Loc.T(L.Feed.AutoJoinHelp), row.Id, ref enabled))
        {
            return;
        }

        configuration.SetGroupEnabled(row.Group, enabled);
        configuration.SaveDebounced();
    }

    // With nothing ticked the home data center counts as ticked; the first tick elsewhere keeps it that way, so a
    // player adding a data center does not silently lose their own.
    private static void DrawDataCenterList(Configuration configuration)
    {
        if (!Worlds.TryHome(out var home))
        {
            SettingsControls.Note(Loc.T(L.Feed.NoHomeRegion));
            return;
        }

        var dataCenters = Worlds.DataCentersIn(home.Region);
        var noneListed = configuration.AllowedDataCenters.Length == 0;
        var help = Loc.T(L.Feed.DataCentersHelp);
        var homeMarker = Loc.T(L.Feed.HomeMarker);
        for (var index = 0; index < dataCenters.Length; index++)
        {
            var dataCenter = dataCenters[index];
            var isHome = dataCenter.Id == home.DataCenterId;
            var selected = configuration.ListsDataCenter(dataCenter.Name) || (noneListed && isHome);
            ImGui.PushID((int)dataCenter.Id);
            Gw.BeginRow(dataCenter.Name, isHome ? homeMarker : string.Empty, DataCenterToggleId);
            var changed = Gw.Toggle(ref selected, DataCenterToggleId);
            Gw.Tooltip(help);
            Gw.EndRow();
            ImGui.PopID();
            if (!changed)
            {
                continue;
            }

            if (selected && noneListed && !isHome)
            {
                configuration.SetDataCenterAllowed(home.DataCenterName, true);
            }

            configuration.SetDataCenterAllowed(dataCenter.Name, selected);
            configuration.SaveDebounced();
        }
    }

    private readonly record struct GroupRow(ExpansionGroup Group, LocString Label, string Id);
}
