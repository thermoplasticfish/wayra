using System.Text.Json.Serialization;

namespace Wayra.Domain.Models;

/// <summary>
/// Categorizes trip expenses for budgeting and itinerary tracking.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ExpenseCategory>))]
public enum ExpenseCategory
{
    Activity = 0,
    Meal = 1,
    Travel = 2,
    Lodging = 3
}
