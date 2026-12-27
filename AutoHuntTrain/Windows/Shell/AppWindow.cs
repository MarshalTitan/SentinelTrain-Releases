using AutoHuntTrain.Core;
using AutoHuntTrain.Core.External;
using AutoHuntTrain.Windows.Pages;
using AutoHuntTrain.Windows.Sections;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using System.Numerics;
using SentinelCore.UI;

namespace AutoHuntTrain.Windows.Shell;

public sealed class AppWindow : Window, IDisposable
{
    public enum Page { Train, Settings, History, Plugins, Log, Changelog, About }

    private const float PageRevealMs = 260f;
    private const float PageSlide = 12f;
    private const float CollapseMs = 280f;
    private const float GripSize = 12f;
    private const float GripInset = 4f;
    private const float MinimumBodyHeight = 260f;
    private const ImGuiWindowFlags BaseFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse;

    private static readonly Vector2 DefaultSize = new(1040, 780);
    private static readonly Vector2 Unbounded = new(float.MaxValue, float.MaxValue);
    private static readonly WindowSizeConstraints CompactConstraints = new()
    {
        MinimumSize = new Vector2(HeaderBar.MinimumWidth, Layout.HeaderHeight),
        MaximumSize = Unbounded,
    };
    private static readonly WindowSizeConstraints ExpandedConstraints = new()
    {
        MinimumSize = new Vector2(HeaderBar.MinimumWidth, Layout.HeaderHeight + Layout.DockHeight + MinimumBodyHeight),
        MaximumSize = Unbounded,
    };

    private static readonly ObsidianIcon[] PageIcons =
    [
        ObsidianIcon.Train, ObsidianIcon.Tune, ObsidianIcon.History, ObsidianIcon.Plug,
        ObsidianIcon.List, ObsidianIcon.Book, ObsidianIcon.Crest
    ];
    private readonly ObsidianPage[] navigation = new ObsidianPage[PageIcons.Length];
    private bool obsidian;
    private ObsidianStyle.Scope designScope;
    public ObsidianFonts? DesignFonts { get; init; }

    private readonly Plugin plugin;
    private readonly TrainPage trainPage = new();
    private readonly SettingsPage settingsPage = new();
    private readonly HistoryPage historyPage = new();
    private readonly PluginsPage pluginsPage = new();
    private readonly LogPage logPage = new();
    private readonly ChangelogPage changelogPage = new();
    private readonly AboutPage aboutPage = new();

    private Page page = Page.Train;
    private long pageShownTick = Environment.TickCount64;
    private bool resetScroll;

    private bool compact;
    private float collapse;
    private float collapseFrom;
    private long collapseTick;
    private bool sizeDriven;
    private Vector2 expandedSize = DefaultSize;
    private IDisposable? chrome;
    private IDisposable? bodyFont;

    public AppWindow(Plugin plugin) : base("Sentinel Train###SentinelTrainMain", BaseFlags)
    {
        this.plugin = plugin;
        Size = DefaultSize;
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = ExpandedConstraints;
        AllowPinning = false;
        AllowClickthrough = false;
    }

    public Page Current => page;

    public bool Compact => compact;

    public void Dispose()
    {
        pluginsPage.Dispose();
        DesignFonts?.Dispose();
    }

    public void Show(Page target)
    {
        if (page != target)
        {
            page = target;
            pageShownTick = Environment.TickCount64;
            resetScroll = true;
        }

        if (compact) ToggleCompact();
        IsOpen = true;
    }

    public void ShowTrainDetails(int announcementId)
    {
        trainPage.ShowDetails(announcementId);
        Show(Page.Train);
    }

    public void TogglePage(Page target)
    {
        if (IsOpen && page == target && !compact) IsOpen = false;
        else Show(target);
    }

    public void ToggleCompact()
    {
        compact = !compact;
        collapseFrom = collapse;
        collapseTick = Environment.TickCount64;
    }

    public override void OnOpen() => pageShownTick = Environment.TickCount64;

    public override void PreDraw()
    {
        obsidian = Themes.Effective(plugin.Configuration.Theme) == Themes.ObsidianId;
        chrome = Styling.PushChrome(Vector2.Zero);
        if (obsidian) designScope = ObsidianStyle.Push(plugin.Configuration.Design, DesignFonts);
        bodyFont = Fonts.PushBody();
        AdvanceCollapse();
        var alpha = SentinelWindowOpacity.Normalize(Appearance.Backdrop(plugin.Configuration.WindowOpacity));
        if ((!obsidian || compact) && alpha < 1f) ImGui.SetNextWindowBgAlpha(Styling.WindowBg.W * alpha);

        var wasSizeDriven = sizeDriven;
        sizeDriven = compact || collapse > 0f;
        Flags = sizeDriven ? BaseFlags | ImGuiWindowFlags.NoResize : BaseFlags;
        if (obsidian && !sizeDriven) Flags |= ImGuiWindowFlags.NoBackground;
        SizeConstraints = sizeDriven ? CompactConstraints : ExpandedConstraints;

        if (!plugin.Configuration.DragWindowFromAnywhere)
        {
            Flags |= ImGuiWindowFlags.NoMove;
        }

        if (sizeDriven)
        {
            var height = expandedSize.Y + (Layout.HeaderHeight - expandedSize.Y) * collapse;
            Size = new Vector2(expandedSize.X, height);
            SizeCondition = ImGuiCond.Always;
            return;
        }

        if (wasSizeDriven)
        {
            Size = expandedSize;
            SizeCondition = ImGuiCond.Always;
            return;
        }

        if (obsidian)
            Size = Vector2.Clamp(ImGui.GetIO().DisplaySize / ImGuiHelpers.GlobalScale - new Vector2(32),
                ExpandedConstraints.MinimumSize, DefaultSize);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private void AdvanceCollapse()
    {
        var target = compact ? 1f : 0f;
        if (obsidian || Motion.Reduced)
        {
            collapse = target;
            return;
        }

        var span = MathF.Abs(target - collapseFrom);
        if (span <= 0.0001f)
        {
            collapse = target;
            return;
        }

        var elapsed = (Environment.TickCount64 - collapseTick) / (CollapseMs * span);
        var t = Math.Clamp(elapsed, 0f, 1f);
        collapse = collapseFrom + (target - collapseFrom) * Motion.EaseInOutCubic(t);
    }

    public override void PostDraw()
    {
        bodyFont?.Dispose();
        bodyFont = null;
        if (obsidian)
        {
            designScope.Dispose();
            designScope = default;
        }
        chrome?.Dispose();
        chrome = null;
    }

    public override void Draw()
    {
        var opacity = SentinelWindowOpacity.Normalize(Appearance.Backdrop(plugin.Configuration.WindowOpacity));
        if (obsidian && collapse < 0.999f)
        {
            DrawObsidian(opacity);
            return;
        }
        if (Themes.UsesGlass)
        {
            plugin.GlassworkHost.DrawWindowBackground(Styling.WindowRounding, Themes.GlassAmount * opacity, Themes.IsLight);
        }

        var scale = ImGuiHelpers.GlobalScale;
        var headerHeight = Layout.HeaderHeight * scale;
        var windowSize = ImGui.GetWindowSize();
        if (HeaderBar.HandleDrag(ImGui.GetWindowPos(), windowSize.X, headerHeight)) ToggleCompact();

        var windowPos = ImGui.GetWindowPos();
        var windowRounding = Styling.WindowRounding * scale;
        var dl = ImGui.GetWindowDrawList();

        if (collapse < 0.999f)
            Ambient.Draw(dl, windowPos, windowPos + windowSize, opacity);

        using var foreground = SentinelWindowOpacity.PushForeground(opacity);
        if (collapse >= 0.999f)
        {
            HeaderBar.Draw(this, plugin, windowPos, windowSize.X, headerHeight, windowRounding, compact: true);
            return;
        }

        if (!sizeDriven) expandedSize = windowSize / scale;

        HeaderBar.Draw(this, plugin, windowPos, windowSize.X, headerHeight, windowRounding, compact: false);

        using var bodyAlpha = ImRaii.PushStyle(ImGuiStyleVar.Alpha,
            ImGui.GetStyle().Alpha * MathF.Max(0.001f, 1f - collapse));
        DrawBody(windowPos, windowSize, headerHeight, windowRounding);
        if (!sizeDriven) DrawResizeGrip(dl, windowPos + windowSize);
    }

    private void DrawObsidian(float opacity)
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        expandedSize = ImGui.GetWindowSize() / scale;
        var info = ReadyState.Resolve(plugin.Controller);
        var state = ReadyState.ShortLabel(info.Kind);
        var color = info.Kind switch
        {
            ReadyState.Kind.SetupNeeded => Obsidian.Danger,
            ReadyState.Kind.Paused => Obsidian.Gold,
            _ => Obsidian.Mint
        };
        for (var i = 0; i < navigation.Length; i++)
        {
            var target = (Page)i;
            uint badge = target switch
            {
                Page.Plugins when !ExternalPlugins.AllRequiredReady() => Obsidian.Danger,
                Page.Train when plugin.Controller.Running => Obsidian.Mint,
                Page.Changelog when target != page && config.HasUnseenChangelog => Obsidian.Mint,
                Page.Log when target != page && RunLog.Unseen is { } level =>
                    level == RunLogLevel.Error ? Obsidian.Danger : Obsidian.Gold,
                _ => 0
            };
            navigation[i] = new(i, NavRail.Label(target), PageIcons[i], target == Page.Log) { BadgeColor = badge };
        }

        ObsidianWindow.Draw("Sentinel Train", scale, config.Design, new(opacity, value => config.WindowOpacity = value, config.Save),
            false, ToggleCompact, () => IsOpen = false, state, navigation, (int)page, next => Show((Page)next),
            [new(state, color, info.Detail)], DrawObsidianContent);
    }

    private void DrawObsidianContent(ObsidianCanvas canvas)
    {
        // Keep the active ride controls fixed and available on every page, outside the scrollable train list.
        var available = ImGui.GetContentRegionAvail();
        var scale = ImGuiHelpers.GlobalScale;
        var dock = page == Page.Train ? Layout.DockHeight * scale : plugin.Controller.Running ? MiniPlayer.Height() : 0;
        var origin = ImGui.GetCursorScreenPos();
        var height = Math.Max(1, available.Y - dock);
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(8f, 14f) * scale))
        using (var body = ImRaii.Child("##train_page", new Vector2(available.X, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (body) DrawPage();
        }
        if (dock <= 0f) return;
        ImGui.SetCursorScreenPos(origin + new Vector2(0, height));
        var dockSize = new Vector2(available.X, dock);
        if (page == Page.Train) ActionDock.Draw(plugin, dockSize, 12f * scale);
        else if (MiniPlayer.Draw(plugin, dockSize, 12f * scale)) Show(Page.Train);
    }

    private static void DrawResizeGrip(ImDrawListPtr dl, Vector2 corner)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var grip = GripSize * scale;
        var inset = GripInset * scale;
        var anchor = corner - new Vector2(inset, inset);
        var hovered = ImGui.IsMouseHoveringRect(corner - new Vector2(grip + inset, grip + inset), corner);
        var color = Paint.Col(Styling.WithAlpha(Styling.TextStrong, hovered ? 0.38f : 0.14f));
        for (var lineIndex = 1; lineIndex <= 3; lineIndex++)
        {
            var offset = lineIndex * grip / 3f;
            dl.AddLine(anchor - new Vector2(offset, 0f), anchor - new Vector2(0f, offset), color, 1.4f * scale);
        }
    }

    private void DrawBody(Vector2 windowPos, Vector2 windowSize, float headerHeight, float windowRounding)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var dl = ImGui.GetWindowDrawList();
        var running = plugin.Controller.Running;
        var dockHeight = page == Page.Train ? Layout.DockHeight * scale
            : running ? MiniPlayer.Height()
            : 0f;
        var railWidth = Layout.RailWidth * scale;
        var bodyTop = windowPos.Y + headerHeight;
        var bodyHeight = windowSize.Y - headerHeight - dockHeight;
        if (bodyHeight < 1f) return;

        ImGui.SetCursorScreenPos(new Vector2(windowPos.X, bodyTop));
        using (var rail = ImRaii.Child("##aht_rail", new Vector2(railWidth, bodyHeight), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (rail.Success && NavRail.Draw(page, plugin) is { } target) Show(target);
        }

        Paint.Hairline(dl, new Vector2(windowPos.X + railWidth, bodyTop + 10f * scale), new Vector2(windowPos.X + railWidth, bodyTop + bodyHeight - 10f * scale));

        ImGui.SetCursorScreenPos(new Vector2(windowPos.X + railWidth, bodyTop));
        var padding = Layout.ContentPadding * scale;
        var rightInset = Layout.ContentRightInset * scale;
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(padding, padding * 0.8f)))
        using (var content = ImRaii.Child("##aht_page", new Vector2(windowSize.X - railWidth - rightInset, bodyHeight), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (content) DrawPage();
        }

        if (dockHeight <= 0f) return;
        ImGui.SetCursorScreenPos(new Vector2(windowPos.X, windowPos.Y + windowSize.Y - dockHeight));
        var dockSize = new Vector2(windowSize.X, dockHeight);
        if (page == Page.Train) ActionDock.Draw(plugin, dockSize, windowRounding);
        else if (MiniPlayer.Draw(plugin, dockSize, windowRounding)) Show(Page.Train);
    }

    private void DrawPage()
    {
        if (resetScroll)
        {
            ImGui.SetScrollY(0f);
            resetScroll = false;
        }

        using var reveal = Motion.PushReveal(Motion.Reveal(pageShownTick, PageRevealMs), PageSlide);
        switch (page)
        {
            case Page.Train: trainPage.Draw(plugin, this); break;
            case Page.Settings: settingsPage.Draw(plugin); break;
            case Page.History: historyPage.Draw(plugin); break;
            case Page.Plugins: pluginsPage.Draw(); break;
            case Page.Log: logPage.Draw(); break;
            case Page.Changelog: changelogPage.Draw(plugin.Configuration, pageShownTick); break;
            case Page.About: aboutPage.Draw(pageShownTick); break;
        }
    }
}
