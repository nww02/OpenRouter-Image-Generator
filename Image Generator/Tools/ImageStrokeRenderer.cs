using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Tools;

/// <summary>
/// Base class for strokes: owns the pre-edit base image and the document
/// plumbing (undo entry point at begin, commit at end). Subclasses draw by
/// calling <see cref="Render"/> — typically once in the constructor (brush:
/// the initial stamp) and on every move (rectangle: the growing preview).
/// Each Render produces a FRESH canvas; the display Image only repaints when
/// its Source value changes, so reusing one canvas object would freeze it.
/// </summary>
public abstract class ImageStroke : IImageStroke
{
    protected readonly ImageDocumentViewModel Document;
    private RenderTargetBitmap? _canvas;
    protected Bitmap? _base;                // pre-edit image, owned here (until handed over)
    private readonly Size _size;

    protected ImageStroke(ImageDocumentViewModel document)
    {
        Document = document;

        // The single undo entry point: destroys any redo tail, pushes the
        // pre-edit snapshot, and returns a clone of the pre-edit image.
        _base = document.PrepareToolEdit();

        _size = new Size(
            Math.Max(1, _base.PixelSize.Width),
            Math.Max(1, _base.PixelSize.Height));
    }

    /// <summary>Dimensions of the image, in image pixels.</summary>
    protected Size ImageSize => _size;

    /// <summary>
    /// Renders the base image plus the user's drawing into a fresh canvas and
    /// updates the document display.
    /// </summary>
    protected void Render(Action<DrawingContext> draw)
    {
        _canvas?.Dispose();
        var rtb = new RenderTargetBitmap(
            new PixelSize((int)_size.Width, (int)_size.Height), new Vector(96, 96));
        using (var ctx = rtb.CreateDrawingContext())
        {
            ctx.DrawImage(_base, new Rect(0, 0, _size.Width, _size.Height));
            draw(ctx);
        }
        _canvas = rtb;
        Document.SetDisplayImage(rtb);
    }

    /// <summary>Commits the canvas as the new working image.</summary>
    public virtual void End()
    {
        if (_canvas is null)
            return;
        Document.CommitPaintedImage(_canvas);
        _base?.Dispose();
        _canvas = null;
    }

    /// <summary>
    /// Hands the pre-edit base image to a caller that will keep rendering
    /// from it (the pending-shape flow) — the stroke no longer owns it.
    /// </summary>
    protected Bitmap TakeBase()
    {
        var b = _base!;
        _base = null;
        return b;
    }

    /// <summary>Disposes the preview canvas WITHOUT committing (handover).</summary>
    protected void DiscardWorkCanvas()
    {
        _canvas?.Dispose();
        _canvas = null;
    }

    /// <summary>
    /// Cancels the stroke without any edit: restores the working image to the
    /// display (the last preview is usually still the displayed bitmap and is
    /// about to be disposed), drops the pre-edit snapshot and the base clone,
    /// so a cancelled stroke consumes no undo slot.
    /// </summary>
    protected void Abandon()
    {
        Document.RestoreWorkingImageDisplay();
        Document.Undo.DiscardLast();
        Document.NotifyUndoStateChanged();
        _base?.Dispose();
        _canvas?.Dispose();
        _canvas = null;
    }

    public abstract void Move(Point imagePos);

    protected static Rect MakeRect(Point a, Point b) => new(
        Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
        Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}
