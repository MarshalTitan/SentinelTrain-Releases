using AutoHuntTrain.Core.Feed;
using Xunit;

public sealed class SonarChatTests
{
    [Theory]
    [InlineData("Rank S: Sphatika ", true)] [InlineData("Rank SS: Ker ", false)]
    [InlineData("FATE: Odin ", false)] [InlineData("Rank A: Grassman ", false)]
    [InlineData("Rank S: ", false)] [InlineData("Rank S: a\nb", false)]
    public void OnlyExactSNotifierPrefixCanIdentifyACreature(string text, bool allowed)
        => Assert.Equal(allowed, SonarChatText.TryName(text, out _));
    [Theory]
    [InlineData("Rank S: Sphatika map <Shiva>", true)]
    [InlineData("Rank S: Sphatika map <\uE0B0Shiva>", true)]
    [InlineData("Rank S: Sphatika map <Shiva> was just killed", false)]
    [InlineData("Rank S: Sphatika map <Shiva> old", false)]
    [InlineData("Rank S: Sphatika map <>", false)]
    public void WorldMustBeAnExactTerminalFieldAndDeathReprintsAreNotSpawns(string text, bool allowed)
        => Assert.Equal(allowed, SonarChatText.TryWorld(text, out _));
}
