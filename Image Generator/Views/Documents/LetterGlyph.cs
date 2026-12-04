using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using System.Globalization;

namespace Image_Generator.Views.Documents;

/// <summary>
/// Tiny glyph control that draws a letter filled or OUTLINED — used as the
/// fill/outline swatch indicators in the text tool options (the outline
/// variant previews what an outlined annotation looks like, which plain
/// TextBlock cannot do).
/// </summary>
public class LetterGlyph : Control
{
    public static readonly StyledProperty<string> LetterProperty =
        AvaloniaProperty.Register<LetterGlyph, string>(nameof(Letter), "A");

    public static readonly StyledProperty<bool> OutlineProperty =
        AvaloniaProperty.Register<LetterGlyph, bool>(nameof(Outline));

    public static readonly StyledProperty<IBrush> BrushProperty =
        AvaloniaProperty.Register<LetterGlyph, IBrush>(nameof(Brush));

    public string Letter
    {
        get => GetValue(LetterProperty);
        set => SetValue(LetterProperty, value);
    }

    public bool Outline
    {
        get => GetValue(OutlineProperty);
        set => SetValue(OutlineProperty, value);
    }

    public IBrush Brush
    {
        get => GetValue(BrushProperty);
        set => SetValue(BrushProperty, value);
    }

    static LetterGlyph()
    {
        AffectsRender<LetterGlyph>(LetterProperty, OutlineProperty, BrushProperty);
    }

    public override void Render(DrawingContext context)
    {
        if (Brush is null)
            return;

        var ft = new FormattedText(
            Letter, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI, Inter, DejaVu Sans"), 13, Brushes.Black);

        var geometry = ft.BuildGeometry(new Point(1, 0));
        if (geometry is null)
            return;
        if (Outline)
        {
            context.DrawGeometry(null, new Pen(Brush, 1.2), geometry);
        }
        else
        {
            context.DrawGeometry(Brush, null, geometry);
        }
    }
}
