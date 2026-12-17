using AutoHuntTrain.Core.Game.Ops;
using AutoHuntTrain.Core.Travel;
using Dalamud.Game.ClientState.Conditions;
using ECommons.Automation;
using ECommons.DalamudServices;
using System.Threading.Tasks;

namespace AutoHuntTrain.Core.Tasks;

public sealed class AutoAfterRun(AfterRunAction action, string commandBlock) : AutoCommon
{
    private const uint UldahAetheryteId = 9;
    private const int ReadyWaitMs = 20_000;
    private const int ConfirmationWaitMs = 6_000;
    // The game drops a chat command issued in the middle of a transition.
    private const int PreCommandSettleMs = 800;
    // The second try covers a command eaten by lag or a window in the way.
    private const int LogoutAttempts = 2;
    private const string LogoutCommand = "/logout";
    private const string CloseGameCommand = "/xlkill";

    private readonly AfterRunAction action = action;
    private readonly string commandBlock = commandBlock;

    protected override async Task Execute()
    {
        try
        {
            await FinishRun();
        }
        finally
        {
            ReleaseCombatMovement("after-run");
        }
    }

    // A mob still on the character keeps it in combat, where neither the logout nor a clean exit goes through.
    private async Task FinishRun()
    {
        if (action == AfterRunAction.WaitInUldah && Plugin.Instance.Controller.HasTrainBeforeStandby())
        {
            return;
        }

        await FightOffAttackers("after-run");
        if (!await WaitUntilTimed(IsSafeToFinish, ReadyWaitMs, "after-run-ready"))
        {
            if (!CancelToken.IsCancellationRequested)
            {
                Warn($"After-run chat commands and {action} skipped: no safe moment (combat, casting, or a zone change) within {ReadyWaitMs / TimeUnits.MillisecondsPerSecond}s.");
            }

            return;
        }

        if (action == AfterRunAction.WaitInUldah && Plugin.Instance.Controller.HasTrainBeforeStandby())
        {
            return;
        }

        await SendPostRunCommands();
        if (CancelToken.IsCancellationRequested)
        {
            return;
        }

        switch (action)
        {
            case AfterRunAction.WaitInUldah:
                await WaitInUldah();
                break;
            case AfterRunAction.Logout:
                await LogOut();
                break;
            case AfterRunAction.CloseGame:
                await CloseGame();
                break;
        }
    }

    private async Task WaitInUldah()
    {
        const string label = "Ul'dah standby";
        if (Plugin.Instance.Controller.HasTrainBeforeStandby()
            || !await TravelToPlannedAetheryte(UldahAetheryteId, label, anywhereInZone: false,
                mayDepart: () => IsSafeToFinish() && !Plugin.Instance.Controller.HasTrainBeforeStandby())
            || CancelToken.IsCancellationRequested)
        {
            return;
        }

        if (ZoneAetherytes.TryFindById(UldahAetheryteId, out var territory, out var aetheryte)
            && await WaitUntilTimed(() => IsSafeToFinish() && Svc.ClientState.TerritoryType == territory
                && (Plugin.Instance.Controller.QueuedTrain.HasValue || AtAetheryteMarker(aetheryte.Position)), ReadyWaitMs, label))
        {
            if (Plugin.Instance.Controller.QueuedTrain is null)
                Svc.Chat.Print($"{AhtConstants.LogPrefix} Waiting at the Ul'dah aetheryte for the next train.");
        }
        else if (!CancelToken.IsCancellationRequested)
        {
            Warn("Could not confirm arrival at the main Ul'dah aetheryte.");
        }
    }

    private async Task SendPostRunCommands()
    {
        var lines = commandBlock.Split('\n');
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            if (CancelToken.IsCancellationRequested)
            {
                return;
            }

            var command = lines[lineIndex].Trim();
            if (command.Length == 0)
            {
                continue;
            }

            if (!command.StartsWith('/'))
            {
                Warn($"Post-run line skipped, commands must start with '/': {command}");
                continue;
            }

            Status = "Sending chat commands";
            SendPostRunCommand(command);
            await DelayMs(AhtConstants.PostRunCommandSpacingMs);
        }
    }

    private void SendPostRunCommand(string command)
    {
        try
        {
            Diag($"Post-run command: {command}");
            Chat.ExecuteCommand(command);
        }
        catch (Exception exception)
        {
            RunLog.Error(exception, $"Post-run command '{command}' failed.");
        }
    }

    private async Task LogOut()
    {
        Status = "Logging out";
        for (var attempt = 1; attempt <= LogoutAttempts; attempt++)
        {
            await DelayMs(PreCommandSettleMs);
            if (CancelToken.IsCancellationRequested)
            {
                return;
            }

            Diag($"After-run: sending {LogoutCommand} (attempt {attempt}/{LogoutAttempts}).");
            Chat.ExecuteCommand(LogoutCommand);
            if (!await WaitUntilTimed(DialogDriver.ConfirmationOpen, ConfirmationWaitMs, $"logout-confirmation#{attempt}"))
            {
                continue;
            }

            if (DialogDriver.Confirm())
            {
                Diag("After-run: logout confirmation accepted.");
                return;
            }
        }

        if (!CancelToken.IsCancellationRequested)
        {
            Warn($"After-run: the logout confirmation was not accepted after {LogoutAttempts} tries; the character may still be logged in.");
        }
    }

    private async Task CloseGame()
    {
        Status = "Closing the game";
        await DelayMs(PreCommandSettleMs);
        if (CancelToken.IsCancellationRequested)
        {
            return;
        }

        Diag($"After-run: closing the game with {CloseGameCommand}.");
        Chat.ExecuteCommand(CloseGameCommand);
    }

    private static bool IsSafeToFinish()
        => Svc.Objects.LocalPlayer is not null
        && !Svc.Condition[ConditionFlag.InCombat]
        && !Svc.Condition[ConditionFlag.BetweenAreas]
        && !Svc.Condition[ConditionFlag.Casting];
}
