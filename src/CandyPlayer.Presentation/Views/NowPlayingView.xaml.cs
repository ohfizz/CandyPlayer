using System.Windows.Controls.Primitives;

namespace CandyPlayer.Views;

public partial class NowPlayingView
{
    public NowPlayingView()
    {
        InitializeComponent();
        PanelSeek.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) =>
        {
            if (PanelSeek.DataContext is PlaybackBarViewModel player)
                player.UserSeeking = true;
        }));
        PanelSeek.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
        {
            if (PanelSeek.DataContext is PlaybackBarViewModel player)
            {
                player.UserSeeking = false;
                player.CommitSeek(PanelSeek.Value);
            }
        }));
        PanelSeek.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (PanelSeek.DataContext is PlaybackBarViewModel player && !player.UserSeeking)
                player.CommitSeek(PanelSeek.Value);
        };
    }
}
