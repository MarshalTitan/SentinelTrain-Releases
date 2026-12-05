using AutoHuntTrain.Core.Train;

namespace AutoHuntTrain;

public sealed partial class Configuration
{
    // Empty by default; legacy PartyFinderComment remains the applied text.
    public List<HuntRecruitmentPreset> PartyFinderPresets { get; set; } = [];
}
