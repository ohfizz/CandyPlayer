using System.Windows;

namespace CandyPlayer;

public partial class MiniPlayerWindow : Window
{
    public MiniPlayerWindow() => InitializeComponent();

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
