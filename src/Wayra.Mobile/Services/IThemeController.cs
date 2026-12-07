namespace Wayra.Mobile.Services;

public interface IThemeController
{
    bool IsDarkMode { get; }
    void SetDarkMode(bool isDarkMode);
}
