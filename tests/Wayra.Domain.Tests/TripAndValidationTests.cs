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
    public void ValidateTrip_RejectsEndDateBeforeStartDate_AndBlankDestination()
    {
        var blank = WayraValidation.ValidateTrip("   ", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 3), "");
        Assert.False(blank.IsValid);
        Assert.Equal("invalid_destination", blank.ErrorCode);

        var reversed = WayraValidation.ValidateTrip("Tokyo", new DateOnly(2026, 6, 5), new DateOnly(2026, 6, 3), "");
        Assert.False(reversed.IsValid);
        Assert.Equal("invalid_dates", reversed.ErrorCode);

        var ok = WayraValidation.ValidateTrip(" Tokyo ", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 3), " Notes ");
        Assert.True(ok.IsValid);
        Assert.Equal("Tokyo", ok.Value!.Destination);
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
}
