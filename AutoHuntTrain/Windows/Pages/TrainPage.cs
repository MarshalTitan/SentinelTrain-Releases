using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Travel;
using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Windows.Components;
using AutoHuntTrain.Windows.Sections;
using AutoHuntTrain.Windows.Sections.Config;
using AutoHuntTrain.Windows.Shell;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Glasswork.Backend;
using System.Numerics;

namespace AutoHuntTrain.Windows.Pages;

internal sealed class TrainPage
{
    private const float SwitchRevealMs = 320f;
    private const float EmptyCardHeight = 118f;
    private const float EmptyCardPadX = 24f;
    private const float ViewPickerGap = 10f;
    private const string ViewPickerId = "aht_train_view";

    // Ordered like TrainListView, because the picked index is the view.
    private static readonly LocString[] ViewNames = [L.Feed.ViewMyDataCenters, L.Feed.ViewMyRegion, L.Feed.ViewEverywhere];
    private static readonly string[] viewLabels = new string[ViewNames.Length];

    private readonly TrainDetails details = new();
    private int selectedTrainId = FeedCard.NoTrain;
    private bool scrollResetPending;

    public void ShowDetails(int announcementId) => Select(announcementId);

    // A train's details take the page over, from the list or from a chat link, even while a ride runs; they close
    // on their back button or once the train leaves the feed.
    public void Draw(Plugin plugin, AppWindow window)
    {
        if (scrollResetPending)
        {
            ImGui.SetScrollY(0f);
            scrollResetPending = false;
        }

        Announcement announcement = default;
        var showDetails = selectedTrainId != FeedCard.NoTrain && plugin.Feed.TryFind(selectedTrainId, out announcement);
        using var detailsReveal = Motion.PushSwitch("##aht_train_details", showDetails, SwitchRevealMs);
        if (showDetails)
        {
            if (details.Draw(plugin, announcement))
            {
                Select(FeedCard.NoTrain);
            }

            return;
        }

        selectedTrainId = FeedCard.NoTrain;
        var controller = plugin.Controller;
        var running = controller.Running;

        using var reveal = Motion.PushSwitch("##aht_train_state", running, SwitchRevealMs);
        if (running)
        {
            RunningPanel.Draw(controller);
            if (controller.QueuedTrain is { } next)
                ImGui.TextWrapped($"Next train  ·  {next.World.Name}  ·  {ExpansionGroups.LocalName(next)}");
            DrawReports(plugin);
            return;
        }

        DrawIdle(plugin, window);
        DrawReports(plugin);
    }

    private readonly SpawnReference spawns = new();

    private void DrawReports(Plugin plugin)
    {
        spawns.Draw();
        if (!ImGui.CollapsingHeader("A-rank reports · Local, Sonar and Faloop")) return;
        var recent = plugin.ARanks.Log.Recent(DateTimeOffset.UtcNow);
        if (ImGui.Button("Faloop A ranks")) UrlActions.OpenInBrowser("https://faloop.app/a");
        ImGui.TextWrapped(plugin.ARanks.GuestStatus);
        ImGui.TextWrapped(plugin.ARanks.ChatStatus);
        if (!plugin.ARanks.ReceivedDeath)
            ImGui.TextWrapped("/sonarconfig → Hunts → Chat Reports Configuration. Enable Show reports in game chat and Show death reports. Select Echo.");
        ImGui.TextWrapped("Times are UTC. Local means Train saw the mark die during a ride. A report does not prove credit.");
        if (recent.Count == 0)
        {
            ImGui.TextWrapped("No A-rank deaths observed or received in the last 45 minutes.");
            return;
        }

        foreach (var report in recent)
        {
            var instance = report.Instance is { } number ? $"instance {number}" : "instance unknown";
            ImGui.TextUnformatted($"{report.Received:HH:mm:ss}  {report.World}  ·  {TerritoryNames.Of(report.TerritoryId)}  ·  {instance}  ·  {report.Mark}  ·  {report.Source}");
        }
    }

    private void Select(int announcementId)
    {
        if (selectedTrainId == announcementId)
        {
            return;
        }

        selectedTrainId = announcementId;
        scrollResetPending = true;
    }

    private void DrawIdle(Plugin plugin, AppWindow window)
    {
        if (Headline.Draw(plugin.Controller, plugin.History))
        {
            window.Show(AppWindow.Page.Plugins);
        }

        Styling.VSpace(20f);
        SectionTitle(Loc.T(L.Train.Upcoming), FeedStatusLine.Get(plugin.Configuration));
        DrawViewPicker(plugin.Configuration);
        if (plugin.Feed.Count == 0)
        {
            EmptyCard(FontAwesomeIcon.Train, Loc.T(L.Train.UpcomingEmpty));
        }
        else if (FeedCard.ListedCount(plugin.Feed) == 0)
        {
            EmptyCard(FontAwesomeIcon.Filter, Loc.T(HiddenText(plugin.Configuration.TrainListView)));
        }
        else
        {
            var opened = FeedCard.Draw(plugin);
            if (opened != FeedCard.NoTrain)
            {
                Select(opened);
            }
        }

        Styling.VSpace(16f);
        SectionTitle(Loc.T(L.Train.Ride));
        RideCard.Draw(plugin);
        Styling.VSpace(12f);
    }

    private static void DrawViewPicker(Configuration configuration)
    {
        var suspended = configuration.SuspendAutoJoin;
        if (ImGui.Checkbox(Loc.T(L.Community.Suspend), ref suspended)) { configuration.SuspendAutoJoin = suspended; configuration.SaveDebounced(); }
        SettingsControls.Translate(ViewNames, viewLabels);
        var selected = (int)configuration.TrainListView;
        ImGui.SetNextItemWidth(MathF.Min(GlassworkSizes.SegmentedWidth(viewLabels), ImGui.GetContentRegionAvail().X));
        ImGui.PushID(ViewPickerId);
        var changed = Gw.Segmented(ref selected, viewLabels);
        ImGui.PopID();
        if (changed)
        {
            configuration.TrainListView = (TrainListView)selected;
            configuration.SaveDebounced();
        }

        Styling.VSpace(ViewPickerGap);
    }

    // Everywhere shows every train, so only the two narrower views can hide the whole list.
    private static LocString HiddenText(TrainListView view)
        => view == TrainListView.MyRegion ? L.Feed.AllHiddenRegion : L.Feed.AllHidden;

    private static void SectionTitle(string text, string? trailing = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var origin = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var size = TextDraw.SectionTitleSize(text);
        TextDraw.SectionTitle(text, origin, Styling.TextStrong);
        if (trailing is not null)
        {
            using (Fonts.PushCaption())
            {
                var trailingSize = TextDraw.Measure(trailing);
                TextDraw.At(trailing, new Vector2(origin.X + width - trailingSize.X, origin.Y + size.Y - trailingSize.Y - 2f * scale), Styling.TextMuted);
            }
        }

        ImGui.Dummy(new Vector2(width, size.Y + 8f * scale));
    }

    private static void EmptyCard(FontAwesomeIcon icon, string text)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var size = new Vector2(ImGui.GetContentRegionAvail().X, EmptyCardHeight * scale);
        var origin = ImGui.GetCursorScreenPos();
        var end = origin + size;
        var drawList = ImGui.GetWindowDrawList();
        Paint.Surface(drawList, origin, end, Styling.CardRounding * scale, Vector4.Zero, Styling.WithAlpha(Styling.BorderDim, 0.5f), topLight: false);

        var padX = EmptyCardPadX * scale;
        var wrapWidth = size.X - padX * 2f;
        var textSize = TextDraw.MeasureWrapped(text, wrapWidth);
        var iconHeight = 26f * scale;
        var gap = 12f * scale;
        var top = origin.Y + (size.Y - iconHeight - gap - textSize.Y) * 0.5f;
        var center = new Vector2((origin.X + end.X) * 0.5f, top + iconHeight * 0.5f);
        ProgressRing.CenterIcon(center, icon, Styling.TextMuted, iconHeight);
        TextDraw.Wrapped(text, new Vector2(center.X - textSize.X * 0.5f, top + iconHeight + gap), wrapWidth, Styling.TextMuted);
        ImGui.Dummy(size);
    }
}
