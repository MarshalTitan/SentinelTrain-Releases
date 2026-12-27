using AutoHuntTrain.Core;
using Glasswork;
using SentinelCore.UI;
using Glasswork.Dalamud;

namespace AutoHuntTrain.Windows;

internal readonly record struct ThemeChoice(string Id, string Name, Func<Look> Dark, Func<Look> Light);

// Sentinel Modern uses the shared palette. Existing Glasswork themes remain selectable.
internal static class Themes
{
    public const string ObsidianId = "sentinel-obsidian";
    public const string DefaultId = "sentinel-modern";
    public const string GlassworkUrl = "https://gitlab.com/grindless/ffxiv-glasswork";

    private const float RadiusSmall = 7f;
    private const float RadiusMedium = 10f;
    private const float RadiusLarge = 14f;
    private const float TextScaleTolerance = 0.001f;

    private static readonly ThemeChoice[] choices =
    [
        new(DefaultId, "Modern 2", () => SentinelModern(false), () => SentinelModern(true)),
        new("grindless", "Grindless", GrindlessDark, GrindlessLight),
        new("neutral", "Neutral", Look.NeutralDark, Look.NeutralLight),
        new("liquid", "Liquid", Look.Liquid, Look.LiquidLight),
        new("eorzea", "Eorzea", Look.Eorzea, Look.EorzeaLight),
        new("classic", "Classic", Look.Classic, Look.ClassicLight),
        new("clearBlue", "Clear Blue", Look.ClearBlue, Look.ClearBlueLight),
        new("clearGrey", "Clear Grey", Look.ClearGrey, Look.ClearGreyLight),
        new("clearGreen", "Clear Green", Look.ClearGreen, Look.ClearGreenLight),
        new("clearPink", "Clear Pink", Look.ClearPink, Look.ClearPinkLight),
        new("aurora", "Aurora", Look.Aurora, Look.AuroraLight),
        new("catppuccin", "Catppuccin", Look.Catppuccin, Look.CatppuccinLight),
        new("nord", "Nord", Look.Nord, Look.NordLight),
        new("minimal", "Minimal", Look.Minimal, Look.MinimalLight),
        new("retro", "Retro", Look.Retro, Look.RetroLight),
        new("highContrast", "High contrast", Look.HighContrast, Look.HighContrastLight),
        new(ObsidianId, "Modern 3 / Obsidian", ObsidianLook, ObsidianLook),
    ];

    private static readonly string[] names = BuildNames();

    public static ReadOnlySpan<string> Names => names;

    public static bool UsesGlass { get; private set; }

    public static float GlassAmount { get; private set; }

    public static bool IsLight { get; private set; }

    public static int IndexOf(string id)
    {
        for (var index = 0; index < choices.Length; index++)
        {
            if (string.Equals(choices[index].Id, id, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return 0;
    }

    public static string IdAt(int index) => choices[Math.Clamp(index, 0, choices.Length - 1)].Id;

    public static string Effective(string local) => !Appearance.Managed || Appearance.Current.LocalTheme ? local :
        Appearance.Resolve(Obsidian.Theme) switch { 0 => "classic", 1 => DefaultId, _ => ObsidianId };

    // Adapt the shared appearance to the train's existing Glasswork controls. The
    // Sentinel shell paints the glass layer once, with no capture per row or card.
    private static Look SharedLook(ThemeSpec theme)
    {
        static Glasswork.Color Rgb(uint value) => new(((value >> 16) & 255) / 255f,
            ((value >> 8) & 255) / 255f, (value & 255) / 255f, 1);
        bool light = ThemeSpec.Contrast(theme.Background, 0) > ThemeSpec.Contrast(theme.Background, 0xffffff);
        var look = (light ? Look.NeutralLight() : Look.NeutralDark())
            .WithAccent(Rgb(theme.Accent))
            .WithStatusColors(Rgb(theme.Success), Rgb(theme.Warning), Rgb(theme.Error), Rgb(theme.Secondary));
        look.Name = theme.Name;
        look.Background = Rgb(theme.Background);
        look.SecondaryBackground = Rgb(theme.Card);
        look.TertiaryBackground = Rgb(theme.Hover);
        look.Label = Rgb(theme.Text);
        look.SecondaryLabel = look.TertiaryLabel = Rgb(theme.Subtext);
        look.OnAccent = Rgb(ThemeSpec.Contrast(theme.Accent, 0) > ThemeSpec.Contrast(theme.Accent, 0xffffff)
            ? 0x101115u : 0xffffffu);
        look.Link = look.FocusRing = Rgb(theme.Accent);
        look.ToggleOn = Rgb(theme.Toggle);
        look.ToggleOff = Rgb(theme.Border);
        look.Separator = look.PanelBorder = Rgb(theme.Border);
        look.PanelBorderWidth = theme.BorderWidth;
        look.ControlRadius = look.RadiusSmall = theme.Radius * .7f;
        look.RadiusMedium = theme.Radius;
        look.RadiusLarge = theme.Radius * 1.4f;
        look.ReduceMotion = !theme.Motion || Plugin.PluginInterface.UiBuilder.ShouldUseReducedMotion;
        look.ReduceTransparency = !theme.Effects;
        return look;
    }

    public static void Apply(GlassworkHost host, string id, bool light)
    {
        var choice = choices[IndexOf(Effective(id))];
        var look = Appearance.Managed && !Appearance.Current.LocalTheme ? SharedLook(Appearance.Current) : light ? choice.Light() : choice.Dark();
        MatchControlText(look.Type);
        KeepOffMonoFace(look.Type, choice.Name);
        host.Look = look;
        UsesGlass = look.PanelMaterial.IsGlass;
        GlassAmount = look.GlassAmount;
        IsLight = look.IsLight;
        var palette = choice.Id == "grindless" && !light ? Palette.Grindless() : Palette.From(look);
        if (Appearance.Managed)
        {
            var theme = Appearance.Current;
            float alpha = theme.Effects ? theme.CardOpacity : 1f;
            palette.WindowBg.W = theme.BackgroundOpacity.HasValue ? 1f : theme.Effects ? theme.WindowOpacity : 1f;
            palette.Surface0 = look.SecondaryBackground.ToVector4();
            palette.Surface2 = look.TertiaryBackground.ToVector4();
            palette.CardBg = palette.Surface0 with { W = alpha };
            palette.CardBgHover = palette.Surface2 with { W = alpha };
            palette.BorderDim = look.PanelBorder.ToVector4();
        }
        Styling.Use(palette);
    }

    // Glasswork sizes its text from a fixed type scale while the window's own text follows Dalamud's font size, so
    // the scale is stretched until Glasswork's body text matches the window's, whatever size the player picked.
    public static void SyncTextScale(GlassworkHost host)
    {
        var type = host.Look.Type;
        var scale = Fonts.BodyPixels / type.Size(TextRole.Body);
        if (MathF.Abs(type.TextScale - scale) > TextScaleTolerance)
        {
            type.TextScale = scale;
        }
    }

    // Glasswork writes control labels in Subheadline and tooltips in Footnote, a step or two under its body text, while
    // the window's own controls and tooltips use its body size; both roles are raised to the body size to match.
    private static void MatchControlText(TypeScale type)
    {
        var body = type.Size(TextRole.Body);
        type.Set(TextRole.Subheadline, body, type.Weight(TextRole.Subheadline));
        type.Set(TextRole.Footnote, body, type.Weight(TextRole.Footnote));
    }

    // Glasswork.Dalamud 0.1.0-beta.3 builds its monospace face by reading the font file through a pointer to a stack
    // copy that is gone by then, which crashed the game whenever Retro, the Look that sends every label to that face,
    // drew a window. Every role that would draw in it keeps the text face until the package carries the fix.
    private static void KeepOffMonoFace(TypeScale type, string themeName)
    {
        var moved = 0;
        for (var role = TextRole.LargeTitle; role <= TextRole.Icon; role++)
        {
            if (type.Face(role) != TextRole.Mono)
            {
                continue;
            }

            type.SetFace(role, role == TextRole.Mono ? TextRole.Body : role);
            moved++;
        }

        RunLog.Debug($"Theme {themeName}: {moved} text roles moved off the monospace face, which this Glasswork version cannot build safely.");
    }

    // Neutral's controls repainted with the Grindless colours and corners, so Glasswork's widgets sit in the
    // window exactly like the plugin's own.
    private static Look SentinelModern(bool light)
    {
        var look = (light ? Look.NeutralLight() : Look.NeutralDark())
            .WithAccent(Styling.ToGlasswork(SentinelModernPalette.Accent))
            .WithStatusColors(Styling.ToGlasswork(SentinelModernPalette.Teal), Styling.ToGlasswork(SentinelModernPalette.Rose),
                Styling.ToGlasswork(SentinelModernPalette.Error), Styling.ToGlasswork(SentinelModernPalette.AccentStrong));
        look.Name = "Sentinel Modern";
        if (!light)
        {
            look.Background = Styling.ToGlasswork(SentinelModernPalette.Canvas);
            look.SecondaryBackground = Styling.ToGlasswork(SentinelModernPalette.Surface);
            look.TertiaryBackground = Styling.ToGlasswork(SentinelModernPalette.SurfaceRaised);
            look.Label = Styling.ToGlasswork(SentinelModernPalette.Text);
            look.SecondaryLabel = Styling.ToGlasswork(SentinelModernPalette.Muted);
            look.TertiaryLabel = Styling.ToGlasswork(SentinelModernPalette.Subtle);
        }
        return look;
    }

    // Glasswork still owns the train controls, tooltips and menus. Match the Core canvas on every surface.
    private static Look ObsidianLook()
    {
        static Glasswork.Color Token(uint rgb) => Styling.ToGlasswork(Obsidian.Color(rgb));
        var look = Look.NeutralDark().WithAccent(Token(Obsidian.Mint))
            .WithStatusColors(Token(Obsidian.Mint), Token(Obsidian.Gold), Token(Obsidian.Danger), Token(0x72dfbe));
        look.Name = "Modern 3 / Obsidian";
        look.Background = Token(0x141618);
        look.SecondaryBackground = Token(Obsidian.Panel);
        look.TertiaryBackground = Token(0x292c2f);
        look.Label = Token(Obsidian.Ink);
        look.SecondaryLabel = Token(Obsidian.Silver);
        look.TertiaryLabel = Token(Obsidian.Muted);
        look.OnAccent = Token(0x101513);
        look.ToggleOff = Token(0x80878b);
        look.RadiusSmall = RadiusSmall;
        look.RadiusMedium = RadiusMedium;
        look.RadiusLarge = RadiusLarge;
        return look;
    }

    private static Look GrindlessDark()
    {
        var palette = Palette.Grindless();
        var look = WithGrindlessAccents(Look.NeutralDark(), palette);
        look.Background = Styling.ToGlasswork(palette.WindowBg with { W = 1f });
        look.SecondaryBackground = Styling.ToGlasswork(palette.Surface0);
        look.TertiaryBackground = Styling.ToGlasswork(palette.Surface1);
        look.Label = Styling.ToGlasswork(palette.TextStrong);
        look.SecondaryLabel = Styling.ToGlasswork(palette.TextDim);
        look.TertiaryLabel = Styling.ToGlasswork(palette.TextMuted);

        // The pale brand accent only reads under the plugin's dark ink, and Glasswork paints switch and slider knobs in
        // that ink too, so an off switch gets a track light enough to show a dark knob.
        look.OnAccent = Styling.ToGlasswork(Styling.InkOnGlow);
        look.ToggleOff = Styling.ToGlasswork(palette.TextMuted);
        return look;
    }

    private static Look GrindlessLight() => WithGrindlessAccents(Look.NeutralLight(), Palette.Grindless());

    // WithAccent also sets ToggleOn to the accent, nudged darker on a light background so the pale brand stays visible.
    private static Look WithGrindlessAccents(Look baseLook, Palette palette)
    {
        var look = baseLook
            .WithAccent(Styling.ToGlasswork(palette.AccentGlow))
            .WithStatusColors(Styling.ToGlasswork(palette.AccentMint), Styling.ToGlasswork(palette.AccentAmber), Styling.ToGlasswork(palette.AccentRose), Styling.ToGlasswork(palette.AccentBlue));
        look.Name = "Grindless";
        look.RadiusSmall = RadiusSmall;
        look.RadiusMedium = RadiusMedium;
        look.RadiusLarge = RadiusLarge;
        return look;
    }

    private static string[] BuildNames()
    {
        var built = new string[choices.Length];
        for (var index = 0; index < choices.Length; index++)
        {
            built[index] = choices[index].Name;
        }

        return built;
    }
}
