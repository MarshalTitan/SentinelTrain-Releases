using System.Text;

namespace AutoHuntTrain.Core.Conducting;

// A manual spending break cannot be resumed by a replacement session or different character/world.
internal sealed class ConductorManualBreak(object session, ConductorContext owner, string conductor, uint conductorHomeWorld, long pausedAt)
{
    public bool Revoked { get; private set; } = session is null || !owner.LoggedIn || owner.Character == 0
        || owner.HomeWorld == 0 || owner.World == 0 || string.IsNullOrWhiteSpace(conductor) || conductorHomeWorld == 0;
    public bool Consumed { get; private set; }
    public void Revoke() => Revoked = true;
    public bool CanResume(object currentSession, ConductorContext context, string currentConductor, uint currentConductorHome,
        bool helpersIdle, long freshFlagAt, long now)
    {
        Revoked |= !context.LoggedIn || context.Character != owner.Character || context.HomeWorld != owner.HomeWorld
            || context.World != owner.World || !ReferenceEquals(session, currentSession)
            || !string.Equals(conductor, currentConductor, StringComparison.OrdinalIgnoreCase) || conductorHomeWorld != currentConductorHome
            || now < pausedAt || now - pausedAt > 30 * 60 * 1000;
        return !Revoked && !Consumed && context.Ready && helpersIdle && freshFlagAt > pausedAt && freshFlagAt <= now && now - freshFlagAt <= 120000;
    }

    public bool ConsumeResume(object currentSession, ConductorContext context, string currentConductor, uint currentConductorHome,
        bool helpersIdle, long freshFlagAt, long now)
    {
        if (!CanResume(currentSession, context, currentConductor, currentConductorHome, helpersIdle, freshFlagAt, now)) return false;
        Consumed = true; // Consume before the external Resume call, including an uncertain reply.
        return true;
    }

    public bool CanReleaseAfterResume(object currentSession, bool paused, bool exactTaskRunning)
        => Consumed && !Revoked && ReferenceEquals(session, currentSession) && !paused && exactTaskRunning;
}

internal static class ConductorRelayText
{
    // No arbitrary command text from imported JSON. Runtime resolves the mark name from the game's own registry.
    public static string? Build(string command, string name, int instance)
    {
        if (command is not ("/echo" or "/sh" or "/p" or "/l1" or "/l2" or "/l3" or "/l4" or "/l5" or "/l6" or "/l7" or "/l8"
            or "/cwl1" or "/cwl2" or "/cwl3" or "/cwl4" or "/cwl5" or "/cwl6" or "/cwl7" or "/cwl8")) return null;
        if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) || name.Contains('<') || name.Contains('>') || name.Contains('/')) return null;
        var line = $"{command} {name} <flag>{(instance > 0 ? $" i{instance}" : string.Empty)}";
        return Encoding.UTF8.GetByteCount(line) <= 500 ? line : null;
    }
}
