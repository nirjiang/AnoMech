using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;

namespace AnoMech.NativeUi;

// Whatever Describe asks SettingsUi for, laid out as lines that wrap, in a window as tall as they
// need up to `size`.
internal abstract class FormPanel(Vector2 size, bool collapsed) : DropdownPanel(size, collapsed)
{
    private const float Left = 24f;
    private const float Padding = 12f;
    private const float LineHeight = 28f;
    private const float LineGap = 6f;
    private const float ItemGap = 6f;
    private const float RowGap = 10f;
    // As far as a label goes before it wraps; the least a control on its own keeps for its label.
    private const float MaxLabelWidth = 176f;
    private const float FieldLabelWidth = 160f;
    private const float MinFieldWidth = 128f;
    private const float TextSize = 12.5f;

    // `Area` is in content coordinates. `Control` is the part that is clicked, where a label shares the area.
    private readonly record struct Placed(SettingItem Item, RectangleF Area, RectangleF Control);

    private readonly ScrollArea content = new("settings");
    private readonly HashSet<string> unfolded = [];
    private readonly List<Placed> placed = [];
    private SettingsForm form = SettingsForm.Empty;
    private SettingsUi.Use? use;
    private float contentHeight;

    public SettingsForm Form => form;
    public float Scroll => content.At;
    public float ScrollRange => content.Overflow;

    private float Right => Size.X - 28f;

    protected abstract string Title { get; }
    protected abstract void Describe();

    protected override ScrollArea Content => content;
    protected override float OpenHeight
        => Math.Clamp(MathF.Max(HeaderHeight + contentHeight + 8f, OpenDropdown == null ? 0f : PopupRoom), HeaderHeight + 60f, Size.Y);

    public override void ReleasePointer()
    {
        base.ReleasePointer();
        use = null;
    }

    // For a form that is now about something else.
    protected void StartOver()
    {
        use = null;
        unfolded.Clear();
        CancelPress();
        StopTyping();
        OpenDropdown = null;
        JumpTo(content, 0f);
    }

    protected override void Refresh()
    {
        var used = use != null;
        var next = SettingsUi.Record(Describe, unfolded, Hovered, use);
        use = null;
        // The pass that reports a click has already described the controls from before it.
        if (used) next = SettingsUi.Record(Describe, unfolded, Hovered);
        if (!next.Same(form))
        {
            if (!next.SameControls(form)) CancelPress();
            if (OpenDropdown is { } open && !(Find(next, open) is { Enabled: true } field && Find(form, open) is { } before && field.Options.SequenceEqual(before.Options)))
                OpenDropdown = null;
            form = next;
            Dirty = true;
        }
        CloseStaleDropdown();
    }

    private static SettingItem? Find(SettingsForm form, string id) => form.Items.FirstOrDefault(item => item.Id == id);

    private void Report(SettingItem item, float value = 0f, string? text = null, bool entered = false)
    {
        use = new SettingsUi.Use(item.Id, value, text, entered);
        Dirty = true;
    }

    protected override void PaintHeaderText(NativeCanvas canvas)
        => canvas.Text(Title, new RectangleF(20f, 0f, Size.X - 110f, HeaderHeight), 15f, Ink, bold: true);

    protected override void PaintBody(NativeCanvas canvas)
    {
        content.Area = new RectangleF(8f, HeaderHeight, Size.X - 16f, VisibleHeight - HeaderHeight - 8f);
        canvas.Fill(content.Area, 10f, Card);
        // Measured against the height it settles at, not the one it is passing through.
        var settled = content.Area with { Height = OpenHeight - HeaderHeight - 8f };
        var visible = content.Area;
        content.Area = settled;
        SetContent(content, contentHeight);
        var outer = PushClip(canvas, visible);
        if (placed.Count == 0) PaintEmpty(canvas, visible);
        var offset = HeaderHeight - ScrollPosition(content);
        foreach (var (item, area, control) in placed)
        {
            if (area.Bottom + offset < visible.Top || area.Top + offset > visible.Bottom) continue;
            PaintItem(canvas, item, Moved(area), Moved(control));
        }
        PaintEdgeFade(canvas, content, Card);
        PaintScrollbar(canvas, content);
        PopClip(canvas, outer);

        RectangleF Moved(RectangleF area) => area with { Y = area.Y + offset };
    }

    protected virtual void PaintEmpty(NativeCanvas canvas, RectangleF area) { }

    protected override void PaintOverlay(NativeCanvas canvas)
    {
        if (OpenDropdown != null) PaintDropdown(canvas);
        else if (form.Tooltip is { } tooltip && Hovered is { } hovered && AreaOf(hovered) is { } area) PaintTooltip(canvas, tooltip, area);
    }

    private void PaintItem(NativeCanvas canvas, SettingItem item, RectangleF area, RectangleF control)
    {
        var ink = item.Color ?? (item.Muted ? Muted : Ink);
        if (!item.Enabled) ink = Faded(ink);
        switch (item.Kind)
        {
            case SettingKind.Text:
                AddHit(item.Id, area, null, item.Enabled);
                canvas.Text(item.Label, area, TextSize, ink, wrap: true);
                break;
            case SettingKind.Row:
                canvas.Text(item.Label, area, TextSize, Mix(Muted, Ink, 0.4f), wrap: true);
                break;
            case SettingKind.Section:
                AddHit(item.Id, area, null, item.Enabled);
                canvas.Text(item.Label, area, TextSize, AccentHover, bold: true);
                break;
            case SettingKind.Separator:
                canvas.Line(area.X, area.Y, area.Right, area.Y, Mix(Card, Border, 0.6f), 1f);
                break;
            case SettingKind.Button:
                PaintQuietButton(canvas, item.Id, item.Label, area, () => Report(item), item.Enabled, tint: item.Color);
                break;
            case SettingKind.TextBox:
                PaintTextBox(canvas, item.Id, control, item.Text, item.Hint, item.MaxLength, item.Filter, text => Report(item, text: text),
                    () => Report(item, text: Typing?.Text ?? item.Text, entered: true), item.Enabled ? null : "");
                break;
            case SettingKind.Radio:
                PaintRadio(canvas, item, area);
                break;
            case SettingKind.Switch:
                PaintInlineSwitch(canvas, item, area);
                break;
            case SettingKind.Header:
                AddHit(item.Id, area, () => Report(item), item.Enabled);
                canvas.Fill(area, 7f, item.Enabled ? HoverFill(item.Id, Field, FieldHover, Border) : Mix(Card, Field, 0.6f));
                Chevron(canvas, new Vector2(area.X + 16f, area.Y + area.Height / 2f), Ease($"{item.Id}:arrow", item.On ? -1f : 1f, item.On ? -1f : 1f), item.Enabled ? Muted : Faded(Muted));
                canvas.Text(item.Label, new RectangleF(area.X + 30f, area.Y, area.Width - 40f, area.Height), TextSize, ink, bold: true);
                break;
            case SettingKind.Combo:
                if (item.Label.Length > 0) canvas.Text(item.Label, area with { Width = control.X - area.X - 8f }, TextSize, item.Enabled ? Mix(Muted, Ink, 0.4f) : Faded(Muted), wrap: true);
                PaintFieldBox(canvas, item.Id, control, item.Options, item.Index, index => Report(item, index), item.Enabled);
                break;
            case SettingKind.Slider:
                PaintSlider(canvas, item, area, control);
                break;
        }
    }

    private void PaintRadio(NativeCanvas canvas, SettingItem item, RectangleF area)
    {
        AddHit(item.Id, area, () => Report(item), item.Enabled);
        var on = Ease($"{item.Id}:on", item.On ? 1f : 0f, item.On ? 1f : 0f);
        var fill = Mix(item.Enabled ? HoverFill(item.Id, Field, FieldHover, Border) : Mix(Card, Field, 0.6f), Mix(Card, Accent, item.Enabled ? 0.45f : 0.2f), on);
        canvas.Fill(area, 7f, fill);
        if (on > 0f) canvas.Stroke(RectangleF.Inflate(area, -0.5f, -0.5f), 6.5f, (item.Enabled ? Accent : Faded(Accent)) with { W = on * (item.Enabled ? 1f : 0.45f) });
        canvas.Text(item.Label, area, TextSize, item.Enabled ? Ink : Faded(Ink), center: true);
    }

    private void PaintInlineSwitch(NativeCanvas canvas, SettingItem item, RectangleF area)
    {
        AddHit(item.Id, area, () => Report(item), item.Enabled);
        var on = Ease($"{item.Id}:on", item.On ? 1f : 0f, item.On ? 1f : 0f);
        var fill = Mix(HoverFill(item.Id, Border, Mix(Border, Muted, 0.3f), Border), Accent, on);
        var track = new RectangleF(area.X, area.Y + area.Height / 2f - 9f, 34f, 18f);
        canvas.Fill(track, 9f, item.Enabled ? fill : Faded(fill));
        canvas.Fill(new RectangleF(track.X + 3f + 16f * on, track.Y + 3f, 12f, 12f), 6f, item.Enabled ? Ink : Faded(Ink));
        canvas.Text(item.Label, new RectangleF(area.X + 42f, area.Y, area.Width - 42f, area.Height), TextSize, item.Enabled ? Ink : Faded(Ink), wrap: true);
    }

    private void PaintSlider(NativeCanvas canvas, SettingItem item, RectangleF area, RectangleF control)
    {
        const float inset = 8f;
        AddHit(item.Id, control, null, item.Enabled, drag: x =>
        {
            var next = item.Min + (item.Max - item.Min) * Math.Clamp((x - control.X - inset) / (control.Width - inset * 2f), 0f, 1f);
            Report(item, next);
        });
        var ink = item.Enabled ? Ink : Faded(Ink);
        canvas.Text(item.Label, area with { Width = control.X - area.X - 8f }, TextSize, item.Enabled ? Mix(Muted, Ink, 0.4f) : Faded(Muted), wrap: true);
        var middle = control.Y + control.Height / 2f;
        var track = new RectangleF(control.X + inset, middle - 2f, control.Width - inset * 2f, 4f);
        var at = track.X + track.Width * Math.Clamp((item.Value - item.Min) / (item.Max - item.Min), 0f, 1f);
        canvas.Fill(track, 2f, Border);
        if (at > track.X) canvas.Fill(track with { Width = at - track.X }, 2f, item.Enabled ? Accent : Faded(Accent));
        var knob = Holding(item.Id) ? 8f : 7f;
        canvas.Fill(new RectangleF(at - knob, middle - knob, knob * 2f, knob * 2f), knob, Holding(item.Id) ? AccentHover : item.Enabled ? HoverFill(item.Id, Accent, AccentHover, AccentHover) : Border);
        canvas.Text(item.Value.ToString($"F{item.Decimals}"), new RectangleF(control.Right + 8f, control.Y, area.Right - control.Right - 8f, control.Height), 13f, ink);
    }

    private void PaintTooltip(NativeCanvas canvas, string text, RectangleF anchor)
    {
        var width = Size.X - 48f;
        var size = canvas.Measure(text, 12f, wrapWidth: width - 24f);
        var area = new RectangleF(24f, anchor.Bottom + 6f, MathF.Min(width, MathF.Ceiling(size.Width) + 26f), MathF.Ceiling(size.Height) + 16f);
        area.X = Math.Clamp(anchor.X, 24f, 24f + width - area.Width);
        if (area.Bottom > VisibleHeight - 4f) area.Y = MathF.Max(4f, anchor.Top - 6f - area.Height);
        PaintPopupFrame(canvas, area);
        canvas.Stroke(RectangleF.Inflate(area, -0.5f, -0.5f), 9.5f, Border);
        canvas.Text(text, new RectangleF(area.X + 12f, area.Y, area.Width - 24f, area.Height), 12f, Ink, wrap: true);
    }

    // Lines fill from the left and wrap; a grid's rows put their label in a column of its own.
    protected override void Layout(NativeCanvas canvas)
    {
        placed.Clear();
        var labelWidths = form.Items.Where(item => item.Kind == SettingKind.Row).GroupBy(item => item.Grid)
            .ToDictionary(rows => rows.Key, rows => MathF.Min(MaxLabelWidth, rows.Max(row => MathF.Ceiling(canvas.Measure(row.Label, TextSize).Width)) + 16f));
        float cell = Left, x = Left, y = Padding, lineHeight = 0f, labelBottom = 0f, right = Right;
        var lineStart = 0;
        var grid = 0;
        foreach (var item in form.Items)
        {
            if (item.Grid != grid)
            {
                EndLine();
                EndRow();
                (grid, cell) = (item.Grid, Left);
            }
            switch (item.Kind)
            {
                case SettingKind.Row:
                {
                    EndLine();
                    EndRow();
                    var width = labelWidths[grid];
                    var height = MathF.Max(LineHeight, TextHeight(item.Label, width - 12f));
                    Place(item, new RectangleF(Left, y, width - 12f, height));
                    labelBottom = y + height;
                    cell = Left + width;
                    lineStart = placed.Count;
                    break;
                }
                case SettingKind.Section or SettingKind.Separator:
                    EndLine();
                    EndRow();
                    cell = Left;
                    var tall = item.Kind == SettingKind.Section ? LineHeight : 1f;
                    y += 4f;
                    Place(item, new RectangleF(Left, y, Right - Left, tall));
                    y += tall + LineGap;
                    lineStart = placed.Count;
                    break;
                default:
                {
                    var follows = item.SameLine && placed.Count > lineStart;
                    if (!follows) EndLine();
                    var size = SizeOf(item, right - cell);
                    if (item.AtRight)
                    {
                        Place(item, new RectangleF(right - size.Width, y, size.Width, size.Height));
                        right -= size.Width + ItemGap;
                        lineHeight = MathF.Max(lineHeight, size.Height);
                        break;
                    }
                    // Options that no longer fit beside the last one carry on underneath.
                    if (x > cell && x + ItemGap + size.Width > right) EndLine();
                    else if (x > cell) x += ItemGap;
                    var area = new RectangleF(x, y, size.Width, size.Height);
                    Place(item, area, ControlOf(item, area));
                    x += size.Width;
                    lineHeight = MathF.Max(lineHeight, size.Height);
                    break;
                }
            }
        }
        EndLine();
        EndRow();
        contentHeight = y + Padding - LineGap;

        void EndLine()
        {
            for (var i = lineStart; i < placed.Count; i++)
            {
                var down = MathF.Floor((lineHeight - placed[i].Area.Height) / 2f);
                placed[i] = placed[i] with { Area = Down(placed[i].Area, down), Control = Down(placed[i].Control, down) };
            }
            if (placed.Count > lineStart) y += lineHeight + LineGap;
            (x, lineHeight, lineStart, right) = (cell, 0f, placed.Count, Right);
        }

        void EndRow()
        {
            if (labelBottom == 0f) return;
            y = MathF.Max(y, labelBottom + LineGap) + RowGap - LineGap;
            (cell, x, labelBottom) = (Left, Left, 0f);
        }

        void Place(SettingItem item, RectangleF area, RectangleF? control = null) => placed.Add(new Placed(item, area, control ?? area));

        float TextHeight(string text, float width) => MathF.Ceiling(canvas.Measure(text, TextSize, wrapWidth: width).Height) + 2f;

        SizeF SizeOf(SettingItem item, float room)
        {
            var width = MathF.Ceiling(canvas.Measure(item.Label, TextSize).Width) + 2f;
            switch (item.Kind)
            {
                case SettingKind.Text:
                    var fits = width <= room;
                    // Beside a row's label it lines up with the label.
                    return new SizeF(fits ? width : room, MathF.Max(item.Grid == 0 ? 0f : LineHeight, TextHeight(item.Label, fits ? width : room)));
                case SettingKind.Button:
                    return new SizeF(QuietButtonWidth(canvas, item.Label), LineHeight);
                case SettingKind.Radio:
                    return new SizeF(MathF.Max(40f, width + 20f), LineHeight);
                case SettingKind.Switch:
                    return new SizeF(MathF.Min(room, width + 42f), MathF.Max(LineHeight, TextHeight(item.Label, room - 42f)));
                case SettingKind.TextBox:
                    return new SizeF(MathF.Min(room, item.MinWidth), LineHeight);
                case SettingKind.Combo when item.Label.Length == 0:
                    return new SizeF(FieldWidth(item, room), LineHeight + 2f);
                default:
                    return new SizeF(room, LineHeight + 2f);
            }
        }

        RectangleF ControlOf(SettingItem item, RectangleF area) => item.Kind switch
        {
            SettingKind.Combo when item.Label.Length > 0 => new RectangleF(area.X + FieldLabelWidth, area.Y, FieldWidth(item, area.Width - FieldLabelWidth), area.Height),
            SettingKind.Slider => new RectangleF(area.X + FieldLabelWidth, area.Y, area.Width - FieldLabelWidth - 48f, area.Height),
            _ => area,
        };

        float FieldWidth(SettingItem item, float room)
            => MathF.Min(room, MathF.Max(MathF.Max(item.MinWidth, MinFieldWidth), item.Options.Max(option => MathF.Ceiling(canvas.Measure(option, 13f).Width)) + 46f));

        static RectangleF Down(RectangleF area, float by) => area with { Y = area.Y + by };
    }
}
