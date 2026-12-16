using System.Globalization;

namespace AutoHuntTrain.Core.Feed;

internal static class SonarChatText
{
    // Primary Sonar15.757.0.1 PayloadExtensions/HuntNotifier format; not a natural-language spawn inference.
    public static bool TryName(string beforeLink, out string name)
    {
        name = string.Empty;
        if (!beforeLink.StartsWith("Rank S: ", StringComparison.Ordinal)) return false;
        var candidate = beforeLink[8..].Trim();
        if (candidate.Length is < 1 or > 96 || candidate.Any(char.IsControl)) return false;
        name = candidate; return true;
    }
    public static bool TryDeath(string beforeLink, string fullText, out string name, out string world)
        => TryReport(beforeLink, fullText, out name, out world, out var rankS, out var dead) && !rankS && dead;

    internal static bool TryReport(string beforeLink, string fullText, out string name, out string world,
        out bool rankS, out bool dead)
    {
        const string suffix = " was just killed";
        name = world = string.Empty;
        rankS = beforeLink.StartsWith("Rank S: ", StringComparison.Ordinal);
        dead = fullText.EndsWith(suffix, StringComparison.Ordinal);
        if (fullText.Length > 2048 || (!rankS && !beforeLink.StartsWith("Rank A: ", StringComparison.Ordinal))) return false;
        var candidate = beforeLink[8..].Trim();
        if (candidate.Length is < 1 or > 96 || candidate.Any(char.IsControl)
            || !TryWorld(dead ? fullText[..^suffix.Length] : fullText, out world)) return false;
        name = candidate;
        return true;
    }

    public static bool TryWorld(string text, out string name)
    {
        name = string.Empty;
        if (text.Length > 2048 || text.EndsWith(" was just killed", StringComparison.Ordinal)) return false;
        var start = text.LastIndexOf('<'); var end = text.LastIndexOf('>');
        if (start < 0 || end != text.Length - 1 || end <= start + 1) return false;
        var candidate = new string(text[(start + 1)..end].Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.PrivateUse).ToArray()).Trim();
        if (candidate.Length is < 1 or > 32 || !candidate.All(c => char.IsLetter(c) || c is ' ' or '-' or '\'')) return false;
        name = candidate; return true;
    }
}
