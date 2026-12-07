using System.Windows;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Views;

public partial class LegacySuperAdminEnrollmentWindow : Window
{
    private readonly LegacySuperAdminEnrollmentViewModel _viewModel;

    public bool EnrollmentCompleted => _viewModel.IsComplete;

    public LegacySuperAdminEnrollmentWindow(LegacySuperAdminEnrollmentService service)
    {
        InitializeComponent();
        _viewModel = new LegacySuperAdminEnrollmentViewModel(service);
        _viewModel.ContinueRequested += (_, _) => DialogResult = true;
        DataContext = _viewModel;
    }

    private async void EnrollButton_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.SubmitAsync(
            RepresentativeNameInput.Text,
            RepresentativeCapacityInput.Text,
            AuthorizationAttestationInput.IsChecked == true,
            UsernameInput.Text,
            PasswordInput.Password,
            ConfirmPasswordInput.Password);

        PasswordInput.Clear();
        ConfirmPasswordInput.Clear();
    }
}
