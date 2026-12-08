using Wayra.Domain.Models;

namespace Wayra.Domain.Contracts;

public sealed record CreateTripRequest(
    string Name,
    string Destination,
    DateOnly StartDate,
    DateOnly EndDate,
    string Notes,
    decimal Budget = 0m);

public sealed record UpdateTripRequest(
    string Name,
    string Destination,
    DateOnly StartDate,
    DateOnly EndDate,
    string Notes,
    decimal Budget = 0m);

public sealed record UpdateTripBudgetRequest(decimal Budget);

public sealed record UpsertTripEventRequest(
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

public sealed record ApiErrorResponse(string Code, string Message);
