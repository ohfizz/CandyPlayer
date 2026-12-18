using System.Windows;
using System.Windows.Controls;

namespace CandyPlayer.Views;

public partial class HomeView : UserControl
{
    private bool? _narrow;

    public HomeView() => InitializeComponent();

    private void HeroSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 860;
        if (_narrow == narrow)
            return;
        _narrow = narrow;
        Dispatcher.BeginInvoke(() => ApplyHero(narrow));
    }

    private void ApplyHero(bool narrow)
    {
        ContinueColumn.Width = new GridLength(narrow ? 1 : 2, GridUnitType.Star);
        HeroGap.Width = new GridLength(narrow ? 0 : 16);
        Grid.SetColumn(ContinueCard, 0);
        Grid.SetColumnSpan(ContinueCard, narrow ? 3 : 1);
        Grid.SetColumn(Stats, narrow ? 0 : 2);
        Grid.SetRow(Stats, narrow ? 1 : 0);
        Grid.SetColumnSpan(Stats, narrow ? 3 : 1);
        Stats.Margin = narrow ? new Thickness(0, 16, 0, 0) : new Thickness(0);
    }
}
