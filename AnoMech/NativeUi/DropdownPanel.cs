using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;

namespace AnoMech.NativeUi;

// A panel with fields that open a list of options over it, one at a time.
internal abstract class DropdownPanel(Vector2 size, bool collapsed) : NativePanel(size, collapsed)
{
    private const float OptionHeight = 32f;
    private const float PopupMaxHeight = 236f;
    // Long enough to cut a corner on the way to an option.
    private const float GraceSeconds = 1f;

    private readonly record struct Choice(IReadOnlyList<string> Options, int Index, Action<int> Choose);

    private readonly Dictionary<string, Choice> fields = [];
    private readonly ScrollArea popup = new("popup");

    // The field whose options are showing.
    public string? OpenDropdown { get; protected set; }

    protected abstract ScrollArea Content { get; }
    protected override IReadOnlyList<ScrollArea> ScrollAreas => OpenDropdown == null ? [Content] : [popup];

    // How tall the panel has to be for the open list.
    protected float PopupRoom { get; private set; }

    public override void ReleasePointer()
    {
        base.ReleasePointer();
        OpenDropdown = null;
    }

    protected void CloseStaleDropdown()
    {
        if (OpenDropdown != null && (Collapsed || AwaySeconds >= GraceSeconds)) CloseDropdown();
    }

    protected void CloseDropdown()
    {
        OpenDropdown = null;
        Dirty = true;
    }

    protected void PaintFieldBox(NativeCanvas canvas, string id, RectangleF box, IReadOnlyList<string> options, int index, Action<int> choose, bool enabled, string? hint = null)
    {
        fields[id] = new Choice(options, index, choose);
        var choice = options.Count > 1;
        if (choice)
            AddHit(id, box, () =>
            {
                OpenDropdown = id;
                JumpTo(popup, 0f);
                RestartEase("popup");
            }, enabled, hint);
        var open = OpenDropdown == id;
        canvas.Fill(box, 8f, enabled && choice ? HoverFill(id, Field, FieldHover, Border) : Mix(Card, Field, 0.6f));
        if (open) canvas.Stroke(RectangleF.Inflate(box, -0.5f, -0.5f), 7.5f, Accent, 1.4f);
        var text = index >= 0 && index < options.Count ? options[index] : "—";
        canvas.Text(text, new RectangleF(box.X + 12f, box.Y, box.Width - (choice ? 42f : 24f), box.Height), 13f, enabled ? Ink : Faded(Ink), wrap: true);
        if (choice) Chevron(canvas, new Vector2(box.Right - 18f, box.Y + box.Height / 2f), open ? -1f : 1f, enabled ? Muted : Faded(Muted));
    }

    protected void PaintDropdown(NativeCanvas canvas)
    {
        // Its field can go with the scenario or a session, or be cut off as the panel folds.
        if (AreaOf(OpenDropdown!) is not { Width: > 40f } anchor)
        {
            OpenDropdown = null;
            return;
        }
        var (options, current, choose) = fields[OpenDropdown!];
        var width = anchor.Width;
        var textWidth = width - 40f;
        var heights = options.Select(option => MathF.Max(OptionHeight, MathF.Ceiling(canvas.Measure(option, 13f, wrapWidth: textWidth).Height) + 14f)).ToArray();
        var content = heights.Sum();
        var shown = Ease("popup", 1f, 0f);
        popup.Area = new RectangleF(anchor.X, 0f, width, MathF.Min(content, PopupMaxHeight) + 10f);
        popup.Area.Y = PopupTop(anchor, popup.Area.Height);
        PopupRoom = HeaderHeight + popup.Area.Height + 16f;
        SetContent(popup, content + 10f);

        AddHit("popup-dismiss", new RectangleF(0f, 0f, Size.X, VisibleHeight), CloseDropdown);
        AddHit("popup", popup.Area, null);
        var visible = popup.Area with { Height = popup.Area.Height * shown };
        PaintPopupFrame(canvas, visible);
        var outer = PushClip(canvas, visible);
        var y = popup.Area.Y + 5f - ScrollPosition(popup);
        for (var i = 0; i < options.Count; i++)
        {
            var index = i;
            var id = $"option:{i}";
            var area = new RectangleF(popup.Area.X + 5f, y, width - 10f, heights[i]);
            y += heights[i];
            AddHit(id, area, () =>
            {
                CloseDropdown();
                choose(index);
            });
            canvas.Fill(area, 7f, i == current ? Mix(Popup, Accent, 0.35f) : HoverFill(id, Popup, Border, Field));
            canvas.Text(options[i], new RectangleF(area.X + 10f, area.Y, textWidth, area.Height), 13f, Ink, wrap: true);
        }
        PaintScrollbar(canvas, popup);
        PopClip(canvas, outer);
        canvas.Stroke(RectangleF.Inflate(visible, -0.5f, -0.5f), 9.5f, Border);
    }

    protected static void PaintPopupFrame(NativeCanvas canvas, RectangleF area)
    {
        for (var i = 0; i < 8; i++) canvas.Stroke(RectangleF.Inflate(area, i + 0.5f, i + 0.5f), 10f + i, new Vector4(0f, 0f, 0f, 0.20f * (1f - i / 8f)), 1.4f);
        canvas.Fill(area, 10f, Popup);
    }

    // Under its field, or over it, or where it fits whole.
    private float PopupTop(RectangleF anchor, float height)
    {
        var lowest = VisibleHeight - 8f - height;
        if (anchor.Bottom + 6f <= lowest) return anchor.Bottom + 6f;
        return anchor.Top - 6f - height >= HeaderHeight ? anchor.Top - 6f - height : MathF.Max(HeaderHeight, lowest);
    }
}
