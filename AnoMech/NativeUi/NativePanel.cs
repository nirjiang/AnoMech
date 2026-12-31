using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AnoMech.NativeUi;

// What every self-drawn window shares: the frame and header, the controls, and pointer handling, in
// logical pixels from the window's top-left corner. Painting registers the clickable areas, so what
// is hit is what was last drawn.
internal abstract class NativePanel(Vector2 size, bool collapsed)
{
    public const float HeaderHeight = 46f;
    public const float Shadow = 16f;

    protected const float PixelSnap = 0.5f;
    private const float EdgeFade = 5f;
    private const float WheelStep = 64f;
    private const string HeaderId = "header";

    internal static readonly Vector4 Base = Rgb(0x11131A), Card = Rgb(0x1B1E29), Field = Rgb(0x272B39), FieldHover = Rgb(0x323749),
        Popup = Rgb(0x2B3040), Border = Rgb(0x3A4056), Ink = Rgb(0xEEF1F8), Muted = Rgb(0xA0A8BD), Accent = Rgb(0x6C8CFF),
        AccentHover = Rgb(0x85A0FF), AccentPressed = Rgb(0x5674E0), Danger = Rgb(0xE5686E);

    private readonly record struct Hit(string Id, RectangleF Area, bool Enabled, string? Hint, Action? Click, Action<float>? Drag);

    protected sealed class ScrollArea(string id)
    {
        public string BarId { get; } = $"{id}-bar";
        public RectangleF Area;
        public float At;
        public float Overflow;
    }

    private readonly List<Hit> hits = [];
    private readonly Dictionary<string, float> eased = [];
    private string? pressed;
    private bool wasDown;
    private Vector2 lastPointer;
    private RectangleF clip;
    private float step;
    private bool pressing;
    private float blink;
    private bool typingShown;

    protected bool Dirty { get; set; } = true;
    protected string? Hovered { get; private set; }
    // How long the pointer has been off the panel.
    protected float AwaySeconds { get; private set; }

    public Vector2 Size => size;
    // The field that has the keyboard.
    public TextEntry? Typing { get; private set; }
    public float VisibleHeight { get; private set; } = collapsed ? HeaderHeight : size.Y;
    public bool Collapsed { get; protected set; } = collapsed;
    public bool DraggingHeader => pressed == HeaderId;
    public event Action? CloseRequested;
    public event Action? CollapseToggled;

    protected virtual bool CanClose => true;
    protected virtual bool CanCollapse => true;
    protected virtual float OpenHeight => size.Y;
    protected virtual IReadOnlyList<ScrollArea> ScrollAreas => [];

    // Reads what the panel shows, setting Dirty when it changed.
    protected abstract void Refresh();
    protected abstract void PaintHeaderText(NativeCanvas canvas);
    protected abstract void PaintBody(NativeCanvas canvas);
    protected virtual void PaintHeaderButtons(NativeCanvas canvas, float right) { }
    // Runs before the frame is painted, for a panel whose height follows what it shows.
    protected virtual void Layout(NativeCanvas canvas) { }
    protected virtual void PaintOverlay(NativeCanvas canvas) { }

    public bool Contains(Vector2 point) => point.X >= 0f && point.X < size.X && point.Y >= 0f && point.Y < VisibleHeight;

    public RectangleF? AreaOf(string id)
    {
        foreach (var hit in hits)
            if (hit.Id == id) return hit.Area;
        return null;
    }

    // Drops a press in progress, for a window that closes or stops being drawn under the pointer.
    public virtual void ReleasePointer()
    {
        (pressed, Hovered, wasDown) = (null, null, false);
        StopTyping();
        Dirty = true;
    }

    // `over` is false while the pointer is outside the panel or on a window above it. `clicked` is the
    // frame the button went down, so one already held as the panel opens presses nothing. Returns
    // whether the panel needs painting.
    public bool Update(Vector2 pointer, bool over, bool clicked, bool down, float wheel, float deltaSeconds)
    {
        AwaySeconds = over || down ? 0f : AwaySeconds + deltaSeconds;
        Refresh();
        var hit = over ? HitAt(pointer) : null;

        if (clicked && hit?.Id != Typing?.Id || Collapsed) StopTyping();
        pressing = clicked;
        if (clicked) pressed = hit?.Id;
        else if (!down && wasDown)
        {
            var released = pressed;
            pressed = null;
            Dirty = true;
            if (hit is { Enabled: true, Click: { } click } && hit.Value.Id == released)
            {
                click();
                Refresh();
            }
        }
        else if (down) DragScrollbar(pointer.Y - lastPointer.Y);
        if (down && pressed != null && hits.FirstOrDefault(held => held.Id == pressed) is { Enabled: true, Drag: { } drag })
        {
            drag(pointer.X);
            Refresh();
        }
        if (down != wasDown) Dirty = true;
        if (Typing != null)
        {
            var lit = CaretLit;
            blink += deltaSeconds;
            if (CaretLit != lit) Dirty = true;
        }
        wasDown = down;
        lastPointer = pointer;

        var target = pressed == null || hit?.Id == pressed ? hit?.Id : null;
        if (Hovered != target)
        {
            Hovered = target;
            Dirty = true;
        }
        if (over && wheel != 0f && ScrollAreas.LastOrDefault(area => area.Area.Contains(pointer.X, pointer.Y)) is { } scroll)
            ScrollBy(scroll, -wheel * WheelStep);
        return Dirty;
    }

    public void Paint(NativeCanvas canvas, float deltaSeconds)
    {
        step = 1f - MathF.Exp(-20f * deltaSeconds);
        Dirty = false;
        hits.Clear();
        typingShown = false;
        Layout(canvas);
        VisibleHeight = MathF.Round(Ease("height", Collapsed ? HeaderHeight : OpenHeight, Collapsed ? HeaderHeight : OpenHeight, PixelSnap));

        var frame = new RectangleF(0f, 0f, size.X, VisibleHeight);
        for (var i = 0; i < Shadow; i++)
        {
            var falloff = 1f - i / Shadow;
            canvas.Stroke(RectangleF.Inflate(frame, i + 0.5f, i + 0.5f), 14f + i, new Vector4(0f, 0f, 0f, 0.30f * falloff * falloff), 1.4f);
        }
        canvas.Fill(frame, 14f, Base);
        canvas.PushClip(frame);
        clip = frame;
        if (VisibleHeight > HeaderHeight) PaintBody(canvas);
        PaintHeader(canvas);
        PaintOverlay(canvas);
        canvas.PopClip();
        canvas.Stroke(RectangleF.Inflate(frame, -0.5f, -0.5f), 13.5f, Border);
        if (!typingShown) StopTyping();
    }

    // Gives the keyboard back to the game.
    public void StopTyping()
    {
        if (Typing == null) return;
        Typing = null;
        Dirty = true;
    }

    // What the last run of the text field did shows in the next paint.
    public void FollowTyping()
    {
        blink = 0f;
        Dirty = true;
    }

    private bool CaretLit => blink % 1.06f < 0.53f;

    protected void PaintTextBox(NativeCanvas canvas, string id, RectangleF area, string value, string hint, int maxLength, ImGuiInputTextFlags filter,
        Action<string> change, Action? entered = null, string? locked = null, string? tip = null)
    {
        const float inset = 9f, textSize = 13f;
        var typing = Typing?.Id == id && locked == null ? Typing : null;
        var shown = typing?.Text ?? value;
        var edges = canvas.Edges(shown, textSize);
        var text = new RectangleF(area.X + inset, area.Y, area.Width - inset * 2f, area.Height);
        if (typing != null)
        {
            typingShown = true;
            // One pixel stays free for a caret after the last character.
            var room = text.Width - 1f;
            typing.ScrolledBy = Math.Clamp(typing.ScrolledBy, MathF.Max(0f, edges[typing.Caret] - room), MathF.Min(edges[typing.Caret], MathF.Max(0f, edges[^1] - room)));
        }
        var left = text.X - (typing?.ScrolledBy ?? 0f);
        AddHit(id, area, null, locked == null, locked ?? tip, drag: x =>
        {
            var index = 0;
            for (var i = 1; i < edges.Length; i++)
                if (MathF.Abs(left + edges[i] - x) < MathF.Abs(left + edges[index] - x) && !(i < shown.Length && char.IsLowSurrogate(shown[i]))) index = i;
            if (Typing?.Id != id)
            {
                if (!pressing) return;
                Typing = new TextEntry(id, shown, maxLength, filter, change, entered) { CaretAt = new Vector2(left + edges[index], text.Y + text.Height / 2f - 8f) };
                Typing.Select(index, index);
                FollowTyping();
            }
            else if (pressing || index != Typing.Caret)
            {
                Typing.Select(pressing ? index : Typing.Anchor, index);
                FollowTyping();
            }
        });
        canvas.Fill(area, 7f, locked == null ? HoverFill(id, Field, FieldHover, FieldHover) : Mix(Card, Field, 0.6f));
        canvas.Stroke(RectangleF.Inflate(area, -0.5f, -0.5f), 6.5f, typing != null ? Accent : locked == null ? Border : Faded(Border));
        if (shown.Length == 0 && typing == null)
        {
            canvas.Text(hint, text, textSize, locked == null ? Muted : Faded(Muted));
            return;
        }
        var outer = PushClip(canvas, text);
        if (typing != null && typing.Anchor != typing.Caret)
        {
            var (from, to) = (edges[Math.Min(typing.Anchor, typing.Caret)], edges[Math.Max(typing.Anchor, typing.Caret)]);
            canvas.Fill(new RectangleF(left + from, text.Y + 4f, to - from, text.Height - 8f), 2f, Accent with { W = 0.45f });
        }
        canvas.Text(shown, new RectangleF(left, text.Y, edges[^1] + 4f, text.Height), textSize, locked == null ? Ink : Faded(Ink));
        if (typing != null)
        {
            var caret = left + edges[typing.Caret];
            typing.CaretAt = new Vector2(caret, text.Y + text.Height / 2f - 8f);
            if (CaretLit) canvas.Fill(new RectangleF(caret, text.Y + text.Height / 2f - 8f, 1f, 16f), 0f, Ink);
        }
        PopClip(canvas, outer);
    }

    // A control that changed under a held button needs a new press.
    protected void CancelPress()
    {
        if (pressed != HeaderId && ScrollAreas.All(area => area.BarId != pressed)) pressed = null;
    }

    private void PaintHeader(NativeCanvas canvas)
    {
        AddHit(HeaderId, new RectangleF(0f, 0f, size.X, HeaderHeight), null);
        PaintHeaderText(canvas);
        var x = size.X - 42f;
        if (CanClose)
        {
            var close = HeaderButton(canvas, "close", x, () => CloseRequested?.Invoke());
            canvas.Line(close.X - 4.5f, close.Y - 4.5f, close.X + 4.5f, close.Y + 4.5f, Ink);
            canvas.Line(close.X - 4.5f, close.Y + 4.5f, close.X + 4.5f, close.Y - 4.5f, Ink);
            x -= 34f;
        }
        if (CanCollapse)
        {
            var center = HeaderButton(canvas, "collapse", x, () =>
            {
                Collapsed = !Collapsed;
                CollapseToggled?.Invoke();
            });
            Chevron(canvas, center, Collapsed ? 1f : -1f, Ink);
            x -= 34f;
        }
        PaintHeaderButtons(canvas, x + 30f);
    }

    private Vector2 HeaderButton(NativeCanvas canvas, string id, float x, Action click)
    {
        var area = new RectangleF(x, 8f, 30f, 30f);
        AddHit(id, area, click);
        canvas.Fill(area, 8f, HoverFill(id, Base, FieldHover, Border));
        return new Vector2(area.X + 15f, area.Y + 15f);
    }

    protected void PaintSwitch(NativeCanvas canvas, string id, string label, string? detail, RectangleF area, bool on, Action<bool> set, string? locked = null, float detailTop = 27f)
    {
        AddHit(id, area, () => set(!on), locked == null, locked);
        var glow = Ease($"{id}:hover", locked == null && Hovered == id ? 1f : 0f, 0f);
        if (glow > 0f) canvas.Fill(RectangleF.Inflate(area, -4f, -4f), 7f, FieldHover with { W = 0.55f * glow });
        PaintLabel(canvas, label, detail, area, locked, detailTop);
        var t = Ease($"{id}:on", on ? 1f : 0f, on ? 1f : 0f);
        var track = new RectangleF(area.Right - 54f, area.Y + area.Height / 2f - 11f, 40f, 22f);
        var fill = Mix(Border, Accent, t);
        canvas.Fill(track, 11f, locked == null ? fill : Faded(fill));
        canvas.Fill(new RectangleF(track.X + 3f + 18f * t, track.Y + 3f, 16f, 16f), 8f, locked == null ? Ink : Faded(Ink));
    }

    protected static void PaintLabel(NativeCanvas canvas, string label, string? detail, RectangleF area, string? locked, float detailTop = 27f, float controlWidth = 90f)
    {
        var width = area.Width - controlWidth;
        canvas.Text(label, detail == null ? new RectangleF(area.X + 16f, area.Y, width, area.Height) : new RectangleF(area.X + 16f, area.Y + 7f, width, 20f),
            13.5f, locked == null ? Ink : Faded(Ink), bold: true);
        if (detail != null)
            canvas.Text(detail, new RectangleF(area.X + 16f, area.Y + detailTop, width, area.Height - detailTop - 7f), 11.5f, locked == null ? Muted : Faded(Muted), wrap: true);
    }

    protected void PaintQuietButton(NativeCanvas canvas, string id, string label, RectangleF area, Action click, bool enabled = true, string? hint = null, Vector4? tint = null)
    {
        AddHit(id, area, click, enabled, hint);
        var fill = tint is not { } color ? HoverFill(id, Field, FieldHover, Border) : HoverFill(id, Mix(Card, color, 0.28f), Mix(Card, color, 0.45f), Mix(Card, color, 0.18f));
        canvas.Fill(area, 7f, enabled ? fill : Mix(Card, Field, 0.6f));
        canvas.Stroke(RectangleF.Inflate(area, -0.5f, -0.5f), 6.5f, enabled ? tint ?? Border : Faded(Border));
        canvas.Text(label, area, 12f, enabled ? Ink : Faded(Ink), center: true);
    }

    protected static float QuietButtonWidth(NativeCanvas canvas, string label) => canvas.Measure(label, 12f).Width + 20f;

    protected static void PaintGroup(NativeCanvas canvas, RectangleF area, params ReadOnlySpan<float> dividers)
    {
        canvas.Fill(area, 10f, Mix(Card, Field, 0.45f));
        foreach (var y in dividers) canvas.Line(area.X + 14f, y, area.Right - 14f, y, Mix(Card, Border, 0.6f), 1f);
    }

    protected float ScrollPosition(ScrollArea scroll) => MathF.Round(Ease($"{scroll.BarId}:scroll", scroll.At, scroll.At, PixelSnap));

    // Puts the content at `at` without gliding there.
    protected void JumpTo(ScrollArea scroll, float at)
    {
        scroll.At = eased[$"{scroll.BarId}:scroll"] = eased[$"{scroll.BarId}:at"] = at;
        Dirty = true;
    }

    protected void SetContent(ScrollArea scroll, float height)
    {
        scroll.Overflow = MathF.Max(0f, height - scroll.Area.Height);
        if (scroll.At > scroll.Overflow) (scroll.At, Dirty) = (scroll.Overflow, true);
    }

    protected void PaintEdgeFade(NativeCanvas canvas, ScrollArea scroll, Vector4 color)
    {
        for (var i = 0; i < EdgeFade && scroll.Overflow > scroll.At; i++)
            canvas.Fill(new RectangleF(scroll.Area.X, scroll.Area.Bottom - EdgeFade + i, scroll.Area.Width, 1f), 0f, color with { W = (i + 1f) / EdgeFade });
    }

    protected void PaintScrollbar(NativeCanvas canvas, ScrollArea scroll)
    {
        if (scroll.Overflow <= 0f) return;
        var (id, area) = (scroll.BarId, scroll.Area);
        var thumb = ThumbHeight(scroll);
        var position = area.Y + 4f + (area.Height - 8f - thumb) * Math.Clamp(Ease($"{id}:at", scroll.At, scroll.At, PixelSnap) / scroll.Overflow, 0f, 1f);
        var bar = new RectangleF(area.Right - 8f, position, 5f, thumb);
        AddHit(id, new RectangleF(area.Right - 11f, position, 11f, thumb), null);
        canvas.Fill(bar, 2.5f, pressed == id ? Accent : HoverFill(id, Border, Muted, Accent));
    }

    private static float ThumbHeight(ScrollArea scroll)
        => MathF.Max(28f, (scroll.Area.Height - 8f) * scroll.Area.Height / (scroll.Area.Height + scroll.Overflow));

    private void DragScrollbar(float delta)
    {
        if (delta == 0f || pressed == null || ScrollAreas.FirstOrDefault(area => area.BarId == pressed) is not { } scroll) return;
        ScrollBy(scroll, delta * scroll.Overflow / (scroll.Area.Height - 8f - ThumbHeight(scroll)));
    }

    private void ScrollBy(ScrollArea scroll, float delta)
    {
        scroll.At = Math.Clamp(scroll.At + delta, 0f, scroll.Overflow);
        Dirty = true;
    }

    private Hit? HitAt(Vector2 point)
    {
        for (var i = hits.Count - 1; i >= 0; i--)
            if (hits[i].Area.Contains(point.X, point.Y)) return hits[i];
        return null;
    }

    protected string? HoveredHint() => Hovered == null ? null : hits.FirstOrDefault(hit => hit.Id == Hovered).Hint;

    protected bool Holding(string id) => pressed == id;

    protected bool Pressing(string id) => pressed == id && Hovered == id;

    protected void AddHit(string id, RectangleF area, Action? click, bool enabled = true, string? hint = null, Action<float>? drag = null)
        => hits.Add(new Hit(id, RectangleF.Intersect(area, clip), enabled, hint, click, drag));

    protected RectangleF PushClip(NativeCanvas canvas, RectangleF area)
    {
        var outer = clip;
        clip = RectangleF.Intersect(clip, area);
        canvas.PushClip(clip);
        return outer;
    }

    protected void PopClip(NativeCanvas canvas, RectangleF outer)
    {
        canvas.PopClip();
        clip = outer;
    }

    protected Vector4 HoverFill(string id, Vector4 idle, Vector4 hover, Vector4 press)
        => Pressing(id) ? press : Mix(idle, hover, Ease($"{id}:hover", Hovered == id ? 1f : 0f, 0f));

    // Moves a remembered value toward its target and asks for another paint until it arrives.
    protected float Ease(string key, float to, float initial, float snap = 0.01f)
    {
        var value = eased.GetValueOrDefault(key, initial);
        value += (to - value) * step;
        if (MathF.Abs(to - value) < snap) value = to;
        else Dirty = true;
        eased[key] = value;
        return value;
    }

    protected void RestartEase(string key) => eased.Remove(key);

    protected static void Chevron(NativeCanvas canvas, Vector2 center, float direction, Vector4 color)
    {
        var rise = 2.5f * direction;
        canvas.Line(center.X - 5f, center.Y - rise, center.X, center.Y + rise, color, 1.7f);
        canvas.Line(center.X, center.Y + rise, center.X + 5f, center.Y - rise, color, 1.7f);
    }

    protected static Vector4 Mix(Vector4 from, Vector4 to, float amount) => Vector4.Lerp(from, to, amount);

    protected static Vector4 Faded(Vector4 color) => color with { W = color.W * 0.45f };

    private static Vector4 Rgb(int hex) => new((hex >> 16 & 255) / 255f, (hex >> 8 & 255) / 255f, (hex & 255) / 255f, 1f);
}
