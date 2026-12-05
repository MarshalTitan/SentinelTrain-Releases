namespace AutoHuntTrain.Core.Localization;

internal static partial class L
{
    public static class Community
    {
        public static readonly LocString Sonar = new("community.sonar", "Show Sonar S-rank chat reports for manual hunts");
        public static readonly LocString SonarHelp = new("community.sonarHelp", "Requires Sonar15.757.0.1 with Echo chat reports. Reads exact S-rank name/world/map-link data. Sonar chat does not carry report age, so these entries never auto-join and never expire another feed's report from a kill message. Enable Sonar chat output; all travel remains an explicit S-Hunt choice.");
        public static readonly LocString WaitSpread = new("community.waitSpread", "Spread out at safe waiting flags");
        public static readonly LocString WaitRadius = new("community.waitRadius", "Maximum waiting offset (m)");
        public static readonly LocString WaitSpreadHelp = new("community.waitSpreadHelp", "On foot only; combine with Land before the flag for flying arrivals. Chooses a nearby uncrowded point only after proving a short complete route on the same floor and no visible enemy within30m. Combat, loading, changed character/world/instance, or an occupied destination stops the move. No path means no offset. Loaded Questionable/Artisan active-work signals are checked, not every staged queue. Independent simultaneous runners are unsupported.");
        public static readonly LocString Controls = new("community.controls", "Additional controls");
        public static readonly LocString Suspend = new("community.suspend", "Suspend all automatic joining");
        public static readonly LocString SuspendHelp = new("community.suspendHelp", "Persists until you turn it off. Keeps expansion selections and also blocks newly announced events. Manual Ride remains available.");
        public static readonly LocString AutoS = new("community.autoS", "Automatically join S-rank reports");
        public static readonly LocString AutoSHelp = new("community.autoSHelp", "Uses enabled expansion groups and allowed data centers, on this data center only. A relay does not prove that the mark is still alive.");
        public static readonly LocString Age = new("community.age", "Maximum S-report age (seconds)");
        public static readonly LocString Kinds = new("community.kinds", "Show event kinds");
        public static readonly LocString All = new("community.all", "All events");
        public static readonly LocString Trains = new("community.trains", "Trains");
        public static readonly LocString SRanks = new("community.sRanks", "S ranks");
        public static readonly LocString Count = new("community.count", "Explicit A-rank target");
        public static readonly LocString CountHelp = new("community.countHelp", "0 uses a single expansion's total. Combined trains have no automatic total unless you set one here before starting; conductor and quiet-end rules still apply. An explicit target includes all instances.");
        public static readonly LocString PreferJob = new("community.preferJob", "Use selected battle job even on another battle job");
        public static readonly LocString PreferJobHelp = new("community.preferJobHelp", "Requires battle gear-set switching and a valid selected set. Swaps before travelling, never during combat.");
        public static readonly LocString OneTag = new("community.oneTag", "Send at most one ranged tag per mark");
        public static readonly LocString OneTagHelp = new("community.oneTagHelp", "Limits accepted action requests while ranged tagging is on. A sent request does not prove a hit or credit. The kill ledger still decides credit; this does not switch to full rotation.");
        public static readonly LocString Hold = new("community.hold", "Hold after an S-rank kill (seconds)");
        public static readonly LocString HoldHelp = new("community.holdHelp", "0 ends immediately. Waits at most 120 seconds for manual follow-up. Does not detect or fight SS spawns. Stop cancels the hold and after-run action.");
        public static readonly LocString Reopen = new("community.reopen", "Reopen owned recruitment after a departure");
        public static readonly LocString ReopenHelp = new("community.reopenHelp", "Requires a listing confirmed by this run, the same character and native party ID, and local party leadership. Reopens in a lull at most three times per run, once per minute. Never changes a foreign listing or cross-world party.");
        public static readonly LocString Initial = new("community.initial", "Use full rotation after the initial ranged request");
        public static readonly LocString InitialHelp = new("community.initialHelp", "While ranged tagging is enabled, switches after the game accepts one action request. Takes precedence over one-request-only mode. Does not claim that the request hit or earned credit.");
        public static readonly LocString ExitCosts = new("community.exitCosts", "Extra aetheryte exit cost (meters)");
        public static readonly LocString ExitCostsHelp = new("community.exitCostsHelp", "User supplied extra route cost for the current zone's attuned aetherytes, 0 to 2000 meters. Helps avoid underground exits without assuming an unmeasured Tertium penalty. 0 keeps the existing route cost.");
        public static readonly LocString JoinPreview = new("community.joinPreview", "Join this open Hunt listing");
        public static readonly LocString JoinPreviewHelp = new("community.joinPreviewHelp", "Suspend automatic joining first. While stopped and solo, open a listing in the game's Party Finder to inspect it here. This button rechecks the exact listing and presses its enabled Join button once. You answer any game confirmation. Does not search for or infer a conductor's party.");

        public static readonly LocString[] Release =
        [
            new("changelog.r1700.1", "Fixed destination-only party teleport questions, reported instance macro formats and early combined-expansion completion."),
            new("changelog.r1700.2", "Added opt-in fresh S-rank auto-join, event-kind filters, persistent suspension, explicit mark targets and preferred battle jobs."),
            new("changelog.r1700.3", "Added bounded owned-party recruitment reopening, exact open-listing manual join, ranged-request limits and initial rotation, manual S follow-up holds and user supplied exit costs."),
            new("changelog.r1700.4", "Added read-only diagnostics. No SS spawns, physical data-center equivalence or unmeasured Tertium costs are inferred."),
            new("changelog.r1700.5", "Added bounded same-floor waiting offsets using the exact validated ground path and explicit manual-only Sonar S-rank chat reports."),
            new("changelog.r1700.6", "Added a reviewed manual scout conductor board, explicit next-flag announcements, exact observed-death progression, visible currency costs and a same-session manual spending break."),
        ];
    }
}
