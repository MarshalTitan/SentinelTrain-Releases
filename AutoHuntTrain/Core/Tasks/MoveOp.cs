using Dalamud.Game.ClientState.Objects.Types;
using System.Numerics;
using System.Threading.Tasks;

namespace AutoHuntTrain.Core.Tasks;

// Each movement run owns its cancellation and reports faults to the parent ride.
internal sealed partial class MoveOp(Func<MoveOp, Task> body) : AutoTask
{
    // The task runner swallows exceptions, so a failed move would otherwise look like a clean arrival.
    public Exception? Fault { get; private set; }

    // Preparing the cast can yield for several frames after the caller last checked the destination.
    internal Func<bool>? MayDepart { get; init; }
    private bool CanDepart() => !CancelToken.IsCancellationRequested && MayDepart?.Invoke() != false;

    protected override async Task Execute()
    {
        try
        {
            await body(this);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            Fault = exception;
        }
    }

    public Task MoveInZone(Vector3 destination, MovementConfig config, Func<bool>? stopCondition)
        => Navigate(destination, config, stopCondition);

    public Task Teleport(uint territoryId, Vector3 destination, bool allowSameZoneTeleport)
        => TeleportToTerritory(territoryId, destination, allowSameZoneTeleport);

    public Task Aethernet(uint territoryId, Vector3 destination)
        => UseAethernet(territoryId, destination);

    public Task Interact(IGameObject gameObject, Func<bool>? waitUntil, UiSkipOptions skip)
        => InteractWith(gameObject, waitUntil, skip);

    public Task DismountNow(bool floorVerified = false) => Dismount(floorVerified);
}
