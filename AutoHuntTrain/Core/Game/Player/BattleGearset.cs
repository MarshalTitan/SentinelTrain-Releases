using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Core.Tasks;
using Dalamud.Game.ClientState.Conditions;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using System.Threading;
using System.Threading.Tasks;

namespace AutoHuntTrain.Core.Game.Player;

// A character on a crafter or gatherer cannot fight a mark, so a ride or an S rank hunt can first change to the battle
// gear set the player picked (Discord: "Job swap"). A gear set is named by its number in the game's list, the API's
// index plus one. Only the members that touch pointers are unsafe, since an async method cannot await inside an
// unsafe context.
internal static class BattleGearset
{
    public const int NoGearset = 0;

    // The in-game gear set list holds 100 sets.
    private const int MaxGearsetCount = 100;
    // Crafters and gatherers are the ClassJob rows 8 to 18; every other class can fight.
    private const uint FirstCrafterClassJobId = 8;
    private const uint LastGathererClassJobId = 18;
    // The class change is one server round trip; this leaves room for a slow one.
    private const int SwitchTimeoutMs = 10_000;
    private const int SwitchPollFrames = 5;
    // 0 keeps the glamour plate linked to the gear set.
    private const byte LinkedGlamourPlate = 0;
    private const string Scope = "Job change";
    // Stands in for EquipGearset's answer when the gear set module itself is not there to ask.
    private const int NoGearsetModule = -1;

    public static uint CurrentClassJobId() => Svc.Objects.LocalPlayer?.ClassJob.RowId ?? 0;

    public static bool IsBattle(uint classJobId) => classJobId is not (0 or (>= FirstCrafterClassJobId and <= LastGathererClassJobId));

    public static string Abbreviation(uint classJobId)
    {
        var abbreviation = Svc.Data.GetExcelSheet<ClassJob>().GetRowOrDefault(classJobId)?.Abbreviation.ExtractText();
        return string.IsNullOrEmpty(abbreviation) ? $"class {classJobId}" : abbreviation;
    }

    // The class a gear set is for, or 0 when the number holds no gear set.
    public static unsafe uint ClassJobOf(int number)
    {
        var module = RaptureGearsetModule.Instance();
        var index = number - 1;
        if (module == null || index < 0 || index >= MaxGearsetCount || !module->IsValidGearset(index))
        {
            return 0;
        }

        var gearset = module->GetGearset(index);
        return gearset == null ? 0u : gearset->ClassJob;
    }

    // Fills the numbers and labels of this character's battle gear sets, in list order, and says how many there are.
    public static unsafe int FillBattleGearsets(Span<int> numbers, Span<string> labels)
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null)
        {
            return 0;
        }

        var count = 0;
        for (var index = 0; index < MaxGearsetCount && count < numbers.Length; index++)
        {
            if (!module->IsValidGearset(index))
            {
                continue;
            }

            var gearset = module->GetGearset(index);
            if (gearset == null || !IsBattle(gearset->ClassJob))
            {
                continue;
            }

            numbers[count] = index + 1;
            labels[count] = Loc.T(L.Ride.GearsetEntry, index + 1, Abbreviation(gearset->ClassJob), gearset->NameString);
            count++;
        }

        return count;
    }

    // Runs on the framework thread, as the ride's tasks do. A character on a battle job, or one the setting leaves
    // alone, rides as it is; every other outcome is logged, and said in chat when the ride goes on as a crafter or
    // gatherer.
    public static async Task PrepareForRide(AutoHuntSession session, CancellationToken cancelToken)
    {
        var current = CurrentClassJobId();
        var configuration = Plugin.Instance.Configuration;
        if (current == 0 || (IsBattle(current) && !configuration.PreferBattleGearset))
        {
            return;
        }

        var job = Abbreviation(current);
        if (!configuration.SwapToBattleGearset)
        {
            RunLog.Warning($"{Scope}: the ride starts on {job}, a crafter or gatherer, which cannot fight marks; changing to a battle job is off");
            Svc.Chat.PrintError($"{AhtConstants.LogPrefix} {Loc.T(L.Ride.ChatGearsetOff, job)}");
            return;
        }

        var number = configuration.BattleGearsetNumber;
        var target = ClassJobOf(number);
        if (current == target) return;
        if (number == NoGearset || !IsBattle(target))
        {
            RunLog.Warning(number == NoGearset
                ? $"{Scope}: the ride starts on {job} and no battle gear set is picked"
                : $"{Scope}: the ride starts on {job}, and gear set {number} {(target == 0 ? "does not exist" : $"is for {Abbreviation(target)}, not a battle job")} on this character");
            Svc.Chat.PrintError($"{AhtConstants.LogPrefix} {Loc.T(L.Ride.ChatGearsetNotChosen, job)}");
            return;
        }

        var targetJob = Abbreviation(target);
        if (Svc.Condition[ConditionFlag.InCombat])
        {
            Fail(job, number, $"in combat, so gear set {number} ({targetJob}) was not equipped");
            return;
        }

        RunLog.Info($"{Scope}: the ride starts on {job}; equipping gear set {number} ({targetJob}) ({AutoCommon.ConditionTag()})");
        if (!TryEquip(number, out var refusal))
        {
            Fail(job, number, $"the game refused gear set {number} (EquipGearset returned {refusal})");
            return;
        }

        var deadline = Environment.TickCount64 + SwitchTimeoutMs;
        while (CurrentClassJobId() != target)
        {
            if (cancelToken.IsCancellationRequested)
            {
                return;
            }

            if (Environment.TickCount64 >= deadline)
            {
                Fail(job, number, $"still on {Abbreviation(CurrentClassJobId())} {SwitchTimeoutMs / TimeUnits.MillisecondsPerSecond}s after equipping gear set {number} ({AutoCommon.ConditionTag()})");
                return;
            }

            try
            {
                await Svc.Framework.DelayTicks(SwitchPollFrames, cancelToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        session.NoteJobChange();
        RunLog.Info($"{Scope}: now on {targetJob} with gear set {number}");
        Svc.Chat.Print($"{AhtConstants.LogPrefix} {Loc.T(L.Ride.ChatGearsetSwitched, job, number, targetJob)}");
    }

    private static void Fail(string job, int number, string reason)
    {
        RunLog.Warning($"{Scope}: {reason}; the ride goes on as {job}");
        Svc.Chat.PrintError($"{AhtConstants.LogPrefix} {Loc.T(L.Ride.ChatGearsetFailed, job, number)}");
    }

    private static unsafe bool TryEquip(int number, out int refusal)
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null)
        {
            refusal = NoGearsetModule;
            return false;
        }

        refusal = module->EquipGearset(number - 1, LinkedGlamourPlate);
        return refusal == 0;
    }
}
