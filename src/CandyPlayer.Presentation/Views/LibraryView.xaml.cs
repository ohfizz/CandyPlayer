using System.Windows.Controls;
using System.Windows.Input;
using CandyPlayer.Domain.Library;
using Vm = CandyPlayer.LibraryViewModel;

namespace CandyPlayer.Views;

public partial class LibraryView : UserControl
{
    public LibraryView() => InitializeComponent();

    private Vm? Model => DataContext as Vm;

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox { SelectedItem: Track track })
            Model?.PlayCommand.Execute(track);
    }

    private Track? MenuTrack(object sender)
    {
        if (sender is not MenuItem item || item.Parent is not ContextMenu menu || menu.PlacementTarget is not ListBox list)
            return null;
        return list.SelectedItem as Track;
    }

    private void PlayClick(object sender, System.Windows.RoutedEventArgs e) => Model?.PlayCommand.Execute(MenuTrack(sender));
    private void QueueClick(object sender, System.Windows.RoutedEventArgs e) => Model?.EnqueueCommand.Execute(MenuTrack(sender));
    private void PlaylistClick(object sender, System.Windows.RoutedEventArgs e) => Model?.AddToPlaylistCommand.Execute(MenuTrack(sender));
    private void FolderClick(object sender, System.Windows.RoutedEventArgs e) => Model?.ShowInFolderCommand.Execute(MenuTrack(sender));
    private void RemoveClick(object sender, System.Windows.RoutedEventArgs e) => Model?.RemoveCommand.Execute(MenuTrack(sender));
}
