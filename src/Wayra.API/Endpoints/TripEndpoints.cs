using System.Security.Claims;
using Wayra.API.Repositories;
using Wayra.API.Security;
using Wayra.Domain.Contracts;
using Wayra.Domain.Models;
using Wayra.Domain.Validation;

namespace Wayra.API.Endpoints;

public static class TripEndpoints
{
    public static RouteGroupBuilder MapTripEndpoints(this RouteGroupBuilder group)
    {
        group.RequireAuthorization();
        group.MapPost("/", CreateTripAsync);
        group.MapPut("/{tripId:guid}", UpdateTripAsync);
        group.MapPut("/{tripId:guid}/budget", UpdateTripBudgetAsync);
        group.MapDelete("/{tripId:guid}", DeleteTripAsync);
        group.MapPost("/{tripId:guid}/events", CreateEventAsync);
        group.MapPut("/{tripId:guid}/events/{eventId:guid}", UpdateEventAsync);
        group.MapDelete("/{tripId:guid}/events/{eventId:guid}", DeleteEventAsync);
        return group;
    }

    private static async Task<IResult> CreateTripAsync(
        CreateTripRequest request,
        ClaimsPrincipal principal,
        ITripRepository trips,
        CancellationToken cancellationToken)
    {
        var validation = WayraValidation.ValidateTrip(
            request.Name,
            request.Destination,
            request.StartDate,
            request.EndDate,
            request.Notes,
            request.Budget);
        if (!validation.IsValid)
        {
            return Results.BadRequest(new ApiErrorResponse(validation.ErrorCode!, validation.ErrorMessage!));
        }

        var userId = principal.GetRequiredUserId();
        var v = validation.Value!;
        var created = await trips.CreateAsync(new Trip
        {
            Id = Guid.NewGuid(),
            OwnerId = userId,
            Name = v.Name,
            Destination = v.Destination,
            StartDate = v.StartDate,
            EndDate = v.EndDate,
            Notes = v.Notes,
            Budget = v.Budget
        }, cancellationToken);

        return Results.Created($"/api/v1/screens/trips/{created.Id}/workspace", created.ToDetailDto());
    }

    private static async Task<IResult> UpdateTripAsync(
        Guid tripId,
        UpdateTripRequest request,
        ClaimsPrincipal principal,
        ITripRepository trips,
        CancellationToken cancellationToken)
    {
        var validation = WayraValidation.ValidateTrip(
            request.Name,
            request.Destination,
            request.StartDate,
            request.EndDate,
            request.Notes,
            request.Budget);
        if (!validation.IsValid)
        {
            return Results.BadRequest(new ApiErrorResponse(validation.ErrorCode!, validation.ErrorMessage!));
        }

        var userId = principal.GetRequiredUserId();
        var existing = await trips.GetOwnedAsync(userId, tripId, cancellationToken);
        if (existing is null)
        {
            return Results.NotFound(new ApiErrorResponse("trip_not_found", "Trip not found."));
        }

        var v = validation.Value!;
        var existingEvents = await trips.ListEventsAsync(tripId, cancellationToken);
        if (existingEvents.Any(e => e.EventDate < v.StartDate || e.EventDate > v.EndDate))
        {
            return Results.Conflict(new ApiErrorResponse(
                "events_out_of_range",
                "Move or delete events outside the trip dates before saving."));
        }

        var updated = await trips.UpdateOwnedAsync(existing with
        {
            Name = v.Name,
            Destination = v.Destination,
            StartDate = v.StartDate,
            EndDate = v.EndDate,
            Notes = v.Notes,
            Budget = v.Budget
        }, cancellationToken);

        return updated is null
            ? Results.NotFound(new ApiErrorResponse("trip_not_found", "Trip not found."))
            : Results.Ok(updated.ToDetailDto());
    }

    private static async Task<IResult> UpdateTripBudgetAsync(
        Guid tripId,
        UpdateTripBudgetRequest request,
        ClaimsPrincipal principal,
        ITripRepository trips,
        CancellationToken cancellationToken)
    {
        var validation = WayraValidation.ValidateTripBudget(request.Budget);
        if (!validation.IsValid)
        {
            return Results.BadRequest(new ApiErrorResponse(validation.ErrorCode!, validation.ErrorMessage!));
        }

        var userId = principal.GetRequiredUserId();
        var existing = await trips.GetOwnedAsync(userId, tripId, cancellationToken);
        if (existing is null)
        {
            return Results.NotFound(new ApiErrorResponse("trip_not_found", "Trip not found."));
        }

        var updated = await trips.UpdateOwnedAsync(existing with
        {
            Budget = validation.Value
        }, cancellationToken);

        return updated is null
            ? Results.NotFound(new ApiErrorResponse("trip_not_found", "Trip not found."))
            : Results.Ok(updated.ToDetailDto());
    }

    private static async Task<IResult> DeleteTripAsync(
        Guid tripId,
        ClaimsPrincipal principal,
        ITripRepository trips,
        CancellationToken cancellationToken)
    {
        var userId = principal.GetRequiredUserId();
        var deleted = await trips.DeleteOwnedAsync(userId, tripId, cancellationToken);
        return deleted
            ? Results.Ok(new { ok = true })
            : Results.NotFound(new ApiErrorResponse("trip_not_found", "Trip not found."));
    }

    private static async Task<IResult> CreateEventAsync(
        Guid tripId,
        UpsertTripEventRequest request,
        ClaimsPrincipal principal,
        ITripRepository trips,
        CancellationToken cancellationToken)
    {
        var userId = principal.GetRequiredUserId();
        var trip = await trips.GetOwnedAsync(userId, tripId, cancellationToken);
        if (trip is null)
        {
            return Results.NotFound(new ApiErrorResponse("trip_not_found", "Trip not found."));
        }

        var validation = WayraValidation.ValidateTripEvent(
            trip.StartDate,
            trip.EndDate,
            request.EventDate,
            request.StartMinute,
            request.EndMinute,
            request.Title,
            request.Location,
            request.Notes,
            request.Category,
            request.Cost,
            request.LocationLatitude,
            request.LocationLongitude,
            request.LocationPlaceId);

        if (!validation.IsValid)
        {
            return Results.BadRequest(new ApiErrorResponse(validation.ErrorCode!, validation.ErrorMessage!));
        }

        var v = validation.Value!;
        var created = await trips.CreateEventAsync(new TripEvent
        {
            Id = Guid.NewGuid(),
            TripId = tripId,
            EventDate = v.EventDate,
            StartMinute = v.StartMinute,
            EndMinute = v.EndMinute,
            Title = v.Title,
            Location = v.Location,
            LocationLatitude = v.LocationLatitude,
            LocationLongitude = v.LocationLongitude,
            LocationPlaceId = v.LocationPlaceId,
            Notes = v.Notes,
            Category = v.Category,
            Cost = v.Cost
        }, cancellationToken);

        return Results.Created($"/api/v1/trips/{tripId}/events/{created.Id}", created.ToDto());
    }

    private static async Task<IResult> UpdateEventAsync(
        Guid tripId,
        Guid eventId,
        UpsertTripEventRequest request,
        ClaimsPrincipal principal,
        ITripRepository trips,
        CancellationToken cancellationToken)
    {
        var userId = principal.GetRequiredUserId();
        var trip = await trips.GetOwnedAsync(userId, tripId, cancellationToken);
        if (trip is null)
        {
            return Results.NotFound(new ApiErrorResponse("trip_not_found", "Trip not found."));
        }

        var existingEvent = await trips.GetEventAsync(tripId, eventId, cancellationToken);
        if (existingEvent is null)
        {
            return Results.NotFound(new ApiErrorResponse("event_not_found", "Event not found."));
        }

        var validation = WayraValidation.ValidateTripEvent(
            trip.StartDate,
            trip.EndDate,
            request.EventDate,
            request.StartMinute,
            request.EndMinute,
            request.Title,
            request.Location,
            request.Notes,
            request.Category,
            request.Cost,
            request.LocationLatitude,
            request.LocationLongitude,
            request.LocationPlaceId);

        if (!validation.IsValid)
        {
            return Results.BadRequest(new ApiErrorResponse(validation.ErrorCode!, validation.ErrorMessage!));
        }

        var v = validation.Value!;
        var updated = await trips.UpdateEventAsync(existingEvent with
        {
            EventDate = v.EventDate,
            StartMinute = v.StartMinute,
            EndMinute = v.EndMinute,
            Title = v.Title,
            Location = v.Location,
            LocationLatitude = v.LocationLatitude,
            LocationLongitude = v.LocationLongitude,
            LocationPlaceId = v.LocationPlaceId,
            Notes = v.Notes,
            Category = v.Category,
            Cost = v.Cost
        }, cancellationToken);

        return updated is null
            ? Results.NotFound(new ApiErrorResponse("event_not_found", "Event not found."))
            : Results.Ok(updated.ToDto());
    }

    private static async Task<IResult> DeleteEventAsync(
        Guid tripId,
        Guid eventId,
        ClaimsPrincipal principal,
        ITripRepository trips,
        CancellationToken cancellationToken)
    {
        var userId = principal.GetRequiredUserId();
        var trip = await trips.GetOwnedAsync(userId, tripId, cancellationToken);
        if (trip is null)
        {
            return Results.NotFound(new ApiErrorResponse("trip_not_found", "Trip not found."));
        }

        var deleted = await trips.DeleteEventAsync(tripId, eventId, cancellationToken);
        return deleted
            ? Results.Ok(new { ok = true })
            : Results.NotFound(new ApiErrorResponse("event_not_found", "Event not found."));
    }
}
