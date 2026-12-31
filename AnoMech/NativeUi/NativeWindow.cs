using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;

namespace AnoMech.NativeUi;

// Puts a panel on screen as one image on ImGui's background draw list, and keeps the mouse from the
// game while the pointer is on it. No ImGui window or widget is involved, and the keyboard stays
// with the game except while a text field is typed into (TextEntry). `anchor` is where it first opens, as a fraction of the free screen.
internal class NativeWindow(string name, Vector2 anchor, Func<bool, NativePanel> create, Func<RawImageSpecification, byte[], IDalamudTextureWrap> upload) : IDisposable
{
    private NativeCanvas? canvas;
    private NativePanel? panel;
    private IDalamudTextureWrap? texture;
    private Vector2? position;
    private Vector2 grab;
    private bool moved;
    private float paintedScale;
    private (Vector2 Pos, Vector2 Size, float Scale) placedFor;
    private bool wasOpen;

    public virtual bool IsOpen { get; set; }
    // Closed by a drawing error and not opened since.
    public bool Failed { get; private set; }
    internal int Failures { get; private set; }
    internal bool JustOpened => IsOpen && !wasOpen;
    internal Vector2 Position => position ?? default;
    internal NativePanel? Panel => panel;
    internal float Scale => paintedScale;

    // Where the last frame drew it.
    internal bool Covers(Vector2 point) => IsOpen && panel != null && paintedScale > 0f && panel.Contains((point - Position) / paintedScale);

    // `onTop` is whether no other window covers this one at the pointer.
    public void Draw(bool onTop)
    {
        if (!IsOpen)
        {
            if (wasOpen) panel?.ReleasePointer();
            wasOpen = false;
            return;
        }
        wasOpen = true;
        Failed = false;
        try
        {
            DrawPanel(onTop);
        }
        catch (Exception e)
        {
            Plugin.Log.Error($"[NativeWindow] Drawing {name} failed, so it closed; opening it again builds a new one. {e}");
            IsOpen = false;
            Release();
            Failed = true;
            Failures++;
        }
    }

    public void Reopen()
    {
        Failed = false;
        IsOpen = true;
    }

    private void DrawPanel(bool onTop)
    {
        if (panel == null)
        {
            canvas = new NativeCanvas();
            panel = create(Place?.Collapsed == true);
            panel.CloseRequested += () => IsOpen = false;
            panel.CollapseToggled += () => RememberPlace(panel.Collapsed);
        }

        var io = ImGui.GetIO();
        var viewport = ImGui.GetMainViewport();
        var room = viewport.Size / (panel.Size + new Vector2(NativePanel.Shadow * 2f));
        var scale = MathF.Min(ImGuiHelpers.GlobalScale, MathF.Min(room.X, room.Y));
        // The game's window has no size while minimized.
        if (scale <= 0f) return;
        var origin = PlaceOn(viewport, scale);
        var pointer = (io.MousePos - origin) / scale;
        var over = onTop && panel.Contains(pointer);
        if (over) CaptureMouse(io);

        var wasDragging = panel.DraggingHeader;
        var dirty = panel.Update(pointer, over, io.MouseClicked[0], io.MouseDown[0], io.MouseWheel, io.DeltaTime);
        if (!IsOpen) return;
        if (panel.DraggingHeader)
        {
            if (!wasDragging) grab = io.MousePos - origin;
            // The header stays reachable however far the pointer goes.
            var reach = new Vector2(panel.Size.X / 2f, NativePanel.HeaderHeight) * scale;
            var next = Vector2.Round(Vector2.Clamp(io.MousePos - grab, viewport.Pos - new Vector2(reach.X, 0f), viewport.Pos + viewport.Size - reach));
            moved |= next != origin;
            position = origin = next;
        }
        else if (moved)
        {
            moved = false;
            // The panel folds itself for a run, which is not the player's choice to keep.
            RememberPlace(Place?.Collapsed == true);
        }

        if (panel.Typing is { } typing)
        {
            var held = typing.Run(origin + typing.CaretAt * scale, viewport);
            if (typing.Moved) panel.FollowTyping();
            if (!held && panel.Typing == typing) panel.StopTyping();
            dirty |= typing.Moved || !held;
        }

        if (dirty || scale != paintedScale) Repaint(scale, io.DeltaTime);
        var corner = origin - new Vector2(NativePanel.Shadow * scale);
        ImGui.GetBackgroundDrawList(viewport).AddImage(texture!.Handle, corner, corner + texture.Size);
    }

    public void Dispose()
    {
        IsOpen = false;
        Release();
    }

    private void Release()
    {
        texture?.Dispose();
        canvas?.Dispose();
        (texture, canvas, panel) = (null, null, null);
    }

    // Nothing remembered when the settings file holds no list or no usable place.
    private NativeWindowPlace? Place
        => Plugin.Config.NativeWindows?.GetValueOrDefault(name) is { } place && float.IsFinite(place.X) && float.IsFinite(place.Y) ? place : null;

    private void RememberPlace(bool collapsed)
    {
        var at = Position - ImGui.GetMainViewport().Pos;
        (Plugin.Config.NativeWindows ??= [])[name] = new NativeWindowPlace { X = at.X, Y = at.Y, Collapsed = collapsed };
        Plugin.Config.Save();
    }

    // Where it was last dragged, moved back on screen when the screen or scale changes.
    private Vector2 PlaceOn(ImGuiViewportPtr viewport, float scale)
    {
        var space = viewport.Size - panel!.Size * scale;
        var origin = position ?? viewport.Pos + (Place is { } place ? new Vector2(place.X, place.Y) : space * anchor);
        if (placedFor != (viewport.Pos, viewport.Size, scale)) origin = Vector2.Round(Vector2.Clamp(origin, viewport.Pos, viewport.Pos + space));
        placedFor = (viewport.Pos, viewport.Size, scale);
        position = origin;
        return origin;
    }

    // Dalamud keeps a mouse message from the game when WantCaptureMouse is set as it arrives.
    private static void CaptureMouse(ImGuiIOPtr io)
    {
        // An owned button keeps ImGui capturing until it is released, whatever happens to this
        // window: Dalamud loses track of a held button whose release it doesn't capture.
        for (var button = 0; button < io.MouseDown.Length; button++)
            if (io.MouseClicked[button]) io.MouseDownOwned[button] = true;
        io.WantCaptureMouse = true;
        // Dalamud decides the cursor's shape right after the next NewFrame, before this runs again.
        ImGui.SetNextFrameWantCaptureMouse(true);
    }

    private void Repaint(float scale, float deltaSeconds)
    {
        const float margin = NativePanel.Shadow;
        canvas!.Render(panel!.Size.X + margin * 2f, panel.Size.Y + margin * 2f, scale, target =>
        {
            target.Offset(margin, margin);
            panel.Paint(target, deltaSeconds);
        });
        var next = upload(RawImageSpecification.Bgra32(canvas.Width, canvas.Height), canvas.Pixels);
        texture?.Dispose();
        texture = next;
        paintedScale = scale;
    }
}

// Where the player left a window, from the game picture's corner.
public sealed class NativeWindowPlace
{
    public float X { get; set; }
    public float Y { get; set; }
    public bool Collapsed { get; set; }
}
