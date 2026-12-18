using AutoHuntTrain.Core.Game.Player;
using AutoHuntTrain.Core.Localization;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class EngagementSettings
{
    private const int PullWaitSecondsMin = 15;
    private const int PullWaitSecondsMax = 600;
    private const int PullWaitSecondsStep = 15;
    // Reading the gear set list walks all 100 sets, so the picker reads it again at most this often.
    private const int GearsetRefreshMs = 1_000;
    // The game's 100 gear sets plus the row for no pick.
    private const int GearsetRows = 101;

    private static readonly int[] gearsetNumbers = new int[GearsetRows];
    private static readonly string[] gearsetLabels = new string[GearsetRows];
    private static int gearsetCount = 1;
    private static long nextGearsetRefreshAtMs;
    private static ValueText pullWaitText;

    public static void Draw(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Ride.EngagementGroup)))
        {
            SettingsControls.Note("Train rides wait for a local A rank at 95% HP or below. Warriors open with Tomahawk. S detours never change maps.");
            SettingsControls.Note("Before changing maps, Train listens for corrections for 3 seconds. It stays here for off-route links, a conductor warning or two riders warning about the same link.");
            var confirm = configuration.ConfirmSharedSpawns;
            if (SettingsControls.ToggleRow("Check shared spawns on approach",
                "Follow valid same-map links immediately. Check unlabelled shared spawns on approach and hold back if unconfirmed. Teleport safeguards always apply.",
                "##strain_confirm_shared", ref confirm))
            {
                configuration.ConfirmSharedSpawns = confirm;
                configuration.SaveDebounced();
            }

            DrawPullWaitStepper(configuration);

            var endCredited = configuration.EndWhenAllCredited;
            if (SettingsControls.ToggleRow(Loc.T(L.Ride.EndWhenAllCredited), Loc.T(L.Ride.EndWhenAllCreditedHelp), "##aht_engage_endcredited", ref endCredited))
            {
                configuration.EndWhenAllCredited = endCredited;
                configuration.SaveDebounced();
            }

            var tagRanged = configuration.TagWithRangedAttacks;
            if (SettingsControls.ToggleRow(Loc.T(L.Ride.TagWithRanged), Loc.T(L.Ride.TagWithRangedHelp), "##aht_engage_tagranged", ref tagRanged))
            {
                configuration.TagWithRangedAttacks = tagRanged;
                configuration.SaveDebounced();
            }

            var jobSwap = configuration.SwapToBattleGearset;
            if (SettingsControls.ToggleRow(Loc.T(L.Ride.JobSwap), Loc.T(L.Ride.JobSwapHelp), "##aht_engage_jobswap", ref jobSwap))
            {
                configuration.SwapToBattleGearset = jobSwap;
                configuration.SaveDebounced();
            }

            using (var picker = Motion.PushSection("##aht_engage_gearset", configuration.SwapToBattleGearset))
            {
                if (picker is not null)
                {
                    DrawGearsetRow(configuration);
                }
            }
        }

        Gw.EndSection();
    }

    private static void DrawGearsetRow(Configuration configuration)
    {
        RefreshGearsets(configuration.BattleGearsetNumber);
        var selected = 0;
        for (var index = 1; index < gearsetCount; index++)
        {
            if (gearsetNumbers[index] == configuration.BattleGearsetNumber)
            {
                selected = index;
                break;
            }
        }

        if (!SettingsControls.ComboRow(Loc.T(L.Ride.BattleGearset), string.Empty, Loc.T(L.Ride.BattleGearsetHelp), "##aht_engage_gearset_combo", ref selected,
                gearsetLabels.AsSpan(0, gearsetCount), true))
        {
            return;
        }

        configuration.BattleGearsetNumber = gearsetNumbers[selected];
        nextGearsetRefreshAtMs = 0;
        configuration.SaveDebounced();
    }

    // The first row stands for no pick, or for a picked number that holds no battle gear set on this character.
    private static void RefreshGearsets(int picked)
    {
        var now = Environment.TickCount64;
        if (now < nextGearsetRefreshAtMs)
        {
            return;
        }

        nextGearsetRefreshAtMs = now + GearsetRefreshMs;
        gearsetNumbers[0] = BattleGearset.NoGearset;
        gearsetCount = 1 + BattleGearset.FillBattleGearsets(gearsetNumbers.AsSpan(1), gearsetLabels.AsSpan(1));
        var found = false;
        for (var index = 1; index < gearsetCount && !found; index++)
        {
            found = gearsetNumbers[index] == picked;
        }

        gearsetLabels[0] = picked == BattleGearset.NoGearset || found ? Loc.T(L.Ride.GearsetNone) : Loc.T(L.Ride.GearsetMissing, picked);
    }

    private static void DrawPullWaitStepper(Configuration configuration)
    {
        var seconds = configuration.PullWaitSeconds;
        if (!SettingsControls.StepperRow(Loc.T(L.Ride.PullWait), pullWaitText.For(seconds, Loc.T(L.Safety.SecondsFormat)), Loc.T(L.Ride.PullWaitHelp),
                "##aht_engage_pullwait", ref seconds, PullWaitSecondsMin, PullWaitSecondsMax, PullWaitSecondsStep))
        {
            return;
        }

        configuration.PullWaitSeconds = seconds;
        configuration.SaveDebounced();
    }
}
