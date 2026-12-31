using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AnoMech.NativeUi;

// The calls scenario settings and the other forms are written with, named and shaped as ImGui's so a settings file changes
// only its using line. Nothing is drawn here: a pass describes the controls for the self-drawn window,
// and the control the player just used reports it, as it would in ImGui.
internal static class SettingsUi
{
    // What the player did since the last pass: a click, an option picked, a value dragged to or text typed.
    internal readonly record struct Use(string Id, float Value = 0f, string? Text = null, bool Entered = false);

    private sealed class Pass(string? hovered, Use? use, HashSet<string> unfolded)
    {
        public readonly string? Hovered = hovered;
        public readonly Use? Use = use;
        public readonly HashSet<string> Unfolded = unfolded;
        public readonly List<SettingItem> Items = [];
        public readonly HashSet<string> Ids = [];
        public readonly Stack<bool> Disabled = [];
        public string? Tooltip;
        public bool SameLine;
        public bool AtRight;
        public int Grids;
        public int Grid;
        public float NextWidth;
    }

    private static Pass? pass;

    private static Pass Current => pass ?? throw new InvalidOperationException("Forms are only drawn in a self-drawn window.");

    // `unfolded` holds the headers that are open, and is updated when one is clicked.
    internal static SettingsForm Record(Action draw, HashSet<string> unfolded, string? hovered = null, Use? use = null)
    {
        var current = pass = new Pass(hovered, use, unfolded);
        try
        {
            draw();
        }
        finally
        {
            pass = null;
        }
        if (current.Disabled.Count > 0 || current.Grid != 0) throw new InvalidOperationException("A form left a disabled block or a grid open.");
        return new SettingsForm(current.Items, current.Tooltip);
    }

    public static bool Button(string label) => Add(SettingKind.Button, label);

    internal static bool Button(string label, Vector4 tint) => Add(SettingKind.Button, label, item => item with { Color = tint });

    // With EnterReturnsTrue it returns whether Enter was pressed, as ImGui's does; the text follows every key either way.
    public static bool InputTextWithHint(string label, string hint, ref string text, int maxLength, ImGuiInputTextFlags flags = ImGuiInputTextFlags.None)
    {
        var shown = text;
        var enter = flags.HasFlag(ImGuiInputTextFlags.EnterReturnsTrue);
        var width = Current.NextWidth;
        Current.NextWidth = 0f;
        if (!Add(SettingKind.TextBox, label, item => item with
            { Text = shown, Hint = hint, MaxLength = maxLength, Filter = flags & ~ImGuiInputTextFlags.EnterReturnsTrue, MinWidth = width })) return false;
        text = Current.Use!.Value.Text ?? text;
        return !enter || Current.Use!.Value.Entered;
    }

    public static bool RadioButton(string label, bool active) => Add(SettingKind.Radio, label, item => item with { On = active });

    public static bool Checkbox(string label, ref bool on)
    {
        var shown = on;
        if (!Add(SettingKind.Switch, label, item => item with { On = shown })) return false;
        on = !on;
        return true;
    }

    public static bool Combo(string label, ref int selected, string[] options, int count)
    {
        var shown = selected;
        var used = Add(SettingKind.Combo, label, item => item with { Options = options[..count], Index = shown, MinWidth = Current.NextWidth });
        Current.NextWidth = 0f;
        if (used) selected = (int)Current.Use!.Value.Value;
        return used;
    }

    // `format` is ImGui's "%.Nf"; the value is rounded to what it shows, as ImGui does.
    public static bool SliderFloat(string label, ref float value, float min, float max, string format)
    {
        var decimals = format[2] - '0';
        var shown = value;
        if (!Add(SettingKind.Slider, label, item => item with { Value = shown, Min = min, Max = max, Decimals = decimals })) return false;
        var next = Math.Clamp(MathF.Round(Current.Use!.Value.Value, decimals), min, max);
        if (next == value) return false;
        value = next;
        return true;
    }

    public static bool CollapsingHeader(string label)
    {
        var open = Current.Unfolded.Contains(label);
        if (Add(SettingKind.Header, label, item => item with { On = open }))
        {
            if (open) Current.Unfolded.Remove(label);
            else Current.Unfolded.Add(label);
        }
        return Current.Unfolded.Contains(label);
    }

    public static void Text(string text) => Add(SettingKind.Text, text);

    public static void TextUnformatted(string text) => Add(SettingKind.Text, text);

    public static void TextWrapped(string text) => Add(SettingKind.Text, text);

    public static void TextDisabled(string text) => Add(SettingKind.Text, text, item => item with { Muted = true });

    public static void TextColored(Vector4 color, string text) => Add(SettingKind.Text, text, item => item with { Color = color });

    public static void Separator() => Add(SettingKind.Separator, "");

    public static void SameLine() => Current.SameLine = true;

    // The next control sits against the line's right edge; describe it before the rest of its line.
    internal static void AlignRight() => Current.AtRight = true;

    public static void BeginDisabled(bool disabled = true) => Current.Disabled.Push(disabled);

    public static void EndDisabled() => Current.Disabled.Pop();

    public static bool IsItemHovered() => Current.Items.Count > 0 && Current.Items[^1].Id == Current.Hovered;

    public static void SetTooltip(string text) => Current.Tooltip = text;

    // SettingsGrid's two columns: labels on the left, their options on the right.
    internal static void BeginGrid() => Current.Grid = ++Current.Grids;

    internal static void EndGrid() => Current.Grid = 0;

    internal static void GridRow(string label) => Add(SettingKind.Row, label);

    internal static void GridSection(string label) => Add(SettingKind.Section, label);

    internal static void NextItemWidth(float width) => Current.NextWidth = width;

    private static bool Add(SettingKind kind, string label, Func<SettingItem, SettingItem>? describe = null)
    {
        var current = Current;
        // Two controls may carry the same label, as two sections' reset buttons do.
        var id = label.Length == 0 || IsText(kind) ? $"{kind}:{label}" : label;
        for (var copy = 2; !current.Ids.Add(id); copy++) id = $"{label}~{copy}";
        var cut = IsText(kind) ? -1 : label.IndexOf("##", StringComparison.Ordinal);
        var item = new SettingItem(kind, id, cut < 0 ? label : label[..cut])
        {
            Enabled = !current.Disabled.Contains(true),
            SameLine = current.SameLine,
            Grid = current.Grid,
            AtRight = current.AtRight,
        };
        current.SameLine = current.AtRight = false;
        current.Items.Add(describe == null ? item : describe(item));
        return item.Enabled && current.Use?.Id == id;
    }

    private static bool IsText(SettingKind kind) => kind is SettingKind.Text or SettingKind.Row or SettingKind.Section or SettingKind.Separator;
}
