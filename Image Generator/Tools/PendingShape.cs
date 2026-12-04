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
    private readonly Bitmap? _stamp; // non-null for stamps (drawn instead of a vector shape)
    private readonly Size _size;
    private RenderTargetBitmap? _previewCanvas;
    private double _displayScale = 1;

    public ShapeKind Kind { get; }
    public Rect Bounds { get; private set; }
    private Color _fill;
    private Color _border;
    private double _borderScale;
    private bool _invert;
    private double _cornerRadius;

    /// <summary>Rotation about the shape's centre, in degrees (stamps only
    /// expose a rotate handle; harmless for vector kinds too).</summary>
    public double RotationAngle { get; private set; }

    /// <summary>Sets the rotation (degrees) and re-renders.</summary>
    public void SetRotation(double angleDegrees)
    {
        RotationAngle = angleDegrees;
        RenderPreview();
    }

    /// <summary>Matrix rotating about the shape's centre (for drawing).</summary>
    private Matrix RotationMatrix
    {
        get
        {
            var t = RotationAngle * Math.PI / 180.0;
            var cos = Math.Cos(t);
            var sin = Math.Sin(t);
            var cx = Bounds.X + Bounds.Width / 2;
            var cy = Bounds.Y + Bounds.Height / 2;
            // Rotation about (cx, cy): translate → rotate → translate back.
            return new Matrix(
                cos, sin, -sin, cos,
                cx - cos * cx + sin * cy,
                cy - sin * cx - cos * cy);
        }
    }

    public PendingShape(ImageDocumentViewModel document, Bitmap baseImage,
        ShapeKind kind, Rect bounds, Color fill, Color border, double borderScale, bool invert,
        double cornerRadius = 0, Bitmap? stamp = null)
    {
        _document = document;
        _base = baseImage;
        _stamp = stamp;
        Kind = kind;
        Bounds = bounds;
        _fill = fill;
        _border = border;
        _borderScale = borderScale;
        _invert = invert;
        _cornerRadius = cornerRadius;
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

    /// <summary>Live style updates (RGBA sliders, border scale, invert, radius).</summary>
    public void SetStyle(Color fill, Color border, double borderScale, bool invert,
        double cornerRadius)
    {
        _fill = fill;
        _border = border;
        _borderScale = borderScale;
        _invert = invert;
        _cornerRadius = cornerRadius;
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

            // The shape content rotates about its centre (stamps); the
            // rubber rectangle rotates WITH the stamp so it always contains
            // it, even for long-and-wide stamps at steep angles.
            using (ctx.PushTransform(RotationMatrix))
            {
                var dashed = new Pen(
                    new SolidColorBrush(Colors.DodgerBlue), hairline,
                    new DashStyle(DashStyle.Dash.Dashes, 0));
                ctx.DrawRectangle(null, dashed, Bounds);

                if (_stamp is not null)
                {
                    ctx.DrawImage(_stamp, Bounds);
                }
                else
                {
                    ImageUtils.DrawShape(ctx, Kind, Bounds, _fill, _border, _borderScale, _size, _invert, _cornerRadius);
                }
            }

            // Handles ride the ROTATED corners (they stay axis-aligned, but
            // track their corner as the shape turns).
            var handle = HandleSize / _displayScale;
            var br = RotationMatrix.Transform(new Point(Bounds.Right, Bounds.Bottom));

            // resize handle: display-pixel square centred on the rotated
            // bottom-right corner.
            ctx.DrawRectangle(
                new SolidColorBrush(Colors.DodgerBlue),
                new Pen(new SolidColorBrush(Colors.White), hairline),
                new Rect(br.X - handle / 2, br.Y - handle / 2, handle, handle));

            // rotate handle: display-pixel CIRCLE just outside the rotated
            // top-right corner (stamps only). The outward offset rotates
            // with the shape so the handle stays on its corner's diagonal.
            if (_stamp is not null)
            {
                var corner = new Point(Bounds.Right, Bounds.Top);
                var centre = new Point(Bounds.X + Bounds.Width / 2, Bounds.Y + Bounds.Height / 2);
                var off = corner - centre;
                var len = Math.Max(1, Math.Sqrt(off.X * off.X + off.Y * off.Y)); // unit outward vector
                var ux = off.X / len;
                var uy = off.Y / len;
                var dist = Math.Sqrt(Bounds.Width * Bounds.Width + Bounds.Height * Bounds.Height) / 2
                           + handle * 1.1; // just outside the rotated corner
                var rc = RotationMatrix.Transform(new Point(
                    centre.X + ux * dist, centre.Y + uy * dist));
                var r = handle * 0.6;
                ctx.DrawEllipse(
                    new SolidColorBrush(Colors.DodgerBlue),
                    new Pen(new SolidColorBrush(Colors.White), hairline),
                    rc, r, r);
            }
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
            using var rot = ctx.PushTransform(RotationMatrix);
            if (_stamp is not null)
                ctx.DrawImage(_stamp, Bounds);
            else
                ImageUtils.DrawShape(ctx, Kind, Bounds, _fill, _border, _borderScale, _size, _invert, _cornerRadius);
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
