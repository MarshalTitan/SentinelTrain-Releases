using AutoHuntTrain.Core;
using AutoHuntTrain.Core.Debug;
using AutoHuntTrain.Core.Conducting;
using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Game;
using AutoHuntTrain.Core.Game.Watchers;
using AutoHuntTrain.Core.Kills;
using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Core.Stats;
using AutoHuntTrain.Core.Tasks;
using AutoHuntTrain.Core.Train;
using AutoHuntTrain.Windows;
using AutoHuntTrain.Windows.Shell;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.IoC;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using ECommons;
using ECommons.DalamudServices;
using Glasswork.Dalamud;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using SentinelCore.Diagnostics;
using Appearance = SentinelCore.UI.Appearance;

namespace AutoHuntTrain;

public sealed class Plugin : IDalamudPlugin
{
    private const string GotoSubcommand = "goto";
    private const string ConductorSubcommand = "conductor";
    private const string SnoozeSubcommand = "snooze";
    private const string InjectSubcommand = "inject";
    private const string NavmeshIpcProviderMarker = "Navmesh.IPCProvider";
    private const uint OpenTrainLinkCommandId = 1;
    // A train's details link carries its announcement id as this plus the id, since a link hands its handler nothing else.
    private const uint TrainDetailsLinkBase = 1_000;

    [PluginService]
    internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;

    [PluginService]
    internal static ICommandManager CommandManager { get; private set; } = null!;

    internal static Plugin Instance { get; private set; } = null!;

    internal static KillLedger Kills { get; private set; } = null!;

    // Only allowlisted transitions leave this plugin. Never pass a conductor, chat, location or target.
    private readonly SentinelCore.UI.SentinelSignals signals;
    private readonly IDisposable appearance;
    private SentinelCore.UI.ThemeSpec? appliedAppearance;
    internal static void Signal(SignalKind kind) => Instance?.signals?.Emit(kind);

    internal Configuration Configuration { get; }
    private readonly Core.Ipc.WorkflowCoordination workflowCoordination;
    internal WindowSystem WindowSystem { get; } = new("SentinelTrain");
    internal RunHistory History { get; }
    internal HuntMountProgress MountProgress { get; }
    internal AutoHuntController Controller { get; }
    internal ConductorBoard ConductorBoard { get; }
    internal FlagListener Flags { get; }
    internal ARankMonitor ARanks { get; }
    internal FeedListener Feed { get; }
    internal TrainNotifier Notifier { get; }
    internal TrainChatAlert ChatAlert { get; }
    internal PartyFinderOpener PartyFinder { get; } = new();
    internal PartyFinderListing PartyFinderListing { get; }
    internal DalamudLinkPayload OpenTrainLink { get; }
    internal GlassworkHost GlassworkHost { get; }

    private readonly FrameworkUpdates updates;
    private readonly DutyWatcher dutyWatcher;
    private readonly GmAlertWatcher gmAlertWatcher;
    private readonly PartyInviteWatcher partyInviteWatcher;
    private readonly TeleportOfferWatcher teleportOfferWatcher;
    private readonly AppWindow appWindow;
    private readonly NavArrowWindow navArrowWindow = new();
    private readonly CommandInfo primaryCommand;
    private readonly CommandInfo aliasCommand;
    private readonly Action<uint, SeString> onTrainDetailsLink;
    private int lastLinkedTrainId;

    public Plugin()
    {
        Instance = this;
        signals = new(PluginInterface, SignalSource.Train);

        ECommonsMain.Init(PluginInterface, this);
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? Configuration.CreateFresh();
        if (Configuration.Migrate())
        {
            Configuration.Save();
        }

        OpenTrainLink = Svc.Chat.AddChatLinkHandler(OpenTrainLinkCommandId, OnOpenTrainLink);
        History = new RunHistory();
        MountProgress = new HuntMountProgress(History);
        Controller = new AutoHuntController();
        Flags = new FlagListener();
        Feed = new FeedListener();
        ARanks = new ARankMonitor();
        Notifier = new TrainNotifier(Feed);
        ChatAlert = new TrainChatAlert(Feed);
        onTrainDetailsLink = OnTrainDetailsLink;
        dutyWatcher = new DutyWatcher();
        gmAlertWatcher = new GmAlertWatcher();
        partyInviteWatcher = new PartyInviteWatcher();
        teleportOfferWatcher = new TeleportOfferWatcher();
        PartyFinderListing = new PartyFinderListing();
        Kills = new KillLedger();

        InitializeLocalization();
        ConductorBoard = new ConductorBoard(PluginInterface.GetPluginConfigDirectory())
        {
            AcquisitionAllowed = () => !Controller.Running && !Controller.Settling && !Controller.SpendingBreak
                && !PartyFinderListing.Busy && Configuration.PendingJourney is null && Configuration.PendingRide is null
                && ConductorReadiness.KnownIdle(),
        };
        Flags.Posted += Controller.NoteSpendingFlag;
        workflowCoordination = new Core.Ipc.WorkflowCoordination(this);
        appearance = Appearance.Attach(PluginInterface, "SentinelTrain");
        Fonts.Initialize(PluginInterface.UiBuilder, PluginDirectory, ThemeTextScale);
        GlassworkHost = new GlassworkHost(PluginInterface, Svc.Log);
        GlassworkHost.Glass.PointerLight = false;
        // Every Grindless plugin hosts its own Glasswork, so a shared Ctrl+Shift+I would open one inspector per plugin.
        GlassworkHost.Inspector.Hotkey = ImGuiKey.None;
        Fonts.ShareWith(GlassworkHost.Fonts, PluginDirectory);
        ApplyTheme();
        appWindow = new AppWindow(this) { DesignFonts = new(PluginInterface) };
        WindowSystem.AddWindow(appWindow);
        WindowSystem.AddWindow(navArrowWindow);

        primaryCommand = new CommandInfo(OnCommand) { HelpMessage = Loc.T(L.Plugin.CommandHelp) };
        aliasCommand = new CommandInfo(OnCommand) { HelpMessage = Loc.T(L.Plugin.CommandHelpAlias) };
        CommandManager.AddHandler(AhtConstants.PrimaryCommand, primaryCommand);
        CommandManager.AddHandler(AhtConstants.AliasCommand, aliasCommand);

        PluginInterface.UiBuilder.Draw += OnDraw;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;

        updates = new FrameworkUpdates(OnLoginReady, OnFrameworkUpdate);
        Svc.ClientState.Logout += OnLogout;
    }

    private static string PluginDirectory => PluginInterface.AssemblyLocation.DirectoryName ?? string.Empty;

    public void Dispose()
    {
        updates.Dispose();
        Svc.ClientState.Logout -= OnLogout;
        ConductorBoard.Dispose();
        Flags.Posted -= Controller.NoteSpendingFlag;
        Controller.Stop();
        PartyFinderListing.Dispose();
        Core.Ipc.DodgeTuning.Release();
        Core.Ipc.PresetMovementPark.Release();
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;

        PluginInterface.UiBuilder.Draw -= OnDraw;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        Configuration.SaveIfPending();

        WindowSystem.RemoveAllWindows();
        appearance.Dispose();
        appWindow.Dispose();
        GlassworkHost.Dispose();
        Fonts.Dispose();

        CommandManager.RemoveHandler(AhtConstants.PrimaryCommand);
        CommandManager.RemoveHandler(AhtConstants.AliasCommand);

        Svc.Chat.RemoveChatLinkHandler();
        dutyWatcher.Dispose();
        gmAlertWatcher.Dispose();
        partyInviteWatcher.Dispose();
        teleportOfferWatcher.Dispose();
        Notifier.Dispose();
        ChatAlert.Dispose();
        ARanks.Dispose();
        Feed.Dispose();
        Flags.Dispose();
        Kills.Dispose();
        workflowCoordination.Dispose();
        signals.Dispose();

        Automation.Instance.Stop();
        ECommonsMain.Dispose();
    }

    private float ThemeTextScale => Appearance.Managed ? Appearance.Current.TextScale :
        Configuration.Theme == Themes.ObsidianId ? Configuration.Design.TextScale : 1f;

    public void ApplyTheme()
    {
        Fonts.SetTextScale(ThemeTextScale);
        Themes.Apply(GlassworkHost, Configuration.Theme, Configuration.LightTheme);
        appliedAppearance = Appearance.Managed ? Appearance.Current : null;
    }

    public void OnLanguageChanged()
    {
        primaryCommand.HelpMessage = Loc.T(L.Plugin.CommandHelp);
        aliasCommand.HelpMessage = Loc.T(L.Plugin.CommandHelpAlias);
    }

    public void ToggleMainUi() => appWindow.Toggle();

    public void ToggleConfigUi() => appWindow.TogglePage(AppWindow.Page.Settings);

    public void ToggleAboutUi() => appWindow.TogglePage(AppWindow.Page.About);

    public void ToggleDependenciesUi() => appWindow.TogglePage(AppWindow.Page.Plugins);

    public void ToggleHistoryUi() => appWindow.TogglePage(AppWindow.Page.History);

    public void ToggleLogUi() => appWindow.TogglePage(AppWindow.Page.Log);

    public void ToggleChangelogUi() => appWindow.TogglePage(AppWindow.Page.Changelog);

    public void ShowTrainPage() => appWindow.Show(AppWindow.Page.Train);

    public void ShowTrainDetails(int announcementId) => appWindow.ShowTrainDetails(announcementId);

    private void OnCommand(string command, string args)
    {
        var trimmed = args.Trim();
        if (trimmed.Equals("config", StringComparison.OrdinalIgnoreCase))
        {
            ToggleConfigUi();
        }
        else if (trimmed.Equals("diagnostic", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("diagnostics", StringComparison.OrdinalIgnoreCase))
        {
            Core.CommunityDiagnostics.Dump();
        }
        else if (trimmed.Equals("about", StringComparison.OrdinalIgnoreCase))
        {
            ToggleAboutUi();
        }
        else if (trimmed.Equals("deps", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("dependencies", StringComparison.OrdinalIgnoreCase))
        {
            ToggleDependenciesUi();
        }
        else if (trimmed.Equals("stats", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("history", StringComparison.OrdinalIgnoreCase))
        {
            ToggleHistoryUi();
        }
        else if (trimmed.Equals("log", StringComparison.OrdinalIgnoreCase))
        {
            ToggleLogUi();
        }
        else if (trimmed.Equals("changelog", StringComparison.OrdinalIgnoreCase))
        {
            ToggleChangelogUi();
        }
        else if (trimmed.Equals("pause", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("resume", StringComparison.OrdinalIgnoreCase))
        {
            Controller.TogglePause();
        }
        else if (trimmed.Equals("target", StringComparison.OrdinalIgnoreCase))
        {
            TargetDumper.Dump();
        }
        else if (trimmed.Equals("marks", StringComparison.OrdinalIgnoreCase))
        {
            HuntMarkDumper.Dump();
        }
        else if (HasSubcommand(trimmed, GotoSubcommand))
        {
            AutoGoto.HandleCommand(trimmed[GotoSubcommand.Length..].Trim(), Controller.Running);
        }
        else if (HasSubcommand(trimmed, ConductorSubcommand))
        {
            Conductor.HandleCommand(trimmed[ConductorSubcommand.Length..].Trim());
        }
        else if (HasSubcommand(trimmed, SnoozeSubcommand))
        {
            Snooze.HandleCommand(trimmed[SnoozeSubcommand.Length..].Trim());
        }
        else if (HasSubcommand(trimmed, InjectSubcommand))
        {
            FeedInjector.HandleCommand(trimmed[InjectSubcommand.Length..].Trim(), Feed);
        }
        else
        {
            ToggleMainUi();
        }
    }

    // A train's link is registered with its chat line. Ids only grow, so a train is linked once; asked again, the
    // Train page link stands in rather than registering the same id twice.
    internal DalamudLinkPayload TrainDetailsLink(int announcementId)
    {
        if (announcementId <= lastLinkedTrainId)
        {
            return OpenTrainLink;
        }

        lastLinkedTrainId = announcementId;
        return Svc.Chat.AddChatLinkHandler(TrainDetailsLinkBase + (uint)announcementId, onTrainDetailsLink);
    }

    private void OnOpenTrainLink(uint commandId, SeString message) => ShowTrainPage();

    // A train that has left the feed since its line was written opens the Train page instead.
    private void OnTrainDetailsLink(uint commandId, SeString message)
    {
        var announcementId = (int)(commandId - TrainDetailsLinkBase);
        if (Feed.TryFind(announcementId, out _))
        {
            ShowTrainDetails(announcementId);
            return;
        }

        ShowTrainPage();
    }

    // Glasswork's widgets read the frame the host opens, so every window draws between its begin and end.
    private void OnDraw()
    {
        // Glasswork caches its Look. Rebuild only on a committed IPC change.
        if (!ReferenceEquals(appliedAppearance, Appearance.Managed ? Appearance.Current : null))
            ApplyTheme();
        Themes.SyncTextScale(GlassworkHost);
        GlassworkHost.BeginFrame();
        WindowSystem.Draw();
        GlassworkHost.EndFrame();
        Configuration.FlushPendingSave();
    }

    private void OnFrameworkUpdate()
    {
        Feed.Tick();
        Notifier.Tick();
        PartyFinder.Tick();
        PartyFinderListing.Tick();
        ConductorBoard.Tick();
        Controller.Tick();
        Controller.SessionSnapshot?.Measure();
        MountProgress.Tick();
    }

    private static bool HasSubcommand(string arguments, string subcommand)
        => arguments.StartsWith(subcommand, StringComparison.OrdinalIgnoreCase)
        && (arguments.Length == subcommand.Length || char.IsWhiteSpace(arguments[subcommand.Length]));

    // The navmesh plugin answers pathfind IPC on fire-and-forget tasks this plugin never gets a handle to. When one
    // faults, typically a query issued while the zone mesh is still building, the finalizer would rethrow it as noise.
    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs eventArgs)
    {
        if (eventArgs.Observed)
        {
            return;
        }

        if (!eventArgs.Exception.ToString().Contains(NavmeshIpcProviderMarker, StringComparison.Ordinal))
        {
            return;
        }

        eventArgs.SetObserved();
        RunLog.Debug($"Observed a navmesh IPC task fault: {eventArgs.Exception.GetBaseException().Message}");
    }

    private void InitializeLocalization()
    {
        var directory = Path.Combine(PluginDirectory, "Localization");
        if (string.IsNullOrEmpty(Configuration.Language))
        {
            Configuration.Language = DetectLanguage();
            Configuration.Save();
        }

        Loc.Initialize(Configuration.Language, directory);
    }

    private static string DetectLanguage()
    {
        var dalamudLanguage = PluginInterface.UiLanguage;
        if (Languages.IsKnown(dalamudLanguage))
        {
            return Languages.Resolve(dalamudLanguage).Code;
        }

        switch (Svc.ClientState.ClientLanguage)
        {
            case Dalamud.Game.ClientLanguage.German: return Languages.German.Code;
            case Dalamud.Game.ClientLanguage.French: return Languages.French.Code;
            case Dalamud.Game.ClientLanguage.Japanese: return Languages.Japanese.Code;
        }

        var osLanguage = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName;
        return Languages.IsKnown(osLanguage) ? Languages.Resolve(osLanguage).Code : Languages.English.Code;
    }

    private void OnLoginReady(ulong characterId)
    {
        Controller.CheckLoginOwner(characterId);
        ResumePendingTravel();
        if (!Configuration.AutoShowOnLogin)
        {
            return;
        }

        appWindow.Show(AppWindow.Page.Train);
    }

    private void OnLogout(int type, int code)
    {
        updates.Reset();
        ConductorBoard.Stop();
        Flags.Reset();
        Controller.OnCharacterLogout();
    }

    // A data center transfer logs the character out; when the task did not live through that, what it wrote first
    // picks it up here: the whole ride when a ride made the transfer, else the journey alone. A task that did live
    // through it keeps the ride and the journey for itself.
    private void ResumePendingTravel()
    {
        if (Configuration.PendingRide is null && Configuration.PendingJourney is null)
        {
            return;
        }

        if (Controller.Running)
        {
            RunLog.Info("Travel is pending and a task is already running; leaving it to that task.");
            return;
        }

        if (!ResumePendingRide())
        {
            ResumePendingJourney();
        }
    }

    // A ride is rebuilt only while its journey is still pending: a ride saved without one had already arrived, and
    // a relog after that is the player's own, not the transfer's.
    private bool ResumePendingRide()
    {
        if (Configuration.PendingRide is not { } ride)
        {
            return false;
        }

        if (Configuration.PendingJourney is not { ReturnTrip: false } plan || !string.Equals(plan.World, ride.WorldName, StringComparison.OrdinalIgnoreCase))
        {
            RunLog.Info($"Dropping the saved ride to {ride.WorldName}: no journey to it is pending.");
            Configuration.ClearPendingRide();
            return false;
        }

        var now = DateTime.UtcNow;
        if (TrainOrder.CanResume(ride.SavedAtUtc, ride.StartAtUtc, now, ride.CharacterId, Svc.PlayerState.ContentId)
            && plan.CanResume(Svc.PlayerState.ContentId, now, withRide: true)
            && !DutyWatcher.InContent() && Controller.ResumeRide(ride))
        {
            RunLog.Info($"Resuming the ride to {ride.WorldName} after login.");
            return true;
        }

        // The matching journey was created by this ride. Never resume it on its own.
        RunLog.Info($"Discarding expired, unowned or unavailable train transfer to {ride.WorldName}.");
        Configuration.ClearPendingJourney();
        Configuration.ClearPendingRide();
        return true;
    }

    private void ResumePendingJourney()
    {
        if (Configuration.PendingJourney is not { } plan)
        {
            return;
        }

        if (!plan.CanResume(Svc.PlayerState.ContentId, DateTime.UtcNow, withRide: false)
            || DutyWatcher.InContent() || !Core.Ipc.NativeWorkflowPeers.Idle())
        {
            RunLog.Info("Discarding an expired, unowned, incomplete or blocked journey.");
            Configuration.ClearPendingJourney();
            return;
        }

        RunLog.Info($"Resuming the journey to {plan.World} after login.");
        AutoJourney.Resume(plan);
    }
}
