using AutoHuntTrain.Core.Train;
using Xunit;

public class RecruitmentRequestTests
{
    [Fact] public void RecruitThenCharacterChangeCannotConfirmOrAdoptLateListing()
    {
        var r = new RecruitmentRequest(1, 2, 0);
        Assert.True(r.Validate(1, 2, true, false, false, 0, false, 0));
        Assert.False(r.Validate(3, 2, true, false, false, 0, false, 0));
        Assert.False(r.Validate(1, 2, true, false, false, 0, true, 10));
        Assert.Equal(0u, r.ListingId);
    }
    [Theory] [InlineData(1, 3, true)] [InlineData(1, 2, false)]
    public void WorldChangeOrLogoutRetiresDebt(ulong character, uint world, bool loggedIn)
    {
        var r = new RecruitmentRequest(1, 2, 0);
        Assert.False(r.Validate(character, world, loggedIn, false, false, 0, false, 0));
        Assert.True(r.Revoked);
    }
    [Fact] public void JoiningUnrelatedPartyBeforeConfirmationRevokesRequest()
    {
        var r = new RecruitmentRequest(1, 2, 0);
        Assert.False(r.Validate(1, 2, true, true, false, 9, false, 0));
    }
    [Fact] public void ExactOwnedPartyMustKeepLeadershipAndIdThroughAwaitListed()
    {
        var r = new RecruitmentRequest(1, 2, 9);
        Assert.True(r.Validate(1, 2, true, true, true, 9, false, 0));
        Assert.False(r.Validate(1, 2, true, true, true, 10, true, 12));
        Assert.True(r.Revoked);
        var leadership = new RecruitmentRequest(1, 2, 9);
        Assert.False(leadership.Validate(1, 2, true, true, false, 9, true, 12));
    }
    [Fact] public void ConfirmedNativeOwnListingCanCreateOwnPartyAndPinsListingId()
    {
        var r = new RecruitmentRequest(1, 2, 0);
        Assert.True(r.Validate(1, 2, true, true, true, 9, true, 12));
        Assert.Equal(12u, r.ListingId);
        Assert.False(r.Validate(1, 2, true, true, true, 9, true, 13));
        Assert.True(r.Revoked);
    }
    [Fact] public void ListingBeforeRecruitOrUnreadableNativeIdCannotBeClaimed()
    {
        var r = new RecruitmentRequest(1, 2, 0);
        Assert.False(r.Validate(1, 2, true, false, false, 0, true, 12, false));
        var unreadable = new RecruitmentRequest(1, 2, 0);
        Assert.False(unreadable.Validate(1, 2, true, false, false, 0, true, 0));
        Assert.False(unreadable.Revoked);
        Assert.Equal(0u, unreadable.ListingId);
        Assert.True(unreadable.Validate(1, 2, true, false, false, 0, true, 12));
        Assert.Equal(12u, unreadable.ListingId);
    }
}
