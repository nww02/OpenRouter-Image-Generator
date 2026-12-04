using System;
using System.Collections.Generic;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia;
using Avalonia.Media;
using System.IO;
using Image_Generator.Tools;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Utils;

public static class ImageUtils
{
    public static Bitmap? CreateThumbnail(byte[] imageBytes, int maxWidth = 160)
    {
        try
        {
            using var ms = new MemoryStream(imageBytes);
            var bitmap = new Bitmap(ms);

            // Calculate scaled dimensions preserving aspect ratio
            double scale = (double)maxWidth / bitmap.PixelSize.Width;
            int thumbWidth = maxWidth;
            int thumbHeight = (int)(bitmap.PixelSize.Height * scale);

            // Create scaled bitmap
            return bitmap.CreateScaledBitmap(new PixelSize(thumbWidth, thumbHeight), BitmapInterpolationMode.HighQuality);
        }
        catch
        {
            return null;
        }
    }

    public static Bitmap? BytesToBitmap(byte[] imageBytes)
    {
        try
        {
            using var ms = new MemoryStream(imageBytes);
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Creates a deep copy of a bitmap by rendering it into a fresh
    /// RenderTargetBitmap at its native pixel size. Used for undo snapshots,
    /// which must not share pixels with the image being edited.
    /// </summary>
    public static Bitmap CloneBitmap(Bitmap source)
    {
        var size = new PixelSize(
            Math.Max(1, source.PixelSize.Width),
            Math.Max(1, source.PixelSize.Height));

        var clone = new RenderTargetBitmap(size, new Vector(96, 96));
        using (var ctx = clone.CreateDrawingContext())
        {
            ctx.DrawImage(source, new Avalonia.Rect(0, 0, size.Width, size.Height));
        }
        return clone;
    }

    /// <summary>
    /// Stamps a filled anti-aliased circle onto a copy of the source bitmap at
    /// true image resolution. Used by the paintbrush tool: display scale is
    /// irrelevant — a 512px brush on a 1024px-wide image covers half of it,
    /// however small the image is shown. The source bitmap is not modified.
    /// </summary>
    public static Bitmap StampCircle(Bitmap source, Point centre, double diameter, Color color)
    {
        var size = new PixelSize(
            Math.Max(1, source.PixelSize.Width),
            Math.Max(1, source.PixelSize.Height));

        var target = new RenderTargetBitmap(size, new Vector(96, 96));
        using (var ctx = target.CreateDrawingContext())
        {
            ctx.DrawImage(source, new Rect(0, 0, size.Width, size.Height));

            var brush = new SolidColorBrush(color);
            var pen = new Pen(brush, 1, null, PenLineCap.Round);
            ctx.DrawEllipse(brush, pen, centre, diameter / 2.0, diameter / 2.0);
        }
        return target;
    }

    /// <summary>
    /// The inverted-shape region: the full frame minus the hole, as one
    /// even-odd geometry (outer rectangle figure + inner hole figure). For an
    /// oval the hole is a true ellipse (four kappa bezier arcs), so the
    /// corners of the bounding box fill in like the rest of the frame.
    /// </summary>
    private static Geometry BuildFrameGeometry(Size full, ShapeKind kind, Rect hole)
    {
        const double Kappa = 0.5522847498;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.SetFillRule(FillRule.EvenOdd);

            // Outer figure: the whole image.
            g.BeginFigure(new Point(0, 0), true);
            g.LineTo(new Point(full.Width, 0));
            g.LineTo(new Point(full.Width, full.Height));
            g.LineTo(new Point(0, full.Height));
            g.EndFigure(true);

            // Inner figure: the hole.
            if (kind == ShapeKind.Oval)
            {
                var cx = hole.X + hole.Width / 2;
                var cy = hole.Y + hole.Height / 2;
                var rx = Math.Max(0.5, hole.Width / 2);
                var ry = Math.Max(0.5, hole.Height / 2);
                var kx = rx * Kappa;
                var ky = ry * Kappa;

                g.BeginFigure(new Point(cx - rx, cy), true);
                g.CubicBezierTo(new Point(cx - rx, cy - ky), new Point(cx - kx, cy - ry), new Point(cx, cy - ry));
                g.CubicBezierTo(new Point(cx + kx, cy - ry), new Point(cx + rx, cy - ky), new Point(cx + rx, cy));
                g.CubicBezierTo(new Point(cx + rx, cy + ky), new Point(cx + kx, cy + ry), new Point(cx, cy + ry));
                g.CubicBezierTo(new Point(cx - kx, cy + ry), new Point(cx - rx, cy + ky), new Point(cx - rx, cy));
                g.EndFigure(true);
            }
            else
            {
                g.BeginFigure(new Point(hole.X, hole.Y), true);
                g.LineTo(new Point(hole.Right, hole.Y));
                g.LineTo(new Point(hole.Right, hole.Bottom));
                g.LineTo(new Point(hole.X, hole.Bottom));
                g.EndFigure(true);
            }
        }
        return geo;
    }

    /// <summary>
    /// Draws the shape kind inside its bounds. The border thickness is a
    /// fraction of the shape's longest edge (0 = hairline-minimum, 1 = the
    /// whole edge). Invert mode makes the shape a HOLE: the surrounding image
    /// area (to the full-frame edges) is filled, and the shape itself is
    /// drawn border-only.
    /// </summary>
    public static void DrawShape(DrawingContext ctx, ShapeKind kind, Rect rect,
        Color fill, Color border, double borderScale, Size fullSize, bool invert)
    {
        var borderPx = Math.Max(1, borderScale * Math.Max(rect.Width, rect.Height));
        var brush = new SolidColorBrush(fill);

        if (invert)
        {
            // Frame: one even-odd geometry (outer full-frame rectangle +
            // inner hole figure) — no antialiasing seams between pieces, and
            // the oval hole is a true ellipse.
            var frame = BuildFrameGeometry(fullSize, kind, rect);
            ctx.DrawGeometry(brush, null, frame);

            var holePen = new Pen(new SolidColorBrush(border), borderPx,
                null, PenLineCap.Round, PenLineJoin.Round);
            if (kind == ShapeKind.Oval)
            {
                ctx.DrawEllipse(null, holePen,
                    new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2),
                    rect.Width / 2, rect.Height / 2);
            }
            else
            {
                ctx.DrawRectangle(null, holePen, rect);
            }
            return;
        }

        var pen = new Pen(
            new SolidColorBrush(border), borderPx,
            null, PenLineCap.Round, PenLineJoin.Round);

        if (kind == ShapeKind.Oval)
        {
            ctx.DrawEllipse(brush, pen,
                new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2),
                rect.Width / 2, rect.Height / 2);
        }
        else
        {
            ctx.DrawRectangle(brush, pen, rect);
        }
    }

    public static byte[]? BitmapToPngBytes(Bitmap bitmap)
    {
        try
        {
            using var ms = new MemoryStream();
            bitmap.Save(ms, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Draws one text annotation (outline stroke first, fill on top) into a
    /// drawing context at the given scale, with the origin at (x, y). Shared
    /// by the overlay renderer and the raster compositor so both draw
    /// identically.
    /// </summary>
    public static void DrawAnnotation(
        DrawingContext ctx, TextAnnotationViewModel a, double scale, Point origin)
    {
        // Empty annotations (a stray click with the text tool) have no
        // geometry — BuildGeometry returns null and DrawGeometry would NRE.
        if (string.IsNullOrWhiteSpace(a.Text))
            return;

        var ft = a.BuildFormattedText(scale);
        var geometry = ft.BuildGeometry(origin);
        if (geometry is null)
            return;

        if (a.OutlineScale > 0)
        {
            var outlinePen = new Pen(
                new SolidColorBrush(a.OutlineColor),
                Math.Max(0.5, a.GetOutlineWidthPx() * scale),
                null, PenLineCap.Round, PenLineJoin.Round);
            ctx.DrawGeometry(null, outlinePen, geometry);
        }

        ctx.DrawGeometry(new SolidColorBrush(a.FillColor), null, geometry);
    }

    /// <summary>
    /// Flattens the floating text stack onto the base image: a new bitmap at
    /// the image's native resolution with every annotation drawn at image
    /// scale. Used by every raster consumer of the "current view" (save,
    /// copy, SVG, image→prompt) — the live bitmap itself never contains the
    /// text; the overlay renders it vector-crisp until this moment.
    /// </summary>
    public static Bitmap CompositeAnnotations(Bitmap baseImage, IEnumerable<TextAnnotationViewModel> annotations)
    {
        var size = new PixelSize(
            Math.Max(1, baseImage.PixelSize.Width),
            Math.Max(1, baseImage.PixelSize.Height));

        var composite = new RenderTargetBitmap(size, new Vector(96, 96));
        using (var ctx = composite.CreateDrawingContext())
        {
            ctx.DrawImage(baseImage, new Rect(0, 0, size.Width, size.Height));
            foreach (var a in annotations)
                DrawAnnotation(ctx, a, 1.0, new Point(a.X, a.Y));
        }
        return composite;
    }
}