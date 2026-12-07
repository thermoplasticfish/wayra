using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wayra.Domain.Contracts;
using Wayra.Domain.Models;
using Wayra.Domain.Validation;
using Wayra.Mobile.Services;

namespace Wayra.Mobile.ViewModels;

public sealed record ItineraryEventSummaryItem(string Title, string DateAndTime, string Location);

public sealed partial class ItineraryOverviewViewModel : ViewModelBase
{
    private readonly AppShellViewModel _shell;
    private readonly IWayraApiClient _api;
    private Guid? _featuredTripId;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFeaturedTrip))]
    private string? featuredDestination;

    [ObservableProperty]
    private string featuredDateRange = string.Empty;

    public ObservableCollection<ItineraryEventSummaryItem> UpcomingEvents { get; } = [];

    public ItineraryOverviewViewModel(AppShellViewModel shell, IWayraApiClient apiClient)
    {
        _shell = shell;
        _api = apiClient;
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasFeaturedTrip => !string.IsNullOrWhiteSpace(FeaturedDestination);
    public bool HasEvents => UpcomingEvents.Count > 0;

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var screen = await _api.GetItineraryOverviewAsync();
            UpcomingEvents.Clear();
            if (screen.FeaturedTrip is null)
            {
                _featuredTripId = null;
                FeaturedDestination = null;
                FeaturedDateRange = string.Empty;
            }
            else
            {
                _featuredTripId = screen.FeaturedTrip.Id;
                FeaturedDestination = screen.FeaturedTrip.Destination;
                FeaturedDateRange = $"{screen.FeaturedTrip.StartDate:MMM d} – {screen.FeaturedTrip.EndDate:MMM d, yyyy}";
                foreach (var ev in screen.Events.Take(10))
                {
                    var time = TimeFormatHelper.FormatRangeAmPm(ev.StartMinute, ev.EndMinute);
                    UpcomingEvents.Add(new ItineraryEventSummaryItem(ev.Title, $"{ev.EventDate:ddd, MMM d} · {time}", ev.Location));
                }
            }
            OnPropertyChanged(nameof(HasEvents));
        }
        catch (WayraApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void OpenFeaturedWorkspace()
    {
        if (_featuredTripId is not null)
        {
            _shell.OpenTripWorkspace(_featuredTripId.Value);
        }
    }
}

public sealed record TripBudgetOptionViewModel(
    Guid TripId,
    string DropdownLabel,
    TripBudgetSummaryDto Summary);

public sealed class BudgetCategoryRowViewModel
{
    public ExpenseCategory Category { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public decimal TotalCost { get; }
    public int ItemCount { get; }
    public string CostLabel { get; }

    public bool IsActivity => Category == ExpenseCategory.Activity;
    public bool IsMeal => Category == ExpenseCategory.Meal;
    public bool IsTravel => Category == ExpenseCategory.Travel;
    public bool IsLodging => Category == ExpenseCategory.Lodging;

    public BudgetCategoryRowViewModel(ExpenseCategory category, decimal totalCost, int itemCount, decimal tripBudget)
    {
        Category = category;
        TotalCost = totalCost;
        ItemCount = itemCount;
        Title = MoneyFormatHelper.GetCategoryPluralName(category);
        CostLabel = MoneyFormatHelper.FormatCurrency(totalCost);
        Subtitle = BuildSubtitle(category, totalCost, itemCount, tripBudget);
    }

    private static string BuildSubtitle(ExpenseCategory category, decimal totalCost, int itemCount, decimal tripBudget)
    {
        if (category is ExpenseCategory.Travel or ExpenseCategory.Lodging && totalCost <= 0m && itemCount == 0)
        {
            return "Coming soon";
        }

        if (itemCount == 0 && totalCost <= 0m)
        {
            return "No expenses yet";
        }

        var countPart = itemCount switch
        {
            0 => null,
            1 => "1 event",
            _ => $"{itemCount} events"
        };

        if (tripBudget > 0m && totalCost > 0m)
        {
            var pct = Math.Round(totalCost / tripBudget * 100m, 0);
            var pctPart = $"{pct.ToString("0", CultureInfo.InvariantCulture)}% of budget";
            return countPart is null ? pctPart : $"{countPart} · {pctPart}";
        }

        return countPart ?? "Tracked expense";
    }
}

public sealed partial class BudgetOverviewViewModel : ViewModelBase
{
    private static readonly ExpenseCategory[] AllCategories =
    [
        ExpenseCategory.Activity,
        ExpenseCategory.Meal,
        ExpenseCategory.Travel,
        ExpenseCategory.Lodging
    ];

    private readonly AppShellViewModel? _shell;
    private readonly IWayraApiClient _api;
    private Guid? _preferredTripId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(ShowBudgetContent))]
    private bool isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(ShowBudgetContent))]
    private string? errorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlannedTripsBadge))]
    private int plannedTripCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedTrip))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(ShowBudgetContent))]
    private TripBudgetOptionViewModel? selectedTrip;

    [ObservableProperty]
    private string totalBudgetLabel = "$0.00";

    [ObservableProperty]
    private string totalSpentLabel = "$0.00";

    [ObservableProperty]
    private string remainingSummaryLabel = "Set a budget";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWithinBudget))]
    private bool isOverBudget;

    [ObservableProperty]
    private string editBudgetButtonLabel = "Set budget";

    [ObservableProperty]
    private bool isEditingBudget;

    [ObservableProperty]
    private string editBudgetText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveBudgetButtonText))]
    private bool isSavingBudget;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBudgetEditError))]
    private string? budgetEditError;

    // Pie / Donut Chart Arc Bindings
    [ObservableProperty]
    private double activityStartAngle = -90;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowActivityArc))]
    private double activitySweepAngle;

    [ObservableProperty]
    private double mealStartAngle = -90;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMealArc))]
    private double mealSweepAngle;

    [ObservableProperty]
    private double travelStartAngle = -90;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTravelArc))]
    private double travelSweepAngle;

    [ObservableProperty]
    private double lodgingStartAngle = -90;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLodgingArc))]
    private double lodgingSweepAngle;

    public ObservableCollection<TripBudgetOptionViewModel> TripOptions { get; } = [];
    public ObservableCollection<BudgetCategoryRowViewModel> Categories { get; } = [];

    public BudgetOverviewViewModel(IWayraApiClient apiClient, AppShellViewModel? shell = null)
    {
        _api = apiClient;
        _shell = shell;
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasBudgetEditError => !string.IsNullOrWhiteSpace(BudgetEditError);
    public bool HasSelectedTrip => SelectedTrip is not null;
    public bool ShowEmptyState => !IsLoading && !HasError && SelectedTrip is null;
    public bool ShowBudgetContent => !IsLoading && !HasError && SelectedTrip is not null;
    public bool IsWithinBudget => !IsOverBudget;
    public string SaveBudgetButtonText => IsSavingBudget ? "Saving..." : "Save budget";
    public string PlannedTripsBadge => PlannedTripCount == 1 ? "1 Trip" : $"{PlannedTripCount} Trips";

    public bool ShowActivityArc => ActivitySweepAngle > 0.01;
    public bool ShowMealArc => MealSweepAngle > 0.01;
    public bool ShowTravelArc => TravelSweepAngle > 0.01;
    public bool ShowLodgingArc => LodgingSweepAngle > 0.01;

    public void SetPreferredTrip(Guid tripId)
    {
        _preferredTripId = tripId;
        var existing = TripOptions.FirstOrDefault(t => t.TripId == tripId);
        if (existing is not null)
        {
            SelectedTrip = existing;
        }
    }

    partial void OnSelectedTripChanged(TripBudgetOptionViewModel? value)
    {
        if (value is not null)
        {
            _preferredTripId = value.TripId;
        }

        IsEditingBudget = false;
        BudgetEditError = null;
        ApplySelectedTripSummary(value?.Summary);
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var screen = await _api.GetBudgetOverviewAsync();
            PlannedTripCount = screen.PlannedTripCount;

            TripOptions.Clear();
            foreach (var trip in screen.Trips)
            {
                var dateRange = trip.StartDate.Year == trip.EndDate.Year
                    ? $"{trip.StartDate.ToString("MMM d", CultureInfo.InvariantCulture)} – {trip.EndDate.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}"
                    : $"{trip.StartDate.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)} – {trip.EndDate.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
                var label = $"{trip.Destination} · {dateRange}";
                TripOptions.Add(new TripBudgetOptionViewModel(trip.TripId, label, trip));
            }

            var targetId = _preferredTripId ?? screen.DefaultTripId;
            var match = targetId is not null
                ? TripOptions.FirstOrDefault(t => t.TripId == targetId.Value)
                : null;

            SelectedTrip = match ?? TripOptions.FirstOrDefault();
            if (SelectedTrip is null)
            {
                ApplySelectedTripSummary(null);
            }
        }
        catch (WayraApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void BeginEditBudget()
    {
        if (SelectedTrip is null || IsSavingBudget) return;
        EditBudgetText = MoneyFormatHelper.FormatInputValue(SelectedTrip.Summary.Budget);
        BudgetEditError = null;
        IsEditingBudget = true;
    }

    [RelayCommand]
    private void CancelEditBudget()
    {
        if (IsSavingBudget) return;
        BudgetEditError = null;
        IsEditingBudget = false;
    }

    [RelayCommand]
    private async Task SaveBudgetAsync()
    {
        if (IsSavingBudget || SelectedTrip is null) return;

        var parsed = WayraValidation.ParseMoneyInput(EditBudgetText, "Budget");
        if (!parsed.IsValid)
        {
            BudgetEditError = parsed.ErrorMessage;
            return;
        }

        IsSavingBudget = true;
        BudgetEditError = null;
        try
        {
            var currentOption = SelectedTrip;
            var updatedTrip = await _api.UpdateTripBudgetAsync(
                currentOption.TripId,
                new UpdateTripBudgetRequest(parsed.Value));

            var updatedSummary = currentOption.Summary with { Budget = updatedTrip.Budget };
            var updatedOption = currentOption with { Summary = updatedSummary };

            var idx = TripOptions.IndexOf(currentOption);
            if (idx >= 0)
            {
                TripOptions[idx] = updatedOption;
            }

            SelectedTrip = updatedOption;
            IsEditingBudget = false;
        }
        catch (WayraApiException ex)
        {
            BudgetEditError = ex.Message;
        }
        finally
        {
            IsSavingBudget = false;
        }
    }

    [RelayCommand]
    private void CreateTrip()
    {
        _shell?.PushAddTrip();
    }

    private void ApplySelectedTripSummary(TripBudgetSummaryDto? summary)
    {
        Categories.Clear();
        ResetArcs();

        if (summary is null)
        {
            TotalBudgetLabel = "$0.00";
            TotalSpentLabel = "$0.00";
            RemainingSummaryLabel = "No trips yet";
            IsOverBudget = false;
            EditBudgetButtonLabel = "Set budget";
            return;
        }

        TotalBudgetLabel = MoneyFormatHelper.FormatCurrency(summary.Budget);
        TotalSpentLabel = MoneyFormatHelper.FormatCurrency(summary.TotalSpent);
        EditBudgetButtonLabel = summary.Budget > 0m ? "Edit budget" : "Set budget";

        if (summary.Budget <= 0m)
        {
            IsOverBudget = false;
            RemainingSummaryLabel = "No budget set";
        }
        else if (summary.TotalSpent > summary.Budget)
        {
            IsOverBudget = true;
            var over = summary.TotalSpent - summary.Budget;
            RemainingSummaryLabel = $"{MoneyFormatHelper.FormatCurrency(over)} over";
        }
        else
        {
            IsOverBudget = false;
            var left = summary.Budget - summary.TotalSpent;
            RemainingSummaryLabel = $"{MoneyFormatHelper.FormatCurrency(left)} left";
        }

        // Build all 4 categories and sort strictly from most to least money.
        var byCategory = summary.Categories.ToDictionary(c => c.Category);
        var sortedRows = AllCategories
            .Select(cat =>
            {
                var dto = byCategory.GetValueOrDefault(cat);
                return new BudgetCategoryRowViewModel(
                    cat,
                    dto?.TotalCost ?? 0m,
                    dto?.ItemCount ?? 0,
                    summary.Budget);
            })
            .OrderByDescending(r => r.TotalCost)
            .ThenBy(r => (int)r.Category)
            .ToList();

        foreach (var row in sortedRows)
        {
            Categories.Add(row);
        }

        // Compute pie chart angles: full 360° circle represents total budget (or total spent if over budget / unset).
        var pieCapacity = Math.Max(summary.Budget, summary.TotalSpent);
        var activeRows = sortedRows.Where(r => r.TotalCost > 0m).ToList();
        if (pieCapacity <= 0m || activeRows.Count == 0)
        {
            return;
        }

        var currentAngle = -90.0;
        var fillsFullCircle = summary.TotalSpent >= pieCapacity;

        for (var i = 0; i < activeRows.Count; i++)
        {
            var row = activeRows[i];
            var rawSweep = (double)(row.TotalCost / pieCapacity) * 360.0;
            var hasGapAfter = i < activeRows.Count - 1 || (fillsFullCircle && activeRows.Count > 1);
            var visualSweep = hasGapAfter && rawSweep > 3.5
                ? rawSweep - 2.0
                : Math.Max(0.8, rawSweep);

            SetArcForCategory(row.Category, currentAngle, visualSweep);
            currentAngle += rawSweep;
        }
    }

    private void ResetArcs()
    {
        ActivityStartAngle = -90;
        ActivitySweepAngle = 0;
        MealStartAngle = -90;
        MealSweepAngle = 0;
        TravelStartAngle = -90;
        TravelSweepAngle = 0;
        LodgingStartAngle = -90;
        LodgingSweepAngle = 0;
    }

    private void SetArcForCategory(ExpenseCategory category, double startAngle, double sweepAngle)
    {
        switch (category)
        {
            case ExpenseCategory.Activity:
                ActivityStartAngle = startAngle;
                ActivitySweepAngle = sweepAngle;
                break;
            case ExpenseCategory.Meal:
                MealStartAngle = startAngle;
                MealSweepAngle = sweepAngle;
                break;
            case ExpenseCategory.Travel:
                TravelStartAngle = startAngle;
                TravelSweepAngle = sweepAngle;
                break;
            case ExpenseCategory.Lodging:
                LodgingStartAngle = startAngle;
                LodgingSweepAngle = sweepAngle;
                break;
        }
    }
}
