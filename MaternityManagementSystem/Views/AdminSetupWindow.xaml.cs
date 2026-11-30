using System.Windows;
using System.Windows.Threading;
using System.Collections.Generic;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Views;

public partial class AdminSetupWindow : Window
{
    private readonly AdminSetupWizardViewModel _viewModel;
    private readonly DispatcherTimer _reservationRenewalTimer;

    public bool SetupCompleted => _viewModel.IsSetupComplete;

    public AdminSetupWindow(
        FirstAdminSetupService setupService,
        FirstAdminSetupReservation reservation,
        IReadOnlyDictionary<string, string> clinicProfile)
    {
        ArgumentNullException.ThrowIfNull(setupService);
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(clinicProfile);

        InitializeComponent();

        Rect workArea = SystemParameters.WorkArea;
        MinWidth = Math.Min(560, workArea.Width);
        MinHeight = Math.Min(480, workArea.Height);
        MaxWidth = workArea.Width;
        MaxHeight = workArea.Height;
        Width = Math.Max(MinWidth, Math.Min(760, workArea.Width * 0.92));
        Height = Math.Max(MinHeight, Math.Min(720, workArea.Height * 0.92));

        _viewModel = new AdminSetupWizardViewModel(
            setupService,
            reservation,
            clinicProfile);
        _viewModel.CloseRequested += ViewModel_CloseRequested;
        DataContext = _viewModel;

        _reservationRenewalTimer = new DispatcherTimer
        {
            Interval = FirstAdminSetupService.ReservationRenewalInterval
        };
        _reservationRenewalTimer.Tick += ReservationRenewalTimer_Tick;
        Loaded += (_, _) => _reservationRenewalTimer.Start();
        Closing += Window_Closing;
        Closed += Window_Closed;
    }

    private async void ReservationRenewalTimer_Tick(
        object? sender,
        EventArgs e)
    {
        await _viewModel.RenewReservationAsync();
    }

    private async void NextButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsAdminAccountStep)
        {
            await _viewModel.NextAsync(
                UsernameInput.Text,
                PasswordInput.Password,
                ConfirmPasswordInput.Password);
        }
        else
        {
            await _viewModel.NextAsync();
        }

        if (_viewModel.IsSetupComplete)
        {
            PasswordInput.Clear();
            ConfirmPasswordInput.Clear();
        }
    }

    private void ViewModel_CloseRequested(
        object? sender,
        SetupWizardCloseRequestedEventArgs e)
    {
        _reservationRenewalTimer.Stop();

        if (!string.IsNullOrWhiteSpace(e.Message))
        {
            MessageBox.Show(
                this,
                e.Message,
                e.ContinueToLogin
                    ? "Goldi Setup Complete"
                    : "Goldi Setup Unavailable",
                MessageBoxButton.OK,
                e.ContinueToLogin
                    ? MessageBoxImage.Information
                    : MessageBoxImage.Warning);
        }

        DialogResult = e.ContinueToLogin;
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _reservationRenewalTimer.Stop();
        PasswordInput.Clear();
        ConfirmPasswordInput.Clear();
        _viewModel.CloseRequested -= ViewModel_CloseRequested;
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_viewModel.CanCloseWindow)
        {
            e.Cancel = true;
        }
    }
}
