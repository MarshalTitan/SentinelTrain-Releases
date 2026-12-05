using AutoHuntTrain.Core;
using AutoHuntTrain.Core.Game.Ops;
using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Core.Travel;
using Dalamud.Bindings.ImGui;
using ECommons.DalamudServices;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class RepairSettings
{
    private const int ThresholdMinPercent = 5;
    private const int ThresholdMaxPercent = 80;
    private const string ThresholdPrintf = "%d%%";

    private static readonly RepairMode[] modes = [RepairMode.SelfThenNpc, RepairMode.SelfOnly, RepairMode.NpcOnly];

    // Ordered like modes, because the picked index reads all three.
    private static readonly LocString[] ModeNames = [L.Safety.RepairSelfThenNpcName, L.Safety.RepairSelfOnlyName, L.Safety.RepairNpcOnlyName];
    private static readonly LocString[] ModeDetails = [L.Safety.RepairSelfThenNpcDetail, L.Safety.RepairSelfOnlyDetail, L.Safety.RepairNpcOnlyDetail];
    private static readonly string[] modeLabels = new string[ModeNames.Length];

    private static RepairNpc? labelledNpc;
    private static LanguageInfo? labelLanguage;
    private static string npcLabel = string.Empty;
    private static SliderFormat thresholdFormat;

    public static void Draw(Configuration configuration)
    {
        DrawTriggerGroup(configuration);
        using var source = Motion.PushSection("##aht_repair_source", configuration.AutoRepair);
        if (source is null)
        {
            return;
        }

        DrawSourceGroup(configuration);
    }

    private static void DrawTriggerGroup(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Safety.RepairTrigger)))
        {
            var autoRepair = configuration.AutoRepair;
            if (SettingsControls.ToggleRow(Loc.T(L.Safety.AutoRepair), Loc.T(L.Safety.AutoRepairHelp), "##aht_repair_on", ref autoRepair))
            {
                configuration.AutoRepair = autoRepair;
                configuration.SaveDebounced();
            }

            using (Motion.PushSwitch("##aht_repair_body", configuration.AutoRepair))
            {
                DrawTriggerBody(configuration);
            }
        }

        Gw.EndSection();
    }

    private static void DrawTriggerBody(Configuration configuration)
    {
        if (!configuration.AutoRepair)
        {
            SettingsControls.Note(Loc.T(L.Safety.AutoRepairOff));
            return;
        }

        var threshold = configuration.AutoRepairThresholdPercent;
        if (!SettingsControls.SliderRow(Loc.T(L.Safety.RepairThreshold), Loc.T(L.Safety.RepairThresholdHelp), "##aht_repair_threshold", ref threshold,
                ThresholdMinPercent, ThresholdMaxPercent, thresholdFormat.For(ThresholdPrintf)))
        {
            return;
        }

        configuration.AutoRepairThresholdPercent = Math.Clamp(threshold, ThresholdMinPercent, ThresholdMaxPercent);
        configuration.SaveDebounced();
    }

    private static void DrawSourceGroup(Configuration configuration)
    {
        var npcAllowed = configuration.RepairMode != RepairMode.SelfOnly;
        if (Gw.BeginSection(Loc.T(L.Safety.RepairSource), npcAllowed ? Loc.T(L.Safety.NpcNote) : default))
        {
            DrawModeRow(configuration);
            using (var npcSection = Motion.PushSection("##aht_repair_npc_section", npcAllowed))
            {
                if (npcSection is not null)
                {
                    DrawCustomNpcRow(configuration);
                }
            }
        }

        Gw.EndSection();
    }

    private static void DrawModeRow(Configuration configuration)
    {
        SettingsControls.Translate(ModeNames, modeLabels);
        var selected = Math.Max(0, Array.IndexOf(modes, configuration.RepairMode));
        if (!SettingsControls.ComboRow(Loc.T(L.Safety.RepairSource), Loc.T(ModeDetails[selected]), Loc.T(L.Safety.RepairSourceHelp), "##aht_repair_mode",
                ref selected, modeLabels))
        {
            return;
        }

        configuration.RepairMode = modes[selected];
        configuration.SaveDebounced();
    }

    private static void DrawCustomNpcRow(Configuration configuration)
    {
        var npc = configuration.PreferredRepairNpc;
        var help = Loc.T(L.Safety.CustomNpcHelp);
        Gw.BeginRow(Loc.T(L.Safety.CustomNpc), npc is null ? Loc.T(L.Safety.NpcNone) : NpcLabel(npc), "##aht_repair_npc");
        if (Gw.Button(Loc.T(L.Safety.SetFromTarget), ButtonStyle.Default, ButtonSize.Small))
        {
            CaptureTarget(configuration);
        }

        Gw.Tooltip(help);
        if (npc is not null)
        {
            ImGui.SameLine();
            if (Gw.Button(Loc.T(L.Common.Clear), ButtonStyle.Default, ButtonSize.Small))
            {
                configuration.PreferredRepairNpc = null;
                configuration.SaveDebounced();
            }

            Gw.Tooltip(help);
        }

        Gw.EndRow();
    }

    private static void CaptureTarget(Configuration configuration)
    {
        var captured = RepairOps.CaptureTargetAsRepairNpc();
        if (captured is null)
        {
            Svc.Chat.PrintError($"{AhtConstants.LogPrefix} {Loc.T(L.Safety.NoTargetChat)}");
            return;
        }

        configuration.PreferredRepairNpc = captured;
        configuration.SaveDebounced();
        Svc.Chat.Print($"{AhtConstants.LogPrefix} {Loc.T(L.Safety.NpcSetChat, captured.Name, TerritoryNames.Of(captured.TerritoryId))}");
    }

    // Formatted once per NPC and language instead of on every frame.
    private static string NpcLabel(RepairNpc npc)
    {
        if (ReferenceEquals(npc, labelledNpc) && ReferenceEquals(Loc.Current, labelLanguage))
        {
            return npcLabel;
        }

        labelledNpc = npc;
        labelLanguage = Loc.Current;
        npcLabel = Loc.T(L.Safety.NpcSet, npc.Name, TerritoryNames.Of(npc.TerritoryId));
        return npcLabel;
    }
}
