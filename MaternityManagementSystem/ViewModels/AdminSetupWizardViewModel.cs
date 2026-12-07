using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.ViewModels;

public sealed class AdminSetupWizardViewModel : ObservableObject
{
    private static readonly string[] StepTitles =
    [
        "Welcome",
        "Clinic Info",
        "Super Admin Account",
        "Review",
        "Complete"
    ];

    private readonly FirstAdminSetupService _setupService;
    private readonly FirstAdminSetupReservation _reservation;
    private int _currentStepIndex;
    private bool _isBusy;
    private bool _isUnavailable;
    private string _statusMessage = string.Empty;
    private bool _closeWasRequested;
    private string _clinicName;
    private string _clinicAddress;
    private string _clinicContactNumber;
    private string _clinicEmail;
    private Staff? _adminDraft;

    public AdminSetupWizardViewModel(
        FirstAdminSetupService setupService,
        FirstAdminSetupReservation reservation,
        IReadOnlyDictionary<string, string>? clinicProfile = null)
    {
        ArgumentNullException.ThrowIfNull(setupService);
        ArgumentNullException.ThrowIfNull(reservation);

        _setupService = setupService;
        _reservation = reservation;
        clinicProfile ??= SystemSettingDefaults.Values;
        _clinicName = clinicProfile.GetValueOrDefault(
            SystemSettingKeys.Clinic.Name,
            SystemSettingDefaults.Values[SystemSettingKeys.Clinic.Name]);
        _clinicAddress = clinicProfile.GetValueOrDefault(
            SystemSettingKeys.Clinic.Address,
            SystemSettingDefaults.Values[SystemSettingKeys.Clinic.Address]);
        _clinicContactNumber = clinicProfile.GetValueOrDefault(
            SystemSettingKeys.Clinic.ContactNumber,
            SystemSettingDefaults.Values[SystemSettingKeys.Clinic.ContactNumber]);
        _clinicEmail = clinicProfile.GetValueOrDefault(
            SystemSettingKeys.Clinic.Email,
            SystemSettingDefaults.Values[SystemSettingKeys.Clinic.Email]);
        ProgressSteps = new ObservableCollection<WizardProgressStep>(
            StepTitles.Select((title, index) =>
                new WizardProgressStep(index + 1, title)));

        BackCommand = new RelayCommand(GoBack, () => CanGoBack);
        NextCommand = new AsyncRelayCommand(
            GoNextAsync,
            () => CanGoNext);
        CancelCommand = new RelayCommand(RequestCancel, () => CanCancel);
        ContinueToLoginCommand = new RelayCommand(
            () => RequestClose(continueToLogin: true, message: string.Empty),
            () => IsSetupComplete);

        UpdateProgressSteps();
    }

    public ObservableCollection<WizardProgressStep> ProgressSteps { get; }

    public IRelayCommand BackCommand { get; }

    public IAsyncRelayCommand NextCommand { get; }

    public IRelayCommand CancelCommand { get; }

    public IRelayCommand ContinueToLoginCommand { get; }

    public event EventHandler<SetupWizardCloseRequestedEventArgs>?
        CloseRequested;

    public int CurrentStepIndex
    {
        get => _currentStepIndex;
        private set
        {
            if (!SetProperty(ref _currentStepIndex, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CurrentStepNumber));
            OnPropertyChanged(nameof(StepCaption));
            OnPropertyChanged(nameof(IsWelcomeStep));
            OnPropertyChanged(nameof(IsClinicStep));
            OnPropertyChanged(nameof(IsAdminAccountStep));
            OnPropertyChanged(nameof(IsReviewStep));
            OnPropertyChanged(nameof(IsCompletionStep));
            OnPropertyChanged(nameof(IsBeforeCompletionStep));
            OnPropertyChanged(nameof(NextActionText));
            OnPropertyChanged(nameof(IsPlaceholderStep));
            UpdateProgressSteps();
            NotifyNavigationCommands();
        }
    }

    public int CurrentStepNumber => CurrentStepIndex + 1;

    public string StepCaption =>
        $"Step {CurrentStepNumber} of {ProgressSteps.Count}";

    public bool IsWelcomeStep => CurrentStepIndex == 0;

    public bool IsClinicStep => CurrentStepIndex == 1;

    public bool IsAdminAccountStep => CurrentStepIndex == 2;

    public bool IsReviewStep => CurrentStepIndex == 3;

    public bool IsCompletionStep => CurrentStepIndex == 4;

    public bool IsBeforeCompletionStep => !IsCompletionStep;

    public string NextActionText => IsReviewStep ? "Create Super Admin" : "Next";

    public bool IsPlaceholderStep => false;

    public string ClinicName
    {
        get => _clinicName;
        set => SetProperty(ref _clinicName, value);
    }

    public string ClinicAddress
    {
        get => _clinicAddress;
        set => SetProperty(ref _clinicAddress, value);
    }

    public string ClinicContactNumber
    {
        get => _clinicContactNumber;
        set => SetProperty(ref _clinicContactNumber, value);
    }

    public string ClinicEmail
    {
        get => _clinicEmail;
        set => SetProperty(ref _clinicEmail, value);
    }

    public string ReviewSuperAdminUsername => _adminDraft?.Username ?? string.Empty;

    public bool IsSetupComplete { get; private set; }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                NotifyNavigationCommands();
            }
        }
    }

    public bool IsUnavailable
    {
        get => _isUnavailable;
        private set
        {
            if (SetProperty(ref _isUnavailable, value))
            {
                NotifyNavigationCommands();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool CanGoBack =>
        CurrentStepIndex > 0 && CurrentStepIndex < 4 && !IsBusy && !IsUnavailable;

    public bool CanCancel => !IsBusy && !_closeWasRequested;

    public bool CanCloseWindow => !IsBusy || _closeWasRequested || IsSetupComplete;

    public bool CanGoNext =>
        CurrentStepIndex < 4 &&
        !IsBusy &&
        !IsUnavailable;

    public async Task RenewReservationAsync()
    {
        if (IsBusy || IsUnavailable || _closeWasRequested)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Checking setup availability...";

        try
        {
            FirstAdminSetupResult result =
                await _setupService.RenewReservationAsync(_reservation);

            if (HandleReservationResult(result))
            {
                StatusMessage = string.Empty;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task NextAsync(
        string? username = null,
        string? password = null,
        string? confirmation = null)
    {
        if (!CanGoNext)
        {
            return;
        }

        if (IsAdminAccountStep && !TryPrepareAdministrator(username, password, confirmation))
        {
            return;
        }

        await GoNextAsync();
    }

    private bool TryPrepareAdministrator(
        string? username,
        string? password,
        string? confirmation)
    {
        string displayUsername = username?.Trim() ?? string.Empty;
        string accountPassword = password ?? string.Empty;
        string passwordConfirmation = confirmation ?? string.Empty;

        if (string.IsNullOrWhiteSpace(displayUsername))
        {
            StatusMessage = "Please enter a username.";
            return false;
        }

        if (displayUsername.Length > 100)
        {
            StatusMessage = "Username cannot exceed 100 characters.";
            return false;
        }

        if (string.IsNullOrEmpty(accountPassword))
        {
            StatusMessage = "Please enter the Super Admin password.";
            return false;
        }

        if (accountPassword.Length < 12)
        {
            StatusMessage = "Use a password with at least 12 characters.";
            return false;
        }

        if (accountPassword.Length > 1024)
        {
            StatusMessage = "Password cannot exceed 1,024 characters.";
            return false;
        }

        if (string.IsNullOrEmpty(passwordConfirmation))
        {
            StatusMessage = "Please confirm the Super Admin password.";
            return false;
        }

        if (!string.Equals(accountPassword, passwordConfirmation, StringComparison.Ordinal))
        {
            StatusMessage = "Passwords do not match.";
            return false;
        }

        try
        {
            _adminDraft = new Staff
            {
                Username = displayUsername,
                NormalizedUsername = UsernameNormalizer.Normalize(displayUsername),
                PasswordHash = PasswordHasher.HashPassword(accountPassword),
                Role = StaffRoles.SuperAdmin,
                IsActive = true
            };
        }
        catch (Exception)
        {
            StatusMessage = "Goldi could not prepare the Super Admin account. Please try again.";
            return false;
        }

        OnPropertyChanged(nameof(ReviewSuperAdminUsername));
        StatusMessage = string.Empty;
        return true;
    }

    private async Task GoNextAsync()
    {
        if (!CanGoNext)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Checking setup availability...";

        try
        {
            FirstAdminSetupResult result =
                await _setupService.RenewReservationAsync(_reservation);

            if (!HandleReservationResult(result))
            {
                return;
            }

            if (IsClinicStep)
            {
                try
                {
                    _ = SystemSettingService.ValidateClinicProfile(
                        GetClinicProfile());
                }
                catch (ArgumentException exception)
                {
                    StatusMessage = exception.Message;
                    return;
                }
            }

            if (IsAdminAccountStep && _adminDraft is null)
            {
                StatusMessage = "Enter and confirm the Super Admin password to continue.";
                return;
            }

            if (IsReviewStep)
            {
                await SubmitInitialSetupAsync();
                return;
            }

            CurrentStepIndex++;
            StatusMessage = string.Empty;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SubmitInitialSetupAsync()
    {
        if (_adminDraft is null)
        {
            StatusMessage = "The Super Admin account details are incomplete.";
            return;
        }

        StatusMessage = "Saving clinic information and creating the Super Admin...";
        FirstAdminSetupResult result = await _setupService.CreateInitialSuperAdminAsync(
            _reservation,
            _adminDraft,
            GetClinicProfile());

        if (result.Status == FirstAdminSetupStatus.InitialSuperAdminCreated)
        {
            IsSetupComplete = true;
            OnPropertyChanged(nameof(IsSetupComplete));
            CurrentStepIndex = 4;
            StatusMessage = string.Empty;
            ContinueToLoginCommand.NotifyCanExecuteChanged();
            return;
        }

        if (result.Status == FirstAdminSetupStatus.PersistenceFailure)
        {
            StatusMessage = "Goldi could not save setup. No changes were committed. Check the database and try again.";
            return;
        }

        HandleReservationResult(result);
    }

    public IReadOnlyDictionary<string, string> GetClinicProfile() =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SystemSettingKeys.Clinic.Name] = ClinicName,
            [SystemSettingKeys.Clinic.Address] = ClinicAddress,
            [SystemSettingKeys.Clinic.ContactNumber] = ClinicContactNumber,
            [SystemSettingKeys.Clinic.Email] = ClinicEmail
        };

    private void GoBack()
    {
        if (CanGoBack)
        {
            CurrentStepIndex--;
            StatusMessage = string.Empty;
        }
    }

    private void RequestCancel()
    {
        RequestClose(
            continueToLogin: IsSetupComplete,
            message: string.Empty);
    }

    private bool HandleReservationResult(FirstAdminSetupResult result)
    {
        if (result.Status == FirstAdminSetupStatus.ReservationRenewed)
        {
            return true;
        }

        bool continueToLogin =
            result.Status == FirstAdminSetupStatus.SetupAlreadyCompleted;

        string message = result.Status switch
        {
            FirstAdminSetupStatus.SetupAlreadyCompleted =>
                "Setup has already been completed. Continue to sign in.",
            FirstAdminSetupStatus.ReservationExpired =>
                "This setup session expired. Close Goldi and launch it again to continue.",
            FirstAdminSetupStatus.PersistenceFailure =>
                "Goldi could not verify this setup session. Close the window and try again.",
            _ =>
                "This window no longer owns first-run setup. Close Goldi and launch it again to continue."
        };

        IsUnavailable = true;
        StatusMessage = message;
        RequestClose(continueToLogin, message);
        return false;
    }

    private void RequestClose(bool continueToLogin, string message)
    {
        if (_closeWasRequested)
        {
            return;
        }

        _closeWasRequested = true;
        OnPropertyChanged(nameof(CanCancel));
        CloseRequested?.Invoke(
            this,
            new SetupWizardCloseRequestedEventArgs(
                continueToLogin,
                message));
    }

    private void UpdateProgressSteps()
    {
        for (int index = 0; index < ProgressSteps.Count; index++)
        {
            ProgressSteps[index].SetState(
                isCurrent: index == CurrentStepIndex,
                isComplete: index < CurrentStepIndex);
        }
    }

    private void NotifyNavigationCommands()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoNext));
        BackCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        ContinueToLoginCommand.NotifyCanExecuteChanged();
    }
}

public sealed class WizardProgressStep : ObservableObject
{
    private bool _isCurrent;
    private bool _isComplete;

    public WizardProgressStep(int number, string title)
    {
        Number = number;
        Title = title;
    }

    public int Number { get; }

    public string Title { get; }

    public bool IsCurrent
    {
        get => _isCurrent;
        private set => SetProperty(ref _isCurrent, value);
    }

    public bool IsComplete
    {
        get => _isComplete;
        private set => SetProperty(ref _isComplete, value);
    }

    internal void SetState(bool isCurrent, bool isComplete)
    {
        IsCurrent = isCurrent;
        IsComplete = isComplete;
    }
}

public sealed class SetupWizardCloseRequestedEventArgs : EventArgs
{
    public SetupWizardCloseRequestedEventArgs(
        bool continueToLogin,
        string message)
    {
        ContinueToLogin = continueToLogin;
        Message = message;
    }

    public bool ContinueToLogin { get; }

    public string Message { get; }
}
