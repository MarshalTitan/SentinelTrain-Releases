using System.Text;

namespace AutoHuntTrain.Core.Train;

// Presets store only text. Applying one never changes recruitment consent or native criteria.
public sealed record HuntRecruitmentPreset(string Name, string Comment);

internal enum RecruitmentPresetResult { Saved, Replaced, InvalidName, EmptyComment, Limit }

internal static class RecruitmentPresets
{
    public const int Maximum = 16;
    public const int NameMaximum = 40;

    public static HuntRecruitmentPreset[] Read(IEnumerable<HuntRecruitmentPreset?>? source)
    {
        var result = new List<HuntRecruitmentPreset>();
        foreach (var entry in source ?? [])
        {
            if (entry is null || !ValidName(entry.Name, out var name)) continue;
            var text = RecruitmentText.Normalize(entry.Comment);
            if (text.Length == 0 || result.Any(row => SameName(row.Name, name))) continue;
            result.Add(new(name, text));
            if (result.Count == Maximum) break;
        }
        return result.ToArray();
    }

    public static RecruitmentPresetResult Save(IEnumerable<HuntRecruitmentPreset?>? source,
        string? name, string? comment, out List<HuntRecruitmentPreset> saved)
    {
        saved = Read(source).ToList();
        if (!ValidName(name, out var cleanName)) return RecruitmentPresetResult.InvalidName;
        var text = RecruitmentText.Normalize(comment);
        if (text.Length == 0) return RecruitmentPresetResult.EmptyComment;
        var index = saved.FindIndex(row => SameName(row.Name, cleanName));
        if (index >= 0)
        {
            saved[index] = new(cleanName, text);
            return RecruitmentPresetResult.Replaced;
        }
        if (saved.Count == Maximum) return RecruitmentPresetResult.Limit;
        saved.Add(new(cleanName, text));
        return RecruitmentPresetResult.Saved;
    }

    public static bool SameName(string first, string second)
        => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static bool ValidName(string? value, out string name)
    {
        name = value?.Trim() ?? string.Empty;
        return name.Length is > 0 and <= NameMaximum && !name.Contains("##", StringComparison.Ordinal)
            && !name.Any(character => char.IsControl(character) || char.IsSurrogate(character));
    }
}

internal static class RecruitmentText
{
    public const int CommentMaxBytes = 191;

    // Match the native comment buffer, including its reserved terminator. The
    // client font supports BMP characters; never emit a partial UTF-8 character.
    public static int Encode(string? text, Span<byte> destination)
    {
        var trimmed = text.AsSpan().Trim();
        var written = 0;
        for (var index = 0; index < trimmed.Length; index++)
        {
            var character = trimmed[index];
            if (char.IsControl(character) || char.IsSurrogate(character)) continue;
            var single = trimmed.Slice(index, 1);
            if (written + Encoding.UTF8.GetByteCount(single) > Math.Min(destination.Length, CommentMaxBytes)) break;
            written += Encoding.UTF8.GetBytes(single, destination[written..]);
        }
        return written;
    }

    public static string Normalize(string? text)
    {
        Span<byte> buffer = stackalloc byte[CommentMaxBytes];
        return Encoding.UTF8.GetString(buffer[..Encode(text, buffer)]);
    }
}

// A pause/reopen rebuilds the ride task, so the frozen text belongs to its
// session. Editing, replacing or deleting a saved preset cannot alter it.
internal sealed class RecruitmentComment
{
    public string Text { get; private set; } = string.Empty;
    public bool Frozen { get; private set; }

    public void Freeze(string? value)
    {
        if (Frozen) return;
        Text = RecruitmentText.Normalize(value);
        Frozen = true;
    }
}
