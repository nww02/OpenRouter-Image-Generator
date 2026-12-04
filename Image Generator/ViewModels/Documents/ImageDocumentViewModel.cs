using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm.Controls;
using Image_Generator.Models;
using Image_Generator.Services;
using Image_Generator.Utils;
using Image_Generator.ViewModels;
using Image_Generator.Views;

namespace Image_Generator.ViewModels.Documents;

/// <summary>
/// One image document: MDI floating window with canvas, history,
/// dimensions, prompt and generate/save buttons.
/// </summary>
public partial class ImageDocumentViewModel : Document
{
    private readonly IPreferencesService _preferencesService;
    private readonly AppPreferences _preferences;
    private readonly ProviderFactory _providerFactory;
    private readonly IImageIOService _imageIOService;

    // Shared prompt generator VM so selections persist across dialog opens
    private PromptGeneratorDialogViewModel? _promptGenViewModel;

    public ObservableCollection<GenerationRecordViewModel> History { get; } = new();

    /// <summary>
    /// This window's own copy of the generation model's parameters: the
    /// shared descriptors from preferences plus this window's chosen values.
    /// A null value means "use the model's default" (parameter omitted from
    /// the request). New windows start with every value unset.
    /// </summary>
    public ObservableCollection<ModelParameterValue> ModelParameters { get; } = new();

    /// <summary>
    /// Raised whenever this window makes a billable API call that reported a
    /// cost (image generation, prompt building, image-to-prompt). The dock
    /// factory forwards it to the main window's session total.
    /// </summary>
    public event System.Action<double?>? CostReported;

    /// <summary>
    /// This window's own image generation model. Copied from the configured
    /// default when the window is created; the Model Parameters dialog can
    /// override it per-window (re-fetching that model's parameters from the
    /// API). Generation uses this, not the config value.
    /// </summary>
    [ObservableProperty]
    private string _generationModel = string.Empty;

    [ObservableProperty]
    private GenerationRecordViewModel? _currentRecord;

    [ObservableProperty]
    private string _currentPrompt = string.Empty;

    [ObservableProperty]
    private Bitmap? _currentImageBitmap;

    [ObservableProperty]
    private bool _isGenerating;

    [ObservableProperty]
    private bool _isDirty;

    public bool HasCurrentImage => CurrentImageBitmap is not null;

    #region Undo / redo (pixels + text stack)

    /// <summary>This image's undo stack (see UndoHistory for the model).
    /// Depth comes from Preferences (1-100, default 10) at creation time.</summary>
    public UndoHistory Undo { get; private set; } = new(10);

    /// <summary>
    /// Stamp variant: places a bitmap (from the stamp picker) as a pending
    /// shape; the pending flow (drag/resize/bake) is identical.
    /// </summary>
    public void BeginPendingStamp(Rect bounds, Bitmap stamp, Bitmap baseImage)
    {
        _pendingShape?.Dispose();
        _pendingShape = new Tools.PendingShape(this, baseImage, Tools.ShapeKind.Stamp,
            bounds, Avalonia.Media.Colors.Transparent, Avalonia.Media.Colors.Transparent, 0, false,
            cornerRadius: 0, stamp);
        _pendingShape.RenderPreview();
        PendingShapeChanged?.Invoke();
    }

    /// <summary>Applies a new undo depth (from Preferences) to this window.</summary>
    public void SetUndoLimit(int slots)
    {
        _undoDepth = slots;
        Undo.SetMaxSlots(slots);
    }

    /// <summary>
    /// The working (most recently edited) state: pixels + text stack. Shown
    /// at undo pointer 0; snapshots are shown at pointer &gt; 0.
    /// </summary>
    private ImageState? _workingState;

    /// <summary>Raised whenever undo availability changes, for menu enable states.</summary>
    public event Action? UndoStateChanged;

    public bool CanUndo => Undo.CanUndo;
    public bool CanRedo => Undo.CanRedo;

    /// <summary>Steps back one state (pixels AND annotations) and displays it.
    /// An open text gesture is CLOSED (not cancelled): its pre-change
    /// snapshot is exactly what this undo restores. Cancelling would discard
    /// that snapshot and make the undo a silent no-op.</summary>
    public void PerformUndo()
    {
        if (!Undo.CanUndo)
            return;
        CancelEffectPreview();
        DiscardPendingShape();
        DiscardPendingLine();
        DiscardPendingPolyline();
        CloseTextGesture(commit: true);
        Undo.Undo();
        ApplyState(Undo.Displayed(_workingState!));
        NotifyUndoStateChanged();
    }

    /// <summary>Steps forward one state (back to the working state at 0).</summary>
    public void PerformRedo()
    {
        if (!Undo.CanRedo)
            return;
        CancelEffectPreview();
        DiscardPendingShape();
        DiscardPendingLine();
        DiscardPendingPolyline();
        CloseTextGesture(commit: true);
        Undo.Redo();
        ApplyState(Undo.Displayed(_workingState!));
        NotifyUndoStateChanged();
    }

    /// <summary>
    /// Displays an undo state: pixels into the display, annotations into the
    /// live stack. Used by undo/redo only. The title follows the restored
    /// size (e.g. stepping back past a Resize).
    /// </summary>
    private void ApplyState(ImageState state)
    {
        CurrentImageBitmap = state.Image;
        ReplaceAnnotations(state.Texts);
        UpdateTitle();
    }

    /// <summary>
    /// The undo depth new records get (Preferences; default 10).
    /// </summary>
    private int _undoDepth = 10;

    /// <summary>
    /// Creates a history record that OWNS its image: a fresh undo stack and
    /// the decoded image as its working state. The image lives in the
    /// record; the document merely references the selected one.
    /// </summary>
    private GenerationRecordViewModel CreateRecord(GenerationRecord record)
    {
        var vm = new GenerationRecordViewModel(record);
        var image = ImageUtils.BytesToBitmap(record.ImageData)!;
        vm.Stack = new UndoHistory(_undoDepth);
        vm.Working = new ImageState(image, ImageState.EmptyTexts);
        History.Add(vm);
        return vm;
    }

    /// <summary>
    /// Makes the record the one being edited: the document's undo stack and
    /// working state become THE RECORD's (they are the same objects — no
    /// copying), the display shows the record's working image, and its
    /// annotation stack is restored.
    /// </summary>
    private void InstallRecordState(GenerationRecordViewModel record)
    {
        // An un-applied effect preview belongs to the OUTGOING image — its
        // snapshot must not survive the switch, or the next slider tick or
        // Apply would paste the old image into the new record.
        CancelEffectPreview();

        CurrentRecord = record;
        Undo = record.Stack;
        _workingState = record.Working;
        ApplyState(record.Working);
        NotifyUndoStateChanged();
    }

    /// <summary>Keeps the selected record's Working pointing at the document's
    /// working state (they are the same image; commits replace the object).</summary>
    private void SyncWorkingToRecord()
    {
        if (CurrentRecord is { } rec && !ReferenceEquals(rec.Working, _workingState))
            rec.Working = _workingState!;
    }

    /// <summary>
    /// Resets the document to a BLANK state (no records left): empty stack,
    /// no working image, no annotations.
    /// The stack is left empty — the first tool edit pushes the pre-edit state
    /// itself, which avoids duplicating the image (see UndoHistory).
    /// The text stack is cleared: history records hold flattened generations,
    /// so a replaced image has no surviving annotations.
    /// Call AFTER CurrentImageBitmap has been assigned the new image.
    /// </summary>
    private void ResetUndoState()
    {
        // Bitmap can be null on the "no records left" path — a stateless doc.
        _workingState = CurrentImageBitmap is null
            ? null
            : new ImageState(CurrentImageBitmap, ImageState.EmptyTexts);
        DiscardPendingShape();
        DiscardPendingLine();
        DiscardPendingPolyline();
        CancelEffectPreview();
        Undo = new UndoHistory(_undoDepth);
        Annotations.Clear();
        ClearAnnotationSelection();
        NotifyUndoStateChanged();
    }

    /// <summary>Public so tool strokes can refresh menu states after an abandon.</summary>
    public void NotifyUndoStateChanged()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        UndoStateChanged?.Invoke();
    }

    /// <summary>
    /// The single entry point before every tool stroke on this image.
    /// Commits any open text-edit gesture first, then destroys any redo tail
    /// (adopting the viewed state as the working state), then pushes a
    /// snapshot of the pre-edit state. One snapshot per edit, every code path.
    /// Returns the image the tool must paint onto: a clone of the pre-edit
    /// working image. The caller assigns the painted result back via
    /// <see cref="CommitPaintedImage"/>.
    /// </summary>
    public Bitmap PrepareToolEdit()
    {
        CancelEffectPreview();
        CloseTextGesture(commit: true);

        // Phase 1: if the user is viewing an old state, adopt it.
        var adopted = Undo.TrimToCurrent();
        if (adopted is not null)
        {
            _workingState!.Image.Dispose();
            _workingState = adopted;
            SyncWorkingToRecord();
        }

        // Phase 2: snapshot the pre-edit state (bitmap clone — the working
        // image is about to be painted over and the snapshot must not share
        // pixels; annotations are value snapshots).
        Undo.Push(new ImageState(
            ImageUtils.CloneBitmap(_workingState!.Image),
            CaptureAnnotations()));

        NotifyUndoStateChanged();
        return ImageUtils.CloneBitmap(_workingState.Image);
    }

    /// <summary>
    /// Updates the live display during a stroke WITHOUT touching undo, dirty
    /// or title state. The stroke owns the bitmap (it commits it later via
    /// <see cref="CommitPaintedImage"/>, or abandons it on cancellation).
    /// </summary>
    public void SetDisplayImage(Bitmap preview)
    {
        CurrentImageBitmap = preview;
    }

    // ------------------------------------------------- live effect preview

    // Slider-driven whole-image effects (brightness/contrast, saturation)
    // preview continuously: this snapshot of the working image is what the
    // preview re-renders from. Apply commits it; anything else cancels.
    private Bitmap? _effectPreviewBase;
    private Func<Bitmap, Bitmap>? _effectPreviewOp;

    /// <summary>A slider effect preview is showing (not yet committed).</summary>
    public bool HasEffectPreview => _effectPreviewBase is not null;

    /// <summary>
    /// Shows/updates the live preview of a whole-image effect. The first
    /// call snapshots the working image; later calls re-render from it.
    /// </summary>
    public void SetEffectPreviewOp(Func<Bitmap, Bitmap> op)
    {
        if (_workingState?.Image is not { } img)
            return;
        if (_effectPreviewBase is null)
            _effectPreviewBase = ImageUtils.CloneBitmap(img);
        _effectPreviewOp = op;
        try
        {
            SetDisplayImage(op(_effectPreviewBase));
        }
        catch
        {
            // Bad op (e.g. mid-drag nonsense value): keep the last preview.
        }
    }

    /// <summary>
    /// Commits the previewed effect: the last preview becomes the working
    /// image through the normal undo plumbing. No-op without a preview.
    /// </summary>
    public void CommitEffectPreview(Func<Bitmap, Bitmap>? op = null)
    {
        if (_effectPreviewBase is null)
            return;
        if (op is not null)
            _effectPreviewOp = op;
        var result = _effectPreviewOp!(_effectPreviewBase);
        _effectPreviewOp = null;
        var snap = _effectPreviewBase;
        _effectPreviewBase = null;
        CommitPaintedImage(result);
        snap.Dispose();
    }

    /// <summary>
    /// Discards the preview (without committing) and restores the working
    /// image to the display.
    /// </summary>
    public void CancelEffectPreview()
    {
        if (_effectPreviewBase is null)
            return;
        var snap = _effectPreviewBase;
        _effectPreviewBase = null;
        _effectPreviewOp = null;
        RestoreWorkingImageDisplay();
        snap.Dispose();
    }

    /// <summary>
    /// Re-displays the untouched working image after a cancelled stroke. Must
    /// be called before the stroke disposes its preview canvases — the last
    /// preview is usually still the displayed bitmap.
    /// </summary>
    public void RestoreWorkingImageDisplay()
    {
        CurrentImageBitmap = _workingState!.Image;
    }

    /// <summary>
    /// Completes a tool edit: the painted bitmap becomes the working image
    /// and is displayed. Called when a stroke ends (mouse release).
    /// </summary>
    public void CommitPaintedImage(Bitmap painted)
    {
        _workingState!.Image.Dispose();
        _workingState = new ImageState(painted, CaptureAnnotations());
        CurrentImageBitmap = painted;
        IsDirty = true;

        // The image lives in the history record: update its stored bytes,
        // dimensions and thumbnail (flattened — text is composited for the
        // history display; the live text stack stays on the canvas).
        if (CurrentRecord is { } rec)
        {
            var flat = ImageUtils.CompositeAnnotations(painted, Annotations);
            var png = ImageUtils.BitmapToPngBytes(flat);
            flat.Dispose();
            if (png is not null)
                rec.UpdateImage(png, painted.PixelSize.Width, painted.PixelSize.Height);
        }
        SyncWorkingToRecord();
        UpdateTitle();
        NotifyUndoStateChanged();
    }

    /// <summary>
    /// The current view flattened to PNG bytes: working pixels plus the text
    /// stack composited at image resolution. Every raster consumer of the
    /// live image (save, copy, image→prompt) goes through here.
    /// </summary>
    public byte[]? CurrentImagePngBytes() =>
        _workingState?.Image is not { } bmp
            ? null
            // A pending (unbaked) shape or line lives only on the display
            // preview — export what the user sees.
            : ImageUtils.BitmapToPngBytes(HasPendingShape || HasPendingLine || HasPendingPolyline
                ? CurrentImageBitmap!
                : ImageUtils.CompositeAnnotations(bmp, Annotations));

    /// <summary>
    /// The working pixels WITHOUT the text stack — the "underlying image".
    /// SVG conversion uses this: the LLM vectorises the picture, and the
    /// text layer is baked in afterwards as crisp vector paths.
    /// </summary>
    public byte[]? CurrentBaseImagePngBytes() =>
        _workingState?.Image is not { } bmp
            ? null
            : ImageUtils.BitmapToPngBytes(bmp);

    #endregion

    #region Floating text annotations

    /// <summary>The floating text stack, rendered as a vector overlay.</summary>
    public ObservableCollection<TextAnnotationViewModel> Annotations { get; } = new();

    /// <summary>The focused annotation (drives the toolbox text editor).</summary>
    public TextAnnotationViewModel? SelectedAnnotation { get; private set; }

    /// <summary>Raised when the focused annotation changes (toolbox editor follows).</summary>
    public event Action<TextAnnotationViewModel?>? SelectedAnnotationChanged;

    /// <summary>Gesture/undo plumbing: an open gesture holds a pre-session snapshot.</summary>
    private bool _textGestureOpen;

    /// <summary>Whether any annotation change happened during the open gesture.</summary>
    private bool _textGestureDirty;

    /// <summary>
    /// Opens a text-edit undo gesture: snapshots the current state once, and
    /// coalesces all annotation changes until the gesture closes. Idempotent.
    /// </summary>
    public void OpenTextGesture()
    {
        if (_textGestureOpen || _workingState is null)
            return;
        Undo.Push(new ImageState(
            ImageUtils.CloneBitmap(_workingState.Image), CaptureAnnotations()));
        _textGestureOpen = true;
        _textGestureDirty = false;
        NotifyUndoStateChanged();
    }

    /// <summary>
    /// Closes the open gesture. A gesture with no changes is discarded (so
    /// merely selecting an annotation never eats an undo slot); one with
    /// changes commits as an undo point.
    /// </summary>
    public void CloseTextGesture(bool commit)
    {
        if (!_textGestureOpen)
            return;
        _textGestureOpen = false;
        if (!commit || !_textGestureDirty)
            Undo.DiscardLast();
        _textGestureDirty = false;
        NotifyUndoStateChanged();
    }

    /// <summary>Undo/redo restore states wholesale — drop any open gesture.</summary>
    /// <summary>Marks the open gesture as changed (so it won't be discarded).</summary>
    public void MarkTextGestureDirty() => _textGestureDirty = true;

    /// <summary>Value copies of the whole text stack, for undo snapshots.</summary>
    private IReadOnlyList<TextAnnotationViewModel.Snapshot> CaptureAnnotations() =>
        Annotations.Select(a => a.Capture()).ToArray();

    /// <summary>Replaces the live text stack from a snapshot (undo/redo).</summary>
    private void ReplaceAnnotations(IReadOnlyList<TextAnnotationViewModel.Snapshot> snapshots)
    {
        ClearAnnotationSelection();
        Annotations.Clear();
        foreach (var s in snapshots)
        {
            var a = new TextAnnotationViewModel();
            a.RestoreFrom(s);
            a.PropertyChanged += OnAnnotationPropertyChanged;
            Annotations.Add(a);
        }
        NotifyOverlayChanged();
    }

    /// <summary>
    /// Property changes on an annotation coalesce into the open gesture (or
    /// open one lazily — note: opened AFTER the first change applies, so the
    /// first undo of a keyboard-edit session restores to just-after the first
    /// keystroke).
    /// </summary>
    private void OnAnnotationPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // Font-size and text changes rescale the box width along with the
        // height (the text gets wider as it gets bigger) — and are clamped
        // so the text cannot extend past the right or bottom edge of the
        // image.
        if (sender is TextAnnotationViewModel sized &&
            (e.PropertyName == nameof(TextAnnotationViewModel.FontSizePx) ||
             e.PropertyName == nameof(TextAnnotationViewModel.Text)))
        {
            if (_workingState?.Image is { } bmp && !string.IsNullOrEmpty(sized.Text))
            {
                var availableW = Math.Max(16, bmp.PixelSize.Width - sized.X);
                var availableH = Math.Max(16, bmp.PixelSize.Height - sized.Y);
                var width = sized.BuildFormattedText(1.0).Width;
                var height = sized.GetPixelHeight(1.0);

                // Width and height both scale linearly with font size: take
                // the tighter of the two constraints and shrink until it fits.
                var limit = Math.Min(availableW / Math.Max(1, width),
                                     availableH / Math.Max(1, height));
                if (limit < 1)
                    sized.FontSizePx = Math.Max(8, sized.FontSizePx * limit);
            }
            sized.UpdateAutoSize();
        }

        if (e.PropertyName is nameof(TextAnnotationViewModel.Text)
            or nameof(TextAnnotationViewModel.FontFamily)
            or nameof(TextAnnotationViewModel.FontSizePx)
            or nameof(TextAnnotationViewModel.FillColor)
            or nameof(TextAnnotationViewModel.OutlineColor)
            or nameof(TextAnnotationViewModel.OutlineScale)
            or nameof(TextAnnotationViewModel.X)
            or nameof(TextAnnotationViewModel.Y)
            or nameof(TextAnnotationViewModel.WidthPx))
        {
            OpenTextGesture();
            MarkTextGestureDirty();
        }
    }

    /// <summary>
    /// Makes the given annotation the focused one (deselecting others) and
    /// manages the edit gesture around it. Null clears the selection.
    /// </summary>
    public void SelectAnnotation(TextAnnotationViewModel? annotation)
    {
        if (ReferenceEquals(SelectedAnnotation, annotation))
        {
            if (annotation is not null)
                SelectedAnnotationChanged?.Invoke(annotation);
            return;
        }

        CloseTextGesture(commit: true);

        SelectedAnnotation = annotation;
        foreach (var a in Annotations)
            a.IsSelected = ReferenceEquals(a, annotation);

        if (annotation is not null)
            OpenTextGesture(); // pre-session snapshot; discarded if nothing changes

        SelectedAnnotationChanged?.Invoke(annotation);
    }

    /// <summary>Clears the selection (clicking empty canvas with the arrow).</summary>
    public void ClearAnnotationSelection() => SelectAnnotation(null);

    /// <summary>
    /// Creates an annotation from the text tool's current options at the
    /// given image position, focuses it, and returns it (the view starts
    /// in-place editing). Pushes a pre-create undo state.
    /// </summary>
    public TextAnnotationViewModel AddTextAnnotation(
        Point at, string fontFamily, double fontSizePx,
        Color fill, Color outline, double outlineWidth)
    {
        CloseTextGesture(commit: true);
        OpenTextGesture(); // pre-create state

        var a = new TextAnnotationViewModel
        {
            Text = string.Empty,
            FontFamily = fontFamily,
            FontSizePx = fontSizePx,
            FillColor = fill,
            OutlineColor = outline,
            OutlineScale = outlineWidth,
            // Near-zero width; UpdateAutoSize grows it to the text as typed.
            WidthPx = 6,
            X = at.X,
            Y = at.Y,
            IsSelected = true
        };
        a.PropertyChanged += OnAnnotationPropertyChanged;

        SelectedAnnotation = null;
        foreach (var other in Annotations)
            other.IsSelected = false;
        Annotations.Add(a);
        SelectedAnnotation = a;
        MarkTextGestureDirty(); // the new annotation itself is the change
        SelectedAnnotationChanged?.Invoke(a);
        NotifyOverlayChanged();
        return a;
    }

    /// <summary>
    /// Deletes the focused annotation. The current (pre-delete) state —
    /// including any typing since selection — is committed first, so undo
    /// restores the text box.
    /// </summary>
    public void DeleteSelectedAnnotation()
    {
        if (SelectedAnnotation is not { } target)
            return;
        RemoveAnnotation(target);
    }

    /// <summary>
    /// Removes an annotation with an undo push (pre-delete state committed
    /// first). Also used to clean up empty text boxes on edit commit.
    /// </summary>
    public void RemoveAnnotation(TextAnnotationViewModel target)
    {
        CloseTextGesture(commit: true);
        OpenTextGesture();

        target.PropertyChanged -= OnAnnotationPropertyChanged;
        Annotations.Remove(target);
        MarkTextGestureDirty();
        if (ReferenceEquals(SelectedAnnotation, target))
        {
            SelectedAnnotation = null;
            SelectedAnnotationChanged?.Invoke(null);
        }
        CloseTextGesture(commit: true);
        NotifyOverlayChanged();
    }

    /// <summary>
    /// Shifts the text stack after a crop by (−x, −y) and removes annotations
    /// that ended up outside the cropped image (their measured pixel bounds
    /// are used for the bottom/right checks).
    /// </summary>
    public void ApplyCropToAnnotations(int cropX, int cropY, int newWidth, int newHeight)
    {
        if (Annotations.Count == 0)
            return;

        CloseTextGesture(commit: true);
        OpenTextGesture();

        var removed = new List<TextAnnotationViewModel>();
        foreach (var a in Annotations)
        {
            a.X -= cropX;
            a.Y -= cropY;

            var pixelHeight = a.GetPixelHeight(1.0);
            var outside =
                a.X >= newWidth || a.Y >= newHeight ||
                a.X + a.WidthPx <= 0 || a.Y + pixelHeight <= 0;
            if (outside)
                removed.Add(a);
        }

        foreach (var a in removed)
        {
            a.PropertyChanged -= OnAnnotationPropertyChanged;
            Annotations.Remove(a);
            if (ReferenceEquals(SelectedAnnotation, a))
                SelectedAnnotation = null;
        }

        if (removed.Count > 0 && SelectedAnnotation is null)
            SelectedAnnotationChanged?.Invoke(null);

        MarkTextGestureDirty();
        CloseTextGesture(commit: true);
        NotifyOverlayChanged();
    }

    /// <summary>Raised whenever the annotation set changes (overlay rebuilds children).</summary>
    public event Action? OverlayChanged;

    private void NotifyOverlayChanged() => OverlayChanged?.Invoke();

    #endregion

    #region Pending shape (rectangle/oval handover)

    private Tools.PendingShape? _pendingShape;

    /// <summary>A drawn shape awaits baking (dashed rect + shape on display).</summary>
    public bool HasPendingShape => _pendingShape is not null;

    /// <summary>The pending shape's bounds, in image pixels.</summary>
    public Rect PendingShapeBounds => _pendingShape?.Bounds ?? default;

    /// <summary>The pending stamp's rotation, in degrees.</summary>
    public double PendingShapeRotation => _pendingShape?.RotationAngle ?? 0;

    /// <summary>Whether the pending shape offers a rotate handle (stamps).</summary>
    public bool PendingShapeCanRotate => _pendingShape is { Kind: Tools.ShapeKind.Stamp };

    /// <summary>Rotates the pending stamp (degrees).</summary>
    public void RotatePendingShape(double angleDegrees) => _pendingShape?.SetRotation(angleDegrees);

    /// <summary>Raised when the pending shape is created, moved or baked.</summary>
    public event Action? PendingShapeChanged;

    /// <summary>
    /// Takes ownership of the pre-edit image from a finished stroke and shows
    /// the shape as pending (draggable / resizable, not yet baked). Style
    /// (fill/border/border-scale/invert) can be tweaked live afterwards.
    /// </summary>
    public void BeginPendingShape(Tools.ShapeKind kind, Rect bounds,
        Avalonia.Media.Color fill, Avalonia.Media.Color border, double borderScale,
        bool invert, double cornerRadius, Bitmap baseImage)
    {
        _pendingShape?.Dispose();
        _pendingShape = new Tools.PendingShape(this, baseImage, kind, bounds, fill, border, borderScale, invert, cornerRadius);
        _pendingShape.RenderPreview();
        PendingShapeChanged?.Invoke();
    }

    /// <summary>The view calls this once the pending shape's view is arranged,
    /// so hairlines render at true display thickness.</summary>
    public void SetPendingShapeDisplayScale(double scale) => _pendingShape?.SetDisplayScale(scale);

    /// <summary>Live style changes from the toolbox sliders (RGBA, border
    /// scale, invert) apply to the pending shape immediately.</summary>
    public void UpdatePendingShapeStyle(
        Avalonia.Media.Color fill, Avalonia.Media.Color border, double borderScale, bool invert,
        double cornerRadius) =>
        _pendingShape?.SetStyle(fill, border, borderScale, invert, cornerRadius);

    /// <summary>Moves/resizes the pending shape (image-pixel bounds).</summary>
    public void MovePendingShape(Rect newBounds)
    {
        if (_pendingShape is null)
            return;
        _pendingShape.RenderPreviewAt(newBounds);
        PendingShapeChanged?.Invoke();
    }

    /// <summary>Bakes the pending shape into the image (click elsewhere).</summary>
    public void CommitPendingShape()
    {
        if (_pendingShape is null)
            return;
        var shape = _pendingShape;
        _pendingShape = null;
        shape.Bake();
        PendingShapeChanged?.Invoke();
    }

    /// <summary>
    /// Abandons the pending shape without baking (undo/redo/new image) —
    /// restores the untouched working image.
    /// </summary>
    public void DiscardPendingShape()
    {
        if (_pendingShape is null)
            return;
        var shape = _pendingShape;
        _pendingShape = null;
        shape.Dispose();
        PendingShapeChanged?.Invoke();
    }

    // ---------------------------------------------------- pending line/arrow

    private Tools.PendingLine? _pendingLine;

    /// <summary>A drawn line/arrow awaits baking (dotted overlay + end handles).</summary>
    public bool HasPendingLine => _pendingLine is not null;

    /// <summary>The pending line's start point, in image pixels.</summary>
    public Point PendingLineStart => _pendingLine?.Start ?? default;

    /// <summary>The pending line's end point, in image pixels.</summary>
    public Point PendingLineEnd => _pendingLine?.End ?? default;

    /// <summary>
    /// Takes ownership of the pre-edit image from a finished line/arrow
    /// stroke and shows it as pending (endpoints draggable, colour/width
    /// restyled live) until the user bakes it.
    /// </summary>
    public void BeginPendingLine(bool isArrow, Point start, Point end,
        Avalonia.Media.Color color, double width,
        double headLength, double headAngleDeg, bool headFilled,
        bool headBothEnds, Bitmap baseImage)
    {
        _pendingLine?.Dispose();
        _pendingLine = new Tools.PendingLine(this, baseImage, isArrow,
            start, end, color, width, headLength, headAngleDeg, headFilled, headBothEnds);
        _pendingLine.RenderPreview();
    }

    /// <summary>Live style changes from the toolbox (RGBA, size, arrow head).</summary>
    public void UpdatePendingLineStyle(Avalonia.Media.Color color, double width,
        double headLength, double headAngleDeg, bool headFilled, bool headBothEnds) =>
        _pendingLine?.SetStyle(color, width, headLength, headAngleDeg, headFilled, headBothEnds);

    /// <summary>Called once the view is arranged so hairlines render at display thickness.</summary>
    public void SetPendingLineDisplayScale(double scale) => _pendingLine?.SetDisplayScale(scale);

    /// <summary>Moves the pending line's endpoints (image pixels).</summary>
    public void MovePendingLinePoints(Point? start, Point? end) => _pendingLine?.MovePoints(start, end);

    /// <summary>Bakes the pending line into the image (click elsewhere / tool switch).</summary>
    public void CommitPendingLine()
    {
        if (_pendingLine is null)
            return;
        var line = _pendingLine;
        _pendingLine = null;
        line.Bake();
    }

    /// <summary>Abandons the pending line without baking (undo/redo/new image).</summary>
    public void DiscardPendingLine()
    {
        if (_pendingLine is null)
            return;
        var line = _pendingLine;
        _pendingLine = null;
        line.Dispose();
    }

    // ------------------------------------------------- pending polyline

    private Tools.PendingPolyline? _pendingPolyline;

    /// <summary>A polyline/polygon awaits baking (handles at each vertex).</summary>
    public bool HasPendingPolyline => _pendingPolyline is not null;

    /// <summary>The pending polyline's vertices, in image pixels.</summary>
    public IReadOnlyList<Point> PendingPolylinePoints =>
        _pendingPolyline?.Points ?? Array.Empty<Point>();

    /// <summary>Begins a polyline at the first vertex (takes the pre-edit image).</summary>
    public void BeginPendingPolyline(Point first, Avalonia.Media.Color color,
        double width, bool closePolygon, Bitmap baseImage)
    {
        _pendingPolyline?.Dispose();
        _pendingPolyline = new Tools.PendingPolyline(this, baseImage, first, color, width, closePolygon);
        _pendingPolyline.RenderPreview();
    }

    /// <summary>Live restyle of the pending polyline (colour/width sliders).</summary>
    public void UpdatePendingPolylineStyle(Avalonia.Media.Color color, double width) =>
        _pendingPolyline?.SetStyle(color, width);

    /// <summary>Appends a vertex to the pending polyline.</summary>
    public void AddPendingPolylinePoint(Point p) => _pendingPolyline?.AddPoint(p);

    /// <summary>Moves a pending polyline vertex.</summary>
    public void MovePendingPolylinePoint(int index, Point p) => _pendingPolyline?.MovePoint(index, p);

    /// <summary>Called once the view is arranged so hairlines render at display thickness.</summary>
    public void SetPendingPolylineDisplayScale(double scale) => _pendingPolyline?.SetDisplayScale(scale);

    /// <summary>Bakes the polyline into the image.</summary>
    public void CommitPendingPolyline()
    {
        if (_pendingPolyline is null)
            return;
        var poly = _pendingPolyline;
        _pendingPolyline = null;
        poly.Bake();
    }

    /// <summary>Abandons the pending polyline without baking.</summary>
    public void DiscardPendingPolyline()
    {
        if (_pendingPolyline is null)
            return;
        var poly = _pendingPolyline;
        _pendingPolyline = null;
        poly.Dispose();
    }

    #endregion

    /// <summary>
    /// Builds a deterministic lookup key for the cost-history dictionary from a
    /// model ID and its parameters. E.g.:
    ///   "black-forest-labs/flux-3-image-klein|aspect_ratio=1:1|output_format=png"
    /// </summary>
    public static string MakeCostKey(string model, IReadOnlyDictionary<string, string?>? parameters)
    {
        if (parameters is null || parameters.Count == 0)
            return model;

        var sorted = parameters
            .Where(p => p.Value is not null)
            .OrderBy(p => p.Key)
            .Select(p => $"{p.Key}={p.Value}");

        return model + "|" + string.Join("|", sorted);
    }

    /// <summary>Tooltip for the Prompt→Image button.</summary>
    public string GenerateButtonTooltip
    {
        get
        {
            var model = GetGenerationModel();
            var key = MakeCostKey(model, GetParameterValues());
            return FormatCostTooltip(key, "Generate image");
        }
    }

    /// <summary>Tooltip for the Image→Prompt button.</summary>
    public string ImageToPromptButtonTooltip
    {
        get
        {
            var model = GetVisionModel();
            return FormatCostTooltip(model, "Analyse image and build prompt");
        }
    }

    private string FormatCostTooltip(string key, string action)
    {
        if (_preferences.ModelCostAverages.TryGetValue(key, out var avg) && avg > 0)
            return $"{action} (~${avg:F4})";
        return $"{action} (cost unknown)";
    }

    private void RefreshTooltips()
    {
        OnPropertyChanged(nameof(GenerateButtonTooltip));
        OnPropertyChanged(nameof(ImageToPromptButtonTooltip));
    }

    /// <summary>
    /// Updates the running-average cost for a model/parameter combination and
    /// persists it so the tooltip estimate survives restarts.
    /// </summary>
    private void UpdateCostAverage(string key, double newCost)
    {
        if (_preferences.ModelCostAverages.TryGetValue(key, out var prev))
            _preferences.ModelCostAverages[key] = (prev + newCost) / 2.0;
        else
            _preferences.ModelCostAverages[key] = newCost;

        _preferencesService.Save(_preferences);
        RefreshTooltips();
    }

    /// <summary>
    /// Recomputes the inherited Document.Title shown in the MDI titlebar.
    /// Format: first 20 characters of prompt + "…" + (W×H). The size is
    /// taken from the DISPLAYED bitmap — not the record's stored dimensions —
    /// so undoing through the history (e.g. past a resize) keeps the title
    /// in step with what's on the canvas.
    /// An image with no prompt (or no record) still shows "(no prompt)".
    /// </summary>
    private void UpdateTitle()
    {
        var prompt = CurrentRecord?.Record?.Prompt;
        if (string.IsNullOrEmpty(prompt))
        {
            Title = "(no prompt)";
            return;
        }
        var promptPart = prompt.Length > 20 ? prompt[..20] + "…" : prompt;
        Title = CurrentImageBitmap is { } bmp
            ? $"{promptPart} ({bmp.PixelSize.Width}×{bmp.PixelSize.Height})"
            : promptPart;
    }

    public ImageDocumentViewModel(
        IPreferencesService preferencesService,
        AppPreferences preferences,
        ProviderFactory providerFactory,
        IImageIOService imageIOService)
    {
        _preferencesService = preferencesService;
        _preferences = preferences;
        _providerFactory = providerFactory;
        _imageIOService = imageIOService;

        // Refresh button tooltips whenever the window's parameters change.
        ModelParameters.CollectionChanged += (_, _) => RefreshTooltips();
    }

    partial void OnCurrentImageBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasCurrentImage));
    }

    partial void OnIsDirtyChanged(bool value)
    {
        UpdateTitle();
    }

    partial void OnCurrentRecordChanged(GenerationRecordViewModel? value)
    {
        UpdateTitle();
    }

    partial void OnGenerationModelChanged(string value)
    {
        RefreshTooltips();
    }

    /// <summary>
    /// Loads an image (from File > Load) into this document as the first
    /// history record, marked as already saved. The sidecar's model becomes
    /// THIS window's generation model — loading an image made with a
    /// different model gives you a window configured for that model, so
    /// further generations continue where the original left off. The saved
    /// parameters are restored once the model's schema is in place (fetched
    /// from the API when it isn't the configured model).
    /// </summary>
    public void LoadFromImage(byte[] imageData, string? prompt,
        string? model = null, Dictionary<string, string?>? parameters = null, double? cost = null)
    {
        var record = new GenerationRecord
        {
            ImageData = imageData,
            Prompt = prompt ?? string.Empty,
            IsSaved = true,
            Model = model ?? string.Empty,
            Cost = cost,
            Parameters = parameters ?? new Dictionary<string, string?>()
        };

        var recordVm = CreateRecord(record);
        CurrentPrompt = prompt ?? string.Empty;
        InstallRecordState(recordVm);
        IsDirty = false;

        // Adopt the sidecar's model (if any) as this window's model, and
        // queue its saved parameters. The ModelParameters collection is
        // filled by AddDocument afterwards; when the sidecar's model differs
        // from the config model, the factory fetches that model's schema
        // from the API before the deferred values are applied.
        if (!string.IsNullOrEmpty(record.Model))
        {
            GenerationModel = record.Model;
            _pendingParameterRestore = record.Parameters;
        }

        UpdateTitle();
    }

    /// <summary>
    /// Parameter values waiting to be restored once this window's parameter
    /// descriptors are populated (see AddDocument in DockFactory).
    /// </summary>
    private Dictionary<string, string?>? _pendingParameterRestore;

    /// <summary>
    /// Called by the dock factory after the parameter descriptors have been
    /// added — applies any parameter values deferred from LoadFromImage.
    /// </summary>
    public void ApplyPendingParameterRestore()
    {
        if (_pendingParameterRestore is not null)
        {
            ApplyParameterValues(_pendingParameterRestore);
            _pendingParameterRestore = null;
        }
    }

    /// <summary>
    /// Sets this window's parameter values from a name→value map. Unknown
    /// names (the model's schema changed since the image was saved) are
    /// ignored; known names get their value restored.
    /// </summary>
    public void ApplyParameterValues(Dictionary<string, string?>? values)
    {
        if (values is null)
            return;

        foreach (var param in ModelParameters)
        {
            if (values.TryGetValue(param.Descriptor.Name, out var v))
                param.Value = v;
        }
    }

    /// <summary>
    /// The parameter values this window currently uses, keyed by name —
    /// saved into the .prompt metadata on save.
    /// </summary>
    public Dictionary<string, string?> GetParameterValues() =>
        ModelParameters.Where(p => p.Value is not null)
            .ToDictionary(p => p.Descriptor.Name, p => p.Value);

    [RelayCommand]
    private void RestoreRecord(GenerationRecordViewModel record)
    {
        CurrentPrompt = record.Record.Prompt;

        // Crystallise any pending edit into the OUTGOING image first — the
        // pending geometry belongs to the record being edited, not the one
        // we're switching to.
        CommitPendingShape();
        CommitPendingLine();
        CommitPendingPolyline();

        // The record owns its stack + working image; the document just
        // points at it. Edits continue exactly where that image left off.
        InstallRecordState(record);

        // History entries recorded what they were generated with; restoring
        // also restores those parameter values into the window.
        ApplyParameterValues(record.Record.Parameters);

        foreach (var item in History)
            item.IsSelected = item == record;
    }

    // ------------------------------------------------- cancellable API calls

    private CancellationTokenSource? _generationCts;
    private CancellationTokenSource? _visionCts;

    /// <summary>A Prompt→Image call is in flight (button shows Cancel).</summary>
    [ObservableProperty]
    private bool _isImageOpRunning;

    /// <summary>An Image→Prompt (vision) call is in flight (button shows Cancel).</summary>
    [ObservableProperty]
    private bool _isVisionOpRunning;

    public string GenerateImageButtonText =>
        IsImageOpRunning ? "Cancel" : "Prompt->Image";

    public string ImageToPromptButtonText =>
        IsVisionOpRunning ? "Cancel" : "Image->Prompt";

    partial void OnIsImageOpRunningChanged(bool value) =>
        OnPropertyChanged(nameof(GenerateImageButtonText));

    partial void OnIsVisionOpRunningChanged(bool value) =>
        OnPropertyChanged(nameof(ImageToPromptButtonText));

    /// <summary>
    /// The Prompt→Image button: starts the generation, or — while one is in
    /// flight — aborts the API connection (cancelling the HTTP request).
    /// </summary>
    [RelayCommand]
    private void PromptToImageButton()
    {
        if (IsImageOpRunning)
        {
            _generationCts?.Cancel();
            return;
        }
        _ = GenerateImageAsync();
    }

    /// <summary>The Image→Prompt button: same start-or-cancel pattern.</summary>
    [RelayCommand]
    private void ImageToPromptButton()
    {
        if (IsVisionOpRunning)
        {
            _visionCts?.Cancel();
            return;
        }
        _ = GeneratePromptFromImageAsync();
    }

    [RelayCommand]
    private async Task GenerateImageAsync()
    {
        if (IsGenerating || string.IsNullOrWhiteSpace(CurrentPrompt))
            return;

        IsGenerating = true;
        IsImageOpRunning = true;
        var cancellationSource = new CancellationTokenSource();
        _generationCts = cancellationSource;

        try
        {
            var provider = _providerFactory.CreateProvider(_preferences.SelectedProviderId, _preferences);
            var apiKey = _preferences.SelectedProviderId == "openrouter"
                ? _preferences.OpenRouterApiKey
                : _preferences.CustomProviderApiKey;

            // Merge this window's chosen model parameters into the request.
            // Null values (unset/"default") are omitted by the provider.
            var parameters = ModelParameters
                .Where(p => p.Value is not null)
                .ToDictionary(p => p.Descriptor.Name, p => Models.ModelParameters.ToRequestValue(p.Descriptor.Name, p.Value));

            var generationModel = GetGenerationModel();

            // Start the generation task with a cancellable token
            var generationTask = Task.Run(async () =>
            {
                return await provider.GenerateImageAsync(
                    CurrentPrompt, 0, 0,
                    generationModel, apiKey, cancellationSource.Token, parameters);
            });

            // Wait with timeout support
            var result = await AwaitWithTimeoutAsync(generationTask, cancellationSource);
            if (result is null)
                return; // cancelled or timed out — user chose to cancel

            var imageBytes = result.ImageData;

            // Record the actual output dimensions from the decoded bitmap.
            int outWidth = 0, outHeight = 0;
            using (var ms = new System.IO.MemoryStream(imageBytes))
            {
                using var bmp = new Bitmap(ms);
                outWidth = bmp.PixelSize.Width;
                outHeight = bmp.PixelSize.Height;
            }

            var record = new GenerationRecord
            {
                ImageData = imageBytes,
                Prompt = CurrentPrompt,
                Width = outWidth,
                Height = outHeight,
                IsSaved = false,
                // Remember the model, parameters and cost used, so saving can
                // write them into the .prompt metadata and restoring (via
                // history click or file load) can put them back.
                Model = generationModel,
                Cost = result.Cost,
                Parameters = ModelParameters
                    .Where(p => p.Value is not null)
                    .ToDictionary(p => p.Descriptor.Name, p => p.Value)
            };

            CostReported?.Invoke(result.Cost);

            // Record the generation cost into the running average so the
            // Prompt→Image tooltip can show an estimate next time.
            if (result.Cost.HasValue)
            {
                var costKey = MakeCostKey(generationModel, GetParameterValues());
                UpdateCostAverage(costKey, result.Cost.Value);
            }

            var recordVm = CreateRecord(record);
            CurrentPrompt = record.Prompt;
            InstallRecordState(recordVm);
            IsDirty = true;
            UpdateTitle();

            foreach (var item in History)
                item.IsSelected = item == recordVm;
        }
        catch (TaskCanceledException)
        {
            // Generation was cancelled — by the user via the timeout dialog,
            // or by the Cancel button aborting the API call.
            System.Diagnostics.Debug.WriteLine("[GenerateImageAsync] Cancelled by user");
        }
        catch (Exception ex)
        {
            var errMsg = ex is ApiException apiEx ? apiEx.ToDisplayString() : $"Generation failed: {ex.Message}";
            System.Diagnostics.Debug.WriteLine($"[GenerateImageAsync] {errMsg}");
            await ShowErrorAsync(errMsg);
        }
        finally
        {
            IsGenerating = false;
            IsImageOpRunning = false;
            _generationCts = null;
        }
    }

    /// <summary>
    /// Awaits the generation task, applying the configured timeout. Shows the
    /// timeout dialog when the timeout fires, allowing the user to keep waiting
    /// (reset the timer) or cancel the request. Returns the generation result
    /// or null if the user chose to cancel.
    /// </summary>
    private async Task<ImageGenerationResult?> AwaitWithTimeoutAsync(
        Task<ImageGenerationResult> generationTask, CancellationTokenSource cancellationSource)
    {
        var timeoutSeconds = _preferences.GenerationTimeoutSeconds;
        if (timeoutSeconds <= 0)
        {
            // No timeout — wait indefinitely
            return await generationTask;
        }

        var timeoutMs = timeoutSeconds * 1000;
        var pollInterval = 100;

        // Wrap the generation so we can poll its completion.  The worker
        // writes its final state into shared vars that the polling loop
        // reads — no synchronisation needed since we're cooperatively
        // scheduling on the same thread pool.
        var isDone = false;
        ImageGenerationResult? generationResult = null;
        Exception? generationError = null;

        var worker = Task.Run(async () =>
        {
            try
            {
                generationResult = await generationTask;
            }
            catch (TaskCanceledException)
            {
                // User cancelled — the flag stays false so the poll loop
                // exits via the null-return path below.
            }
            catch (Exception ex)
            {
                generationError = ex;
            }
            finally
            {
                isDone = true;
            }
        });

        var elapsedMs = 0;

        while (true)
        {
            await Task.Delay(pollInterval);

            if (isDone)
            {
                if (generationError is not null)
                    throw generationError;
                return generationResult;
            }

            elapsedMs += pollInterval;
            if (elapsedMs >= timeoutMs)
            {
                elapsedMs = 0;
                var keepWaiting = await ShowTimeoutDialogOnUiAsync();
                if (!keepWaiting)
                {
                    cancellationSource.Cancel();
                    await worker; // let the task settle before returning
                    return null;
                }
                // Keep waiting: timer resets, loop continues.
            }
        }
    }

    /// <summary>
    /// Shows the "Generation Timed Out" dialog.
    /// Returns true if the user chose "Keep Waiting", false for "Cancel Request".
    /// </summary>
    private async Task<bool> ShowTimeoutDialogOnUiAsync()
    {
        if (GetTopLevel() is Window mainWindow)
        {
            var dialog = new TimeoutDialog(
                "The generation is taking longer than expected.\n\n" +
                "Keep waiting or cancel the request?");
            return await dialog.ShowDialog<bool>(mainWindow);
        }

        // Fallback if we can't show the dialog: treat as keep waiting.
        return true;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SaveImageAsync()
    {
        if (CurrentRecord is null || CurrentImageBitmap is null)
            return;

        try
        {
            var topLevel = GetTopLevel();
            if (topLevel is null) return;

            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Image",
                DefaultExtension = "png",
                SuggestedFileName = _imageIOService.GenerateDefaultFileName(CurrentRecord.Record.Timestamp),
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("PNG Image") { Patterns = new[] { "*.png" } }
                }
            });

            if (file is null) return;

            var filePath = file.Path.LocalPath;
            // The current VIEW (edits + text stack flattened), not the
            // pristine record — Save writes what you see.
            await _imageIOService.SaveImageAsync(
                filePath, CurrentImagePngBytes() ?? CurrentRecord.Record.ImageData, CurrentPrompt,
                CurrentRecord.Record.Model,
                CurrentRecord.Record.Parameters.Count > 0 ? CurrentRecord.Record.Parameters : null,
                CurrentRecord.Record.Cost);

            CurrentRecord.Record.IsSaved = true;
            IsDirty = History.Any(r => !r.Record.IsSaved);
            UpdateTitle();
        }
        catch (Exception ex)
        {
            var errMsg = ex is ApiException apiEx ? apiEx.ToDisplayString() : $"Save failed: {ex.Message}";
            System.Diagnostics.Debug.WriteLine($"[SaveImageAsync] {errMsg}\n{ex.StackTrace}");
            await ShowErrorAsync(errMsg);
        }
    }

    #region History context-menu actions

    /// <summary>
    /// Saves one history record to a file, using the record's own timestamp
    /// to generate the default filename.
    /// </summary>
    public async Task SaveRecordAsync(GenerationRecordViewModel recordVm)
    {
        var topLevel = GetTopLevel();
        if (topLevel is null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Image",
            DefaultExtension = "png",
            SuggestedFileName = _imageIOService.GenerateDefaultFileName(recordVm.Record.Timestamp),
            FileTypeChoices = new[]
            {
                new FilePickerFileType("PNG Image") { Patterns = new[] { "*.png" } }
            }
        });

        if (file is null) return;

        var filePath = file.Path.LocalPath;
        await _imageIOService.SaveImageAsync(
            filePath, recordVm.Record.ImageData, recordVm.Record.Prompt,
            recordVm.Record.Model,
            recordVm.Record.Parameters.Count > 0 ? recordVm.Record.Parameters : null,
            recordVm.Record.Cost);

        recordVm.Record.IsSaved = true;
        IsDirty = History.Any(r => !r.Record.IsSaved);
        UpdateTitle();
    }

    /// <summary>
    /// Saves all history records to a chosen folder. Prompts the user for an
    /// output folder and an optional filename prefix. Each file is named
    /// "prefix-Generated-YYYYMMDD-HHmmss.png".
    /// </summary>
    public async Task SaveAllRecordsAsync()
    {
        var topLevel = GetTopLevel();
        if (topLevel is null || History.Count == 0) return;

        // Ask for the filename prefix
        var dialog = new Views.InputDialog(
            "Save All Images",
            "Enter a filename prefix:",
            "images");
        if (topLevel is Window window)
            await dialog.ShowDialog(window);
        else
            return;
        if (dialog.Result is null) return; // cancelled

        var prefix = string.IsNullOrWhiteSpace(dialog.Result) ? "images" : dialog.Result.Trim();

        // Ask for the output folder
        var folder = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select output folder for saved images",
            AllowMultiple = false,
        });

        if (folder.Count == 0) return;
        var folderPath = folder[0].Path.LocalPath;

        foreach (var recordVm in History)
        {
            var timestamp = recordVm.Record.Timestamp;
            var fileName = $"{prefix}-Generated-{timestamp:yyyyMMdd-HHmmss}.png";
            var filePath = System.IO.Path.Combine(folderPath, fileName);

            await _imageIOService.SaveImageAsync(
                filePath, recordVm.Record.ImageData, recordVm.Record.Prompt,
                recordVm.Record.Model,
                recordVm.Record.Parameters.Count > 0 ? recordVm.Record.Parameters : null,
                recordVm.Record.Cost);

            recordVm.Record.IsSaved = true;
        }

        IsDirty = History.Any(r => !r.Record.IsSaved);
        UpdateTitle();
    }

    /// <summary>
    /// Removes a history record from the list (discards it permanently).
    /// </summary>
    public void RemoveRecord(GenerationRecordViewModel recordVm)
    {
        // Free the record's owned undo bitmaps and working image.
        recordVm.Stack.Reset();
        recordVm.Working.Image.Dispose();
        History.Remove(recordVm);
        if (History.Count > 0)
        {
            // If the removed record was the current one, restore the last.
            if (CurrentRecord == recordVm)
            {
                var last = History[^1];
                RestoreRecord(last);
            }
        }
        else
        {
            CurrentRecord = null;
            CurrentPrompt = string.Empty;
            CurrentImageBitmap = null;
            ResetUndoState();
        }
    }

    /// <summary>
    /// Copies the generation prompt of a history record to the system clipboard.
    /// </summary>
    public async Task CopyPromptAsync(GenerationRecordViewModel recordVm)
    {
        var topLevel = GetTopLevel();
        if (topLevel is null) return;

        var clipboard = topLevel.Clipboard;
        if (clipboard is null) return;

        await clipboard.SetTextAsync(recordVm.Record.Prompt ?? string.Empty);
    }

    /// <summary>
    /// Copies the image of a history record to the system clipboard as a
    /// bitmap, via Avalonia's SetBitmapAsync clipboard extension. Windows and
    /// macOS support image clipboard natively; on Linux it depends on the
    /// clipboard backend.
    /// </summary>
    public async Task CopyImageAsync(GenerationRecordViewModel recordVm)
    {
        var topLevel = GetTopLevel();
        if (topLevel?.Clipboard is not { } clipboard) return;

        try
        {
            // A fresh Bitmap the clipboard can own — the platform clipboard
            // may hold a reference for delayed rendering after this method
            // returns, so it must NOT be disposed here.
            var bitmap = ImageUtils.BytesToBitmap(recordVm.Record.ImageData);

            await clipboard.SetBitmapAsync(bitmap);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[CopyImageAsync] Failed: {ex.Message}");
            await ShowErrorAsync($"Failed to copy image to clipboard: {ex.Message}");
        }
    }

    /// <summary>
    /// Copies the CURRENT view (edits + text stack flattened) to the system
    /// clipboard. Used by the canvas right-click Copy Image.
    /// </summary>
    public async Task CopyCurrentImageAsync()
    {
        var topLevel = GetTopLevel();
        if (topLevel?.Clipboard is not { } clipboard || CurrentImageBitmap is null) return;

        try
        {
            var bytes = CurrentImagePngBytes();
            if (bytes is null) return;
            var bitmap = ImageUtils.BytesToBitmap(bytes);
            if (bitmap is null) return;
            await clipboard.SetBitmapAsync(bitmap);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[CopyCurrentImageAsync] Failed: {ex.Message}");
            await ShowErrorAsync($"Failed to copy image to clipboard: {ex.Message}");
        }
    }

    #endregion

    [RelayCommand]
    private async Task EditModelParametersAsync()
    {
        var topLevel = GetTopLevel();
        if (topLevel is Window window)
        {
            var dialog = new ModelParametersDialog();
            dialog.Initialize(this);
            await dialog.ShowDialog<bool>(window);
        }
    }

    [RelayCommand]
    private async Task GeneratePromptAsync()
    {
        var topLevel = GetTopLevel();
        if (topLevel is Window window)
        {
            var dialog = new Views.PromptGeneratorDialog();
            if (_promptGenViewModel is not null)
            {
                dialog.Initialize(_promptGenViewModel);
            }
            else
            {
                _promptGenViewModel = new PromptGeneratorDialogViewModel(_preferences, _providerFactory);
                // Forward this window's prompt-building costs to the session total.
                _promptGenViewModel.CostReported += c => CostReported?.Invoke(c);
                dialog.Initialize(_promptGenViewModel);
            }
            var result = await dialog.ShowDialog<string?>(window);
            if (!string.IsNullOrEmpty(result))
            {
                CurrentPrompt = result;
            }
        }
    }

    /// <summary>Tooltip for the Image→SVG button.</summary>
    public string ImageToSvgButtonTooltip
    {
        get
        {
            var model = GetVisionModel();
            return FormatCostTooltip(model, "Convert image to SVG");
        }
    }

    /// <summary>
    /// Asks the vision model to describe the current image as an SVG document
    /// (image-to-SVG rides the same vision pipeline as image-to-prompt — an
    /// image-generation model cannot emit XML). The SVG source is shown in a
    /// dialog for saving; costs join the session total.
    /// </summary>
    [RelayCommand]
    private async Task ConvertImageToSvgAsync()
    {
        if (CurrentRecord is null || CurrentImageBitmap is null)
            return;

        IsGenerating = true;
        try
        {
            var provider = CreateProvider();
            var visionModel = GetVisionModel();

            var prompt =
                "Convert this image into a single self-contained SVG document. " +
                "Reply with ONLY the SVG XML — no prose, no markdown fences. " +
                "The SVG must have an explicit width/height/viewBox and use " +
                "shapes, paths and fills to reproduce the image's composition, " +
                "colours and shapes as faithfully as the format allows.";

            // The user's prompt box doubles as extra steering for conversions:
            // append it so near-misses can be corrected without re-generating.
            if (!string.IsNullOrWhiteSpace(CurrentPrompt))
            {
                prompt += "\n\nAdditional instructions from the user: " + CurrentPrompt.Trim();
            }

            var (reply, cost) = await provider.VisionChatCompletionWithCostAsync(
                prompt, CurrentBaseImagePngBytes() ?? CurrentRecord.Record.ImageData, visionModel, GetApiKey(), CancellationToken.None);

            CostReported?.Invoke(cost);

            var svg = SvgTextUtils.ExtractSvg(reply);
            if (string.IsNullOrWhiteSpace(svg))
            {
                await ShowErrorAsync("The model returned no SVG content.");
                return;
            }

            // Bake the text stack in as vector paths — the LLM only ever saw
            // the picture without text, so the layer is the sole text.
            svg = SvgTextUtils.AppendTextLayer(svg, Annotations);

            var topLevel = GetTopLevel();
            if (topLevel is Window window)
            {
                // Non-modal: the whoosher stops here (not when the window
                // closes) and the app stays interactive; each conversion
                // opens its own window.
                IsGenerating = false;
                var dialog = new SvgViewerDialog();
                dialog.Initialize(svg);
                dialog.Show(window);
            }
        }
        catch (Exception ex)
        {
            var errMsg = ex is ApiException apiEx ? apiEx.ToDisplayString() : $"SVG conversion failed: {ex.Message}";
            System.Diagnostics.Debug.WriteLine($"[ConvertImageToSvgAsync] {errMsg}");
            await ShowErrorAsync(errMsg);
        }
        finally
        {
            IsGenerating = false;
        }
    }

    [RelayCommand]
    private async Task GeneratePromptFromImageAsync()
    {
        if (CurrentRecord is null || CurrentImageBitmap is null)
            return;

        IsGenerating = true;
        IsVisionOpRunning = true;
        var visionCts = new CancellationTokenSource();
        _visionCts = visionCts;
        try
        {
            var provider = _providerFactory.CreateProvider(_preferences.SelectedProviderId, _preferences);
            var apiKey = _preferences.SelectedProviderId == "openrouter"
                ? _preferences.OpenRouterApiKey
                : _preferences.CustomProviderApiKey;
            var visionModel = GetVisionModel();

            var userPrompt = "Describe this image in vivid detail as a prompt for an image generation AI. Focus on: subject, setting, lighting, colours, composition, style, mood.";

            var (description, visionCost) = await provider.VisionChatCompletionWithCostAsync(
                userPrompt, CurrentImagePngBytes() ?? CurrentRecord.Record.ImageData, visionModel, apiKey, visionCts.Token);

            CurrentPrompt = description;
            CostReported?.Invoke(visionCost);

            // Record the vision-analysis cost for the Image→Prompt tooltip.
            if (visionCost.HasValue)
                UpdateCostAverage(visionModel, visionCost.Value);
        }
        catch (TaskCanceledException)
        {
            // Cancelled by the user via the Image→Prompt button.
            System.Diagnostics.Debug.WriteLine("[GeneratePromptFromImageAsync] Cancelled by user");
        }
        catch (Exception ex)
        {
            var errMsg = ex is ApiException apiEx ? apiEx.ToDisplayString() : $"Image analysis failed: {ex.Message}";
            System.Diagnostics.Debug.WriteLine($"[GeneratePromptFromImageAsync] {errMsg}");
            await ShowErrorAsync(errMsg);
        }
        finally
        {
            IsGenerating = false;
            IsVisionOpRunning = false;
            _visionCts = null;
        }
    }

    /// <summary>
    /// The model this window generates with: the per-window copy, falling back
    /// to the configured default when the window was created before the copy
    /// was introduced (or the copy was never set).
    /// </summary>
    private string GetGenerationModel()
    {
        if (!string.IsNullOrEmpty(GenerationModel))
            return GenerationModel;

        return _preferences.SelectedProviderId == "openrouter"
            ? _preferences.OpenRouterGenerationModel
            : _preferences.CustomGenerationModel;
    }

    /// <summary>
    /// Loads this model's parameters from the API and replaces this window's
    /// parameter collection: old descriptors are removed and the new model's
    /// descriptors added, all values unset. Used when the window overrides
    /// the generation model in the Model Parameters dialog.
    /// </summary>
    public async Task<bool> ReloadModelParametersAsync()
    {
        var model = GetGenerationModel();
        if (string.IsNullOrWhiteSpace(model))
            return false;

        var provider = _providerFactory.CreateProvider(_preferences.SelectedProviderId, _preferences);
        var apiKey = _preferences.OpenRouterApiKey;
        var descriptors = await provider.GetModelParameterDescriptorsAsync(model, apiKey, CancellationToken.None);

        var userFacing = descriptors.Where(Models.ModelParameters.IsUserFacing).ToList();

        ModelParameters.Clear();
        foreach (var d in userFacing)
            ModelParameters.Add(new ModelParameterValue(d));

        return true;
    }

    public string GetApiKey() =>
        _preferences.SelectedProviderId == "openrouter"
            ? _preferences.OpenRouterApiKey
            : _preferences.CustomProviderApiKey;

    /// <summary>
    /// Creates the provider this window generates with (OpenRouter).
    /// Exposed so the Model Parameters dialog can fetch a different model's
    /// parameters when the window overrides the generation model.
    /// </summary>
    public IImageGenerationProvider CreateProvider() =>
        _providerFactory.CreateProvider(_preferences.SelectedProviderId, _preferences);

    private string GetVisionModel()
    {
        return _preferences.SelectedProviderId == "openrouter"
            ? _preferences.OpenRouterVisionModel
            : _preferences.CustomVisionModel;
    }

    private async Task ShowErrorAsync(string message)
    {
        // Dispatch to UI thread if needed
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (desktop.MainWindow is not null)
            {
                var dialog = new ErrorDialog(message);
                await dialog.ShowDialog(desktop.MainWindow);
            }
        }
    }

    private TopLevel? GetTopLevel()
    {
        return Avalonia.Application.Current?.ApplicationLifetime
            is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow
            : null;
    }

    /// <summary>
    /// Called by DockFactory when the document is being removed.
    /// </summary>
    public void OnClosing()
    {
        // Future: any cleanup needed
    }
}

/// <summary>
/// Wrapper for a GenerationRecord displayed in the history panel. The
/// record OWNS the image: its live undo stack and working state live here,
/// so every image in the history carries its own editable context. The
/// document simply points at the selected record.
/// </summary>
public partial class GenerationRecordViewModel : ObservableObject
{
    public GenerationRecord Record { get; }

    /// <summary>This image's live undo stack (shared with the document while selected).</summary>
    public UndoHistory Stack { get; set; } = new(10);

    /// <summary>The current (most recently edited) state of this image.</summary>
    public ImageState Working { get; set; } =
        new(new Avalonia.Media.Imaging.RenderTargetBitmap(
            new Avalonia.PixelSize(1, 1), new Avalonia.Vector(96, 96)), ImageState.EmptyTexts);

    public Bitmap? Thumbnail { get; private set; }

    [ObservableProperty]
    private bool _isSelected;

    public GenerationRecordViewModel(GenerationRecord record)
    {
        Record = record;
        Thumbnail = ImageUtils.CreateThumbnail(record.ImageData, 160);
    }

    /// <summary>Refreshes the stored image + thumbnail after an edit (the
    /// history panel always shows the record's current state).</summary>
    public void UpdateImage(byte[] pngBytes, int width, int height)
    {
        Record.ImageData = pngBytes;
        Record.Width = width;
        Record.Height = height;
        Thumbnail?.Dispose();
        Thumbnail = ImageUtils.CreateThumbnail(pngBytes, 160);
        OnPropertyChanged(nameof(Thumbnail));
        OnPropertyChanged(nameof(TooltipText));
    }

    /// <summary>
    /// Tooltip for the history thumbnail: when it was made, what it cost,
    /// and which model generated it.
    /// </summary>
    public string TooltipText
    {
        get
        {
            var lines = new List<string>
            {
                Record.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"),
            };

            // Dimensions
            lines.Add($"{Record.Width}×{Record.Height}");

            if (Record.Cost is { } cost)
                lines.Add($"Cost: ${cost:0.0000}");

            if (!string.IsNullOrEmpty(Record.Model))
                lines.Add($"Model: {Record.Model}");

            var prompt = Record.Prompt;
            if (!string.IsNullOrEmpty(prompt))
                lines.Add("Prompt: " + (prompt.Length > 200 ? prompt[..200] + "…" : prompt));

            return string.Join("\n", lines);
        }
    }
}