using Avalonia;

namespace Image_Generator.Tools;

/// <summary>
/// One in-progress tool application (a "stroke") on an image document.
/// Constructed at pointer-down — the constructor runs the undo bookkeeping
/// and anchors the stroke; <see cref="Move"/> updates the preview; and
/// <see cref="End"/> commits the result when the pointer is released.
/// </summary>
public interface IImageStroke
{
    /// <summary>Positions are in true image pixels.</summary>
    void Move(Point imagePos);

    /// <summary>Commits the stroke to the document. The stroke is dead after this.</summary>
    void End();
}
