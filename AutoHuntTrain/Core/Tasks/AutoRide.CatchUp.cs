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
    private const string CatchUpLabel = "sonar-catch-up";
    private long nextSearchPoll;

    // A manual selection stays pinned. A new announcement can replace an automatic search only
    // between journeys, before the first accepted conductor stop, and never during a detour or fight.
    private bool EndSearchIfDue(Announcement plan, bool recheckFeed = false)
    {
        if (session.JoinedTrain || hasPending || hasHeldFlag || followingFlag || atDetour) return false;
        var now = DateTime.UtcNow;
        var controller = Plugin.Instance.Controller;
        if (session.AutomaticTrain && (recheckFeed || controller.QueuedTrain.HasValue)
            && !Svc.Condition[ConditionFlag.InCombat] && !listener.HasPendingReview(conductor)
            && controller.ReadyNextTrain(now) is { } next
            && next.Order.CanReplace(plan.Order, session.AutomaticTrain, session.JoinedTrain, hasPending || hasHeldFlag))
        {
            session.Superseded = true;
            Diag($"Ride: replacing the search on {plan.World.Name} with the newer train on {next.World.Name}.");
        }
        else if (plan.PastTrainListingAt(now))
        {
            session.SearchExpired = true;
            Diag($"Ride: the listing on {plan.World.Name} expired before a conductor link was received.");
        }
        else return false;

        session.Outcome = RideOutcome.Abandoned;
        session.CompletedByStopCondition = true;
        return true;
    }

    private bool CanUseSonar(in Announcement plan)
        => !CancelToken.IsCancellationRequested && !session.JoinedTrain && !session.CompletedByStopCondition
        && !conductorEnded && !hasPending && !hasHeldFlag && !hasInstanceRequest && !followingFlag && !atDetour
        && Svc.ClientState.IsLoggedIn && Svc.PlayerState.CurrentWorld.RowId == plan.World.Id
        && !Svc.Condition[ConditionFlag.InCombat] && !Svc.Condition[ConditionFlag.BetweenAreas]
        && !Svc.Condition[ConditionFlag.BetweenAreas51] && !listener.HasPendingReview(conductor);

    // Read the latest matching death again just before travelling. Changes while in transit
    // are picked up on the next pass. Only a conductor link can create a ride leg.
    private async Task<bool> TryCatchUpFromSonar(Announcement plan)
    {
        var sonar = Plugin.Instance.ARanks;
        if (!CanUseSonar(plan) || !sonar.TryLatest(plan, DateTime.UtcNow, session.LastSonarKill, out var kill))
            return false;

        await HoldWhileTyping("Sonar catch-up");
        if (!CanUseSonar(plan) || !await HumanDelayBeforeTeleport(kill.Zone, CatchUpLabel)) return false;
        TakeGivenStart();
        plan = announcement ?? plan;
        if (!CanUseSonar(plan) || EndSearchIfDue(plan, recheckFeed: true)
            || !sonar.TryLatest(plan, DateTime.UtcNow, session.LastSonarKill, out kill)) return false;

        var zone = TerritoryNames.Of(kill.Zone);
        var here = Svc.ClientState.TerritoryType;
        var lifestream = LifestreamIPC.Instance;
        var travel = kill.NeedsTravel(here, here == kill.Zone ? lifestream.CurrentInstance() : 0);
        Diag($"Ride: latest Sonar A-rank death on {plan.World.Name} in {zone}, received {kill.Received:HH:mm:ss} UTC.");
        var reached = here == kill.Zone;
        if (travel)
        {
            progress.SetRidePhase(RidePhase.CatchingUp);
            progress.SetCatchUp(kill.Zone, 0, 0, listening: false);
            if (!reached)
            {
                Status = $"Sonar · travelling to {zone}";
                reached = await TeleportToTerritory(kill.Zone, Vector3.Zero, CatchUpLabel, ZoneTeleportWatchdogMs);
            }
            if (reached && kill.Instance > 0 && CanUseSonar(plan) && !plan.PastTrainListingAt(DateTime.UtcNow)
                && !sonar.TryLatest(plan, DateTime.UtcNow, kill.Sequence, out _)
                && lifestream.CurrentInstance() > 0 && lifestream.CurrentInstance() != kill.Instance)
            {
                if (!await SwitchToInstance(kill.Instance, CatchUpLabel))
                    Warn($"Ride: could not switch to instance {kill.Instance} in {zone}. Listening in the current instance.");
            }
            progress.SetCatchUp(0, 0, 0, listening: false);
        }

        if (CancelToken.IsCancellationRequested) return false;
        // A failed or unattuned destination must not cause a retry every frame.
        session.LastSonarKill = kill.Sequence;
        if (!reached || Svc.ClientState.TerritoryType != kill.Zone || Svc.PlayerState.CurrentWorld.RowId != plan.World.Id)
        {
            Warn($"Ride: could not reach the Sonar report in {zone}. Waiting for another report or conductor link.");
            if (session.ArrivedAtTrain) BeginWaiting();
            else progress.SetRidePhase(RidePhase.Journey);
            return false;
        }

        if (session.SonarZone != kill.Zone || travel) session.SonarListeningSince = DateTime.UtcNow;
        session.SonarZone = kill.Zone;
        progress.SetStartTerritory(kill.Zone);
        lastFlagAtMs = Environment.TickCount64;
        Diag($"Ride: listening for a verified conductor flag in {zone} on {plan.World.Name}.");
        return true;
    }
}
