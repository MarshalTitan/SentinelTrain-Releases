using AutoHuntTrain.Core.Train;
using System.Text;
using System.Text.Json;
using Xunit;

namespace CommunityFollowups;

public sealed class RecruitmentPresetTests
{
    [Fact]
    public void SavingAndRestoringNamedCommentsDoesNotMutateTheInput()
    {
        var source = new List<HuntRecruitmentPreset> { new("Dawntrail", "DT train") };
        Assert.Equal(RecruitmentPresetResult.Saved, RecruitmentPresets.Save(source, "  Endwalker  ", " EW train ", out var saved));
        Assert.Single(source);
        Assert.Equal("Endwalker", saved[1].Name);
        var roundTrip = JsonSerializer.Deserialize<List<HuntRecruitmentPreset>>(JsonSerializer.Serialize(saved));
        Assert.Equal(saved, RecruitmentPresets.Read(roundTrip));
    }

    [Fact]
    public void ReplacingNameIgnoresCaseAndKeepsItsPositionEvenAtCapacity()
    {
        var source = Enumerable.Range(1, 16).Select(n => new HuntRecruitmentPreset($"Preset {n}", $"Comment {n}")).ToArray();
        Assert.Equal(RecruitmentPresetResult.Limit, RecruitmentPresets.Save(source, "New", "Other", out _));
        Assert.Equal(RecruitmentPresetResult.Replaced, RecruitmentPresets.Save(source, " preset 4 ", "Replacement", out var saved));
        Assert.Equal(16, saved.Count);
        Assert.Equal("Replacement", saved[3].Comment);
        Assert.Equal("Comment 4", source[3].Comment);
    }

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("   ")] [InlineData("a\nb")]
    [InlineData("a##b")] [InlineData("\ud83d\ude00")] [InlineData("12345678901234567890123456789012345678901")]
    public void InvalidNamesAreRefused(string? name)
        => Assert.Equal(RecruitmentPresetResult.InvalidName, RecruitmentPresets.Save(null, name, "train", out _));

    [Fact]
    public void MalformedSavedEntriesCannotAutoSelectOrRestoreAnUnsafeComment()
    {
        HuntRecruitmentPreset?[] source = [null, new(null!, "x"), new("Valid", null!), new("  Hunt  ", " Hi\0\nthere "), new("hunt", "duplicate"), new("##hidden", "bad")];
        var entry = Assert.Single(RecruitmentPresets.Read(source));
        Assert.Equal(new("Hunt", "Hithere"), entry);
        Assert.Empty(RecruitmentPresets.Read(null));
    }

    [Fact]
    public void CommentEncodingPreservesWholeUtf8CharactersAndNativeTerminatorRoom()
    {
        var value = RecruitmentText.Normalize(new string('界', 70));
        Assert.Equal(63, value.Length);
        Assert.Equal(189, Encoding.UTF8.GetByteCount(value));
        Assert.Equal(191, RecruitmentText.Normalize(new string('a', 200)).Length);
        Span<byte> tiny = stackalloc byte[2];
        Assert.Equal(0, RecruitmentText.Encode("界", tiny));
        Assert.Equal("ab", RecruitmentText.Normalize(" a\nb\ud83d\ude00\0 "));
        Assert.Equal(RecruitmentPresetResult.EmptyComment, RecruitmentPresets.Save(null, "Name", "\0\n", out _));
    }

    [Fact]
    public void ActiveRideKeepsItsCommentAcrossPresetMutationPauseAndOwnedReopen()
    {
        var session = new RecruitmentComment();
        session.Freeze("Original train");
        RecruitmentPresets.Save([new("Hunt", "Original train")], "Hunt", "Changed train", out var edited);
        session.Freeze(edited[0].Comment);
        Assert.True(session.Frozen);
        Assert.Equal("Original train", session.Text);
        var nextRide = new RecruitmentComment();
        nextRide.Freeze(edited[0].Comment);
        Assert.Equal("Changed train", nextRide.Text);
    }
}
