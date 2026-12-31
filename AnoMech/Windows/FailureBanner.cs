using System;
using System.Drawing;
using System.Numerics;
using AnoMech.Localization;
using AnoMech.NativeUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;

namespace AnoMech.Windows;

// The failure mark's stand-in when marks are turned off: without either, a failed mechanic nobody
// died to is easy to miss mid-fight. Only a picture on the background, so it never takes the mouse.
internal sealed class FailureBanner : IDisposable
{
    private const float HoldSeconds = 3f;
    private const float FadeSeconds = 1f;
    private const float Width = 900f;
    private const float TitleHeight = 64f;
    private static readonly Vector4 TitleColor = new(1f, 0.35f, 0.3f, 1f);

    private readonly Func<RawImageSpecification, byte[], IDalamudTextureWrap> upload;
    private readonly Action drawingFailed;
    private NativeCanvas? canvas;
    private IDalamudTextureWrap? texture;
    private float paintedScale;
    private string? reason;
    private float shownFor;
    private bool reported;

    public FailureBanner(Func<RawImageSpecification, byte[], IDalamudTextureWrap> upload, Action drawingFailed)
    {
        (this.upload, this.drawingFailed) = (upload, drawingFailed);
        Plugin.Game.MechanicFailed += OnMechanicFailed;
    }

    internal float Opacity => reason == null ? 0f : Math.Clamp(1f - (shownFor - HoldSeconds) / FadeSeconds, 0f, 1f);

    public void Dispose()
    {
        Plugin.Game.MechanicFailed -= OnMechanicFailed;
        Release();
    }

    private void OnMechanicFailed(string failure)
    {
        if (Plugin.Config.EnableMechanicResultMarks) return;
        reason = ZhTw.Text(failure);
        shownFor = paintedScale = 0f;
    }

    public void Draw()
    {
        if (reason == null) return;
        try
        {
            var viewport = ImGui.GetMainViewport();
            var scale = MathF.Min(ImGuiHelpers.GlobalScale, viewport.Size.X / Width);
            // The game's window has no size while minimized.
            if (scale > 0f)
            {
                if (scale != paintedScale) Paint(scale);
                var corner = Vector2.Round(viewport.Pos + new Vector2(viewport.Size.X * 0.5f, viewport.Size.Y * 0.3f) - texture!.Size / 2f);
                ImGui.GetBackgroundDrawList(viewport).AddImage(texture.Handle, corner, corner + texture.Size, Vector2.Zero, Vector2.One,
                    ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, Opacity)));
            }
            shownFor += ImGui.GetIO().DeltaTime;
            if (Opacity <= 0f) Release();
        }
        catch (Exception e)
        {
            Release();
            // The next failed mechanic tries again; one that keeps breaking is only worth saying once.
            if (reported) return;
            reported = true;
            Plugin.Log.Error($"[FailureBanner] Drawing failed; the next failed mechanic tries again. {e}");
            drawingFailed();
        }
    }

    private void Release()
    {
        texture?.Dispose();
        canvas?.Dispose();
        (texture, canvas, reason) = (null, null, null);
    }

    private void Paint(float scale)
    {
        canvas ??= new NativeCanvas();
        const float textWidth = Width - 40f;
        var reasonHeight = MathF.Ceiling(canvas.Measure(reason!, 18f, wrapWidth: textWidth).Height) + 8f;
        canvas.Render(Width, TitleHeight + reasonHeight, scale, target =>
        {
            Outlined(target, "機制失敗", new RectangleF(20f, 0f, textWidth, TitleHeight), 46f, TitleColor, bold: true);
            Outlined(target, reason!, new RectangleF(20f, TitleHeight, textWidth, reasonHeight), 18f, Vector4.One, bold: false);
        });
        var next = upload(RawImageSpecification.Bgra32(canvas.Width, canvas.Height), canvas.Pixels);
        texture?.Dispose();
        texture = next;
        paintedScale = scale;
    }

    private static void Outlined(NativeCanvas canvas, string text, RectangleF area, float size, Vector4 color, bool bold)
    {
        foreach (var (x, y) in new[] { (-1.5f, 0f), (1.5f, 0f), (0f, -1.5f), (0f, 1.5f), (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) })
            canvas.Text(text, area with { X = area.X + x, Y = area.Y + y }, size, new Vector4(0f, 0f, 0f, 0.55f), bold, center: true, wrap: true);
        canvas.Text(text, area, size, color, bold, center: true, wrap: true);
    }
}
