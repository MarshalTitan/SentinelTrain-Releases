using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Travel;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using ECommons;
using ECommons.DalamudServices;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using AddonSheet = Lumina.Excel.Sheets.Addon;

namespace AutoHuntTrain.Core.Tasks;

public abstract partial class AutoCommon
{
    private const int TeleportCastClearMs = 10_000;
    private const int GroundingMoveMs = 20_000;
    private const int ZoneLoadSettleMs = 5_000;
    private const int TeleportRetryBackoffMs = 2_000;
    private const int ReturnHomeWaitMs = 30_000;
    private const int ReturnHomeReissueMs = 3_000;
    private const int ReturnHomePollMs = 250;
    // General action 8 is Return, the home-point teleport, which takes a different path than an aetheryte teleport.
    private const uint ReturnGeneralActionId = 8;
    // Action 5 is Teleport, the cast every aetheryte teleport goes through.
    private const uint TeleportActionId = 5;
    // GetActionStatus answers 0 for an action the game would start right now.
    private const uint ActionReadyStatus = 0;
    private const int MaxTeleportFaults = 2;
    private const int StallsBeforeReturnHome = 2;
    // A gateway attempt costs more than twice a plain one, so it stops once try, go home, and try from home have run.
    private const int GatewayAttempts = 3;
    private const int AethernetLegMs = 90_000;
    private const int AethernetNavmeshWaitMs = 60_000;
    private const int AethernetNavmeshPollFrames = 60;
    private const float GroundSearchHalfExtentMeters = 30f;
    private const float GroundedEnoughMeters = 2f;
    private const float GroundArrivalToleranceMeters = 3f;

    private static readonly ConditionTagRule[] conditionTagRules =
    [
        new("combat", [ConditionFlag.InCombat]),
        new("cast", [ConditionFlag.Casting, ConditionFlag.Casting87]),
        new("mount", [ConditionFlag.Mounted, ConditionFlag.RidingPillion]),
        new("flight", [ConditionFlag.InFlight]),
        new("dive", [ConditionFlag.Diving]),
        new("swim", [ConditionFlag.Swimming]),
        new("jump", [ConditionFlag.Jumping, ConditionFlag.Jumping61]),
        new("moved", [ConditionFlag.BeingMoved]),
        new("zoning", [ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51]),
        new("occupied", [ConditionFlag.Occupied33, ConditionFlag.Occupied38, ConditionFlag.Occupied39]),
    ];

    internal static string ConditionTag()
    {
        var condition = Svc.Condition;
        var tags = new StringBuilder();
        for (var ruleIndex = 0; ruleIndex < conditionTagRules.Length; ruleIndex++)
        {
            var rule = conditionTagRules[ruleIndex];
            if (!AnyFlagSet(condition, rule.Flags))
            {
                continue;
            }

            if (tags.Length > 0)
            {
                tags.Append(',');
            }

            tags.Append(rule.Tag);
        }

        return tags.Length == 0 ? "grounded" : tags.ToString();
    }

    // Gate for every teleport: stop navigation (being moved blocks the cast), fight off whatever has aggroed since the
    // game refuses a teleport in combat, and let a cast end. The game casts Teleport from a mount, in the air too, so
    // out of the water the character lands and dismounts only when the game says the cast would not start: a landing
    // costs seconds, and over ground the navmesh does not cover it can fail outright. alwaysDismount keeps the landing
    // for a hop Lifestream makes, which may end at an aetheryte's menu instead of a cast.
    internal async Task PrepareForTeleport(string scope, bool alwaysDismount = false)
    {
        TrainNavigation.Instance.Stop();
        await FightOffAttackers(scope);
        if (CancelToken.IsCancellationRequested)
        {
            return;
        }

        if (Svc.Condition[ConditionFlag.Casting])
        {
            Status = "Waiting for the cast to end before teleporting";
            Diag($"{scope}: casting ({ConditionTag()}), waiting up to {TeleportCastClearMs / TimeUnits.MillisecondsPerSecond}s for it to end");
            await WaitUntilTimed(static () => !Svc.Condition[ConditionFlag.Casting], TeleportCastClearMs, $"{scope}-wait-castable");
        }

        if (CancelToken.IsCancellationRequested)
        {
            return;
        }

        if (!alwaysDismount && !InWater() && TeleportCastable())
        {
            if (Svc.Condition[ConditionFlag.Mounted])
            {
                Diag($"{scope}: teleporting without dismounting ({ConditionTag()})");
            }

            return;
        }

        if (NotOnSolidGround())
        {
            await GroundForTeleport(scope);
        }

        if (CancelToken.IsCancellationRequested || !Svc.Condition[ConditionFlag.Mounted])
        {
            return;
        }

        Diag($"{scope}: dismounting before teleport ({ConditionTag()})");
        await SafeDismount($"{scope}-dismount");
    }

    // Clears a stuck "another teleport is already underway" state that silently blocks every aetheryte teleport. Return
    // takes a different path that still fires and lands in a city the next attempt can teleport out of.
    internal async Task<bool> TryReturnHome(string scope)
    {
        if (IsMarkKnockedOut()) return false;
        var startTerritory = Svc.ClientState.TerritoryType;
        Diag($"{scope}: teleport not starting ({ConditionTag()}); casting Return to the home aetheryte to clear a stuck teleport");
        Status = "Returning home to clear a stuck teleport";

        var deadline = Environment.TickCount64 + ReturnHomeWaitMs;
        var nextCastAt = 0L;
        var confirmations = 0;
        while (Environment.TickCount64 < deadline && !CancelToken.IsCancellationRequested)
        {
            if (Svc.ClientState.TerritoryType != startTerritory)
            {
                await DelayMs(ZoneLoadSettleMs);
                return true;
            }

            // A KO prompt can look identical to a normal Return prompt.
            if (IsMarkKnockedOut()) return false;
            if (TryConfirmReturnPrompt())
            {
                confirmations++;
                if (confirmations == 1)
                {
                    Diag($"{scope}: answered Yes to the Return confirmation");
                }
            }
            else if (Environment.TickCount64 >= nextCastAt
                && !Svc.Condition[ConditionFlag.Casting]
                && !Svc.Condition[ConditionFlag.BetweenAreas]
                && !Svc.Condition[ConditionFlag.BetweenAreas51])
            {
                UseGeneralAction(ReturnGeneralActionId);
                nextCastAt = Environment.TickCount64 + ReturnHomeReissueMs;
            }

            await DelayMs(ReturnHomePollMs);
        }

        if (Svc.ClientState.TerritoryType != startTerritory)
        {
            return true;
        }

        Diag($"{scope}: Return home did not complete within {ReturnHomeWaitMs / TimeUnits.MillisecondsPerSecond}s");
        return false;
    }

    private const string ReturnPromptAddonName = "SelectYesno";
    // Addon sheet rows of the confirmation Return opens: 196 names the home aetheryte ("Return to <place>?"), 117 does not.
    // Row 111 reads the same in English but is the KO prompt in other languages, so it is left out.
    private static readonly uint[] ReturnPromptAddonRows = [196, 117];

    // Return waits on a Yes/No confirmation. Only that prompt is answered, recognised by the game's own text for it in
    // the client language, so any other Yes/No that happens to be open is left alone.
    private static unsafe bool TryConfirmReturnPrompt()
    {
        if (!GenericHelpers.TryGetAddonByName<AtkUnitBase>(ReturnPromptAddonName, out var addon) || !GenericHelpers.IsAddonReady(addon))
        {
            return false;
        }

        var prompt = new AddonMaster.SelectYesno(addon);
        if (prompt.Addon->PromptText is null || !IsReturnPrompt(prompt.Text))
        {
            return false;
        }

        prompt.Yes();
        return true;
    }

    private static bool IsReturnPrompt(string promptText)
    {
        var prompt = WithoutReturnPromptSpacing(promptText);
        var sheet = Svc.Data.GetExcelSheet<AddonSheet>();
        for (var rowIndex = 0; rowIndex < ReturnPromptAddonRows.Length; rowIndex++)
        {
            if (sheet.GetRowOrDefault(ReturnPromptAddonRows[rowIndex]) is { } row && MatchesReturnPromptRow(prompt, row.Text))
            {
                return true;
            }
        }
        return false;
    }

    // The row's literal text before and after its one placeholder (the home aetheryte's name) must bracket the prompt.
    // Spacing is ignored on both sides: the sheet stores line breaks and non-breaking spaces as macros, which the
    // prompt renders as plain spaces or drops.
    private static bool MatchesReturnPromptRow(string prompt, ReadOnlySeString rowText)
    {
        var head = new StringBuilder();
        var tail = new StringBuilder();
        var placeholders = 0;
        foreach (var payload in rowText)
        {
            if (payload.Type == ReadOnlySePayloadType.Text)
            {
                (placeholders == 0 ? head : tail).Append(Encoding.UTF8.GetString(payload.Body.Span));
                continue;
            }
            if (payload.Type == ReadOnlySePayloadType.Macro
                && payload.MacroCode is MacroCode.NewLine or MacroCode.NonBreakingSpace or MacroCode.SoftHyphen)
            {
                continue;
            }
            placeholders++;
        }

        var before = WithoutReturnPromptSpacing(head.ToString());
        var after = WithoutReturnPromptSpacing(tail.ToString());
        if (placeholders == 0)
        {
            return before.Length > 0 && prompt == before;
        }
        return placeholders == 1
            && prompt.Length > before.Length + after.Length
            && prompt.StartsWith(before, StringComparison.Ordinal)
            && prompt.EndsWith(after, StringComparison.Ordinal);
    }

    private static string WithoutReturnPromptSpacing(string text)
    {
        var builder = new StringBuilder(text.Length);
        for (var charIndex = 0; charIndex < text.Length; charIndex++)
        {
            var character = text[charIndex];
            if (char.IsWhiteSpace(character) || character == '\u00AD')
            {
                continue;
            }
            builder.Append(character);
        }
        return builder.ToString();
    }

    // A teleport can be accepted and never start casting; the idle guard catches that in seconds and the attempt is
    // retried after a short backoff. A fault is different: the request was answered and the same request gets the same
    // answer, so it earns one retry and never the Return escalation. The destination's height may be unknown (NaN): the
    // aetheryte is picked on ground distance, and only the aethernet leg needs a number there.
    internal async Task<bool> TeleportToTerritory(uint territoryId, Vector3 destination, string label, int perAttemptTimeoutMs, int attempts = 4,
        Func<bool>? mayDepart = null)
    {
        if (Svc.ClientState.TerritoryType == territoryId)
        {
            return true;
        }

        if (float.IsNaN(destination.Y))
        {
            destination = destination with { Y = 0f };
        }

        var zoneName = TerritoryNames.Of(territoryId);
        var viaGateway = ZoneAetherytes.TryFindGateway(territoryId, out var gateway);
        uint hopTerritoryId;
        Vector3 hopDestination;
        if (viaGateway)
        {
            if (Svc.ClientState.TerritoryType != gateway.TerritoryId && !ZoneAetherytes.IsAttuned(gateway.AetheryteId))
            {
                Warn($"{label}: {gateway.Name}, the way into {zoneName}, is not attuned; giving up");
                return false;
            }

            if (ZoneAetherytes.HasAethernetStops(territoryId) && !ZoneAetherytes.TryFindEntryNode(territoryId, destination, out _))
            {
                Warn($"{label}: no aethernet stop of {gateway.Name} into {zoneName} is attuned; attune one first; giving up");
                return false;
            }

            hopTerritoryId = gateway.TerritoryId;
            hopDestination = gateway.Position;
            Diag($"{label}: {zoneName} owns no aetheryte; going through {gateway.Name} and its aethernet");
        }
        else if (ZoneAetherytes.TryFindLanding(territoryId, destination, out var landing))
        {
            hopTerritoryId = territoryId;
            // Its exact position makes the library pick this aetheryte instead of whichever shard sits nearest the destination.
            hopDestination = landing.Aetheryte.Position;
            Diag($"{label}: {DescribeLanding(territoryId, destination, landing, zoneName)}");
        }
        else
        {
            Warn(ZoneAetherytes.AttunableIdsIn(territoryId).Length == 0
                ? $"{label}: {zoneName} ({territoryId}) has no aetheryte to teleport to; giving up"
                : $"{label}: no aetheryte in {zoneName} ({territoryId}) is attuned; giving up");
            return false;
        }

        var maxAttempts = viaGateway ? Math.Min(attempts, GatewayAttempts) : attempts;
        var returnedHome = false;
        var stalls = 0;
        var faults = 0;
        for (var attempt = 1; attempt <= maxAttempts && !CancelToken.IsCancellationRequested; attempt++)
        {
            if (Svc.ClientState.TerritoryType == territoryId)
            {
                return true;
            }

            if (mayDepart?.Invoke() == false) return false;
            var scope = $"{label}#{attempt}";
            // A retry lands first, in case the cast from the mount was what did not start.
            await PrepareForTeleport(scope, alwaysDismount: attempt > 1);
            if (CancelToken.IsCancellationRequested)
            {
                break;
            }

            if (mayDepart?.Invoke() == false) return false;
            if (Svc.ClientState.TerritoryType != hopTerritoryId)
            {
                var operation = new MoveOp(move => move.Teleport(hopTerritoryId, hopDestination, allowSameZoneTeleport: false))
                { MayDepart = mayDepart };
                var completed = await RunCancellable(operation, perAttemptTimeoutMs, scope, StuckDetector.IdleStallAbort(StuckDetector.IdleStallTimeoutMs));
                if (operation.Fault is { } fault)
                {
                    faults++;
                    Diag($"{scope} teleport faulted ({faults}/{MaxTeleportFaults}): {fault.Message}");
                }
                else if (!completed)
                {
                    stalls++;
                }
            }

            if (viaGateway && Svc.ClientState.TerritoryType == hopTerritoryId)
            {
                if (mayDepart?.Invoke() == false) return false;
                await RideAethernetInto(territoryId, destination, gateway, scope, mayDepart);
            }

            if (Svc.ClientState.TerritoryType == territoryId)
            {
                return true;
            }

            if (faults >= MaxTeleportFaults)
            {
                Diag($"{label}: teleport rejected {faults} times, not a stuck cast; giving up without Return");
                break;
            }

            // Two stalled attempts almost always mean another teleport is stuck underway; Return clears it.
            if (attempt == maxAttempts) break;
            if (mayDepart is null && !returnedHome && stalls >= StallsBeforeReturnHome)
            {
                returnedHome = true;
                await TryReturnHome(label);
            }
            else
            {
                await DelayMs(TeleportRetryBackoffMs);
            }
        }

        return Svc.ClientState.TerritoryType == territoryId;
    }

    private static string DescribeLanding(uint territoryId, Vector3 destination, in AetheryteLanding landing, string zoneName)
    {
        if (!ZoneAetherytes.TryFindNearestOnGround(territoryId, destination, out var straight) || straight.Aetheryte.Id == landing.Aetheryte.Id)
        {
            return $"{landing.Aetheryte.Name} is the attuned aetheryte nearest the destination in {zoneName}, {landing.GroundMeters:F0}m from it";
        }

        return $"{landing.Aetheryte.Name} is the best attuned landing for the destination in {zoneName}, {landing.GroundMeters:F0}m from it; {straight.Aetheryte.Name} is closer at {straight.GroundMeters:F0}m, but a landing there costs a {straight.DetourMeters}m climb";
    }

    private static bool NotOnSolidGround()
        => Svc.Condition[ConditionFlag.InFlight] || InWater();

    private static bool InWater()
        => Svc.Condition[ConditionFlag.Diving] || Svc.Condition[ConditionFlag.Swimming];

    private static bool AnyFlagSet(ICondition condition, ConditionFlag[] flags)
    {
        for (var flagIndex = 0; flagIndex < flags.Length; flagIndex++)
        {
            if (condition[flags[flagIndex]])
            {
                return true;
            }
        }

        return false;
    }

    private static unsafe bool TeleportCastable()
    {
        var actionManager = ActionManager.Instance();
        return actionManager is not null && actionManager->GetActionStatus(ActionType.Action, TeleportActionId) == ActionReadyStatus;
    }

    private static unsafe void UseGeneralAction(uint generalActionId)
    {
        var actionManager = ActionManager.Instance();
        if (actionManager is null)
        {
            return;
        }

        actionManager->UseAction(ActionType.GeneralAction, generalActionId);
    }

    // From the air the floor straight below is the landing; in the water the nearest reachable point is the way out.
    private async Task GroundForTeleport(string scope)
    {
        if (Svc.Objects.LocalPlayer is not { } player)
        {
            return;
        }

        var position = player.Position;
        var navmesh = TrainNavigation.Instance;
        var landing = Svc.Condition[ConditionFlag.InFlight]
            ? navmesh.PointOnFloor(position, allowUnlandable: false, GroundSearchHalfExtentMeters)
                ?? navmesh.NearestStandablePoint(position, GroundSearchHalfExtentMeters, GroundSearchHalfExtentMeters)
            : navmesh.NearestStandablePoint(position, GroundSearchHalfExtentMeters, GroundSearchHalfExtentMeters);
        if (landing is not { } solidGround)
        {
            Warn($"{scope}: off solid ground ({ConditionTag()}) with no reachable mesh point to relocate to; teleport may fail");
            return;
        }

        var distance = Vector3.Distance(position, solidGround);
        if (distance < GroundedEnoughMeters)
        {
            return;
        }

        Status = "Returning to solid ground before teleporting";
        Diag($"{scope}: off solid ground ({ConditionTag()}); relocating ~{distance:F0}m to a reachable point before teleport");
        var groundingScope = $"{scope}-ground";
        var move = new MoveOp(operation => operation.MoveInZone(solidGround, MovementConfig.Everything.WithTolerance(GroundArrivalToleranceMeters), null));
        await RunCancellable(move, GroundingMoveMs, groundingScope, StuckDetector.MoveStallAbort(groundingScope));
    }

    // Second leg of a gateway territory: walk to the hub's aetheryte and ride its aethernet in. It runs without the idle
    // guard, because the walk-up, the menu and the hop all hold the character still in ways it reads as a stuck teleport.
    private async Task RideAethernetInto(uint territoryId, Vector3 destination, ZoneGateway gateway, string scope, Func<bool>? mayDepart)
    {
        Status = $"Riding the aethernet from {gateway.Name}";
        await WaitForNavmeshReady(AethernetNavmeshWaitMs, AethernetNavmeshPollFrames);
        if (CancelToken.IsCancellationRequested)
        {
            return;
        }

        var aim = destination;
        if (ZoneAetherytes.TryFindEntryNode(territoryId, destination, out var entry))
        {
            // Aiming at the entry stop itself makes the library ride to exactly that one.
            aim = entry.Position;
            Diag($"{scope}: reached {gateway.Name}; riding its aethernet to {entry.Name} in territory {territoryId}");
        }
        else
        {
            Diag($"{scope}: reached {gateway.Name}; riding its aethernet into territory {territoryId}");
        }

        var operation = new MoveOp(move => move.Aethernet(territoryId, aim)) { MayDepart = mayDepart };
        await RunCancellable(operation, AethernetLegMs, $"{scope}-aethernet");
        if (operation.Fault is { } fault)
        {
            Diag($"{scope}: aethernet leg faulted: {fault.Message}");
        }
    }

    private readonly record struct ConditionTagRule(string Tag, ConditionFlag[] Flags);
}
