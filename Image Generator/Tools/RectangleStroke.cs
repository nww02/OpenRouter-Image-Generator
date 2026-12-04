using System;
using Avalonia;
using Avalonia.Media;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Tools;

/// <summary>
/// Rectangle/oval stroke: drag a rubber band; on release the shape is NOT
/// baked — it hands over to a pending state (dashed rect + shape, draggable
/// and resizable) that the user bakes with a later click elsewhere.
/// Preview and drag mechanics come from <see cref="RubberBandStroke"/>.
/// </summary>
public class RectangleStroke : RubberBandStroke
{
    private readonly ShapeKind _kind;
    private readonly Color _fill;
    private readonly Color _border;
    private readonly double _borderScale;
    private readonly bool _invert;
    private readonly double _cornerRadius;

    public RectangleStroke(ImageDocumentViewModel document, Point anchor,
        Color fill, Color border, double borderScale, bool invert,
        double cornerRadius = 0, ShapeKind kind = ShapeKind.Rectangle)
        : base(document, anchor, border, 1.5) // thin rubber band, independent of border width
    {
        _kind = kind;
        _fill = fill;
        _border = border;
        _borderScale = borderScale;
        _invert = invert;
        _cornerRadius = cornerRadius;
    }

    protected override void OnRubberBandCompleted(Rect rect)
    {
        // Hand over: the pending shape takes ownership of the pre-edit base
        // image and stays visible until the user bakes it (click elsewhere).
        Document.BeginPendingShape(_kind, rect, _fill, _border, _borderScale, _invert,
            _cornerRadius, TakeBase());
        DiscardWorkCanvas();
    }
}

/// <summary>The oval tool: same flow, oval rendering.</summary>
public class OvalStroke : RectangleStroke
{
    public OvalStroke(ImageDocumentViewModel document, Point anchor,
        Color fill, Color border, double borderScale, bool invert)
        : base(document, anchor, fill, border, borderScale, invert, 0, ShapeKind.Oval)
    {
    }
}
