using AutoHuntTrain.Core.Ipc;
using ECommons.DalamudServices;
using Dalamud.Game.ClientState.Conditions;

namespace AutoHuntTrain.Core.Conducting;

internal static class ConductorReadiness
{
    // Missing/unreadable movement gates never prove idle. This probe never stops a provider.
    public static bool KnownIdle()
    {
        try
        {
            var before = ConductorBoard.ReadContext();
            if (!before.LoggedIn || before.Character == 0 || before.HomeWorld == 0 || before.World == 0 || !before.Ready
                || Svc.Condition[ConditionFlag.InCombat] || Svc.Objects.LocalPlayer is not { IsCasting: false }
                || !NativeWorkflowPeers.Idle()) return false;
            foreach (var name in new[] { "vnavmesh.Path.IsRunning", "vnavmesh.SimpleMove.PathfindInProgress", "vnavmesh.Nav.PathfindInProgress" })
            {
                var gate = Svc.PluginInterface.GetIpcSubscriber<bool>(name);
                if (!gate.HasFunction || gate.InvokeFunc()) return false;
            }
            if (Svc.PluginInterface.InstalledPlugins.Any(p => p.IsLoaded && p.InternalName == "Lifestream"))
            {
                var travel = Svc.PluginInterface.GetIpcSubscriber<bool>("Lifestream.IsBusy");
                if (!travel.HasFunction || travel.InvokeFunc()) return false;
            }
            return ConductorBoard.ReadContext() == before;
        }
        catch { return false; }
    }
}
