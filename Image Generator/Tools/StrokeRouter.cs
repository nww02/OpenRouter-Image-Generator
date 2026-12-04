using Avalonia;
using Avalonia.Media;
using Image_Generator.Utils;
using Image_Generator.ViewModels;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Tools;

/// <summary>
/// Routes pointer events to the stroke matching the selected toolbox tool.
/// The document view hands raw events here; this class creates the right
/// stroke at press, forwards moves, and commits at release. Adding a tool =
/// a stroke class + a case here.
/// </summary>
public class StrokeRouter
{
    private IImageStroke? _active;

    /// <summary>True while a stroke is in progress.</summary>
    public bool IsActive => _active is not null;

    public void Press(ImageDocumentViewModel document, ToolboxViewModel toolbox, Point imagePos)
    {
        if (_active is not null)
            return;

        _active = toolbox.SelectedTool switch
        {
            ToolboxTool.PaintBrush => new BrushStroke(
                document, imagePos,
                toolbox.BrushColorValue,
                toolbox.StrokeWidth),
            ToolboxTool.Rectangle => new RectangleStroke(
                document, imagePos,
                toolbox.RectangleFillColor, toolbox.RectangleBorderColor,
                toolbox.RectangleBorderScale, toolbox.RectangleInvert,
                toolbox.RectangleCornerRadius),
            ToolboxTool.Oval => new OvalStroke(
                document, imagePos,
                toolbox.RectangleFillColor, toolbox.RectangleBorderColor,
                toolbox.RectangleBorderScale, toolbox.RectangleInvert),
            ToolboxTool.Crop => new CropStroke(document, imagePos),
            ToolboxTool.Line when !toolbox.LineIsPolyline => new LineStroke(
                document, imagePos,
                toolbox.BrushColorValue, toolbox.StrokeWidth),
            // Polyline mode is driven directly by the view (click-per-point);
            // it never becomes an active router stroke.
            ToolboxTool.Arrow => new ArrowStroke(
                document, imagePos,
                toolbox.BrushColorValue, toolbox.StrokeWidth,
                toolbox.ArrowHeadLength, toolbox.ArrowHeadAngle,
                toolbox.ArrowHeadFilled, toolbox.ArrowBothHeads),
            ToolboxTool.FloodFill => new FloodFillStroke(
                document, imagePos, toolbox.BrushColorValue, toolbox.FloodTolerance),
            ToolboxTool.Eraser when toolbox.EraserByColour =>
                new WandDeleteStroke(document, imagePos, toolbox.FloodTolerance),
            ToolboxTool.Eraser => new EraserStroke(document, imagePos, toolbox.StrokeWidth),
            // Blur/sharpen/saturation/brightness-contrast/grayscale(-sepia)/
            // quantize/pixelate PAINT the effect: click-drag applies it to
            // circles under the cursor (a per-stroke mask stops
            // double-applying) while the whole image shows a live preview;
            // the Apply-to-Image button commits the whole image. Edge detect
            // stays Apply-button driven.
            ToolboxTool.Blur => new RegionEffectStroke(document, imagePos, toolbox.BrushSize,
                b => PixelOps.ApplyBlur(b, toolbox.BlurRadius)),
            ToolboxTool.Sharpen => new RegionEffectStroke(document, imagePos, toolbox.BrushSize,
                b => PixelOps.ApplySharpen(b, toolbox.SharpenAmount)),
            ToolboxTool.Saturation => new RegionEffectStroke(document, imagePos, toolbox.BrushSize,
                b => PixelOps.ApplySaturation(b, toolbox.Saturation)),
            ToolboxTool.BrightnessContrast => new RegionEffectStroke(document, imagePos, toolbox.BrushSize,
                b => PixelOps.ApplyBrightnessContrast(b, toolbox.Brightness, toolbox.Contrast)),
            ToolboxTool.Grayscale => new RegionEffectStroke(document, imagePos, toolbox.BrushSize,
                b => toolbox.SepiaMode ? PixelOps.ApplySepia(b) : PixelOps.ApplyGrayscale(b)),
            ToolboxTool.Quantize => new RegionEffectStroke(document, imagePos, toolbox.BrushSize,
                b => PixelOps.ApplyQuantize(b, (int)toolbox.QuantizeColours)),
            ToolboxTool.Pixelate => new RegionEffectStroke(document, imagePos, toolbox.BrushSize,
                b => PixelOps.ApplyPixelate(b, (int)toolbox.PixelateBlockSize)),
            _ => null
        };
    }

    public void Move(Point imagePos) => _active?.Move(imagePos);

    public void Release()
    {
        _active?.End();
        _active = null;
    }
}
