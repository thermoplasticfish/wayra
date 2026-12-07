using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Wayra.Domain.Contracts;
using Wayra.Domain.Models;
using Wayra.Mobile.Services;
using Wayra.Mobile.ViewModels;
using Xunit;

namespace Wayra.Mobile.Tests;

public sealed class MobileClientAndViewModelTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task LoginViewModel_SurfacesValidationAndApiErrors_AndSignsInCleanly()
    {
        var user = new UserProfileDto(Guid.NewGuid(), "alex@wayra.test");
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/auth/login")
            {
                return JsonResponse(HttpStatusCode.OK, new AuthSessionResponse(
                    "jwt-access",
                    "refresh-1",
                    DateTimeOffset.UtcNow.AddMinutes(30),
                    user));
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5180/") };
        var auth = new AuthService(http, new InMemorySessionStore());
        var api = new WayraApiClient(http, auth);
        var main = new MainViewModel(auth, api, new FakeThemeController());

        var loginVm = Assert.IsType<LoginViewModel>(main.CurrentRootViewModel);
        loginVm.Email = "bad-email";
        loginVm.Password = "123";
        await loginVm.SubmitCommand.ExecuteAsync(null);
        Assert.True(loginVm.HasError);
        Assert.IsType<LoginViewModel>(main.CurrentRootViewModel);

        loginVm.Email = "alex@wayra.test";
        loginVm.Password = "Password123";
        await loginVm.SubmitCommand.ExecuteAsync(null);

        Assert.False(loginVm.HasError);
        Assert.True(auth.IsSignedIn);
        Assert.IsType<AppShellViewModel>(main.CurrentRootViewModel);
    }

    [Fact]
    public async Task AuthSessionExpiry_ClearsUserStateAndReturnsToLogin_AndWritesNeverAutoReplay()
    {
        var user = new UserProfileDto(Guid.NewGuid(), "alex@wayra.test");
        var createTripAttempts = 0;

        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/auth/login")
            {
                return JsonResponse(HttpStatusCode.OK, new AuthSessionResponse(
                    "jwt-1",
                    "refresh-1",
                    DateTimeOffset.UtcNow.AddMinutes(30),
                    user));
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/trips" && req.Method == HttpMethod.Post)
            {
                createTripAttempts++;
                throw new TaskCanceledException("Simulated ambiguous request timeout");
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/screens/trips")
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/auth/refresh")
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5180/") };
        var store = new InMemorySessionStore();
        var auth = new AuthService(http, store);
        var api = new WayraApiClient(http, auth);
        var main = new MainViewModel(auth, api, new FakeThemeController());

        await auth.LoginAsync("alex@wayra.test", "Password123");
        Assert.IsType<AppShellViewModel>(main.CurrentRootViewModel);

        // Ambiguous timeout on a write must throw without automatic replay.
        await Assert.ThrowsAsync<WayraApiException>(() => api.CreateTripAsync(
            new CreateTripRequest("Italian Holiday", "Rome", new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 3), "")));
        Assert.Equal(1, createTripAttempts);

        // 401 on read + failed refresh must force sign-out and return MainViewModel to LoginViewModel.
        await Assert.ThrowsAsync<WayraApiException>(() => api.GetTripsScreenAsync());
        Assert.False(auth.IsSignedIn);
        Assert.Null(await store.LoadAsync());
        Assert.IsType<LoginViewModel>(main.CurrentRootViewModel);
    }

    [Fact]
    public async Task TripWorkspaceViewModel_SelectsDay1ByDefault_OrdersFeedChronologically_AndOpensEventDetails()
    {
        var user = new UserProfileDto(Guid.NewGuid(), "alex@wayra.test");
        var tripId = Guid.NewGuid();
        var day1 = new DateOnly(2026, 8, 10);
        var day2 = new DateOnly(2026, 8, 11);
        var day3 = new DateOnly(2026, 8, 12);

        var dinnerEvent = new TripEventDto(Guid.NewGuid(), tripId, day2, 1110, 1200, "Dinner", "Gion", "Bring cash");
        var morningEvent = new TripEventDto(Guid.NewGuid(), tripId, day2, 540, 630, "Temple Walk", "Fushimi Inari", "");

        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/auth/login")
            {
                return JsonResponse(HttpStatusCode.OK, new AuthSessionResponse(
                    "jwt-access",
                    "refresh-1",
                    DateTimeOffset.UtcNow.AddMinutes(30),
                    user));
            }

            if (req.RequestUri.AbsolutePath == $"/api/v1/screens/trips/{tripId}/workspace")
            {
                return JsonResponse(HttpStatusCode.OK, new TripWorkspaceScreenDto(
                    new TripDetailDto(tripId, "Family vacation", "Kyoto", day1, day3, 2, ""),
                    [dinnerEvent, morningEvent],
                    []));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5180/") };
        var auth = new AuthService(http, new InMemorySessionStore());
        var api = new WayraApiClient(http, auth);
        await auth.LoginAsync("alex@wayra.test", "Password123");

        var shell = new AppShellViewModel(user.Id, auth, api, new FakeThemeController());
        var ws = new TripWorkspaceViewModel(shell, api, tripId, () => { }, () => { });

        await ws.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Family vacation", ws.TripTitle);
        Assert.Equal(3, ws.DayOptions.Count);
        Assert.NotNull(ws.SelectedDay);
        Assert.Equal(1, ws.SelectedDay!.DayNumber);
        Assert.Equal("1", ws.DayNumberText);
        Assert.False(ws.CanGoPreviousDay);
        Assert.True(ws.CanGoNextDay);
        Assert.Equal("Day 1, Monday", ws.SelectedDayHeading);
        Assert.Equal("Aug 10, 2026", ws.SelectedDayDateSubheading);
        Assert.Equal(day1, ws.SelectedDay.Date);
        Assert.True(ws.ShowEmptyDayState);
        Assert.Empty(ws.SelectedDayEvents);

        // Pressing right arrow (NextDayCommand) increments to Day 2 and enables both arrows.
        ws.NextDayCommand.Execute(null);
        Assert.Equal(2, ws.SelectedDay!.DayNumber);
        Assert.Equal("2", ws.DayNumberText);
        Assert.True(ws.CanGoPreviousDay);
        Assert.True(ws.CanGoNextDay);
        Assert.Equal("Day 2, Tuesday", ws.SelectedDayHeading);
        Assert.Equal("Aug 11, 2026", ws.SelectedDayDateSubheading);
        Assert.False(ws.ShowEmptyDayState);
        Assert.Equal(2, ws.SelectedDayEvents.Count);
        Assert.Equal("Temple Walk", ws.SelectedDayEvents[0].Title);
        Assert.Equal("9:00 AM – 10:30 AM", ws.SelectedDayEvents[0].TimeRangeLabel);
        Assert.Equal("Dinner", ws.SelectedDayEvents[1].Title);
        Assert.Equal("6:30 PM – 8:00 PM", ws.SelectedDayEvents[1].TimeRangeLabel);

        // Typing "3" into DayNumberText jumps to Day 3 and disables the right arrow.
        ws.DayNumberText = "3";
        Assert.Equal(3, ws.SelectedDay!.DayNumber);
        Assert.True(ws.CanGoPreviousDay);
        Assert.False(ws.CanGoNextDay);
        Assert.Equal("Day 3, Wednesday", ws.SelectedDayHeading);

        // Out-of-range typed day clamps cleanly on CommitDayNumberInput, and PreviousDayCommand steps back to Day 2.
        ws.DayNumberText = "99";
        ws.CommitDayNumberInput();
        Assert.Equal("3", ws.DayNumberText);
        ws.PreviousDayCommand.Execute(null);
        Assert.Equal(2, ws.SelectedDay!.DayNumber);

        // Tapping an event pushes EventDetailViewModel onto AppShellViewModel.
        ws.SelectedDayEvents[0].OpenCommand.Execute(ws.SelectedDayEvents[0].Model);
        var details = Assert.IsType<EventDetailViewModel>(shell.CurrentContent);
        Assert.Equal("Temple Walk", details.Title);
    }

    [Fact]
    public void TimePickerModalViewModel_SupportsSteppingTypingValidationAndAmPmConversion()
    {
        int? savedMinutes = null;
        var cancelled = false;

        var modal = new TimePickerModalViewModel(
            "Set start time",
            initialMinutes: 18 * 60 + 28, // 6:28 PM
            isEndTime: false,
            onSaved: mins => savedMinutes = mins,
            onCancelled: () => cancelled = true);

        Assert.Equal("06", modal.HourText);
        Assert.Equal("28", modal.MinuteText);
        Assert.Equal("PM", modal.AmPmLabel);
        Assert.Equal("05", modal.PreviousHourLabel);
        Assert.Equal("07", modal.NextHourLabel);
        Assert.Equal("27", modal.PreviousMinuteLabel);
        Assert.Equal("29", modal.NextMinuteLabel);
        Assert.True(modal.ShowTopAm);
        Assert.False(modal.ShowBottomPm);

        // Stepping wraps cleanly.
        modal.IncrementMinuteCommand.Execute(null);
        Assert.Equal("29", modal.MinuteText);
        modal.DecrementHourCommand.Execute(null);
        Assert.Equal("05", modal.HourText);

        // Rejects invalid typed hour or minute without firing onSaved.
        modal.HourText = "15";
        modal.SaveCommand.Execute(null);
        Assert.True(modal.HasError);
        Assert.Null(savedMinutes);

        // Accepts valid typed hour/minute and AM/PM toggle.
        modal.HourText = "11";
        modal.MinuteText = "45";
        modal.SelectAmCommand.Execute(null);
        Assert.False(modal.HasError);
        Assert.Equal("AM", modal.AmPmLabel);

        modal.SaveCommand.Execute(null);
        Assert.Equal(11 * 60 + 45, savedMinutes);
        Assert.False(cancelled);

        // End time at 12:00 AM encodes end-of-day 1440.
        int? midnightEnd = null;
        var endModal = new TimePickerModalViewModel(
            "Set end time",
            initialMinutes: 1440,
            isEndTime: true,
            onSaved: mins => midnightEnd = mins,
            onCancelled: () => { });
        Assert.Equal("12", endModal.HourText);
        Assert.Equal("00", endModal.MinuteText);
        Assert.Equal("AM", endModal.AmPmLabel);
        endModal.SaveCommand.Execute(null);
        Assert.Equal(1440, midnightEnd);
    }

    [Fact]
    public async Task EventDetailViewModel_ShowsMapContainerOnlyWithLocation_EditsInPlaceAndDeletesCleanly()
    {
        var user = new UserProfileDto(Guid.NewGuid(), "alex@wayra.test");
        var tripId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var trip = new TripDetailDto(tripId, "Family vacation", "Kyoto", new DateOnly(2026, 8, 10), new DateOnly(2026, 8, 12), 2, "");
        var initialEvent = new TripEventDto(eventId, tripId, new DateOnly(2026, 8, 10), 540, 600, "Coffee", "", "Quick espresso");
        var updatedEvent = new TripEventDto(eventId, tripId, new DateOnly(2026, 8, 10), 600, 690, "Brunch", "Nishiki Market", "Reserve table");

        var deletedCalled = false;
        var mutatedCount = 0;

        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/auth/login")
            {
                return JsonResponse(HttpStatusCode.OK, new AuthSessionResponse(
                    "jwt-access",
                    "refresh-1",
                    DateTimeOffset.UtcNow.AddMinutes(30),
                    user));
            }

            if (req.RequestUri.AbsolutePath == $"/api/v1/trips/{tripId}/events/{eventId}" && req.Method == HttpMethod.Put)
            {
                return JsonResponse(HttpStatusCode.OK, updatedEvent);
            }

            if (req.RequestUri.AbsolutePath == $"/api/v1/trips/{tripId}/events/{eventId}" && req.Method == HttpMethod.Delete)
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/screens/trips" || req.RequestUri.AbsolutePath == "/api/v1/screens/shell")
            {
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5180/") };
        var auth = new AuthService(http, new InMemorySessionStore());
        var api = new WayraApiClient(http, auth);
        await auth.LoginAsync("alex@wayra.test", "Password123");

        var shell = new AppShellViewModel(user.Id, auth, api, new FakeThemeController());
        shell.PushEventDetails(trip, initialEvent, () => mutatedCount++, () => deletedCalled = true);

        var details = Assert.IsType<EventDetailViewModel>(shell.CurrentContent);
        Assert.False(details.HasLocation);
        Assert.True(details.HasNotes);
        Assert.Equal("9:00 AM – 10:00 AM", details.TimeRangeLabel);

        // Editing pushes EventEditorViewModel and updates EventDetailViewModel in place when saved.
        details.EditEventCommand.Execute(null);
        var editor = Assert.IsType<EventEditorViewModel>(shell.CurrentContent);
        editor.Title = "Brunch";
        editor.Location = "Nishiki Market";
        editor.Notes = "Reserve table";
        editor.StartMinutes = 600;
        editor.EndMinutes = 690;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Same(details, shell.CurrentContent);
        Assert.Equal(1, mutatedCount);
        Assert.Equal("Brunch", details.Title);
        Assert.True(details.HasLocation);
        Assert.Equal("Nishiki Market", details.Location);
        Assert.Equal("10:00 AM – 11:30 AM", details.TimeRangeLabel);

        // Confirming delete deletes via API and notifies caller.
        details.RequestDeleteCommand.Execute(null);
        Assert.True(details.IsConfirmingDelete);
        await details.ConfirmDeleteCommand.ExecuteAsync(null);
        Assert.True(deletedCalled);
    }

    [Fact]
    public async Task TripsViewModel_LoadsAndDeletesTrips_UpdatingHeroSummaryAndEmptyState()
    {
        var user = new UserProfileDto(Guid.NewGuid(), "alex@wayra.test");
        var kyotoId = Guid.NewGuid();
        var osloId = Guid.NewGuid();

        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/auth/login")
            {
                return JsonResponse(HttpStatusCode.OK, new AuthSessionResponse(
                    "jwt-access",
                    "refresh-1",
                    DateTimeOffset.UtcNow.AddMinutes(30),
                    user));
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/screens/trips")
            {
                return JsonResponse(HttpStatusCode.OK, new TripsScreenDto(
                    "Welcome back",
                    [
                        new TripCardDto(kyotoId, "Autumn in Japan", "Kyoto", new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 14), 4, 2, "", "Planning"),
                        new TripCardDto(osloId, "Winter Weekend", "Oslo", new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 21), 1, 0, "", "Planning")
                    ]));
            }

            if (req.RequestUri.AbsolutePath == $"/api/v1/trips/{kyotoId}" && req.Method == HttpMethod.Delete)
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (req.RequestUri.AbsolutePath == $"/api/v1/trips/{osloId}" && req.Method == HttpMethod.Delete)
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/screens/shell")
            {
                return JsonResponse(HttpStatusCode.OK, new AppShellScreenDto(user, 0, null, []));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5180/") };
        var auth = new AuthService(http, new InMemorySessionStore());
        var api = new WayraApiClient(http, auth);
        await auth.LoginAsync("alex@wayra.test", "Password123");

        var shell = new AppShellViewModel(user.Id, auth, api, new FakeThemeController());
        var vm = new TripsViewModel(shell, api);

        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.Trips.Count);
        Assert.Equal("5 Nights", vm.HeroTotalLabel);
        Assert.Equal("2 Trips", vm.HeroSubPill);
        Assert.False(vm.ShowEmptyState);

        await vm.ConfirmDeleteCommand.ExecuteAsync(vm.Trips[0]);
        Assert.Single(vm.Trips);
        Assert.Equal("1 Night", vm.HeroTotalLabel);
        Assert.Equal("1 Trip", vm.HeroSubPill);
        Assert.False(vm.ShowEmptyState);

        await vm.ConfirmDeleteCommand.ExecuteAsync(vm.Trips[0]);
        Assert.Empty(vm.Trips);
        Assert.Equal("0 Trips", vm.HeroTotalLabel);
        Assert.Equal("0 Trips", vm.HeroSubPill);
        Assert.True(vm.ShowEmptyState);
    }

    [Fact]
    public async Task AddTripAndEventEditor_SendBudgetCategoryAndCost_AndBudgetOverviewComputesPieChartAndSortedList()
    {
        var user = new UserProfileDto(Guid.NewGuid(), "alex@wayra.test");
        var tripId = Guid.NewGuid();
        CreateTripRequest? capturedTripReq = null;
        UpsertTripEventRequest? capturedEventReq = null;
        UpdateTripBudgetRequest? capturedBudgetReq = null;

        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/auth/login")
            {
                return JsonResponse(HttpStatusCode.OK, new AuthSessionResponse(
                    "jwt-access",
                    "refresh-1",
                    DateTimeOffset.UtcNow.AddMinutes(30),
                    user));
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/trips" && req.Method == HttpMethod.Post)
            {
                capturedTripReq = JsonSerializer.Deserialize<CreateTripRequest>(
                    req.Content!.ReadAsStringAsync().GetAwaiter().GetResult(),
                    JsonOptions);
                return JsonResponse(HttpStatusCode.Created, new TripDetailDto(
                    tripId,
                    capturedTripReq!.Name,
                    capturedTripReq.Destination,
                    capturedTripReq.StartDate,
                    capturedTripReq.EndDate,
                    4,
                    capturedTripReq.Notes,
                    capturedTripReq.Budget));
            }

            if (req.RequestUri.AbsolutePath == $"/api/v1/trips/{tripId}/events" && req.Method == HttpMethod.Post)
            {
                capturedEventReq = JsonSerializer.Deserialize<UpsertTripEventRequest>(
                    req.Content!.ReadAsStringAsync().GetAwaiter().GetResult(),
                    JsonOptions);
                return JsonResponse(HttpStatusCode.Created, new TripEventDto(
                    Guid.NewGuid(),
                    tripId,
                    capturedEventReq!.EventDate,
                    capturedEventReq.StartMinute,
                    capturedEventReq.EndMinute,
                    capturedEventReq.Title,
                    capturedEventReq.Location,
                    capturedEventReq.Notes,
                    capturedEventReq.Category,
                    capturedEventReq.Cost));
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/screens/budget" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new BudgetOverviewScreenDto(
                    1,
                    tripId,
                    [
                        new TripBudgetSummaryDto(
                            tripId,
                            "Family vacation",
                            "Kyoto",
                            new DateOnly(2026, 10, 1),
                            new DateOnly(2026, 10, 5),
                            4,
                            1000m,
                            500m,
                            [
                                new BudgetCategoryTotalDto(ExpenseCategory.Activity, 200m, 1),
                                new BudgetCategoryTotalDto(ExpenseCategory.Meal, 300m, 2),
                                new BudgetCategoryTotalDto(ExpenseCategory.Travel, 0m, 0),
                                new BudgetCategoryTotalDto(ExpenseCategory.Lodging, 0m, 0)
                            ])
                    ]));
            }

            if (req.RequestUri.AbsolutePath == $"/api/v1/trips/{tripId}/budget" && req.Method == HttpMethod.Put)
            {
                capturedBudgetReq = JsonSerializer.Deserialize<UpdateTripBudgetRequest>(
                    req.Content!.ReadAsStringAsync().GetAwaiter().GetResult(),
                    JsonOptions);
                return JsonResponse(HttpStatusCode.OK, new TripDetailDto(
                    tripId,
                    "Family vacation",
                    "Kyoto",
                    new DateOnly(2026, 10, 1),
                    new DateOnly(2026, 10, 5),
                    4,
                    "",
                    capturedBudgetReq!.Budget));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5180/") };
        var auth = new AuthService(http, new InMemorySessionStore());
        var api = new WayraApiClient(http, auth);
        await auth.LoginAsync("alex@wayra.test", "Password123");

        // 1. AddTripViewModel requires Name and sends user-specified budget.
        Guid? createdId = null;
        var addTripVm = new AddTripViewModel(api, id => createdId = id)
        {
            Destination = "Kyoto",
            BudgetText = "$1,000"
        };
        await addTripVm.SaveCommand.ExecuteAsync(null);
        Assert.True(addTripVm.HasError);
        Assert.Null(createdId);

        addTripVm.Name = "Family vacation";
        await addTripVm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(tripId, createdId);
        Assert.NotNull(capturedTripReq);
        Assert.Equal("Family vacation", capturedTripReq!.Name);
        Assert.Equal(1000m, capturedTripReq.Budget);

        // 2. EventEditorViewModel switches between Activity and Meal and submits Cost.
        var tripDetail = new TripDetailDto(tripId, "Family vacation", "Kyoto", new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 5), 4, "", 1000m);
        TripEventDto? savedEvent = null;
        var editorVm = new EventEditorViewModel(api, tripDetail, new DateOnly(2026, 10, 1), 720, null, ev => savedEvent = ev)
        {
            Title = "Kaiseki Lunch",
            CostText = "65.50"
        };
        Assert.True(editorVm.IsActivitySelected);
        editorVm.SelectCategoryCommand.Execute("Meal");
        Assert.True(editorVm.IsMealSelected);
        Assert.False(editorVm.IsActivitySelected);

        await editorVm.SaveCommand.ExecuteAsync(null);
        Assert.NotNull(savedEvent);
        Assert.Equal(ExpenseCategory.Meal, capturedEventReq!.Category);
        Assert.Equal(65.50m, capturedEventReq.Cost);

        // 3. BudgetOverviewViewModel sorts categories high-to-low, computes pie chart angles against total budget, and edits budget.
        var budgetVm = new BudgetOverviewViewModel(api);
        await budgetVm.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Family vacation", budgetVm.SelectedTrip?.DropdownLabel);
        Assert.Equal("$1,000.00", budgetVm.TotalBudgetLabel);
        Assert.Equal("$500.00", budgetVm.TotalSpentLabel);
        Assert.Equal("$500.00 left", budgetVm.RemainingSummaryLabel);
        Assert.False(budgetVm.IsOverBudget);

        // Sorted descending: Meals ($300), Activities ($200), Travel ($0), Lodging ($0).
        Assert.Equal(4, budgetVm.Categories.Count);
        Assert.Equal("Meals", budgetVm.Categories[0].Title);
        Assert.Equal("$300.00", budgetVm.Categories[0].CostLabel);
        Assert.True(budgetVm.Categories[0].IsMeal);

        Assert.Equal("Activities", budgetVm.Categories[1].Title);
        Assert.Equal("$200.00", budgetVm.Categories[1].CostLabel);
        Assert.True(budgetVm.Categories[1].IsActivity);

        Assert.Contains(budgetVm.Categories, c => c.Title == "Travel" && c.IsTravel && c.CostLabel == "$0.00");
        Assert.Contains(budgetVm.Categories, c => c.Title == "Lodging" && c.IsLodging && c.CostLabel == "$0.00");

        // Pie chart: $300 / $1000 = 108° (visual 106° with 2° gap), $200 / $1000 = 72° starting at 18°; Travel & Lodging hidden at 0°.
        Assert.True(budgetVm.ShowMealArc);
        Assert.Equal(-90.0, budgetVm.MealStartAngle, 1);
        Assert.Equal(106.0, budgetVm.MealSweepAngle, 1);

        Assert.True(budgetVm.ShowActivityArc);
        Assert.Equal(18.0, budgetVm.ActivityStartAngle, 1);
        Assert.Equal(72.0, budgetVm.ActivitySweepAngle, 1);

        Assert.False(budgetVm.ShowTravelArc);
        Assert.False(budgetVm.ShowLodgingArc);

        // Inline budget edit to $2,000 halves the pie chart fill angles immediately.
        budgetVm.BeginEditBudgetCommand.Execute(null);
        Assert.True(budgetVm.IsEditingBudget);
        Assert.Equal("1000", budgetVm.EditBudgetText);

        budgetVm.EditBudgetText = "2000";
        await budgetVm.SaveBudgetCommand.ExecuteAsync(null);
        Assert.False(budgetVm.IsEditingBudget);
        Assert.Equal(2000m, capturedBudgetReq?.Budget);
        Assert.Equal("$2,000.00", budgetVm.TotalBudgetLabel);
        Assert.Equal("$1,500.00 left", budgetVm.RemainingSummaryLabel);
        Assert.Equal(52.0, budgetVm.MealSweepAngle, 1);     // 300/2000*360 = 54° - 2° gap = 52°
        Assert.Equal(36.0, budgetVm.ActivitySweepAngle, 1); // 200/2000*360 = 36°
    }

    private sealed class FakeThemeController : IThemeController
    {
        public bool IsDarkMode { get; private set; }
        public void SetDarkMode(bool isDarkMode) => IsDarkMode = isDarkMode;
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }

    private static HttpResponseMessage JsonResponse<T>(HttpStatusCode status, T payload)
        => new(status) { Content = JsonContent.Create(payload, options: JsonOptions) };
}
