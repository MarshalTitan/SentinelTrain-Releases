using AutoHuntTrain.Core.Localization;
using Dalamud.Bindings.ImGui;
using Glasswork.Backend;
using System.Numerics;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class ConductorBoardSettings
{
    private static readonly string[] Channels = ["/echo", "/sh", "/p", "/l1", "/l2", "/l3", "/l4", "/l5", "/l6", "/l7", "/l8",
        "/cwl1", "/cwl2", "/cwl3", "/cwl4", "/cwl5", "/cwl6", "/cwl7", "/cwl8"];

    public static void Draw()
    {
        var plugin = Plugin.Instance;
        var board = plugin.ConductorBoard;
        var controller = plugin.Controller;
        if (Gw.BeginSection(Loc.T(L.Conductor.Section)))
        {
            ImGui.TextWrapped(Loc.T(L.Conductor.Help));
            ImGui.BeginDisabled(board.Active || controller.Running || controller.Settling);
            ImGui.TextUnformatted(Loc.T(L.Conductor.Input));
            var json = board.InputJson;
            if (ImGui.InputTextMultiline("##aht_conductor_scouts", ref json, 65536, new Vector2(-1, 180))) board.InputJson = json;
            if (ImGui.Button(Loc.T(L.Conductor.CaptureButton))) board.CaptureTarget();
            ImGui.SameLine();
            if (ImGui.Button(Loc.T(L.Conductor.ReviewButton))) board.TryReview(board.InputJson);
            var automatic = board.AutoAdvance;
            if (ImGui.Checkbox(Loc.T(L.Conductor.AutoAdvance), ref automatic)) board.AutoAdvance = automatic;
            ImGui.TextWrapped(Loc.T(L.Conductor.AutoAdvanceHelp));
            ImGui.BeginDisabled(board.ReviewRequired);
            if (ImGui.Button(Loc.T(L.Conductor.ActivateButton))) board.Activate();
            ImGui.EndDisabled();
            ImGui.EndDisabled();

            if (board.Preview.Length > 0) ImGui.TextWrapped(board.Preview);
            ImGui.TextWrapped(board.Status);
            ImGui.BeginDisabled(!board.Active);
            if (ImGui.Button(Loc.T(L.Conductor.NextButton))) board.Next();
            ImGui.SameLine();
            if (ImGui.Button(Loc.T(L.Conductor.StopButton))) board.Stop();
            ImGui.EndDisabled();
            var channel = Math.Max(0, Array.IndexOf(Channels, board.ChannelCommand));
            if (SettingsControls.ComboRow(Loc.T(L.Conductor.Channel), string.Empty, string.Empty, "##aht_conductor_channel", ref channel, Channels, true))
                board.ChannelCommand = Channels[channel];
            ImGui.BeginDisabled(!board.Active);
            if (ImGui.Button(Loc.T(L.Conductor.AnnounceButton))) board.Announce();
            ImGui.EndDisabled();

            ImGui.Separator();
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
            ImGui.TextWrapped(board.CurrencyPreview());
        }
        Gw.EndSection();
    }
}
