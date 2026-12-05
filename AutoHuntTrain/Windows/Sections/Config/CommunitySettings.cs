using AutoHuntTrain.Core.Localization;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class CommunitySettings
{
    public static void Draw(Configuration c)
    {
        if (Gw.BeginSection(Loc.T(L.Community.Controls)))
        {
            Dalamud.Bindings.ImGui.ImGui.TextWrapped(Loc.T(L.Community.JoinPreviewHelp));
            if (Core.Game.PartyFinderJoinPreview.TryRead(out var preview))
            {
                Dalamud.Bindings.ImGui.ImGui.TextWrapped($"{preview.Name} ({preview.World}) • {preview.Comment}");
                if (Dalamud.Bindings.ImGui.ImGui.Button(Loc.T(L.Community.JoinPreview))) Core.Game.PartyFinderJoinPreview.TryJoin(preview);
            }
            var suspended = c.SuspendAutoJoin;
            if (SettingsControls.ToggleRow(Loc.T(L.Community.Suspend), Loc.T(L.Community.SuspendHelp), "##aht_suspend", ref suspended)) { c.SuspendAutoJoin = suspended; c.SaveDebounced(); }
            var autoS = c.AutoJoinSRanks;
            var sonar = c.SonarManualFeed;
            if (SettingsControls.ToggleRow(Loc.T(L.Community.Sonar), Loc.T(L.Community.SonarHelp), "##aht_sonar_manual", ref sonar)) { c.SonarManualFeed = sonar; c.SaveDebounced(); }
            if (SettingsControls.ToggleRow(Loc.T(L.Community.AutoS), Loc.T(L.Community.AutoSHelp), "##aht_auto_s", ref autoS)) { c.AutoJoinSRanks = autoS; c.SaveDebounced(); }
            var age = c.SRankMaximumAgeSeconds;
            if (SettingsControls.StepperRow(Loc.T(L.Community.Age), age.ToString(), Loc.T(L.Community.AutoSHelp), "##aht_s_age", ref age, 15, 300, 15)) { c.SRankMaximumAgeSeconds = age; c.SaveDebounced(); }
            var kind = Math.Clamp(c.FeedKind, 0, 2);
            string[] kinds = [Loc.T(L.Community.All), Loc.T(L.Community.Trains), Loc.T(L.Community.SRanks)];
            if (SettingsControls.ComboRow(Loc.T(L.Community.Kinds), string.Empty, string.Empty, "##aht_kinds", ref kind, kinds, true)) { c.FeedKind = kind; c.SaveDebounced(); }
            var count = c.ExpectedMarkCount;
            if (SettingsControls.StepperRow(Loc.T(L.Community.Count), count.ToString(), Loc.T(L.Community.CountHelp), "##aht_count", ref count, 0, 200, 1)) { c.ExpectedMarkCount = count; c.SaveDebounced(); }
            var preferred = c.PreferBattleGearset;
            if (SettingsControls.ToggleRow(Loc.T(L.Community.PreferJob), Loc.T(L.Community.PreferJobHelp), "##aht_prefer", ref preferred)) { c.PreferBattleGearset = preferred; c.SaveDebounced(); }
            var once = c.TagOnlyOnce;
            if (SettingsControls.ToggleRow(Loc.T(L.Community.OneTag), Loc.T(L.Community.OneTagHelp), "##aht_one_tag", ref once)) { c.TagOnlyOnce = once; c.SaveDebounced(); }
            var initial = c.RotateAfterInitialTag;
            if (SettingsControls.ToggleRow(Loc.T(L.Community.Initial), Loc.T(L.Community.InitialHelp), "##aht_initial", ref initial)) { c.RotateAfterInitialTag = initial; c.SaveDebounced(); }
            var hold = c.HoldAfterSRankSeconds;
            var spread = c.SpreadWaitingPosition;
            if (SettingsControls.ToggleRow(Loc.T(L.Community.WaitSpread), Loc.T(L.Community.WaitSpreadHelp), "##aht_wait_spread", ref spread)) { c.SpreadWaitingPosition = spread; c.SaveDebounced(); }
            var radius = c.WaitingSpreadRadiusMeters;
            if (SettingsControls.StepperRow(Loc.T(L.Community.WaitRadius), radius.ToString(), Loc.T(L.Community.WaitSpreadHelp), "##aht_wait_radius", ref radius, 3, 12, 1)) { c.WaitingSpreadRadiusMeters = radius; c.SaveDebounced(); }
            if (SettingsControls.StepperRow(Loc.T(L.Community.Hold), hold.ToString(), Loc.T(L.Community.HoldHelp), "##aht_s_hold", ref hold, 0, 120, 5)) { c.HoldAfterSRankSeconds = hold; c.SaveDebounced(); }
            var reopen = c.ReopenOwnedPartyFinder;
            if (SettingsControls.ToggleRow(Loc.T(L.Community.Reopen), Loc.T(L.Community.ReopenHelp), "##aht_pf_reopen", ref reopen)) { c.ReopenOwnedPartyFinder = reopen; c.SaveDebounced(); }
            foreach (var aetheryte in Core.Travel.ZoneAetherytes.TeleportableIn(ECommons.DalamudServices.Svc.ClientState.TerritoryType).Span)
            {
                if (!Core.Travel.ZoneAetherytes.IsAttuned(aetheryte.Id)) continue;
                var extra = c.ExtraAetheryteCosts.GetValueOrDefault(aetheryte.Id);
                if (SettingsControls.StepperRow($"{Loc.T(L.Community.ExitCosts)}: {aetheryte.Name}", extra.ToString(), Loc.T(L.Community.ExitCostsHelp), $"##aht_exit_cost_{aetheryte.Id}", ref extra, 0, 2000, 25)) { c.ExtraAetheryteCosts[aetheryte.Id] = extra; c.SaveDebounced(); }
            }
        }
        Gw.EndSection();
        ConductorBoardSettings.Draw();
    }
}
