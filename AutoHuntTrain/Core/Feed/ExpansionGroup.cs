using AutoHuntTrain.Core.Marks;

namespace AutoHuntTrain.Core.Feed;

// The four groups trains are announced under; Centurio covers the three expansions whose marks pay Centurio seals.
public enum ExpansionGroup : byte
{
    Centurio,
    Shadowbringers,
    Endwalker,
    Dawntrail,
}

// Stored separately from the first group so existing feed and transfer records remain readable.
[Flags]
public enum ExpansionSet : byte
{
    None = 0,
    Centurio = 1,
    Shadowbringers = 2,
    Endwalker = 4,
    Dawntrail = 8,
}

internal static partial class ExpansionGroups
{
    public const int Count = 4;

    private static readonly char[] listSeparators = [',', '/', '+', '&', ';'];

    private static readonly Alias[] aliases =
    [
        new("Centurio", ExpansionGroup.Centurio),
        new("ARR", ExpansionGroup.Centurio),
        new("A Realm Reborn", ExpansionGroup.Centurio),
        new("Realm Reborn", ExpansionGroup.Centurio),
        new("HW", ExpansionGroup.Centurio),
        new("Heavensward", ExpansionGroup.Centurio),
        new("SB", ExpansionGroup.Centurio),
        new("StB", ExpansionGroup.Centurio),
        new("Stormblood", ExpansionGroup.Centurio),
        new("ShB", ExpansionGroup.Shadowbringers),
        new("Shadowbringers", ExpansionGroup.Shadowbringers),
        new("EW", ExpansionGroup.Endwalker),
        new("Endwalker", ExpansionGroup.Endwalker),
        new("DT", ExpansionGroup.Dawntrail),
        new("Dawntrail", ExpansionGroup.Dawntrail),
    ];

    private static readonly string[] names = ["Centurio", "Shadowbringers", "Endwalker", "Dawntrail"];

    internal static ExpansionSet For(ExpansionGroup group)
        => (uint)group < Count ? (ExpansionSet)(1 << (int)group) : ExpansionSet.None;

    // The primary group is retained for legacy display, starts and single-event lookups.
    public static bool TryParse(string huntKind, out ExpansionGroup group)
        => TryParse(huntKind, out group, out _);

    internal static bool TryParse(string huntKind, out ExpansionGroup first, out ExpansionSet groups)
    {
        first = default;
        groups = ExpansionSet.None;
        foreach (var part in huntKind.AsSpan().SplitAny(listSeparators))
        {
            if (!TryMatch(huntKind.AsSpan()[part].Trim(), out var found)) continue;
            if (groups == ExpansionSet.None) first = found;
            groups |= For(found);
        }
        return groups != ExpansionSet.None;
    }

    // Old feed snapshots retained HuntAlerts' structured Hunt header but only one parsed group.
    // Never infer membership from prose, map names, or an unrelated header.
    internal static ExpansionSet FromHeader(string message, ExpansionGroup primary)
    {
        var declared = AnnouncementBody.ReadHeaderField(message, "Hunt");
        return TryParse(declared, out _, out var groups) && (groups & For(primary)) != 0
            ? groups : ExpansionSet.None;
    }

    // Compact, cached badge text. This is membership, not a prediction of the route order.
    private static readonly string[] combinations = Enumerable.Range(0, 1 << Count).Select(bits =>
    {
        string[] badges = ["Centurio", "ShB", "EW", "DT"];
        return string.Join(" + ", badges.Where((_, index) => (bits & (1 << index)) != 0));
    }).ToArray();

    internal static string Label(ExpansionSet groups)
        => combinations[(int)groups & ((1 << Count) - 1)];

    public static string Name(ExpansionGroup group)
        => (uint)group < (uint)names.Length ? names[(int)group] : names[0];

    // Centurio spans three expansions, so its kind is only known once a flag names a zone.
    public static ExpansionKind? ToExpansionKind(ExpansionGroup group) => group switch
    {
        ExpansionGroup.Shadowbringers => ExpansionKind.ShB,
        ExpansionGroup.Endwalker => ExpansionKind.EW,
        ExpansionGroup.Dawntrail => ExpansionKind.DT,
        _ => null,
    };

    public static ExpansionGroup FromExpansionKind(ExpansionKind kind) => kind switch
    {
        ExpansionKind.ShB => ExpansionGroup.Shadowbringers,
        ExpansionKind.EW => ExpansionGroup.Endwalker,
        ExpansionKind.DT => ExpansionGroup.Dawntrail,
        _ => ExpansionGroup.Centurio,
    };

    private static bool TryMatch(ReadOnlySpan<char> text, out ExpansionGroup group)
    {
        group = default;
        if (text.Length == 0)
        {
            return false;
        }

        for (var index = 0; index < aliases.Length; index++)
        {
            if (text.Equals(aliases[index].Text, StringComparison.OrdinalIgnoreCase))
            {
                group = aliases[index].Group;
                return true;
            }
        }

        return false;
    }

    private readonly record struct Alias(string Text, ExpansionGroup Group);
}
