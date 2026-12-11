using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Windows.Sections;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Glasswork;
using Glasswork.Backend;
using System.Numerics;
using SentinelCore.UI;

namespace AutoHuntTrain.Windows.Shell;

internal static class HeaderBar
{
    private const string Title = "Sentinel Train";
    private const float PadX = 16f;
    private const float IconBox = 26f;
    private const float ButtonGap = 6f;
    private const int ButtonCount = 2;
    private const float CompactBarWidth = 90f;
    private const float MinimumPillRoom = 80f;

    private const float OpacityGap = 8f;
    private static float OpacityWidth => 76f * ImGuiHelpers.GlobalScale;

    public const float MinimumWidth = 390f;

    private static readonly string closeGlyph = FontAwesomeIcon.Times.ToIconString();
    private static readonly string minimizeGlyph = FontAwesomeIcon.ChevronDown.ToIconString();
    private static readonly string restoreGlyph = FontAwesomeIcon.ChevronUp.ToIconString();
    private static float pillHeight = 24f;

    public static float ButtonsWidth() => GlassworkSizes.Height(ButtonSize.Regular) * ButtonCount + ButtonGap * (ButtonCount - 1) * ImGuiHelpers.GlobalScale;

    public static bool HandleDrag(Vector2 windowPos, float width, float height)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var dragWidth = width - PadX * scale - ButtonsWidth() - OpacityWidth - 2f * OpacityGap * scale;
        ImGui.SetCursorScreenPos(windowPos);
        ImGui.InvisibleButton("##aht_drag", new Vector2(MathF.Max(1f, dragWidth), height));
        var doubleClicked = ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);
        if (!ImGui.IsItemActive())
        {
            return doubleClicked;
        }

        var delta = ImGui.GetIO().MouseDelta;
        if (delta != Vector2.Zero)
        {
            ImGui.SetWindowPos(ImGui.GetWindowPos() + delta, ImGuiCond.Always);
        }

        return doubleClicked;
    }

    public static void Draw(AppWindow window, Plugin plugin, Vector2 origin, float width, float height, float windowRounding, bool compact)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var drawList = ImGui.GetWindowDrawList();
        var end = origin + new Vector2(width, height);
        var padX = PadX * scale;
        var midY = origin.Y + height * 0.5f;

        Dock.Bar(drawList, origin, end, new Corners(windowRounding, windowRounding, compact ? windowRounding : 0f, compact ? windowRounding : 0f));
        if (!compact)
        {
            Paint.Hairline(drawList, new Vector2(origin.X, end.Y - 0.5f), new Vector2(end.X, end.Y - 0.5f));
        }

        var iconBox = IconBox * scale;
        var iconMin = new Vector2(origin.X + padX, midY - iconBox * 0.5f);
        AppIcon.Draw(drawList, iconMin, iconMin + new Vector2(iconBox, iconBox), 7f * scale);

        var buttonsLeft = end.X - padX - ButtonsWidth();
        var opacityLeft = buttonsLeft - OpacityWidth - OpacityGap * scale;
        var textRight = opacityLeft - OpacityGap * scale;
        var x = iconMin.X + iconBox + 12f * scale;
        using (Fonts.PushHeadline())
        {
            var titleSize = TextDraw.Measure(Title);
            if (x + titleSize.X <= textRight)
            {
                TextDraw.At(Title, new Vector2(x, midY - titleSize.Y * 0.5f), Styling.TextStrong);
                x += titleSize.X + 14f * scale;
            }
        }

        var info = ReadyState.Resolve(plugin.Controller);
        var pillEnd = DrawStatusPill(info, x, textRight, midY);
        if (pillEnd > x)
        {
            x = pillEnd + 14f * scale;
        }

        if (compact)
        {
            DrawCompactInfo(plugin, info, x, textRight, midY);
        }

        else if (x < textRight)
        {
            var page = NavRail.Label(window.Current);
            var size = TextDraw.Measure(page);
            if (x + size.X <= textRight)
                TextDraw.At(page, new Vector2(x, midY - size.Y * 0.5f), Styling.TextSecondary);
        }

        var config = plugin.Configuration;
        ImGui.SetCursorScreenPos(new Vector2(opacityLeft, midY - ImGui.GetTextLineHeight() * 0.5f - 2f * scale));
        new SentinelWindowOpacity(config.WindowOpacity, value => config.WindowOpacity = value, config.Save).Draw(OpacityWidth, scale);
        DrawButtons(window, end, midY, compact);
    }

    private static void DrawButtons(AppWindow window, Vector2 end, float midY, bool compact)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var padX = PadX * scale;
        var buttonSize = GlassworkSizes.Height(ButtonSize.Regular);
        var stride = buttonSize + ButtonGap * scale;
        var top = midY - GlassworkSizes.HitHeight(ButtonSize.Regular) * 0.5f;

        ImGui.SetCursorScreenPos(new Vector2(end.X - padX - buttonSize, top));
        if (Gw.IconButton(closeGlyph, ButtonStyle.Plain, ButtonSize.Regular, Loc.T(L.Common.Close)))
        {
            window.IsOpen = false;
        }

        ImGui.SetCursorScreenPos(new Vector2(end.X - padX - buttonSize - stride, top));
        if (Gw.IconButton(compact ? restoreGlyph : minimizeGlyph, ButtonStyle.Plain, ButtonSize.Regular,
                compact ? Loc.T(L.Shell.Restore) : Loc.T(L.Shell.Minimize)))
        {
            window.ToggleCompact();
        }
    }

    // The badge is centred on the bar from its height last frame; it cannot be measured before it is drawn.
    private static float DrawStatusPill(ReadyState.Info info, float x, float rightLimit, float midY)
    {
        if (rightLimit - x < MinimumPillRoom * ImGuiHelpers.GlobalScale)
        {
            return x;
        }

        ImGui.SetCursorScreenPos(new Vector2(x, midY - pillHeight * 0.5f));
        Gw.Badge(ReadyState.ShortLabel(info.Kind), Styling.ToGlasswork(info.Accent));
        pillHeight = ImGui.GetItemRectSize().Y;
        return ImGui.GetItemRectMax().X;
    }

    private static void DrawCompactInfo(Plugin plugin, ReadyState.Info info, float x, float rightX, float midY)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var controller = plugin.Controller;
        if (rightX - x < CompactBarWidth * scale)
        {
            return;
        }

        if (!controller.Running)
        {
            return;
        }

        var drawList = ImGui.GetWindowDrawList();
        var barWidth = CompactBarWidth * scale;
        var barX = rightX - barWidth;
        var barHeight = 6f * scale;
        var barOrigin = new Vector2(barX, midY - barHeight * 0.5f);
        if (controller.Paused)
        {
            Paint.Bar(drawList, barOrigin, barWidth, barHeight, 0f, info.Accent);
        }
        else
        {
            Paint.IndeterminateBar(drawList, barOrigin, barWidth, barHeight, info.Accent);
        }

        var textWidth = barX - 12f * scale - x;
        if (textWidth <= 0f)
        {
            return;
        }

        var phase = controller.Paused ? Loc.T(L.Run.PhasePaused) : ReadyState.ActivityLabel(controller);
        var credited = CreditedLine.Get(controller.Progress);
        var detail = ReadyState.ActivityDetail(controller);
        using (Fonts.PushCaption())
        {
            var phaseText = TextDraw.Truncate(phase, textWidth);
            var phaseSize = TextDraw.Measure(phaseText);
            var textY = midY - phaseSize.Y * 0.5f;
            TextDraw.At(phaseText, new Vector2(x, textY), Styling.TextSecondary);
            var creditedX = x + phaseSize.X;
            TextDraw.Trailing(credited, creditedX, x + textWidth, textY, Styling.TextSecondary);
            TextDraw.Trailing(detail, creditedX + TextDraw.TrailingWidth(credited), x + textWidth, textY, Styling.TextSecondary);
        }
    }
}
