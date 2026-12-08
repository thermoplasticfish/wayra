using Wayra.Domain.Maps;
using Wayra.Domain.Models;
using Wayra.Domain.Validation;
using Xunit;

namespace Wayra.Domain.Tests;

public sealed class TripAndValidationTests
{
    [Fact]
    public void Trip_ComputesCalendarNights_AndTotalDays_AcrossSameDayAndMultiDay()
    {
        var sameDay = new Trip
        {
            Id = Guid.NewGuid(),
            OwnerId = Guid.NewGuid(),
            Name = "Nordic Day Out",
            Destination = "Oslo",
            StartDate = new DateOnly(2026, 3, 28),
            EndDate = new DateOnly(2026, 3, 28)
        };
        Assert.Equal(0, sameDay.Nights);
        Assert.Equal(1, sameDay.TotalDays);

        // Spans DST transition window cleanly because DateOnly.DayNumber is pure calendar math.
        var dstSpan = sameDay with
        {
            StartDate = new DateOnly(2026, 3, 7),
            EndDate = new DateOnly(2026, 3, 10)
        };
        Assert.Equal(3, dstSpan.Nights);
        Assert.Equal(4, dstSpan.TotalDays);
    }

    [Theory]
    [InlineData("invalid", "Password123", false)]
    [InlineData("user@example.com", "short", false)]
    [InlineData("  USER@Example.COM ", "Password123", true)]
    public void ValidateCredentials_EnforcesEmailAndPasswordRules(string email, string password, bool expectedValid)
    {
        var result = WayraValidation.ValidateCredentials(email, password);
        Assert.Equal(expectedValid, result.IsValid);
        if (expectedValid)
        {
            Assert.Equal("user@example.com", result.Value!.Email);
        }
    }

    [Fact]
    public void ValidateTrip_RejectsBlankName_BlankDestination_AndEndDateBeforeStartDate()
    {
        var blankName = WayraValidation.ValidateTrip("   ", "Tokyo", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 3), "");
        Assert.False(blankName.IsValid);
        Assert.Equal("invalid_name", blankName.ErrorCode);

        var blankDest = WayraValidation.ValidateTrip("Family vacation", "   ", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 3), "");
        Assert.False(blankDest.IsValid);
        Assert.Equal("invalid_destination", blankDest.ErrorCode);

        var reversed = WayraValidation.ValidateTrip("Family vacation", "Tokyo", new DateOnly(2026, 6, 5), new DateOnly(2026, 6, 3), "");
        Assert.False(reversed.IsValid);
        Assert.Equal("invalid_dates", reversed.ErrorCode);

        var ok = WayraValidation.ValidateTrip(" Family vacation ", " Tokyo ", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 3), " Notes ");
        Assert.True(ok.IsValid);
        Assert.Equal("Family vacation", ok.Value!.Name);
        Assert.Equal("Tokyo", ok.Value.Destination);
        Assert.Equal("Notes", ok.Value.Notes);
    }

    [Theory]
    [InlineData(5, 30, 60, true)]
    [InlineData(5, 0, 1440, true)]
    [InlineData(5, 1439, 1440, true)]
    [InlineData(5, 600, 600, false)]
    [InlineData(5, -1, 60, false)]
    [InlineData(5, 60, 1441, false)]
    [InlineData(1, 540, 600, false)]
    [InlineData(11, 540, 600, false)]
    public void ValidateTripEvent_EnforcesDateBoundsAndMinuteRanges(
        int dayOfMonth,
        int startMinute,
        int endMinute,
        bool expectedValid)
    {
        var tripStart = new DateOnly(2026, 7, 2);
        var tripEnd = new DateOnly(2026, 7, 10);
        var eventDate = new DateOnly(2026, 7, dayOfMonth);

        var result = WayraValidation.ValidateTripEvent(
            tripStart,
            tripEnd,
            eventDate,
            startMinute,
            endMinute,
            "Museum visit",
            "Center",
            "Bring ticket");

        Assert.Equal(expectedValid, result.IsValid);
    }

    [Theory]
    [InlineData("", true, "0")]
    [InlineData("   ", true, "0")]
    [InlineData("$1,250.50", true, "1250.50")]
    [InlineData("45", true, "45")]
    [InlineData("0.99", true, "0.99")]
    [InlineData("-10", false, "0")]
    [InlineData("12.345", false, "0")]
    [InlineData("abc", false, "0")]
    public void ParseMoneyInput_NormalizesValidAmounts_AndRejectsInvalidAmounts(
        string raw,
        bool expectedValid,
        string expectedAmountText)
    {
        var result = WayraValidation.ParseMoneyInput(raw, "Budget");
        Assert.Equal(expectedValid, result.IsValid);
        if (expectedValid)
        {
            var expectedAmount = decimal.Parse(expectedAmountText, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(expectedAmount, result.Value);
        }
    }

    [Fact]
    public void ValidateTripAndEvent_EnforceBudgetCostAndEventCategoryRules()
    {
        var tripStart = new DateOnly(2026, 7, 2);
        var tripEnd = new DateOnly(2026, 7, 10);

        var negativeBudget = WayraValidation.ValidateTrip("Autumn Trip", "Kyoto", tripStart, tripEnd, "", -1m);
        Assert.False(negativeBudget.IsValid);
        Assert.Equal("negative_amount", negativeBudget.ErrorCode);

        var validBudget = WayraValidation.ValidateTrip("Autumn Trip", "Kyoto", tripStart, tripEnd, "", 2400.50m);
        Assert.True(validBudget.IsValid);
        Assert.Equal(2400.50m, validBudget.Value!.Budget);

        var mealEvent = WayraValidation.ValidateTripEvent(
            tripStart, tripEnd, tripStart, 720, 810, "Ramen Lunch", "Nishiki", "", ExpenseCategory.Meal, 28.50m);
        Assert.True(mealEvent.IsValid);
        Assert.Equal(ExpenseCategory.Meal, mealEvent.Value!.Category);
        Assert.Equal(28.50m, mealEvent.Value.Cost);

        var activityEvent = WayraValidation.ValidateTripEvent(
            tripStart, tripEnd, tripStart, 540, 660, "Tea Ceremony", "Gion", "", ExpenseCategory.Activity, 65m);
        Assert.True(activityEvent.IsValid);
        Assert.Equal(ExpenseCategory.Activity, activityEvent.Value!.Category);
        Assert.Equal(65m, activityEvent.Value.Cost);

        // Travel and Lodging are reserved budget categories, not selectable on itinerary events yet.
        var disallowedTravelEvent = WayraValidation.ValidateTripEvent(
            tripStart, tripEnd, tripStart, 540, 660, "Flight", "", "", ExpenseCategory.Travel, 400m);
        Assert.False(disallowedTravelEvent.IsValid);
        Assert.Equal("invalid_event_category", disallowedTravelEvent.ErrorCode);

        var negativeCostEvent = WayraValidation.ValidateTripEvent(
            tripStart, tripEnd, tripStart, 540, 660, "Museum", "", "", ExpenseCategory.Activity, -5m);
        Assert.False(negativeCostEvent.IsValid);
        Assert.Equal("negative_amount", negativeCostEvent.ErrorCode);
    }

    [Fact]
    public void ValidateTripEvent_EnforcesLocationCoordinateAndPlaceIdRules()
    {
        var tripStart = new DateOnly(2026, 7, 2);
        var tripEnd = new DateOnly(2026, 7, 10);

        // Valid coordinates + Place ID succeed.
        var valid = WayraValidation.ValidateTripEvent(
            tripStart, tripEnd, tripStart, 540, 600, "Temple Walk", "Fushimi Inari, Kyoto", "",
            ExpenseCategory.Activity, 0m, 34.967140, 135.772672, "ChIJ_test_place_id");
        Assert.True(valid.IsValid);
        Assert.Equal(34.967140, valid.Value!.LocationLatitude);
        Assert.Equal(135.772672, valid.Value.LocationLongitude);
        Assert.Equal("ChIJ_test_place_id", valid.Value.LocationPlaceId);

        // Empty location clears coordinates and placeId.
        var emptyLocation = WayraValidation.ValidateTripEvent(
            tripStart, tripEnd, tripStart, 540, 600, "Walk", "   ", "",
            ExpenseCategory.Activity, 0m, 34.967140, 135.772672, "ChIJ_test_place_id");
        Assert.True(emptyLocation.IsValid);
        Assert.Null(emptyLocation.Value!.LocationLatitude);
        Assert.Null(emptyLocation.Value.LocationLongitude);
        Assert.Null(emptyLocation.Value.LocationPlaceId);

        // Partial coordinates fail.
        var latOnly = WayraValidation.ValidateTripEvent(
            tripStart, tripEnd, tripStart, 540, 600, "Walk", "Kyoto", "",
            ExpenseCategory.Activity, 0m, 35.0, null, null);
        Assert.False(latOnly.IsValid);
        Assert.Equal("invalid_coordinates", latOnly.ErrorCode);

        // Out-of-range coordinates or NaN fail.
        var outOfRange = WayraValidation.ValidateTripEvent(
            tripStart, tripEnd, tripStart, 540, 600, "Walk", "Kyoto", "",
            ExpenseCategory.Activity, 0m, 95.0, 135.0, null);
        Assert.False(outOfRange.IsValid);
        Assert.Equal("invalid_coordinates", outOfRange.ErrorCode);

        var nanCoord = WayraValidation.ValidateTripEvent(
            tripStart, tripEnd, tripStart, 540, 600, "Walk", "Kyoto", "",
            ExpenseCategory.Activity, 0m, double.NaN, 135.0, null);
        Assert.False(nanCoord.IsValid);
        Assert.Equal("invalid_coordinates", nanCoord.ErrorCode);

        // Oversized placeId fails.
        var longPlaceId = WayraValidation.ValidateTripEvent(
            tripStart, tripEnd, tripStart, 540, 600, "Walk", "Kyoto", "",
            ExpenseCategory.Activity, 0m, 35.0, 135.0, new string('a', WayraValidation.MaxPlaceIdLength + 1));
        Assert.False(longPlaceId.IsValid);
        Assert.Equal("place_id_too_long", longPlaceId.ErrorCode);
    }

    [Fact]
    public void GoogleMapsUrlBuilder_BuildsUniversalLinksForPlaceIdCoordinatesAndFreeText()
    {
        Assert.Null(GoogleMapsUrlBuilder.BuildSearchUri("   ", null, null, null));

        var withPlaceId = GoogleMapsUrlBuilder.BuildSearchUri("Fushimi Inari Taisha", 34.96714, 135.77267, "ChIJplace123", "Kyoto");
        Assert.NotNull(withPlaceId);
        Assert.Equal(
            "https://www.google.com/maps/search/?api=1&query=Fushimi%20Inari%20Taisha&query_place_id=ChIJplace123",
            withPlaceId!.AbsoluteUri);

        var withCoords = GoogleMapsUrlBuilder.BuildSearchUri("Fushimi Inari", 34.96714, 135.77267, null, "Kyoto");
        Assert.NotNull(withCoords);
        Assert.Equal(
            "https://www.google.com/maps/search/?api=1&query=34.967140%2C135.772670",
            withCoords!.AbsoluteUri);

        var freeTextWithHint = GoogleMapsUrlBuilder.BuildSearchUri("Nishiki Market", null, null, null, "Kyoto");
        Assert.NotNull(freeTextWithHint);
        Assert.Equal(
            "https://www.google.com/maps/search/?api=1&query=Nishiki%20Market%2C%20Kyoto",
            freeTextWithHint!.AbsoluteUri);

        // Does not duplicate destination hint if already present in location.
        var freeTextAlreadyHasHint = GoogleMapsUrlBuilder.BuildSearchUri("Gion, Kyoto", null, null, null, "Kyoto");
        Assert.Equal(
            "https://www.google.com/maps/search/?api=1&query=Gion%2C%20Kyoto",
            freeTextAlreadyHasHint!.AbsoluteUri);
    }

    [Fact]
    public void WebMercatorProjection_ComputesCentered3x3GridWithValidTileCoordinates()
    {
        var grid = WebMercatorProjection.ComputeCentered3x3Grid(35.0116, 135.7681, 15);
        Assert.Equal(15, grid.Zoom);
        Assert.Equal(9, grid.Tiles.Count);
        Assert.InRange(grid.GridCanvasLeft, -512.0, -256.0);
        Assert.InRange(grid.GridCanvasTop, -512.0, -256.0);

        var maxIndex = (1 << 15) - 1;
        foreach (var tile in grid.Tiles)
        {
            Assert.InRange(tile.TileX, 0, maxIndex);
            Assert.InRange(tile.TileY, 0, maxIndex);
        }

        Assert.Equal(grid.CenterTileX, grid.Tiles[4].TileX);
        Assert.Equal(grid.CenterTileY, grid.Tiles[4].TileY);
    }
}
