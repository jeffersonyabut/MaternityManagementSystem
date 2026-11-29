
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Views;

public partial class SystemSettingsView : UserControl
{
    public SystemSettingsView()
    {
        InitializeComponent();
    }

    private async void SaveSettingsButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (DataContext is not SystemSettingsViewModel viewModel)
        {
            MessageBox.Show(
                "System settings are not properly initialized.",
                "Golddie",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            return;
        }

        await viewModel.SaveSettingsAsync();
    }

    private async void CreateDatabaseBackupButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (DataContext is not SystemSettingsViewModel viewModel)
        {
            MessageBox.Show(
                "Database backup is not available in this view.",
                "Golddie",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            return;
        }

        var folderDialog = new OpenFolderDialog
        {
            Title = "Select a secure folder for the database backup"
        };

        if (folderDialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        await viewModel.CreateDatabaseBackupAsync(
            folderDialog.FolderName);
    }

    private void SelectRestoreBackupButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SystemSettingsViewModel viewModel || viewModel.IsRestoringDatabase)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Select a Goldi database backup",
            Filter = "Goldi database backups (*.db)|*.db|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            viewModel.SelectedRestoreBackupPath = dialog.FileName;
            viewModel.RestoreValidation = null;
            viewModel.RestoreStatusMessage = "Backup selected. Validate it before restore.";
        }
    }

    private async void ValidateRestoreBackupButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is SystemSettingsViewModel viewModel)
        {
            await viewModel.ValidateRestoreBackupAsync(viewModel.SelectedRestoreBackupPath);
        }
    }

    private async void RestoreDatabaseButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SystemSettingsViewModel viewModel || !viewModel.CanRestore)
        {
            return;
        }

        var validation = viewModel.RestoreValidation!;
        string authenticityWarning = validation.Authenticity == MaternityManagementSystem.Models.BackupAuthenticityStatus.Unverified
            ? "\n\nWARNING: This unsigned package's origin/authenticity has not been cryptographically verified. Your separate acknowledgement records acceptance of this uncertainty; it does not verify the package."
            : string.Empty;
        string details = $"Backup: {System.IO.Path.GetFileName(viewModel.SelectedRestoreBackupPath)}\n" +
                         $"Created (manifest claim): {validation.BackupCreatedAtUtc ?? "Unavailable"}\n" +
                         $"Goldi version (manifest claim): {validation.ApplicationVersion ?? "Unavailable"}\n" +
                         $"Recorded migrations: {validation.AppliedMigrationCount?.ToString() ?? "Unavailable"}\n" +
                         $"Validation: {validation.Status} — {validation.Message}" + authenticityWarning +
                         "\n\nThe current clinic database will be replaced. The restore engine will first create and verify a separate safety backup. Continue?";
        MessageBoxResult confirmation = MessageBox.Show(
            Window.GetWindow(this), details, "Confirm Clinic Database Restore",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirmation == MessageBoxResult.Yes)
        {
            await viewModel.RestoreDatabaseAsync(finalConfirmation: true);
        }
    }

    private async void SaveUniSmsApiKeyButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (DataContext is not SystemSettingsViewModel viewModel)
        {
            return;
        }

        string apiKey = UniSmsApiKeyPasswordBox.Password;

        try
        {
            await viewModel.SaveUniSmsApiKeyAsync(apiKey);
        }
        finally
        {
            UniSmsApiKeyPasswordBox.Clear();
        }
    }

    private async void RemoveUniSmsApiKeyButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (DataContext is not SystemSettingsViewModel viewModel)
        {
            return;
        }

        await viewModel.RemoveUniSmsApiKeyAsync();
    }

    private async void SendUniSmsTestButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (DataContext is not SystemSettingsViewModel viewModel ||
            viewModel.IsUniSmsBusy)
        {
            return;
        }

        await viewModel.SendUniSmsTestMessageAsync();
    }
}
