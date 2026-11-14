using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Image_Generator.Views;

public partial class TimeoutDialog : Window
{
    public TimeoutDialog()
    {
        InitializeComponent();
    }

    public TimeoutDialog(string message) : this()
    {
        MessageText.Text = message;
    }

    private void OnKeepWaitingClick(object? sender, RoutedEventArgs e)
    {
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }
}