namespace AutoHuntTrain.Core.Train;

// Context may be acquired only once. A context mismatch retires the request,
// including its late-response debt, even if the original character returns.
internal sealed class RecruitmentRequest(ulong character, uint world, long party)
{
    public bool Revoked { get; private set; }
    public uint ListingId { get; private set; }

    public bool Validate(ulong currentCharacter, uint currentWorld, bool loggedIn,
        bool inParty, bool ownLeader, long currentParty, bool listingUp, uint nativeOwnListingId, bool requestCommitted = true)
    {
        var identity = !Revoked && character != 0 && world != 0 && loggedIn && character == currentCharacter && world == currentWorld;
        if (!identity) { Revoked = true; return false; }
        // The commenced chat message can precede the native listing ID. Wait
        // within the host's existing deadline; no confirmation or ownership yet.
        if (listingUp && requestCommitted && ListingId == 0 && nativeOwnListingId == 0) return false;
        var valid = party != 0 ? ownLeader && party == currentParty
                : !inParty || listingUp && nativeOwnListingId != 0 && ownLeader;
        if (listingUp)
            valid &= requestCommitted && nativeOwnListingId != 0 && (ListingId == 0 || ListingId == nativeOwnListingId);
        if (!valid) Revoked = true;
        else if (listingUp && ListingId == 0)
        {
            ListingId = nativeOwnListingId;
            if (party == 0 && currentParty != 0) party = currentParty;
        }
        return valid;
    }
}
