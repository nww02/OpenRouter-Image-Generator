using System;
using System.Collections.Generic;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia;
using Avalonia.Media;
using System.IO;
using SkiaSharp;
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
    /// oval the hole is a true ellipse (four kappa bezier arcs); for a
    /// rectangle with a corner radius the hole is a rounded rect.
    /// </summary>
    private static Geometry BuildFrameGeometry(Size full, ShapeKind kind, Rect hole, double cornerRadius)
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
            else if (cornerRadius > 0)
            {
                AppendRoundedRect(g, hole, cornerRadius);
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

    /// <summary>Appends a closed rounded-rectangle figure (arcs at corners).</summary>
    private static void AppendRoundedRect(StreamGeometryContext g, Rect r, double radius)
    {
        var rad = Math.Clamp(radius, 0, Math.Min(r.Width, r.Height) / 2);
        g.BeginFigure(new Point(r.X + rad, r.Y), true);
        g.LineTo(new Point(r.Right - rad, r.Y));
        g.ArcTo(new Point(r.Right, r.Y + rad), new Size(rad, rad), 0, false, SweepDirection.Clockwise);
        g.LineTo(new Point(r.Right, r.Bottom - rad));
        g.ArcTo(new Point(r.Right - rad, r.Bottom), new Size(rad, rad), 0, false, SweepDirection.Clockwise);
        g.LineTo(new Point(r.X + rad, r.Bottom));
        g.ArcTo(new Point(r.X, r.Bottom - rad), new Size(rad, rad), 0, false, SweepDirection.Clockwise);
        g.LineTo(new Point(r.X, r.Y + rad));
        g.ArcTo(new Point(r.X + rad, r.Y), new Size(rad, rad), 0, false, SweepDirection.Clockwise);
        g.EndFigure(true);
    }

    /// <summary>
    /// Draws the shape kind inside its bounds. The border thickness is a
    /// fraction of the shape's longest edge (0 = hairline-minimum, 1 = the
    /// whole edge). Invert mode makes the shape a HOLE: the surrounding image
    /// area (to the full-frame edges) is filled, and the shape itself is
    /// drawn border-only. cornerRadius rounds the rectangle's corners.
    /// </summary>
    public static void DrawShape(DrawingContext ctx, ShapeKind kind, Rect rect,
        Color fill, Color border, double borderScale, Size fullSize, bool invert,
        double cornerRadius = 0)
    {
        var borderPx = Math.Max(1, borderScale * Math.Max(rect.Width, rect.Height));
        var brush = new SolidColorBrush(fill);
        var radius = kind == ShapeKind.Rectangle
            ? Math.Clamp(cornerRadius, 0, Math.Min(rect.Width, rect.Height) / 2)
            : 0;

        if (invert)
        {
            // Frame: one even-odd geometry (outer full-frame rectangle +
            // inner hole figure) — no antialiasing seams between pieces, and
            // the oval hole is a true ellipse.
            var frame = BuildFrameGeometry(fullSize, kind, rect, radius);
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
                var hole = new StreamGeometry();
                using (var g = hole.Open())
                    AppendRoundedRect(g, rect, radius);
                ctx.DrawGeometry(null, holePen, hole);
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
            ctx.DrawRectangle(brush, pen, rect, radius, radius);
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
// ----------------------------------------------------------------- pixel ops

public static class PixelOps
{
    /// <summary>Avalonia Bitmap → SkiaSharp bitmap (PNG round-trip, alpha safe).</summary>
    public static SKBitmap Decode(Bitmap source)
    {
        using var ms = new MemoryStream(ImageUtils.BitmapToPngBytes(source)!);
        return SKBitmap.Decode(ms);
    }

    /// <summary>SkiaSharp bitmap → Avalonia Bitmap (PNG round-trip).</summary>
    public static Bitmap Encode(SKBitmap sk)
    {
        using var img = SKImage.FromBitmap(sk);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var ms = new MemoryStream(data.ToArray());
        return new Bitmap(ms);
    }

    private static SKBitmap CloneEmpty(SKBitmap src)
        => new(src.Info);

    /// <summary>Flood fill / mask: BFS from the start pixel, matching pixels
    /// whose per-channel difference from the START pixel is within tolerance.
    /// Returns the matched mask; fill/clear apply to it.</summary>
    public static bool[,] FloodMask(SKBitmap bmp, Point start, double tolerance)
    {
        int sx = Math.Clamp((int)start.X, 0, bmp.Width - 1);
        int sy = Math.Clamp((int)start.Y, 0, bmp.Height - 1);
        var target = bmp.GetPixel(sx, sy);
        var mask = new bool[bmp.Width, bmp.Height];
        var tol2 = 4 * tolerance * tolerance; // squared per-channel sum budget

        var queue = new Queue<(int x, int y)>();
        mask[sx, sy] = true;
        queue.Enqueue((sx, sy));

        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            foreach (var (nx, ny) in Neighbours(x, y, bmp.Width, bmp.Height))
            {
                if (mask[nx, ny])
                    continue;
                var p = bmp.GetPixel(nx, ny);
                var dr = p.Red - target.Red;
                var dg = p.Green - target.Green;
                var db = p.Blue - target.Blue;
                var da = p.Alpha - target.Alpha;
                if (dr * dr + dg * dg + db * db + da * da <= tol2)
                {
                    mask[nx, ny] = true;
                    queue.Enqueue((nx, ny));
                }
            }
        }
        return mask;
    }

    private static IEnumerable<(int x, int y)> Neighbours(int x, int y, int w, int h)
    {
        if (x > 0) yield return (x - 1, y);
        if (x < w - 1) yield return (x + 1, y);
        if (y > 0) yield return (x, y - 1);
        if (y < h - 1) yield return (x, y + 1);
    }

    /// <summary>Fills the flood-matched region with the given colour.</summary>
    public static Bitmap FloodFill(Bitmap source, Point start, Color color, double tolerance)
    {
        var sk = Decode(source);
        var mask = FloodMask(sk, start, tolerance);
        var fill = new SKColor(color.R, color.G, color.B, color.A);
        for (var y = 0; y < sk.Height; y++)
            for (var x = 0; x < sk.Width; x++)
                if (mask[x, y])
                    sk.SetPixel(x, y, fill);
        return Encode(sk);
    }

    /// <summary>Clears the flood-matched region to transparent ("delete").</summary>
    public static Bitmap FloodClear(Bitmap source, Point start, double tolerance)
    {
        var sk = Decode(source);
        var mask = FloodMask(sk, start, tolerance);
        for (var y = 0; y < sk.Height; y++)
            for (var x = 0; x < sk.Width; x++)
                if (mask[x, y])
                    sk.SetPixel(x, y, SKColors.Transparent);
        return Encode(sk);
    }

    /// <summary>
    /// Draws the source into a fresh bitmap through one Skia paint (image
    /// filter or colour filter) and returns the FILTERED bitmap. Every
    /// filter effect funnels through here — the drawn-into clone is what
    /// gets encoded, never the untouched source.
    /// </summary>
    private static Bitmap ApplyFilter(Bitmap source, Action<SKPaint> configure)
    {
        var sk = Decode(source);
        var target = CloneEmpty(sk);
        using (var surface = new SKCanvas(target))
        using (var paint = new SKPaint())
        {
            configure(paint);
            surface.DrawBitmap(sk, 0, 0, paint);
            surface.Flush();
        }
        return Encode(target);
    }

    /// <summary>
    /// Applies a whole-image effect to a CIRCULAR region only: extracts the
    /// circle's bounding box, runs the effect on just that sub-image, and
    /// pastes it back. Powers the click-to-apply behaviour of the blur /
    /// sharpen / saturation / brightness-contrast tools with their Size
    /// slider (the circle's radius in image px).
    /// </summary>
    public static Bitmap ApplyRegion(Bitmap source, Point centre, double radius, Func<Bitmap, Bitmap> op)
    {
        var sk = Decode(source);
        var w = sk.Width;
        var h = sk.Height;

        var x0 = Math.Clamp((int)(centre.X - radius), 0, w - 1);
        var x1 = Math.Clamp((int)Math.Ceiling(centre.X + radius), x0 + 1, w);
        var y0 = Math.Clamp((int)(centre.Y - radius), 0, h - 1);
        var y1 = Math.Clamp((int)Math.Ceiling(centre.Y + radius), y0 + 1, h);
        var rw = x1 - x0;
        var rh = y1 - y0;

        // Extract the region, process it, paste it back 1:1.
        using var regionSk = new SKBitmap(new SKImageInfo(rw, rh));
        using (var c = new SKCanvas(regionSk))
            c.DrawBitmap(sk, new SKRect(x0, y0, x1, y1), new SKRect(0, 0, rw, rh));

        var regionBmp = Encode(regionSk);
        Bitmap processed;
        try
        {
            processed = op(regionBmp);
        }
        finally
        {
            regionBmp.Dispose();
        }
        using var processedSk = Decode(processed);
        processed.Dispose();

        using (var canvas = new SKCanvas(sk))
            canvas.DrawBitmap(processedSk, new SKRect(0, 0, rw, rh), new SKRect(x0, y0, x1, y1));
        return Encode(sk);
    }

    /// <summary>Region blur (circle under the click, Size slider radius).</summary>
    public static Bitmap ApplyBlurRegion(Bitmap source, Point centre, double radius, double sigma) =>
        ApplyRegion(source, centre, radius, b => ApplyBlur(b, sigma));

    /// <summary>Region sharpen.</summary>
    public static Bitmap ApplySharpenRegion(Bitmap source, Point centre, double radius, double amount) =>
        ApplyRegion(source, centre, radius, b => ApplySharpen(b, amount));

    /// <summary>Region saturation.</summary>
    public static Bitmap ApplySaturationRegion(Bitmap source, Point centre, double radius, double saturation) =>
        ApplyRegion(source, centre, radius, b => ApplySaturation(b, saturation));

    /// <summary>Region brightness/contrast.</summary>
    public static Bitmap ApplyBrightnessContrastRegion(Bitmap source, Point centre, double radius,
        double brightness, double contrast) =>
        ApplyRegion(source, centre, radius, b => ApplyBrightnessContrast(b, brightness, contrast));

    /// <summary>Gaussian blur via Skia's image filter (sigma = radius strength).</summary>
    public static Bitmap ApplyBlur(Bitmap source, double sigma)
    {
        var s = (float)Math.Max(0.5, sigma);
        return ApplyFilter(source, p => p.ImageFilter = SKImageFilter.CreateBlur(s, s));
    }

    /// <summary>
    /// Manual 3x3 convolution on UNPREMULTIPLIED pixels: Skia's own matrix
    /// convolution runs in premultiplied space, where the kernel's negative
    /// taps clamp to black on anything with alpha (the sharpen "goes black"
    /// bug). Alpha is preserved; RGB is clamped per channel.
    /// </summary>
    private static SKColor[] Convolve(SKColor[] src, int w, int h, float[] kernel)
    {
        var dst = new SKColor[src.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                float r = 0, g = 0, b = 0;
                for (var ky = -1; ky <= 1; ky++)
                {
                    var sy = Math.Clamp(y + ky, 0, h - 1);
                    for (var kx = -1; kx <= 1; kx++)
                    {
                        var sx = Math.Clamp(x + kx, 0, w - 1);
                        var c = src[sy * w + sx];
                        var kv = kernel[(ky + 1) * 3 + (kx + 1)];
                        r += c.Red * kv;
                        g += c.Green * kv;
                        b += c.Blue * kv;
                    }
                }
                dst[y * w + x] = new SKColor(
                    ClampByte(r), ClampByte(g), ClampByte(b), src[y * w + x].Alpha);
            }
        }
        return dst;
    }

    private static byte ClampByte(float v) => (byte)Math.Clamp(v, 0, 255);

    private static Bitmap ApplyConvolution(Bitmap source, float[] kernel)
    {
        var sk = Decode(source);
        var px = sk.Pixels;
        sk.Pixels = Convolve(px, sk.Width, sk.Height, kernel);
        return Encode(sk);
    }

    /// <summary>
    /// Sharpen (3x3 convolution) with an amount blend: amount 0 is the
    /// identity, 1 the classic sharpen kernel, higher over-sharpens.
    /// Kernel = identity*(1-a) + sharpen*a → centre 1+4a, orthogonal sides
    /// -a, corners 0 — so the kernel sums to exactly 1 and brightness is
    /// preserved at every amount (corners included would sum to 1-4a and
    /// drive the image toward black).
    /// </summary>
    public static Bitmap ApplySharpen(Bitmap source, double amount)
    {
        var a = (float)Math.Max(0, amount);
        return ApplyConvolution(source, new float[] { 0, -a, 0, -a, 1 + 4 * a, -a, 0, -a, 0 });
    }

    /// <summary>
    /// Edge detect: Sobel gradient magnitude over luminance. Parameters:
    /// scale = gradient sensitivity (multiplies the raw response, so lower
    /// keeps only strong edges); emphasis = output gain that stretches the
    /// brightness of the detected edges (the magnitudes are auto-normalised
    /// to the image's own strongest edge first); invert = edges dark on
    /// white instead of white on black. Alpha is preserved.
    /// </summary>
    public static Bitmap ApplyEdgeDetect(Bitmap source, double scale = 1, double emphasis = 1, bool invert = false)
    {
        var sk = Decode(source);
        var w = sk.Width;
        var h = sk.Height;
        var px = sk.Pixels;

        // Luminance plane for the gradient.
        var lum = new float[w * h];
        for (var i = 0; i < px.Length; i++)
            lum[i] = px[i].Red * 0.299f + px[i].Green * 0.587f + px[i].Blue * 0.114f;

        var dst = new SKColor[px.Length];
        var maxMag = 0f;

        // Pass 1: gradient magnitudes (scaled), remember the strongest.
        var mag = new float[px.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                float L(int xx, int yy) => lum[Math.Clamp(yy, 0, h - 1) * w + Math.Clamp(xx, 0, w - 1)];

                var gx = L(x - 1, y - 1) + 2 * L(x - 1, y) + L(x - 1, y + 1)
                       - L(x + 1, y - 1) - 2 * L(x + 1, y) - L(x + 1, y + 1);
                var gy = L(x - 1, y - 1) + 2 * L(x, y - 1) + L(x + 1, y - 1)
                       - L(x - 1, y + 1) - 2 * L(x, y + 1) - L(x + 1, y + 1);
                var m = (float)Math.Sqrt(gx * gx + gy * gy) * (float)scale;
                mag[y * w + x] = m;
                if (m > maxMag)
                    maxMag = m;
            }
        }

        // Pass 2: normalise to the strongest edge, apply the emphasis gain,
        // optionally invert. Flat images (maxMag 0) go fully black/white.
        var norm = maxMag > 0 ? 255f / maxMag : 0f;
        for (var i = 0; i < px.Length; i++)
        {
            var v = maxMag > 0 ? Math.Clamp(mag[i] * norm * (float)emphasis, 0, 255) : 0;
            if (invert)
                v = 255 - v;
            var b = (byte)v;
            dst[i] = new SKColor(b, b, b, px[i].Alpha);
        }
        sk.Pixels = dst;
        return Encode(sk);
    }

    /// <summary>Colour-matrix ops (grayscale, negative) via Skia colour filters.</summary>
    private static Bitmap ApplyColorMatrix(Bitmap source, float[] matrix)
    {
        var m = matrix;
        return ApplyFilter(source, p => p.ColorFilter = SKColorFilter.CreateColorMatrix(m));
    }

    public static Bitmap ApplyGrayscale(Bitmap source) => ApplyColorMatrix(source, new float[]
    {
        0.33f, 0.33f, 0.33f, 0, 0,
        0.33f, 0.33f, 0.33f, 0, 0,
        0.33f, 0.33f, 0.33f, 0, 0,
        0, 0, 0, 1, 0,
    });

    /// <summary>Sepia (classic warm-tone matrix).</summary>
    public static Bitmap ApplySepia(Bitmap source) => ApplyColorMatrix(source, new float[]
    {
        0.393f, 0.769f, 0.189f, 0, 0,
        0.349f, 0.686f, 0.168f, 0, 0,
        0.272f, 0.534f, 0.131f, 0, 0,
        0, 0, 0, 1, 0,
    });

    /// <summary>
    /// Saturation: -100 = fully desaturated (grayscale), 0 = unchanged,
    /// +100 = double saturation. Standard luminance-preserving matrix.
    /// </summary>
    public static Bitmap ApplySaturation(Bitmap source, double saturation)
    {
        var s = (float)Math.Clamp(saturation / 100.0 + 1.0, 0, 4);
        const float lr = 0.213f, lg = 0.715f, lb = 0.072f;
        return ApplyColorMatrix(source, new float[]
        {
            (1 - s) * lr + s, (1 - s) * lg, (1 - s) * lb, 0, 0,
            (1 - s) * lr, (1 - s) * lg + s, (1 - s) * lb, 0, 0,
            (1 - s) * lr, (1 - s) * lg, (1 - s) * lb + s, 0, 0,
            0, 0, 0, 1, 0,
        });
    }

    /// <summary>
    /// Brightness (-100..100, added to each channel) and contrast
    /// (-100..100, standard W/V pivot-128 formula), via one colour matrix.
    /// </summary>
    public static Bitmap ApplyBrightnessContrast(Bitmap source, double brightness, double contrast)
    {
        var b = (float)Math.Clamp(brightness, -100, 100);
        var c = Math.Clamp(contrast, -100, 100);
        // W/V formula: f = (259(C+255)) / (255(259-C)), C in -255..255.
        var f = (float)((259 * (c * 2.55 + 255)) / (255 * (259 - c * 2.55)));
        var off = 128f - f * 128f + b * 2.55f;
        return ApplyColorMatrix(source, new float[]
        {
            f, 0, 0, 0, off / 255f,
            0, f, 0, 0, off / 255f,
            0, 0, f, 0, off / 255f,
            0, 0, 0, 1, 0,
        });
    }

    /// <summary>
    /// Scales the image by the given factor (4, 2, 0.5, 0.25 …). Clamped to
    /// the app's size limits: at least 1×1, at most 3000×2000 — for upscales
    /// the FACTOR is reduced so both axes stay within the maximum, which
    /// preserves the aspect ratio (clamping the axes independently would
    /// distort it). Linear sampling: smooth rescales (stepped mosaics are
    /// the Pixelate tool's job). Alpha is preserved.
    /// </summary>
    public static Bitmap ApplyScale(Bitmap source, double factor)
    {
        const int maxW = 3000, maxH = 2000;
        var sk = Decode(source);

        factor = Math.Max(0, factor);
        var newW = (int)Math.Max(1, Math.Round(sk.Width * factor));
        var newH = (int)Math.Max(1, Math.Round(sk.Height * factor));

        if (newW > maxW || newH > maxH)
        {
            var lim = Math.Min(maxW / (double)sk.Width, maxH / (double)sk.Height);
            newW = (int)Math.Max(1, Math.Floor(sk.Width * lim));
            newH = (int)Math.Max(1, Math.Floor(sk.Height * lim));
        }

        if (newW == sk.Width && newH == sk.Height)
        {
            sk.Dispose();
            return ImageUtils.CloneBitmap(source);
        }

        var target = new SKBitmap(newW, newH);
        using (var c = new SKCanvas(target))
            c.DrawBitmap(sk, new SKRect(0, 0, sk.Width, sk.Height),
                new SKRect(0, 0, newW, newH),
                new SKSamplingOptions(SKFilterMode.Linear), null);
        sk.Dispose();
        return Encode(target);
    }

    /// <summary>Rotates by 90° steps (90 CW, 90 CCW, 180) with pixel reindexing.</summary>
    public static Bitmap ApplyRotate(Bitmap source, int degrees)
    {
        var sk = Decode(source);
        var w = sk.Width;
        var h = sk.Height;
        var px = sk.Pixels;
        var dw = degrees == 180 ? w : h;
        var dh = degrees == 180 ? h : w;
        var dst = new SKColor[px.Length];

        for (var y = 0; y < dh; y++)
        {
            for (var x = 0; x < dw; x++)
            {
                // Destination → source mapping per rotation.
                int sx;
                int sy;
                switch (degrees)
                {
                    case 90:
                        sx = y; sy = h - 1 - x;      // 90° CW
                        break;
                    case -90:
                    case 270:
                        sx = w - 1 - y; sy = x;      // 90° CCW
                        break;
                    default:
                        sx = w - 1 - x; sy = h - 1 - y; // 180°
                        break;
                }
                dst[y * dw + x] = px[sy * w + sx];
            }
        }
        return Encode(new SKBitmap(new SKImageInfo(dw, dh)) { Pixels = dst });
    }

    /// <summary>Flips horizontally or vertically, alpha preserved.</summary>
    public static Bitmap ApplyFlip(Bitmap source, bool horizontal)
    {
        var sk = Decode(source);
        var w = sk.Width;
        var h = sk.Height;
        var px = sk.Pixels;
        var dst = new SKColor[px.Length];

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var sx = horizontal ? w - 1 - x : x;
                var sy = horizontal ? y : h - 1 - y;
                dst[y * w + x] = px[sy * w + sx];
            }
        }
        sk.Pixels = dst;
        return Encode(sk);
    }

    public static Bitmap ApplyNegative(Bitmap source) => ApplyColorMatrix(source, new float[]
    {
        -1, 0, 0, 0, 1,
        0, -1, 0, 0, 1,
        0, 0, -1, 0, 1,
        0, 0, 0, 1, 0,
    });

    /// <summary>
    /// Pixelate: downscale then upscale with no filtering. 'block' is the
    /// number of mosaic squares ACROSS and UP the image (16 → a 16×16 grid
    /// of giant pixels), clamped to the image's own dimensions.
    /// </summary>
    public static Bitmap ApplyPixelate(Bitmap source, int block)
    {
        var sk = Decode(source);
        block = Math.Max(1, block);
        var smallW = Math.Min(sk.Width, block);
        var smallH = Math.Min(sk.Height, block);

        using var small = new SKBitmap(smallW, smallH);
        using (var c = new SKCanvas(small))
            c.DrawBitmap(sk, new SKRect(0, 0, smallW, smallH));

        var target = CloneEmpty(sk);
        using var c2 = new SKCanvas(target);
        c2.DrawBitmap(small, new SKRect(0, 0, sk.Width, sk.Height),
            new SKSamplingOptions(SKFilterMode.Nearest), null);
        return Encode(target);
    }

    /// <summary>Median-cut colour quantization to the requested colour count.</summary>
    public static Bitmap ApplyQuantize(Bitmap source, int colourCount)
    {
        var sk = Decode(source);
        colourCount = Math.Clamp(colourCount, 2, 256);

        // Collect a sample of opaque-ish pixels.
        var pixels = new List<SKColor>();
        for (var y = 0; y < sk.Height; y += 2)
            for (var x = 0; x < sk.Width; x += 2)
                pixels.Add(sk.GetPixel(x, y));

        // Median cut: split colour boxes along the longest channel axis.
        var boxes = new List<List<SKColor>> { pixels };
        while (boxes.Count < colourCount)
        {
            List<SKColor>? widest = null;
            var range = -1;
            foreach (var box in boxes)
            {
                if (box.Count < 2) continue;
                byte lo = 255, hi = 0;
                foreach (var ch in new[] { 0, 1, 2 })
                {
                    byte lo2 = 255, hi2 = 0;
                    foreach (var p in box)
                    {
                        var v = ch == 0 ? p.Red : ch == 1 ? p.Green : p.Blue;
                        lo2 = Math.Min(lo2, v); hi2 = Math.Max(hi2, v);
                    }
                    if (hi2 - lo2 > range) { range = hi2 - lo2; lo = lo2; hi = hi2; widest = box; }
                }
            }
            if (widest is null || range < 0) break;

            var ch2 = -1;
            var r2 = -1;
            foreach (var ch in new[] { 0, 1, 2 })
            {
                byte lo2 = 255, hi2 = 0;
                foreach (var p in widest)
                {
                    var v = ch == 0 ? p.Red : ch == 1 ? p.Green : p.Blue;
                    lo2 = Math.Min(lo2, v); hi2 = Math.Max(hi2, v);
                }
                if (hi2 - lo2 > r2) { r2 = hi2 - lo2; ch2 = ch; }
            }
            widest.Sort((a, b) => (ch2 == 0 ? a.Red : ch2 == 1 ? a.Green : a.Blue)
                .CompareTo(ch2 == 0 ? b.Red : ch2 == 1 ? b.Green : b.Blue));
            var mid = widest.Count / 2;
            boxes.Remove(widest);
            boxes.Add(widest.GetRange(0, mid));
            boxes.Add(widest.GetRange(mid, widest.Count - mid));
        }

        // Build the palette: each box's average colour.
        var palette = new List<SKColor>();
        foreach (var box in boxes)
        {
            if (box.Count == 0) continue;
            long r = 0, g = 0, b = 0;
            foreach (var p in box) { r += p.Red; g += p.Green; b += p.Blue; }
            palette.Add(new SKColor((byte)(r / box.Count), (byte)(g / box.Count), (byte)(b / box.Count)));
        }

        // Map EVERY pixel to its nearest palette colour (Euclidean RGB).
        // Mapping only the exact sampled colours left untouched pixels in
        // place — a patchy, edge-looking result.
        var cache = new Dictionary<SKColor, SKColor>();
        for (var y = 0; y < sk.Height; y++)
        {
            for (var x = 0; x < sk.Width; x++)
            {
                var p = sk.GetPixel(x, y);
                if (cache.TryGetValue(p, out var mapped))
                {
                    sk.SetPixel(x, y, mapped);
                    continue;
                }
                SKColor best = p;
                var bestDist = long.MaxValue;
                foreach (var pal in palette)
                {
                    var dr = p.Red - pal.Red;
                    var dg = p.Green - pal.Green;
                    var db = p.Blue - pal.Blue;
                    var dist = dr * dr + dg * dg + db * db;
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        best = pal;
                    }
                }
                cache[p] = best;
                sk.SetPixel(x, y, best);
            }
        }
        return Encode(sk);
    }
}
