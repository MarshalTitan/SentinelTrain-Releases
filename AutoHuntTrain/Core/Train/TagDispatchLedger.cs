namespace AutoHuntTrain.Core.Train;

internal readonly record struct TagTarget(uint World, uint Territory, ulong Entity);

internal sealed class TagDispatchLedger
{
    private readonly HashSet<TagTarget> sent = [];
    public bool WasSent(TagTarget target) => sent.Contains(target);
    public bool CanSend(TagTarget target) => target.World != 0 && target.Territory != 0 && target.Entity != 0
        && sent.Count < 1024 && !sent.Contains(target);
    public void Record(TagTarget target) { if (CanSend(target)) sent.Add(target); }
}
