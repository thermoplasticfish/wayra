using Wayra.Domain.Models;

namespace Wayra.Domain.Contracts;

public sealed record AppShellScreenDto(
    UserProfileDto User,
    int TripCount,
    TripCardDto? NextTrip,
    IReadOnlyList<NotificationItemDto> Notifications);

public sealed record NotificationItemDto(
    string Id,
    string Title,
    string Body,
    string Badge);

public sealed record TripsScreenDto(
    string Greeting,
    IReadOnlyList<TripCardDto> Trips);

public sealed record TripCardDto(
    Guid Id,
    string Name,
    string Destination,
    DateOnly StartDate,
    DateOnly EndDate,
    int Nights,
    int EventCount,
    string NotesPreview,
    string StatusBadge,
    decimal Budget = 0m,
    decimal TotalSpent = 0m);

public sealed record TripDetailDto(
    Guid Id,
    string Name,
    string Destination,
    DateOnly StartDate,
    DateOnly EndDate,
    int Nights,
    string Notes,
    decimal Budget = 0m);

public sealed record TripEventDto(
    Guid Id,
    Guid TripId,
    DateOnly EventDate,
    int StartMinute,
    int EndMinute,
    string Title,
    string Location,
    string Notes,
    ExpenseCategory Category = ExpenseCategory.Activity,
    decimal Cost = 0m,
    double? LocationLatitude = null,
    double? LocationLongitude = null,
    string? LocationPlaceId = null);

public sealed record TripWorkspaceScreenDto(
    TripDetailDto Trip,
    IReadOnlyList<TripEventDto> Events,
    IReadOnlyList<TripEventDto> OutOfRangeEvents);

public sealed record ItineraryOverviewScreenDto(
    TripDetailDto? FeaturedTrip,
    IReadOnlyList<TripEventDto> Events);

public sealed record BudgetCategoryTotalDto(
    ExpenseCategory Category,
    decimal TotalCost,
    int ItemCount);

public sealed record TripBudgetSummaryDto(
    Guid TripId,
    string Name,
    string Destination,
    DateOnly StartDate,
    DateOnly EndDate,
    int Nights,
    decimal Budget,
    decimal TotalSpent,
    IReadOnlyList<BudgetCategoryTotalDto> Categories);

public sealed record BudgetOverviewScreenDto(
    int PlannedTripCount,
    Guid? DefaultTripId,
    IReadOnlyList<TripBudgetSummaryDto> Trips);
