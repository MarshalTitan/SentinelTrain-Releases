using AutoHuntTrain.Core.Localization;

namespace AutoHuntTrain.Core.Feed;

internal static partial class ExpansionGroups
{
    public static string LocalName(in Announcement announcement)
        => announcement.HasMultipleGroups ? announcement.RouteLabel : LocalName(announcement.Group);

    // The group's name in the plugin language, for text a player reads.
    public static string LocalName(ExpansionGroup group) => group switch
    {
        ExpansionGroup.Centurio => Loc.T(L.Details.GroupCenturio),
        ExpansionGroup.Shadowbringers => Loc.T(L.Details.GroupShadowbringers),
        ExpansionGroup.Endwalker => Loc.T(L.Details.GroupEndwalker),
        _ => Loc.T(L.Details.GroupDawntrail),
    };
}
