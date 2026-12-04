using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Image_Generator.Utils;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.ViewModels;

/// <summary>The tools available in the toolbox pane.</summary>
public enum ToolboxTool
{
    /// <summary>No tool — clicks pass through to normal image interaction.</summary>
    Cursor,

    /// <summary>Paintbrush — stamps coloured circles onto the image.</summary>
    PaintBrush,

    /// <summary>Rectangle — drag to draw a filled/bordered rectangle.</summary>
    Rectangle,

    /// <summary>Oval — same as the rectangle but draws an oval.</summary>
    Oval,

    /// <summary>Crop — drag to select a region; release crops the image to it.</summary>
    Crop,

    /// <summary>Line — drag to draw a line segment.</summary>
    Line,

    /// <summary>Arrow — like line, with an arrowhead at the end.</summary>
    Arrow,

    /// <summary>Flood fill — click fills the connected region under the cursor.</summary>
    FloodFill,

    /// <summary>Eraser — drag to erase (clears pixels to transparent); with
    /// "by colour" on, a click clears the clicked colour region instead.</summary>
    Eraser,

    /// <summary>Stamp — click places a selected emoji/stamp image.</summary>
    Stamp,

    /// <summary>Blur — click applies a blur to the whole image.</summary>
    Blur,

    /// <summary>Sharpen — click sharpens the whole image.</summary>
    Sharpen,

    /// <summary>Brightness/contrast — sliders plus an Apply button.</summary>
    BrightnessContrast,

    /// <summary>Saturation — slider plus an Apply button.</summary>
    Saturation,

    /// <summary>Edge detect — click applies edge detection.</summary>
    EdgeDetect,

    /// <summary>Grayscale — Apply button (or Sepia via the panel radio).</summary>
    Grayscale,

    /// <summary>Quantize — click reduces the image to N colours.</summary>
    Quantize,

    /// <summary>Pixelate — click blocks the image into squares.</summary>
    Pixelate,

    /// <summary>Text — click to place a floating text box; type to edit it.</summary>
    Text
}

/// <summary>Which rectangle swatch (fill / border) the sliders edit.</summary>
public enum RectangleSwatch
{
    Fill,
    Border
}

/// <summary>
/// The right-hand toolbox pane: tool selection buttons in the top half and the
/// selected tool's options in the bottom half.
/// </summary>
public partial class ToolboxViewModel : ViewModelBase
{
    public ToolboxViewModel()
    {
        // The stamp search index loads at app start (falls back to a scan
        // + rebuild of stamps/index.txt when missing or stale).
        _stampIndex = LoadStampIndex();
    }

    [ObservableProperty]
    private ToolboxTool _selectedTool = ToolboxTool.Cursor;

    // ----------------------------------------------------------------- brush

    // Brush colour channels (0-255). Doubles so they bind directly to Slider.

    [ObservableProperty]
    private double _brushR = 0;

    [ObservableProperty]
    private double _brushG = 0;

    [ObservableProperty]
    private double _brushB = 0;

    /// <summary>Brush opacity (0-255).</summary>
    [ObservableProperty]
    private double _brushA = 255;

    /// <summary>Brush radius in image pixels — shared by the brush-family
    /// tools (stroke thickness / eraser dot = 2 × this) and the region
    /// effect tools (circle radius directly). The dotted cursor previews
    /// the 2 × footprint.</summary>
    [ObservableProperty]
    private double _brushSize = 8;

    /// <summary>Width the brush-family tools paint with (stroke thickness,
    /// eraser dot, line/arrow width): 2 × the shared radius.</summary>
    public double StrokeWidth => Math.Max(2, BrushSize * 2);

    /// <summary>The colour the brush sliders produce.</summary>
    public Color BrushColorValue => Color.FromArgb(
        (byte)BrushA, (byte)BrushR, (byte)BrushG, (byte)BrushB);

    public IBrush BrushColor => new SolidColorBrush(BrushColorValue);

    partial void OnBrushRChanged(double value)
    {
        var r = Math.Round(value);
        if (Math.Abs(value - r) > 0.001) { BrushR = r; return; }
        OnPropertyChanged(nameof(BrushColor));
    }
    partial void OnBrushGChanged(double value)
    {
        var r = Math.Round(value);
        if (Math.Abs(value - r) > 0.001) { BrushG = r; return; }
        OnPropertyChanged(nameof(BrushColor));
    }
    partial void OnBrushBChanged(double value)
    {
        var r = Math.Round(value);
        if (Math.Abs(value - r) > 0.001) { BrushB = r; return; }
        OnPropertyChanged(nameof(BrushColor));
    }
    partial void OnBrushAChanged(double value)
    {
        var r = Math.Round(value);
        if (Math.Abs(value - r) > 0.001) { BrushA = r; return; }
        OnPropertyChanged(nameof(BrushColor));
    }

    partial void OnBrushSizeChanged(double value) =>
        OnPropertyChanged(nameof(StrokeWidth));

    // -------------------------------------------------------------- rectangle

    [ObservableProperty]
    private Color _rectangleFillColor = Colors.White;

    [ObservableProperty]
    private Color _rectangleBorderColor = Colors.Black;

    /// <summary>Shape border thickness as a fraction of the shape's longest
    /// edge (0 = hairline-minimum, 1 = the whole edge) — shared by rect+oval.</summary>
    [ObservableProperty]
    private double _rectangleBorderScale = 0.02;

    /// <summary>Invert: the shape becomes a hole (a frame around the image).</summary>
    [ObservableProperty]
    private bool _rectangleInvert;

    /// <summary>Brush form of the fill colour — binding Background (an
    /// IBrush) directly to a Color struct fails silently, leaving the swatch
    /// transparent (and un-clickable, since empty borders are not
    /// hit-testable).</summary>
    public IBrush RectangleFillBrush => new SolidColorBrush(RectangleFillColor);

    public IBrush RectangleBorderBrush => new SolidColorBrush(RectangleBorderColor);

    partial void OnRectangleFillColorChanged(Color value) => OnPropertyChanged(nameof(RectangleFillBrush));

    partial void OnRectangleBorderColorChanged(Color value) => OnPropertyChanged(nameof(RectangleBorderBrush));

    /// <summary>Which swatch the shared sliders currently edit.</summary>
    [ObservableProperty]
    private RectangleSwatch _activeSwatch = RectangleSwatch.Fill;

    /// <summary>Border thickness in image pixels.</summary>
    [ObservableProperty]
    private double _rectangleBorderWidth = 4;

    // The shared slider values (edits the active swatch's colour).
    [ObservableProperty]
    private double _sliderR = 255;

    [ObservableProperty]
    private double _sliderG = 255;

    [ObservableProperty]
    private double _sliderB = 255;

    /// <summary>Opacity of the active swatch's colour (0-255).</summary>
    [ObservableProperty]
    private double _sliderA = 255;

    public bool IsFillSwatchActive => ActiveSwatch == RectangleSwatch.Fill;
    public bool IsBorderSwatchActive => ActiveSwatch == RectangleSwatch.Border;

    partial void OnActiveSwatchChanged(RectangleSwatch value)
    {
        OnPropertyChanged(nameof(IsFillSwatchActive));
        OnPropertyChanged(nameof(IsBorderSwatchActive));
    }

    partial void OnSliderRChanged(double value)
    {
        var r = Math.Round(value);
        if (Math.Abs(value - r) > 0.001) { SliderR = r; return; }
        ApplySliders();
    }
    partial void OnSliderGChanged(double value)
    {
        var r = Math.Round(value);
        if (Math.Abs(value - r) > 0.001) { SliderG = r; return; }
        ApplySliders();
    }
    partial void OnSliderBChanged(double value)
    {
        var r = Math.Round(value);
        if (Math.Abs(value - r) > 0.001) { SliderB = r; return; }
        ApplySliders();
    }
    partial void OnSliderAChanged(double value)
    {
        var r = Math.Round(value);
        if (Math.Abs(value - r) > 0.001) { SliderA = r; return; }
        ApplySliders();
    }

    /// <summary>Writes the slider values into the active swatch's colour.</summary>
    private void ApplySliders()
    {
        var c = Color.FromArgb(
            (byte)SliderA, (byte)SliderR, (byte)SliderG, (byte)SliderB);

        if (ActiveSwatch == RectangleSwatch.Fill)
            RectangleFillColor = c;
        else
            RectangleBorderColor = c;
    }

    /// <summary>
    /// Sets one swatch's colour from outside (colour picker): makes it
    /// active and writes through the shared sliders, so the swatch, sliders
    /// and (for text) the focused annotation all update in one place.
    /// </summary>
    public void SetSwatchColor(RectangleSwatch swatch, Color c, bool textTool)
    {
        if (textTool)
        {
            TextActiveSwatch = swatch == RectangleSwatch.Fill
                ? RectangleSwatch.Fill : RectangleSwatch.Border;
            TextSliderR = c.R;
            TextSliderG = c.G;
            TextSliderB = c.B;
            TextSliderA = c.A;
        }
        else
        {
            ActiveSwatch = swatch == RectangleSwatch.Fill
                ? RectangleSwatch.Fill : RectangleSwatch.Border;
            SliderR = c.R;
            SliderG = c.G;
            SliderB = c.B;
            SliderA = c.A;
        }
    }

    [RelayCommand]
    private void SelectFillSwatch() => LoadSwatch(RectangleSwatch.Fill);

    [RelayCommand]
    private void SelectBorderSwatch() => LoadSwatch(RectangleSwatch.Border);

    /// <summary>
    /// Makes the given swatch active and loads its colour into the sliders.
    /// </summary>
    private void LoadSwatch(RectangleSwatch swatch)
    {
        ActiveSwatch = swatch;

        var c = swatch == RectangleSwatch.Fill ? RectangleFillColor : RectangleBorderColor;
        SliderR = c.R;
        SliderG = c.G;
        SliderB = c.B;
        SliderA = c.A;
    }

    // ---------------------------------------------------- flood/wand/effects

    /// <summary>Tolerance for flood fill and the eraser's "by colour" mode
    /// (0 = exact pixel only).</summary>
    [ObservableProperty]
    private double _floodTolerance = 32;

    /// <summary>Eraser "by colour": a click clears the clicked colour's
    /// connected region (magic-wand erase) instead of the brush path.</summary>
    [ObservableProperty]
    private bool _eraserByColour;

    /// <summary>Blur strength (skia sigma). The slider max is set per-image
    /// (a tenth of the smaller side, min 1) via UpdateImageSize.</summary>
    [ObservableProperty]
    private double _blurRadius = 8;

    /// <summary>Blur slider maximum for the CURRENT image (a tenth of the
    /// smaller side, min 1); 64 before any image.</summary>
    [ObservableProperty]
    private double _maxBlurRadius = 64;

    /// <summary>Sharpen amount: 0 identity, 1 classic sharpen, higher over-sharpens.</summary>
    [ObservableProperty]
    private double _sharpenAmount = 1;

    /// <summary>Quantize: target colour count (2+).</summary>
    [ObservableProperty]
    private double _quantizeColours = 16;

    /// <summary>Pixelate: mosaic squares ACROSS and UP the image.</summary>
    [ObservableProperty]
    private double _pixelateBlockSize = 16;

    /// <summary>Pixelate slider maximum for the CURRENT image (its width); 64 before any image.</summary>
    [ObservableProperty]
    private double _maxPixelateBlocks = 64;

    // ------------------------------------------------- adjustable effects

    /// <summary>Brightness offset (-100..100) — applied via the Apply button.</summary>
    [ObservableProperty]
    private double _brightness;

    /// <summary>Contrast (-100..100) — applied via the Apply button.</summary>
    [ObservableProperty]
    private double _contrast;

    /// <summary>Saturation (-100 = grey .. +100 = double) — Apply button.</summary>
    [ObservableProperty]
    private double _saturation;

    /// <summary>The Greyscale panel's effect radio: true = Sepia, false = Greyscale.</summary>
    [ObservableProperty]
    private bool _sepiaMode;

    partial void OnSepiaModeChanged(bool value) => ScheduleColorPreview();

    private void ScheduleColorPreview() =>
        ScheduleEffectPreview(b => SepiaMode ? PixelOps.ApplySepia(b) : PixelOps.ApplyGrayscale(b));

    private void ScheduleQuantizePreview() =>
        ScheduleEffectPreview(b => PixelOps.ApplyQuantize(b, (int)QuantizeColours));

    private void SchedulePixelatePreview() =>
        ScheduleEffectPreview(b => PixelOps.ApplyPixelate(b, (int)PixelateBlockSize));

    /// <summary>Edge detect: gradient sensitivity (0.1 = only strong edges, 10 = everything).</summary>
    [ObservableProperty]
    private double _edgeScale = 1;

    /// <summary>Edge detect: output gain that brightens/stretches edge pixels.</summary>
    [ObservableProperty]
    private double _edgeEmphasis = 1;

    /// <summary>Edge detect: invert — dark edges on white.</summary>
    [ObservableProperty]
    private bool _edgeInvert;

    partial void OnEdgeScaleChanged(double value) => ScheduleEdgePreview();
    partial void OnEdgeEmphasisChanged(double value) => ScheduleEdgePreview();
    partial void OnEdgeInvertChanged(bool value) => ScheduleEdgePreview();

    /// <summary>Master switch for the effect tools' live whole-image preview
    /// (one shared state, rendered as a "Preview" checkbox in each of the
    /// six effect panels). Checked: selecting the tool / moving its sliders
    /// previews the whole image. Unchecked: the effect shows only where you
    /// draw; "Apply to Image" commits it fresh.</summary>
    [ObservableProperty]
    private bool _effectPreviewEnabled = true;

    partial void OnEffectPreviewEnabledChanged(bool value)
    {
        if (value)
        {
            // Re-show the preview if the current tool owns one.
            ScheduleForSelectedTool(SelectedTool);
        }
        else
        {
            // Kill anything queued and restore the working image.
            _previewTimer?.Stop();
            _pendingPreviewOp = null;
            ToolboxAccess.ActiveDocument?.CancelEffectPreview();
        }
    }

    /// <summary>Schedules the live preview for the given tool's current
    /// settings (no-op for non-effect tools or when preview is off).</summary>
    private void ScheduleForSelectedTool(ToolboxTool tool)
    {
        if (!EffectPreviewEnabled)
            return;
        switch (tool)
        {
            case ToolboxTool.BrightnessContrast: ScheduleBrightnessContrastPreview(); break;
            case ToolboxTool.Saturation: ScheduleSaturationPreview(); break;
            case ToolboxTool.EdgeDetect: ScheduleEdgePreview(); break;
            case ToolboxTool.Grayscale: ScheduleColorPreview(); break;
            case ToolboxTool.Quantize: ScheduleQuantizePreview(); break;
            case ToolboxTool.Pixelate: SchedulePixelatePreview(); break;
        }
    }

    private void ScheduleEdgePreview() =>
        ScheduleEffectPreview(b => PixelOps.ApplyEdgeDetect(b, EdgeScale, EdgeEmphasis, EdgeInvert));

    /// <summary>Applies the edge-detect sliders to the active image.</summary>
    [RelayCommand]
    private void ApplyEdgeDetectEffect() =>
        ApplyToActiveDocument(b => PixelOps.ApplyEdgeDetect(b, EdgeScale, EdgeEmphasis, EdgeInvert));

    // --------------------------------------------- live effect previews

    // Sliders preview their effect live on the active image (debounced);
    // Apply commits it, everything else (tool switch, undo, any other edit)
    // cancels it — see ImageDocumentViewModel.SetEffectPreviewOp.
    private Avalonia.Threading.DispatcherTimer? _previewTimer;
    private Func<Avalonia.Media.Imaging.Bitmap, Avalonia.Media.Imaging.Bitmap>? _pendingPreviewOp;

    private void ScheduleEffectPreview(Func<Avalonia.Media.Imaging.Bitmap, Avalonia.Media.Imaging.Bitmap> op)
    {
        if (!EffectPreviewEnabled)
            return;
        _pendingPreviewOp = op;
        if (_previewTimer is null)
        {
            _previewTimer = new Avalonia.Threading.DispatcherTimer
            {
                Interval = System.TimeSpan.FromMilliseconds(120)
            };
            _previewTimer.Tick += (_, _) =>
            {
                _previewTimer!.Stop();
                if (_pendingPreviewOp is not { } pending)
                    return;
                _pendingPreviewOp = null;
                var doc = ToolboxAccess.ActiveDocument;
                if (doc is null)
                    return;
                // Preview only while the owning tool is still selected.
                var owns = SelectedTool is ToolboxTool.BrightnessContrast
                    or ToolboxTool.Saturation
                    or ToolboxTool.EdgeDetect
                    or ToolboxTool.Grayscale
                    or ToolboxTool.Quantize
                    or ToolboxTool.Pixelate;
                if (owns)
                    doc.SetEffectPreviewOp(pending);
            };
        }
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    partial void OnBrightnessChanged(double value) =>
        ScheduleBrightnessContrastPreview();

    partial void OnContrastChanged(double value) =>
        ScheduleBrightnessContrastPreview();

    private void ScheduleBrightnessContrastPreview() =>
        ScheduleEffectPreview(b => PixelOps.ApplyBrightnessContrast(b, Brightness, Contrast));

    private void ScheduleSaturationPreview() =>
        ScheduleEffectPreview(b => PixelOps.ApplySaturation(b, Saturation));

    partial void OnSaturationChanged(double value) =>
        ScheduleSaturationPreview();

    /// <summary>Line tool: polyline mode (click points, drag them, right-click ends).</summary>
    [ObservableProperty]
    private bool _lineIsPolyline;

    /// <summary>Line tool (polyline mode): close the shape back to its first
    /// point and fill it as a polygon.</summary>
    [ObservableProperty]
    private bool _lineClosePolygon;

    /// <summary>Arrow tool: heads on BOTH ends.</summary>
    [ObservableProperty]
    private bool _arrowBothHeads;

    /// <summary>Rectangle corner radius in image px (0 = square corners).</summary>
    [ObservableProperty]
    private double _rectangleCornerRadius;

    partial void OnRectangleCornerRadiusChanged(double value)
    {
        var r = Math.Max(0, Math.Round(value));
        if (Math.Abs(value - r) > 0.001) { RectangleCornerRadius = r; }
    }

    /// <summary>
    /// Runs a whole-image effect on the ACTIVE document through the standard
    /// undo plumbing. A live preview (if showing) is committed; otherwise the
    /// effect runs fresh via PrepareToolEdit.
    /// </summary>
    private static void ApplyToActiveDocument(Func<Avalonia.Media.Imaging.Bitmap, Avalonia.Media.Imaging.Bitmap> op)
    {
        var doc = ToolboxAccess.ActiveDocument;
        if (doc?.CurrentImageBitmap is not { } bmp)
            return;
        if (doc.HasEffectPreview)
        {
            doc.CommitEffectPreview(op);
            return;
        }
        var baseImage = doc.PrepareToolEdit();
        try
        {
            doc.CommitPaintedImage(op(baseImage));
        }
        finally
        {
            baseImage.Dispose();
        }
    }

    /// <summary>Applies the brightness/contrast sliders to the active image.</summary>
    [RelayCommand]
    private void ApplyLightEffect() =>
        ApplyToActiveDocument(b => PixelOps.ApplyBrightnessContrast(b, Brightness, Contrast));

    /// <summary>Applies the Greyscale/Sepia radio selection to the active image.</summary>
    [RelayCommand]
    private void ApplyColorEffect() =>
        ApplyToActiveDocument(b => SepiaMode ? PixelOps.ApplySepia(b) : PixelOps.ApplyGrayscale(b));

    /// <summary>Applies the saturation slider to the active image.</summary>
    [RelayCommand]
    private void ApplySaturationEffect() =>
        ApplyToActiveDocument(b => PixelOps.ApplySaturation(b, Saturation));

    /// <summary>Applies the blur amount to the WHOLE image (Apply-to-Image).</summary>
    [RelayCommand]
    private void ApplyBlurEffect() =>
        ApplyToActiveDocument(b => PixelOps.ApplyBlur(b, BlurRadius));

    /// <summary>Applies the sharpen amount to the WHOLE image (Apply-to-Image).</summary>
    [RelayCommand]
    private void ApplySharpenEffect() =>
        ApplyToActiveDocument(b => PixelOps.ApplySharpen(b, SharpenAmount));

    /// <summary>Applies the quantize colour count to the WHOLE image.</summary>
    [RelayCommand]
    private void ApplyQuantizeEffect() =>
        ApplyToActiveDocument(b => PixelOps.ApplyQuantize(b, (int)QuantizeColours));

    /// <summary>Applies the pixelate block count to the WHOLE image.</summary>
    [RelayCommand]
    private void ApplyPixelateEffect() =>
        ApplyToActiveDocument(b => PixelOps.ApplyPixelate(b, (int)PixelateBlockSize));

    // --------------------------------------------------- arrow head options

    /// <summary>Arrowhead length in image pixels (the barbs/tip length).</summary>
    [ObservableProperty]
    private double _arrowHeadLength = 18;

    /// <summary>Arrowhead barb angle from the shaft, in degrees.</summary>
    [ObservableProperty]
    private double _arrowHeadAngle = 25;

    /// <summary>Filled (solid triangle) vs. two-barb open arrowhead.</summary>
    [ObservableProperty]
    private bool _arrowHeadFilled;

    /// <summary>
    /// Syncs the effect sliders' dynamic maxima to the current image's
    /// dimensions (called by the document view whenever the image changes).
    /// Values beyond the new maxima are clamped.
    /// </summary>
    public void UpdateImageSize(int width, int height)
    {
        MaxBlurRadius = Math.Max(1, Math.Min(width, height) / 10.0);
        MaxPixelateBlocks = Math.Max(1, width);

        if (BlurRadius > MaxBlurRadius) BlurRadius = MaxBlurRadius;
        if (PixelateBlockSize > MaxPixelateBlocks) PixelateBlockSize = MaxPixelateBlocks;
    }

    partial void OnQuantizeColoursChanged(double value)
    {
        // Colours is an integer count — snap slider drags and typed values.
        var r = Math.Clamp(Math.Round(value), 2, 256);
        if (Math.Abs(value - r) > 0.001) { QuantizeColours = r; return; }
        ScheduleQuantizePreview();
    }

    partial void OnPixelateBlockSizeChanged(double value)
    {
        // Blocks across is an integer count — snap drags and typed values.
        var r = Math.Max(1, Math.Round(value));
        if (Math.Abs(value - r) > 0.001) { PixelateBlockSize = r; return; }
        SchedulePixelatePreview();
    }

    /// <summary>Arrow-head length is an integer pixel count.</summary>
    partial void OnArrowHeadLengthChanged(double value)
    {
        var r = Math.Max(2, Math.Round(value));
        if (Math.Abs(value - r) > 0.001) { ArrowHeadLength = r; }
    }

    // --------------------------------------------------------------- stamps

    /// <summary>Placed stamp size in image pixels.</summary>
    [ObservableProperty]
    private double _stampSize = 96;

    /// <summary>Stamp size is an integer pixel count — snap drags/typing.</summary>
    partial void OnStampSizeChanged(double value)
    {
        var r = Math.Max(8, Math.Round(value));
        if (Math.Abs(value - r) > 0.001) { StampSize = r; }
    }

    /// <summary>The selected stamp file path (null = none picked yet).</summary>
    [ObservableProperty]
    private string? _selectedStampPath;

    /// <summary>Stamp rows (4 per row) for the virtualized picker list.</summary>
    public System.Collections.ObjectModel.ObservableCollection<StampRow> StampRows { get; } = new();

    /// <summary>Stamp theme folders: "Default" (top-level pngs) plus every
    /// subfolder name of the stamps directory.</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> StampFolders { get; } = new();

    [ObservableProperty]
    private string? _selectedStampFolder;

    /// <summary>Picker columns the view currently asks for (adaptive width).
    /// Default 4 matches the original fixed layout.</summary>
    private int _stampColumns = 4;

    /// <summary>The current folder's stamp paths, flat (regrouped on demand).</summary>
    private List<string> _currentFolderPaths = new();

    private bool _loadingStamps;

    /// <summary>View reports how many stamp tiles fit the pane width; the
    /// rows regroup when the count changes so the picker reflows.</summary>
    public void SetStampColumns(int columns)
    {
        var cols = Math.Clamp((int)Math.Round((double)columns), 1, 20);
        if (cols == _stampColumns)
            return;
        _stampColumns = cols;
        RebuildStampRows();
    }

    private void RebuildStampRows()
    {
        StampRows.Clear();
        var cols = Math.Max(1, _stampColumns);
        for (var i = 0; i < _currentFolderPaths.Count; i += cols)
            StampRows.Add(new StampRow(_currentFolderPaths.Skip(i).Take(cols)
                .Select(p => new StampItemViewModel(p)).ToList()));
        RefreshStampSelection();
    }

    /// <summary>Marks the picker tile matching SelectedStampPath as checked
    /// (covers both picker clicks and search-result selections).</summary>
    private void RefreshStampSelection()
    {
        foreach (var row in StampRows)
            foreach (var item in row.Items)
                item.IsSelected = item.Path == SelectedStampPath;
    }

    partial void OnSelectedStampPathChanged(string? value) => RefreshStampSelection();

    partial void OnSelectedStampFolderChanged(string? value)
    {
        if (!_loadingStamps)
            LoadStamps();
    }

    /// <summary>The stamps/Recent subfolder name.</summary>
    public const string RecentFolder = "Recent";

    /// <summary>
    /// Records a stamp being applied: copies it into the Recent folder as
    /// version N+1 (highest existing version number + 1), then prunes the
    /// oldest entries so at most 10 remain. Failures are non-fatal.
    /// </summary>
    public static void RegisterStampUse(string sourcePath)
    {
        try
        {
            var recent = System.IO.Path.Combine(
                System.AppContext.BaseDirectory, "stamps", RecentFolder);
            System.IO.Directory.CreateDirectory(recent);

            var versionOf = (string f) => int.TryParse(
                System.IO.Path.GetFileNameWithoutExtension(f), out var v) ? v : 0;

            var max = System.IO.Directory.GetFiles(recent, "*.png")
                .Select(versionOf).DefaultIfEmpty(0).Max();
            System.IO.File.Copy(sourcePath,
                System.IO.Path.Combine(recent, $"{max + 1:D4}.png"), overwrite: true);

            // Prune lowest-versioned beyond 10.
            var files = System.IO.Directory.GetFiles(recent, "*.png")
                .Select(f => (f, v: versionOf(f)))
                .OrderBy(t => t.v).ToList();
            while (files.Count > 10)
            {
                System.IO.File.Delete(files[0].f);
                files.RemoveAt(0);
            }
        }
        catch
        {
            // Best-effort: a failed Recent copy never blocks stamping.
        }
    }

    /// <summary>Scans the stamps folder next to the executable; called on
    /// stamp-tool activation (and when the theme dropdown changes). Missing
    /// folder = empty picker (no crash). Defaults to "Recent" when it has
    /// stickers, else the first theme folder.</summary>
    public void LoadStamps()
    {
        try
        {
            var root = System.IO.Path.Combine(
                System.AppContext.BaseDirectory, "stamps");

            // Theme folders: every subfolder of the stamps directory.
            if (StampFolders.Count == 0 && System.IO.Directory.Exists(root))
            {
                _loadingStamps = true;
                try
                {
                    foreach (var d in System.IO.Directory.GetDirectories(root)
                        .Select(System.IO.Path.GetFileName)
                        .OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                        StampFolders.Add(d);

                    // Recent wins when it holds stickers; else first folder.
                    var recentHasFiles = System.IO.Directory.Exists(
                        System.IO.Path.Combine(root, RecentFolder))
                        && System.IO.Directory.GetFiles(
                            System.IO.Path.Combine(root, RecentFolder), "*.png").Length > 0;
                    if (SelectedStampFolder is null && StampFolders.Count > 0)
                        SelectedStampFolder = recentHasFiles
                            ? RecentFolder
                            : StampFolders[0];
                }
                finally
                {
                    _loadingStamps = false;
                }
            }

            var dir = SelectedStampFolder is { } f
                ? System.IO.Path.Combine(root, f)
                : root;

            var paths = System.IO.Directory.Exists(dir)
                ? System.IO.Directory.GetFiles(dir, "*.png")
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToList()
                : new List<string>();

            StampRows.Clear();
            _currentFolderPaths = paths;
            RebuildStampRows();
        }
        catch
        {
            StampRows.Clear();
            _currentFolderPaths.Clear();
        }
    }

    public void SelectStamp(string path) => SelectedStampPath = path;

    /// <summary>One stamp tile in the picker: its file path plus whether it
    /// is the currently-selected stamp (drives the checked highlight).</summary>
    public partial class StampItemViewModel : ViewModelBase
    {
        [ObservableProperty]
        private bool _isSelected;

        public string Path { get; }

        public StampItemViewModel(string path)
        {
            Path = path;
        }
    }

    /// <summary>One row of N stamps (keeps the virtualizing list compact).
    /// N adapts to the toolbox pane's width — see SetStampColumns.</summary>
    public sealed record StampRow(IReadOnlyList<StampItemViewModel> Items);

    // --------------------------------------------------- stamp index search

    /// <summary>One stamp in the search index: absolute path, its Unicode
    /// name, the theme folder (category) it lives in, and optional
    /// search-by-intent keywords (CLDR annotations + supplements).</summary>
    public sealed record StampIndexEntry(
        string Path, string Name, string Category, string Keywords = "");

    private List<StampIndexEntry> _stampIndex = new();

    /// <summary>Load stamps/index.txt (path \t name \t category) from the
    /// stamps root at app start; drop entries whose file no longer exists.
    /// If the index is missing or stale, rebuild it from the folder
    /// structure + stamps/emoji-test-reference.txt and cache it.</summary>
    private List<StampIndexEntry> LoadStampIndex()
    {
        var root = System.IO.Path.Combine(System.AppContext.BaseDirectory, "stamps");
        var indexFile = System.IO.Path.Combine(root, "index.txt");

        try
        {
            List<StampIndexEntry>? entries = null;
            if (System.IO.File.Exists(indexFile))
            {
                entries = System.IO.File.ReadAllLines(indexFile)
                    .Where(l => !string.IsNullOrEmpty(l) && !l.StartsWith('#'))
                    .Select(l => l.Split('\t'))
                    .Where(p => p.Length >= 3)
                    .Select(p => new StampIndexEntry(
                        System.IO.Path.Combine(root, p[0]), p[1], p[2],
                        p.Length > 3 ? p[3] : ""))
                    .Where(e => System.IO.File.Exists(e.Path))
                    .ToList();
            }

            // Missing, or pointing at files that no longer exist → rebuild.
            if (entries is null || entries.Count == 0)
                entries = BuildStampIndex(root, indexFile);

            return entries;
        }
        catch
        {
            return new List<StampIndexEntry>();
        }
    }

    /// <summary>Walks the stamps folders and builds index.txt from each
    /// emoji_uXXXX filename's code points looked up in
    /// emoji-test-reference.txt. Best-effort: failures return an empty index
    /// (the main picker still works without it).</summary>
    private static List<StampIndexEntry> BuildStampIndex(string root, string indexFile)
    {
        var entries = new List<StampIndexEntry>();
        try
        {
            var names = new Dictionary<string, string>();
            foreach (var line in System.IO.File.ReadAllLines(
                System.IO.Path.Combine(root, "emoji-test-reference.txt")))
            {
                if (string.IsNullOrEmpty(line) || line.StartsWith('#') || !line.Contains(';'))
                    continue;
                var status = line[(line.IndexOf(';') + 1)..];
                if (!status.Contains("fully-qualified"))
                    continue;
                var codesPart = line[..line.IndexOf(';')];
                var comment = status[(status.IndexOf('#') + 1)..].Trim();
                var parts = comment.Split(' ', 3);
                var name = parts.Length > 2 ? parts[2] : parts[0];
                var codes = codesPart.Trim().ToLowerInvariant().Split(' ');
                names[string.Join('_', codes)] = name;
                names[string.Join('_', codes.Where(c => c != "fe0f"))] = name;
            }

            // Search-by-intent keywords: CLDR annotations + supplements.
            var keywords = new Dictionary<string, string>();
            var kwFile = System.IO.Path.Combine(root, "emoji-keywords.txt");
            if (System.IO.File.Exists(kwFile))
                foreach (var line in System.IO.File.ReadAllLines(kwFile))
                {
                    if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;
                    var seq = line[..line.IndexOf('\t')];
                    keywords[seq] = line[(line.IndexOf('\t') + 1)..];
                }

            foreach (var dir in System.IO.Directory.GetDirectories(root))
            {
                var category = System.IO.Path.GetFileName(dir);
                foreach (var f in System.IO.Directory.GetFiles(dir, "emoji_u*.png"))
                {
                    var key = System.IO.Path.GetFileNameWithoutExtension(f)[7..];
                    var name = names.TryGetValue(key, out var n) ? n
                        : key == "fe82b" ? "unknown flag" : "(unlisted)";
                    var kw = keywords.TryGetValue(key, out var k) ? k : "";
                    entries.Add(new StampIndexEntry(f, name, category, kw));
                }
            }

            // Cache for next start (best-effort — an installed app's folder
            // may be read-only, which just costs a rebuild each start).
            System.IO.File.WriteAllLines(indexFile,
                new[] { "# Stamp index: relative path \\t Unicode name \\t category \\t keywords" }
                    .Concat(entries.Select(e => System.IO.Path.GetRelativePath(root, e.Path)
                        .Replace('\\', '/') + "\t" + e.Name + "\t" + e.Category
                        + "\t" + e.Keywords)));
        }
        catch
        {
            // Fall through with whatever was gathered (possibly none).
        }
        return entries;
    }

    /// <summary>Search box text for the stamp tool's "find a stamp" box.</summary>
    [ObservableProperty]
    private string? _stampSearchText;

    /// <summary>Index hits for the current search text (max 100).</summary>
    public System.Collections.ObjectModel.ObservableCollection<StampIndexEntry> StampSearchResults { get; }
        = new();

    /// <summary>True while the dropdown should show (a search is active with hits).</summary>
    public bool HasStampSearchResults => StampSearchResults.Count > 0;

    partial void OnStampSearchTextChanged(string? value)
    {
        StampSearchResults.Clear();

        var text = value?.Trim();
        if (!string.IsNullOrEmpty(text))
        {
            // Every whitespace-separated word must appear in the name,
            // category OR keywords (case-insensitive); first 100 hits.
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.ToLowerInvariant()).ToArray();
            foreach (var e in _stampIndex
                .Where(e => words.All(w =>
                    e.Name.Contains(w, StringComparison.OrdinalIgnoreCase)
                    || e.Category.Contains(w, StringComparison.OrdinalIgnoreCase)
                    || e.Keywords.Contains(w, StringComparison.OrdinalIgnoreCase)))
                .Take(100))
                StampSearchResults.Add(e);
        }

        OnPropertyChanged(nameof(HasStampSearchResults));
    }

    /// <summary>
    /// The user picked a search result: make it the selected stamp (so the
    /// next canvas click places it), switch the category dropdown to the
    /// stamp's folder so the picker list below shows it, and collapse the
    /// dropdown. The picker list is then scrolled to the stamp by the view
    /// (best-effort — a deleted file can't be highlighted, but placing still
    /// works via the path as long as the file itself exists).
    /// </summary>
    public void SelectSearchStamp(StampIndexEntry entry)
    {
        StampSearchText = null;
        SelectedStampPath = entry.Path;
        if (SelectedStampFolder != entry.Category)
            SelectedStampFolder = entry.Category;   // reloads the picker rows
        else
            LoadStamps();                           // rows may be stale
    }

    /// <summary>Font family name for new text annotations.</summary>
    [ObservableProperty]
    private string _textFontFamily = "Inter";

    /// <summary>Font size in image pixels for new text annotations.</summary>
    [ObservableProperty]
    private double _textFontSizePx = 32;

    [ObservableProperty]
    private Color _textFillColor = Colors.Black;

    [ObservableProperty]
    private Color _textOutlineColor = Colors.White;

    /// <summary>Outline width as a fraction of font size (0-1).</summary>
    [ObservableProperty]
    private double _textOutlineScale = 0.0625;

    /// <summary>Brush forms for the text swatches (Color→Background bindings
    /// fail silently — see RectangleFillBrush).</summary>
    public IBrush TextFillBrush => new SolidColorBrush(TextFillColor);

    public IBrush TextOutlineBrush => new SolidColorBrush(TextOutlineColor);

    partial void OnTextFillColorChanged(Color value) => OnPropertyChanged(nameof(TextFillBrush));
    partial void OnTextOutlineColorChanged(Color value) => OnPropertyChanged(nameof(TextOutlineBrush));

    /// <summary>
    /// The focused text annotation of the active document — the text tool
    /// options panel edits this. Set by the main VM via the dock factory.
    /// </summary>
    [ObservableProperty]
    private TextAnnotationViewModel? _activeAnnotation;

    public void SetActiveAnnotation(TextAnnotationViewModel? annotation)
    {
        ActiveAnnotation = annotation;
        if (annotation is not null)
            LoadFromAnnotation(annotation);
    }

    // The shared colour sliders (edit the active text swatch: fill or outline).
    [ObservableProperty]
    private double _textSliderR = 0;

    [ObservableProperty]
    private double _textSliderG = 0;

    [ObservableProperty]
    private double _textSliderB = 0;

    [ObservableProperty]
    private double _textSliderA = 255;

    /// <summary>Which text swatch the shared sliders edit.</summary>
    [ObservableProperty]
    private RectangleSwatch _textActiveSwatch = RectangleSwatch.Fill;

    public bool IsTextFillSwatchActive => TextActiveSwatch == RectangleSwatch.Fill;
    public bool IsTextOutlineSwatchActive => TextActiveSwatch == RectangleSwatch.Border;

    partial void OnTextActiveSwatchChanged(RectangleSwatch value)
    {
        OnPropertyChanged(nameof(IsTextFillSwatchActive));
        OnPropertyChanged(nameof(IsTextOutlineSwatchActive));
        if (ActiveAnnotation is { } a)
            LoadTextSliders(a);
    }

    partial void OnTextSliderRChanged(double value)
    {
        var r = Math.Round(value);
        if (Math.Abs(value - r) > 0.001) { TextSliderR = r; return; }
        ApplyTextSliders();
    }
    partial void OnTextSliderGChanged(double value)
    {
        var r = Math.Round(value);
        if (Math.Abs(value - r) > 0.001) { TextSliderG = r; return; }
        ApplyTextSliders();
    }
    partial void OnTextSliderBChanged(double value)
    {
        var r = Math.Round(value);
        if (Math.Abs(value - r) > 0.001) { TextSliderB = r; return; }
        ApplyTextSliders();
    }
    partial void OnTextSliderAChanged(double value)
    {
        var r = Math.Round(value);
        if (Math.Abs(value - r) > 0.001) { TextSliderA = r; return; }
        ApplyTextSliders();
    }

    /// <summary>Writes the slider values into the active text swatch — and
    /// into the focused annotation, which repaints the overlay live.</summary>
    private void ApplyTextSliders()
    {
        var c = Color.FromArgb(
            (byte)TextSliderA, (byte)TextSliderR, (byte)TextSliderG, (byte)TextSliderB);

        if (TextActiveSwatch == RectangleSwatch.Fill)
        {
            TextFillColor = c;
            if (ActiveAnnotation is { } a)
                a.FillColor = c;
        }
        else
        {
            TextOutlineColor = c;
            if (ActiveAnnotation is { } a)
                a.OutlineColor = c;
        }
    }

    [RelayCommand]
    private void SelectTextFillSwatch() => TextActiveSwatch = RectangleSwatch.Fill;

    [RelayCommand]
    private void SelectTextOutlineSwatch() => TextActiveSwatch = RectangleSwatch.Border;

    /// <summary>Loads the annotation's colours into the sliders (active swatch).</summary>
    private void LoadTextSliders(TextAnnotationViewModel a)
    {
        var c = TextActiveSwatch == RectangleSwatch.Fill ? a.FillColor : a.OutlineColor;
        TextSliderR = c.R;
        TextSliderG = c.G;
        TextSliderB = c.B;
        TextSliderA = c.A;
    }

    /// <summary>Syncs the panel (size, font, outline width, sliders) from the
    /// focused annotation, so editing an existing box edits its real values.</summary>
    private void LoadFromAnnotation(TextAnnotationViewModel a)
    {
        TextFontFamily = a.FontFamily;
        TextFontSizePx = a.FontSizePx;
        TextOutlineScale = a.OutlineScale;
        LoadTextSliders(a);
    }

    partial void OnTextFontSizePxChanged(double value)
    {
        var v = Math.Round(value, 1);
        if (Math.Abs(value - v) > 1e-9) { TextFontSizePx = v; return; }
        if (ActiveAnnotation is { } a)
            a.FontSizePx = v;
    }

    partial void OnTextOutlineScaleChanged(double value)
    {
        var v = Math.Round(value, 1);
        if (Math.Abs(value - v) > 1e-9) { TextOutlineScale = v; return; }
        if (ActiveAnnotation is { } a)
            a.OutlineScale = v;
    }

    partial void OnTextFontFamilyChanged(string value)
    {
        if (ActiveAnnotation is { } a)
            a.FontFamily = value;
    }

    // ------------------------------------------------- tool selection helpers

    /// <summary>
    /// Mouse-wheel adjustment for the selected tool's primary dial ("size"
    /// for most tools, border for the shapes, tolerance for flood fill,
    /// scale for edge detect). Positive delta increases. The panel's slider
    /// (bound to the same property) reflects the change and stays in range
    /// because the backing properties clamp/round in their changed-hooks.
    /// </summary>
    public void AdjustByWheel(int direction)
    {
        var d = Math.Sign(direction);
        if (d == 0)
            return;

        // Nudge each tool's dial, clamped to its slider's range.
        switch (SelectedTool)
        {
            case ToolboxTool.PaintBrush:
            case ToolboxTool.Eraser:
            case ToolboxTool.Blur:
            case ToolboxTool.Sharpen:
            case ToolboxTool.BrightnessContrast:
            case ToolboxTool.Saturation:
            case ToolboxTool.Grayscale:
            case ToolboxTool.Quantize:
            case ToolboxTool.Pixelate:
            case ToolboxTool.Line:
            case ToolboxTool.Arrow:
                BrushSize = Math.Clamp(Math.Round(BrushSize) + 2 * d, 1, 256);
                break;

            case ToolboxTool.Stamp:
                StampSize = Math.Clamp(Math.Round(StampSize) + 4 * d, 8, 512);
                break;

            case ToolboxTool.Rectangle:
            case ToolboxTool.Oval:
                RectangleBorderScale = Math.Clamp(
                    Math.Round(RectangleBorderScale + 0.01 * d, 2), 0, 1);
                break;

            case ToolboxTool.Text:
                TextFontSizePx = Math.Clamp(Math.Round(TextFontSizePx) + 2 * d, 8, 512);
                break;

            case ToolboxTool.FloodFill:
                FloodTolerance = Math.Clamp(Math.Round(FloodTolerance) + 4 * d, 0, 255);
                break;

            case ToolboxTool.EdgeDetect:
                EdgeScale = Math.Clamp(Math.Round(EdgeScale + 0.1 * d, 1), 0.1, 10);
                break;
        }
    }

    partial void OnSelectedToolChanged(ToolboxTool value)
    {
        // ANY tool change cancels an un-applied preview — including hopping
        // between the effect tools (each is its own preview; switching from
        // saturation to brightness/contrast must revert the image first).
        // Also drop any preview queued by the debounce timer.
        _previewTimer?.Stop();
        _pendingPreviewOp = null;
        ToolboxAccess.ActiveDocument?.CancelEffectPreview();

        // Selecting an effect tool immediately previews the whole image at
        // the current slider values (per-slider ticks re-schedule after).
        ScheduleForSelectedTool(value);

        OnPropertyChanged(nameof(IsCursorSelected));
        OnPropertyChanged(nameof(IsBrushSelected));
        OnPropertyChanged(nameof(IsRectangleSelected));
        OnPropertyChanged(nameof(IsOvalSelected));
        OnPropertyChanged(nameof(IsCropSelected));
        OnPropertyChanged(nameof(IsTextSelected));
        OnPropertyChanged(nameof(IsLineSelected));
        OnPropertyChanged(nameof(IsArrowSelected));
        OnPropertyChanged(nameof(IsFloodFillSelected));
        OnPropertyChanged(nameof(IsEraserSelected));
        OnPropertyChanged(nameof(IsStampSelected));
        OnPropertyChanged(nameof(IsBlurSelected));
        OnPropertyChanged(nameof(IsSharpenSelected));
        OnPropertyChanged(nameof(IsBrightnessContrastSelected));
        OnPropertyChanged(nameof(IsSaturationSelected));
        OnPropertyChanged(nameof(IsEdgeDetectSelected));
        OnPropertyChanged(nameof(IsGrayscaleSelected));
        OnPropertyChanged(nameof(IsQuantizeSelected));
        OnPropertyChanged(nameof(IsPixelateSelected));
    }

    public bool IsCursorSelected
    {
        get => SelectedTool == ToolboxTool.Cursor;
        set { if (value) SelectedTool = ToolboxTool.Cursor; }
    }

    public bool IsBrushSelected
    {
        get => SelectedTool == ToolboxTool.PaintBrush;
        set { if (value) SelectedTool = ToolboxTool.PaintBrush; }
    }

    public bool IsRectangleSelected
    {
        get => SelectedTool == ToolboxTool.Rectangle;
        set { if (value) SelectedTool = ToolboxTool.Rectangle; }
    }

    public bool IsOvalSelected
    {
        get => SelectedTool == ToolboxTool.Oval;
        set { if (value) SelectedTool = ToolboxTool.Oval; }
    }

    public bool IsCropSelected
    {
        get => SelectedTool == ToolboxTool.Crop;
        set { if (value) SelectedTool = ToolboxTool.Crop; }
    }

    public bool IsTextSelected
    {
        get => SelectedTool == ToolboxTool.Text;
        set { if (value) SelectedTool = ToolboxTool.Text; }
    }

    public bool IsLineSelected
    {
        get => SelectedTool == ToolboxTool.Line;
        set { if (value) SelectedTool = ToolboxTool.Line; }
    }

    public bool IsArrowSelected
    {
        get => SelectedTool == ToolboxTool.Arrow;
        set { if (value) SelectedTool = ToolboxTool.Arrow; }
    }

    public bool IsFloodFillSelected
    {
        get => SelectedTool == ToolboxTool.FloodFill;
        set { if (value) SelectedTool = ToolboxTool.FloodFill; }
    }

    public bool IsEraserSelected
    {
        get => SelectedTool == ToolboxTool.Eraser;
        set { if (value) SelectedTool = ToolboxTool.Eraser; }
    }

    public bool IsStampSelected
    {
        get => SelectedTool == ToolboxTool.Stamp;
        set { if (value) { SelectedTool = ToolboxTool.Stamp; LoadStamps(); } }
    }

    public bool IsBlurSelected
    {
        get => SelectedTool == ToolboxTool.Blur;
        set { if (value) SelectedTool = ToolboxTool.Blur; }
    }

    public bool IsSharpenSelected
    {
        get => SelectedTool == ToolboxTool.Sharpen;
        set { if (value) SelectedTool = ToolboxTool.Sharpen; }
    }

    public bool IsBrightnessContrastSelected
    {
        get => SelectedTool == ToolboxTool.BrightnessContrast;
        set { if (value) SelectedTool = ToolboxTool.BrightnessContrast; }
    }

    public bool IsSaturationSelected
    {
        get => SelectedTool == ToolboxTool.Saturation;
        set { if (value) SelectedTool = ToolboxTool.Saturation; }
    }

    public bool IsEdgeDetectSelected
    {
        get => SelectedTool == ToolboxTool.EdgeDetect;
        set { if (value) SelectedTool = ToolboxTool.EdgeDetect; }
    }

    public bool IsGrayscaleSelected
    {
        get => SelectedTool == ToolboxTool.Grayscale;
        set { if (value) SelectedTool = ToolboxTool.Grayscale; }
    }

    public bool IsQuantizeSelected
    {
        get => SelectedTool == ToolboxTool.Quantize;
        set { if (value) SelectedTool = ToolboxTool.Quantize; }
    }

    public bool IsPixelateSelected
    {
        get => SelectedTool == ToolboxTool.Pixelate;
        set { if (value) SelectedTool = ToolboxTool.Pixelate; }
    }
}
