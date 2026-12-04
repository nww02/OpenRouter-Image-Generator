using Avalonia;
using System;

namespace Image_Generator;

class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new X11PlatformOptions
            {
                // This environment's GPU composition path drops dirty rects —
                // overlapping MDI windows repainted in patches, drags lagged
                // and "vibrated" between positions. Software rendering draws
                // every frame completely. Set IMAGEGEN_RENDERER=glx to try
                // the GPU path again once Avalonia's compositor bug is fixed.
                RenderingMode = Environment.GetEnvironmentVariable("IMAGEGEN_RENDERER") == "glx"
                    ? [X11RenderingMode.Glx]
                    : [X11RenderingMode.Software]
            })
            .WithInterFont()
            .LogToTrace();
}