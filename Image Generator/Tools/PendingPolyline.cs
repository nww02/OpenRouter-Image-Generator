using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Tools;

/// <summary>
/// A polyline being built point-by-point with the line tool's polyline mode:
/// each click appends a vertex, each vertex is draggable, right-click (or a
/// tool switch) commits. With "close polygon" on, a segment returns to the
/// first vertex and the polygon is filled with the line colour. Mirrors
/// PendingLine: owns the pre-edit base bitmap, hairlines/handles sized in
/// display pixels, RGBA/width restyle live.
/// </summary>
public class PendingPolyline : IDisposable
{
    private readonly ImageDocumentViewModel _document;
    private readonly Bitmap _base;
    private Color _color;
    private double _width;
    private readonly bool _closePolygon;
    private readonly List<Point> _points = new();
    private RenderTargetBitmap? _preview;
    private double _displayScale = 1;
    private readonly Size _size;

    public PendingPolyline(ImageDocumentViewModel document, Bitmap baseImage,
        Point first, Color color, double width, bool closePolygon)
    {
        _document = document;
        _base = baseImage;
        _color = color;
        _width = Math.Max(1, width);
        _closePolygon = closePolygon;
        _points.Add(first);
        _size = new Size(
            Math.Max(1, _base.PixelSize.Width),
            Math.Max(1, _base.PixelSize.Height));
    }

    public IReadOnlyList<Point> Points => _points;
    public int PointCount => _points.Count;

    public void SetDisplayScale(double scale)
    {
        if (Math.Abs(_displayScale - scale) < 0.0001)
            return;
        _displayScale = Math.Max(0.0001, scale);
        RenderPreview();
    }

    /// <summary>Live style updates (colour/width sliders).</summary>
    public void SetStyle(Color color, double width)
    {
        _color = color;
        _width = Math.Max(1, width);
        RenderPreview();
    }

    public void AddPoint(Point p)
    {
        _points.Add(p);
        RenderPreview();
    }

    public void MovePoint(int index, Point p)
    {
        if (index < 0 || index >= _points.Count)
            return;
        _points[index] = p;
        RenderPreview();
    }

    /// <summary>Re-renders the preview (base + segments + dotted overlay + handles).</summary>
    public void RenderPreview()
    {
        _preview?.Dispose();
        var rtb = new RenderTargetBitmap(
            new PixelSize((int)_size.Width, (int)_size.Height), new Vector(96, 96));
        using (var ctx = rtb.CreateDrawingContext())
        {
            ctx.DrawImage(_base, new Rect(0, 0, _size.Width, _size.Height));

            // Hairlines in image px = 1 display px after the display scale.
            var hairline = 1.0 / _displayScale;
            var pen = new Pen(
                new SolidColorBrush(_color), _width,
                null, PenLineCap.Round, PenLineJoin.Round);

            if (_closePolygon && _points.Count >= 3)
            {
                // Filled polygon under the strokes.
                var fillGeo = new StreamGeometry();
                using (var g = fillGeo.Open())
                {
                    g.BeginFigure(_points[0], true);
                    foreach (var p in _points.Skip(1))
                        g.LineTo(p);
                    g.EndFigure(true);
                }
                ctx.DrawGeometry(new SolidColorBrush(_color), null, fillGeo);
            }

            for (var i = 1; i < _points.Count; i++)
                ctx.DrawLine(pen, _points[i - 1], _points[i]);
            if (_closePolygon && _points.Count >= 3)
                ctx.DrawLine(pen, _points[^1], _points[0]);

            // Dotted selection over the drawn segments.
            var dashed = new Pen(
                new SolidColorBrush(Colors.DodgerBlue), hairline,
                new DashStyle(DashStyle.Dash.Dashes, 0));
            for (var i = 1; i < _points.Count; i++)
                ctx.DrawLine(dashed, _points[i - 1], _points[i]);
            if (_closePolygon && _points.Count >= 3)
                ctx.DrawLine(dashed, _points[^1], _points[0]);

            // Drag handles: fixed display-pixel squares at each vertex.
            var handle = PendingShape.HandleSize / _displayScale;
            foreach (var p in _points)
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

    /// <summary>Bakes the polyline/polygon into the image and commits it.</summary>
    public void Bake()
    {
        _preview?.Dispose();
        var final = new RenderTargetBitmap(
            new PixelSize((int)_size.Width, (int)_size.Height), new Vector(96, 96));
        using (var ctx = final.CreateDrawingContext())
        {
            ctx.DrawImage(_base, new Rect(0, 0, _size.Width, _size.Height));

            var pen = new Pen(
                new SolidColorBrush(_color), _width,
                null, PenLineCap.Round, PenLineJoin.Round);

            if (_closePolygon && _points.Count >= 3)
            {
                var fillGeo = new StreamGeometry();
                using (var g = fillGeo.Open())
                {
                    g.BeginFigure(_points[0], true);
                    foreach (var p in _points.Skip(1))
                        g.LineTo(p);
                    g.EndFigure(true);
                }
                ctx.DrawGeometry(new SolidColorBrush(_color), null, fillGeo);
            }

            for (var i = 1; i < _points.Count; i++)
                ctx.DrawLine(pen, _points[i - 1], _points[i]);
            if (_closePolygon && _points.Count >= 3)
                ctx.DrawLine(pen, _points[^1], _points[0]);
        }
        _document.CommitPaintedImage(final);
        _base.Dispose();
    }

    public void Dispose()
    {
        _document.RestoreWorkingImageDisplay();
        _preview?.Dispose();
        _preview = null;
        _base.Dispose();
    }
}
