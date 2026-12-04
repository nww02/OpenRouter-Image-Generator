using System;
using Avalonia;
using Avalonia.Media;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Tools;

/// <summary>
/// Line stroke: drag from start to end; the line itself is the preview.
/// Release does NOT bake — the line hands over to a pending line (dotted
/// overlay with drag handles at both ends, live colour/width editing), which
/// the user bakes with a later click elsewhere or a tool switch.
/// </summary>
public class LineStroke : RubberBandStroke
{
    protected readonly Color _color;
    protected readonly double _width;
    protected readonly double _headLength;
    protected readonly double _headAngleDeg;
    protected readonly bool _headFilled;
    protected readonly bool _headBothEnds;

    public LineStroke(ImageDocumentViewModel document, Point anchor,
        Color color, double width,
        double headLength = 0, double headAngleDeg = 0, bool headFilled = false,
        bool headBothEnds = false)
        : base(document, anchor, color, 1.5)
    {
        _color = color;
        _width = Math.Max(1, width);
        _headLength = headLength;
        _headAngleDeg = headAngleDeg;
        _headFilled = headFilled;
        _headBothEnds = headBothEnds;
    }

    protected override void DrawRubberBand(DrawingContext ctx)
    {
        DrawLineShape(ctx, _anchor, _current);
    }

    /// <summary>Draws the line (plus arrow heads: at the end, and at the
    /// start too when double-headed).</summary>
    protected void DrawLineShape(DrawingContext ctx, Point from, Point to)
    {
        var line = new Pen(
            new SolidColorBrush(_color), _width,
            null, PenLineCap.Round, PenLineJoin.Round);
        ctx.DrawLine(line, from, to);

        if (_headLength >= 2)
        {
            DrawArrowHead(ctx, from, to, _color, _width,
                _headLength, _headAngleDeg, _headFilled);
            if (_headBothEnds)
                DrawArrowHead(ctx, to, from, _color, _width,
                    _headLength, _headAngleDeg, _headFilled);
        }
    }

    protected override void OnRubberBandCompleted(Rect rect)
    {
        // Hand over: the pending line takes ownership of the pre-edit base
        // image and stays editable (endpoints, colour, width) until baked.
        Document.BeginPendingLine(_headLength >= 2, _anchor, _current,
            _color, _width, _headLength, _headAngleDeg, _headFilled,
            _headBothEnds, TakeBase());
        DiscardWorkCanvas();
    }

    /// <summary>
    /// Draws an arrow head at 'tip', pointing along tip-from. 'filled' draws
    /// a solid triangle; otherwise two barbs. Length is image px; angle the
    /// barb spread from the shaft, in degrees.
    /// </summary>
    public static void DrawArrowHead(DrawingContext ctx, Point from, Point tip,
        Color color, double width, double headLength, double headAngleDeg, bool filled)
    {
        var dx = tip.X - from.X;
        var dy = tip.Y - from.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1)
            return;
        var ux = dx / len;
        var uy = dy / len;

        var spread = Math.Clamp(headAngleDeg, 1, 80) * Math.PI / 180.0;
        var headLen = Math.Max(2, headLength);
        var pen = new Pen(new SolidColorBrush(color), Math.Max(1, width),
            null, PenLineCap.Round, PenLineJoin.Round);

        if (filled)
        {
            // Solid triangle: tip + the two barb points.
            var barb1 = Barb(tip, ux, uy, spread, headLen);
            var barb2 = Barb(tip, ux, uy, -spread, headLen);
            var brush = new SolidColorBrush(color);
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(tip, true);
                g.LineTo(barb1);
                g.LineTo(barb2);
                g.EndFigure(true);
            }
            ctx.DrawGeometry(brush, pen, geo);
            return;
        }

        var b1 = Barb(tip, ux, uy, spread, headLen);
        var b2 = Barb(tip, ux, uy, -spread, headLen);
        ctx.DrawLine(pen, tip, b1);
        ctx.DrawLine(pen, tip, b2);
    }

    /// <summary>A barb point: the backwards unit vector rotated by ±angle.</summary>
    private static Point Barb(Point tip, double ux, double uy, double angle, double headLen) =>
        new(
            tip.X - (ux * Math.Cos(angle) - uy * Math.Sin(angle)) * headLen,
            tip.Y - (ux * Math.Sin(angle) + uy * Math.Cos(angle)) * headLen);
}

/// <summary>Arrow stroke: like the line, plus an arrowhead at the end point.</summary>
public class ArrowStroke : LineStroke
{
    public ArrowStroke(ImageDocumentViewModel document, Point anchor,
        Color color, double width,
        double headLength, double headAngleDeg, bool headFilled, bool headBothEnds)
        : base(document, anchor, color, width, headLength, headAngleDeg, headFilled, headBothEnds)
    {
    }
}
