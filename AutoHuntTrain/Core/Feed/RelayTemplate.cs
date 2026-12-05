using System.Text;

namespace AutoHuntTrain.Core.Feed;

// What a relay line can name, each already in the words the line shows; empty when the announcement has none of it.
internal readonly record struct RelayFacts(
    string Expansion,
    string Creature,
    string World,
    string Zone,
    string Coordinates,
    string Instance,
    string Aetheryte);

// A relay line the player wrote, with a train's facts in place of its placeholders. Placeholders are matched in any
// letter case, a placeholder with nothing to show is left out together with the space it leaves behind, and any other
// text in braces stays as it was written. The built-in line ends in " - {aetheryte}", so a dash the missing aetheryte
// leaves dangling at the end goes too.
internal static class RelayTemplate
{
    public const string Expansion = "{expansion}";
    public const string Creature = "{creature}";
    public const string World = "{world}";
    public const string Zone = "{zone}";
    public const string Coordinates = "{coords}";
    public const string Instance = "{instance}";
    public const string Aetheryte = "{aetheryte}";

    private const char PlaceholderOpen = '{';
    private const char Space = ' ';
    private const char Dash = '-';

    public static string Expand(string template, in RelayFacts facts)
    {
        var builder = new StringBuilder(template.Length * 2);
        var index = 0;
        while (index < template.Length)
        {
            if (template[index] == PlaceholderOpen && TryMatch(template, index, facts, out var value, out var length))
            {
                builder.Append(value);
                index += length;
                continue;
            }

            builder.Append(template[index]);
            index++;
        }

        return CollapseSpaces(builder);
    }

    private static bool TryMatch(string template, int index, in RelayFacts facts, out string value, out int length)
    {
        var rest = template.AsSpan(index);
        value = string.Empty;
        length = 0;
        if (rest.StartsWith(Expansion, StringComparison.OrdinalIgnoreCase))
        {
            value = facts.Expansion;
            length = Expansion.Length;
        }
        else if (rest.StartsWith(Creature, StringComparison.OrdinalIgnoreCase))
        {
            value = facts.Creature;
            length = Creature.Length;
        }
        else if (rest.StartsWith(World, StringComparison.OrdinalIgnoreCase))
        {
            value = facts.World;
            length = World.Length;
        }
        else if (rest.StartsWith(Zone, StringComparison.OrdinalIgnoreCase))
        {
            value = facts.Zone;
            length = Zone.Length;
        }
        else if (rest.StartsWith(Coordinates, StringComparison.OrdinalIgnoreCase))
        {
            value = facts.Coordinates;
            length = Coordinates.Length;
        }
        else if (rest.StartsWith(Instance, StringComparison.OrdinalIgnoreCase))
        {
            value = facts.Instance;
            length = Instance.Length;
        }
        else if (rest.StartsWith(Aetheryte, StringComparison.OrdinalIgnoreCase))
        {
            value = facts.Aetheryte;
            length = Aetheryte.Length;
        }

        return length > 0;
    }

    private static string CollapseSpaces(StringBuilder expanded)
    {
        var collapsed = new StringBuilder(expanded.Length);
        for (var index = 0; index < expanded.Length; index++)
        {
            var character = expanded[index];
            if (character == Space && (collapsed.Length == 0 || collapsed[^1] == Space))
            {
                continue;
            }

            collapsed.Append(character);
        }

        while (collapsed.Length > 0 && collapsed[^1] == Space)
        {
            collapsed.Length--;
        }

        if (collapsed.Length > 1 && collapsed[^1] == Dash && collapsed[^2] == Space)
        {
            collapsed.Length -= 2;
        }

        return collapsed.ToString();
    }
}
