using MaternityManagementSystem.ViewModels;
using System.Windows;
using System.Windows.Controls;

namespace MaternityManagementSystem.Views
{
    /// <summary>
    /// Interaction logic for LoginView.xaml
    /// </summary>
    public partial class LoginView : UserControl
    {
        public LoginView()
        {
            InitializeComponent();
        }

        private void SignInButton_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is LoginViewModel viewModel)
            {
                string password = PasswordInput.Password;
                viewModel.SignInCommand.Execute(password);
                PasswordInput.Clear();
            }
        }
    }
}
