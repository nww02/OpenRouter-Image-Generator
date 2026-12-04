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

        // Reflow the stamp picker when the toolbox pane changes width: the
        // view computes how many 52-px tiles fit and the VM regroups rows.
        StampList.SizeChanged += (_, e) =>
        {
            if (DataContext is ToolboxViewModel vm)
                vm.SetStampColumns(System.Math.Max(1, (int)(e.NewSize.Width / 56)));
        };

        // Populate the font dropdown once the visual tree exists (needs the
        // platform FontManager). Items are family NAMES (strings) so the
        // SelectedItem binding to TextFontFamily matches by value. The first
        // activation also picks a sensible default sans-serif (Arial or the
        // best available lookalike) when the VM still has its placeholder.
        AttachedToVisualTree += (_, _) =>
        {
            FontCombo.ItemsSource = FontManager.Current.SystemFonts.Select(f => f.Name).ToList();
            if (DataContext is ToolboxViewModel vm && vm.TextFontFamily is "Inter")
            {
                var names = FontManager.Current.SystemFonts.Select(f => f.Name).ToList();
                var preferred = new[] { "Arial", "Helvetica", "Liberation Sans",
                    "DejaVu Sans", "Segoe UI", "Roboto", "Noto Sans", "Ubuntu" };
                var pick = preferred.FirstOrDefault(names.Contains) ?? names.FirstOrDefault();
                if (pick is not null)
                    vm.TextFontFamily = pick;
            }
        };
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

    private void OnStampClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
            (DataContext as ToolboxViewModel)?.SelectStamp(path);
    }

    /// <summary>
    /// A search result was picked: the VM sets it as the selected stamp and
    /// switches the category dropdown; here we then scroll the main picker
    /// to the stamp's row (best-effort — nothing to scroll to if the file
    /// was deleted, but the stamp still places while the file exists).
    /// </summary>
    private void OnStampSearchSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not ToolboxViewModel vm
            || sender is not ListBox { SelectedItem: ToolboxViewModel.StampIndexEntry entry })
            return;

        // Deselect before anything else, and do the work OUTSIDE the
        // selection-changed event: SelectSearchStamp empties the results
        // collection, and touching a selection left mid-update (or pointing
        // at an index of an emptied list) throws ArgumentOutOfRange.
        StampSearchList.SelectedItem = null;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            vm.SelectSearchStamp(entry);

            var row = vm.StampRows.FirstOrDefault(r =>
                r.Items.Any(i => i.Path == entry.Path));
            if (row is not null)
                StampList.ScrollIntoView(row);
        });
    }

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
