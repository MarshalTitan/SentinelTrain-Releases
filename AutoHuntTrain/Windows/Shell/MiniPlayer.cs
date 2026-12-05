using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Core.Tasks;
using AutoHuntTrain.Windows.Components;
using AutoHuntTrain.Windows.Sections;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Glasswork.Backend;
using System.Numerics;

namespace AutoHuntTrain.Windows.Shell;

internal static class MiniPlayer
{
    private const float PadX = 18f;
    private const float PadY = 14f;
    private const float LineGap = 2f;
    private const float ButtonGap = 8f;
    private const float BarWidth = 160f;
    private const float BarHeight = 8f;
    private const float CreditedGap = 12f;

    private static readonly string playGlyph = FontAwesomeIcon.Play.ToIconString();
    private static readonly string pauseGlyph = FontAwesomeIcon.Pause.ToIconString();
    private static readonly string stopGlyph = FontAwesomeIcon.Stop.ToIconString();

    // Tall enough for the buttons and for the phase and detail lines at the current font sizes.
    public static float Height()
    {
        var scale = ImGuiHelpers.GlobalScale;
        float captionLine;
        using (Fonts.PushCaption())
        {
            captionLine = ImGui.GetTextLineHeight();
        }

        var lines = captionLine + LineGap * scale + ImGui.GetTextLineHeight();
        return MathF.Max(GlassworkSizes.HitHeight(ButtonSize.Regular), lines) + PadY * 2f * scale;
    }

    public static bool Draw(Plugin plugin, Vector2 size, float windowRounding)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var origin = ImGui.GetCursorScreenPos();
        var end = origin + size;
        var drawList = ImGui.GetWindowDrawList();
        var controller = plugin.Controller;
        var info = ReadyState.Resolve(controller);

        Dock.Background(drawList, origin, end, windowRounding);

        var padX = PadX * scale;
        var buttonSize = GlassworkSizes.Height(ButtonSize.Regular);
        var buttonsWidth = buttonSize * 2f + ButtonGap * scale;
        ImGui.SetCursorScreenPos(origin);
        var hit = Hit.Area("##aht_mini_open", new Vector2(size.X - padX - buttonsWidth - 8f * scale, size.Y));
        var hover = Motion.Hover(Motion.Key("##aht_mini_open"), hit.Hovered);
        if (hover > 0.01f)
        {
            Paint.Fill(drawList, origin, end, Styling.WithAlpha(Styling.Surface2, 0.35f * hover), windowRounding, ImDrawFlags.RoundCornersBottom);
        }

        var midY = origin.Y + size.Y * 0.5f;
        var dotColor = controller.Paused ? info.Accent : Styling.PulseColor(info.Accent, info.AccentSoft, Styling.PulseMedium);
        Paint.Dot(drawList, new Vector2(origin.X + padX + 4f * scale, midY), 4f * scale, dotColor);

        var barWidth = BarWidth * scale;
        var barRight = end.X - padX - buttonsWidth - 16f * scale;
        var barX = barRight - barWidth;
        var barOrigin = new Vector2(barX, midY - BarHeight * scale * 0.5f);
        if (controller.Paused)
        {
            Paint.Bar(drawList, barOrigin, barWidth, BarHeight * scale, 0f, info.Accent);
        }
        else
        {
            Paint.IndeterminateBar(drawList, barOrigin, barWidth, BarHeight * scale, info.Accent);
        }

        var textX = origin.X + padX + 22f * scale;
        var phase = controller.Paused ? Loc.T(L.Run.PhasePaused) : ReadyState.ActivityLabel(controller);
        var textRight = barX - 16f * scale;
        var lineHeight = ImGui.GetTextLineHeight();
        var gap = LineGap * scale;
        Vector2 phaseSize;
        float top;
        using (Fonts.PushCaption())
        {
            var phaseText = TextDraw.Truncate(TextDraw.Upper(phase), textRight - textX);
            phaseSize = new Vector2(TextDraw.Measure(phaseText).X, ImGui.GetTextLineHeight());
            top = midY - (phaseSize.Y + gap + lineHeight) * 0.5f;
            TextDraw.At(phaseText, new Vector2(textX, top), info.AccentSoft);
        }

        DrawCredited(controller, textX + phaseSize.X + CreditedGap * scale, textRight, top, phaseSize.Y);
        var detail = ReadyState.ActivityDetail(controller);
        TextDraw.At(TextDraw.Truncate(detail, textRight - textX), new Vector2(textX, top + phaseSize.Y + gap), Styling.TextStrong);

        var resumeBlocked = controller.Paused && controller.PauseReason == PauseReason.InContent;
        var buttonTop = midY - GlassworkSizes.HitHeight(ButtonSize.Regular) * 0.5f;
        ImGui.SetCursorScreenPos(new Vector2(end.X - padX - buttonSize * 2f - ButtonGap * scale, buttonTop));
        ImGui.BeginDisabled(resumeBlocked);
        var pauseClicked = Gw.IconButton(controller.Paused ? playGlyph : pauseGlyph, ButtonStyle.Plain, ButtonSize.Regular,
            resumeBlocked ? Loc.T(L.Shell.ResumeBlocked) : controller.Paused ? Loc.T(L.Common.Resume) : Loc.T(L.Common.Pause),
            Styling.ToGlasswork(controller.Paused ? Styling.AccentMintSoft : Styling.AccentAmberSoft));
        ImGui.EndDisabled();
        if (pauseClicked && !resumeBlocked)
        {
            controller.TogglePause();
        }

        ImGui.SetCursorScreenPos(new Vector2(end.X - padX - buttonSize, buttonTop));
        if (Gw.IconButton(stopGlyph, ButtonStyle.Destructive, ButtonSize.Regular, Loc.T(L.Common.StopRun)))
        {
            controller.StopByPlayer();
        }

        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(size);
        return hit.Clicked;
    }

    // The credited tally ends the phase line, right-aligned, when it fits beside the phase.
    private static void DrawCredited(AutoHuntController controller, float leftX, float rightX, float top, float lineHeight)
    {
        var text = CreditedLine.Get(controller.Progress);
        using (Fonts.PushCaption())
        {
            var textSize = TextDraw.Measure(text);
            if (leftX + textSize.X > rightX)
            {
                return;
            }

            TextDraw.At(text, new Vector2(rightX - textSize.X, top + (lineHeight - textSize.Y) * 0.5f), Styling.TextMuted);
        }
    }
}
