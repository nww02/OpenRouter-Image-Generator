using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Image_Generator.Views.Documents;

/// <summary>
/// The classic light/dark chequerboard backing for an image canvas, denoting
/// empty/transparency like most imaging apps. Drawn as a control behind the
/// image — the letterbox margins (and the whole host when no image is
/// loaded) show the chequer.
/// </summary>
public class Checkerboard : Control
{
    private const double TileSize = 16;
    private static readonly IBrush DarkTile = new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80));
    private static readonly IBrush LightTile = new SolidColorBrush(Color.FromRgb(0xC0, 0xC0, 0xC0));

    public Checkerboard()
    {
        // Custom controls render UNCLIPPED by default: the whole tiles drawn
        // past the right/bottom edge would paint over the panel below.
        ClipToBounds = true;
    }

    public override void Render(DrawingContext context)
    {
        var cols = (int)Math.Ceiling(Bounds.Width / TileSize);
        var rows = (int)Math.Ceiling(Bounds.Height / TileSize);

        for (var y = 0; y < rows; y++)
        {
            for (var x = 0; x < cols; x++)
            {
                context.FillRectangle(
                    (x + y) % 2 == 0 ? LightTile : DarkTile,
                    new Rect(x * TileSize, y * TileSize, TileSize, TileSize));
            }
        }
    }
}
