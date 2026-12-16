using Dalamud.Plugin.Services;
using ECommons.DalamudServices;

namespace AutoHuntTrain.Core;

// Dalamud can construct a plugin on a worker while a character is already logged in.
// Both hot loads and ordinary logins enter through the same framework event.
internal sealed class FrameworkUpdates : IDisposable
{
    private readonly Action<ulong> onLoginReady;
    private readonly Action tick;
    private bool pending = true;
    private volatile bool disposed;

    internal FrameworkUpdates(Action<ulong> onLoginReady, Action tick)
    {
        this.onLoginReady = onLoginReady;
        this.tick = tick;
        Svc.Framework.Update += OnUpdate;
    }

    internal void Reset() => pending = true;

    private void OnUpdate(IFramework framework)
    {
        if (disposed) return;
        if (!Svc.ClientState.IsLoggedIn)
        {
            Reset();
            return;
        }

        if (pending)
        {
            var character = Svc.PlayerState.ContentId;
            var world = Svc.PlayerState.CurrentWorld.RowId;
            if (character == 0 || world == 0 || Svc.Objects.LocalPlayer is not { } player
                || player.CurrentWorld.RowId != world) return;

            pending = false;
            onLoginReady(character);
        }

        tick();
    }

    public void Dispose()
    {
        disposed = true;
        Svc.Framework.Update -= OnUpdate;
    }
}
