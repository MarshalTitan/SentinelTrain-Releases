namespace AutoHuntTrain.Core.External;

public enum ExternalPlugin
{
    MappingTheRealm,
    BossMod,
    Lifestream,
    HuntAlerts,
    Sonar,
}

public sealed record ExternalPluginInfo(
    string InternalName,
    string DisplayName,
    string RepoUrl,
    string Purpose,
    bool Required,
    // Alternate InternalNames (community forks with the same IPC surface).
    string[]? Aliases = null,
    bool ReportsOnly = false)
{
    // A missing regional feed must not prevent local riding or the rider's recovery.
    public bool RequiredToStart => Required && !ReportsOnly;
}

// A selected feed can be required for one feature without becoming a gate for riding.
internal static class PluginRequirements
{
    public static readonly IReadOnlyDictionary<ExternalPlugin, ExternalPluginInfo> Catalog
        = new Dictionary<ExternalPlugin, ExternalPluginInfo>
    {
        [ExternalPlugin.MappingTheRealm] = new(
            InternalName: "MappingTheRealm",
            DisplayName: "MappingTheRealm",
            RepoUrl: "https://love.puni.sh/ment.json",
            Purpose: "MTR 2.0+ from Puni.sh for local routing, flying and landing.",
            Required: true),
        [ExternalPlugin.BossMod] = new(
            InternalName: "BossMod",
            DisplayName: "BossMod",
            RepoUrl: "https://puni.sh/api/repository/veyn",
            Purpose: "Auto-rotation, targeting, and dodging while fighting marks.",
            Required: true,
            Aliases: ["BossModReborn"]),
        [ExternalPlugin.Lifestream] = new(
            InternalName: "Lifestream",
            DisplayName: "Lifestream",
            RepoUrl: "https://love.puni.sh/ment.json",
            Purpose: "World, data center and instance travel to reach the train.",
            Required: true),
        [ExternalPlugin.Sonar] = new(
            InternalName: "SonarPlugin",
            DisplayName: "Sonar",
            RepoUrl: string.Empty,
            Purpose: "Regional hunt reports and shared spawn checks via Echo. Faloop catch-up works independently.",
            Required: true,
            ReportsOnly: true),
        [ExternalPlugin.HuntAlerts] = new(
            InternalName: "HuntAlerts",
            DisplayName: "HuntAlerts",
            RepoUrl: "https://puni.sh/api/repository/asuna",
            Purpose: "Hunt train announcements from the community feed.",
            Required: false),
    };

    internal static string? For(ExternalPlugin plugin, Configuration settings)
    {
        if (Catalog[plugin].RequiredToStart) return "Required for riding";
        return plugin switch
        {
            ExternalPlugin.Sonar when settings.UseSonarCatchUp && settings.SonarManualFeed => "Required for Sonar catch-up and the manual S-rank feed",
            ExternalPlugin.Sonar when settings.UseSonarCatchUp => "Required for Sonar catch-up",
            ExternalPlugin.Sonar when settings.SonarManualFeed => "Required for the manual Sonar feed",
            ExternalPlugin.HuntAlerts when settings.IsAutoJoinActive() => "Required for automatic announcements",
            _ => null
        };
    }
}
