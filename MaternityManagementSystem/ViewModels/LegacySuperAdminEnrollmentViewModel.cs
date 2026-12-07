using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.ViewModels;

public sealed class LegacySuperAdminEnrollmentViewModel : ObservableObject
{
    private readonly LegacySuperAdminEnrollmentService _service;
    private bool _isBusy;
    private bool _isComplete;
    private string _statusMessage = string.Empty;

    public LegacySuperAdminEnrollmentViewModel(LegacySuperAdminEnrollmentService service)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        ContinueCommand = new RelayCommand(() => ContinueRequested?.Invoke(this, EventArgs.Empty), () => IsComplete);
    }

    public IRelayCommand ContinueCommand { get; }
    public event EventHandler? ContinueRequested;

    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
    public bool IsComplete { get => _isComplete; private set { SetProperty(ref _isComplete, value); ContinueCommand.NotifyCanExecuteChanged(); } }
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }

    public async Task SubmitAsync(string name, string capacity, bool attested, string username, string password, string confirmation)
    {
        if (IsBusy || IsComplete) return;
        IsBusy = true;
        try
        {
            LegacySuperAdminEnrollmentResult result = await _service.EnrollAsync(
                name, capacity, attested, username, password, confirmation);
            StatusMessage = result.ErrorMessage ??
                "Enrollment is complete. The existing clinic accounts were not changed.";
            IsComplete = result.Status == LegacySuperAdminEnrollmentStatus.Enrolled;
        }
        finally
        {
            IsBusy = false;
        }
    }

}
