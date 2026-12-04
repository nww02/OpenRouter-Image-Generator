using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Image_Generator.ViewModels.Documents;

/// <summary>
/// One floating text box on an image. Lives in the document's annotation
/// stack (see ImageDocumentViewModel.Annotations); rendered as a vector
/// overlay — never baked into the bitmap. Positions and sizes are in IMAGE
/// pixels so the text scales with the image and crops translate it cleanly.
/// </summary>
public partial class TextAnnotationViewModel : ObservableObject
{
    [ObservableProperty]
    private string _text = "Text";

    [ObservableProperty]
    private string _fontFamily = "Inter";

    /// <summary>Font size in image pixels.</summary>
    [ObservableProperty]
    private double _fontSizePx = 32;

    [ObservableProperty]
    private Color _fillColor = Colors.Black;

    [ObservableProperty]
    private Color _outlineColor = Colors.White;

    /// <summary>Outline stroke width as a fraction of the font size
    /// (0 = no outline, 1 = border as thick as the text itself).</summary>
    [ObservableProperty]
    private double _outlineScale = 0.0625;

    /// <summary>Effective outline width in image pixels.</summary>
    public double GetOutlineWidthPx() => FontSizePx * OutlineScale;

    /// <summary>Top-left corner in image pixels.</summary>
    [ObservableProperty]
    private double _x;

    [ObservableProperty]
    private double _y;

    /// <summary>Wrap column width in image pixels.</summary>
    [ObservableProperty]
    private double _widthPx = 200;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isEditing;

    /// <summary>Immutable copy for undo snapshots.</summary>
    public sealed record Snapshot(
        string Text, string FontFamily, double FontSizePx,
        Color FillColor, Color OutlineColor, double OutlineScale,
        double X, double Y, double WidthPx)
    {
        public TextAnnotationViewModel ToAnnotation() => new()
        {
            Text = Text,
            FontFamily = FontFamily,
            FontSizePx = FontSizePx,
            FillColor = FillColor,
            OutlineColor = OutlineColor,
            OutlineScale = OutlineScale,
            X = X,
            Y = Y,
            WidthPx = WidthPx
        };
    }

    public Snapshot Capture() => new(
        Text, FontFamily, FontSizePx,
        FillColor, OutlineColor, OutlineScale,
        X, Y, WidthPx);

    public void RestoreFrom(Snapshot s)
    {
        Text = s.Text;
        FontFamily = s.FontFamily;
        FontSizePx = s.FontSizePx;
        FillColor = s.FillColor;
        OutlineColor = s.OutlineColor;
        OutlineScale = s.OutlineScale;
        X = s.X;
        Y = s.Y;
        WidthPx = s.WidthPx;
    }

    /// <summary>
    /// Builds the wrapped, laid-out text at the given scale (1.0 = image
    /// pixels). Shared by the overlay renderer, the raster compositor and
    /// measurement so all three always agree.
    /// </summary>
    public FormattedText BuildFormattedText(double scale)
    {
        var typeface = new Typeface(FontFamily);
        // An empty text box still needs line metrics — measure a space so the
        // box starts at full text height with (near) zero width.
        var ft = new FormattedText(
            string.IsNullOrEmpty(Text) ? " " : Text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            typeface,
            FontSizePx * scale,
            Brushes.Black); // layout only; real colours are drawn per-geometry

        // Wrapping is disabled for now (user preference): the box auto-sizes
        // to the text instead of wrapping at the annotation width.
        ft.MaxTextWidth = double.PositiveInfinity;
        return ft;
    }

    /// <summary>Pixel-space height of the laid-out text at the given scale.</summary>
    public double GetPixelHeight(double scale) => BuildFormattedText(scale).Height;

    /// <summary>
    /// Sizes the box to the laid-out text (plus a pad) — the "growing
    /// rectangle" behaviour while typing. Called by the editor on text change.
    /// The pad is proportional to the font because FormattedText.Width trims
    /// trailing whitespace: without it a typed space wraps the caret to the
    /// next line until the next glyph arrives.
    /// </summary>
    public void UpdateAutoSize()
    {
        WidthPx = BuildFormattedText(1.0).Width + FontSizePx * 0.6;
    }

    /// <summary>Line spacing of the laid-out text at the given scale.</summary>
    public double GetLineHeight(double scale) => BuildFormattedText(scale).LineHeight;

    /// <summary>Baseline offset of the first line at the given scale.</summary>
    public double GetBaseline(double scale) => BuildFormattedText(scale).Baseline;
}
