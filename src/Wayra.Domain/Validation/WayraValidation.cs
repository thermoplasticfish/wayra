using System.Globalization;
using System.Text.RegularExpressions;
using Wayra.Domain.Models;

namespace Wayra.Domain.Validation;

/// <summary>
/// Outcome of validating user or API input.
/// </summary>
public sealed record ValidationResult<T>(bool IsValid, T? Value, string? ErrorCode, string? ErrorMessage)
{
    public static ValidationResult<T> Success(T value) => new(true, value, null, null);
    public static ValidationResult<T> Failure(string code, string message) => new(false, default, code, message);
}

public sealed record ValidatedCredentials(string Email, string Password);

public sealed record ValidatedTripInput(
    string Name,
    string Destination,
    DateOnly StartDate,
    DateOnly EndDate,
    string Notes,
    decimal Budget);

public sealed record ValidatedTripEventInput(
    DateOnly EventDate,
    int StartMinute,
    int EndMinute,
    string Title,
    string Location,
    string Notes,
    ExpenseCategory Category,
    decimal Cost);

/// <summary>
/// Framework-independent validation rules shared by client and server.
/// </summary>
public static partial class WayraValidation
{
    public const int MaxEmailLength = 254;
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;
    public const int MaxTripNameLength = 100;
    public const int MaxDestinationLength = 100;
    public const int MaxEventTitleLength = 100;
    public const int MaxLocationLength = 200;
    public const int MaxNotesLength = 1000;
    public const decimal MaxMoneyAmount = 1_000_000_000m;

    [GeneratedRegex(@"^[^@\s]{1,64}@[^@\s]{1,190}\.[a-zA-Z]{2,}$", RegexOptions.Compiled)]
    private static partial Regex EmailPattern();

    public static ValidationResult<ValidatedCredentials> ValidateCredentials(string? email, string? password)
    {
        var normalizedEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedEmail.Length is 0 or > MaxEmailLength || !EmailPattern().IsMatch(normalizedEmail))
        {
            return ValidationResult<ValidatedCredentials>.Failure("invalid_email", "Enter a valid email address.");
        }

        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength || password.Length > MaxPasswordLength)
        {
            return ValidationResult<ValidatedCredentials>.Failure(
                "invalid_password",
                $"Password must be {MinPasswordLength}–{MaxPasswordLength} characters.");
        }

        return ValidationResult<ValidatedCredentials>.Success(new ValidatedCredentials(normalizedEmail, password));
    }

    public static ValidationResult<decimal> ParseMoneyInput(string? input, string fieldLabel)
    {
        var trimmed = (input ?? string.Empty).Trim();
        if (trimmed.StartsWith('$'))
        {
            trimmed = trimmed[1..].Trim();
        }

        if (trimmed.Length == 0)
        {
            return ValidationResult<decimal>.Success(0m);
        }

        if (!decimal.TryParse(
                trimmed,
                NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out var parsed))
        {
            return ValidationResult<decimal>.Failure(
                "invalid_amount",
                $"Enter a valid {fieldLabel.ToLowerInvariant()} amount (for example, 45.00).");
        }

        return ValidateMoneyAmount(parsed, fieldLabel);
    }

    public static ValidationResult<decimal> ValidateMoneyAmount(decimal amount, string fieldLabel)
    {
        if (amount < 0m)
        {
            return ValidationResult<decimal>.Failure(
                "negative_amount",
                $"{fieldLabel} cannot be negative.");
        }

        if (amount > MaxMoneyAmount)
        {
            return ValidationResult<decimal>.Failure(
                "amount_too_large",
                $"{fieldLabel} must be {MaxMoneyAmount.ToString("N0", CultureInfo.InvariantCulture)} or less.");
        }

        if (decimal.Round(amount, 2) != amount)
        {
            return ValidationResult<decimal>.Failure(
                "too_many_decimals",
                $"{fieldLabel} can have at most 2 decimal places.");
        }

        return ValidationResult<decimal>.Success(decimal.Round(amount, 2));
    }

    public static ValidationResult<decimal> ValidateTripBudget(decimal budget)
        => ValidateMoneyAmount(budget, "Budget");

    public static ValidationResult<ValidatedTripInput> ValidateTrip(
        string? name,
        string? destination,
        DateOnly startDate,
        DateOnly endDate,
        string? notes,
        decimal budget = 0m)
    {
        var trimmedName = (name ?? string.Empty).Trim();
        if (trimmedName.Length is 0 or > MaxTripNameLength)
        {
            return ValidationResult<ValidatedTripInput>.Failure(
                "invalid_name",
                $"Trip name must be 1–{MaxTripNameLength} characters.");
        }

        var trimmedDestination = (destination ?? string.Empty).Trim();
        if (trimmedDestination.Length is 0 or > MaxDestinationLength)
        {
            return ValidationResult<ValidatedTripInput>.Failure(
                "invalid_destination",
                $"Destination must be 1–{MaxDestinationLength} characters.");
        }

        if (endDate < startDate)
        {
            return ValidationResult<ValidatedTripInput>.Failure(
                "invalid_dates",
                "End date must be on or after the start date.");
        }

        var trimmedNotes = (notes ?? string.Empty).Trim();
        if (trimmedNotes.Length > MaxNotesLength)
        {
            return ValidationResult<ValidatedTripInput>.Failure(
                "notes_too_long",
                $"Notes must be {MaxNotesLength} characters or fewer.");
        }

        var budgetValidation = ValidateTripBudget(budget);
        if (!budgetValidation.IsValid)
        {
            return ValidationResult<ValidatedTripInput>.Failure(
                budgetValidation.ErrorCode!,
                budgetValidation.ErrorMessage!);
        }

        return ValidationResult<ValidatedTripInput>.Success(
            new ValidatedTripInput(trimmedName, trimmedDestination, startDate, endDate, trimmedNotes, budgetValidation.Value));
    }

    public static ValidationResult<ValidatedTripEventInput> ValidateTripEvent(
        DateOnly tripStart,
        DateOnly tripEnd,
        DateOnly eventDate,
        int startMinute,
        int endMinute,
        string? title,
        string? location,
        string? notes,
        ExpenseCategory category = ExpenseCategory.Activity,
        decimal cost = 0m)
    {
        var trimmedTitle = (title ?? string.Empty).Trim();
        if (trimmedTitle.Length is 0 or > MaxEventTitleLength)
        {
            return ValidationResult<ValidatedTripEventInput>.Failure(
                "invalid_title",
                $"Event title must be 1–{MaxEventTitleLength} characters.");
        }

        if (eventDate < tripStart || eventDate > tripEnd)
        {
            return ValidationResult<ValidatedTripEventInput>.Failure(
                "event_outside_trip_dates",
                "Choose a date within the trip dates.");
        }

        if (startMinute is < 0 or > 1439 || endMinute is < 1 or > 1440 || endMinute <= startMinute)
        {
            return ValidationResult<ValidatedTripEventInput>.Failure(
                "invalid_time_range",
                "Choose an end time after the start time.");
        }

        var trimmedLocation = (location ?? string.Empty).Trim();
        if (trimmedLocation.Length > MaxLocationLength)
        {
            return ValidationResult<ValidatedTripEventInput>.Failure(
                "location_too_long",
                $"Location must be {MaxLocationLength} characters or fewer.");
        }

        var trimmedNotes = (notes ?? string.Empty).Trim();
        if (trimmedNotes.Length > MaxNotesLength)
        {
            return ValidationResult<ValidatedTripEventInput>.Failure(
                "notes_too_long",
                $"Notes must be {MaxNotesLength} characters or fewer.");
        }

        if (category is not (ExpenseCategory.Activity or ExpenseCategory.Meal))
        {
            return ValidationResult<ValidatedTripEventInput>.Failure(
                "invalid_event_category",
                "Event category must be Activity or Meal.");
        }

        var costValidation = ValidateMoneyAmount(cost, "Cost");
        if (!costValidation.IsValid)
        {
            return ValidationResult<ValidatedTripEventInput>.Failure(
                costValidation.ErrorCode!,
                costValidation.ErrorMessage!);
        }

        return ValidationResult<ValidatedTripEventInput>.Success(
            new ValidatedTripEventInput(
                eventDate,
                startMinute,
                endMinute,
                trimmedTitle,
                trimmedLocation,
                trimmedNotes,
                category,
                costValidation.Value));
    }
}
