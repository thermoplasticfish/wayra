using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Wayra.Mobile.ViewModels;

namespace Wayra.Mobile.Views;

public partial class TripWorkspaceView : UserControl
{
    public TripWorkspaceView()
    {
        InitializeComponent();
    }

    private void OnDayNumberLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is TripWorkspaceViewModel vm)
        {
            vm.CommitDayNumberInput();
        }
    }

    private void OnDayNumberKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Return && DataContext is TripWorkspaceViewModel vm)
        {
            vm.CommitDayNumberInput();
            e.Handled = true;
        }
    }
}
