using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Image_Generator.Views;

/// <summary>
/// Modal colour picker. Initialize with the current colour; OK closes with
/// <see cref="Result"/> set (the caller reads it after ShowDialog), Cancel
/// closes with Result null — only OK copies the picked colour into the
/// sliders.
/// </summary>
public partial class ColorPickerDialog : Window
{
    /// <summary>The picked colour, or null when cancelled.</summary>
    public Color? Result { get; private set; }

    public ColorPickerDialog()
    {
        InitializeComponent();
    }

    public void Initialize(Color initial) => Picker.Color = initial;

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        Result = Picker.Color;
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();
}
