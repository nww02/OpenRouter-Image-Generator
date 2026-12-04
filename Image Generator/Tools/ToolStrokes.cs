using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Image_Generator.Utils;
using Image_Generator.ViewModels.Documents;
using SkiaSharp;

namespace Image_Generator.Tools;

/// <summary>
/// Flood fill: click fills the connected region under the cursor (tolerance
/// threshold) with the brush colour. A press-only stroke — Move/Release just
/// commit what the press produced.
/// </summary>
public class FloodFillStroke : ImageStroke
{
    private bool _filled;

    public FloodFillStroke(ImageDocumentViewModel document, Point start,
        Color color, double tolerance) : base(document)
    {
        var result = PixelOps.FloodFill(_base, start, color, tolerance);
        Document.SetDisplayImage(result);
        _filled = true;
    }

    public override void Move(Point imagePos) { /* press-only */ }

    public override void End()
    {
        if (!_filled)
            return;
        // The displayed bitmap IS the filled result (BuildResult replaced the
        // canvas); commit it as-is.
        Document.CommitPaintedImage(Document.CurrentImageBitmap!);
        _filled = false;
        _base.Dispose();
    }
}

/// <summary>
/// Magic-wand delete: click clears the connected region under the cursor
/// (tolerance threshold) to transparent.
/// </summary>
public class WandDeleteStroke : ImageStroke
{
    private bool _applied;

    public WandDeleteStroke(ImageDocumentViewModel document, Point start, double tolerance)
        : base(document)
    {
        var result = PixelOps.FloodClear(_base, start, tolerance);
        Document.SetDisplayImage(result);
        _applied = true;
    }

    public override void Move(Point imagePos) { /* press-only */ }

    public override void End()
    {
        if (!_applied)
            return;
        Document.CommitPaintedImage(Document.CurrentImageBitmap!);
        _applied = false;
        _base.Dispose();
    }
}

/// <summary>
/// One-shot image effect (blur/sharpen/edge/negative/grayscale/quantize/
/// pixelate): click applies the operation to the whole image and commits.
/// </summary>
public class EffectStroke : ImageStroke
{
    private Bitmap? _result;

    public EffectStroke(ImageDocumentViewModel document, Func<Bitmap, Bitmap> operation)
        : base(document)
    {
        _result = operation(_base);
        Document.SetDisplayImage(_result);
    }

    public override void Move(Point imagePos) { /* click-only */ }

    public override void End()
    {
        if (_result is null)
            return;
        Document.CommitPaintedImage(_result);
        _result = null;
        _base.Dispose();
    }
}

/// <summary>
/// Region effect (blur/sharpen/saturation/brightness-contrast/greyscale/
/// quantize/pixelate with a Size slider). REVEAL model: the effect is
/// computed ONCE over the whole image when the pointer goes down; each move
/// pastes pixels from that snapshot into the working image through the
/// cursor's circular mask — only pixels not already revealed are written, so
/// re-tracing never double-applies, and nothing is recomputed while drawing
/// (the mask dies at pointer-up, committing the revealed result).
/// </summary>
public class RegionEffectStroke : ImageStroke
{
    private readonly SKBitmap _working;              // pixels mutated since press
    private readonly SKBitmap? _processed;           // whole-image effect (the reveal source)
    private readonly bool[,] _mask;                  // revealed pixels since press
    private readonly double _radius;
    private Point _last;
    private Bitmap? _preview;

    public RegionEffectStroke(ImageDocumentViewModel document, Point centre,
        double radius, Func<Bitmap, Bitmap> operation)
        : base(document)
    {
        _working = PixelOps.Decode(_base);
        _mask = new bool[_working.Width, _working.Height];
        _radius = Math.Max(1, radius);
        _last = centre;

        // One whole-image pass at stroke start; the drawing reveals it.
        Bitmap? processedBmp = null;
        try { processedBmp = operation(_base); }
        catch { /* bad parameter values: no effect this stroke */ }
        if (processedBmp is not null)
        {
            _processed = PixelOps.Decode(processedBmp);
            processedBmp.Dispose();
            ApplyAt(centre);
            ShowPreview();
        }
    }

    private void ApplyAt(Point centre)
    {
        if (_processed is null)
            return;
        var w = _working.Width;
        var h = _working.Height;
        var r = _radius;

        // Reveal unmasked pixels inside the circle from the snapshot.
        var r2 = r * r;
        var x0 = Math.Clamp((int)(centre.X - r), 0, w);
        var x1 = Math.Clamp((int)Math.Ceiling(centre.X + r), 0, w);
        var y0 = Math.Clamp((int)(centre.Y - r), 0, h);
        var y1 = Math.Clamp((int)Math.Ceiling(centre.Y + r), 0, h);
        for (var y = y0; y < y1; y++)
        {
            var dy = y - centre.Y;
            for (var x = x0; x < x1; x++)
            {
                if (_mask[x, y])
                    continue;
                var dx = x - centre.X;
                if (dx * dx + dy * dy > r2)
                    continue;
                _working.SetPixel(x, y, _processed.GetPixel(x, y));
                _mask[x, y] = true;
            }
        }
    }

    /// <summary>
    /// One full-image re-encode per call is the expensive part of a stroke,
    /// so callers coalesce: the move handler previews once per event (after
    /// all sub-steps), further throttled to ~30 ms — a fast drag produces
    /// many steps per event and previewing each would drop frames. The
    /// pointer-up commit always encodes the final pixels regardless.
    /// </summary>
    private DateTime _lastPreviewUtc = DateTime.MinValue;

    private void ShowPreview()
    {
        if (_preview is not null
            && (DateTime.UtcNow - _lastPreviewUtc).TotalMilliseconds < 30)
            return;
        _lastPreviewUtc = DateTime.UtcNow;
        _preview?.Dispose();
        _preview = PixelOps.Encode(_working);
        Document.SetDisplayImage(_preview);
    }

    public override void Move(Point imagePos)
    {
        // Step along the path so a fast drag doesn't skip areas.
        var dx = imagePos.X - _last.X;
        var dy = imagePos.Y - _last.Y;
        var dist = Math.Sqrt(dx * dx + dy * dy);
        var spacing = Math.Max(2.0, _radius / 3.0);
        var steps = Math.Max(1, (int)Math.Ceiling(dist / spacing));
        for (var i = 1; i <= steps; i++)
            ApplyAt(new Point(_last.X + dx * i / steps, _last.Y + dy * i / steps));
        _last = imagePos;
        ShowPreview();
    }

    public override void End()
    {
        var final = PixelOps.Encode(_working);
        Document.CommitPaintedImage(final);
        _working.Dispose();
        _processed?.Dispose();
        _preview?.Dispose();
        _preview = null;
        _base.Dispose();
    }
}

/// <summary>
/// Eraser: draws "transparent" — clears pixels under the brush along the
/// pointer path. Uses a Skia destination-out style erase on the working
/// pixels; each move re-encodes the preview (cheap enough at image res).
/// </summary>
public class EraserStroke : ImageStroke
{
    private SKBitmap? _working;
    private Point _last;
    private readonly double _diameter;
    private Bitmap? _preview;

    public EraserStroke(ImageDocumentViewModel document, Point start, double diameter)
        : base(document)
    {
        _diameter = Math.Max(1, diameter);
        _working = PixelOps.Decode(_base);
        _last = start;
        EraseAt(start);
        ShowPreview();
    }

    private void EraseAt(Point p)
    {
        if (_working is null)
            return;
        using var canvas = new SkiaSharp.SKCanvas(_working);
        using var paint = new SkiaSharp.SKPaint();
        paint.BlendMode = SkiaSharp.SKBlendMode.Clear;
        canvas.DrawCircle((float)p.X, (float)p.Y, (float)(_diameter / 2), paint);
    }

    // Same coalescing as RegionEffectStroke: one preview re-encode per move
    // event, throttled to ~30 ms; the pointer-up commit encodes regardless.
    private DateTime _lastPreviewUtc = DateTime.MinValue;

    private void ShowPreview()
    {
        if (_working is null)
            return;
        if (_preview is not null
            && (DateTime.UtcNow - _lastPreviewUtc).TotalMilliseconds < 30)
            return;
        _lastPreviewUtc = DateTime.UtcNow;
        _preview?.Dispose();
        _preview = PixelOps.Encode(_working);
        Document.SetDisplayImage(_preview);
    }

    public override void Move(Point imagePos)
    {
        var dx = imagePos.X - _last.X;
        var dy = imagePos.Y - _last.Y;
        var dist = Math.Sqrt(dx * dx + dy * dy);
        var spacing = Math.Max(1.0, _diameter / 4.0);
        var steps = Math.Max(1, (int)Math.Ceiling(dist / spacing));
        for (var i = 1; i <= steps; i++)
        {
            var t = (double)i / steps;
            EraseAt(new Point(_last.X + dx * t, _last.Y + dy * t));
        }
        _last = imagePos;
        ShowPreview();
    }

    public override void End()
    {
        if (_working is null)
            return;
        var final = PixelOps.Encode(_working);
        Document.CommitPaintedImage(final);
        _working.Dispose();
        _working = null;
        _preview?.Dispose();
        _preview = null;
        _base.Dispose();
    }
}
