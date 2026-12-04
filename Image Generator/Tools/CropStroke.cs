using System;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Media;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Tools;

/// <summary>
/// Crop stroke: drag a rubber band; on release the image is cropped to the
/// selected rectangle. Like the rectangle tool's preview, but the commit
/// produces a NEW, smaller image rather than painting into the old one.
/// </summary>
public class CropStroke : RubberBandStroke
{
    public CropStroke(ImageDocumentViewModel document, Point anchor)
        : base(document, anchor, Colors.White, 2)
    {
    }

    protected override void OnRubberBandCompleted(Rect rect)
    {
        // Floor to integer pixels and clamp inside the image (rubber points
        // are already within bounds, but rounding can poke 1px over an edge).
        var x = Math.Clamp((int)Math.Floor(rect.X), 0, (int)ImageSize.Width - 1);
        var y = Math.Clamp((int)Math.Floor(rect.Y), 0, (int)ImageSize.Height - 1);
        var width = Math.Clamp((int)Math.Ceiling(rect.Right) - x, 1, (int)ImageSize.Width - x);
        var height = Math.Clamp((int)Math.Ceiling(rect.Bottom) - y, 1, (int)ImageSize.Height - y);

        var cropped = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        using (var ctx = cropped.CreateDrawingContext())
        {
            ctx.DrawImage(_base, new Rect(0, 0, width, height),
                new Rect(x, y, width, height));
        }

        // Shift the text stack into the new coordinate frame first (and cull
        // annotations that fell outside), then commit the cropped bitmap —
        // the annotation state is snapshotted into the commit.
        Document.ApplyCropToAnnotations(x, y, width, height);

        // The cropped bitmap replaces the working image entirely — the
        // display's letterboxing/aspect handles the size change.
        Document.CommitPaintedImage(cropped);
        _base.Dispose();
    }
}
