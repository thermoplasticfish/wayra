using System.Globalization;
using Wayra.Domain.Models;

namespace Wayra.Mobile.ViewModels;

public static class MoneyFormatHelper
{
    private static readonly CultureInfo UsdCulture = CultureInfo.GetCultureInfo("en-US");

    public static string FormatCurrency(decimal amount)
        => amount.ToString("C2", UsdCulture);

    public static string FormatInputValue(decimal amount)
    {
        if (amount <= 0m) return string.Empty;
        return amount == decimal.Truncate(amount)
            ? amount.ToString("0", CultureInfo.InvariantCulture)
            : amount.ToString("0.00", CultureInfo.InvariantCulture);
    }

    public static string GetCategoryPluralName(ExpenseCategory category) => category switch
    {
        ExpenseCategory.Activity => "Activities",
        ExpenseCategory.Meal => "Meals",
        ExpenseCategory.Travel => "Travel",
        ExpenseCategory.Lodging => "Lodging",
        _ => category.ToString()
    };

    public static string GetCategorySingularName(ExpenseCategory category) => category switch
    {
        ExpenseCategory.Meal => "Meal",
        ExpenseCategory.Travel => "Travel",
        ExpenseCategory.Lodging => "Lodging",
        _ => "Activity"
    };
}
