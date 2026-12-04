using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Tools;

/// <summary>
/// Paintbrush stroke: draws a freehand polyline of the brush colour at image
/// resolution. Mouse down remembers the initial and previous point; each move
/// draws a line from previous→current and promotes current to previous; mouse
/// up draws one final segment (if the pointer moved) or a plain circle when
/// the pointer never left the initial point (a "blob" click).
///
/// Anti-blob rule for translucent brushes: segments accumulate on a PRIVATE
/// full-opacity layer (overlapping segments do not compound the alpha), and
/// that layer is composited onto the image once per render at the brush's
/// actual opacity — a stroke therefore darkens the image exactly once,
/// regardless of how much it overlaps itself.
///
/// Note: each CreateDrawingContext session on the private layer must pass
/// clear:false — the default overload clears the bitmap to transparent, which
/// would erase all previous segments (only the newest line would ever show).
/// </summary>
public class BrushStroke : ImageStroke
{
    private readonly Color _color;
    private readonly double _diameter;
    private readonly Point _initial;
    private Point _previous;
    private bool _moved;
    private bool _ended;

    /// <summary>The accumulated stroke geometry at full opacity.</summary>
    private RenderTargetBitmap? _strokeLayer;

    public BrushStroke(ImageDocumentViewModel document, Point start, Color color, double diameter)
        : base(document)
    {
        _color = color;
        _diameter = Math.Max(1, diameter);
        _initial = start;
        _previous = start;
        // Nothing is drawn yet: a motionless click becomes a circle at
        // release, a drag becomes lines. Drawing at press would bake an
        // unwanted dot under every stroke's start.
    }

    /// <summary>Draws one segment into the private full-opacity layer.</summary>
    private void DrawSegment(Point from, Point to)
    {
        _strokeLayer ??= new RenderTargetBitmap(
            new PixelSize((int)ImageSize.Width, (int)ImageSize.Height), new Vector(96, 96));

        // clear:false: the default CreateDrawingContext() clears the bitmap on
        // every session, erasing previous segments; false accumulates.
        using (var ctx = _strokeLayer.CreateDrawingContext(false))
        {
            var full = Color.FromArgb(255, _color.R, _color.G, _color.B);
            var pen = new Pen(
                new SolidColorBrush(full), _diameter,
                null, PenLineCap.Round, PenLineJoin.Round);
            ctx.DrawLine(pen, from, to);
        }

        // Composite: base image, then the stroke layer at the brush's real
        // alpha — the whole stroke blends once, not per segment.
        Render(ctx =>
        {
            using (ctx.PushOpacity(_color.A / 255.0))
            {
                ctx.DrawImage(_strokeLayer, new Rect(0, 0, ImageSize.Width, ImageSize.Height));
            }
        });
    }

    public override void Move(Point imagePos)
    {
        if (_ended)
            return;

        var dx = Math.Abs(imagePos.X - _previous.X);
        var dy = Math.Abs(imagePos.Y - _previous.Y);
        if (dx == 0 && dy == 0)
            return;

        _moved = true;
        DrawSegment(_previous, imagePos);
        _previous = imagePos;
    }

    public override void End()
    {
        if (_ended)
            return;
        _ended = true;

        if (_moved)
        {
            // The last segment (previous→release point) was already drawn by
            // the Move that reported it, so nothing new to add here.
        }
        else
        {
            // Motionless click: draw the blob the user asked for.
            _strokeLayer ??= new RenderTargetBitmap(
                new PixelSize((int)ImageSize.Width, (int)ImageSize.Height), new Vector(96, 96));

            using (var ctx = _strokeLayer.CreateDrawingContext(false))
            {
                var full = Color.FromArgb(255, _color.R, _color.G, _color.B);
                ctx.DrawEllipse(
                    new SolidColorBrush(full), null,
                    _initial, _diameter / 2.0, _diameter / 2.0);
            }
        }

        if (_strokeLayer is null)
            return;

        // Final composite, then commit.
        Render(ctx =>
        {
            using (ctx.PushOpacity(_color.A / 255.0))
            {
                ctx.DrawImage(_strokeLayer, new Rect(0, 0, ImageSize.Width, ImageSize.Height));
            }
        });
        base.End();

        _strokeLayer.Dispose();
        _strokeLayer = null;
    }
}
