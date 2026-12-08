namespace Wayra.Domain.Models;

/// <summary>
/// Represents a scheduled itinerary event stored as a local calendar date and minutes since midnight.
/// </summary>
public sealed record TripEvent
{
    public required Guid Id { get; init; }
    public required Guid TripId { get; init; }
    public required DateOnly EventDate { get; init; }
    public required int StartMinute { get; init; }
    public required int EndMinute { get; init; }
    public required string Title { get; init; }
    public string Location { get; init; } = string.Empty;
    public double? LocationLatitude { get; init; }
    public double? LocationLongitude { get; init; }
    public string? LocationPlaceId { get; init; }
    public string Notes { get; init; } = string.Empty;
    public ExpenseCategory Category { get; init; } = ExpenseCategory.Activity;
    public decimal Cost { get; init; }
}
