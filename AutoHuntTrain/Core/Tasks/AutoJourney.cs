using AutoHuntTrain.Core.Travel;
using ECommons.DalamudServices;
using System.Threading.Tasks;

namespace AutoHuntTrain.Core.Tasks;

// One journey on its own: for the goto command, and for a login that picks up a plan the data center transfer interrupted.
internal sealed class AutoJourney(JourneyPlan plan, bool resumed) : AutoCommon
{
    private const string Scope = "journey";

    public static void Start(JourneyPlan plan) => Begin(plan, resumed: false);

    public static void Resume(JourneyPlan plan) => Begin(plan, resumed: true);

    private static void Begin(JourneyPlan plan, bool resumed)
    {
        if (!Core.Ipc.NativeWorkflowPeers.Idle())
        {
            RunLog.Info("Journey acquisition refused because a peer workflow is active or unreadable.");
            return;
        }
        AutoHuntTrain.Core.Tasks.Automation.Instance.Start(new AutoJourney(plan, resumed));
    }

    protected override async Task Execute()
    {
        await HoldCombatMovementAndSettle(Scope);
        try
        {
            var outcome = await TravelToWorld(plan, resumed);
            if (CancelToken.IsCancellationRequested)
            {
                Diag("Journey: cancelled.");
                return;
            }

            if (outcome == JourneyOutcome.Arrived)
            {
                Svc.Chat.Print(plan.ReturnTrip
                    ? $"{AhtConstants.LogPrefix} Back home on {plan.World}."
                    : $"{AhtConstants.LogPrefix} Arrived on {plan.World}.");
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A journey that faults while logged in is over; one that faults mid transfer is still Lifestream's to
            // finish, and the plan stays for the login to pick up.
            if (Svc.ClientState.IsLoggedIn)
            {
                Plugin.Instance.Configuration.ClearPendingJourney();
            }

            throw;
        }
        finally
        {
            ReleaseCombatMovement(Scope);
        }
    }
}
