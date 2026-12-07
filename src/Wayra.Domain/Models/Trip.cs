namespace Wayra.Domain.Models;

/// <summary>
/// Represents a user-owned travel trip using calendar dates.
/// </summary>
public sealed record Trip
{
    public required Guid Id { get; init; }
    public required Guid OwnerId { get; init; }
    public required string Name { get; init; }
    public required string Destination { get; init; }
    public required DateOnly StartDate { get; init; }
    public required DateOnly EndDate { get; init; }
    public string Notes { get; init; } = string.Empty;
    public decimal Budget { get; init; }

    /// <summary>
    /// Number of nights computed from calendar days so DST transitions do not skew the count.
    /// </summary>
    public int Nights => EndDate.DayNumber - StartDate.DayNumber;

    /// <summary>
    /// Total inclusive calendar days covered by the trip.
    /// </summary>
    public int TotalDays => Nights + 1;
}
