using System.Windows;
using System.Windows.Controls;
using CandyPlayer.Domain.Library;

namespace CandyPlayer;

public interface IUserDialogs
{
    string[]? PickAudioFiles();
    string? PickFolder();
    string? Prompt(string title, string label, string initial);
    bool Confirm(string title, string message);
    void Notify(string title, string message);
    Playlist? PickPlaylist(IReadOnlyList<Playlist> playlists);
}

public sealed class UserDialogs : IUserDialogs
{
    public string[]? PickAudioFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Open audio files",
            Filter = "Audio|*.mp3;*.wav;*.flac;*.aac;*.m4a;*.ogg;*.opus;*.wma;*.alac;*.aiff;*.aif|All files|*.*",
            Multiselect = true
        };
        return dialog.ShowDialog() == true ? dialog.FileNames : null;
    }

    public string? PickFolder()
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Choose a music folder",
            UseDescriptionForTitle = true
        };
        return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dialog.SelectedPath : null;
    }

    public string? Prompt(string title, string label, string initial)
    {
        var box = new TextBox { Text = initial, Margin = new Thickness(0, 8, 0, 0), Style = (Style)System.Windows.Application.Current.FindResource("SearchBox") };
        if (!Show(title, label, box, out var accepted) || !accepted)
            return null;
        return box.Text;
    }

    public bool Confirm(string title, string message)
    {
        Show(title, message, null, out var accepted);
        return accepted;
    }

    public void Notify(string title, string message) => Show(title, message, null, out _, confirm: false);

    public Playlist? PickPlaylist(IReadOnlyList<Playlist> playlists)
    {
        if (playlists.Count == 0)
        {
            Notify("Playlists", "Create a playlist first.");
            return null;
        }

        var list = new ListBox { ItemsSource = playlists, DisplayMemberPath = "Name", Height = 180, Margin = new Thickness(0, 8, 0, 0) };
        if (!Show("Add to playlist", "Choose a playlist", list, out var accepted) || !accepted)
            return null;
        return list.SelectedItem as Playlist;
    }

    private static bool Show(string title, string message, UIElement? extra, out bool accepted, bool confirm = true)
    {
        accepted = false;
        var window = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Background = (System.Windows.Media.Brush)System.Windows.Application.Current.FindResource("Brush.Elevated"),
            Foreground = (System.Windows.Media.Brush)System.Windows.Application.Current.FindResource("Brush.Text"),
            Owner = System.Windows.Application.Current.MainWindow
        };
        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold });
        root.Children.Add(new TextBlock { Text = message, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = (System.Windows.Media.Brush)System.Windows.Application.Current.FindResource("Brush.Secondary") });
        if (extra is not null)
            root.Children.Add(extra);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var confirmed = false;
        var ok = new Button { Content = confirm ? "OK" : "Close", Style = (Style)System.Windows.Application.Current.FindResource("PrimaryButton"), Margin = new Thickness(8, 0, 0, 0), IsDefault = true };
        ok.Click += (_, _) => { confirmed = true; window.DialogResult = true; };
        buttons.Children.Add(ok);
        if (confirm)
        {
            var cancel = new Button { Content = "Cancel", Style = (Style)System.Windows.Application.Current.FindResource("SecondaryButton"), IsCancel = true };
            buttons.Children.Add(cancel);
        }
        root.Children.Add(buttons);
        window.Content = root;
        var result = window.ShowDialog() == true;
        accepted = confirmed && result;
        return result;
    }
}
