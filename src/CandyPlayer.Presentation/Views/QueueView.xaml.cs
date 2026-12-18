using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CandyPlayer;

namespace CandyPlayer.Views;

public partial class QueueView : UserControl
{
    private Point _start;

    public QueueView() => InitializeComponent();

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || sender is not ListBox list || list.SelectedItem is not QueueRow)
            return;
        var position = e.GetPosition(list);
        if (Math.Abs(position.X - _start.X) + Math.Abs(position.Y - _start.Y) < 8)
        {
            _start = position;
            return;
        }
        if (list.SelectedItem is QueueRow row)
            DragDrop.DoDragDrop(list, row, DragDropEffects.Move);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(QueueRow)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (DataContext is not QueueViewModel model || sender is not ListBox list)
            return;
        if (e.Data.GetData(typeof(QueueRow)) is not QueueRow source)
            return;
        var element = list.InputHitTest(e.GetPosition(list)) as DependencyObject;
        while (element is not null && element is not ListBoxItem)
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        if (element is ListBoxItem item && item.DataContext is QueueRow target && source.Index != target.Index)
            model.MoveQueue(source.Index, target.Index);
    }
}
