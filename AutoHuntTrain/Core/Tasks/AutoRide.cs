using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Game;
using AutoHuntTrain.Core.Game.Ops;
using AutoHuntTrain.Core.Game.Player;
using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Stats;
using AutoHuntTrain.Core.Train;
using AutoHuntTrain.Core.Travel;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using ECommons.DalamudServices;
using Lumina.Excel.Sheets;
using System.Numerics;
using System.Threading.Tasks;
using SentinelCore.Diagnostics;

namespace AutoHuntTrain.Core.Tasks;

// Follows the conductor's flags: each one is a leg, the newest flag always wins unless it only repeats one already
// known, and at every flag the zone's mark is fought for credit once someone has pulled it. A ride from an
// announcement first travels to the train's start and, when the announcement named no conductor, uses train instructions and plausible
// A-rank flags to identify the conductor. A matching A-rank report can change the listening map. The ride
// ends on Stop, once every mark of the expansion is credited, when the conductor says the train is over, or when no
// flag comes: for the idle limit until the first flag is followed, for the quiet time once a mark is credited.
internal sealed partial class AutoRide : AutoCommon
{
    private const string Scope = "ride";
    private const string JourneyLabel = "ride-journey";
    private const int WaitPollFrames = 10;
    private const int MarkPollFrames = 6;
    // Room for a teleport, an instance change and the longest flight a zone allows, well inside the idle limit.
    internal const int LegBudgetMs = 20 * TimeUnits.MillisecondsPerMinute;
    // A conductor flags where the mark stands, and it roams a little before the pull.
    private const float FlagMarkRadiusMeters = RideSafety.StopRadius;
    private const int MarkHealthSampleMs = 250;
    private const float EngageAtOnceBelowHealth = 0.5f;
    private const int QuietEndMinutesMin = 2;
    private const int MinimumZoneInstances = 2;
    private const int ZoneTeleportWatchdogMs = 60_000;
    // A conductor's thank-you can come on the way to the last flag or on entering the last zone, before its marks
    // (Discord: "Stopping train prematurely"), so it ends the ride only once the ride has been idle for a while after it.
    private const int MinThanksGraceMs = TimeUnits.MillisecondsPerMinute;
    private const int TypingPollFrames = 10;
    // The upkeep conditions read the bag and the status list, so a quiet wait asks at most this often.
    private const int UpkeepCheckIntervalMs = 5_000;
    private const string UnknownStartZone = "the start zone";
    // A mark alive near a flag is in view as soon as the character gets there, so with the next train's flag already
    // held, a flag still without one after this long has lost its mark.
    private const int HeldFlagMarkAbsentMs = 15_000;
    // A conductor flags the first mark a little before the announced start.
    private static readonly TimeSpan PickWindowBeforeStart = TimeSpan.FromMinutes(2);

    private readonly AutoHuntSession session;
    private protected override AutoHuntSession? TagSession => session;
    private readonly RideProgress progress;
    private readonly FlagListener listener;
    // Replaced only when a later post gives the start of a train announced without one.
    private Announcement? announcement;
    private readonly Action<FlagPost> onPosted;
    private readonly Action<SpokenLine> onSpoken;
    // A newer flag, the conductor ending the train or an instance call that is due cuts short whatever the ride is
    // doing besides a fight.
    private readonly Func<bool> interrupted;
    private readonly IFramework.OnUpdateDelegate sampleMarkHealth;
    private readonly bool[] creditedMarks = new bool[HuntMarkRegistry.Marks.Length];

    private readonly ConductorEvidence evidence = new();
    private ConductorIdentity conductor = ConductorIdentity.None;
    private int lastReportVersion;
    private FlagPost pending;
    private bool hasPending;
    private FlagPost legFlag;
    private bool hasLegFlag;
    private FlagPost arrivedFlag;
    private bool hasArrivedFlag;
    // The flag taken, from its leg through the fight at it.
    private FlagPost followedFlag;
    private bool followingFlag;
    // A flag in another expansion than the ride's, held back until the ride is done with the flag of its own in hand.
    private FlagPost heldFlag;
    private bool hasHeldFlag;
    private bool travelling;
    private bool engaging;
    private bool conductorEnded;
    private bool thanked;
    private long thankedAtMs;
    private long lastFlagAtMs;
    private int legCount;
    private MarkSighting engagedMark;
    private ZoneMarkSighting lastLocalMark;
    private DateTime lastLocalSeen;
    private bool teleportAfterReturn;
    private long nextHealthSampleAtMs;
    private long quietSinceMs;
    // When the announced train is expected to set off, on the tick clock; the quiet time never counts from before it.
    private long startClockMs;
    // When the character reached the train's start; on a guessed start only a flag heard from then on picks a conductor.
    private DateTime startReachedAtUtc = DateTime.MaxValue;
    private int seenFeedVersion = -1;
    private int conductorFeedVersion = -1;
    private long nextUpkeepCheckAtMs;
    // The zone a party member's teleport, accepted during the ride, took the character into; spent by the next leg.
    private uint offeredTerritoryId;
    private RideLeg? activeLeg;

    public AutoRide(AutoHuntSession session, RideProgress progress, FlagListener listener, Announcement? announcement = null)
    {
        this.session = session;
        this.progress = progress;
        this.listener = listener;
        this.announcement = session.UpdatedPlan ?? announcement;
        session.ExpectedMarkCount ??= Math.Clamp(Plugin.Instance.Configuration.ExpectedMarkCount, 0, 200);
        session.CombinedTrain |= this.announcement?.CombinedTrain == true;
        onPosted = OnPosted;
        onSpoken = OnSpoken;
        interrupted = () => hasPending || conductorEnded || InstanceInterruptNeeded() || StopLeg();
        sampleMarkHealth = SampleMarkHealth;
    }

    internal static ExpansionKind? ExpansionOf(uint territoryId)
    {
        var territory = Svc.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territoryId);
        return territory is { } row ? ExpansionKindExtensions.FromExVersion(row.ExVersion.RowId) : null;
    }

    protected override async Task Execute()
    {
        listener.Posted += onPosted;
        listener.Spoken += onSpoken;
        lastFlagAtMs = Environment.TickCount64;
        try
        {
            await HoldCombatMovementAndSettle(Scope);
            await BattleGearset.PrepareForRide(session, CancelToken);
            AdoptConductor();
            if (announcement is { } plan)
            {
                if (!await TravelToAnnouncement(plan))
                {
                    return;
                }

                if (EndSearchIfDue(announcement ?? plan, recheckFeed: true)) return;
                await PostLookingForGroup();
            }

            PublishCredits();
            if (!hasPending)
            {
                PrimeFromRecentFlags();
            }

            BeginWaiting();
            await FollowConductor();
        }
        catch (Exception exception)
        {
            session.RecordFault(exception, CancelToken);
            throw;
        }
        finally
        {
            listener.RidingConductor = ConductorIdentity.None;
            listener.Posted -= onPosted;
            listener.Spoken -= onSpoken;
            ReleaseCombatMovement(Scope);
        }
    }

    // The hunt's phase is the finer word while a mark is fought; Idle only marks its end, and the ride names what follows.
    private protected override void OnMarkPhaseChanged(HuntPhase phase)
    {
        if (phase != HuntPhase.Idle)
        {
            progress.SetPhase(phase);
        }
    }

    // A manual ride follows the conductor the player set. An announced ride follows the one it kept through a pause,
    // else the one the announcement named, else a sender corroborated by train calls and spawn locations.
    private void AdoptConductor()
    {
        var manual = Conductor.Current;
        if (announcement is not { } plan)
        {
            SetConductor(manual, ConductorSource.Manual);
            return;
        }

        progress.SetStartTerritory(session.SonarZone != 0 ? session.SonarZone : plan.TerritoryId);
        if (ApplyManualSelection(manual)) return;
        if (session.Conductor.IsSet)
        {
            SetConductor(session.Conductor, session.ConductorSource);
            return;
        }

        if (plan.NamesConductor)
        {
            SetConductor(plan.Conductor, ConductorSource.Announced);
            Diag($"Ride: the announcement names {Conductor.Describe(plan.Conductor)} as the conductor");
            return;
        }

        SetConductor(ConductorIdentity.None, ConductorSource.None);
        var from = plan.StartIsGuessed
            ? "once the character is there, since the post gave no start time"
            : $"from {PickWindowBeforeStart.TotalMinutes:F0} minutes before the {(plan.NamesStartWindow ? "earliest " : string.Empty)}start";
        Diag($"Ride: the announcement names no conductor; listening for train calls and A-rank flags in {StartZoneName()} {from}");
    }

    private void SetConductor(in ConductorIdentity identity, ConductorSource source)
    {
        if (conductor.IsSet && !conductor.SameAs(identity))
        {
            hasPending = hasHeldFlag = hasInstanceRequest = thanked = false;
            instanceRequestHandled = false;
            hasArrivedFlag = false;
        }
        conductor = identity;
        listener.RidingConductor = identity;
        session.Conductor = identity;
        session.ConductorSource = source;
        progress.SetConductor(identity, source);
    }

    private bool ApplyManualSelection(ConductorIdentity manual)
    {
        if (session.ManualSelectionVersion == Conductor.SelectionVersion) return false;
        session.ManualSelectionVersion = Conductor.SelectionVersion;
        if (!manual.IsSet && session.ConductorSource != ConductorSource.Manual) return false;
        SetConductor(manual, manual.IsSet ? ConductorSource.Manual : ConductorSource.None);
        Diag(manual.IsSet ? $"Ride: using the selected conductor {Conductor.Describe(manual)}."
            : "Ride: manual conductor cleared. Listening for a verified conductor.");
        return true;
    }

    // A manual ride follows whatever the player sets, at any time. On an announced ride a conductor set by hand after
    // the ride started overrides the announced or picked one; the one set before it started is an old pick.
    private ConductorIdentity RefreshConductor()
    {
        var manual = Conductor.Current;
        if (announcement is null)
        {
            if (!manual.SameAs(conductor))
            {
                SetConductor(manual, ConductorSource.Manual);
                Diag(manual.IsSet ? $"Ride: the conductor is now {Conductor.Describe(manual)}" : "Ride: the conductor was cleared; waiting until one is set");
            }

            return conductor;
        }

        ApplyManualSelection(manual);

        // A later relay can fill the conductor on the same listing. Only that listing can
        // supersede a guess, and a manual choice always wins.
        var feed = Plugin.Instance.Feed;
        if (announcement is { Id: > 0 } plan && conductorFeedVersion != feed.Version)
        {
            conductorFeedVersion = feed.Version;
            if (feed.TryFind(plan.Id, out var updated) && updated.IsTrain
                && updated.World.Id == plan.World.Id && updated.Group == plan.Group)
            {
                if (updated.Groups != plan.Groups || (updated.CombinedTrain && !plan.CombinedTrain))
                {
                    session.UpdatedPlan = announcement = plan with
                    {
                        ListedGroups = updated.Groups | plan.Groups,
                        CombinedTrain = plan.CombinedTrain || updated.CombinedTrain,
                    };
                    session.CombinedTrain |= updated.CombinedTrain;
                }
                if (updated.NamesConductor && session.ConductorSource is ConductorSource.None or ConductorSource.Picked)
                {
                    SetConductor(updated.Conductor, ConductorSource.Announced);
                    Diag($"Ride: the updated train announcement names {Conductor.Describe(conductor)}.");
                }
            }
        }
        return conductor;
    }

    private async Task<bool> TravelToAnnouncement(Announcement plan)
    {
        var group = plan.RouteLabel;
        TakeGivenStart();
        plan = announcement ?? plan;
        if (EndSearchIfDue(plan, recheckFeed: !session.ResumeJourney)) return false;
        if (session.ArrivedAtTrain)
        {
            if (Svc.PlayerState.CurrentWorld.RowId != plan.World.Id)
            {
                Warn("Ride: the character is no longer on the train world. Ending the paused ride.");
                return false;
            }
            NoteStartReached(plan);
            Diag($"Ride: already at the start of the {group} train on {plan.World.Name} from before the pause; not travelling again");
            return true;
        }

        var resumed = session.ResumeJourney;
        session.ResumeJourney = false;
        progress.SetRidePhase(RidePhase.Journey);
        Diag($"Ride: {(resumed ? "resuming the journey" : "travelling")} to the {group} train on {plan.World.Name} ({plan.World.DataCenterName}), {LeadText(plan)}");
        // The world comes first on its own, because a transfer can take long enough for the train to leave its start.
        if (!await CompleteJourney(plan, group, JourneyPlan.ToWorld(plan.World.Name, 0, 0, 0), resumed))
        {
            return false;
        }

        TakeGivenStart();
        plan = announcement ?? plan;
        if (EndSearchIfDue(plan, recheckFeed: true)) return false;
        // Start the guessed-time listening window on the destination world. A local
        // flag heard during a guest read or mount cast must survive the arrival check.
        if (startReachedAtUtc == DateTime.MaxValue) startReachedAtUtc = DateTime.UtcNow;
        // Allow an inbound flag its normal correction window before choosing a listening map.
        var reviewDeadline = Environment.TickCount64 + (RideSafety.ReviewSeconds + 1) * 1_000;
        while (!hasPending && !conductorEnded && !CancelToken.IsCancellationRequested
            && Environment.TickCount64 < reviewDeadline && listener.HasPendingReview(conductor) && !plan.PastTrainListingAt(DateTime.UtcNow))
            await NextFrame(WaitPollFrames);

        if (!hasPending && (conductor.IsSet || DateTime.UtcNow >= plan.EarliestStartAtUtc))
            PrimeFromRecentFlags();
        if (!await ReachListeningMap(plan)) return false;
        plan = announcement ?? plan;

        // Shout reaches only the zone it is posted in, so a ride left where the journey ended may never hear the train.
        if (!hasPending && !conductorEnded && session.SonarZone == 0 && !plan.NamesAetheryte && !plan.NamesTerritory)
        {
            Warn($"Ride: neither the relay nor the post names an aetheryte or zone this plugin can read for the {group} train on {plan.World.Name}; waiting for the first flag in {TerritoryNames.Of(Svc.ClientState.TerritoryType)}. Text: {FeedListener.Flatten(plan.Message)}");
            Svc.Chat.PrintError($"{AhtConstants.LogPrefix} {Loc.T(L.Ride.ChatNoStart)}");
        }

        session.ArrivedAtTrain = true;
        NoteStartReached(plan);
        Diag($"Ride: at the start of the {group} train on {plan.World.Name} in {TerritoryNames.Of(Svc.ClientState.TerritoryType)}, {LeadText(plan)} ({ConditionTag()})");
        return true;
    }

    private void NoteStartReached(in Announcement plan)
    {
        if (startReachedAtUtc == DateTime.MaxValue) startReachedAtUtc = DateTime.UtcNow;
        SetStartClock(plan);
    }

    private void SetStartClock(in Announcement plan)
    {
        startClockMs = IdleClockStart(plan);
        var wait = startClockMs - Environment.TickCount64;
        Diag(wait > 0
            ? $"Ride: the idle limit and the quiet time count from {plan.LatestStartAtUtc:HH:mm:ss}Z, {(plan.StartIsGuessed ? "the end of the grace after the post, which gave no start" : plan.NamesStartWindow ? "the later end of the start window" : "the start")}, {wait / TimeUnits.MillisecondsPerSecond}s from now"
            : $"Ride: the train's expected start at {plan.LatestStartAtUtc:HH:mm:ss}Z has passed; the idle limit counts from now");
    }

    private async Task<bool> CompleteJourney(Announcement plan, string group, JourneyPlan journey, bool resumed)
    {
        JourneyOutcome outcome;
        try
        {
            // The first flag is followed from wherever the character stands, so the start's zone is as good as its aetheryte.
            outcome = await TravelToWorld(journey, resumed, plan.StartAtUtc + TrainOrder.Lifetime, anywhereInZone: true);
        }
        finally
        {
            session.DataCenterTransferPending = false;
        }

        if (CancelToken.IsCancellationRequested)
        {
            NoteJourneyCut(plan, group);
            return false;
        }

        if (outcome != JourneyOutcome.Arrived)
        {
            EndOnJourney(plan, group, outcome);
            return false;
        }

        return true;
    }

    // The relay named the zone but not its aetheryte: the attuned one nearest the flagged spot, or any attuned one, is the stop.
    private async Task<bool> TravelToStartZone(Announcement plan)
    {
        var zoneName = TerritoryNames.Of(plan.TerritoryId);
        var destination = plan.MapCoordinates is { } coordinates && MapCoordinates.TryToWorld(plan.TerritoryId, coordinates, out var point) ? point : Vector3.Zero;
        var reached = false;
        await RunWithStatusPinned(
            $"Teleporting to {zoneName}",
            async () =>
            {
                var label = $"{JourneyLabel}-zone";
                if (await HumanDelayBeforeTeleport(plan.TerritoryId, label) && StartStillCurrent(plan))
                {
                    reached = await TeleportToTerritory(plan.TerritoryId, destination, label, ZoneTeleportWatchdogMs,
                        mayDepart: () => StartStillCurrent(plan));
                }
            });
        return reached;
    }

    // Already in the zone there is no teleport to hesitate before.
    private async Task<bool> HumanDelayBeforeTeleport(uint territoryId, string label)
        => Svc.ClientState.TerritoryType == territoryId || await HumanDelay(HumanAction.Teleport, label);

    // A refused journey never moved the character, so only a journey that did go somewhere hands on to the way home.
    // A refused journey and an overdue transfer have said why in chat already.
    private void EndOnJourney(in Announcement plan, string group, JourneyOutcome outcome)
    {
        session.Outcome = RideOutcome.Abandoned;
        session.SearchExpired = outcome == JourneyOutcome.Overdue || plan.PastTrainListingAt(DateTime.UtcNow);
        session.CompletedByStopCondition = outcome != JourneyOutcome.Refused;
        Warn($"Ride: the journey to the {group} train on {plan.World.Name} ended with {outcome}; the ride ends");
        if (outcome is JourneyOutcome.Refused or JourneyOutcome.Overdue)
        {
            return;
        }

        Svc.Chat.PrintError($"{AhtConstants.LogPrefix} Could not reach the {group} train on {plan.World.Name} ({outcome}); the ride ends. The log has the details.");
    }

    private void NoteJourneyCut(in Announcement plan, string group)
    {
        if (Svc.ClientState.IsLoggedIn || Plugin.Instance.Configuration.PendingRide is null)
        {
            Diag($"Ride: the journey to the {group} train on {plan.World.Name} was cancelled");
            return;
        }

        Warn($"Ride: the journey to the {group} train on {plan.World.Name} ({plan.World.DataCenterName}) was cut while logged out for the data center transfer; the ride is picked up again at login");
    }

    // A visited data center has no Grand Company mender for the character and its food may run out there, so the
    // upkeep runs once before leaving, and only when nothing the character is doing would be torn down by the relog.
    // The game refuses the transfer to a party member, so a party is left first rather than ending the ride.
    private protected override async Task<bool> PrepareDataCenterTransfer(WorldInfo target, string label)
    {
        if (PartyOps.InParty())
        {
            Diag($"{label}: in a party before the data center transfer to {target.Name}; leaving it, since the game refuses the transfer otherwise");
            await LeaveParty($"{label}-leave-party");
            if (CancelToken.IsCancellationRequested)
            {
                return false;
            }
        }

        if (TransferGuard.Blocker() is { } reason)
        {
            Warn($"{label}: the data center transfer to {target.Name} was not started: {reason}; the ride ends");
            Svc.Chat.PrintError($"{AhtConstants.LogPrefix} The trip to {target.Name} on {target.DataCenterName} was not started: {reason}. The ride ends.");
            return false;
        }

        session.DataCenterTransferPending = true;
        Diag($"{label}: running the upkeep before the data center transfer to {target.Name}");
        await RunUpkeep(travelAllowed: true);
        return !CancelToken.IsCancellationRequested;
    }

    private protected override void OnDataCenterTransferRequested()
    {
        session.CrossedDataCenter = true;
        if (announcement is not { } plan)
        {
            return;
        }

        Plugin.Instance.Configuration.SetPendingRide(PendingRide.From(plan, session));
        Diag($"Ride: saved the {plan.RouteLabel} train on {plan.World.Name} for the login after the transfer");
    }

    // Once per ride, at the train's start: a train's parties share the credit on a mark, and a shout finds one. A flag
    // heard during the pause before it cuts the pause short, so the shout never holds up the ride.
    private async Task PostLookingForGroup()
    {
        var configuration = Plugin.Instance.Configuration;
        if (!configuration.PostLookingForGroup || session.LookingForGroupPosted || PartyOps.InParty())
        {
            return;
        }

        var text = (configuration.LookingForGroupText ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            session.LookingForGroupPosted = true;
            Diag("Ride: the looking-for-group text is empty; nothing posted");
            return;
        }

        await HumanDelay(HumanAction.LookingForGroup, "Ride", interrupted);
        if (CancelToken.IsCancellationRequested || hasPending || conductorEnded || PartyOps.InParty()
            || (announcement is { } posted && (posted.World.Id != Svc.PlayerState.CurrentWorld.RowId
                || (!session.JoinedTrain && posted.PastTrainListingAt(DateTime.UtcNow)))))
        {
            return;
        }

        session.LookingForGroupPosted = true;
        if (PartyOps.Shout(text))
        {
            Diag($"Ride: posted \"{text}\" in Shout to find a party");
        }
    }

    // The idle limit counts from the latest the train is expected to start, the later end of a window or the grace
    // after a guessed start, so a train reached early is not given up before it begins.
    private static long IdleClockStart(in Announcement plan)
    {
        var lead = plan.LatestStartAtUtc - DateTime.UtcNow;
        var leadMs = lead > TimeSpan.Zero ? (long)lead.TotalMilliseconds : 0;
        return Environment.TickCount64 + leadMs;
    }

    // A later post can give the start of a train announced without one after the ride set off; the feed then lists the
    // train under the same id with that start, and the ride takes it for its idle clock, quiet time and conductor pick.
    // A ride rebuilt after a data center transfer has id 0, which the feed never lists, and keeps its guess.
    private void TakeGivenStart()
    {
        if (announcement is not { StartIsGuessed: true } plan)
        {
            return;
        }

        var feed = Plugin.Instance.Feed;
        if (feed.Version == seenFeedVersion)
        {
            return;
        }

        seenFeedVersion = feed.Version;
        if (!feed.TryFind(plan.Id, out var listed) || listed.StartIsGuessed)
        {
            return;
        }

        session.CombinedTrain |= listed.CombinedTrain;
        var given = plan with
        {
            ListedGroups = listed.Groups | plan.Groups,
            CombinedTrain = listed.CombinedTrain || plan.CombinedTrain,
            StartAtUtc = listed.StartAtUtc,
            StartSource = listed.StartSource,
            EarliestStartAtUtc = listed.EarliestStartAtUtc,
        };
        session.UpdatedPlan = announcement = given;
        Diag($"Ride: a later post gave the start of the {given.RouteLabel} train on {given.World.Name}: {LeadText(given)}; the ride waits for it from now on");
        if (startClockMs > 0)
        {
            SetStartClock(given);
        }
    }

    private static string LeadText(in Announcement plan)
    {
        var nowUtc = DateTime.UtcNow;
        if (plan.StartIsGuessed)
        {
            return $"its post gave no start time and is {(nowUtc - plan.StartAtUtc).TotalMinutes:F0} min old";
        }

        var lead = plan.LeadAt(nowUtc);
        var window = plan.NamesStartWindow ? $" (window from {plan.EarliestStartAtUtc:HH:mm}Z)" : string.Empty;
        return lead > TimeSpan.Zero ? $"it starts in {lead.TotalMinutes:F0} min{window}" : $"it started {(-lead).TotalMinutes:F0} min ago{window}";
    }

    private async Task FollowConductor()
    {
        while (!CancelToken.IsCancellationRequested)
        {
            if (conductorEnded)
            {
                EndOnConductorPhrase();
                return;
            }

            if (IsMarkKnockedOut())
            {
                if (!await RecoverAtFlag(hasArrivedFlag ? arrivedFlag : default)) return;
                BeginWaiting();
                continue;
            }

            // Re-evaluate a recent flag once on a manual selection or a late Sonar
            // sighting. A manual change also invalidates a former conductor's queue.
            if (session.ManualSelectionVersion != Conductor.SelectionVersion)
            {
                if (announcement is null) session.ManualSelectionVersion = Conductor.SelectionVersion;
                RefreshConductor();
                ShowWaiting();
                if (!hasPending && conductor.IsSet) PrimeFromRecentFlags();
            }
            var version = Plugin.Instance.ARanks.SightingVersion;
            if (version != lastReportVersion)
            {
                lastReportVersion = version;
                if (!hasPending && !conductor.IsSet && announcement is not null)
                    RecheckRecentDirection();
            }
            if (!hasPending)
            {
                if (ReleaseHeldFlag())
                {
                    continue;
                }

                if (ThanksEndReached())
                {
                    conductorEnded = true;
                    EndOnConductorPhrase();
                    return;
                }

                TakeGivenStart();
                if (await HandlePendingInstanceRequest())
                {
                    continue;
                }

                if (announcement is { } search && !session.JoinedTrain && SearchPollDue(Environment.TickCount64))
                {
                    if (EndSearchIfDue(search)) return;
                    if (await TryCatchUpFromSonar(search))
                    {
                        if (!hasPending && !conductorEnded && !conductor.IsSet) PrimeFromRecentFlags();
                        BeginWaiting();
                        continue;
                    }
                    if (CancelToken.IsCancellationRequested || session.CompletedByStopCondition) return;
                    if (hasPending || conductorEnded) continue;
                }

                if (IdleLimitReached())
                {
                    EndOnSilence(IdleLimitMs());
                    return;
                }

                if (QuietEndReached())
                {
                    EndOnSilence(QuietEndMs());
                    return;
                }

                await UpkeepWhenQuiet();
                // Observe a verified incoming link each frame without running expensive
                // quiet-time upkeep or feed validation more often than before.
                if (TrainNavigation.Instance.Provider.Optimization is { Enabled: true, ChainDestinations: true })
                {
                    for (var f = 0; f < WaitPollFrames && !hasPending && !conductorEnded && !CancelToken.IsCancellationRequested; ++f)
                        await NextFrame();
                }
                else await NextFrame(WaitPollFrames);
                continue;
            }

            await HoldWhileTyping("the way to the flag");
            if (IsMarkKnockedOut()) continue;
            // Keep listening on the original map. A correction can replace pending
            // immediately, including a new same-zone pin that needs no delay.
            if (hasPending && !TransferReady(pending) && pending.Review is { Withdrawn: false }
                && FreshForDeparture(pending))
            {
                Status = $"Checking the link to {TerritoryNames.Of(pending.TerritoryId)} before teleporting";
                await NextFrame(3);
                continue;
            }
            if (!TryTakePending(out var flag))
            {
                ShowWaiting();
                continue;
            }

            followedFlag = flag;
            session.JoinedTrain = true;
            followingFlag = true;
            try
            {
                await HandleFlag(flag);
            }
            finally
            {
                followingFlag = false;
            }

            if (AllExpectedMarksCredited(out var expansion))
            {
                EndOnAllCredited(expansion);
                return;
            }
        }
    }

    // A flag posted shortly before the ride started, or while the journey ran, is still the train's current stop.
    private void PrimeFromRecentFlags()
    {
        var active = RefreshConductor();
        FlagPost latest;
        if (active.IsSet)
        {
            if (!TryLatestFromConductor(out latest))
            {
                Diag($"Ride: no recent flag from {Conductor.Describe(active)}; waiting for one");
                return;
            }
        }
        else if (!TryLatestQualifying(out latest))
        {
            Diag($"Ride: no flag posted in {StartZoneName()} since the train's start yet; waiting for the first one");
            return;
        }

        if (latest.PostedAtUtc <= session.LastSettledFlagAtUtc)
        {
            Diag($"Ride: the last flag from {Conductor.Describe(conductor)} was already followed before this start; waiting for a new one");
            return;
        }

        var age = DateTime.UtcNow - latest.PostedAtUtc;
        var limitSeconds = Math.Max(0, Plugin.Instance.Configuration.LateJoinLimitSeconds);
        if (age.TotalSeconds > limitSeconds)
        {
            Diag($"Ride: the last flag from {Conductor.Describe(conductor)} is {age.TotalSeconds:F0}s old, past the late-join limit of {limitSeconds}s; waiting for a new one");
            return;
        }

        Diag($"Ride: late join, the flag {Conductor.Describe(conductor)} posted {age.TotalSeconds:F0}s ago in {TerritoryNames.Of(latest.TerritoryId)} is followed first");
        // A call heard on the journey meets this flag here, as it would a flag heard live; left unsettled, it would cut
        // the leg short the moment it moved off.
        OnPosted(latest);
    }

    private void RecheckRecentDirection()
    {
        var now = DateTime.UtcNow;
        for (var i = 0; i < listener.Count; ++i)
        {
            var flag = listener.FromNewest(i);
            if (now - flag.PostedAtUtc > TimeSpan.FromSeconds(45)) break;
            if (!ConductorEvidence.CallsNextMark(flag.Message)) continue;
            if (TryPickConductor(flag) && TryLatestFromConductor(out var latest))
            {
                OnPosted(latest);
                break;
            }
        }
    }

    private void OnPosted(FlagPost post)
    {
        if (CancelToken.IsCancellationRequested || conductorEnded) return;
        if (!InRide(post))
        {
            if (conductor.Matches(post)) Diag("Ride: conductor flag outside current world, listing or freshness window.");
            return;
        }
        var active = RefreshConductor();
        if (active.IsSet)
        {
            if (!FromConductor(post.SenderName, post.SenderWorldId))
            {
                return;
            }
        }
        else if (!TryPickConductor(post))
        {
            return;
        }

        session.ObservedReports++;
        Plugin.Signal(SignalKind.ReportReceived);
        var heard = post;
        post = WithRequestedInstance(heard);
        var decision = Inspect(post);
        if (decision == RideStop.Reject || ConductorEvidence.IsChatter(post.Message)
            || (decision != RideStop.CrystalOnly && ConductorEvidence.IsStaging(post.Message)))
        {
            Plugin.Signal(SignalKind.Rejected);
            var offset = post.Site.Distance(HuntMarkRank.A, out _);
            var reason = ConductorEvidence.IsChatter(post.Message) ? "question or chatter"
                : ConductorEvidence.IsStaging(post.Message) ? "staging call"
                : post.Review?.TransferBlock is { } block ? block
                : offset is null or > RideSafety.StopRadius ? "outside A-rank spawn range"
                : post.Review?.ResetReported == true ? "recent Faloop reset"
                : post.Review?.KnownDead(post.Instance) == true ? "dead mark" : "failed rank or map checks";
            Status = $"Skipped {TerritoryNames.Of(post.TerritoryId)} link · {reason}";
            Diag($"Ride: {Status}. Nearest A spawn {offset:F1}y, via {post.ChatType}.");
            return;
        }
        var report = Plugin.Instance.ARanks.Reports.Near(post.Site, DateTime.UtcNow, trainStop: true);
        Diag($"Ride: checked {TerritoryNames.Of(post.TerritoryId)} within {RideSafety.StopRadius}y. Sonar {report}. Decision {decision}.");
        if (RepeatedFlag(post) is { } repeated)
        {
            Plugin.Signal(SignalKind.Skipped);
            RunLog.Debug($"Ride: flag from {Conductor.Describe(conductor)} in {TerritoryNames.Of(post.TerritoryId)} at ({post.MapX:F1}, {post.MapY:F1}){InstanceText(post)} via {post.ChatType} repeats {repeated}; ignored");
            return;
        }

        if (RideSafety.CanTravel(decision) && HoldsBack(post))
        {
            return;
        }

        session.ValidReports++;
        Plugin.Signal(SignalKind.Validated);
        DropHeldFlagBefore(post);
        NoteFlagAgainstInstanceRequest(heard, post);
        pending = post;
        hasPending = true;
        Plugin.Signal(SignalKind.QueueAdded);
        if (post.TerritoryId != Svc.ClientState.TerritoryType)
        {
            Diag($"Ride: checking {TerritoryNames.Of(post.TerritoryId)} before changing maps. Listening for corrections for {RideSafety.ReviewSeconds}s from the post.");
            if (announcement is { } plan)
                Plugin.Instance.ARanks.PollFaloop(plan, DateTime.UtcNow, CancelToken, activeRide: session.JoinedTrain);
        }
        quietSinceMs = Environment.TickCount64;
        var note = travelling ? "; it supersedes the leg in progress" : engaging ? "; it is taken once the fight ends" : string.Empty;
        if (thanked)
        {
            thanked = false;
            note += "; the thank-you before it was not the end of the train";
        }

        Diag($"Ride: flag from {Conductor.Describe(conductor)} in {TerritoryNames.Of(post.TerritoryId)} at ({post.MapX:F1}, {post.MapY:F1}){InstanceText(post)} via {post.ChatType}{note}");
    }

    // A repeat of the flag being followed, the one last reached or the one waiting is the same stop posted again.
    private string? RepeatedFlag(in FlagPost post)
    {
        if (hasPending && post.Repeats(pending) && !(post.Review?.CrystalOnly == true && pending.Review?.CrystalOnly != true))
        {
            return "the flag waiting to be followed";
        }

        if (hasLegFlag && post.Repeats(legFlag) && post.Review?.CrystalOnly != true)
        {
            return "the flag being travelled to";
        }

        if (hasHeldFlag && post.Repeats(heldFlag))
        {
            return "the flag held back from another expansion";
        }

        return hasArrivedFlag && post.Repeats(arrivedFlag) && post.Review?.CrystalOnly != true ? "the flag last arrived at" : null;
    }

    // A conductor can flag the next train, in another expansion, before the last mark of this one is down (Discord:
    // "Landing quicker?"). While the ride's expansion still has A ranks to credit and the ride has a flag of it in hand,
    // waiting or being followed, the new flag waits until that leg and its fight are over.
    private bool HoldsBack(in FlagPost post)
    {
        // On a declared combination every listed expansion is part of this ride.
        // Queue the verified flag normally, just as for a zone change within one expansion.
        if (announcement is { CombinedTrain: true } route && ExpansionOf(post.TerritoryId) is { } target
            && route.Includes(ExpansionGroups.FromExpansionKind(target))) return false;
        if (session.Expansion is { } first && ExpansionOf(post.TerritoryId) is { } next && first != next)
            session.CombinedTrain = true;
        if (session.Expansion is not { } rideExpansion
            || ExpansionOf(post.TerritoryId) is not { } flagExpansion
            || flagExpansion == rideExpansion
            || !HasFlagInHandOf(rideExpansion, out var inHand))
        {
            return false;
        }

        var expected = ExpectedMarks.For(rideExpansion, session.ExtraZoneInstances);
        var toCredit = expected - session.RankACredited;
        if (expected == ExpectedMarks.Unknown || toCredit <= 0)
        {
            return false;
        }

        var zoneName = TerritoryNames.Of(post.TerritoryId);
        var firstHeld = !hasHeldFlag;
        heldFlag = post;
        hasHeldFlag = true;
        Diag($"Ride: flag from {Conductor.Describe(conductor)} in {zoneName} ({flagExpansion.ShortName()}) at ({post.MapX:F1}, {post.MapY:F1}){InstanceText(post)} via {post.ChatType} is held back: {rideExpansion.ShortName()} still has {toCredit} A rank(s) to credit and the flag in {TerritoryNames.Of(inHand.TerritoryId)} is {(followingFlag ? "being followed" : "waiting to be followed")}; it is followed once that leg and its fight are over");
        if (firstHeld)
        {
            Svc.Chat.Print($"{AhtConstants.LogPrefix} {Loc.T(L.Ride.ChatOtherExpansionHeld, zoneName, rideExpansion.ShortName())}");
        }

        return true;
    }

    private bool HasFlagInHandOf(ExpansionKind expansion, out FlagPost inHand)
    {
        if (followingFlag && ExpansionOf(followedFlag.TerritoryId) == expansion)
        {
            inHand = followedFlag;
            return true;
        }

        if (hasPending && ExpansionOf(pending.TerritoryId) == expansion)
        {
            inHand = pending;
            return true;
        }

        inHand = default;
        return false;
    }

    // A flag posted after the held one is the conductor's latest word, so the held one is stale.
    private void DropHeldFlagBefore(in FlagPost post)
    {
        if (!hasHeldFlag || post.PostedAtUtc < heldFlag.PostedAtUtc)
        {
            return;
        }

        hasHeldFlag = false;
        Diag($"Ride: the flag held back in {TerritoryNames.Of(heldFlag.TerritoryId)} is dropped; a newer flag in {TerritoryNames.Of(post.TerritoryId)} came after it");
    }

    // Runs between legs, once the flag the held one waited on has been followed and fought at.
    private bool ReleaseHeldFlag()
    {
        if (!hasHeldFlag)
        {
            return false;
        }

        hasHeldFlag = false;
        var flag = heldFlag;
        if (!StillOurs(flag) || Inspect(flag) == RideStop.Reject) return false;
        NoteFlagAgainstInstanceRequest(flag, flag);
        pending = flag;
        hasPending = true;
        quietSinceMs = Environment.TickCount64;
        var note = string.Empty;
        if (thanked)
        {
            thanked = false;
            note = "; the thank-you before it was not the end of the train";
        }

        Diag($"Ride: the leg the flag in {TerritoryNames.Of(flag.TerritoryId)} waited on is over; following it now, {(DateTime.UtcNow - flag.PostedAtUtc).TotalSeconds:F0}s after it was posted{note}");
        return true;
    }

    // Pin name and home world. A visiting conductor can be selected explicitly with Name@World.
    private bool FromConductor(string senderName, uint senderWorldId)
        => conductor.IsSet && RideSafety.SameSpeaker(conductor.Name, conductor.WorldId, senderName, senderWorldId);

    private bool TryLatestFromConductor(out FlagPost post)
    {
        for (var index = 0; index < listener.Count; index++)
        {
            var candidate = listener.FromNewest(index);
            if (!FromConductor(candidate.SenderName, candidate.SenderWorldId)
                || candidate.ObservedWorldId != Svc.PlayerState.CurrentWorld.RowId)
            {
                continue;
            }

            post = candidate;
            return true;
        }

        post = default;
        return false;
    }

    // Only the conductor followed can end the train or call an instance.
    private void OnSpoken(SpokenLine line)
    {
        if (CancelToken.IsCancellationRequested || conductorEnded || !Svc.ClientState.IsLoggedIn
            || (announcement is { } listed && listed.World.Id != Svc.PlayerState.CurrentWorld.RowId)) return;
        if (!RefreshConductor().IsSet && announcement is { } plan && Svc.PlayerState.CurrentWorld.RowId == plan.World.Id
            && FlagListener.Listening(line.ChatType) && ConductorEvidence.IsInstruction(line.Text))
        {
            var now = DateTime.UtcNow;
            if (!InPickWindow(plan, now) || !ListeningHere(plan, Svc.ClientState.TerritoryType, now)) return;
            evidence.Hear(line.SenderName, line.SenderWorldId, now, line.Text);
            var sender = new ConductorIdentity(line.SenderName, line.SenderWorldId);
            if (listener.TryLatestBy(sender, out var last) && now - last.PostedAtUtc <= TimeSpan.FromSeconds(25))
                OnPosted(last);
        }
        if (!FromConductor(line.SenderName, line.SenderWorldId))
        {
            return;
        }

        if (EndsTrain(line))
        {
            return;
        }

        var instance = InstanceHints.ParseStandalone(line.Text);
        if (instance > 0 && (!atDetour || hasPending) && (announcement is null || session.ArrivedAtTrain || hasPending))
        {
            QueueInstanceRequest(instance, line);
        }
    }

    // A thank-you before any flag was followed greets the riders rather than dismissing them. A later one starts the
    // countdown to the end; the flags already posted are followed meanwhile, and a new flag cancels it.
    private bool EndsTrain(in SpokenLine line)
    {
        if (!Plugin.Instance.Configuration.EndOnConductorPhrase || TrainEndPhrases.Find(line.Text) is not { } phrase)
        {
            return false;
        }

        if (progress.FlagsFollowed == 0 && session.MarksCredited == 0)
        {
            Diag($"Ride: {Conductor.Describe(conductor)} said \"{line.Text}\" via {line.ChatType}, matching \"{phrase}\", before any flag was followed; not taken as the end of the train");
            return false;
        }

        if (thanked)
        {
            return true;
        }

        thanked = true;
        thankedAtMs = Environment.TickCount64;
        Diag($"Ride: {Conductor.Describe(conductor)} said \"{line.Text}\" via {line.ChatType}, matching \"{phrase}\"; the ride ends once the flags already posted are done, unless a new flag follows within {ThanksGraceMs() / TimeUnits.MillisecondsPerSecond}s");
        return true;
    }

    private bool ThanksEndReached()
        => thanked && Environment.TickCount64 - thankedAtMs >= ThanksGraceMs();

    // With A ranks of the zone still to credit, the thank-you is more likely a greeting on entering it, so the ride
    // waits the whole quiet time for the next flag; with the zone done, half of it is enough.
    private long ThanksGraceMs()
        => ZoneHasUncreditedMarks(Svc.ClientState.TerritoryType) ? QuietEndMs() : Math.Max(MinThanksGraceMs, QuietEndMs() / 2);

    private bool ZoneHasUncreditedMarks(uint territoryId)
    {
        var marks = HuntMarkRegistry.Marks;
        for (var index = 0; index < marks.Length; index++)
        {
            if (marks[index].TerritoryId == territoryId && marks[index].Rank == HuntMarkRank.A && !creditedMarks[index])
            {
                return true;
            }
        }

        return false;
    }

    private void NoteCredited(uint nameId)
    {
        var index = HuntMarkRegistry.IndexOf(nameId);
        if (index != HuntMarkRegistry.NotFound)
        {
            creditedMarks[index] = true;
        }
    }

    private bool InPickWindow(in Announcement plan, DateTime at)
        => at >= plan.EarliestStartAtUtc - PickWindowBeforeStart
        && (!plan.StartIsGuessed || at >= (session.SonarZone == 0 ? startReachedAtUtc : session.SonarListeningSince));

    // A late rider may already have moved manually to another leg of the same train.
    // Match the map where the shout was heard separately from the linked destination.
    private bool ListeningHere(in Announcement plan, uint zone, DateTime at)
    {
        if (zone == 0) return false;
        if (session.SonarZone != 0 && zone == session.SonarZone)
            return at >= session.SonarListeningSince;
        if (session.SonarZone == 0 && (!plan.NamesTerritory || zone == plan.TerritoryId)) return true;
        return !session.JoinedTrain && at >= plan.EarliestStartAtUtc && zone == Svc.ClientState.TerritoryType
            && ExpansionOf(zone) is { } origin && plan.Includes(ExpansionGroups.FromExpansionKind(origin));
    }

    private bool TryPickConductor(in FlagPost post)
    {
        if (announcement is not { } plan || !InRide(post)
            || Inspect(post, out var sighted) is not (RideStop.FollowA or RideStop.AwaitEvidence))
            return false;
        if (!InPickWindow(plan, post.PostedAtUtc)) return false;
        if (ExpansionOf(post.TerritoryId) is not { } expansion || !plan.Includes(ExpansionGroups.FromExpansionKind(expansion)))
            return false;
        if (!ListeningHere(plan, post.ObservedTerritoryId, post.PostedAtUtc)
            && (session.SonarZone != 0 || !evidence.HasStop(post.SenderName, post.SenderWorldId, post.PostedAtUtc)))
            return false;

        var nearest = SpawnDistance.Nearest(post.TerritoryId, HuntMarkRegistry.RankBit(HuntMarkRank.A), post.WorldX, post.WorldZ, out var spawn);
        var stop = new ConductorEvidence.Stop(post.TerritoryId, post.Instance, post.WorldX, post.WorldZ, spawn, post.PostedAtUtc) { Review = post.Review };
        var confirmedA = sighted.Rank == HuntMarkRank.A
            || Plugin.Instance.ARanks.Reports.Near(post.Site, DateTime.UtcNow, trainStop: true) == RankSignal.A;
        var departure = !session.JoinedTrain && ConductorEvidence.CallsNextMark(post.Message)
            && Plugin.Instance.ARanks.TryLatest(plan, DateTime.UtcNow, 0, out var report)
            && report.SupportsDeparture(post.ObservedWorldId, post.ObservedTerritoryId, post.ObservedInstance, post.PostedAtUtc)
            && report.Received > session.LastInstanceCallUtc;
        var reason = evidence.Observe(post.SenderName, post.SenderWorldId, stop, nearest,
            post.Review is { NamedA: > 0 }, post.Message, confirmedA, departure);
        var distance = nearest is { } d ? $"{d:F0} yalms from nearest known A-rank spawn" : "no A-rank spawn coverage";
        RunLog.Debug($"Ride: {post.SenderName}@{post.SenderWorldId} flag in {TerritoryNames.Of(post.TerritoryId)}, {distance}; {reason ?? "waiting for corroboration"}");
        if (reason is null) return false;

        var picked = new ConductorIdentity(post.SenderName, post.SenderWorldId);
        SetConductor(picked, ConductorSource.Picked);
        Diag($"Ride: following {Conductor.Describe(picked)} from {reason}; {distance}");
        Svc.Chat.Print($"{AhtConstants.LogPrefix} Following {Conductor.Describe(picked)} ({reason}).");
        return true;
    }

    private bool TryLatestQualifying(out FlagPost post)
    {
        var limit = TimeSpan.FromSeconds(Math.Max(0, Plugin.Instance.Configuration.LateJoinLimitSeconds));
        var now = DateTime.UtcNow;
        // Replay in arrival order. Once identified, use that sender's most recent flag.
        for (var i = listener.Count - 1; i >= 0; i--)
        {
            var candidate = listener.FromNewest(i);
            if (now - candidate.PostedAtUtc > limit || !TryPickConductor(candidate)) continue;
            return TryLatestFromConductor(out post);
        }
        post = default;
        return false;
    }

    // The zone the ride is heading for: the flag waiting to be followed, else the one being travelled to.
    internal bool TryGetHeadingZone(out uint territoryId)
    {
        territoryId = 0;
        if (IsMarkKnockedOut() || engaging || (!hasPending && !hasLegFlag)) return false;
        var flag = hasPending ? pending : legFlag;
        if (!TransferReady(flag) || !StillOurs(flag) || !RideSafety.CanTravel(Inspect(flag))) return false;
        territoryId = flag.TerritoryId;
        return true;
    }

    // The one time a party member's teleport cannot cross the leg's own.
    internal bool AwaitsTeleport => activeLeg is { AwaitsTeleport: true };

    internal void NoteTeleportOfferAccepted(uint territoryId) => offeredTerritoryId = territoryId;

    // The party picked the landing when its teleport brought the character into the flag's zone before the leg, so the
    // leg does not teleport again within the zone.
    private bool TakeTeleportOffer(in FlagPost flag, string label, string zoneName)
    {
        var broughtIn = offeredTerritoryId == flag.TerritoryId && Svc.ClientState.TerritoryType == flag.TerritoryId;
        offeredTerritoryId = 0;
        if (broughtIn)
        {
            Diag($"{label}: a party member's teleport brought the character into {zoneName}; no teleport within the zone on the way to the flag");
        }

        return broughtIn;
    }

    private bool TryTakePending(out FlagPost flag)
    {
        flag = pending;
        if (!hasPending)
        {
            return false;
        }

        hasPending = false;
        Plugin.Signal(SignalKind.QueueRemoved);
        if (!TransferReady(flag) || !FreshForDeparture(flag) || !StillOurs(flag) || Inspect(flag) == RideStop.Reject
            || CancelToken.IsCancellationRequested)
        {
            Plugin.Signal(SignalKind.Rejected);
            if (!CancelToken.IsCancellationRequested && flag.TerritoryId != Svc.ClientState.TerritoryType)
            {
                var reason = flag.Review is { Withdrawn: true } ? "conductor warning or withdrawal"
                    : flag.Review?.TransferBlock ?? "destination no longer verified";
                Diag($"Ride: staying on this map. Skipped {TerritoryNames.Of(flag.TerritoryId)} link ({reason}).");
            }
            return false;
        }
        lastFlagAtMs = Environment.TickCount64;
        return true;
    }

    private async Task FollowFlag(FlagPost flag)
    {
        var leg = session.BeginTrip(flag.TerritoryId, flag.PostedAtUtc);
        try
        {
            if (Svc.ClientState.IsLoggedIn && !Svc.Condition[ConditionFlag.BetweenAreas] &&
                !Svc.Condition[ConditionFlag.BetweenAreas51] && Svc.Objects.LocalPlayer is { } player)
            {
                var position = player.Position;
                leg.RecordCells(Svc.ClientState.TerritoryType, position.X, position.Z, flag.WorldX, flag.WorldZ);
            }
        }
        catch { /* The journey still runs when a position is unavailable. */ }
        try { await FollowFlagCore(flag); }
        finally { session.CloseTrip(leg); }
    }

    private async Task FollowFlagCore(FlagPost flag)
    {
        NoteFirstFlag(flag);
        var zoneName = TerritoryNames.Of(flag.TerritoryId);
        var label = $"leg#{++legCount}";
        progress.SetFlag(flag);
        progress.SetRidePhase(RidePhase.Travelling);
        Plugin.Signal(SignalKind.TravelRequested);
        Diag($"{label}: following the flag in {zoneName} at ({flag.MapX:F1}, {flag.MapY:F1}){InstanceText(flag)}, world ({flag.WorldX:F1}, {flag.WorldZ:F1}), posted {(DateTime.UtcNow - flag.PostedAtUtc).TotalSeconds:F0}s ago ({ConditionTag()})");

        lastLocalMark = default;
        lastLocalSeen = default;
        var leg = new RideLeg(flag, label, TakeTeleportOffer(flag, label, zoneName), teleportAfterReturn)
        {
            CheckRank = () => !hasPending && !conductorEnded && !IsMarkKnockedOut()
                && TransferReady(flag) && StillOurs(flag) ? Inspect(flag) : RideStop.Reject,
        };
        teleportAfterReturn = false;
        var completed = false;
        legFlag = flag;
        hasLegFlag = true;
        activeLeg = leg;
        travelling = true;
        try
        {
            Status = $"Moving off to the flag in {zoneName}";
            var elapsed = Math.Max(0L, (long)(DateTime.UtcNow - flag.PostedAtUtc).TotalMilliseconds);
            if (await HumanDelay(HumanAction.MoveOff, label, interrupted, elapsedMs: elapsed))
            {
                var budgetMs = LegBudgetMs + RideLeg.TeleportWaitAllowanceMs(flag);
                await RunWithStatusFrom(leg, async () => completed = await RunCancellable(leg, budgetMs, label, interrupted));
            }
        }
        finally
        {
            travelling = false;
            hasLegFlag = false;
            activeLeg = null;
            // An offer taken during the leg brought it in already; it must not spare the next leg its shortcut.
            offeredTerritoryId = 0;
        }

        if (CancelToken.IsCancellationRequested)
        {
            return;
        }

        if (IsMarkKnockedOut())
        {
            StopLeftoverLifestream();
            await RecoverAtFlag(flag);
            BeginWaiting();
            return;
        }

        if (!hasPending && !conductorEnded && (legVetoed || !StillOurs(flag) || Inspect(flag) != RideStop.FollowA))
        {
            StopLeftoverLifestream();
            if (StillOurs(flag) && Inspect(flag) == RideStop.CrystalOnly)
                HoldForTrain(flag, label);
            if (!CancelToken.IsCancellationRequested) session.LastSettledFlagAtUtc = flag.PostedAtUtc;
            BeginWaiting();
            return;
        }

        if (!completed && (hasPending || conductorEnded))
        {
            var stopped = StopLeftoverLifestream() ? " and Lifestream stopped" : string.Empty;
            Diag(conductorEnded
                ? $"{label}: the conductor ended the train; the leg to {zoneName} is dropped{stopped}"
                : $"{label}: a newer flag or instance call arrived; the leg to {zoneName} is dropped{stopped}");
            return;
        }

        if (!ReachedFlag(leg, completed, label, zoneName))
        {
            if (session.Journey is {} route && !CancelToken.IsCancellationRequested &&
                (!completed || leg.Outcome != RideLegOutcome.Cancelled))
            {
                route.Missed=true;
                route.Evidence=leg.Outcome switch
                {
                    RideLegOutcome.ZoneUnreached => "Transfer incomplete",
                    RideLegOutcome.InstanceUnreached => "Incorrect instance",
                    RideLegOutcome.FlagUnreached => "Navigation incomplete",
                    RideLegOutcome.Faulted => "Route error",
                    _ => "Travel timeout"
                };
            }
            Plugin.Signal(SignalKind.TravelFailed);
            DropInstanceRequestAfterLeg(leg, flag);
            session.LastSettledFlagAtUtc = flag.PostedAtUtc;
            BeginWaiting();
            return;
        }

        arrivedFlag = flag;
        hasArrivedFlag = true;
        CountFlag(flag);
        session.Journey?.Arrive(DateTime.UtcNow,null);
        progress.SetRidePhase(RidePhase.AtFlag);
        Plugin.Signal(SignalKind.Arrived);
        Status = $"At the flag in {zoneName}";
        Diag($"{label}: at the flag in {zoneName}, {progress.FlagsFollowed} flag(s) followed so far ({ConditionTag()})");
        await EngageAtFlag(flag, label, zoneName);
        progress.ClearMark();
        if (!CancelToken.IsCancellationRequested && !(hasPending
            && RideSafety.IsInstanceCorrection(flag.Review, flag.Instance, pending.Review, pending.Instance)))
        {
            session.LastSettledFlagAtUtc = flag.PostedAtUtc;
        }

        BeginWaiting();
    }

    private bool ReachedFlag(RideLeg leg, bool completed, string label, string zoneName)
    {
        if (leg.Fault is { } fault)
        {
            RunLog.Warning(fault, $"{label}: the leg to the flag in {zoneName} ended with an unexpected error");
            Svc.Chat.PrintError($"{AhtConstants.LogPrefix} The way to the flag in {zoneName} hit an error; waiting for the next flag. The log has the details.");
            return false;
        }

        if (!completed)
        {
            Warn($"{label}: gave up on the way to the flag in {zoneName} after {LegBudgetMs / TimeUnits.MillisecondsPerMinute} minutes");
            Svc.Chat.PrintError($"{AhtConstants.LogPrefix} Could not reach the flag in {zoneName} in time; waiting for the next flag.");
            return false;
        }

        if (leg.Outcome == RideLegOutcome.Arrived)
        {
            return true;
        }

        Warn($"{label}: could not reach the flag in {zoneName} ({leg.Outcome})");
        Svc.Chat.PrintError($"{AhtConstants.LogPrefix} Could not reach the flag in {zoneName}; waiting for the next flag. The log has the details.");
        return false;
    }

    // The mark is fought to its end even when a newer flag arrives meanwhile; that flag is taken afterwards.
    private async Task EngageAtFlag(FlagPost flag, string label, string zoneName)
    {
        var arrivedAtMs = Environment.TickCount64;
        var territoryId = Svc.ClientState.TerritoryType;
        if (await WaitForPulledMark(flag, territoryId, label, zoneName) is not { } mark)
        {
            return;
        }

        var name = HuntMarkRegistry.NameOf(mark.NameId);
        await HoldWhileTyping($"the fight with {name}");
        if (CancelToken.IsCancellationRequested || hasPending || conductorEnded || !StillOurs(flag)) return;
        var readyAt = Environment.TickCount64;
        if (Svc.Condition[ConditionFlag.Mounted] && mark.Sighting.DistanceToHitbox <= 20
            && TrainTargetAllowed(mark.Sighting, mark.NameId, territoryId))
        {
            await LandBesideTrainMark(mark.Sighting, directOnly: false, label);
            if (IsMarkKnockedOut() && !await RecoverAtFlag(flag)) return;
            if (hasPending || conductorEnded || !StillOurs(flag)) return;
        }
        if (CancelToken.IsCancellationRequested || !await HumanDelayBeforeEngaging(mark, label, name, readyAt))
        {
            return;
        }

        if (IsMarkKnockedOut() && !await RecoverAtFlag(flag)) return;
        if (CancelToken.IsCancellationRequested || hasPending || conductorEnded
            || !TrainTargetAllowed(mark.Sighting, mark.NameId, territoryId)) return;
        progress.SetRidePhase(RidePhase.Engaging);
        Plugin.Signal(SignalKind.CombatStarted);
        Diag($"{label}: engaging {name} (rank {mark.Rank}, {PullText(mark)}) {mark.Sighting.DistanceToHitbox:F0}m away, {SecondsSince(arrivedAtMs)}s after arriving");
        session.Watched = mark.Sighting.GameObjectId;
        var outcome = await FightSightedMark(mark, territoryId);
        if (session.Journey is {} route)
        {
            route.Credited = outcome == MarkOutcome.Killed;
            route.Missed = outcome is MarkOutcome.KillsNotCounted or MarkOutcome.Died or MarkOutcome.Unreachable or MarkOutcome.CombatUnavailable;
            route.Evidence = outcome switch
            {
                MarkOutcome.Died => "Character death",
                MarkOutcome.CombatUnavailable => "Dependency unavailable",
                MarkOutcome.Unreachable => "Navigation failure",
                MarkOutcome.KillsNotCounted => route.Tagged ? "Credit not counted" : "No observed tag",
                _ => ""
            };
        }
        Plugin.Signal(SignalKind.CombatEnded);
        var seconds = SecondsSince(arrivedAtMs);
        if (outcome != MarkOutcome.Killed)
        {
            Plugin.Signal(SignalKind.TagFailed);
            Warn($"{label}: {name} missed ({outcome}) after {seconds}s at the flag in {zoneName}");
            return;
        }

        session.CreditMark();
        NoteCredited(mark.NameId);
        if (mark.Rank == HuntMarkRank.A)
        {
            session.CreditRankA();
            Plugin.Signal(SignalKind.ConfirmedA);
            session.NoteZoneInstances(territoryId, InstancesHere());
        }

        PublishCredits();
        Diag($"{label}: {name} credited {seconds}s after arriving at the flag; {session.MarksCredited} credited so far");
    }

    // A mark already under half health goes down in seconds, so it is joined at once.
    private async Task<bool> HumanDelayBeforeEngaging(ZoneMarkSighting mark, string label, string name, long readyAt)
    {
        if (MarkFinder.TryReadHealth(mark.Sighting, out var fraction) && fraction < EngageAtOnceBelowHealth)
        {
            RunLog.Debug($"{label}: {name} is at {fraction:P0} health; engaging without a pause");
            return true;
        }

        return await HumanDelay(HumanAction.Engage, label, elapsedMs: Environment.TickCount64 - readyAt);
    }

    // The timeout skips a mark. It can never authorize a pull.
    private async Task<ZoneMarkSighting?> WaitForPulledMark(FlagPost flag, uint territoryId, string label, string zoneName)
    {
        var configuration = Plugin.Instance.Configuration;
        var budgetMs = Math.Max(0, configuration.PullWaitSeconds) * (long)TimeUnits.MillisecondsPerSecond;
        var waitStartedAtMs = Environment.TickCount64;
        var deadline = waitStartedAtMs + budgetMs;
        var waitingStatus = $"Waiting for the mark at the flag in {zoneName}";
        var pullStatus = waitingStatus;
        var sightedNameId = 0u;
        ulong triedLanding = 0;
        var instanceCallDeferred = false;
        progress.SetRidePhase(RidePhase.WaitingForMark);
        Status = waitingStatus;
        while (!CancelToken.IsCancellationRequested)
        {
            if (IsMarkKnockedOut())
            {
                if (!await RecoverAtFlag(flag)) return null;
                progress.SetRidePhase(RidePhase.WaitingForMark);
                continue;
            }

            if (hasPending)
            {
                Diag($"{label}: a newer flag arrived while waiting at the flag in {zoneName}; the train has moved on");
                return null;
            }

            if (conductorEnded)
            {
                Diag($"{label}: the conductor ended the train while waiting at the flag in {zoneName}");
                return null;
            }

            if (!StillOurs(flag) || Svc.ClientState.TerritoryType != flag.TerritoryId) return null;
            var verdict = Inspect(flag, out var mark);
            if (verdict != RideStop.FollowA)
            {
                if (verdict == RideStop.CrystalOnly) HoldForTrain(flag, label);
                return null;
            }

            if (mark.Rank == HuntMarkRank.A)
            {
                lastLocalMark = mark;
                lastLocalSeen = DateTime.UtcNow;
                if (mark.NameId != sightedNameId)
                {
                    sightedNameId = mark.NameId;
                    pullStatus = NoteSightedMark(mark, territoryId, label);
                }

                if (TrainTargetAllowed(mark.Sighting, mark.NameId, territoryId))
                {
                    return mark;
                }

                // Watch the same local A while landing. Never wait for a health
                // threshold just to dismount, or interpret landing as combat permission.
                if (Svc.Condition[ConditionFlag.Mounted] && !TypingHoldsMovement()
                    && mark.Sighting.GameObjectId != triedLanding && mark.Sighting.DistanceToHitbox <= 20)
                {
                    triedLanding = mark.Sighting.GameObjectId;
                    await LandBesideTrainMark(mark.Sighting, directOnly: true, label);
                    continue;
                }

                Status = pullStatus;
            }
            else if (sightedNameId != 0)
            {
                Diag($"{label}: {HuntMarkRegistry.NameOf(sightedNameId)} left view before it was pulled");
                sightedNameId = 0;
                progress.ClearMark();
                Status = waitingStatus;
            }

            if (hasHeldFlag && sightedNameId == 0 && Environment.TickCount64 - waitStartedAtMs >= HeldFlagMarkAbsentMs)
            {
                Diag($"{label}: no mark in view at the flag in {zoneName} after {HeldFlagMarkAbsentMs / TimeUnits.MillisecondsPerSecond}s, and the conductor has flagged {TerritoryNames.Of(heldFlag.TerritoryId)} since; taking the mark here as down and moving on");
                return null;
            }

            if (InstanceInterruptNeeded())
            {
                if (sightedNameId == 0)
                {
                    if (RefollowForInstance(flag, label, zoneName))
                    {
                        return null;
                    }
                }
                else if (!instanceCallDeferred)
                {
                    instanceCallDeferred = true;
                    Diag($"{label}: the conductor called instance {instanceRequest.Instance}, but {HuntMarkRegistry.NameOf(sightedNameId)} is in view here; the switch waits until it is fought");
                }
            }

            if (Environment.TickCount64 >= deadline)
            {
                Plugin.Signal(SignalKind.TimedOut);
                Warn($"{label}: no pulled mark within {budgetMs / TimeUnits.MillisecondsPerSecond}s at the flag in {zoneName}; waiting for the next flag");
                return null;
            }

            await NextFrame(TrainNavigation.Instance.Provider.Optimization is { Enabled: true, AdaptiveUpdates: true } ? 3 : MarkPollFrames);
        }

        return null;
    }

    private static bool TrySightZoneMark(uint territoryId, Vector3 flagPosition, out ZoneMarkSighting mark)
    {
        if (Svc.Objects.LocalPlayer is not { } player)
        {
            mark = default;
            return false;
        }

        return MarkFinder.TryFindNearestZoneMark(territoryId, flagPosition, FlagMarkRadiusMeters, player.Position, out mark);
    }

    private string NoteSightedMark(in ZoneMarkSighting mark, uint territoryId, string label)
    {
        var name = HuntMarkRegistry.NameOf(mark.NameId);
        var position = mark.Sighting.Position;
        if (session.Journey is {} leg && MarkFinder.TryReadHealth(mark.Sighting, out var hp))
            leg.Arrive(DateTime.UtcNow, 100d * hp);
        progress.SetMark(TrainMark.Flagged(mark.NameId, territoryId, position.X, position.Z));
        Diag($"{label}: {name} (rank {mark.Rank}) in view {mark.Sighting.DistanceToHitbox:F0}m away, {PullText(mark)}");
        return $"Waiting for {name} to reach 95% HP";
    }

    // The mark's health is sampled for the windows while the hunt engine fights it.
    private async Task<MarkOutcome> FightSightedMark(ZoneMarkSighting mark, uint territoryId)
    {
        engagedMark = mark.Sighting;
        nextHealthSampleAtMs = 0;
        engaging = true;
        Svc.Framework.Update += sampleMarkHealth;
        try
        {
            return await HuntSightedMark(mark.NameId, territoryId, mark.Sighting);
        }
        finally
        {
            Svc.Framework.Update -= sampleMarkHealth;
            engaging = false;
            progress.SetMarkHealth(RideProgress.UnknownHealth);
        }
    }

    private void SampleMarkHealth(IFramework _)
    {
        var now = Environment.TickCount64;
        if (now < nextHealthSampleAtMs)
        {
            return;
        }

        nextHealthSampleAtMs = now + MarkHealthSampleMs;
        progress.SetMarkHealth(MarkFinder.TryReadHealth(engagedMark, out var fraction) ? fraction : RideProgress.UnknownHealth);
    }

    private void PublishCredits() => progress.SetCredits(session.MarksCredited, TrainCompletion.Target(
        session.ExpectedMarkCount ?? 0, session.CombinedTrain, session.Expansion, session.ExtraZoneInstances));

    // A zone split into instances has at least two even before Lifestream has learned how many, which it does only once
    // its instance menu was opened there; the instance the character stands in is a floor as well.
    private static int InstancesHere()
    {
        var lifestream = LifestreamIPC.Instance;
        var current = lifestream.CurrentInstance();
        return current > 0 ? Math.Max(Math.Max(MinimumZoneInstances, current), lifestream.NumberOfInstances()) : 1;
    }

    private bool AllExpectedMarksCredited(out ExpansionKind expansion)
    {
        expansion = default;
        if (!Plugin.Instance.Configuration.EndWhenAllCredited || session.Expansion is not { } known)
        {
            return false;
        }

        expansion = known;
        var expected = TrainCompletion.Target(session.ExpectedMarkCount ?? 0, session.CombinedTrain, known, session.ExtraZoneInstances);
        // An S detour cannot contribute to either mark count.
        return expected > 0 && session.RankACredited >= expected;
    }

    private void EndOnAllCredited(ExpansionKind expansion)
    {
        var expected = TrainCompletion.Target(session.ExpectedMarkCount ?? 0, session.CombinedTrain, expansion, session.ExtraZoneInstances);
        session.CompletedByStopCondition = true;
        session.Outcome = RideOutcome.AllCredited;
        Status = "Ride ended";
        Diag($"Ride: all {expected} A ranks of {expansion.ShortName()} credited, {session.ExtraZoneInstances} extra zone instance(s) counted in ({session.MarksCredited} marks in all) after {progress.FlagsFollowed} flag(s); the ride ends");
        Svc.Chat.Print($"{AhtConstants.LogPrefix} All {expected} A ranks of {expansion.ShortName()} are credited; the ride ends.");
    }

    private void CountFlag(in FlagPost flag)
    {
        // A call correcting the instance of a stop can lead to two landings for one link.
        if (flag.Review is null || ReferenceEquals(session.LastCountedReview, flag.Review)) return;
        session.LastCountedReview = flag.Review;
        progress.CountFlag();
        session.FlagsFollowed = progress.FlagsFollowed;
    }

    private void BeginWaiting()
    {
        quietSinceMs = Environment.TickCount64;
        progress.SetRidePhase(RidePhase.WaitingForFlag);
        ShowWaiting();
        if (progress.FlagsFollowed > 0 && startClockMs > quietSinceMs)
        {
            Diag($"Ride: waiting before the train's expected start, {(startClockMs - quietSinceMs) / TimeUnits.MillisecondsPerSecond}s away; the quiet time counts from it, not from now");
        }
    }

    private void ShowWaiting()
        => Status = atDetour ? holdStatus
            : !session.JoinedTrain && session.SonarZone != 0 ? $"Listening for a conductor link in {StartZoneName()}"
            : conductor.IsSet ? $"Waiting for a flag from {Conductor.Describe(conductor)}"
            : $"Listening for conductor calls and A-rank flags in {StartZoneName()}";

    // Repair and food run only in a lull: the ride waits for a flag, and none has come or been taken for the quiet
    // time. The countdown before the first flag is such a lull too; the upkeep never travels, so the character stays at
    // the start. A flag that arrives meanwhile stops it between steps.
    private async Task UpkeepWhenQuiet()
    {
        var now = Environment.TickCount64;
        if (now < nextUpkeepCheckAtMs || now - quietSinceMs < UpkeepQuietMs() || TypingHoldsMovement())
        {
            return;
        }

        nextUpkeepCheckAtMs = now + UpkeepCheckIntervalMs;
        if (!UpkeepDue(travelAllowed: false))
        {
            return;
        }

        Diag($"Ride: no new flag for {(now - quietSinceMs) / TimeUnits.MillisecondsPerSecond}s; running the upkeep while waiting ({ConditionTag()})");
        await RunUpkeep(travelAllowed: false, interrupted);
        if (hasPending)
        {
            Diag("Ride: a flag arrived during the upkeep; the rest of it waits for the next lull");
        }

        ShowWaiting();
    }

    private static long UpkeepQuietMs()
        => Math.Max(Configuration.UpkeepQuietSecondsMin, Plugin.Instance.Configuration.UpkeepQuietSeconds) * (long)TimeUnits.MillisecondsPerSecond;

    private static bool TypingHoldsMovement()
        => Plugin.Instance.Configuration.PauseWhileTyping && TextInputFocus.Active();

    // No new move starts while the player types. The flag listener keeps hearing flags, and the newest is taken after.
    private async Task HoldWhileTyping(string what)
    {
        if (!TypingHoldsMovement())
        {
            return;
        }

        var previous = Status;
        Status = "Holding while you type";
        Diag($"Ride: a text input has focus; {what} waits until it is closed");
        while (!CancelToken.IsCancellationRequested && TypingHoldsMovement())
        {
            await NextFrame(TypingPollFrames);
        }

        Diag($"Ride: the text input closed; {what} goes ahead");
        Status = previous;
    }

    // Counted from the last flag taken or the expected start, whichever is later, so a flag taken but not reached before
    // the start does not run the limit out early.
    private bool IdleLimitReached()
        => (!session.AutomaticTrain || session.JoinedTrain) && progress.FlagsFollowed == 0
        && Environment.TickCount64 - Math.Max(lastFlagAtMs, startClockMs) >= IdleLimitMs();

    private static long IdleLimitMs()
        => Math.Max(1, Plugin.Instance.Configuration.IdleLimitMinutes) * (long)TimeUnits.MillisecondsPerMinute;

    // The loop asks only between legs, so no fight is in progress, and the quiet counts from the last new flag, from
    // the end of the last leg or from the announced start, whichever came latest: a flag followed before the start
    // only showed the way. It starts once a flag was reached, so a train that fizzles before its first credit still ends.
    private bool QuietEndReached()
        => (session.MarksCredited > 0 || progress.FlagsFollowed > 0) && Environment.TickCount64 - Math.Max(quietSinceMs, startClockMs) >= QuietEndMs();

    private static long QuietEndMs()
        => Math.Max(QuietEndMinutesMin, Plugin.Instance.Configuration.QuietEndMinutes) * (long)TimeUnits.MillisecondsPerMinute;

    private void EndOnSilence(long limitMs)
    {
        var minutes = limitMs / TimeUnits.MillisecondsPerMinute;
        var silence = conductor.IsSet ? $"no flag from {Conductor.Describe(conductor)}" : $"no flag in {StartZoneName()}";
        session.CompletedByStopCondition = true;
        session.Outcome = RideOutcome.ConductorQuiet;
        Status = "Ride ended";
        Diag($"Ride: {silence} for {minutes} minutes after {progress.FlagsFollowed} flag(s); the ride ends");
        Svc.Chat.Print($"{AhtConstants.LogPrefix} {char.ToUpperInvariant(silence[0])}{silence[1..]} for {minutes} minutes; the ride ends.");
    }

    private void EndOnConductorPhrase()
    {
        session.CompletedByStopCondition = true;
        session.Outcome = session.MarksCredited > 0 ? RideOutcome.AllCredited : RideOutcome.ConductorQuiet;
        Status = "Ride ended";
        Diag($"Ride: the conductor ended the train after {progress.FlagsFollowed} flag(s) and {session.MarksCredited} mark(s) credited; the ride ends ({session.Outcome})");
        Svc.Chat.Print($"{AhtConstants.LogPrefix} The conductor ended the train; the ride ends.");
    }

    // The world is known from the announcement on an announced ride, and the expansion from the first flag's zone
    // unless the announcement's group already named it.
    private void NoteFirstFlag(in FlagPost flag)
    {
        if (session.WorldName.Length > 0 && session.Expansion is not null)
        {
            return;
        }

        if (session.WorldName.Length == 0 && Worlds.TryCurrent(out var world))
        {
            session.WorldName = world.Name;
            session.DataCenterName = world.DataCenterName;
        }

        session.Expansion ??= ExpansionOf(flag.TerritoryId);
        PublishCredits();
        Diag($"Ride: on {session.WorldName} ({session.DataCenterName}), {session.Expansion?.ShortName() ?? "unknown expansion"}, {ExpectedMarks.For(session.Expansion)} mark(s) expected");
    }

    private string StartZoneName()
        => session.SonarZone != 0 ? TerritoryNames.Of(session.SonarZone)
            : announcement is { NamesTerritory: true } plan ? TerritoryNames.Of(plan.TerritoryId) : UnknownStartZone;

    private static string PullText(in ZoneMarkSighting mark) => mark.Pulled ? "already pulled" : "not pulled yet";

    private static string InstanceText(in FlagPost flag)
        => flag.NamesInstance ? $" instance {flag.Instance}{(flag.InstanceFromLink ? " from the map link" : string.Empty)}" : string.Empty;
}
