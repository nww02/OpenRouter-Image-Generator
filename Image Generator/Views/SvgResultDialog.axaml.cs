using System.IO;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Image_Generator.Views;

public partial class SvgResultDialog : Window
{
    public SvgResultDialog()
    {
        InitializeComponent();
    }

    /// <summary>Sets the SVG text shown in the editor.</summary>
    public void Initialize(string svgSource)
    {
        this.FindControl<TextBox>("SvgText")!.Text = svgSource;
    }

    private async void OnSaveClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save SVG",
            DefaultExtension = "svg",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("SVG Image") { Patterns = new[] { "*.svg" } }
            }
        });

        if (file is null) return;

        // Take the text from the editor — the user may have tweaked it.
        var text = this.FindControl<TextBox>("SvgText")!.Text ?? string.Empty;
        await File.WriteAllTextAsync(file.Path.LocalPath, text);
    }

    private void OnCloseClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => Close();
}
