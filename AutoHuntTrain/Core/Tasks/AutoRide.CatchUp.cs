using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Stats;
using AutoHuntTrain.Core.Train;
using AutoHuntTrain.Core.Travel;
using Dalamud.Game.ClientState.Conditions;
using ECommons.DalamudServices;
using System.Numerics;
using System.Threading.Tasks;

namespace AutoHuntTrain.Core.Tasks;

internal sealed partial class AutoRide
{
    private const string CatchUpLabel = "train-catch-up";
    private long nextSearchPoll;

    // A manual selection stays pinned. A new announcement can replace an automatic search only
    // between journeys, before the first accepted conductor stop, and never during a detour or fight.
    private bool EndSearchIfDue(Announcement plan, bool recheckFeed = false)
    {
        if (CancelToken.IsCancellationRequested || session.CompletedByStopCondition) return true;
        if (session.JoinedTrain || followingFlag || atDetour || conductorEnded) return false;
        var now = DateTime.UtcNow;
        var controller = Plugin.Instance.Controller;
        if (plan.PastTrainListingAt(now))
        {
            session.SearchExpired = true;
            Diag($"Ride: the listing on {plan.World.Name} expired before a conductor link was received.");
        }
        else if (session.AutomaticTrain && !hasPending && !hasHeldFlag
            && (recheckFeed || controller.QueuedTrain.HasValue)
            && !Svc.Condition[ConditionFlag.InCombat] && !listener.HasPendingReview(conductor)
            && controller.ReadyNextTrain(now) is { } next
            && next.Order.CanReplace(plan.Order, session.AutomaticTrain, session.JoinedTrain, hasPending || hasHeldFlag))
        {
            session.Superseded = true;
            Diag($"Ride: replacing the search on {plan.World.Name} with the newer train on {next.World.Name}.");
        }
        else return false;

        session.Outcome = RideOutcome.Abandoned;
        session.CompletedByStopCondition = true;
        return true;
    }

    private bool CanUseSonar(in Announcement plan)
        => !CancelToken.IsCancellationRequested && !session.JoinedTrain && !session.CompletedByStopCondition
        && !conductorEnded && !hasPending && !hasHeldFlag && !followingFlag && !atDetour
        && (!InstanceRequestLive() || instanceRequestHandled)
        && Svc.PlayerState.CurrentWorld.RowId == plan.World.Id && !RideRules.TravelBlocked()
        && !listener.HasPendingReview(conductor);

    // A completed instance call supersedes earlier kills, but must not mask the next map
    // for the full lifetime of an instance hint.
    private bool LatestSearchKill(Announcement plan, out TrainKill kill)
        => Plugin.Instance.ARanks.TryLatest(plan, DateTime.UtcNow, session.LastSonarKill, out kill)
            && kill.Received > session.LastInstanceCallUtc;

    private bool SearchPollDue(long now)
    {
        if (now < nextSearchPoll) return false;
        nextSearchPoll = now + 500;
        return true;
    }

    private async Task<bool> ReachListeningMap(Announcement plan)
    {
        // Re-evaluate interrupted travel on the destination world. The next pass either
        // takes the new report, follows the incoming flag, or retries the announced start.
        while (!hasPending && !conductorEnded && !session.JoinedTrain)
        {
            TakeGivenStart();
            plan = announcement ?? plan;
            if (EndSearchIfDue(plan) || Svc.PlayerState.CurrentWorld.RowId != plan.World.Id) return false;
            // Give a late Ride one bounded guest lookup before committing to the
            // advertised start. The framework and conductor listener keep running.
            if (CanUseSonar(plan) && Plugin.Instance.ARanks.PollFaloop(plan, DateTime.UtcNow, CancelToken))
            {
                Status = "Checking recent A-rank reports";
                await NextFrame(WaitPollFrames);
                continue;
            }
            if (LatestSearchKill(plan, out _))
            {
                if (await TryCatchUpFromSonar(plan)) break;
            }
            else if (StartStillCurrent(plan))
            {
                if (!plan.NamesAetheryte && !plan.NamesTerritory) break;
                var from = Svc.ClientState.TerritoryType;
                var reached = plan.NamesAetheryte
                    ? await TravelToPlannedAetheryte(plan.AetheryteId, JourneyLabel, anywhereInZone: true,
                        mayDepart: () => StartStillCurrent(plan))
                    : await TravelToStartZone(plan);
                if (StartStillCurrent(plan))
                {
                    if (reached && (!plan.NamesInstance || await SwitchToInstance(plan.Instance, JourneyLabel,
                            () => StartStillCurrent(plan))))
                    {
                        if (from != Svc.ClientState.TerritoryType || plan.NamesInstance)
                            await MountOnArrival(Svc.ClientState.TerritoryType, plan.World.Id, () => !StartStillCurrent(plan));
                        break;
                    }
                    if (StartStillCurrent(plan))
                    {
                        EndOnJourney(plan, ExpansionGroups.Name(plan.Group), reached ? JourneyOutcome.InstanceUnreached : JourneyOutcome.AetheryteUnreached);
                        return false;
                    }
                }
            }

            if (CancelToken.IsCancellationRequested || session.CompletedByStopCondition) return false;
            await NextFrame(WaitPollFrames);
        }
        return !EndSearchIfDue(plan, recheckFeed: true);
    }

    // An announcement is a fallback destination. A kill can arrive while dismounting,
    // waiting for chat or preparing a second teleport attempt.
    private bool StartStillCurrent(Announcement plan)
        => !EndSearchIfDue(plan, recheckFeed: true) && !hasPending && !conductorEnded
        && !listener.HasPendingReview(conductor) && !RideRules.TravelBlocked() && !LifestreamIPC.Instance.IsBusy()
        && Svc.PlayerState.CurrentWorld.RowId == plan.World.Id && !LatestSearchKill(plan, out _);

    // Read the latest matching death again just before travelling. Changes while in transit
    // are picked up on the next pass. Only a conductor link can create a ride leg.
    private async Task<bool> TryCatchUpFromSonar(Announcement plan)
    {
        var sonar = Plugin.Instance.ARanks;
        if (!CanUseSonar(plan)) return false;
        sonar.PollFaloop(plan, DateTime.UtcNow, CancelToken);
        if (!LatestSearchKill(plan, out var kill) || LifestreamIPC.Instance.IsBusy())
            return false;

        await HoldWhileTyping("train catch-up");
        if (!CanUseSonar(plan) || !await HumanDelayBeforeTeleport(kill.Zone, CatchUpLabel)) return false;
        TakeGivenStart();
        plan = announcement ?? plan;
        if (!CanUseSonar(plan) || EndSearchIfDue(plan, recheckFeed: true)
            || !LatestSearchKill(plan, out kill) || LifestreamIPC.Instance.IsBusy()) return false;

        var zone = TerritoryNames.Of(kill.Zone);
        var here = Svc.ClientState.TerritoryType;
        var lifestream = LifestreamIPC.Instance;
        var travel = kill.NeedsTravel(here, here == kill.Zone ? lifestream.CurrentInstance() : 0);
        Diag($"Ride: latest {kill.Source} A-rank report on {plan.World.Name} in {zone} at {kill.Received:HH:mm:ss} UTC.");
        var reached = here == kill.Zone;
        var listeningSince = DateTime.UtcNow;
        if (travel)
        {
            // Recheck both the map and the instance after preparation, including the wait at the crystal.
            bool StillCurrent() => CanUseSonar(plan) && !EndSearchIfDue(plan, recheckFeed: true)
                && LatestSearchKill(plan, out var latest) && latest.Sequence == kill.Sequence;
            progress.SetRidePhase(RidePhase.CatchingUp);
            progress.SetCatchUp(kill.Zone, 0, 0, listening: false);
            if (!reached)
            {
                Status = $"{kill.Source} · travelling to {zone}";
                reached = await TeleportToTerritory(kill.Zone, Vector3.Zero, CatchUpLabel, ZoneTeleportWatchdogMs,
                    attempts: 2, mayDepart: StillCurrent);
            }
            if (reached && Svc.ClientState.TerritoryType == kill.Zone && kill.Instance > 0
                && CanUseSonar(plan) && !EndSearchIfDue(plan, recheckFeed: true)
                && !sonar.TryLatest(plan, DateTime.UtcNow, kill.Sequence, out _)
                && lifestream.CurrentInstance() > 0 && lifestream.CurrentInstance() != kill.Instance)
            {
                if (!await SwitchToInstance(kill.Instance, CatchUpLabel, StillCurrent) && StillCurrent())
                    Warn($"Ride: could not switch to instance {kill.Instance} in {zone}. Listening in the current instance.");
            }
            progress.SetCatchUp(0, 0, 0, listening: false);
        }

        if (CancelToken.IsCancellationRequested || session.CompletedByStopCondition) return false;
        reached |= Svc.ClientState.TerritoryType == kill.Zone;
        if (sonar.TryLatest(plan, DateTime.UtcNow, kill.Sequence, out _) || (!reached && !CanUseSonar(plan)))
        {
            if (session.ArrivedAtTrain) BeginWaiting();
            return false;
        }
        // A failed or unattuned destination must not cause a retry every frame.
        session.LastSonarKill = kill.Sequence;
        if (!reached || Svc.ClientState.TerritoryType != kill.Zone || Svc.PlayerState.CurrentWorld.RowId != plan.World.Id)
        {
            Warn($"Ride: could not reach the {kill.Source} report in {zone}. Waiting for another report or conductor link.");
            if (session.ArrivedAtTrain) BeginWaiting();
            else progress.SetRidePhase(RidePhase.Journey);
            return false;
        }

        if (travel)
            await MountOnArrival(kill.Zone, plan.World.Id, () => !CanUseSonar(plan));
        // Use the start of the journey so a reviewed link received on landing is eligible.
        // TryPickConductor also checks the actual map on which the call was received.
        if (session.SonarZone != kill.Zone || travel) session.SonarListeningSince = listeningSince;
        session.SonarZone = kill.Zone;
        progress.SetStartTerritory(kill.Zone);
        lastFlagAtMs = Environment.TickCount64;
        Diag($"Ride: listening for a verified conductor flag in {zone} on {plan.World.Name}.");
        return true;
    }
}
