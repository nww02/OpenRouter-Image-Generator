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

    /// <summary>Display scale the editor is currently laid out at.</summary>
    private double _editorScale = 1;

    /// <summary>Click point (view-local) where the caret should land, or null.</summary>
    private Point? _editorCaretAt;

    /// <summary>Live shape styling: toolbox colour/border/invert changes
    /// apply to the pending (unbaked) shape immediately. The toolbox is a
    /// DIFFERENT view-model than the document — subscribe to it, not the doc.</summary>
    private System.ComponentModel.PropertyChangedEventHandler? _toolboxStyleHandler;

    // Pending shape (drawn rectangle/oval awaiting bake) interaction state.
    private bool _pendingDragging;
    private bool _pendingResizing;
    private Point _pendingPointerStart;   // display px, border-relative
    private Rect _pendingStartBounds;     // image px

    public ImageDocumentView()
    {
        InitializeComponent();

        CanvasBorder.PointerPressed += OnCanvasPointerPressed;
        CanvasBorder.PointerMoved += OnCanvasPointerMoved;
        CanvasBorder.PointerReleased += OnCanvasPointerReleased;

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
                _overlay.InvalidateMeasure();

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
                if (e.PropertyName is nameof(ToolboxViewModel.RectangleFillColor)
                    or nameof(ToolboxViewModel.RectangleBorderColor)
                    or nameof(ToolboxViewModel.RectangleBorderScale)
                    or nameof(ToolboxViewModel.RectangleInvert))
                {
                    if (DataContext is ImageDocumentViewModel vm && vm.HasPendingShape)
                        vm.UpdatePendingShapeStyle(tb.RectangleFillColor, tb.RectangleBorderColor,
                            tb.RectangleBorderScale, tb.RectangleInvert);
                }
            };
            tb.PropertyChanged += _toolboxStyleHandler;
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

    private void OnCanvasPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not ImageDocumentViewModel vm || vm.CurrentImageBitmap is not { } bmp)
            return;
        var toolbox = Toolbox;
        if (toolbox is null)
            return;

        var border = (Border)sender!;
        var point = e.GetCurrentPoint(border);

        // Only the LEFT button drives strokes/interactions: a right-click
        // opens the context menu — it must not start a rubber rectangle
        // (which then lingers after the menu item is selected).
        if (!point.Properties.IsLeftButtonPressed)
            return;

        var pos = point.Position;
        var imgPos = MapToImagePixels(pos, border.Bounds.Size, bmp.PixelSize);

        // A pending shape intercepts the click: drag inside it, resize via
        // its handle, or click anywhere else to bake it into the image.
        if (vm.HasPendingShape)
        {
            if (TryBeginPendingInteraction(vm, border, pos, e))
                return;
            vm.CommitPendingShape();
            // fall through: this click continues with normal tool handling.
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
        // Handle is a fixed-size display-pixel square at the bottom-right.
        var handleBox = new Rect(
            dispRect.Right - PendingShape.HandleSize - 4,
            dispRect.Bottom - PendingShape.HandleSize - 4,
            PendingShape.HandleSize + 8, PendingShape.HandleSize + 8);

        if (handleBox.Contains(pos))
        {
            _pendingResizing = true;
        }
        else if (dispRect.Contains(pos))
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
    private static Rect DisplayRect(Rect r, Size borderSize, PixelSize imageSize)
    {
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

    private void OnCanvasPointerMoved(object? sender, PointerEventArgs e)
    {
        if (DataContext is not ImageDocumentViewModel vm)
            return;

        // Pending shape drag/resize (runs before stroke routing).
        if (_pendingDragging || _pendingResizing)
        {
            var host = (Border)sender!;
            var p = e.GetCurrentPoint(host).Position;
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
        // Pending shape drag/resize ends here — the shape STAYS pending
        // (it bakes on the next click elsewhere).
        if (_pendingDragging || _pendingResizing)
        {
            _pendingDragging = false;
            _pendingResizing = false;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        if (!_router.IsActive)
            return;

        e.Pointer.Capture(null);
        _router.Release();

        // The rubber drag may have handed over to a pending shape; tell it
        // the display scale so hairlines render at true display thickness.
        if (DataContext is ImageDocumentViewModel vm2 && vm2.HasPendingShape &&
            vm2.CurrentImageBitmap is { } pbmp && sender is Border b2)
        {
            vm2.SetPendingShapeDisplayScale(DisplayScale(b2.Bounds.Size, pbmp.PixelSize));
        }
        e.Handled = true;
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
