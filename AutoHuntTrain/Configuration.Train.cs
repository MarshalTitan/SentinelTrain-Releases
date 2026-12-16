namespace AutoHuntTrain;

public sealed partial class Configuration
{
    public const int FlagTeleportWaitSecondsMax = 600;

    public string ConductorName { get; set; } = string.Empty;

    public uint ConductorWorldId { get; set; }

    public bool ListenShout { get; set; } = true;

    public bool ListenYell { get; set; } = true;

    public bool ListenSay { get; set; } = true;

    public int LateJoinLimitSeconds { get; set; } = 120;

    // Counts only until the first flag is followed; QuietEndMinutes takes over once a mark is credited.
    public int IdleLimitMinutes { get; set; } = 15;

    public int QuietEndMinutes { get; set; } = 5;

    public bool EndOnConductorPhrase { get; set; } = true;

    // Retained for old configurations. Train combat always requires the 95% health check.
    public bool WaitForPull { get; set; } = true;
    public bool ConfirmSharedSpawns { get; set; } = true;

    public int PullWaitSeconds { get; set; } = 180;

    public bool EndWhenAllCredited { get; set; } = true;
    // Zero uses the known single-expansion total. A combined train without an
    // explicit target ends by the conductor/quiet rules rather than the first 12.
    public int ExpectedMarkCount { get; set; }
    public bool PreferBattleGearset { get; set; }
    public bool TagOnlyOnce { get; set; }
    public bool RotateAfterInitialTag { get; set; }
    public Dictionary<uint, int> ExtraAetheryteCosts { get; set; } = [];
    public int HoldAfterSRankSeconds { get; set; }

    // How a ride gets into the zone of a flag posted elsewhere: its own teleport, or someone else's first.
    public FlagTeleportMode FlagTeleportMode { get; set; } = FlagTeleportMode.TeleportMyself;

    // How long a ride waits for someone else's teleport before casting its own; at 0 it never does, and the leg gives
    // the flag up once the wait has lasted as long as a leg may travel.
    public int FlagTeleportWaitSeconds { get; set; } = 60;

    public bool AcceptPartyTeleports { get; set; } = false;

    // A leg comes down this far short of a flag and walks the rest; off flies all the way, as before.
    public const int LandBeforeFlagMetersMin = 20;
    public const int LandBeforeFlagMetersMax = 120;

    public bool LandBeforeFlag { get; set; } = false;
    public bool SpreadWaitingPosition { get; set; }
    public int WaitingSpreadRadiusMeters { get; set; } = 8;

    public int LandBeforeFlagMeters { get; set; } = 40;

    public bool TagWithRangedAttacks { get; set; } = false;

    // A ride or an S rank hunt that starts on a crafter or gatherer first equips this gear set, by its number in the
    // game's list; 0 is none picked.
    public bool SwapToBattleGearset { get; set; } = false;

    public int BattleGearsetNumber { get; set; } = 0;
}
