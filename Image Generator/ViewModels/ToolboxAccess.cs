using Avalonia.Controls.ApplicationLifetimes;
using Avalonia;

namespace Image_Generator.ViewModels;

/// <summary>
/// Central access to the app-global toolbox state — the shared single point
/// for view code that needs the selected tool (the toolbox itself is
/// reachable from any view via the application lifetime).
/// </summary>
public static class ToolboxAccess
{
    public static ToolboxViewModel? Current =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
        && desktop.MainWindow?.DataContext is MainWindowViewModel mvm
            ? mvm.Toolbox
            : null;
}
