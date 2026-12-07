using Wayra.Mobile.ViewModels;
using Xunit;

namespace Wayra.Mobile.Tests;

public sealed class CalendarSheetViewModelTests
{
    [Fact]
    public void RangeSelection_TwoTapFlow_SetsHeadlineBandsAndEndpointsCleanly()
    {
        DateOnly? savedStart = null;
        DateOnly? savedEnd = null;
        var vm = new CalendarSheetViewModel(
            CalendarSelectionMode.Range,
            initialStart: new DateOnly(2025, 4, 1),
            initialEnd: new DateOnly(2025, 4, 2),
            minDate: null,
            maxDate: null,
            onSaved: (s, e) =>
            {
                savedStart = s;
                savedEnd = e;
            },
            onCancelled: () => { });

        Assert.Equal(42, vm.DisplayedCells.Count);
        Assert.Equal("April 2025", vm.DisplayedMonthTitle);

        // Leading adjacent-month cells (e.g., Mar 30) are dimmed.
        Assert.False(vm.DisplayedCells[0].IsCurrentMonth);
        Assert.True(vm.DisplayedCells[0].IsDimmed);

        var apr10 = FindCell(vm, new DateOnly(2025, 4, 10));
        var apr15 = FindCell(vm, new DateOnly(2025, 4, 15));
        var apr20 = FindCell(vm, new DateOnly(2025, 4, 20));
        var apr21 = FindCell(vm, new DateOnly(2025, 4, 21));

        // 1st tap starts a fresh range on Apr 10.
        apr10.SelectDayCommand.Execute(apr10);
        Assert.Equal(new DateOnly(2025, 4, 10), vm.StartDate);
        Assert.Null(vm.EndDate);
        Assert.False(vm.CanSave);
        Assert.True(apr10.IsSelectedEndpoint);
        Assert.False(apr10.ShowRightHalfBand);
        Assert.Equal("Custom", vm.ActivePreset);

        // 2nd tap completes the range on Apr 20.
        apr20.SelectDayCommand.Execute(apr20);
        Assert.True(vm.CanSave);
        Assert.Equal("Apr 10 – 20", vm.HeadlineText);
        Assert.Equal("10 nights", vm.SubheadBadgeText);

        Assert.True(apr10.IsSelectedEndpoint);
        Assert.True(apr10.ShowRightHalfBand);
        Assert.False(apr10.ShowFullRangeBand);

        Assert.False(apr15.IsSelectedEndpoint);
        Assert.True(apr15.ShowFullRangeBand);

        Assert.True(apr20.IsSelectedEndpoint);
        Assert.True(apr20.ShowLeftHalfBand);
        Assert.False(apr20.ShowFullRangeBand);

        Assert.False(apr21.IsSelectedEndpoint);
        Assert.False(apr21.ShowFullRangeBand);

        vm.SaveCommand.Execute(null);
        Assert.Equal(new DateOnly(2025, 4, 10), savedStart);
        Assert.Equal(new DateOnly(2025, 4, 20), savedEnd);
    }

    [Fact]
    public void RangeSelection_PresetsAndMonthNavigation_UpdateDatesAndGridCleanly()
    {
        var vm = new CalendarSheetViewModel(
            CalendarSelectionMode.Range,
            initialStart: new DateOnly(2025, 8, 10),
            initialEnd: new DateOnly(2025, 8, 12),
            minDate: null,
            maxDate: null,
            onSaved: (_, _) => { },
            onCancelled: () => { });

        vm.ApplyPresetCommand.Execute("1W");
        Assert.True(vm.IsOneWeekPreset);
        Assert.Equal(new DateOnly(2025, 8, 10), vm.StartDate);
        Assert.Equal(new DateOnly(2025, 8, 17), vm.EndDate);
        Assert.Equal("7 nights", vm.SubheadBadgeText);

        vm.NextMonthCommand.Execute(null);
        Assert.Equal("September 2025", vm.DisplayedMonthTitle);

        vm.PreviousMonthCommand.Execute(null);
        Assert.Equal("August 2025", vm.DisplayedMonthTitle);
    }

    [Fact]
    public void RangeSelection_TappingEarlierDateOnSecondTap_ResetsStartDate()
    {
        var vm = new CalendarSheetViewModel(
            CalendarSelectionMode.Range,
            initialStart: new DateOnly(2025, 4, 1),
            initialEnd: new DateOnly(2025, 4, 5),
            minDate: null,
            maxDate: null,
            onSaved: (_, _) => { },
            onCancelled: () => { });

        var apr20 = FindCell(vm, new DateOnly(2025, 4, 20));
        var apr12 = FindCell(vm, new DateOnly(2025, 4, 12));

        apr20.SelectDayCommand.Execute(apr20);
        apr12.SelectDayCommand.Execute(apr12);

        Assert.Equal(new DateOnly(2025, 4, 12), vm.StartDate);
        Assert.Null(vm.EndDate);
        Assert.False(vm.CanSave);
    }

    [Fact]
    public void RangeSelection_SameDayTappedTwice_AllowsZeroNightTripWithNoBands()
    {
        var vm = new CalendarSheetViewModel(
            CalendarSelectionMode.Range,
            initialStart: new DateOnly(2025, 4, 1),
            initialEnd: new DateOnly(2025, 4, 5),
            minDate: null,
            maxDate: null,
            onSaved: (_, _) => { },
            onCancelled: () => { });

        var apr10 = FindCell(vm, new DateOnly(2025, 4, 10));
        apr10.SelectDayCommand.Execute(apr10);
        apr10.SelectDayCommand.Execute(apr10);

        Assert.True(vm.CanSave);
        Assert.Equal(new DateOnly(2025, 4, 10), vm.StartDate);
        Assert.Equal(new DateOnly(2025, 4, 10), vm.EndDate);
        Assert.Equal("Same-day trip", vm.SubheadBadgeText);
        Assert.True(apr10.IsSelectedEndpoint);
        Assert.False(apr10.ShowRightHalfBand);
        Assert.False(apr10.ShowLeftHalfBand);
    }

    [Fact]
    public void SingleDateMode_DisablesDatesOutsideTripBounds()
    {
        var tripStart = new DateOnly(2025, 4, 10);
        var tripEnd = new DateOnly(2025, 4, 15);
        var vm = new CalendarSheetViewModel(
            CalendarSelectionMode.SingleDate,
            initialStart: new DateOnly(2025, 4, 11),
            initialEnd: null,
            minDate: tripStart,
            maxDate: tripEnd,
            onSaved: (_, _) => { },
            onCancelled: () => { });

        var apr09 = FindCell(vm, new DateOnly(2025, 4, 9));
        var apr12 = FindCell(vm, new DateOnly(2025, 4, 12));
        var apr16 = FindCell(vm, new DateOnly(2025, 4, 16));

        Assert.False(apr09.IsSelectable);
        Assert.True(apr12.IsSelectable);
        Assert.False(apr16.IsSelectable);

        // Selecting an out-of-bounds cell leaves StartDate unchanged.
        apr09.SelectDayCommand.Execute(apr09);
        Assert.Equal(new DateOnly(2025, 4, 11), vm.StartDate);

        apr12.SelectDayCommand.Execute(apr12);
        Assert.Equal(new DateOnly(2025, 4, 12), vm.StartDate);
    }

    private static CalendarDayCellViewModel FindCell(CalendarSheetViewModel vm, DateOnly date)
    {
        return vm.DisplayedCells.First(c => c.Date == date);
    }
}
