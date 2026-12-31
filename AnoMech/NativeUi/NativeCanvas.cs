using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.Windows.Windows;

namespace AnoMech.NativeUi;

// Draws with the system's Direct2D/DirectWrite into a CPU bitmap, so nothing here touches the
// game's own D3D device. Coordinates are logical pixels; the target's DPI applies the scale.
internal sealed unsafe class NativeCanvas : IDisposable
{
    // DirectWrite substitutes an installed font when this one is missing or lacks a glyph.
    private const string FontFamily = "Microsoft JhengHei UI";

    private ComPtr<ID2D1Factory> d2d;
    private ComPtr<IDWriteFactory> dwrite;
    private ComPtr<IWICImagingFactory> wic;
    private ComPtr<IWICBitmap> bitmap;
    private ComPtr<ID2D1RenderTarget> target;
    private ComPtr<ID2D1SolidColorBrush> brush;
    private readonly Dictionary<(float Size, bool Bold), ComPtr<IDWriteTextFormat>> formats = [];
    private float scale;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public byte[] Pixels { get; private set; } = [];

    public NativeCanvas()
    {
        try
        {
            Check(D2D1CreateFactory(D2D1_FACTORY_TYPE.D2D1_FACTORY_TYPE_SINGLE_THREADED, __uuidof<ID2D1Factory>(), null, (void**)d2d.GetAddressOf()));
            Check(DWriteCreateFactory(DWRITE_FACTORY_TYPE.DWRITE_FACTORY_TYPE_SHARED, __uuidof<IDWriteFactory>(), (IUnknown**)dwrite.GetAddressOf()));
            var clsid = CLSID.CLSID_WICImagingFactory;
            Check(CoCreateInstance(&clsid, null, (uint)CLSCTX.CLSCTX_INPROC_SERVER, __uuidof<IWICImagingFactory>(), (void**)wic.GetAddressOf()));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Straight-alpha BGRA lands in Pixels: Dalamud's texture blending is not premultiplied.
    public void Render(float logicalWidth, float logicalHeight, float uiScale, Action<NativeCanvas> paint)
    {
        Resize((int)MathF.Ceiling(logicalWidth * uiScale), (int)MathF.Ceiling(logicalHeight * uiScale), uiScale);
        target.Get()->BeginDraw();
        target.Get()->Clear(null);
        paint(this);
        Check(target.Get()->EndDraw());
        fixed (byte* p = Pixels)
        {
            Check(bitmap.Get()->CopyPixels(null, (uint)Width * 4, (uint)Pixels.Length, p));
            for (byte* px = p, end = p + Pixels.Length; px < end; px += 4)
            {
                int alpha = px[3];
                if (alpha is 0 or 255) continue;
                px[0] = (byte)Math.Min(255, px[0] * 255 / alpha);
                px[1] = (byte)Math.Min(255, px[1] * 255 / alpha);
                px[2] = (byte)Math.Min(255, px[2] * 255 / alpha);
            }
        }
    }

    public void Offset(float x, float y)
    {
        var transform = Matrix3x2.CreateTranslation(x, y);
        target.Get()->SetTransform((D2D_MATRIX_3X2_F*)&transform);
    }

    public void Fill(RectangleF rect, float radius, Vector4 color)
    {
        var rounded = Rounded(rect, radius);
        target.Get()->FillRoundedRectangle(&rounded, Brush(color));
    }

    public void Stroke(RectangleF rect, float radius, Vector4 color, float width = 1f)
    {
        var rounded = Rounded(rect, radius);
        target.Get()->DrawRoundedRectangle(&rounded, Brush(color), width, null);
    }

    public void Line(float x0, float y0, float x1, float y1, Vector4 color, float width = 1.5f)
        => target.Get()->DrawLine(new D2D_POINT_2F { x = x0, y = y0 }, new D2D_POINT_2F { x = x1, y = y1 }, Brush(color), width, null);

    public void Text(string text, RectangleF rect, float size, Vector4 color, bool bold = false, bool center = false, bool wrap = false)
    {
        var format = Format(size, bold);
        format->SetTextAlignment(center ? DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_CENTER : DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_LEADING);
        format->SetWordWrapping(wrap ? DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_WRAP : DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        var box = Box(rect);
        fixed (char* p = text)
            target.Get()->DrawText(p, (uint)text.Length, format, &box, Brush(color), D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
    }

    public SizeF Measure(string text, float size, bool bold = false, float wrapWidth = float.MaxValue)
    {
        var format = Format(size, bold);
        format->SetWordWrapping(wrapWidth < float.MaxValue ? DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_WRAP : DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        using var layout = default(ComPtr<IDWriteTextLayout>);
        fixed (char* p = text)
            Check(dwrite.Get()->CreateTextLayout(p, (uint)text.Length, format, wrapWidth, float.MaxValue, layout.GetAddressOf()));
        DWRITE_TEXT_METRICS metrics;
        Check(layout.Get()->GetMetrics(&metrics));
        return new SizeF(metrics.width, metrics.height);
    }

    // How far each character of a line reaches, starting with zero.
    public float[] Edges(string text, float size)
    {
        var format = Format(size, bold: false);
        // Left centred by the last text drawn with it, a line this wide measures as nothing.
        format->SetTextAlignment(DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_LEADING);
        format->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        var edges = new float[text.Length + 1];
        fixed (char* p = text)
            for (var length = 1; length <= text.Length; length++)
            {
                using var layout = default(ComPtr<IDWriteTextLayout>);
                Check(dwrite.Get()->CreateTextLayout(p, (uint)length, format, float.MaxValue, float.MaxValue, layout.GetAddressOf()));
                DWRITE_TEXT_METRICS metrics;
                Check(layout.Get()->GetMetrics(&metrics));
                edges[length] = metrics.widthIncludingTrailingWhitespace;
            }
        return edges;
    }

    public void PushClip(RectangleF rect)
    {
        var box = Box(rect);
        target.Get()->PushAxisAlignedClip(&box, D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
    }

    public void PopClip() => target.Get()->PopAxisAlignedClip();

    public void Dispose()
    {
        foreach (var format in formats.Values) format.Dispose();
        formats.Clear();
        brush.Dispose();
        target.Dispose();
        bitmap.Dispose();
        wic.Dispose();
        dwrite.Dispose();
        d2d.Dispose();
    }

    private void Resize(int width, int height, float uiScale)
    {
        if (width == Width && height == Height && uiScale == scale) return;
        brush.Reset();
        target.Reset();
        bitmap.Reset();
        var format = GUID.GUID_WICPixelFormat32bppPBGRA;
        Check(wic.Get()->CreateBitmap((uint)width, (uint)height, &format, WICBitmapCreateCacheOption.WICBitmapCacheOnLoad, bitmap.GetAddressOf()));
        var properties = new D2D1_RENDER_TARGET_PROPERTIES
        {
            dpiX = 96f * uiScale,
            dpiY = 96f * uiScale,
            pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_PREMULTIPLIED },
        };
        Check(d2d.Get()->CreateWicBitmapRenderTarget(bitmap, &properties, target.GetAddressOf()));
        // ClearType assumes an opaque background and leaves colour fringes on this transparent one.
        target.Get()->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
        var color = default(DXGI_RGBA);
        Check(target.Get()->CreateSolidColorBrush(&color, null, brush.GetAddressOf()));
        (Width, Height, scale) = (width, height, uiScale);
        Pixels = new byte[width * height * 4];
    }

    private ID2D1Brush* Brush(Vector4 color)
    {
        brush.Get()->SetColor((DXGI_RGBA*)&color);
        return (ID2D1Brush*)brush.Get();
    }

    private IDWriteTextFormat* Format(float size, bool bold)
    {
        if (formats.TryGetValue((size, bold), out var cached)) return cached;
        ComPtr<IDWriteTextFormat> format = default;
        fixed (char* family = FontFamily)
        fixed (char* locale = "zh-TW")
            Check(dwrite.Get()->CreateTextFormat(family, null, bold ? DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_BOLD : DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL,
                DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, size, locale, format.GetAddressOf()));
        format.Get()->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        formats[(size, bold)] = format;
        return format;
    }

    private static D2D_RECT_F Box(RectangleF rect) => new() { left = rect.Left, top = rect.Top, right = rect.Right, bottom = rect.Bottom };

    private static D2D1_ROUNDED_RECT Rounded(RectangleF rect, float radius) => new() { rect = Box(rect), radiusX = radius, radiusY = radius };

    private static void Check(HRESULT result) => Marshal.ThrowExceptionForHR(result);
}
