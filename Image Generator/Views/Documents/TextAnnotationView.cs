using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Image_Generator.Tools;
using Image_Generator.Utils;
using Image_Generator.ViewModels;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Views.Documents;

/// <summary>
/// One floating text annotation, rendered as vector geometry (outline stroke
/// then fill — see ImageUtils.DrawAnnotation) inside the annotation overlay.
/// Provides the interaction: click to focus (dotted border + resize handle
/// appear), drag to move, drag the handle to change the wrap width,
/// double-click to edit in place. All coordinates convert between display
/// pixels (this view's space) and image pixels (the annotation's space) via
/// the scale set by the overlay.
/// </summary>
public class TextAnnotationView : Control, Avalonia.Rendering.ICustomHitTest
{
    /// <summary>Display pixels per image pixel (letterbox-fit scale).</summary>
    public static readonly StyledProperty<double> ScaleProperty =
        AvaloniaProperty.Register<TextAnnotationView, double>(nameof(Scale), 1.0);

    public double Scale
    {
        get => GetValue(ScaleProperty);
        set => SetValue(ScaleProperty, value);
    }

    private TextAnnotationViewModel Annotation =>
        (TextAnnotationViewModel)DataContext!;

    private ImageDocumentViewModel? Document =>
        this.FindAncestorOfType<AnnotationOverlay>()?.Document;

    /// <summary>
    /// Raised when the user clicks with the text tool; the point is the
    /// view-local click position, where the caret should land.
    /// </summary>
    public event Action<TextAnnotationViewModel, Point?>? EditRequested;

    /// <summary>Guard so the overlay doesn't double-subscribe (internal).</summary>
    internal bool HasEditSubscription { get; set; }

    // drag/resize state
    private bool _dragging;
    private bool _resizing;
    private Point _pointerStart;
    private double _origX, _origY, _origWidth, _origFontSize;
    private const double HandleSize = 10; // display px

    private INotifyPropertyChanged? _annotationSubscription;

    /// <summary>Annotation changes (text, colours, selection, moves) repaint this view.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == DataContextProperty)
        {
            if (_annotationSubscription is not null)
                _annotationSubscription.PropertyChanged -= OnAnnotationPropertyChanged;
            _annotationSubscription = change.NewValue as INotifyPropertyChanged;
            if (_annotationSubscription is not null)
                _annotationSubscription.PropertyChanged += OnAnnotationPropertyChanged;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    private void OnAnnotationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        InvalidateMeasure();
        InvalidateVisual();

        // This environment's stale-render bug (see MdiRedrawHelper) swallows
        // small invalidations — without the forced pass, drags don't paint
        // until the next unrelated event. The overlay-level pass re-measures
        // the sibling views and re-arranges them (a moved child needs the
        // panel's arrange to move it).
        if (this.FindAncestorOfType<AnnotationOverlay>() is { } overlay)
        {
            overlay.InvalidateMeasure();
            MdiRedrawHelper.ForceRedraw(overlay);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (DataContext is not TextAnnotationViewModel a)
            return default;

        var ft = a.BuildFormattedText(Scale);
        var handleAllowance = a.IsSelected ? HandleSize : 0;
        // The box IS the wrap column (like the editor), not the rendered
        // text width — so the dotted selection rect and the editor match.
        return new Size(
            Math.Max(1, a.WidthPx * Scale) + handleAllowance,
            Math.Max(1, ft.Height) + handleAllowance);
    }

    /// <summary>The annotation's box in display px: wrap column × text height.</summary>
    private Rect BoxRect()
    {
        var a = (TextAnnotationViewModel)DataContext!;
        var ft = a.BuildFormattedText(Scale);
        return new Rect(0, 0, Math.Max(1, a.WidthPx * Scale), Math.Max(1, ft.Height));
    }

    public override void Render(DrawingContext context)
    {
        if (DataContext is not TextAnnotationViewModel a)
            return;

        if (!a.IsEditing)
            ImageUtils.DrawAnnotation(context, a, Scale, new Point(0, 0));

        if (a.IsSelected)
        {
            var box = BoxRect();

            var dashed = new Pen(
                new SolidColorBrush(Colors.DodgerBlue), 1,
                new DashStyle(DashStyle.Dash.Dashes, 0));

            context.DrawRectangle(null, dashed, box.Inflate(1));

            // resize handle: filled square at the bottom-right corner
            context.DrawRectangle(
                new SolidColorBrush(Colors.DodgerBlue),
                new Pen(new SolidColorBrush(Colors.White), 1),
                new Rect(box.Right - HandleSize / 2, box.Bottom - HandleSize / 2,
                         HandleSize, HandleSize));
        }
    }

    /// <summary>Whether the point is in the resize-handle square.</summary>
    private bool IsOnHandle(Point p)
    {
        if (DataContext is not TextAnnotationViewModel a || !a.IsSelected)
            return false;
        var box = BoxRect();
        return Math.Sqrt(Math.Pow(p.X - box.Right, 2) + Math.Pow(p.Y - box.Bottom, 2)) <= HandleSize;
    }

    /// <summary>
    /// Pointer position relative to the overlay panel — NOT this view. The
    /// view itself moves while dragging, so deltas taken relative to it feed
    /// back into themselves (jitter): the overlay is the stable reference.
    /// </summary>
    private Point PointerPos(PointerEventArgs e)
    {
        var reference = (Visual?)this.FindAncestorOfType<AnnotationOverlay>() ?? (Visual)this;
        return e.GetCurrentPoint(reference).Position;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var doc = Document;
        if (doc is null || DataContext is not TextAnnotationViewModel a)
            return;

        var pos = PointerPos(e);
        var localPos = e.GetCurrentPoint(this).Position;

        doc.SelectAnnotation(a);
        doc.OpenTextGesture();
        _pointerStart = pos;
        _origX = a.X;
        _origY = a.Y;
        _origWidth = a.WidthPx;
        _origFontSize = a.FontSizePx;

        // Text tool: click opens the editor with the caret at the click
        // point (no new annotation — the canvas handler only creates one
        // for clicks that land OFF any annotation).
        if (ToolboxAccess.Current?.SelectedTool == ToolboxTool.Text)
        {
            EditRequested?.Invoke(a, localPos);
            e.Handled = true;
            return;
        }

        // Arrow tool: drag to move, drag the handle to resize.
        if (IsOnHandle(localPos))
        {
            _resizing = true;
        }
        else
        {
            _dragging = true;
        }

        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (DataContext is not TextAnnotationViewModel a)
            return;

        if (_dragging)
        {
            var pos = PointerPos(e);
            var d = (pos - _pointerStart) / Scale;

            // Keep the box inside the image: no floating over the main window.
            var maxX = 0.0;
            var maxY = 0.0;
            if (Document?.CurrentImageBitmap is { } bmp)
            {
                maxX = Math.Max(0, bmp.PixelSize.Width - a.WidthPx);
                maxY = Math.Max(0, bmp.PixelSize.Height - a.GetPixelHeight(1.0));
            }
            a.X = Math.Clamp(_origX + d.X, 0, maxX);
            a.Y = Math.Clamp(_origY + d.Y, 0, maxY);
            Document?.MarkTextGestureDirty();
            e.Handled = true;
        }
        else if (_resizing)
        {
            // Wrapping is off, so the box width IS the text — dragging the
            // handle therefore scales the TEXT SIZE proportionally to the
            // width change (drag right = bigger, left = smaller).
            var pos = PointerPos(e);
            var d = (pos - _pointerStart) / Scale;
            var newWidth = Math.Max(16, _origWidth + d.X);
            var ratio = newWidth / Math.Max(1, _origWidth);
            a.FontSizePx = Math.Clamp(_origFontSize * ratio, 8, 512);
            Document?.MarkTextGestureDirty();
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _dragging = false;
        _resizing = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    /// <summary>The annotation's hit area: the text bounds (plus handle).</summary>
    public bool HitTest(Point point)
    {
        if (DataContext is not TextAnnotationViewModel a)
            return false;
        var w = Math.Max(1, a.WidthPx * Scale) + (a.IsSelected ? HandleSize : 0);
        var h = BoxRect().Height + (a.IsSelected ? HandleSize : 0);
        return point.X >= 0 && point.Y >= 0 && point.X <= w && point.Y <= h;
    }
}
