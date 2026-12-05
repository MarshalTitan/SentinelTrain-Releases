using AutoHuntTrain.Core.Game;
using AutoHuntTrain.Core.Localization;
using ECommons.Automation;
using ECommons.Throttlers;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace AutoHuntTrain.Core.Feed;

// Posts a one-line summary of a train or S-rank relay to a chat channel. A train reads, for example,
// "Dawntrail train on Siren! Kozama'uka (9.0, 12.0) i2 - Ok'Hanu". An S rank uses its exact creature name instead of
// an expansion train label. <flag> replaces the coordinates when the map flag was placed on the announced spot first.
// A relay text the player wrote in the settings replaces that line, with RelayTemplate filling in its placeholders.
internal static class TrainRelay
{
    // The game refuses a chat line longer than this many UTF-8 bytes.
    private const int MaxMessageBytes = 500;
    private const int ThrottleMs = 1_000;
    private const string ThrottleKey = "aht_train_relay";
    private const string FlagPlaceholder = "<flag>";
    private const string AetheryteSeparator = " - ";
    private const string CoordinateFormat = "0.0";

    private static readonly string[] commands =
    [
        "/s", "/y", "/sh", "/p", "/a", "/fc",
        "/l1", "/l2", "/l3", "/l4", "/l5", "/l6", "/l7", "/l8",
        "/cwl1", "/cwl2", "/cwl3", "/cwl4", "/cwl5", "/cwl6", "/cwl7", "/cwl8",
        "/echo",
    ];

    public static int ChannelCount => commands.Length;

    public static bool Send(in Announcement announcement, RelayChannel channel, bool withFlag)
    {
        if (!EzThrottler.Throttle(ThrottleKey, ThrottleMs))
        {
            return false;
        }

        if (announcement.IsSRank && announcement.CreatureNameId is not > 0)
        {
            RunLog.Warning($"Relay: the S-rank announcement on {announcement.World.Name} names no creature and was not posted");
            return false;
        }

        var flagged = withFlag
            && TrainFacts.TryFlagPoint(announcement, out var point)
            && MapFlag.TrySetFlag(announcement.TerritoryId, point);
        var command = Command(channel);
        var text = BuildText(announcement, flagged);
        // A channel command with nothing after it switches the chat channel instead of posting.
        if (string.IsNullOrWhiteSpace(text))
        {
            RunLog.Warning($"Relay: your relay text for the {(announcement.IsSRank ? "S rank" : "train")} on {announcement.World.Name} came out empty, since none of its placeholders had anything to show; nothing was posted");
            return false;
        }

        var line = Fit(Chat.SanitiseText(string.Concat(command, " ", text)));
        try
        {
            Chat.SendMessage(line);
            var creature = announcement.CreatureNameOr(string.Empty);
            var subject = announcement.IsSRank
                ? $"S rank {creature}"
                : $"{ExpansionGroups.Name(announcement.Group)} train";
            var custom = CustomTemplate(announcement).Length > 0 ? " in your own relay text" : string.Empty;
            RunLog.Info($"Relay: posted {subject} on {announcement.World.Name} to {command}{(flagged ? " with the map flag" : string.Empty)}{custom}: {line}");
            return true;
        }
        catch (Exception exception)
        {
            var kind = announcement.IsSRank ? "S rank" : "train";
            RunLog.Warning(exception, $"Relay: posting the {kind} on {announcement.World.Name} to {command} failed");
            return false;
        }
    }

    public static string BuildText(in Announcement announcement, bool flagged)
    {
        var facts = Facts(announcement, flagged);
        var template = CustomTemplate(announcement);
        if (template.Length > 0)
        {
            return RelayTemplate.Expand(template, facts);
        }

        var heading = announcement.IsSRank
            ? SRankHeading(announcement)
            : Loc.T(L.Details.RelayText, facts.Expansion, facts.World);
        var builder = new StringBuilder(heading);
        if (facts.Zone.Length > 0 || facts.Coordinates.Length > 0)
        {
            builder.Append(' ').Append(facts.Zone);
            if (facts.Zone.Length > 0 && facts.Coordinates.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append(facts.Coordinates);
        }

        if (facts.Instance.Length > 0)
        {
            builder.Append(' ').Append(facts.Instance);
        }

        if (facts.Aetheryte.Length > 0)
        {
            builder.Append(AetheryteSeparator).Append(facts.Aetheryte);
        }

        return builder.ToString();
    }

    // The player's own text for this kind of hunt, or empty for the built-in line.
    private static string CustomTemplate(in Announcement announcement)
    {
        var configuration = Plugin.Instance.Configuration;
        var template = announcement.IsSRank ? configuration.RelayTemplateSRank : configuration.RelayTemplateTrain;
        return template?.Trim() ?? string.Empty;
    }

    private static RelayFacts Facts(in Announcement announcement, bool flagged)
        => new(
            ExpansionGroups.LocalName(announcement.Group),
            announcement.CreatureNameOr(string.Empty),
            announcement.World.Name,
            TrainFacts.StartZone(announcement),
            flagged ? FlagPlaceholder
                : TrainFacts.TryFlagPoint(announcement, out var point) ? FormatCoordinates(point)
                : string.Empty,
            announcement.NamesInstance ? Loc.T(L.Details.InstanceShort, announcement.Instance) : string.Empty,
            TrainFacts.Aetheryte(announcement));

    public static string FormatCoordinates(Vector2 coordinates)
        => string.Concat(
            "(",
            coordinates.X.ToString(CoordinateFormat, CultureInfo.InvariantCulture),
            ", ",
            coordinates.Y.ToString(CoordinateFormat, CultureInfo.InvariantCulture),
            ")");

    private static string SRankHeading(
        in Announcement announcement)
        => Loc.T(
            L.Details.RelayTextSRank,
            announcement.CreatureNameOr(
                Loc.T(L.Details.NotNamed)),
            announcement.World.Name);

    private static string Command(RelayChannel channel)
        => (uint)channel < (uint)commands.Length ? commands[(int)channel] : commands[(int)RelayChannel.Party];

    private static string Fit(string line)
    {
        var length = line.Length;
        while (length > 0 && Encoding.UTF8.GetByteCount(line.AsSpan(0, length)) > MaxMessageBytes)
        {
            length--;
        }

        if (length < line.Length && length > 0 && char.IsHighSurrogate(line[length - 1]))
        {
            length--;
        }

        return length == line.Length ? line : line[..length];
    }
}
