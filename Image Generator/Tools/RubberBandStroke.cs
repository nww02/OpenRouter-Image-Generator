using System;
using Avalonia;
using Avalonia.Media;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Tools;

/// <summary>
/// Base for rectangle-shaped drag tools (rectangle draw, crop): press anchors
/// one corner, movement shows a dashed rubber-band outline (re-rendered per
/// move), release hands the final rectangle to the subclass. A degenerate
/// selection (pointer never moved) is abandoned — nothing is committed.
/// </summary>
public abstract class RubberBandStroke : ImageStroke
{
    protected readonly Point _anchor;
    protected Point _current;
    private readonly Pen _rubberPen;
    private readonly Pen _haloPen;
    private bool _ended;

    protected RubberBandStroke(ImageDocumentViewModel document, Point anchor,
        Color rubberColor, double rubberWidth)
        : base(document)
    {
        _anchor = anchor;
        _current = anchor;

        var dash = new DashStyle(DashStyle.Dash.Dashes, 0);
        _rubberPen = new Pen(
            new SolidColorBrush(rubberColor),
            Math.Max(1, rubberWidth),
            dash, PenLineCap.Round, PenLineJoin.Round);
        _haloPen = new Pen(
            new SolidColorBrush(Colors.Black),
            Math.Max(1, rubberWidth) + 2,
            dash, PenLineCap.Round, PenLineJoin.Round);
        Render(ctx => DrawRubberBand(ctx)); // degenerate rect at anchor; shows a dot
    }

    public override void Move(Point imagePos)
    {
        if (_ended)
            return;
        _current = imagePos;
        Render(ctx => DrawRubberBand(ctx));
    }

    public override void End()
    {
        if (_ended)
            return;
        _ended = true;

        var rect = MakeRect(_anchor, _current);
        if (rect.Width < 1 || rect.Height < 1)
        {
            // Degenerate selection: cancelled — release the undo slot that
            // was pushed at press, so a cancelled drag never eats an undo.
            Abandon();
            return;
        }

        OnRubberBandCompleted(rect);
    }

    /// <summary>The anchor and current points of the drag.</summary>
    protected Rect Selection => MakeRect(_anchor, _current);

    /// <summary>Renders the dashed rubber-band outline. Avalonia 12 exposes no
    /// XOR/invert blend mode, so the dashes are drawn as a dark halo line
    /// under a light line — visible on bright as well as dark backgrounds.
    /// Subclasses may override (line/arrow draw the line itself).</summary>
    protected virtual void DrawRubberBand(DrawingContext ctx)
    {
        var rect = MakeRect(_anchor, _current);
        ctx.DrawRectangle(null, _haloPen, rect);
        ctx.DrawRectangle(null, _rubberPen, rect);
    }

    /// <summary>Called at release with a non-degenerate rectangle.</summary>
    protected abstract void OnRubberBandCompleted(Rect rect);
}
