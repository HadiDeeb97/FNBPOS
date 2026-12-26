using System.Windows;
using System.Windows.Controls;
using UniPos.Desktop.Infrastructure;

namespace UniPos.Desktop.Views;

/// <summary>
/// The register page in the layout this PC uses: item cards for a touch screen, or the list for keyboard and mouse
/// (Settings → Screen). Only that one is built; after the setting changes the other takes its place the next time the
/// register is shown. Not a UserControl: the window looks for the page's F-keys on the first one it finds, the layout itself.
/// </summary>
public sealed class RegisterView : ContentControl
{
    private bool? _touch;

    public RegisterView()
    {
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        ShowLayout();
        Loaded += (_, _) => ShowLayout();
    }

    private void ShowLayout()
    {
        var touch = LocalPreferences.Current.TouchRegister;
        if (_touch == touch) return;
        _touch = touch;
        Content = touch ? new SalesTouchView() : new SalesView();
    }
}
