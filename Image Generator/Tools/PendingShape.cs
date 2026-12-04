using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Image_Generator.Utils;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Tools;

/// <summary>
/// A shape (rectangle or oval) that has been dragged out but is NOT yet baked
/// into the image. It renders as a dashed rubber rectangle with the shape
/// inside, drawn over the pre-edit image on every preview update. The user
/// can drag it (from inside) or resize it (from the bottom-right handle);
/// the next click anywhere else bakes it via CommitPaintedImage.
///
/// Owns the pre-edit base bitmap handed over by the stroke that created it,
/// so it disposes what the stroke would have. Hairlines (dashes, handle) are
/// sized in DISPLAY pixels via the display scale, so they stay thin at any
/// image zoom — the drawn image is at image resolution, where a 1px pen
/// would scale with the zoom.
/// </summary>
public class PendingShape : IDisposable
{
    /// <summary>Handle square size in DISPLAY pixels.</summary>
    public const double HandleSize = 12;

    private readonly ImageDocumentViewModel _document;
    private readonly Bitmap _base;
    private readonly Size _size;
    private RenderTargetBitmap? _previewCanvas;
    private double _displayScale = 1;

    public ShapeKind Kind { get; }
    public Rect Bounds { get; private set; }
    private Color _fill;
    private Color _border;
    private double _borderScale;
    private bool _invert;

    public PendingShape(ImageDocumentViewModel document, Bitmap baseImage,
        ShapeKind kind, Rect bounds, Color fill, Color border, double borderScale, bool invert)
    {
        _document = document;
        _base = baseImage;
        Kind = kind;
        Bounds = bounds;
        _fill = fill;
        _border = border;
        _borderScale = borderScale;
        _invert = invert;
        _size = new Size(
            Math.Max(1, _base.PixelSize.Width),
            Math.Max(1, _base.PixelSize.Height));
    }

    /// <summary>Sets the display scale (view sets this once arranged); hairlines stay 1 display px.</summary>
    public void SetDisplayScale(double scale)
    {
        if (Math.Abs(_displayScale - scale) < 0.0001)
            return;
        _displayScale = Math.Max(0.0001, scale);
        RenderPreview();
    }

    /// <summary>Live style updates (RGBA sliders, border scale, invert).</summary>
    public void SetStyle(Color fill, Color border, double borderScale, bool invert)
    {
        _fill = fill;
        _border = border;
        _borderScale = borderScale;
        _invert = invert;
        RenderPreview();
    }

    /// <summary>Moves/resizes the shape, then re-renders the preview.</summary>
    public void RenderPreviewAt(Rect bounds)
    {
        Bounds = bounds;
        RenderPreview();
    }

    /// <summary>Re-renders the preview (base + rubber rect + shape) and displays it.</summary>
    public void RenderPreview()
    {
        _previewCanvas?.Dispose();
        var rtb = new RenderTargetBitmap(
            new PixelSize((int)_size.Width, (int)_size.Height), new Vector(96, 96));
        using (var ctx = rtb.CreateDrawingContext())
        {
            ctx.DrawImage(_base, new Rect(0, 0, _size.Width, _size.Height));

            // Hairlines in image px = 1 display px after the display scale.
            var hairline = 1.0 / _displayScale;

            var dashed = new Pen(
                new SolidColorBrush(Colors.DodgerBlue), hairline,
                new DashStyle(DashStyle.Dash.Dashes, 0));
            ctx.DrawRectangle(null, dashed, Bounds);

            ImageUtils.DrawShape(ctx, Kind, Bounds, _fill, _border, _borderScale, _size, _invert);

            // resize handle: fixed display-pixel square at the bottom-right
            var handle = HandleSize / _displayScale;
            ctx.DrawRectangle(
                new SolidColorBrush(Colors.DodgerBlue),
                new Pen(new SolidColorBrush(Colors.White), hairline),
                new Rect(Bounds.Right - handle, Bounds.Bottom - handle, handle, handle));
        }
        _previewCanvas = rtb;
        _document.SetDisplayImage(rtb);
    }

    /// <summary>Bakes the shape into the image and commits it as the working image.</summary>
    public void Bake()
    {
        _previewCanvas?.Dispose();
        var final = new RenderTargetBitmap(
            new PixelSize((int)_size.Width, (int)_size.Height), new Vector(96, 96));
        using (var ctx = final.CreateDrawingContext())
        {
            ctx.DrawImage(_base, new Rect(0, 0, _size.Width, _size.Height));
            ImageUtils.DrawShape(ctx, Kind, Bounds, _fill, _border, _borderScale, _size, _invert);
        }
        _document.CommitPaintedImage(final);
        _base.Dispose();
    }

    public void Dispose()
    {
        // Abandoned (never baked): restore the untouched working image.
        _document.RestoreWorkingImageDisplay();
        _previewCanvas?.Dispose();
        _previewCanvas = null;
        _base.Dispose();
    }
}
