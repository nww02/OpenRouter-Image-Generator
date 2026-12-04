using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Image_Generator.Views;

/// <summary>
/// Modal colour picker with the picker controls INLINE (spectrum, hue and
/// alpha sliders, hex box and a live swatch) — nothing hidden behind a
/// dropdown. Initialize with the current colour; OK closes with
/// <see cref="Result"/> set, Cancel closes with Result null.
/// </summary>
public partial class ColorPickerDialog : Window
{
    /// <summary>The picked colour, or null when cancelled.</summary>
    public Color? Result { get; private set; }

    private bool _syncing;

    public ColorPickerDialog()
    {
        InitializeComponent();

        // Spectrum ↔ sliders: keep every control on the same colour, and the
        // hex box + swatch follow. (ColorSlider is one-way-out here, so the
        // spectrum is the single source of truth.)
        Spectrum.ColorChanged += (_, _) => OnColourChanged(Spectrum.Color);
        HueSlider.ColorChanged += (_, _) => OnColourChanged(HueSlider.Color);
        AlphaSlider.ColorChanged += (_, _) => OnColourChanged(AlphaSlider.Color);

        // Hex box commits on Enter; live swatch the whole time.
        HexBox.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
                TryApplyHex();
        };
    }

    public void Initialize(Color initial) => OnColourChanged(initial);

    private void OnColourChanged(Color c)
    {
        if (_syncing)
            return;
        _syncing = true;
        try
        {
            Spectrum.Color = c;
            HueSlider.Color = c;
            AlphaSlider.Color = c;
            HexBox.Text = $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
            Swatch.Background = new SolidColorBrush(c);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void TryApplyHex()
    {
        try
        {
            OnColourChanged(Color.Parse(HexBox.Text.Trim()));
        }
        catch (Exception)
        {
            // Invalid input — ignore, the text resets on next colour change.
        }
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        Result = Spectrum.Color;
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();
}
