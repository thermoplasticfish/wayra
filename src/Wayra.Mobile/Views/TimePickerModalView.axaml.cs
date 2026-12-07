using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Wayra.Mobile.ViewModels;

namespace Wayra.Mobile.Views;

public partial class TimePickerModalView : UserControl
{
    public TimePickerModalView()
    {
        InitializeComponent();
    }

    private void OnTimeFieldLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is TimePickerModalViewModel vm)
        {
            vm.NormalizeTexts();
        }
    }

    private void OnHourWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not TimePickerModalViewModel vm || Math.Abs(e.Delta.Y) < double.Epsilon)
        {
            return;
        }

        if (e.Delta.Y > 0)
        {
            vm.DecrementHourCommand.Execute(null);
        }
        else
        {
            vm.IncrementHourCommand.Execute(null);
        }

        e.Handled = true;
    }

    private void OnMinuteWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not TimePickerModalViewModel vm || Math.Abs(e.Delta.Y) < double.Epsilon)
        {
            return;
        }

        if (e.Delta.Y > 0)
        {
            vm.DecrementMinuteCommand.Execute(null);
        }
        else
        {
            vm.IncrementMinuteCommand.Execute(null);
        }

        e.Handled = true;
    }
}
