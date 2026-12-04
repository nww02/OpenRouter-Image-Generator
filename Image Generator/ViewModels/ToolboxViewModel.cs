using System;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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

    /// <summary>Brush diameter in image pixels.</summary>
    [ObservableProperty]
    private double _brushSize = 16;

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

    // -------------------------------------------------------------- text tool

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

    partial void OnSelectedToolChanged(ToolboxTool value)
    {
        OnPropertyChanged(nameof(IsCursorSelected));
        OnPropertyChanged(nameof(IsBrushSelected));
        OnPropertyChanged(nameof(IsRectangleSelected));
        OnPropertyChanged(nameof(IsOvalSelected));
        OnPropertyChanged(nameof(IsCropSelected));
        OnPropertyChanged(nameof(IsTextSelected));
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
}
