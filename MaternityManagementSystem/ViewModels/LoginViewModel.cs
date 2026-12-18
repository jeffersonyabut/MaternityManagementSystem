using System;
using System.Diagnostics;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;


namespace MaternityManagementSystem.ViewModels;

public partial class LoginViewModel : ObservableObject
{
    public event Action? LoginSucceeded;
    private readonly AuthenticationService _authenticationService;
    private readonly SessionService _sessionService;

    public LoginViewModel()
        : this(
            new AuthenticationService(new StaffRepository()),
            new SessionService())
    {
    }

    public LoginViewModel(
        AuthenticationService authenticationService,
        SessionService sessionService)
    {
        _authenticationService = authenticationService;
        _sessionService = sessionService;
    }

    [ObservableProperty]
    private string username = string.Empty;

    [ObservableProperty]
    private string message = "Please sign in to continue.";

    [ObservableProperty]
    private bool isSigningIn;

    [ObservableProperty]
    private bool isMessageError;

    public bool CanEditCredentials => !IsSigningIn;

    public string SignInButtonText => IsSigningIn ? "Signing in..." : "Sign In";

    partial void OnIsSigningInChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEditCredentials));
        OnPropertyChanged(nameof(SignInButtonText));
    }

    [RelayCommand]
    private async Task SignInAsync(string password)
    {
        if (string.IsNullOrWhiteSpace(Username))
        {
            Message = "Please enter your username.";
            IsMessageError = true;
            return;
        }

        if (string.IsNullOrEmpty(password))
        {
            Message = "Please enter your password.";
            IsMessageError = true;
            return;
        }

        if (IsSigningIn)
        {
            return;
        }

        IsSigningIn = true;
        try
        {
            Message = "Signing in...";
            IsMessageError = false;

            var staff = await _authenticationService.AuthenticateAsync(
                Username,
                password);

            if (staff is null)
            {
                Message = "Invalid username or password.";
                IsMessageError = true;
                return;
            }

            var session = new UserSession(
                staff.Id,
                staff.Username,
                staff.Role,
                staff.SecurityStamp);

            _sessionService.StartSession(session);

            Message = "Login successful!";
            IsMessageError = false;
            LoginSucceeded?.Invoke();
        }
        catch (Exception ex)
        {
            MaternityManagementSystem.Services.SafeUserFacingErrors.TraceFailure(
                "login",
                ex);

            Message = "Unable to sign in. Please try again.";
            IsMessageError = true;
        }
        finally
        {
            IsSigningIn = false;
        }
    }
}
