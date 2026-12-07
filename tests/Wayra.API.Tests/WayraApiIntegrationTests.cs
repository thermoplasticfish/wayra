using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Wayra.Domain.Contracts;
using Wayra.Domain.Models;
using Xunit;

namespace Wayra.API.Tests;

public sealed class WayraApiIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public WayraApiIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task AuthFlow_SupportsRegisterLoginRefreshRotation_AndLogoutRevocation()
    {
        using var client = _factory.CreateClient();
        var email = $"user-{Guid.NewGuid():N}@wayra.test";
        const string password = "StrongPassword123!";

        var regResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, password));
        Assert.Equal(HttpStatusCode.Created, regResponse.StatusCode);
        var regSession = await regResponse.Content.ReadFromJsonAsync<AuthSessionResponse>();
        Assert.NotNull(regSession);

        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var loginSession = await loginResponse.Content.ReadFromJsonAsync<AuthSessionResponse>();
        Assert.NotNull(loginSession);

        // Refresh rotates single-use refresh token.
        var refreshResponse = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(loginSession.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);
        var rotated = await refreshResponse.Content.ReadFromJsonAsync<AuthSessionResponse>();
        Assert.NotNull(rotated);
        Assert.NotEqual(loginSession.RefreshToken, rotated.RefreshToken);

        // Reusing old refresh token must fail with 401.
        var replayRefresh = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(loginSession.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, replayRefresh.StatusCode);

        // Logout revokes remaining refresh sessions.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rotated.AccessToken);
        var logoutResponse = await client.PostAsync("/api/v1/auth/logout", content: null);
        Assert.Equal(HttpStatusCode.OK, logoutResponse.StatusCode);

        var afterLogoutRefresh = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(rotated.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogoutRefresh.StatusCode);
    }

    [Fact]
    public async Task ScreenEndpoints_AndTwoAccountIsolation_ProtectOwnerTripsAndEvents()
    {
        using var clientA = _factory.CreateClient();
        using var clientB = _factory.CreateClient();

        var sessionA = await RegisterAndAuthenticateAsync(clientA);
        var sessionB = await RegisterAndAuthenticateAsync(clientB);
        Assert.NotEqual(sessionA.User.Id, sessionB.User.Id);

        // User A creates a trip and an event.
        var createTripRes = await clientA.PostAsJsonAsync("/api/v1/trips", new CreateTripRequest(
            "Portugal Escape",
            "Lisbon",
            new DateOnly(2026, 9, 10),
            new DateOnly(2026, 9, 14),
            "Tram 28 and pasteis"));
        Assert.Equal(HttpStatusCode.Created, createTripRes.StatusCode);
        var trip = await createTripRes.Content.ReadFromJsonAsync<TripDetailDto>();
        Assert.NotNull(trip);
        Assert.Equal("Portugal Escape", trip.Name);

        var createEventRes = await clientA.PostAsJsonAsync($"/api/v1/trips/{trip.Id}/events", new UpsertTripEventRequest(
            new DateOnly(2026, 9, 12),
            540,
            660,
            "Alfama Walk",
            "Lisbon",
            "Morning stroll"));
        Assert.Equal(HttpStatusCode.Created, createEventRes.StatusCode);

        // Verify screen BFF endpoints for User A.
        var shellA = await clientA.GetFromJsonAsync<AppShellScreenDto>("/api/v1/screens/shell");
        Assert.NotNull(shellA);
        Assert.Equal(1, shellA.TripCount);

        var tripsA = await clientA.GetFromJsonAsync<TripsScreenDto>("/api/v1/screens/trips");
        Assert.NotNull(tripsA);
        Assert.Single(tripsA.Trips);
        Assert.Equal(1, tripsA.Trips[0].EventCount);

        var workspaceA = await clientA.GetFromJsonAsync<TripWorkspaceScreenDto>($"/api/v1/screens/trips/{trip.Id}/workspace");
        Assert.NotNull(workspaceA);
        Assert.Single(workspaceA.Events);

        var itineraryA = await clientA.GetFromJsonAsync<ItineraryOverviewScreenDto>("/api/v1/screens/itinerary");
        Assert.NotNull(itineraryA);
        Assert.Equal("Portugal Escape", itineraryA.FeaturedTrip?.Name);
        Assert.Equal("Lisbon", itineraryA.FeaturedTrip?.Destination);

        var budgetA = await clientA.GetFromJsonAsync<BudgetOverviewScreenDto>("/api/v1/screens/budget");
        Assert.NotNull(budgetA);
        Assert.Equal(1, budgetA.PlannedTripCount);

        // User B must never see or mutate User A's trip or events (returns 404).
        var tripsB = await clientB.GetFromJsonAsync<TripsScreenDto>("/api/v1/screens/trips");
        Assert.NotNull(tripsB);
        Assert.Empty(tripsB.Trips);

        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/api/v1/screens/trips/{trip.Id}/workspace")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.PutAsJsonAsync($"/api/v1/trips/{trip.Id}", new UpdateTripRequest(
            "Hijacked Name",
            "Hijacked",
            new DateOnly(2026, 9, 10),
            new DateOnly(2026, 9, 14),
            ""))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.DeleteAsync($"/api/v1/trips/{trip.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.PostAsJsonAsync($"/api/v1/trips/{trip.Id}/events", new UpsertTripEventRequest(
            new DateOnly(2026, 9, 11),
            600,
            660,
            "Blocked",
            "",
            ""))).StatusCode);
    }

    [Fact]
    public async Task UpdateTrip_RejectsShrinkingDatesWhenEventFallsOutside_WithoutDeletingEvent()
    {
        using var client = _factory.CreateClient();
        await RegisterAndAuthenticateAsync(client);

        var createTripRes = await client.PostAsJsonAsync("/api/v1/trips", new CreateTripRequest(
            "Autumn Foliage",
            "Kyoto",
            new DateOnly(2026, 10, 1),
            new DateOnly(2026, 10, 5),
            "Autumn foliage"));
        var trip = await createTripRes.Content.ReadFromJsonAsync<TripDetailDto>();
        Assert.NotNull(trip);

        var evRes = await client.PostAsJsonAsync($"/api/v1/trips/{trip.Id}/events", new UpsertTripEventRequest(
            new DateOnly(2026, 10, 5),
            600,
            720,
            "Arashiyama",
            "Kyoto",
            ""));
        Assert.Equal(HttpStatusCode.Created, evRes.StatusCode);

        var shrinkRes = await client.PutAsJsonAsync($"/api/v1/trips/{trip.Id}", new UpdateTripRequest(
            "Autumn Foliage",
            "Kyoto",
            new DateOnly(2026, 10, 1),
            new DateOnly(2026, 10, 3),
            "Autumn foliage"));
        Assert.Equal(HttpStatusCode.Conflict, shrinkRes.StatusCode);

        var err = await shrinkRes.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal("events_out_of_range", err?.Code);

        // Event must remain intact.
        var workspace = await client.GetFromJsonAsync<TripWorkspaceScreenDto>($"/api/v1/screens/trips/{trip.Id}/workspace");
        Assert.NotNull(workspace);
        Assert.Single(workspace.Events);
        Assert.Equal(new DateOnly(2026, 10, 5), workspace.Events[0].EventDate);
    }

    [Fact]
    public async Task BudgetingFlow_AggregatesEventCostsByCategory_SortsHighToLow_AndUpdatesBudgetWithOwnerIsolation()
    {
        using var clientA = _factory.CreateClient();
        using var clientB = _factory.CreateClient();

        await RegisterAndAuthenticateAsync(clientA);
        await RegisterAndAuthenticateAsync(clientB);

        // Create trip with initial budget of $1,500.
        var createRes = await clientA.PostAsJsonAsync("/api/v1/trips", new CreateTripRequest(
            "Family vacation",
            "Tokyo",
            new DateOnly(2026, 11, 1),
            new DateOnly(2026, 11, 5),
            "Food & sights",
            1500m));
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var trip = await createRes.Content.ReadFromJsonAsync<TripDetailDto>();
        Assert.NotNull(trip);
        Assert.Equal(1500m, trip.Budget);

        // Add Meal ($120 + $45 = $165) and Activity ($80) events.
        var meal1 = await clientA.PostAsJsonAsync($"/api/v1/trips/{trip.Id}/events", new UpsertTripEventRequest(
            new DateOnly(2026, 11, 1), 1140, 1260, "Omakase Dinner", "Ginza", "", ExpenseCategory.Meal, 120m));
        Assert.Equal(HttpStatusCode.Created, meal1.StatusCode);

        var meal2 = await clientA.PostAsJsonAsync($"/api/v1/trips/{trip.Id}/events", new UpsertTripEventRequest(
            new DateOnly(2026, 11, 2), 720, 780, "Tsukiji Lunch", "Tsukiji", "", ExpenseCategory.Meal, 45m));
        Assert.Equal(HttpStatusCode.Created, meal2.StatusCode);

        var activity1 = await clientA.PostAsJsonAsync($"/api/v1/trips/{trip.Id}/events", new UpsertTripEventRequest(
            new DateOnly(2026, 11, 2), 900, 1020, "teamLab Planets", "Toyosu", "", ExpenseCategory.Activity, 80m));
        Assert.Equal(HttpStatusCode.Created, activity1.StatusCode);

        // Reject Travel category on event endpoint.
        var invalidCategoryRes = await clientA.PostAsJsonAsync($"/api/v1/trips/{trip.Id}/events", new UpsertTripEventRequest(
            new DateOnly(2026, 11, 2), 600, 660, "Shinkansen", "", "", ExpenseCategory.Travel, 130m));
        Assert.Equal(HttpStatusCode.BadRequest, invalidCategoryRes.StatusCode);

        // Fetch budget overview screen BFF payload.
        var budgetScreen = await clientA.GetFromJsonAsync<BudgetOverviewScreenDto>("/api/v1/screens/budget");
        Assert.NotNull(budgetScreen);
        Assert.Equal(1, budgetScreen.PlannedTripCount);
        Assert.Equal(trip.Id, budgetScreen.DefaultTripId);
        var summary = Assert.Single(budgetScreen.Trips);
        Assert.Equal(1500m, summary.Budget);
        Assert.Equal(245m, summary.TotalSpent);
        Assert.Equal(4, summary.Categories.Count);

        // Categories must be sorted strictly from most to least money, including Travel and Lodging at $0.
        Assert.Equal(ExpenseCategory.Meal, summary.Categories[0].Category);
        Assert.Equal(165m, summary.Categories[0].TotalCost);
        Assert.Equal(2, summary.Categories[0].ItemCount);

        Assert.Equal(ExpenseCategory.Activity, summary.Categories[1].Category);
        Assert.Equal(80m, summary.Categories[1].TotalCost);
        Assert.Equal(1, summary.Categories[1].ItemCount);

        Assert.Contains(summary.Categories.Skip(2), c => c.Category == ExpenseCategory.Travel && c.TotalCost == 0m);
        Assert.Contains(summary.Categories.Skip(2), c => c.Category == ExpenseCategory.Lodging && c.TotalCost == 0m);

        // Update budget via dedicated endpoint.
        var updateBudgetRes = await clientA.PutAsJsonAsync($"/api/v1/trips/{trip.Id}/budget", new UpdateTripBudgetRequest(2000m));
        Assert.Equal(HttpStatusCode.OK, updateBudgetRes.StatusCode);
        var updatedTrip = await updateBudgetRes.Content.ReadFromJsonAsync<TripDetailDto>();
        Assert.Equal(2000m, updatedTrip?.Budget);

        // Another user cannot update User A's trip budget (404 anti-probing).
        var crossAccountRes = await clientB.PutAsJsonAsync($"/api/v1/trips/{trip.Id}/budget", new UpdateTripBudgetRequest(50m));
        Assert.Equal(HttpStatusCode.NotFound, crossAccountRes.StatusCode);
    }

    private static async Task<AuthSessionResponse> RegisterAndAuthenticateAsync(HttpClient client)
    {
        var email = $"traveler-{Guid.NewGuid():N}@wayra.test";
        var res = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Password123!"));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var session = await res.Content.ReadFromJsonAsync<AuthSessionResponse>();
        Assert.NotNull(session);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return session;
    }
}
