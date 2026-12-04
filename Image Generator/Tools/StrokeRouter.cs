using Avalonia;
using Avalonia.Media;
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
                toolbox.BrushSize),
            ToolboxTool.Rectangle => new RectangleStroke(
                document, imagePos,
                toolbox.RectangleFillColor, toolbox.RectangleBorderColor,
                toolbox.RectangleBorderScale, toolbox.RectangleInvert),
            ToolboxTool.Oval => new OvalStroke(
                document, imagePos,
                toolbox.RectangleFillColor, toolbox.RectangleBorderColor,
                toolbox.RectangleBorderScale, toolbox.RectangleInvert),
            ToolboxTool.Crop => new CropStroke(document, imagePos),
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
