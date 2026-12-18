using System.Windows.Controls;
using System.Windows.Input;
using CandyPlayer;

namespace CandyPlayer.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    private void CaptureKey(object sender, KeyEventArgs e)
    {
        if (DataContext is not SettingsViewModel model || sender is not TextBox box || box.Tag is not ShortcutRow row)
            return;
        e.Handled = true;
        model.CaptureShortcut(row, e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
    }
}
