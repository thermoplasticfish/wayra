using System.Security.Claims;
using Wayra.API.Repositories;
using Wayra.API.Security;
using Wayra.Domain.Contracts;

namespace Wayra.API.Endpoints;

public static class ScreenEndpoints
{
    public static RouteGroupBuilder MapScreenEndpoints(this RouteGroupBuilder group)
    {
        group.RequireAuthorization();
        group.MapGet("/shell", GetShellAsync);
        group.MapGet("/trips", GetTripsAsync);
        group.MapGet("/trips/{tripId:guid}/workspace", GetTripWorkspaceAsync);
        group.MapGet("/itinerary", GetItineraryOverviewAsync);
        group.MapGet("/budget", GetBudgetOverviewAsync);
        return group;
    }

    private static async Task<IResult> GetShellAsync(
        ClaimsPrincipal principal,
        IUserRepository users,
        ITripRepository trips,
        CancellationToken cancellationToken)
    {
        var userId = principal.GetRequiredUserId();
        var user = await users.FindByIdAsync(userId, cancellationToken);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        var userTrips = await trips.ListByOwnerAsync(userId, cancellationToken);
        var eventsByTrip = await trips.ListEventsByTripIdsAsync(userTrips.Select(t => t.Id), cancellationToken);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var nextTripModel = userTrips.FirstOrDefault(t => t.EndDate >= today) ?? userTrips.FirstOrDefault();
        TripCardDto? nextTrip = null;
        if (nextTripModel is not null)
        {
            var nextEvents = eventsByTrip.GetValueOrDefault(nextTripModel.Id) ?? [];
            nextTrip = nextTripModel.ToCardDto(nextEvents.Count, today, nextEvents.Sum(e => e.Cost));
        }

        var notifications = new List<NotificationItemDto>();
        if (nextTrip is not null)
        {
            notifications.Add(new NotificationItemDto(
                "upcoming-trip",
                $"Upcoming: {nextTrip.Name}",
                $"{nextTrip.Destination} · {nextTrip.StartDate:MMM d} – {nextTrip.EndDate:MMM d, yyyy} · {nextTrip.EventCount} planned event(s).",
                nextTrip.StatusBadge));
        }

        notifications.Add(new NotificationItemDto(
            "wayra-workspace",
            "Itinerary workspace ready",
            "Open any trip, choose a day, and press + Event to plan your itinerary.",
            "Tip"));

        return Results.Ok(new AppShellScreenDto(
            new UserProfileDto(user.Id, user.Email),
            userTrips.Count,
            nextTrip,
            notifications));
    }

    private static async Task<IResult> GetTripsAsync(
        ClaimsPrincipal principal,
        ITripRepository trips,
        CancellationToken cancellationToken)
    {
        var userId = principal.GetRequiredUserId();
        var userTrips = await trips.ListByOwnerAsync(userId, cancellationToken);
        var eventsByTrip = await trips.ListEventsByTripIdsAsync(userTrips.Select(t => t.Id), cancellationToken);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var cards = userTrips
            .Select(t =>
            {
                var evs = eventsByTrip.GetValueOrDefault(t.Id) ?? [];
                return t.ToCardDto(evs.Count, today, evs.Sum(e => e.Cost));
            })
            .ToList();

        var greeting = cards.Count switch
        {
            0 => "Ready to plan your first getaway?",
            1 => "1 trip on your horizon",
            _ => $"{cards.Count} trips on your horizon"
        };

        return Results.Ok(new TripsScreenDto(greeting, cards));
    }

    private static async Task<IResult> GetTripWorkspaceAsync(
        Guid tripId,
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

        var events = await trips.ListEventsAsync(tripId, cancellationToken);
        var eventDtos = events.Select(e => e.ToDto()).ToList();
        var outOfRange = eventDtos
            .Where(e => e.EventDate < trip.StartDate || e.EventDate > trip.EndDate)
            .ToList();

        return Results.Ok(new TripWorkspaceScreenDto(
            trip.ToDetailDto(),
            eventDtos,
            outOfRange));
    }

    private static async Task<IResult> GetItineraryOverviewAsync(
        ClaimsPrincipal principal,
        ITripRepository trips,
        CancellationToken cancellationToken)
    {
        var userId = principal.GetRequiredUserId();
        var userTrips = await trips.ListByOwnerAsync(userId, cancellationToken);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var featured = userTrips.FirstOrDefault(t => t.EndDate >= today) ?? userTrips.FirstOrDefault();

        if (featured is null)
        {
            return Results.Ok(new ItineraryOverviewScreenDto(null, []));
        }

        var events = await trips.ListEventsAsync(featured.Id, cancellationToken);
        return Results.Ok(new ItineraryOverviewScreenDto(
            featured.ToDetailDto(),
            events.Select(e => e.ToDto()).ToList()));
    }

    private static async Task<IResult> GetBudgetOverviewAsync(
        ClaimsPrincipal principal,
        ITripRepository trips,
        CancellationToken cancellationToken)
    {
        var userId = principal.GetRequiredUserId();
        var userTrips = await trips.ListByOwnerAsync(userId, cancellationToken);
        var eventsByTrip = await trips.ListEventsByTripIdsAsync(userTrips.Select(t => t.Id), cancellationToken);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var defaultTrip = userTrips.FirstOrDefault(t => t.EndDate >= today) ?? userTrips.FirstOrDefault();

        var summaries = userTrips
            .Select(t => t.ToBudgetSummaryDto(eventsByTrip.GetValueOrDefault(t.Id) ?? []))
            .ToList();

        return Results.Ok(new BudgetOverviewScreenDto(
            userTrips.Count,
            defaultTrip?.Id,
            summaries));
    }
}
