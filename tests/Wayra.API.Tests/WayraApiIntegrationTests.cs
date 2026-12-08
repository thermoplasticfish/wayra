using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wayra.API.Maps;
using Wayra.API.Repositories;
using Wayra.Domain.Contracts;
using Wayra.Domain.Models;
using Xunit;

namespace Wayra.API.Tests;

public sealed class IsolatedWayraApiFactory : WebApplicationFactory<Program>
{
    private readonly bool _ownsDirectory;

    public string DataDirectory { get; }

    public IsolatedWayraApiFactory()
        : this(Path.Combine(Path.GetTempPath(), $"wayra-api-tests-{Guid.NewGuid():N}"), ownsDirectory: true)
    {
    }

    internal IsolatedWayraApiFactory(string dataDirectory, bool ownsDirectory = false)
    {
        DataDirectory = dataDirectory;
        _ownsDirectory = ownsDirectory;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{WayraStorageOptions.SectionName}:{nameof(WayraStorageOptions.DataDirectory)}"] = DataDirectory,
                [$"{WayraStorageOptions.SectionName}:{nameof(WayraStorageOptions.SeedDefaultAccount)}"] = "true"
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && _ownsDirectory && Directory.Exists(DataDirectory))
        {
            try { Directory.Delete(DataDirectory, recursive: true); } catch { /* Best-effort temp cleanup */ }
        }
    }
}

public sealed class WayraApiIntegrationTests : IClassFixture<IsolatedWayraApiFactory>
{
    private readonly IsolatedWayraApiFactory _factory;

    public WayraApiIntegrationTests(IsolatedWayraApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task DefaultDevAccount_IsSeededOnStartup_CanSignInImmediately_AndHasSavedTripsFile()
    {
        using var client = _factory.CreateClient();

        var loginResponse = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("dev@wayra.com", "12345678"));
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var session = await loginResponse.Content.ReadFromJsonAsync<AuthSessionResponse>();
        Assert.NotNull(session);
        Assert.Equal("dev@wayra.com", session.User.Email);

        // Duplicate registration for the seeded default account must return 409 Conflict.
        var duplicateReg = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest("DEV@wayra.com", "12345678"));
        Assert.Equal(HttpStatusCode.Conflict, duplicateReg.StatusCode);

        // Verify accounts.json and per-account trips/{id}.json exist on disk without cleartext password.
        var accountsPath = Path.Combine(_factory.DataDirectory, "accounts.json");
        var devTripsPath = Path.Combine(_factory.DataDirectory, "trips", $"{session.User.Id:D}.json");
        Assert.True(File.Exists(accountsPath));
        Assert.True(File.Exists(devTripsPath));

        var accountsJson = await File.ReadAllTextAsync(accountsPath);
        Assert.Contains("dev@wayra.com", accountsJson);
        Assert.DoesNotContain("12345678", accountsJson);
    }

    [Fact]
    public async Task AccountsAndSavedTrips_PersistAcrossServerRestarts_InPerAccountTripFiles()
    {
        var sharedDataDir = Path.Combine(Path.GetTempPath(), $"wayra-persist-test-{Guid.NewGuid():N}");
        try
        {
            Guid devUserId;
            Guid customUserId;
            Guid devTripId;
            Guid customTripId;
            string customAccessToken;
            string customRefreshToken;

            await using (var server1 = new IsolatedWayraApiFactory(sharedDataDir))
            {
                using var devClient = server1.CreateClient();
                var devLogin = await devClient.PostAsJsonAsync(
                    "/api/v1/auth/login",
                    new LoginRequest("dev@wayra.com", "12345678"));
                Assert.Equal(HttpStatusCode.OK, devLogin.StatusCode);
                var devSession = (await devLogin.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
                devUserId = devSession.User.Id;
                devClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", devSession.AccessToken);

                var devTripRes = await devClient.PostAsJsonAsync("/api/v1/trips", new CreateTripRequest(
                    "Dev Retreat",
                    "Reykjavik",
                    new DateOnly(2026, 12, 10),
                    new DateOnly(2026, 12, 14),
                    "Northern lights",
                    1800m));
                Assert.Equal(HttpStatusCode.Created, devTripRes.StatusCode);
                devTripId = (await devTripRes.Content.ReadFromJsonAsync<TripDetailDto>())!.Id;

                var devEventRes = await devClient.PostAsJsonAsync($"/api/v1/trips/{devTripId}/events", new UpsertTripEventRequest(
                    new DateOnly(2026, 12, 11),
                    600,
                    720,
                    "Blue Lagoon",
                    "Grindavik",
                    "Bring towel",
                    ExpenseCategory.Activity,
                    95m));
                Assert.Equal(HttpStatusCode.Created, devEventRes.StatusCode);

                using var customClient = server1.CreateClient();
                var regRes = await customClient.PostAsJsonAsync(
                    "/api/v1/auth/register",
                    new RegisterRequest("saved.traveler@wayra.test", "TravelPass99!"));
                Assert.Equal(HttpStatusCode.Created, regRes.StatusCode);
                var customSession = (await regRes.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
                customUserId = customSession.User.Id;
                customAccessToken = customSession.AccessToken;
                customRefreshToken = customSession.RefreshToken;
                customClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customAccessToken);

                var customTripRes = await customClient.PostAsJsonAsync("/api/v1/trips", new CreateTripRequest(
                    "Andes Trek",
                    "Cusco",
                    new DateOnly(2027, 5, 1),
                    new DateOnly(2027, 5, 6),
                    "Acclimate first day",
                    2400m));
                Assert.Equal(HttpStatusCode.Created, customTripRes.StatusCode);
                customTripId = (await customTripRes.Content.ReadFromJsonAsync<TripDetailDto>())!.Id;
            }

            // Inspect per-account trip files directly on disk.
            var devTripsFile = Path.Combine(sharedDataDir, "trips", $"{devUserId:D}.json");
            var customTripsFile = Path.Combine(sharedDataDir, "trips", $"{customUserId:D}.json");
            Assert.True(File.Exists(devTripsFile));
            Assert.True(File.Exists(customTripsFile));

            using (var devDoc = JsonDocument.Parse(await File.ReadAllTextAsync(devTripsFile)))
            {
                Assert.Equal("dev@wayra.com", devDoc.RootElement.GetProperty("email").GetString());
                var tripsArray = devDoc.RootElement.GetProperty("trips");
                Assert.Equal(1, tripsArray.GetArrayLength());
                Assert.Equal("Dev Retreat", tripsArray[0].GetProperty("name").GetString());
                Assert.Equal(1, tripsArray[0].GetProperty("events").GetArrayLength());
            }

            // Start a second server instance against the same directory and verify accounts, sessions, and trips survive.
            await using (var server2 = new IsolatedWayraApiFactory(sharedDataDir))
            {
                using var resumedCustomClient = server2.CreateClient();
                resumedCustomClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customAccessToken);

                var customTrips = await resumedCustomClient.GetFromJsonAsync<TripsScreenDto>("/api/v1/screens/trips");
                Assert.NotNull(customTrips);
                var singleCustomTrip = Assert.Single(customTrips.Trips);
                Assert.Equal(customTripId, singleCustomTrip.Id);
                Assert.Equal("Andes Trek", singleCustomTrip.Name);

                // Refresh session also survives restart.
                var refreshRes = await resumedCustomClient.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(customRefreshToken));
                Assert.Equal(HttpStatusCode.OK, refreshRes.StatusCode);

                // Default account keeps the same user ID and saved trip + event after restart.
                using var devClient2 = server2.CreateClient();
                var devLogin2 = await devClient2.PostAsJsonAsync(
                    "/api/v1/auth/login",
                    new LoginRequest("dev@wayra.com", "12345678"));
                Assert.Equal(HttpStatusCode.OK, devLogin2.StatusCode);
                var devSession2 = (await devLogin2.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
                Assert.Equal(devUserId, devSession2.User.Id);

                devClient2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", devSession2.AccessToken);
                var devWorkspace = await devClient2.GetFromJsonAsync<TripWorkspaceScreenDto>($"/api/v1/screens/trips/{devTripId}/workspace");
                Assert.NotNull(devWorkspace);
                Assert.Equal("Dev Retreat", devWorkspace.Trip.Name);
                Assert.Equal(1800m, devWorkspace.Trip.Budget);
                var persistedEvent = Assert.Single(devWorkspace.Events);
                Assert.Equal("Blue Lagoon", persistedEvent.Title);
                Assert.Equal(95m, persistedEvent.Cost);
            }
        }
        finally
        {
            if (Directory.Exists(sharedDataDir))
            {
                try { Directory.Delete(sharedDataDir, recursive: true); } catch { /* Best-effort temp cleanup */ }
            }
        }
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

    [Fact]
    public async Task EventLocationCoordinatesAndPlaceId_PersistAcrossServerRestart()
    {
        var sharedDataDir = Path.Combine(Path.GetTempPath(), $"wayra-map-persist-{Guid.NewGuid():N}");
        try
        {
            Guid tripId;
            string accessToken;

            await using (var server1 = new IsolatedWayraApiFactory(sharedDataDir))
            {
                using var client = server1.CreateClient();
                var session = await RegisterAndAuthenticateAsync(client);
                accessToken = session.AccessToken;

                var tripRes = await client.PostAsJsonAsync("/api/v1/trips", new CreateTripRequest(
                    "Kyoto Sprint",
                    "Kyoto",
                    new DateOnly(2026, 10, 10),
                    new DateOnly(2026, 10, 12),
                    ""));
                Assert.Equal(HttpStatusCode.Created, tripRes.StatusCode);
                tripId = (await tripRes.Content.ReadFromJsonAsync<TripDetailDto>())!.Id;

                var eventRes = await client.PostAsJsonAsync($"/api/v1/trips/{tripId}/events", new UpsertTripEventRequest(
                    new DateOnly(2026, 10, 11),
                    540,
                    660,
                    "Fushimi Inari",
                    "Fushimi Inari Taisha, Kyoto, Japan",
                    "Arrive early",
                    ExpenseCategory.Activity,
                    0m,
                    34.967140,
                    135.772672,
                    "ChIJ_fushimi_inari"));
                Assert.Equal(HttpStatusCode.Created, eventRes.StatusCode);
                var createdEvent = await eventRes.Content.ReadFromJsonAsync<TripEventDto>();
                Assert.NotNull(createdEvent);
                Assert.Equal(34.967140, createdEvent!.LocationLatitude);
                Assert.Equal(135.772672, createdEvent.LocationLongitude);
                Assert.Equal("ChIJ_fushimi_inari", createdEvent.LocationPlaceId);
            }

            await using (var server2 = new IsolatedWayraApiFactory(sharedDataDir))
            {
                using var client2 = server2.CreateClient();
                client2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                var workspace = await client2.GetFromJsonAsync<TripWorkspaceScreenDto>($"/api/v1/screens/trips/{tripId}/workspace");
                Assert.NotNull(workspace);
                var ev = Assert.Single(workspace!.Events);
                Assert.Equal(34.967140, ev.LocationLatitude);
                Assert.Equal(135.772672, ev.LocationLongitude);
                Assert.Equal("ChIJ_fushimi_inari", ev.LocationPlaceId);
            }
        }
        finally
        {
            if (Directory.Exists(sharedDataDir))
            {
                try { Directory.Delete(sharedDataDir, recursive: true); } catch { /* Best-effort temp cleanup */ }
            }
        }
    }

    [Fact]
    public async Task MapProxyEndpoints_RequireAuth_ValidateInputs_AndSupportOsmFallbackAndGoogleMode()
    {
        // 1. OpenStreetMap fallback mode (no GoogleApiKey)
        var osmHandler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("photon.komoot.io/api", StringComparison.OrdinalIgnoreCase))
            {
                if (url.Contains("q=Kyoto", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonStringResponse("""
                    {
                      "features": [
                        {
                          "geometry": { "coordinates": [135.7681, 35.0116] },
                          "properties": { "name": "Kyoto", "country": "Japan" }
                        }
                      ]
                    }
                    """);
                }

                return JsonStringResponse("""
                {
                  "features": [
                    {
                      "geometry": { "coordinates": [135.772672, 34.967140] },
                      "properties": { "name": "Fushimi Inari Taisha", "city": "Kyoto", "country": "Japan" }
                    }
                  ]
                }
                """);
            }

            if (url.Contains("tile.openstreetmap.org/15/28741/12977.png", StringComparison.OrdinalIgnoreCase))
            {
                return BytesResponse([0x89, 0x50, 0x4E, 0x47], "image/png");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        await using (var osmFactory = new MapStubWayraApiFactory(osmHandler, googleApiKey: null))
        {
            using var anonClient = osmFactory.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync("/api/v1/maps/autocomplete?q=Fushimi")).StatusCode);

            using var client = osmFactory.CreateClient();
            await RegisterAndAuthenticateAsync(client);

            // Validation checks.
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/maps/static?lat=95&lon=135")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/maps/tiles/25/0/0")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/maps/places/bad!id")).StatusCode);

            var ac = await client.GetFromJsonAsync<PlaceSearchResponse>("/api/v1/maps/autocomplete?q=Fushimi&near=Kyoto");
            Assert.NotNull(ac);
            Assert.Equal("osm", ac!.Provider);
            var first = Assert.Single(ac.Suggestions);
            Assert.Equal("Fushimi Inari Taisha", first.PrimaryText);
            Assert.Equal(34.967140, first.Latitude);
            Assert.Equal(135.772672, first.Longitude);

            // Static map returns 204 when no Google key is configured.
            var staticRes = await client.GetAsync("/api/v1/maps/static?lat=34.967140&lon=135.772672&zoom=15");
            Assert.Equal(HttpStatusCode.NoContent, staticRes.StatusCode);

            // OSM tile proxy returns PNG bytes.
            var tileRes = await client.GetAsync("/api/v1/maps/tiles/15/28741/12977");
            Assert.Equal(HttpStatusCode.OK, tileRes.StatusCode);
            Assert.Equal("image/png", tileRes.Content.Headers.ContentType?.MediaType);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, await tileRes.Content.ReadAsByteArrayAsync());
        }

        // 2. Google Maps mode (GoogleApiKey configured)
        var googleHandler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("photon.komoot.io/api", StringComparison.OrdinalIgnoreCase))
            {
                return JsonStringResponse("""
                {
                  "features": [
                    {
                      "geometry": { "coordinates": [135.7681, 35.0116] },
                      "properties": { "name": "Kyoto", "country": "Japan" }
                    }
                  ]
                }
                """);
            }

            if (url.Contains("places.googleapis.com/v1/places:autocomplete", StringComparison.OrdinalIgnoreCase))
            {
                Assert.True(req.Headers.TryGetValues("X-Goog-Api-Key", out var keys) && keys.Contains("test-google-key"));
                return JsonStringResponse("""
                {
                  "suggestions": [
                    {
                      "placePrediction": {
                        "placeId": "ChIJ_google_123",
                        "text": { "text": "Nishiki Market, Nakagyo Ward, Kyoto, Japan" },
                        "structuredFormat": {
                          "mainText": { "text": "Nishiki Market" },
                          "secondaryText": { "text": "Nakagyo Ward, Kyoto, Japan" }
                        }
                      }
                    }
                  ]
                }
                """);
            }

            if (url.Contains("places.googleapis.com/v1/places/ChIJ_google_123", StringComparison.OrdinalIgnoreCase))
            {
                return JsonStringResponse("""
                {
                  "id": "ChIJ_google_123",
                  "displayName": { "text": "Nishiki Market" },
                  "formattedAddress": "Nakagyo Ward, Kyoto, Japan",
                  "location": { "latitude": 35.005012, "longitude": 135.764912 }
                }
                """);
            }

            if (url.Contains("maps.googleapis.com/maps/api/staticmap", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Contains("key=test-google-key", url, StringComparison.Ordinal);
                return BytesResponse([0x89, 0x50, 0x4E, 0x47, 0x0D], "image/png");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        await using (var googleFactory = new MapStubWayraApiFactory(googleHandler, googleApiKey: "test-google-key"))
        {
            using var client = googleFactory.CreateClient();
            await RegisterAndAuthenticateAsync(client);

            var ac = await client.GetFromJsonAsync<PlaceSearchResponse>("/api/v1/maps/autocomplete?q=Nishiki&near=Kyoto");
            Assert.NotNull(ac);
            Assert.Equal("google", ac!.Provider);
            var suggestion = Assert.Single(ac.Suggestions);
            Assert.Equal("ChIJ_google_123", suggestion.PlaceId);
            Assert.Equal("Nishiki Market", suggestion.PrimaryText);

            var resolved = await client.GetFromJsonAsync<PlaceSuggestionDto>("/api/v1/maps/places/ChIJ_google_123");
            Assert.NotNull(resolved);
            Assert.Equal(35.005012, resolved!.Latitude);
            Assert.Equal(135.764912, resolved.Longitude);

            var staticRes = await client.GetAsync("/api/v1/maps/static?lat=35.005012&lon=135.764912&zoom=15");
            Assert.Equal(HttpStatusCode.OK, staticRes.StatusCode);
            Assert.Equal("image/png", staticRes.Content.Headers.ContentType?.MediaType);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D }, await staticRes.Content.ReadAsByteArrayAsync());
        }
    }

    private static HttpResponseMessage JsonStringResponse(string json)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };

    private static HttpResponseMessage BytesResponse(byte[] bytes, string mediaType)
    {
        var msg = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes)
        };
        msg.Content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return msg;
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }

    private sealed class MapStubWayraApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), $"wayra-map-api-{Guid.NewGuid():N}");
        private readonly HttpMessageHandler _externalHandler;
        private readonly string? _googleApiKey;

        public MapStubWayraApiFactory(HttpMessageHandler externalHandler, string? googleApiKey)
        {
            _externalHandler = externalHandler;
            _googleApiKey = googleApiKey;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [$"{WayraStorageOptions.SectionName}:{nameof(WayraStorageOptions.DataDirectory)}"] = _dataDirectory,
                    [$"{WayraStorageOptions.SectionName}:{nameof(WayraStorageOptions.SeedDefaultAccount)}"] = "false",
                    [$"{WayraMapsOptions.SectionName}:{nameof(WayraMapsOptions.GoogleApiKey)}"] = _googleApiKey ?? string.Empty
                });
            });

            builder.ConfigureServices(services =>
            {
                services.AddHttpClient(HybridMapService.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => _externalHandler);
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && Directory.Exists(_dataDirectory))
            {
                try { Directory.Delete(_dataDirectory, recursive: true); } catch { /* Best-effort temp cleanup */ }
            }
        }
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
