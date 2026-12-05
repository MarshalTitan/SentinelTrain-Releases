using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Windows.Sections.Config;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Glasswork.Backend;
using System.Numerics;

namespace AutoHuntTrain.Windows.Pages;

// Seven tabs are too many for one segmented control at the window's width, so they stay a column of Glasswork buttons
// beside the content, the open one tinted.
internal sealed class SettingsPage
{
    private enum Tab { General, Feed, Ride, Humanizer, Upkeep, Party, GmAlert }

    private readonly record struct Entry(Tab Tab, LocString Label, FontAwesomeIcon Icon);

    private const float NavGap = 18f;

    // Ordered like Tab, because the active tab indexes this array.
    private static readonly Entry[] entries =
    [
        new(Tab.General, L.Settings.CatGeneral, FontAwesomeIcon.Cog),
        new(Tab.Feed, L.Feed.SettingsGroup, FontAwesomeIcon.Rss),
        new(Tab.Ride, L.Train.Ride, FontAwesomeIcon.Train),
        new(Tab.Humanizer, L.Humanizer.Tab, FontAwesomeIcon.UserClock),
        new(Tab.Upkeep, L.Safety.CatUpkeep, FontAwesomeIcon.Wrench),
        new(Tab.Party, L.Safety.CatParty, FontAwesomeIcon.Users),
        new(Tab.GmAlert, L.Safety.CatGmAlert, FontAwesomeIcon.UserSecret),
    ];

    private Tab activeTab = Tab.General;
    private bool resetScroll;

    public void Draw(Plugin plugin)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var navWidth = Layout.SettingsNavWidth * scale;

        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero))
        {
            using (var nav = ImRaii.Child("##aht_settings_nav", new Vector2(navWidth, -1f), false, ImGuiWindowFlags.NoScrollbar))
            {
                if (nav)
                {
                    DrawNav();
                }
            }

            ImGui.SameLine(0f, NavGap * scale);

            using (var content = ImRaii.Child("##aht_settings_content", new Vector2(-1f, -1f), false, ImGuiWindowFlags.None))
            {
                if (content)
                {
                    DrawContent(plugin.Configuration);
                }
            }
        }
    }

    private void DrawNav()
    {
        var width = Layout.SettingsNavWidth;
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            var style = activeTab == entry.Tab ? ButtonStyle.Tinted : ButtonStyle.Plain;
            ImGui.PushID(index);
            var clicked = Gw.Button(Loc.T(entry.Label), style, ButtonSize.Regular, IconGlyphs.Of(entry.Icon), width);
            ImGui.PopID();
            if (clicked)
            {
                Select(entry.Tab);
            }
        }
    }

    private void Select(Tab tab)
    {
        if (activeTab == tab)
        {
            return;
        }

        activeTab = tab;
        resetScroll = true;
    }

    private void DrawContent(Configuration configuration)
    {
        if (resetScroll)
        {
            ImGui.SetScrollY(0f);
            resetScroll = false;
        }

        using var reveal = Motion.PushSwitch("##aht_settings_tab", (int)activeTab);
        switch (activeTab)
        {
            case Tab.General:
                GeneralSettings.Draw(configuration);
                break;
            case Tab.Feed:
                FeedSettings.Draw(configuration);
                CommunitySettings.Draw(configuration);
                NotificationSettings.Draw(configuration);
                RelaySettings.Draw(configuration);
                break;
            case Tab.Ride:
                ConductorSettings.Draw(configuration);
                TravelSettings.Draw(configuration);
                EngagementSettings.Draw(configuration);
                AfterRideSettings.Draw(configuration);
                PostRunSettings.Draw(configuration);
                break;
            case Tab.Humanizer:
                HumanizerSettings.Draw(configuration);
                break;
            case Tab.Upkeep:
                UpkeepSettings.Draw(configuration);
                break;
            case Tab.Party:
                PartySettings.Draw(configuration);
                break;
            case Tab.GmAlert:
                GmAlertSettings.Draw(configuration);
                break;
        }
    }
}
