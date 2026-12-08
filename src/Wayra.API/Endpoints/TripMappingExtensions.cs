using Wayra.Domain.Contracts;
using Wayra.Domain.Models;

namespace Wayra.API.Endpoints;

internal static class TripMappingExtensions
{
    private static readonly ExpenseCategory[] AllCategories =
    [
        ExpenseCategory.Activity,
        ExpenseCategory.Meal,
        ExpenseCategory.Travel,
        ExpenseCategory.Lodging
    ];

    public static TripCardDto ToCardDto(this Trip trip, int eventCount, DateOnly today, decimal totalSpent = 0m)
    {
        var status = trip.EndDate < today
            ? "Completed"
            : trip.StartDate <= today
                ? "Active"
                : "Planning";

        var preview = trip.Notes.Length <= 80
            ? trip.Notes
            : string.Concat(trip.Notes.AsSpan(0, 77), "...");

        return new TripCardDto(
            trip.Id,
            trip.Name,
            trip.Destination,
            trip.StartDate,
            trip.EndDate,
            trip.Nights,
            eventCount,
            preview,
            status,
            trip.Budget,
            totalSpent);
    }

    public static TripDetailDto ToDetailDto(this Trip trip) => new(
        trip.Id,
        trip.Name,
        trip.Destination,
        trip.StartDate,
        trip.EndDate,
        trip.Nights,
        trip.Notes,
        trip.Budget);

    public static TripEventDto ToDto(this TripEvent ev) => new(
        ev.Id,
        ev.TripId,
        ev.EventDate,
        ev.StartMinute,
        ev.EndMinute,
        ev.Title,
        ev.Location,
        ev.Notes,
        ev.Category,
        ev.Cost,
        ev.LocationLatitude,
        ev.LocationLongitude,
        ev.LocationPlaceId);

    public static TripBudgetSummaryDto ToBudgetSummaryDto(this Trip trip, IReadOnlyList<TripEvent> events)
    {
        var categories = AllCategories
            .Select(category =>
            {
                var matching = events.Where(e => e.Category == category).ToList();
                var sum = matching.Sum(e => e.Cost);
                return new BudgetCategoryTotalDto(category, sum, matching.Count);
            })
            .OrderByDescending(c => c.TotalCost)
            .ThenBy(c => (int)c.Category)
            .ToList();

        var totalSpent = categories.Sum(c => c.TotalCost);

        return new TripBudgetSummaryDto(
            trip.Id,
            trip.Name,
            trip.Destination,
            trip.StartDate,
            trip.EndDate,
            trip.Nights,
            trip.Budget,
            totalSpent,
            categories);
    }
}
