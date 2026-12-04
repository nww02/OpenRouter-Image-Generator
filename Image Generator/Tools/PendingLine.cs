using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Tools;

/// <summary>
/// A line/arrow that has been dragged out but is NOT yet baked into the
/// image. It renders the line over the pre-edit image, plus a dotted
/// selection line with drag handles at BOTH endpoints. The user can drag
/// either endpoint to reshape it, or drag the line body to move the whole
/// line; the RGBA/size sliders (and arrow-head options) restyle it live.
/// The next click elsewhere bakes it, as does choosing a different tool.
/// Owns the pre-edit base bitmap handed over by the stroke, mirroring
/// <see cref="PendingShape"/>. Hairlines and handles are sized in DISPLAY
/// pixels via the display scale.
/// </summary>
public class PendingLine : IDisposable
{
    private readonly ImageDocumentViewModel _document;
    private readonly Bitmap _base;
    private readonly bool _isArrow;
    private Point _start;
    private Point _end;
    private Color _color;
    private double _width;
    private double _headLength;
    private double _headAngleDeg;
    private bool _headFilled;
    private bool _headBothEnds;
    private RenderTargetBitmap? _preview;
    private double _displayScale = 1;
    private readonly Size _size;

    public PendingLine(ImageDocumentViewModel document, Bitmap baseImage,
        bool isArrow, Point start, Point end, Color color, double width,
        double headLength, double headAngleDeg, bool headFilled, bool headBothEnds = false)
    {
        _document = document;
        _base = baseImage;
        _isArrow = isArrow;
        _start = start;
        _end = end;
        _color = color;
        _width = Math.Max(1, width);
        _headLength = headLength;
        _headAngleDeg = headAngleDeg;
        _headFilled = headFilled;
        _headBothEnds = headBothEnds;
        _size = new Size(
            Math.Max(1, _base.PixelSize.Width),
            Math.Max(1, _base.PixelSize.Height));
    }

    public bool IsArrow => _isArrow;
    public Point Start => _start;
    public Point End => _end;

    /// <summary>Sets the display scale (view sets this once arranged); hairlines stay 1 display px.</summary>
    public void SetDisplayScale(double scale)
    {
        if (Math.Abs(_displayScale - scale) < 0.0001)
            return;
        _displayScale = Math.Max(0.0001, scale);
        RenderPreview();
    }

    /// <summary>Live style updates (RGBA sliders, size, arrow-head options).</summary>
    public void SetStyle(Color color, double width, double headLength,
        double headAngleDeg, bool headFilled, bool headBothEnds)
    {
        _color = color;
        _width = Math.Max(1, width);
        _headLength = headLength;
        _headAngleDeg = headAngleDeg;
        _headFilled = headFilled;
        _headBothEnds = headBothEnds;
        RenderPreview();
    }

    /// <summary>Moves one or both endpoints, then re-renders the preview.</summary>
    public void MovePoints(Point? start, Point? end)
    {
        if (start is { } s) _start = s;
        if (end is { } e) _end = e;
        RenderPreview();
    }

    /// <summary>Re-renders the preview (base + line + dotted overlay + handles) and displays it.</summary>
    public void RenderPreview()
    {
        _preview?.Dispose();
        var rtb = new RenderTargetBitmap(
            new PixelSize((int)_size.Width, (int)_size.Height), new Vector(96, 96));
        using (var ctx = rtb.CreateDrawingContext())
        {
            ctx.DrawImage(_base, new Rect(0, 0, _size.Width, _size.Height));

            // The line itself.
            DrawLine(ctx, _start, _end);

            // Hairlines in image px = 1 display px after the display scale.
            var hairline = 1.0 / _displayScale;

            // Dotted selection line, drawn under the handles.
            var dashed = new Pen(
                new SolidColorBrush(Colors.DodgerBlue), hairline,
                new DashStyle(DashStyle.Dash.Dashes, 0));
            ctx.DrawLine(dashed, _start, _end);

            // Drag handles: fixed display-pixel squares at both endpoints.
            var handle = PendingShape.HandleSize / _displayScale;
            foreach (var p in new[] { _start, _end })
            {
                ctx.DrawRectangle(
                    new SolidColorBrush(Colors.DodgerBlue),
                    new Pen(new SolidColorBrush(Colors.White), hairline),
                    new Rect(p.X - handle / 2, p.Y - handle / 2, handle, handle));
            }
        }
        _preview = rtb;
        _document.SetDisplayImage(rtb);
    }

    private void DrawLine(DrawingContext ctx, Point from, Point to)
    {
        var line = new Pen(
            new SolidColorBrush(_color), _width,
            null, PenLineCap.Round, PenLineJoin.Round);
        ctx.DrawLine(line, from, to);

        if (_isArrow && _headLength >= 2)
        {
            LineStroke.DrawArrowHead(ctx, from, to, _color, _width,
                _headLength, _headAngleDeg, _headFilled);
            if (_headBothEnds)
                LineStroke.DrawArrowHead(ctx, to, from, _color, _width,
                    _headLength, _headAngleDeg, _headFilled);
        }
    }

    /// <summary>Bakes the line into the image and commits it as the working image.</summary>
    public void Bake()
    {
        _preview?.Dispose();
        var final = new RenderTargetBitmap(
            new PixelSize((int)_size.Width, (int)_size.Height), new Vector(96, 96));
        using (var ctx = final.CreateDrawingContext())
        {
            ctx.DrawImage(_base, new Rect(0, 0, _size.Width, _size.Height));
            DrawLine(ctx, _start, _end);
        }
        _document.CommitPaintedImage(final);
        _base.Dispose();
    }

    public void Dispose()
    {
        // Abandoned (never baked): restore the untouched working image.
        _document.RestoreWorkingImageDisplay();
        _preview?.Dispose();
        _preview = null;
        _base.Dispose();
    }
}
