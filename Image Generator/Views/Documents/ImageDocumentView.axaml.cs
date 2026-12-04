using System;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Image_Generator.Tools;
using Image_Generator.ViewModels;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Views.Documents;

public partial class ImageDocumentView : UserControl
{
    private IDisposable? _parentBoundsSubscription;

    /// <summary>Routes pointer events to the active tool's stroke.</summary>
    private readonly StrokeRouter _router = new();

    /// <summary>Hosts the floating text annotations over the canvas.</summary>
    private readonly AnnotationOverlay _overlay = new();

    /// <summary>In-place editor for the annotation being typed into.</summary>
    private readonly TextBox _editor = new();

    /// <summary>Dotted "brush size" cursor shown over the canvas while a
    /// size-using tool is selected (diameter = the tool's Size, image px).</summary>
    private readonly Avalonia.Controls.Shapes.Ellipse _sizeCursor = new()
    {
        Stroke = Brushes.Gray,
        StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 3 },
        StrokeThickness = 1,
        Fill = null,
        IsHitTestVisible = false,
        IsVisible = false,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top
    };

    /// <summary>Tools whose working size the dotted cursor previews.</summary>
    private static readonly ToolboxTool[] SizeCursorTools =
    {
        ToolboxTool.PaintBrush, ToolboxTool.Eraser, ToolboxTool.Line,
        ToolboxTool.Arrow, ToolboxTool.Stamp, ToolboxTool.Blur,
        ToolboxTool.Sharpen, ToolboxTool.BrightnessContrast, ToolboxTool.Saturation,
        ToolboxTool.Grayscale, ToolboxTool.Quantize, ToolboxTool.Pixelate
    };

    /// <summary>Display scale the editor is currently laid out at.</summary>
    private double _editorScale = 1;

    /// <summary>Click point (view-local) where the caret should land, or null.</summary>
    private Point? _editorCaretAt;

    /// <summary>Live shape styling: toolbox colour/border/invert changes
    /// apply to the pending (unbaked) shape immediately. The toolbox is a
    /// DIFFERENT view-model than the document — subscribe to it, not the doc.</summary>
    private System.ComponentModel.PropertyChangedEventHandler? _toolboxStyleHandler;

    /// <summary>Commits pending shapes/lines when the selected tool changes.</summary>
    private System.ComponentModel.PropertyChangedEventHandler? _toolboxToolHandler;

    // Pending shape (drawn rectangle/oval awaiting bake) interaction state.
    private bool _pendingDragging;
    private bool _pendingResizing;
    private bool _pendingRotating;
    private Point _pendingPointerStart;   // display px, border-relative
    private Rect _pendingStartBounds;     // image px
    private double _pendingStartRotation; // degrees

    // Pending polyline vertex index being dragged (-1 = none).
    private int _polyGrabIndex = -1;

    // Pending line (drawn line/arrow awaiting bake) interaction state.
    private enum PendingLineGrab { None, StartHandle, EndHandle, Body }
    private PendingLineGrab _lineGrab;
    private Point _linePointerStart;      // display px, border-relative
    private Point _lineStartBounds;       // image px
    private Point _lineEndBounds;         // image px

    public ImageDocumentView()
    {
        InitializeComponent();

        CanvasBorder.PointerPressed += OnCanvasPointerPressed;
        // Whitespace around the image (CanvasHost but not the border) is
        // also a "click elsewhere" — it crystallises pending edits.
        CanvasHost.PointerPressed += OnHostWhitespacePressed;
        CanvasBorder.PointerMoved += OnCanvasPointerMoved;
        CanvasBorder.PointerReleased += OnCanvasPointerReleased;
        // Wheel over the canvas nudges the selected tool's main dial.
        CanvasBorder.PointerWheelChanged += OnCanvasPointerWheel;

        // Dotted size cursor tracks the pointer while it is over the canvas
        // (moved updates come from OnCanvasPointerMoved's head; a second
        // PointerMoved handler would be skipped once that one marks the
        // event handled).
        CanvasBorder.PointerEntered += OnSizeCursorOverCanvas;
        CanvasBorder.PointerExited += (_, _) => _sizeCursor.IsVisible = false;

        // Overlay sits above the canvas (added last = topmost); the in-place
        // editor sits above the overlay so it can type over everything.
        _overlay.EditRequested += BeginAnnotationEdit;
        CanvasHost.Children.Add(_overlay);

        _editor.AcceptsReturn = true;
        _editor.TextWrapping = TextWrapping.Wrap;
        _editor.Padding = new Thickness(0); // text must align with the drawn text
        _editor.IsVisible = false;
        // Transparent editor: the dotted selection rect (annotation view)
        // is the frame. The class styles kill the theme's chrome (see the
        // annotationEditor styles in the axaml).
        _editor.Classes.Add("annotationEditor");
        _editor.Background = Brushes.Transparent;
        _editor.BorderThickness = new Thickness(0);
        _editor.FocusAdorner = null;
        _editor.KeyDown += (_, e) =>
        {
            // Enter commits; Shift+Enter inserts a newline.
            if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                EndAnnotationEdit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                EndAnnotationEdit();
                e.Handled = true;
            }
        };
        _editor.LostFocus += (_, _) => EndAnnotationEdit();
        _editor.TextChanged += (_, _) =>
        {
            // The box grows horizontally with the text (no wrap): resize the
            // annotation to the laid-out text, then match the editor to it.
            if (_editor.DataContext is TextAnnotationViewModel a)
            {
                a.UpdateAutoSize();
                _editor.Width = Math.Max(24, a.WidthPx * _editorScale);
                _editor.MinHeight = Math.Max(16, a.GetPixelHeight(_editorScale) + 6);
            }
        };
        CanvasHost.Children.Add(_editor);

        // Dotted size cursor: topmost, never hit-tested; shown/positioned by
        // the canvas pointer handlers below.
        CanvasHost.Children.Add(_sizeCursor);

        DataContextChanged += (_, _) => BindDocument();
    }

    /// <summary>Points the overlay and event hooks at this window's document.</summary>
    private void BindDocument()
    {
        if (DataContext is not ImageDocumentViewModel vm)
            return;

        _overlay.Document = vm;
        _overlay.SyncChildren();

        vm.OverlayChanged += () =>
        {
            _overlay.SyncChildren();
            _overlay.InvalidateMeasure();
        };
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ImageDocumentViewModel.CurrentImageBitmap))
            {
                _overlay.InvalidateMeasure();

                // Keep the effect sliders' dynamic maxima in step with the
                // image (blur ≤ smaller side, pixelate ≤ width).
                if (Toolbox is { } tb && vm.CurrentImageBitmap is { } bmp)
                    tb.UpdateImageSize(bmp.PixelSize.Width, bmp.PixelSize.Height);
            }
        };
        vm.SelectedAnnotationChanged += a =>
        {
            // Editing ends when the edited annotation loses the focus.
            if (_editor.IsVisible && a != _editor.DataContext)
                EndAnnotationEdit();
        };
    }

    /// <summary>
    /// Dock's MdiLayoutPanel measures MDI windows with the full panel size but
    /// arranges them at their (smaller) MdiBounds. Star-sized rows/columns
    /// resolve their pixel lengths from the measure constraint, so an
    /// over-large constraint makes the textarea overflow the window (and the
    /// canvas row resolve to the image's aspect-fit size instead of the
    /// window's). Clamping the constraint to the parent slot — the size this
    /// view was actually arranged into last layout pass — keeps measure and
    /// arrange in agreement: the view always sizes itself to the MDI window,
    /// never to its content.
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Parent is Control { } parent)
        {
            var slot = parent.Bounds;
            if (slot.Width > 0 && slot.Height > 0)
            {
                availableSize = new Size(
                    Math.Min(availableSize.Width, slot.Width),
                    Math.Min(availableSize.Height, slot.Height));
            }
        }

        return base.MeasureOverride(availableSize);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Live shape styling: subscribe to the global toolbox (the colours,
        // border scale and invert checkbox live there).
        if (_toolboxStyleHandler is null && Toolbox is { } tb)
        {
            _toolboxStyleHandler = (_, e) =>
            {
                if (DataContext is not ImageDocumentViewModel vm)
                    return;

                if (e.PropertyName is nameof(ToolboxViewModel.RectangleFillColor)
                    or nameof(ToolboxViewModel.RectangleBorderColor)
                    or nameof(ToolboxViewModel.RectangleBorderScale)
                    or nameof(ToolboxViewModel.RectangleInvert)
                    or nameof(ToolboxViewModel.RectangleCornerRadius))
                {
                    if (vm.HasPendingShape)
                        vm.UpdatePendingShapeStyle(tb.RectangleFillColor, tb.RectangleBorderColor,
                            tb.RectangleBorderScale, tb.RectangleInvert, tb.RectangleCornerRadius);
                }

                if (e.PropertyName is nameof(ToolboxViewModel.BrushR)
                    or nameof(ToolboxViewModel.BrushG)
                    or nameof(ToolboxViewModel.BrushB)
                    or nameof(ToolboxViewModel.BrushA)
                    or nameof(ToolboxViewModel.BrushSize)
                    or nameof(ToolboxViewModel.ArrowHeadLength)
                    or nameof(ToolboxViewModel.ArrowHeadAngle)
                    or nameof(ToolboxViewModel.ArrowHeadFilled)
                    or nameof(ToolboxViewModel.ArrowBothHeads))
                {
                    if (vm.HasPendingLine)
                        vm.UpdatePendingLineStyle(tb.BrushColorValue, tb.StrokeWidth,
                            tb.ArrowHeadLength, tb.ArrowHeadAngle, tb.ArrowHeadFilled,
                            tb.ArrowBothHeads);
                    if (vm.HasPendingPolyline)
                        vm.UpdatePendingPolylineStyle(tb.BrushColorValue, tb.StrokeWidth);
                }
            };
            tb.PropertyChanged += _toolboxStyleHandler;
        }

        // Tool switch: commit (bake) any pending shape or line — the user
        // chose a different tool, so the drawn geometry becomes pixels.
        if (_toolboxToolHandler is null && Toolbox is { } tb2)
        {
            _toolboxToolHandler = (_, e) =>
            {
                if (e.PropertyName is not nameof(ToolboxViewModel.SelectedTool))
                    return;
                if (DataContext is ImageDocumentViewModel vm)
                {
                    vm.CommitPendingShape();
                    vm.CommitPendingLine();
                    vm.CommitPendingPolyline();
                }
                // The new tool may not be a size tool — hide until the next
                // pointer move confirms one is.
                _sizeCursor.IsVisible = false;
            };
            tb2.PropertyChanged += _toolboxToolHandler;
        }

        // Re-measure whenever the slot changes (MDI window moved/resized),
        // so star rows/columns re-resolve from the new window size.
        if (Parent is Control parent)
        {
            _parentBoundsSubscription?.Dispose();
            _parentBoundsSubscription = parent.GetObservable(BoundsProperty)
                .Subscribe(new Avalonia.Reactive.AnonymousObserver<Rect>(_ => InvalidateMeasure()));
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _parentBoundsSubscription?.Dispose();
        _parentBoundsSubscription = null;
        if (_toolboxStyleHandler is not null && Toolbox is { } tb)
        {
            tb.PropertyChanged -= _toolboxStyleHandler;
            _toolboxStyleHandler = null;
        }
        if (_toolboxToolHandler is not null && Toolbox is { } tb3)
        {
            tb3.PropertyChanged -= _toolboxToolHandler;
            _toolboxToolHandler = null;
        }
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>
    /// Maps a position in the canvas border to true image pixel coordinates,
    /// accounting for Stretch=Uniform letterboxing. Returns null when there is
    /// no image or the position is in the letterbox area.
    /// </summary>
    private Point? MapToImagePixels(Point pos, Size borderSize, PixelSize imageSize)
    {
        var (sx, sy) = (borderSize.Width / imageSize.Width,
                        borderSize.Height / imageSize.Height);
        var scale = Math.Min(sx, sy);

        var dispW = imageSize.Width * scale;
        var dispH = imageSize.Height * scale;
        var offX = (borderSize.Width - dispW) / 2.0;
        var offY = (borderSize.Height - dispH) / 2.0;

        var ix = (pos.X - offX) / scale;
        var iy = (pos.Y - offY) / scale;

        if (ix < 0 || iy < 0 || ix >= imageSize.Width || iy >= imageSize.Height)
            return null;
        return new Point(ix, iy);
    }

    /// <summary>The shared toolbox state (tool selection, colours, sizes).</summary>
    private ToolboxViewModel? Toolbox =>
        Avalonia.Application.Current?.ApplicationLifetime
            is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
        && desktop.MainWindow?.DataContext is MainWindowViewModel mvm
            ? mvm.Toolbox
            : null;

    /// <summary>
    /// Clicks that land on the canvas host but OUTSIDE the image border
    /// (checkerboard / padding) never reach the border's handlers, so the
    /// "click elsewhere crystallises the pending edit" rule needs its own
    /// hook here. Bubbled child clicks (already handled) are ignored.
    /// </summary>
    private void OnHostWhitespacePressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || DataContext is not ImageDocumentViewModel vm)
            return;
        var committed = false;
        if (vm.HasPendingLine) { vm.CommitPendingLine(); committed = true; }
        if (vm.HasPendingShape) { vm.CommitPendingShape(); committed = true; }
        if (vm.HasPendingPolyline) { vm.CommitPendingPolyline(); committed = true; }
        if (committed)
            e.Handled = true;
    }

    /// <summary>
    /// Mouse wheel over the canvas adjusts the selected tool's primary dial
    /// (size / border / tolerance / scale) — the toolbox maps the tool to
    /// the property. Crop and the plain cursor have nothing to adjust.
    /// </summary>
    private void OnCanvasPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (Toolbox is not { } toolbox)
            return;
        if (toolbox.SelectedTool is ToolboxTool.Cursor or ToolboxTool.Crop)
            return;
        toolbox.AdjustByWheel(e.Delta.Y > 0 ? 1 : -1);
        // The dial just changed — re-size the circle under the pointer.
        if (sender is Border border)
            UpdateSizeCursor(border, e.GetCurrentPoint(border).Position);
        e.Handled = true;
    }

    private void OnCanvasPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not ImageDocumentViewModel vm || vm.CurrentImageBitmap is not { } bmp)
            return;
        var toolbox = Toolbox;
        if (toolbox is null)
            return;

        var border = (Border)sender!;
        var point = e.GetCurrentPoint(border);

        // A right-click ENDS a pending polyline (the classic polygon
        // commit), and otherwise opens the context menu — it must not start
        // a rubber rectangle (which would linger after the menu closes).
        if (!point.Properties.IsLeftButtonPressed)
        {
            if (point.Properties.IsRightButtonPressed && vm.HasPendingPolyline)
            {
                vm.CommitPendingPolyline();
                e.Handled = true;
            }
            return;
        }

        var pos = point.Position;
        var imgPos = MapToImagePixels(pos, border.Bounds.Size, bmp.PixelSize);

        // Line tool in polyline mode: click points to append, drag existing
        // points to move, click near the FIRST point or right-click to end.
        if (toolbox.SelectedTool == ToolboxTool.Line && toolbox.LineIsPolyline)
        {
            if (imgPos is not { } pt)
                return;

            if (!vm.HasPendingPolyline)
            {
                vm.BeginPendingPolyline(pt, toolbox.BrushColorValue, toolbox.StrokeWidth,
                    toolbox.LineClosePolygon, vm.PrepareToolEdit());
            }
            else if (_polyGrabIndex >= 0 || TryGrabPolylinePoint(vm, border, pos, e))
            {
                // drag already started, or started now
            }
            else if (vm.PendingPolylinePoints.Count >= 2 && NearFirstPolylinePoint(vm, border, pos))
            {
                vm.CommitPendingPolyline();
            }
            else
            {
                vm.AddPendingPolylinePoint(pt);
            }
            e.Handled = true;
            return;
        }

        // A pending line intercepts the click: drag an end handle to reshape,
        // drag the body to move, or click anywhere else to bake it.
        if (vm.HasPendingLine)
        {
            if (TryBeginPendingLineInteraction(vm, border, pos, e))
                return;
            vm.CommitPendingLine();
            // fall through: this click continues with normal tool handling.
        }

        // A pending shape intercepts the click: drag inside it, resize via
        // its handle, or click anywhere else to bake it into the image.
        if (vm.HasPendingShape)
        {
            if (TryBeginPendingInteraction(vm, border, pos, e))
                return;
            vm.CommitPendingShape();
            // fall through: this click continues with normal tool handling.
        }

        // Stamp tool: place the selected stamp as a pending shape (drag/resize
        // then bake on click elsewhere — same flow as rect/oval).
        if (toolbox.SelectedTool == ToolboxTool.Stamp)
        {
            if (imgPos is not { } at || toolbox.SelectedStampPath is not { } path)
                return;
            var stamp = GetOrLoadStamp(path);
            if (stamp is null)
                return;
            var baseImage = vm.PrepareToolEdit();
            var w = Math.Max(8, toolbox.StampSize);
            var h = w * stamp.PixelSize.Height / Math.Max(1, stamp.PixelSize.Width);
            var bounds = new Rect(at.X - w / 2, at.Y - h / 2, w, h);
            vm.BeginPendingStamp(bounds, stamp, baseImage);
            ToolboxViewModel.RegisterStampUse(path);
            e.Handled = true;
            return;
        }

        // Text tool: place a new annotation at the click and start editing.
        if (toolbox.SelectedTool == ToolboxTool.Text)
        {
            if (imgPos is not { } at)
                return;
            var annotation = vm.AddTextAnnotation(
                at, toolbox.TextFontFamily, toolbox.TextFontSizePx,
                toolbox.TextFillColor, toolbox.TextOutlineColor,
                toolbox.TextOutlineScale);
            var view = _overlay.Children
                .OfType<TextAnnotationView>()
                .FirstOrDefault(v => ReferenceEquals(v.DataContext, annotation));
            if (view is not null)
                BeginAnnotationEdit(annotation, null);
            e.Handled = true;
            return;
        }

        // Arrow tool: clicking empty canvas clears the text selection.
        if (toolbox.SelectedTool == ToolboxTool.Cursor)
        {
            if (imgPos is not null)
                vm.ClearAnnotationSelection();
            return;
        }

        if (imgPos is not { } strokePos)
            return;

        _router.Press(vm, toolbox, strokePos);
        if (_router.IsActive)
            e.Pointer.Capture(border);
        e.Handled = true;
    }

    /// <summary>
    /// Begins a drag or resize of the pending shape (display-space hit
    /// testing, like the text annotations). Returns true when the press is
    /// consumed; false means the click was outside the shape — bake it.
    /// </summary>
    private bool TryBeginPendingInteraction(
        ImageDocumentViewModel vm, Border border, Point pos, PointerPressedEventArgs e)
    {
        var dispRect = DisplayRect(vm.PendingShapeBounds, border.Bounds.Size, vm.CurrentImageBitmap!.PixelSize);
        // Drag hit area: the rotated rectangle's bounding box, so a stamp
        // poking out beyond the axis-aligned rect still grabs as a drag.
        var dragRect = dispRect;
        if (vm.PendingShapeRotation is { } rot && Math.Abs(rot % 180) > 0.01)
        {
            var t = rot * Math.PI / 180.0;
            var cos = Math.Abs(Math.Cos(t));
            var sin = Math.Abs(Math.Sin(t));
            var w = dispRect.Width * cos + dispRect.Height * sin;
            var h = dispRect.Width * sin + dispRect.Height * cos;
            dragRect = new Rect(
                dispRect.X + dispRect.Width / 2 - w / 2,
                dispRect.Y + dispRect.Height / 2 - h / 2, w, h);
        }
        // Handle: display-pixel square centred on the ROTATED bottom-right
        // corner (handles ride the corners as the shape turns).
        var rotationMatrix = RotationMatrixFor(dispRect, vm.PendingShapeRotation);
        var handleSize = PendingShape.HandleSize / DisplayScale(border.Bounds.Size, vm.CurrentImageBitmap!.PixelSize);
        var br = rotationMatrix.Transform(new Point(dispRect.Right, dispRect.Bottom));
        var handleBox = new Rect(
            br.X - handleSize / 2 - 4, br.Y - handleSize / 2 - 4,
            handleSize + 8, handleSize + 8);

        // Rotate handle: circle just outside the ROTATED top-right corner,
        // along the centre→corner diagonal (stamps only).
        var rotateCentre = default(Point?);
        if (vm.PendingShapeCanRotate)
        {
            var centre = new Point(dispRect.X + dispRect.Width / 2, dispRect.Y + dispRect.Height / 2);
            var corner = new Point(dispRect.Right, dispRect.Top);
            var off = corner - centre;
            var len = Math.Max(1, Math.Sqrt(off.X * off.X + off.Y * off.Y));
            var dist = len + handleSize * 1.1;
            rotateCentre = rotationMatrix.Transform(new Point(
                centre.X + off.X / len * dist, centre.Y + off.Y / len * dist));
        }
        var rotateBox = rotateCentre is { } rc
            ? new Rect(rc.X - handleSize, rc.Y - handleSize, handleSize * 2, handleSize * 2)
            : new Rect(0, 0, -1, -1);

        if (rotateCentre is { } && rotateBox.Contains(pos))
        {
            _pendingRotating = true;
            _pendingStartRotation = vm.PendingShapeRotation;
        }
        else if (handleBox.Contains(pos))
        {
            _pendingResizing = true;
        }
        else if (dragRect.Contains(pos))
        {
            _pendingDragging = true;
        }
        else
        {
            return false; // click elsewhere: bake (caller commits)
        }

        _pendingPointerStart = pos;
        _pendingStartBounds = vm.PendingShapeBounds;
        e.Pointer.Capture(border);
        e.Handled = true;
        return true;
    }

    /// <summary>Converts an image-pixel rect to display space (letterbox math).</summary>
    private static Rect DisplayRect(Rect r, Size borderSize, PixelSize imageSize)    {
        var (sx, sy) = (borderSize.Width / imageSize.Width,
                        borderSize.Height / imageSize.Height);
        var scale = Math.Min(sx, sy);
        var offX = (borderSize.Width - imageSize.Width * scale) / 2.0;
        var offY = (borderSize.Height - imageSize.Height * scale) / 2.0;
        return new Rect(
            r.X * scale + offX, r.Y * scale + offY,
            r.Width * scale, r.Height * scale);
    }

    /// <summary>Display px per image px for the canvas (letterbox scale).</summary>
    private static double DisplayScale(Size borderSize, PixelSize imageSize) =>
        Math.Min(borderSize.Width / imageSize.Width, borderSize.Height / imageSize.Height);

    /// <summary>Converts an image-pixel point to display space (letterbox math).</summary>
    private static Point DisplayPoint(Point p, Size borderSize, PixelSize imageSize)
    {
        var scale = DisplayScale(borderSize, imageSize);
        var offX = (borderSize.Width - imageSize.Width * scale) / 2.0;
        var offY = (borderSize.Height - imageSize.Height * scale) / 2.0;
        return new Point(p.X * scale + offX, p.Y * scale + offY);
    }

    /// <summary>
    /// Matrix rotating a display-space rect about its centre by the given
    /// degrees — the view-side twin of PendingShape.RotationMatrix.
    /// </summary>
    private static Matrix RotationMatrixFor(Rect rect, double degrees)
    {
        var t = degrees * Math.PI / 180.0;
        var cos = Math.Cos(t);
        var sin = Math.Sin(t);
        var cx = rect.X + rect.Width / 2;
        var cy = rect.Y + rect.Height / 2;
        return new Matrix(
            cos, sin, -sin, cos,
            cx - cos * cx + sin * cy,
            cy - sin * cx - cos * cy);
    }

    /// <summary>True when the press is within grab distance of the pending
    /// polyline's FIRST vertex (the click-to-close gesture).</summary>
    private bool NearFirstPolylinePoint(ImageDocumentViewModel vm, Border border, Point pos)
    {
        if (vm.CurrentImageBitmap is not { } bmp || vm.PendingPolylinePoints.Count == 0)
            return false;
        var first = DisplayPoint(vm.PendingPolylinePoints[0], border.Bounds.Size, bmp.PixelSize);
        var pad = PendingShape.HandleSize + 8;
        return new Rect(first.X - pad, first.Y - pad, pad * 2, pad * 2).Contains(pos);
    }

    /// <summary>Begins a vertex drag when the press lands near an existing
    /// pending-polyline vertex (nearest wins). True when grabbed.</summary>
    private bool TryGrabPolylinePoint(
        ImageDocumentViewModel vm, Border border, Point pos, PointerPressedEventArgs e)
    {
        if (vm.CurrentImageBitmap is not { } bmp)
            return false;
        var pad = PendingShape.HandleSize + 8;
        var best = -1;
        var bestDist = double.MaxValue;
        var pts = vm.PendingPolylinePoints;
        for (var i = 0; i < pts.Count; i++)
        {
            var d = DisplayPoint(pts[i], border.Bounds.Size, bmp.PixelSize);
            var dist = Math.Sqrt((d.X - pos.X) * (d.X - pos.X) + (d.Y - pos.Y) * (d.Y - pos.Y));
            if (dist < pad && dist < bestDist)
            {
                bestDist = dist;
                best = i;
            }
        }
        if (best < 0)
            return false;
        _polyGrabIndex = best;
        e.Pointer.Capture(border);
        e.Handled = true;
        return true;
    }

    /// <summary>
    /// Begins a pending-line interaction: grabbing an end handle reshapes the
    /// line, grabbing the body moves it whole; anything else is a click
    /// elsewhere (caller bakes). Image-pixel hit boxes are padded to a
    /// display-pixel minimum so handles stay grabbable when zoomed out.
    /// </summary>
    private bool TryBeginPendingLineInteraction(
        ImageDocumentViewModel vm, Border border, Point pos, PointerPressedEventArgs e)
    {
        if (vm.CurrentImageBitmap is not { } bmp)
            return false;

        var scale = DisplayScale(border.Bounds.Size, bmp.PixelSize);
        var dispStart = DisplayPoint(vm.PendingLineStart, border.Bounds.Size, bmp.PixelSize);
        var dispEnd = DisplayPoint(vm.PendingLineEnd, border.Bounds.Size, bmp.PixelSize);

        // Display-pixel hit box around each handle (padded, like the shape's).
        var pad = PendingShape.HandleSize + 8;

        PendingLineGrab grab;
        if (new Rect(dispStart.X - pad, dispStart.Y - pad, pad * 2, pad * 2).Contains(pos))
            grab = PendingLineGrab.StartHandle;
        else if (new Rect(dispEnd.X - pad, dispEnd.Y - pad, pad * 2, pad * 2).Contains(pos))
            grab = PendingLineGrab.EndHandle;
        else if (DistanceToSegment(pos, dispStart, dispEnd) <= pad)
            grab = PendingLineGrab.Body;
        else
            return false;

        _lineGrab = grab;
        _linePointerStart = pos;
        _lineStartBounds = vm.PendingLineStart;
        _lineEndBounds = vm.PendingLineEnd;
        e.Pointer.Capture(border);
        e.Handled = true;
        return true;
    }

    /// <summary>Distance from a point to a segment, in display pixels.</summary>
    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = dx * dx + dy * dy;
        if (len2 < 1e-9)
            return Math.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));
        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
        var cx = a.X + t * dx;
        var cy = a.Y + t * dy;
        return Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
    }

    // Stamps: cached decoded bitmaps (paths come from the stamps folder).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Bitmap> StampCache = new();

    private static Bitmap? GetOrLoadStamp(string path)
    {
        try
        {
            return StampCache.GetOrAdd(path, p => new Bitmap(p));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Shows the transparent in-place editor over the annotation's box: font
    /// family and size match the rendered text (scaled to display pixels).
    /// Positioning waits for the next layout pass — a freshly created
    /// annotation's view is not arranged yet, so TranslatePoint would
    /// otherwise give the canvas origin.
    /// </summary>
    private void BeginAnnotationEdit(TextAnnotationViewModel a, Point? caretAt)
    {
        _editor.DataContext = a;
        _editor.Bind(TextBox.TextProperty,
            new Avalonia.Data.Binding(nameof(TextAnnotationViewModel.Text))
            {
                Source = a,
                Mode = Avalonia.Data.BindingMode.TwoWay
            });
        _editorCaretAt = caretAt;

        a.IsEditing = true;

        // All metrics are resolved AFTER the view's next arrange: a freshly
        // created annotation isn't laid out yet, so its Scale is still the
        // default 1.0 — sizing from it made the editor render massively
        // oversized until focus was lost. The view is also resolved fresh
        // here: the click's view instance may be stale (SyncChildren rebuilds
        // children whenever the annotation set changes, which selecting and
        // removing an empty box does) — a detached view's TranslatePoint
        // would silently leave the editor at its previous position.
        Dispatcher.UIThread.Post(() =>
        {
            if (!a.IsEditing)
                return;

            var view = _overlay.Children
                .OfType<TextAnnotationView>()
                .FirstOrDefault(v => ReferenceEquals(v.DataContext, a));
            if (view is null)
            {
                EndAnnotationEdit();
                return;
            }

            var scale = view.Scale;
            _editorScale = scale;

            _editor.FontFamily = new FontFamily(a.FontFamily);
            _editor.FontSize = Math.Max(8, a.FontSizePx * scale);
            _editor.Foreground = new SolidColorBrush(a.FillColor);
            _editor.CaretBrush = new SolidColorBrush(a.OutlineColor);
            _editor.VerticalAlignment = VerticalAlignment.Top;
            _editor.HorizontalAlignment = HorizontalAlignment.Left;
            _editor.MinHeight = Math.Max(16, a.GetPixelHeight(scale) + 6);
            _editor.Width = Math.Max(24, a.WidthPx * scale);

            // Now that the view is arranged, place the editor on its box.
            var origin = view.TranslatePoint(new Point(0, 0), CanvasHost);
            if (origin is { } o)
                _editor.Margin = new Thickness(o.X, o.Y, 0, 0);

            _editor.IsVisible = true;
            _editor.Focus();

            if (_editorCaretAt is { } click)
            {
                // Place the caret where the user clicked (text-tool click).
                _editor.CaretIndex = CaretIndexFor(a, click.X, scale);
            }
            else
            {
                _editor.SelectAll();
            }
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Finds the character offset whose left edge is nearest to the click:
    /// prefix widths are measured at display scale, left-aligned with zero
    /// padding, exactly as the editor lays the text out.
    /// </summary>
    private static int CaretIndexFor(TextAnnotationViewModel a, double clickX, double scale)
    {
        var text = a.Text ?? string.Empty;
        var typeface = new Typeface(a.FontFamily);

        double Measure(string s) =>
            new FormattedText(s, System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, typeface,
                Math.Max(8, a.FontSizePx * scale), Brushes.Black).Width;

        for (var i = 0; i < text.Length; i++)
        {
            if (Measure(text[..(i + 1)]) > clickX)
                return i;
        }
        return text.Length;
    }

    /// <summary>Closes the in-place editor and commits the edit gesture.
    /// An annotation left with no text is removed — an empty box in the
    /// stack is never useful.</summary>
    private void EndAnnotationEdit()
    {
        if (!_editor.IsVisible)
            return;

        _editor.IsVisible = false;
        if (_editor.DataContext is TextAnnotationViewModel a)
        {
            a.IsEditing = false;
            if (DataContext is ImageDocumentViewModel vm)
            {
                vm.CloseTextGesture(commit: true);
                if (string.IsNullOrEmpty(a.Text))
                    vm.RemoveAnnotation(a);
            }
        }
        _editor.DataContext = null;
    }

    /// <summary>PointerEntered over the canvas: show/refresh the size cursor.</summary>
    private void OnSizeCursorOverCanvas(object? sender, PointerEventArgs e)
    {
        if (sender is Border border)
            UpdateSizeCursor(border, e.GetCurrentPoint(border).Position);
    }

    /// <summary>
    /// Positions the dotted size cursor at the pointer: grey dashed circle,
    /// diameter = the selected tool's Size in image pixels scaled to display
    /// (Stamp previews its width). Hidden for non-size tools, no image, or
    /// pointer outside the canvas.
    /// </summary>
    private void UpdateSizeCursor(Border border, Point pos)
    {
        if (Toolbox is not { } tb
            || DataContext is not ImageDocumentViewModel vm
            || vm.CurrentImageBitmap is not { } bmp
            || !SizeCursorTools.Contains(tb.SelectedTool))
        {
            _sizeCursor.IsVisible = false;
            return;
        }

        // Brush-family tools paint a 2 × radius footprint (StrokeWidth);
        // region effects use the radius directly (footprint also 2 ×).
        // Stamp keeps its width semantics.
        var size = tb.SelectedTool == ToolboxTool.Stamp ? tb.StampSize : tb.StrokeWidth;
        var d = Math.Max(2, size * DisplayScale(border.Bounds.Size, bmp.PixelSize));
        _sizeCursor.Width = d;
        _sizeCursor.Height = d;

        var host = border.TranslatePoint(pos, CanvasHost);
        if (host is { } p)
            _sizeCursor.Margin = new Thickness(p.X - d / 2, p.Y - d / 2, 0, 0);
        _sizeCursor.IsVisible = true;
    }

    private void OnCanvasPointerMoved(object? sender, PointerEventArgs e)
    {
        // Keep the dotted size cursor under the pointer in every branch.
        if (sender is Border moveBorder)
            UpdateSizeCursor(moveBorder, e.GetCurrentPoint(moveBorder).Position);

        if (DataContext is not ImageDocumentViewModel vm)
            return;

        // Pending polyline vertex drag.
        if (_polyGrabIndex >= 0)
        {
            var host = (Border)sender!;
            var p = e.GetCurrentPoint(host).Position;
            var scale = DisplayScale(host.Bounds.Size, vm.CurrentImageBitmap!.PixelSize);
            var img = (p - new Point(0, 0)) / scale; // display offset from canvas origin
            var offX = (host.Bounds.Size.Width - vm.CurrentImageBitmap.PixelSize.Width * scale) / 2.0;
            var offY = (host.Bounds.Size.Height - vm.CurrentImageBitmap.PixelSize.Height * scale) / 2.0;
            var ix = Math.Clamp((p.X - offX) / scale, 0, vm.CurrentImageBitmap.PixelSize.Width);
            var iy = Math.Clamp((p.Y - offY) / scale, 0, vm.CurrentImageBitmap.PixelSize.Height);
            vm.MovePendingPolylinePoint(_polyGrabIndex, new Point(ix, iy));
            e.Handled = true;
            return;
        }

        // Pending line drag (endpoint or body).
        if (_lineGrab != PendingLineGrab.None)
        {
            var host = (Border)sender!;
            var p = e.GetCurrentPoint(host).Position;
            var scale = DisplayScale(host.Bounds.Size, vm.CurrentImageBitmap!.PixelSize);
            var d = (p - _linePointerStart) / scale;

            var (sx0, sy0, ex0, ey0) = (_lineStartBounds.X, _lineStartBounds.Y,
                _lineEndBounds.X, _lineEndBounds.Y);
            var w = vm.CurrentImageBitmap.PixelSize.Width;
            var h = vm.CurrentImageBitmap.PixelSize.Height;

            switch (_lineGrab)
            {
                case PendingLineGrab.StartHandle:
                    vm.MovePendingLinePoints(
                        new Point(Math.Clamp(sx0 + d.X, 0, w), Math.Clamp(sy0 + d.Y, 0, h)), null);
                    break;
                case PendingLineGrab.EndHandle:
                    vm.MovePendingLinePoints(null,
                        new Point(Math.Clamp(ex0 + d.X, 0, w), Math.Clamp(ey0 + d.Y, 0, h)));
                    break;
                case PendingLineGrab.Body:
                    // Both endpoints move together (clamped inside the image
                    // by shifting as much of the delta as fits).
                    var shiftX = d.X;
                    var shiftY = d.Y;
                    if (sx0 + shiftX < 0 || ex0 + shiftX < 0) shiftX = -Math.Min(sx0, ex0);
                    if (sx0 + shiftX > w || ex0 + shiftX > w) shiftX = w - Math.Max(sx0, ex0);
                    if (sy0 + shiftY < 0 || ey0 + shiftY < 0) shiftY = -Math.Min(sy0, ey0);
                    if (sy0 + shiftY > h || ey0 + shiftY > h) shiftY = h - Math.Max(sy0, ey0);
                    vm.MovePendingLinePoints(
                        new Point(sx0 + shiftX, sy0 + shiftY),
                        new Point(ex0 + shiftX, ey0 + shiftY));
                    break;
            }
            e.Handled = true;
            return;
        }

        // Pending shape drag/rotate/resize (runs before stroke routing).
        if (_pendingDragging || _pendingResizing || _pendingRotating)
        {
            var host = (Border)sender!;
            var p = e.GetCurrentPoint(host).Position;

            if (_pendingRotating)
            {
                // Angle from the shape's display centre to the pointer,
                // delta from the gesture start, applied to the start angle.
                var dispRect = DisplayRect(vm.PendingShapeBounds, host.Bounds.Size, vm.CurrentImageBitmap!.PixelSize);
                var centre = new Point(dispRect.X + dispRect.Width / 2, dispRect.Y + dispRect.Height / 2);
                var a0 = Math.Atan2(_pendingPointerStart.Y - centre.Y, _pendingPointerStart.X - centre.X);
                var a1 = Math.Atan2(p.Y - centre.Y, p.X - centre.X);
                var delta = (a1 - a0) * 180.0 / Math.PI;
                vm.RotatePendingShape(Math.Round(_pendingStartRotation + delta, 1));
                e.Handled = true;
                return;
            }

            var scale = DisplayScale(host.Bounds.Size, vm.CurrentImageBitmap!.PixelSize);
            var d = (p - _pendingPointerStart) / scale;

            if (_pendingDragging)
            {
                var maxX = Math.Max(0, vm.CurrentImageBitmap.PixelSize.Width - _pendingStartBounds.Width);
                var maxY = Math.Max(0, vm.CurrentImageBitmap.PixelSize.Height - _pendingStartBounds.Height);
                var x = Math.Clamp(_pendingStartBounds.X + d.X, 0, maxX);
                var y = Math.Clamp(_pendingStartBounds.Y + d.Y, 0, maxY);
                vm.MovePendingShape(new Rect(x, y, _pendingStartBounds.Width, _pendingStartBounds.Height));
            }
            else
            {
                // Resize: the dragged corner; clamped inside the image.
                var anchor = new Point(_pendingStartBounds.X, _pendingStartBounds.Y);
                var right = Math.Clamp(_pendingStartBounds.Right + d.X, anchor.X + 8, vm.CurrentImageBitmap.PixelSize.Width);
                var bottom = Math.Clamp(_pendingStartBounds.Bottom + d.Y, anchor.Y + 8, vm.CurrentImageBitmap.PixelSize.Height);
                vm.MovePendingShape(new Rect(anchor, new Point(right, bottom)));
            }
            e.Handled = true;
            return;
        }

        if (!_router.IsActive)
            return;

        var border = (Border)sender!;
        var pos = e.GetCurrentPoint(border).Position;
        if (MapToImagePixels(pos, border.Bounds.Size, vm.CurrentImageBitmap!.PixelSize) is not { } imgPos)
            return;

        _router.Move(imgPos);
        e.Handled = true;
    }

    private void OnCanvasPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Pending polyline vertex drag ends here — the polyline STAYS
        // pending (it commits on right-click or a click near its first point).
        if (_polyGrabIndex >= 0)
        {
            _polyGrabIndex = -1;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        // Pending line drag ends here — the line STAYS pending (it bakes on
        // the next click elsewhere).
        if (_lineGrab != PendingLineGrab.None)
        {
            _lineGrab = PendingLineGrab.None;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        // Pending shape drag/rotate/resize ends here — the shape STAYS
        // pending (it bakes on the next click elsewhere).
        if (_pendingDragging || _pendingResizing || _pendingRotating)
        {
            _pendingDragging = false;
            _pendingResizing = false;
            _pendingRotating = false;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        if (!_router.IsActive)
            return;

        e.Pointer.Capture(null);
        _router.Release();

        // The rubber drag may have handed over to a pending shape or line;
        // tell it the display scale so hairlines render at display thickness.
        if (DataContext is ImageDocumentViewModel vm2 && vm2.CurrentImageBitmap is { } pbmp
            && sender is Border b2)
        {
            var displayScale = DisplayScale(b2.Bounds.Size, pbmp.PixelSize);
            if (vm2.HasPendingShape)
                vm2.SetPendingShapeDisplayScale(displayScale);
            if (vm2.HasPendingLine)
                vm2.SetPendingLineDisplayScale(displayScale);
            if (vm2.HasPendingPolyline)
                vm2.SetPendingPolylineDisplayScale(displayScale);
        }
        e.Handled = true;
    }

    /// <summary>
    /// Applies a whole-image transform (rotate/flip) through the standard
    /// undo plumbing: snapshot pushed, transformed result committed.
    /// </summary>
    private void OnTransformClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string action })
            return;
        if (DataContext is not ImageDocumentViewModel vm || vm.CurrentImageBitmap is null)
            return;

        var op = action switch
        {
            "Rotate90" => (Func<Avalonia.Media.Imaging.Bitmap, Avalonia.Media.Imaging.Bitmap>)(b => Utils.PixelOps.ApplyRotate(b, 90)),
            "Rotate270" => b => Utils.PixelOps.ApplyRotate(b, -90),
            "Rotate180" => b => Utils.PixelOps.ApplyRotate(b, 180),
            "FlipH" => b => Utils.PixelOps.ApplyFlip(b, horizontal: true),
            "FlipV" => b => Utils.PixelOps.ApplyFlip(b, horizontal: false),
            "Negative" => Utils.PixelOps.ApplyNegative,
            "ResizeX4" => b => Utils.PixelOps.ApplyScale(b, 4),
            "ResizeX2" => b => Utils.PixelOps.ApplyScale(b, 2),
            "ResizeHalf" => b => Utils.PixelOps.ApplyScale(b, 0.5),
            "ResizeQuarter" => b => Utils.PixelOps.ApplyScale(b, 0.25),
            _ => null
        };
        if (op is null)
            return;

        var baseImage = vm.PrepareToolEdit();
        try
        {
            vm.CommitPaintedImage(op(baseImage));
        }
        finally
        {
            baseImage.Dispose();
        }
    }

    private async void OnHistoryMenuClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string action, DataContext: GenerationRecordViewModel record })
            return;
        if (DataContext is not ImageDocumentViewModel vm)
            return;

        switch (action)
        {
            case "Save":
                await vm.SaveRecordAsync(record);
                break;
            case "Remove":
                vm.RemoveRecord(record);
                break;
            case "CopyPrompt":
                await vm.CopyPromptAsync(record);
                break;
            case "CopyImage":
                await vm.CopyImageAsync(record);
                break;
        }
    }

    private async void OnHistorySaveAllClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ImageDocumentViewModel vm)
            await vm.SaveAllRecordsAsync();
    }

    private async void OnCanvasContextMenuClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string action })
            return;
        if (DataContext is not ImageDocumentViewModel vm)
            return;

        switch (action)
        {
            case "CopyImage":
                await vm.CopyCurrentImageAsync();
                break;
            case "ToSvg":
                if (vm.ConvertImageToSvgCommand.CanExecute(null))
                    vm.ConvertImageToSvgCommand.Execute(null);
                break;
        }
    }
}
