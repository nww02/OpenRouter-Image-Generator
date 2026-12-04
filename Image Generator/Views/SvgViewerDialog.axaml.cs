using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Image_Generator.Views;

/// <summary>
/// Non-modal SVG preview window: renders the SVG vector-crisp filling the
/// window (the control scales with every resize), with Save (SaveFileDialog
/// → the raw .svg text) and Discard (close, keep nothing). Each conversion
/// opens its own window; the SVG is written to a temp file for the renderer
/// while Save offers the original text.
/// </summary>
public partial class SvgViewerDialog : Window
{
    private string _svg = string.Empty;
    private string? _tempPath;

    public SvgViewerDialog()
    {
        InitializeComponent();
        Background = new SolidColorBrush(Colors.LightGray);
        Closing += (_, _) => CleanupTempFile();
    }

    /// <summary>Loads SVG markup and shows the preview.</summary>
    public void Initialize(string svg)
    {
        _svg = svg;

        // The renderer loads from a path; give it a temp copy of the markup.
        // Match the markup's declared width/height when present so the
        // initial render has a sensible intrinsic size.
        try
        {
            _tempPath = Path.Combine(Path.GetTempPath(), $"svgpreview_{Guid.NewGuid():N}.svg");
            File.WriteAllText(_tempPath, svg);
            SvgHost.Path = _tempPath;
        }
        catch
        {
            // Preview is best-effort; Save/Discard still work without it.
        }
    }

    private async void OnSaveClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
            return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save SVG",
            DefaultExtension = "svg",
            SuggestedFileName = "image.svg",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("SVG Image") { Patterns = new[] { "*.svg" } }
            }
        });

        if (file is null)
            return;

        try
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(_svg);
        }
        catch (Exception ex)
        {
            await ShowErrorAsync($"Save failed: {ex.Message}");
        }
    }

    private Task ShowErrorAsync(string message)
    {
        System.Diagnostics.Debug.WriteLine($"[SvgViewerDialog] {message}");
        return Task.CompletedTask;
    }

    private void OnDiscardClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        => Close();

    private void CleanupTempFile()
    {
        if (_tempPath is not null && File.Exists(_tempPath))
        {
            try { File.Delete(_tempPath); } catch { /* best effort */ }
        }
        _tempPath = null;
    }
}
