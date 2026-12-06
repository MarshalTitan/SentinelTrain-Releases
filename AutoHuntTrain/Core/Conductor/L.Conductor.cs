namespace AutoHuntTrain.Core.Localization;

internal static partial class L
{
    public static class Conductor
    {
        public static readonly LocString Initial = new("community.conductor.initial", "Review scout data before activating the conductor board.");
        public static readonly LocString RouteDescription = new("community.conductor.routeDescription", "Estimated straight-line route within each zone/instance; terrain and flight paths are not modelled.");
        public static readonly LocString PreviewSummary = new("community.conductor.previewSummary", "World {0}; {1} stops; estimated within-zone distance {2:F0}m.");
        public static readonly LocString PreviewStop = new("community.conductor.previewStop", "{0}. {1}{2}: {3} ({4:F1}, {5:F1})");
        public static readonly LocString InstanceSuffix = new("community.conductor.instanceSuffix", " i{0}");
        public static readonly LocString Reviewed = new("community.conductor.reviewed", "Scout route reviewed. Activation keeps this exact plan; no movement or instance changes are performed.");
        public static readonly LocString Stopped = new("community.conductor.stopped", "Conductor board stopped. A saved route never starts itself.");
        public static readonly LocString Completed = new("community.conductor.completed", "All reviewed conductor stops are complete.");
        public static readonly LocString Announced = new("community.conductor.announced", "The reviewed next flag was announced by your explicit request.");
        public static readonly LocString Captured = new("community.conductor.captured", "The exact targeted local A rank was copied into scout text. Review it before activation.");
        public static readonly LocString OpenCurrencyShop = new("community.conductor.openCurrencyShop", "Open the desired currency vendor page to inspect its exact live costs. Purchases remain manual.");
        public static readonly LocString CurrencyUnavailable = new("community.conductor.currencyUnavailable", "Exact live item/currency vectors are unavailable for this shop. No automated exchange is supported.");
        public static readonly LocString CurrencyReadOnly = new("community.conductor.currencyReadOnly", "Current open currency shop, read only. No exchange is submitted. All nonzero cost slots are shown as exact item IDs.");
        public static readonly LocString CurrencyCost = new("community.conductor.currencyCost", "item {0} x{1}");
        public static readonly LocString CurrencyRow = new("community.conductor.currencyRow", "item {0} x{1}: {2}");
        public static readonly LocString Guide = new("community.conductor.guide", "Next {0}/{1}: {2}, {3}{4} ({5:F1}, {6:F1}). Travel and instance changes are manual.");
        public static readonly LocString Refused = new("community.conductor.refused", "Conductor action refused: {0}.");
        public static readonly LocString Section = new("community.conductor.section", "Reviewed conductor board and manual spending");
        public static readonly LocString Help = new("community.conductor.help", "Import manually scouted A-rank points for one world. Groups keep their supplied order; points within a zone/instance use a straight-line estimate. No live scout feed, automatic travel or instance switch is performed. Stop riding and suspend auto-join before activation. Saved text requires a new review after loading. Readiness checks loaded Questionable/Artisan active-work signals; it does not prove their staged queues are empty. Independent simultaneous runners are unsupported.");
        public static readonly LocString Input = new("community.conductor.input", "Scout JSON (schema 1)");
        public static readonly LocString CaptureButton = new("community.conductor.captureButton", "Use targeted local A rank");
        public static readonly LocString ReviewButton = new("community.conductor.reviewButton", "Review scout route");
        public static readonly LocString ActivateButton = new("community.conductor.activateButton", "Activate reviewed board");
        public static readonly LocString StopButton = new("community.conductor.stopButton", "Stop conductor board");
        public static readonly LocString AutoAdvance = new("community.conductor.autoAdvance", "Advance after exact observed mark death");
        public static readonly LocString AutoAdvanceHelp = new("community.conductor.autoAdvanceHelp", "Off by default. Requires the same local mark to be observed alive and later at zero HP on the reviewed world, zone and instance. Missing or ambiguous objects never advance. Progression never posts chat.");
        public static readonly LocString NextButton = new("community.conductor.nextButton", "Manually skip this stop");
        public static readonly LocString Channel = new("community.conductor.channel", "Explicit announcement channel");
        public static readonly LocString AnnounceButton = new("community.conductor.announceButton", "Announce reviewed next flag");
        public static readonly LocString SpendingSection = new("ride.spending.section", "Manual spending break");
        public static readonly LocString SpendingHelp = new("community.conductor.spendingHelp", "While waiting between train marks, pause this exact ride for manual currency shopping. Travel and purchases remain yours. Resume requires the original character/world/conductor, settled helpers and a new matching conductor flag received during the break within the last two minutes. Logout, changed identity, Stop or a 30-minute deadline revoke the bookmark.");
        public static readonly LocString SpendingPauseButton = new("community.conductor.spendingPauseButton", "Pause ride for manual spending");
        public static readonly LocString SpendingResumeButton = new("community.conductor.spendingResumeButton", "Resume this ride after manual spending");
        public static readonly LocString SpendingStopButton = new("community.conductor.spendingStopButton", "Stop ride and end spending break");
        public static readonly LocString SpendingStarted = new("community.conductor.spendingStarted", "Ride paused for manual currency shopping. Wait for a new matching conductor flag, then explicitly resume on the original character and world.");
        public static readonly LocString SpendingWaiting = new("community.conductor.spendingWaiting", "Manual spending break: waiting for the original session, idle helpers and a fresh matching conductor flag. Stop ends this bookmark.");
        public static readonly LocString CleanupPending = new("community.conductor.cleanupPending", "Waiting for the previous task to finish cleanup. New work remains blocked.");
        // Order matches ConductorRefusal; values are labels, never raw protocol enum names in the UI.
        public static readonly LocString[] Reasons =
        [
            new("community.conductor.reason.none", "No refusal"),
            new("community.conductor.reason.active", "Stop the active conductor board first"),
            new("community.conductor.reason.invalidJson", "Invalid or incomplete scout JSON"),
            new("community.conductor.reason.unsupportedSchema", "Unsupported scout schema"),
            new("community.conductor.reason.unknownWorld", "Unknown world"),
            new("community.conductor.reason.invalidStop", "An exact A-rank scout could not be verified"),
            new("community.conductor.reason.duplicateStop", "Duplicate mark in the same zone and instance"),
            new("community.conductor.reason.emptyPlan", "No scout stops supplied"),
            new("community.conductor.reason.tooManyStops", "Too many scout stops"),
            new("community.conductor.reason.reviewRequired", "Review the current scout text first"),
            new("community.conductor.reason.identityChanged", "The original character or world changed"),
            new("community.conductor.reason.wrongWorld", "Travel to the reviewed world manually"),
            new("community.conductor.reason.wrongLocation", "Travel to the reviewed zone and instance manually"),
            new("community.conductor.reason.busy", "The player or another workflow is busy or unreadable"),
            new("community.conductor.reason.expired", "The conductor activation expired"),
            new("community.conductor.reason.nothingObserved", "No exact mark observation"),
            new("community.conductor.reason.completed", "The reviewed conductor plan is complete"),
            new("community.conductor.reason.invalidChannel", "Invalid chat channel or unsafe text"),
            new("community.conductor.reason.throttled", "Wait before announcing again"),
            new("community.conductor.reason.dispatchFailed", "The flag or announcement was not confirmed")
        ];
    }
}
