using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using DeejControl.ViewModels;

namespace DeejControl.Views;

public partial class MonitorPage : UserControl
{
    public MonitorPage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
                vm.LogEntries.CollectionChanged += (_, _) => ScrollToEnd();
        };
    }

    private void ScrollToEnd()
    {
        if (DataContext is MainViewModel { AutoScrollEnabled: true })
        {
            // Defer so the new item is laid out and Extent is up to date.
            Dispatcher.UIThread.Post(
                () => LogScroll.Offset = new Vector(LogScroll.Offset.X, LogScroll.Extent.Height),
                DispatcherPriority.Background);
        }
    }
}
