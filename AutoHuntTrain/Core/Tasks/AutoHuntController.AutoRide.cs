using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.External;
using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Train;

namespace AutoHuntTrain.Core.Tasks;

internal sealed partial class AutoHuntController
{
    private const int FeedEvaluationIntervalMs = 1_000;

    // Every announcement auto-join or the player has already taken, as many as the feed can hold, so auto-join never
    // swaps back and forth between two trains when the player stops each one. Manual S-Hunts use the same taken ring.
    private readonly int[] takenAnnouncementIds = new int[FeedListener.Capacity];

    private long nextFeedEvaluationAtMs;
    private readonly TrainQueue trainQueue = new();
    internal Announcement? QueuedTrain { get; private set; }
    private int refusedReportId;
    private int delayedTrainId;
    private long retryAfterMs;
    private int nextTakenSlot;
    private int autoRideHoldBelowId;

    // The player stopping a ride is a decision about auto-join too: it waits for a train announced after the stop
    // instead of taking the next one in the list a second later.
    public void StopByPlayer()
    {
        var riding = Running || Settling || QueuedTrain.HasValue || Plugin.Instance.ConductorBoard.Active;
        QueuedTrain = null;
        Stop();
        if (!riding || !Plugin.Instance.Configuration.IsAutoJoinActive())
        {
            return;
        }

        autoRideHoldBelowId = Plugin.Instance.Feed.NextId;
        Plugin.Instance.Feed.RetireListedTrains();
        Diag("Auto-join: the player stopped the ride; waiting for a train announced from now on.");
        ECommons.DalamudServices.Svc.Chat.Print($"{AhtConstants.LogPrefix} Auto-join will wait for the next train announced from now on.");
    }

    private void RememberTaken(int announcementId)
    {
        takenAnnouncementIds[nextTakenSlot] = announcementId;
        nextTakenSlot = (nextTakenSlot + 1) % takenAnnouncementIds.Length;
    }

    // Whether auto-join leaves this train alone whatever the rules say: taken already, refused at its start, or
    // announced before the player's last Stop.
    public bool AutoJoinSkips(int announcementId)
        => announcementId < autoRideHoldBelowId || announcementId == refusedReportId || WasTaken(announcementId);

    private bool WasTaken(int announcementId)
    {
        for (var index = 0; index < takenAnnouncementIds.Length; index++)
        {
            if (takenAnnouncementIds[index] == announcementId)
            {
                return true;
            }
        }

        return false;
    }

    // Keep a single next train even while a ride owns the controller. Only dispatch once travel is safe.
    private void TickAutoRide(long now)
    {
        if (now < nextFeedEvaluationAtMs) return;
        nextFeedEvaluationAtMs = now + FeedEvaluationIntervalMs;
        var nowUtc = DateTime.UtcNow;
        var configuration = Plugin.Instance.Configuration;
        QueuedTrain = null;
        if (!configuration.IsAutoJoinActive() || configuration.IsSnoozed(nowUtc)
            || !ECommons.DalamudServices.Svc.ClientState.IsLoggedIn) return;

        QueuedTrain = NewestTrain(nowUtc);
        if (Running || Plugin.Instance.ConductorBoard.Active || SpendingBreak || Settling
            || Plugin.Instance.PartyFinderListing.Busy) return;

        if (QueuedTrain is { } next)
        {
            // A busy provider or loading character is temporary. Only RideAnnouncement consumes
            // the listing. A last-moment refusal backs off for this ID, never for a newer train.
            if ((next.Id == delayedTrainId && now < retryAfterMs)
                || RideRules.EvaluateAuto(next, nowUtc, out _) != RideVerdict.Rideable
                || !ReadyToDispatch()) return;

            Diag($"Auto-join selected the latest {ExpansionGroups.Name(next.Group)} announcement on {next.World.Name}.");
            if (StartRide(next, automatic: true))
            {
                QueuedTrain = null;
                delayedTrainId = 0;
            }
            else
            {
                delayedTrainId = next.Id;
                retryAfterMs = now + 10_000;
            }
            return;
        }

        // A separately enabled S hunt is never a train or a reason to skip standby.
        if (!configuration.AutoJoinSRanks) return;
        var feed = Plugin.Instance.Feed;
        for (var i = 0; i < feed.Count; i++)
        {
            var report = feed[i];
            if (!report.IsSRank || AutoJoinSkips(report.Id)
                || RideRules.EvaluateAuto(report, nowUtc, out _) != RideVerdict.Rideable) continue;
            if (!ReadyToDispatch()) return;
            if (!StartSRank(report)) refusedReportId = report.Id;
            return;
        }
    }

    private static bool ReadyToDispatch()
        => ExternalPlugins.AllRequiredReady() && NativeWorkflowPeers.Idle()
        && LifestreamIPC.Instance.IsAvailable && NavmeshIPC.Instance.KnownRunning() == false
        && !NavmeshIPC.Instance.IsPathfinding();

    private Announcement? NewestTrain(DateTime nowUtc)
    {
        var feed = Plugin.Instance.Feed;
        Announcement? selected = null;
        for (var index = 0; index < feed.Count; index++)
        {
            var item = feed[index];
            if (!item.IsTrain) continue;
            if (item.AutoJoinRetired)
            {
                if (trainQueue.Consider(item.Order)) selected = null;
                continue;
            }

            if (AutoJoinSkips(item.Id) || item.World.Id == 0
                || !RideRules.TryReachability(item.World, out var reachability) || reachability == Reachability.OutOfRegion
                || RideRules.EvaluateAutoRules(item, nowUtc, reachability) != RideVerdict.Rideable
                || !trainQueue.Consider(item.Order)) continue;
            selected = item;
        }
        if (selected is { } winner) feed.RetireTrains(winner, includeSelected: false);
        return selected;
    }

    internal Announcement? ReadyNextTrain(DateTime nowUtc)
    {
        if (!Plugin.Instance.Configuration.IsAutoJoinActive() || NewestTrain(nowUtc) is not { } next
            || RideRules.EvaluateNextTrain(next, nowUtc, out _) != RideVerdict.Rideable) return null;
        return next;
    }

    internal bool HasTrainBeforeStandby()
    {
        if (ReadyNextTrain(DateTime.UtcNow) is not { } next)
        {
            return false;
        }

        Diag($"Skipping Ul'dah standby for the next eligible train on {next.World.Name}.");
        return true;
    }
}
