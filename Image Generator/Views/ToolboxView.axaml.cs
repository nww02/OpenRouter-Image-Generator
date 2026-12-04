using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Image_Generator.ViewModels;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Views;

public partial class ToolboxView : UserControl
{
    public ToolboxView()
    {
        InitializeComponent();

        // Populate the font dropdown once the visual tree exists (needs the
        // platform FontManager). Items are family NAMES (strings) so the
        // SelectedItem binding to TextFontFamily matches by value.
        AttachedToVisualTree += (_, _) =>
            FontCombo.ItemsSource = FontManager.Current.SystemFonts.Select(f => f.Name).ToList();
    }

    private void OnFillSwatchTapped(object? sender, RoutedEventArgs e) =>
        (DataContext as ToolboxViewModel)?.SelectFillSwatchCommand.Execute(null);

    private void OnBorderSwatchTapped(object? sender, RoutedEventArgs e) =>
        (DataContext as ToolboxViewModel)?.SelectBorderSwatchCommand.Execute(null);

    private void OnTextFillSwatchTapped(object? sender, RoutedEventArgs e) =>
        (DataContext as ToolboxViewModel)?.SelectTextFillSwatchCommand.Execute(null);

    private void OnTextOutlineSwatchTapped(object? sender, RoutedEventArgs e) =>
        (DataContext as ToolboxViewModel)?.SelectTextOutlineSwatchCommand.Execute(null);

    // Double-click a swatch: open the colour picker focused on that swatch;
    // OK writes the picked colour through the shared sliders (Cancel = no-op).

    private void OnFillSwatchDoubleTapped(object? sender, TappedEventArgs e) =>
        _ = PickColourAsync(RectangleSwatch.Fill, textTool: false,
            (DataContext as ToolboxViewModel)?.RectangleFillColor ?? Colors.White);

    private void OnBorderSwatchDoubleTapped(object? sender, TappedEventArgs e) =>
        _ = PickColourAsync(RectangleSwatch.Border, textTool: false,
            (DataContext as ToolboxViewModel)?.RectangleBorderColor ?? Colors.White);

    private void OnTextFillSwatchDoubleTapped(object? sender, TappedEventArgs e) =>
        _ = PickColourAsync(RectangleSwatch.Fill, textTool: true,
            (DataContext as ToolboxViewModel)?.TextFillColor ?? Colors.White);

    private void OnTextOutlineSwatchDoubleTapped(object? sender, TappedEventArgs e) =>
        _ = PickColourAsync(RectangleSwatch.Border, textTool: true,
            (DataContext as ToolboxViewModel)?.TextOutlineColor ?? Colors.White);

    private async Task PickColourAsync(
        RectangleSwatch swatch, bool textTool, Color initial)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
            return;

        var dialog = new ColorPickerDialog();
        dialog.Initialize(initial);
        await dialog.ShowDialog(owner);

        if (dialog.Result is { } c)
            (DataContext as ToolboxViewModel)?.SetSwatchColor(swatch, c, textTool);
    }
}
