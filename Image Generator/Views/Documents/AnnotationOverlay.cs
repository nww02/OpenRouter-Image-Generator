using System;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Views.Documents;

/// <summary>
/// Panel that hosts one <see cref="TextAnnotationView"/> per annotation and
/// arranges them in the letterboxed image area: the image is displayed with
/// Stretch=Uniform inside the canvas, so the overlay converts image-pixel
/// annotation positions to display pixels with the same scale/centre math.
/// Sits directly over the canvas border; its empty background is
/// non-hit-testable so pointer events fall through to the canvas below.
/// </summary>
public class AnnotationOverlay : Panel
{
    /// <summary>The document whose annotations this overlay displays.</summary>
    public ImageDocumentViewModel? Document { get; set; }

    private INotifyCollectionChanged? _annotationsSubscription;

    /// <summary>
    /// Syncs children with the document's annotation collection. Call after
    /// assigning Document (and whenever the collection changes).
    /// </summary>
    public void SyncChildren()
    {
        if (Document is null)
            return;

        if (!ReferenceEquals(_annotationsSubscription, Document.Annotations))
        {
            if (_annotationsSubscription is not null)
                _annotationsSubscription.CollectionChanged -= OnAnnotationsChanged;
            _annotationsSubscription = Document.Annotations;
            _annotationsSubscription.CollectionChanged += OnAnnotationsChanged;
        }

        Children.Clear();
        foreach (var annotation in Document.Annotations)
        {
            Children.Add(new TextAnnotationView { DataContext = annotation });
        }
    }

    private void OnAnnotationsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => SyncChildren();

    /// <summary>Raised when a child requests in-place editing (caret point attached).</summary>
    public event Action<TextAnnotationViewModel, Point?>? EditRequested;

    private void WireChild(Visual visual)
    {
        if (visual is TextAnnotationView view && !view.HasEditSubscription)
        {
            view.EditRequested += (a, p) => EditRequested?.Invoke(a, p);
            view.HasEditSubscription = true;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
        {
            WireChild(child);
            child.Measure(availableSize);
        }
        return availableSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        PixelSize? pixelSize = null;
        try
        {
            if (Document?.CurrentImageBitmap is { } bmp)
                pixelSize = bmp.PixelSize;
        }
        catch (ObjectDisposedException ex)
        {
            // A disposed display bitmap should never happen; log it loudly
            // (with the undo/commit path that produced it) instead of crashing.
            System.Diagnostics.Debug.WriteLine(
                $"[AnnotationOverlay] DISPOSED display bitmap during arrange:\n{ex.StackTrace}");
        }

        if (pixelSize is not { } size || size.Width < 1)
        {
            // No (usable) image: park children out of view.
            foreach (var child in Children)
                child.Arrange(new Rect(-10000, -10000, 0, 0));
            return finalSize;
        }

        // Same letterbox math as the view's MapToImagePixels.
        var (sx, sy) = (finalSize.Width / size.Width,
                        finalSize.Height / size.Height);
        var scale = Math.Min(sx, sy);
        var offX = (finalSize.Width - size.Width * scale) / 2.0;
        var offY = (finalSize.Height - size.Height * scale) / 2.0;

        foreach (var child in Children)
        {
            if (child is TextAnnotationView view &&
                view.DataContext is TextAnnotationViewModel a)
            {
                if (Math.Abs(view.Scale - scale) > 0.0001)
                    view.Scale = scale; // re-measure/render at the new zoom

                child.Arrange(new Rect(
                    a.X * scale + offX,
                    a.Y * scale + offY,
                    child.DesiredSize.Width,
                    child.DesiredSize.Height));
            }
        }

        return finalSize;
    }
}
