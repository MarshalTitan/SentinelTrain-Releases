using AutoHuntTrain.Core.Localization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Glasswork;
using Glasswork.Backend;
using System.Numerics;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class SettingsControls
{
    public const float ComboWidth = 200f;
    public const float SliderWidth = 180f;
    public const float FieldWidth = 360f;

    private const float RangeComboWidth = 110f;
    private const string ValueId = "##value";
    private const string RangeMinimumId = "##minimum";
    private const string RangeMaximumId = "##maximum";
    private const string RangeDash = "-";

    private static readonly string[] languageLabels = BuildLanguageLabels();

    // A Glasswork row with a switch; the explanation is the switch's tooltip. True on the frame it flips.
    public static bool ToggleRow(string title, string help, string id, ref bool value)
    {
        Gw.BeginRow(title, default, id);
        var changed = Gw.Toggle(ref value, id);
        Gw.Tooltip(help);
        Gw.EndRow();
        return changed;
    }

    public static bool SliderRow(string title, string help, string id, ref int value, int minimum, int maximum, string format)
    {
        Gw.BeginRow(title, default, id);
        ImGui.SetNextItemWidth(SliderWidth * ImGuiHelpers.GlobalScale);
        var changed = Gw.Slider(ref value, minimum, maximum, ValueId, 1, format);
        Gw.Tooltip(help);
        Gw.EndRow();
        return changed;
    }

    // A whole number moved by a fixed step; the value, already formatted, is the row's subtitle so the stepper keeps
    // its place while the number's width changes.
    public static bool StepperRow(string title, string value, string help, string id, ref int number, int minimum, int maximum, int step)
    {
        Gw.BeginRow(title, value, id);
        var changed = Gw.Stepper(ref number, minimum, maximum, step, ValueId);
        Gw.Tooltip(help);
        Gw.EndRow();
        return changed;
    }

    public static bool ComboRow(string title, string subtitle, string help, string id, ref int selected, ReadOnlySpan<string> labels, bool filter = false)
    {
        Gw.BeginRow(title, subtitle, id);
        ImGui.SetNextItemWidth(ComboWidth * ImGuiHelpers.GlobalScale);
        ImGui.PushID(id);
        var changed = Gw.ComboBox(ref selected, labels, default, filter);
        ImGui.PopID();
        Gw.Tooltip(help);
        Gw.EndRow();
        return changed;
    }

    // The lowest and highest of a fixed list of levels, side by side; moving one past the other carries the other along.
    public static bool ComboRangeRow(string title, string help, string id, ref int lowest, ref int highest, ReadOnlySpan<string> labels)
    {
        var last = labels.Length - 1;
        lowest = Math.Clamp(lowest, 0, last);
        highest = Math.Clamp(highest, 0, last);
        var width = RangeComboWidth * ImGuiHelpers.GlobalScale;
        Gw.BeginRow(title, default, id);
        var lineTop = ImGui.GetCursorPosY();
        ImGui.SetNextItemWidth(width);
        ImGui.PushID(RangeMinimumId);
        var lowestChanged = Gw.ComboBox(ref lowest, labels);
        ImGui.PopID();
        Gw.Tooltip(help);
        var comboHeight = ImGui.GetItemRectSize().Y;
        DrawBetween(RangeDash, lineTop, comboHeight);
        ImGui.SetNextItemWidth(width);
        ImGui.PushID(RangeMaximumId);
        var highestChanged = Gw.ComboBox(ref highest, labels);
        ImGui.PopID();
        Gw.Tooltip(help);
        Gw.EndRow();

        if (lowestChanged && lowest > highest)
        {
            highest = lowest;
        }

        if (highestChanged && highest < lowest)
        {
            lowest = highest;
        }

        return lowestChanged || highestChanged;
    }

    // Text set between two controls on one line, centred on their height; the cursor is left for the second control.
    public static void DrawBetween(string text, float lineTop, float controlHeight)
    {
        ImGui.SameLine();
        ImGui.SetCursorPosY(lineTop + (controlHeight - TextPaint.LineHeight(TextRole.Body, Frame.Look, Frame.Scale)) * 0.5f);
        Gw.Text(text, TextRole.Body, Frame.Look.SecondaryLabel);
        ImGui.SameLine();
        ImGui.SetCursorPosY(lineTop);
    }

    public static void HeaderRow(string title, string id)
    {
        Gw.BeginRow(title, default, id);
        Gw.EndRow();
    }

    public static void Note(string text) => Note(text, Styling.TextMuted);

    public static void Note(string text, Vector4 color) => Gw.TextWrapped(text, TextRole.Body, Styling.ToGlasswork(color));

    // The catalog hands back cached strings, so refilling a label buffer allocates nothing per frame.
    public static void Translate(LocString[] names, string[] labels)
    {
        for (var index = 0; index < names.Length; index++)
        {
            labels[index] = Loc.T(names[index]);
        }
    }

    public static void DrawLanguageCombo(Configuration configuration)
    {
        var languages = Languages.All;
        var selected = 0;
        for (var index = 0; index < languages.Length; index++)
        {
            if (ReferenceEquals(languages[index], Loc.Current))
            {
                selected = index;
            }
        }

        ImGui.SetNextItemWidth(ComboWidth * ImGuiHelpers.GlobalScale);
        ImGui.PushID("aht_language");
        var changed = Gw.ComboBox(ref selected, languageLabels);
        ImGui.PopID();
        if (!changed)
        {
            return;
        }

        configuration.Language = languages[selected].Code;
        configuration.Save();
        Loc.SetLanguage(configuration.Language);
        Fonts.OnLanguageChanged();
        Plugin.Instance.OnLanguageChanged();
    }

    private static string[] BuildLanguageLabels()
    {
        var languages = Languages.All;
        var labels = new string[languages.Length];
        for (var index = 0; index < languages.Length; index++)
        {
            labels[index] = languages[index].NativeName;
        }

        return labels;
    }
}
