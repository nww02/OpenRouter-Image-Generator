namespace Image_Generator.Tools;

/// <summary>The drawable shape kinds (rectangle tool, oval tool).</summary>
public enum ShapeKind
{
    Rectangle,
    Oval,

    /// <summary>Stamp: a bitmap placed at click, scaled to its bounds.</summary>
    Stamp
}
