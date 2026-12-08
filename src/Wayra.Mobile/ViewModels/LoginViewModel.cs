using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wayra.Domain.Validation;
using Wayra.Mobile.Services;

namespace Wayra.Mobile.ViewModels;

public sealed partial class LoginViewModel : ViewModelBase
{
    private readonly IAuthService _auth;

    [ObservableProperty]
    private string email = string.Empty;

    [ObservableProperty]
    private string password = string.Empty;

    [ObservableProperty]
    private string confirmPassword = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignInMode))]
    [NotifyPropertyChangedFor(nameof(SubmitButtonText))]
    [NotifyPropertyChangedFor(nameof(ToggleModeText))]
    [NotifyPropertyChangedFor(nameof(ModeBadgeText))]
    [NotifyPropertyChangedFor(nameof(SubtitleText))]
    private bool isRegisterMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubmitButtonText))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    private bool isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorMessage;

    public LoginViewModel(IAuthService authService)
    {
        _auth = authService;
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool CanSubmit => !IsBusy;
    public bool IsSignInMode => !IsRegisterMode;
    public string ModeBadgeText => IsRegisterMode ? "Create account" : "Welcome back";
    public string SubtitleText => IsRegisterMode
        ? "Start organizing your trips and day-by-day plans."
        : "Plan every trip, schedule, and stop in one place.";
    public string SubmitButtonText => IsBusy
        ? (IsRegisterMode ? "Creating account..." : "Signing in...")
        : (IsRegisterMode ? "Create account" : "Sign in");
    public string ToggleModeText => IsRegisterMode
        ? "I already have an account"
        : "New to Wayra? Create an account";

    [RelayCommand]
    private void SelectSignInMode()
    {
        if (IsBusy || !IsRegisterMode) return;
        IsRegisterMode = false;
        ConfirmPassword = string.Empty;
        ErrorMessage = null;
    }

    [RelayCommand]
    private void SelectRegisterMode()
    {
        if (IsBusy || IsRegisterMode) return;
        IsRegisterMode = true;
        ConfirmPassword = string.Empty;
        ErrorMessage = null;
    }

    [RelayCommand]
    private void ToggleMode()
    {
        if (IsBusy) return;
        IsRegisterMode = !IsRegisterMode;
        ConfirmPassword = string.Empty;
        ErrorMessage = null;
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (IsBusy) return;

        var validation = WayraValidation.ValidateCredentials(Email, Password);
        if (!validation.IsValid)
        {
            ErrorMessage = validation.ErrorMessage;
            return;
        }

        if (IsRegisterMode && !string.Equals(Password, ConfirmPassword, StringComparison.Ordinal))
        {
            ErrorMessage = "Passwords do not match.";
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            if (IsRegisterMode)
            {
                await _auth.RegisterAsync(validation.Value!.Email, validation.Value.Password);
            }
            else
            {
                await _auth.LoginAsync(validation.Value!.Email, validation.Value.Password);
            }
        }
        catch (WayraApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
