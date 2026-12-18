
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Data;

namespace MaternityManagementSystem.ViewModels;

public partial class SystemSettingsViewModel : ObservableObject
{
    public event EventHandler? ClinicBrandingSaved;

    private readonly SystemSettingService _systemSettingService;
    private readonly RegionalSettingsService _regionalSettingsService;
    private readonly DatabaseBackupService? _databaseBackupService;
    private readonly UniSmsCredentialService? _uniSmsCredentialService;
    private readonly IUniSmsClient? _uniSmsClient;
    private readonly DatabaseBackupValidationService? _backupValidationService;
    private readonly DatabaseRestoreService? _databaseRestoreService;

    private readonly Dictionary<string, string> _originalValues =
        new(StringComparer.OrdinalIgnoreCase);

    public SystemSettingsViewModel(
        SystemSettingService systemSettingService,
        RegionalSettingsService regionalSettingsService,
        DatabaseBackupService? databaseBackupService = null,
        UniSmsCredentialService? uniSmsCredentialService = null,
        IUniSmsClient? uniSmsClient = null,
        DatabaseBackupValidationService? backupValidationService = null,
        DatabaseRestoreService? databaseRestoreService = null)
    {
        ArgumentNullException.ThrowIfNull(systemSettingService);
        ArgumentNullException.ThrowIfNull(regionalSettingsService);

        _systemSettingService = systemSettingService;
        _regionalSettingsService = regionalSettingsService;
        _databaseBackupService = databaseBackupService;
        _uniSmsCredentialService = uniSmsCredentialService;
        _uniSmsClient = uniSmsClient;
        _backupValidationService = backupValidationService;
        _databaseRestoreService = databaseRestoreService;
    }

    [ObservableProperty]
    private bool isCreatingBackup;

    [ObservableProperty]
    private string backupStatusMessage = string.Empty;

    public async Task CreateDatabaseBackupAsync(
        string destinationDirectory,
        CancellationToken cancellationToken = default)
    {
        if (IsCreatingBackup)
        {
            return;
        }

        if (_databaseBackupService is null)
        {
            BackupStatusMessage =
                "Database backup is not available in this context.";
            return;
        }

        IsCreatingBackup = true;
        BackupStatusMessage = "Creating and validating database backup...";

        try
        {
            string backupPath = await _databaseBackupService.CreateBackupAsync(
                destinationDirectory,
                cancellationToken);

            BackupStatusMessage =
                $"Backup completed: {System.IO.Path.GetFileName(backupPath)}";
        }
        catch (UnauthorizedAccessException)
        {
            BackupStatusMessage =
                "Your session is not authorized to create database backups.";
        }
        catch (OperationCanceledException)
        {
            BackupStatusMessage = "Database backup was cancelled.";
        }
        catch (DatabaseBackupInProgressException)
        {
            BackupStatusMessage = "A database backup is already in progress.";
        }
        catch (DatabaseBackupAuditException exception)
        {
            if (exception.PendingMarkerPath is not null)
            {
                BackupStatusMessage =
                    $"Backup package finalization is pending. Preserve '{System.IO.Path.GetFileName(exception.BackupPath)}', " +
                    $"'{System.IO.Path.GetFileName(exception.PendingMarkerPath)}', and the named temporary files. Do not use this package for restore.";
            }
            else
            {
                string metadataWarning = exception.ManifestCreated
                    ? string.Empty
                    : " Compatibility metadata is also unavailable.";
                BackupStatusMessage =
                    $"Backup file '{System.IO.Path.GetFileName(exception.BackupPath)}' was created, but its audit entry could not be saved.{metadataWarning} Keep the file and contact an administrator.";
            }
        }
        catch (DatabaseBackupMetadataException exception)
        {
            BackupStatusMessage = exception.PendingMarkerPath is null
                ? $"Backup file '{System.IO.Path.GetFileName(exception.BackupPath)}' was created, but its compatibility metadata could not be saved. Keep the file and contact an administrator."
                : $"Backup package finalization is pending. Preserve '{System.IO.Path.GetFileName(exception.BackupPath)}', '{System.IO.Path.GetFileName(exception.PendingMarkerPath)}', and any named temporary files. Do not use this package for restore.";
        }
        catch (DatabaseBackupFinalizationException exception)
        {
            BackupStatusMessage =
                $"Backup finalization was interrupted. Preserve '{System.IO.Path.GetFileName(exception.BackupPath)}', " +
                $"'{System.IO.Path.GetFileName(exception.PendingMarkerPath)}', and every named temporary file. Do not use this package for restore.";
        }
        catch (Exception)
        {
            BackupStatusMessage =
                "Backup failed. Check the selected folder and available disk space.";
        }
        finally
        {
            IsCreatingBackup = false;
        }
    }

    [ObservableProperty]
    private bool isValidatingRestoreBackup;

    [ObservableProperty]
    private bool isRestoringDatabase;

    [ObservableProperty]
    private string selectedRestoreBackupPath = string.Empty;

    [ObservableProperty]
    private DatabaseBackupValidationResult? restoreValidation;

    [ObservableProperty]
    private bool acknowledgeUnverifiedAuthenticity;

    [ObservableProperty]
    private string restoreStatusMessage = string.Empty;

    public bool CanAcknowledgeUnverifiedAuthenticity =>
        RestoreWorkflowPolicy.CanAcknowledge(RestoreValidation);

    public bool CanSelectOrValidateRestoreBackup =>
        !IsValidatingRestoreBackup && !IsRestoringDatabase;

    public bool CanRestore => RestoreWorkflowPolicy.CanRequestRestore(
        RestoreValidation,
        AcknowledgeUnverifiedAuthenticity,
        finalConfirmation: true,
        IsValidatingRestoreBackup || IsRestoringDatabase);

    partial void OnRestoreValidationChanged(DatabaseBackupValidationResult? value)
    {
        AcknowledgeUnverifiedAuthenticity = false;
        OnPropertyChanged(nameof(CanAcknowledgeUnverifiedAuthenticity));
        OnPropertyChanged(nameof(CanRestore));
    }

    partial void OnAcknowledgeUnverifiedAuthenticityChanged(bool value) =>
        OnPropertyChanged(nameof(CanRestore));

    partial void OnIsValidatingRestoreBackupChanged(bool value) =>
        NotifyRestoreBusyStateChanged();

    partial void OnIsRestoringDatabaseChanged(bool value) =>
        NotifyRestoreBusyStateChanged();

    private void NotifyRestoreBusyStateChanged()
    {
        OnPropertyChanged(nameof(CanRestore));
        OnPropertyChanged(nameof(CanSelectOrValidateRestoreBackup));
    }

    public async Task ValidateRestoreBackupAsync(string backupPath)
    {
        if (IsValidatingRestoreBackup || IsRestoringDatabase)
        {
            return;
        }

        SelectedRestoreBackupPath = backupPath ?? string.Empty;
        RestoreValidation = null;
        RestoreStatusMessage = string.Empty;
        if (_backupValidationService is null)
        {
            RestoreStatusMessage = "Backup validation is unavailable in this context.";
            return;
        }

        IsValidatingRestoreBackup = true;
        RestoreStatusMessage = "Inspecting metadata and validating the backup. This may take several minutes...";
        try
        {
            RestoreValidation = await _backupValidationService.ValidateAsync(backupPath ?? string.Empty);
            RestoreStatusMessage = RestoreValidation.Message;
        }
        catch (UnauthorizedAccessException)
        {
            RestoreStatusMessage = "Administrator access is required to validate a backup.";
        }
        catch (OperationCanceledException)
        {
            RestoreStatusMessage = "Backup validation was cancelled.";
        }
        catch (Exception)
        {
            RestoreStatusMessage = "Backup validation failed unexpectedly. The file is not eligible for restore.";
        }
        finally
        {
            IsValidatingRestoreBackup = false;
        }
    }

    public async Task RestoreDatabaseAsync(bool finalConfirmation)
    {
        if (IsRestoringDatabase || IsValidatingRestoreBackup ||
            !RestoreWorkflowPolicy.CanRequestRestore(
                RestoreValidation,
                AcknowledgeUnverifiedAuthenticity,
                finalConfirmation,
                isBusy: false))
        {
            return;
        }

        if (_databaseRestoreService is null)
        {
            RestoreStatusMessage = "Database restore is unavailable in this context.";
            return;
        }

        IsRestoringDatabase = true;
        RestoreStatusMessage = "Preparing restore. Goldi will acquire maintenance, create and verify a separate safety backup, then replace and verify the clinic database...";
        try
        {
            DatabaseRestoreResult result = await _databaseRestoreService.RestoreAsync(
                GetRestoreTargetDatabasePath(DatabaseDeploymentConfiguration.Current),
                SelectedRestoreBackupPath,
                new DatabaseRestoreOptions
                {
                    AcknowledgeUnverifiedBackup = AcknowledgeUnverifiedAuthenticity
                });

            RestoreStatusMessage = FormatRestoreStatusMessage(result);
        }
        catch (UnauthorizedAccessException)
        {
            RestoreStatusMessage = "Administrator access is required to restore the database.";
        }
        catch (Exception exception)
        {
            SafeUserFacingErrors.TraceFailure("database restore", exception);
            RestoreStatusMessage = "Restore ended unexpectedly. Do not start another restore until the database and recovery journal have been reviewed.";
        }
        finally
        {
            IsRestoringDatabase = false;
        }
    }

    internal static string FormatRestoreStatusMessage(DatabaseRestoreResult result) =>
        result.Outcome switch
        {
            DatabaseRestoreOutcome.Completed when result.State == DatabaseRestoreState.Completed =>
                "Restore completed and verified. A separate safety backup was retained.",
            DatabaseRestoreOutcome.RecoveryRequired =>
                "RECOVERY REQUIRED. Normal database operations are unavailable until recovery is resolved. Contact support before continuing.",
            DatabaseRestoreOutcome.RolledBack =>
                "Restore did not complete. The original database was restored and verified. Do not retry until the backup has been reviewed.",
            DatabaseRestoreOutcome.Rejected =>
                "Restore was rejected. Review the backup validation status and select an eligible backup.",
            _ =>
                "Restore failed. Do not retry until the database status has been reviewed."
        };

    internal static string GetRestoreTargetDatabasePath(
        DatabaseDeploymentConfiguration deploymentConfiguration)
    {
        ArgumentNullException.ThrowIfNull(deploymentConfiguration);
        return deploymentConfiguration.DatabasePath;
    }

    [ObservableProperty]
    private bool isUniSmsBusy;

    [ObservableProperty]
    private bool isUniSmsConfigured;

    [ObservableProperty]
    private string uniSmsConfigurationStatusMessage = string.Empty;

    [ObservableProperty]
    private string uniSmsTestRecipient = string.Empty;

    [ObservableProperty]
    private string uniSmsTestMessageStatus = string.Empty;

    public string UniSmsTestMessagePreview => UniSmsClient.TestMessage;

    public bool IsUniSmsAvailable => !IsUniSmsBusy;

    partial void OnIsUniSmsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsUniSmsAvailable));
    }

    public async Task LoadUniSmsConfigurationStatusAsync(
        CancellationToken cancellationToken = default)
    {
        if (_uniSmsCredentialService is null)
        {
            UniSmsConfigurationStatusMessage =
                "UniSMS secure configuration is unavailable.";
            return;
        }

        try
        {
            IsUniSmsConfigured = await _uniSmsCredentialService.IsConfiguredAsync(
                cancellationToken);

            UniSmsConfigurationStatusMessage = IsUniSmsConfigured
                ? "API key configured. Connection has not been tested."
                : "API key is not configured.";
        }
        catch (UnauthorizedAccessException)
        {
            UniSmsConfigurationStatusMessage =
                "Administrator access is required to view UniSMS configuration.";
        }
        catch (OperationCanceledException)
        {
            UniSmsConfigurationStatusMessage =
                "UniSMS configuration check was cancelled.";
        }
        catch (Exception)
        {
            UniSmsConfigurationStatusMessage =
                "Unable to read UniSMS secure configuration.";
        }
    }

    public async Task SaveUniSmsApiKeyAsync(
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        if (IsUniSmsBusy)
        {
            return;
        }

        if (_uniSmsCredentialService is null)
        {
            UniSmsConfigurationStatusMessage =
                "UniSMS secure configuration is unavailable.";
            return;
        }

        IsUniSmsBusy = true;

        try
        {
            await _uniSmsCredentialService.SaveApiKeyAsync(
                apiKey,
                cancellationToken);

            IsUniSmsConfigured = true;
            UniSmsConfigurationStatusMessage =
                "API key securely saved. Connection has not been tested.";
        }
        catch (UnauthorizedAccessException)
        {
            UniSmsConfigurationStatusMessage =
                "Administrator access is required to save the UniSMS API key.";
        }
        catch (OperationCanceledException)
        {
            UniSmsConfigurationStatusMessage =
                "Saving the UniSMS API key was cancelled.";
        }
        catch (Exception)
        {
            UniSmsConfigurationStatusMessage =
                "Unable to securely save the UniSMS API key.";
        }
        finally
        {
            IsUniSmsBusy = false;
        }
    }

    public async Task RemoveUniSmsApiKeyAsync(
        CancellationToken cancellationToken = default)
    {
        if (IsUniSmsBusy)
        {
            return;
        }

        if (_uniSmsCredentialService is null)
        {
            UniSmsConfigurationStatusMessage =
                "UniSMS secure configuration is unavailable.";
            return;
        }

        IsUniSmsBusy = true;

        try
        {
            await _uniSmsCredentialService.RemoveApiKeyAsync(
                cancellationToken);

            IsUniSmsConfigured = false;
            UniSmsConfigurationStatusMessage =
                "UniSMS API key removed from secure storage.";
        }
        catch (UnauthorizedAccessException)
        {
            UniSmsConfigurationStatusMessage =
                "Administrator access is required to remove the UniSMS API key.";
        }
        catch (OperationCanceledException)
        {
            UniSmsConfigurationStatusMessage =
                "Removing the UniSMS API key was cancelled.";
        }
        catch (Exception)
        {
            UniSmsConfigurationStatusMessage =
                "Unable to remove the UniSMS API key from secure storage.";
        }
        finally
        {
            IsUniSmsBusy = false;
        }
    }

    public async Task SendUniSmsTestMessageAsync(
        CancellationToken cancellationToken = default)
    {
        if (IsUniSmsBusy)
        {
            return;
        }

        if (_uniSmsClient is null)
        {
            UniSmsTestMessageStatus =
                "UniSMS sending is unavailable in this context.";
            return;
        }

        IsUniSmsBusy = true;
        UniSmsTestMessageStatus = "Sending one test SMS...";

        try
        {
            UniSmsSendResult result = await _uniSmsClient.SendTestSmsAsync(
                UniSmsTestRecipient,
                cancellationToken);

            UniSmsTestMessageStatus = result.UserMessage;
        }
        catch (UnauthorizedAccessException)
        {
            UniSmsTestMessageStatus =
                "Administrator access is required to send a test SMS.";
        }
        catch (OperationCanceledException)
        {
            UniSmsTestMessageStatus =
                "The test SMS request was cancelled. Check the provider before trying again.";
        }
        catch (Exception)
        {
            UniSmsTestMessageStatus =
                "Unable to determine the test SMS result. Check the provider before trying again.";
        }
        finally
        {
            IsUniSmsBusy = false;
        }
    }

    // CLINIC PROFILE

    [ObservableProperty]
    private string clinicName = string.Empty;

    [ObservableProperty]
    private string clinicLogoPath = string.Empty;

    [ObservableProperty]
    private string clinicAddress = string.Empty;

    [ObservableProperty]
    private string clinicContactNumber = string.Empty;

    [ObservableProperty]
    private string clinicEmail = string.Empty;

    // APPOINTMENT SETTINGS

    [ObservableProperty]
    private string defaultAppointmentDuration = "30";

    [ObservableProperty]
    private string appointmentSlotIntervalMinutes = "30";

    // NOTIFICATION SETTINGS

    [ObservableProperty]
    private bool isSmsEnabled;

    [ObservableProperty]
    private bool areAppointmentRemindersEnabled = true;

    // REGIONAL SETTINGS

    [ObservableProperty]
    private string timeZone = "Singapore Standard Time";

    [ObservableProperty]
    private string dateFormat = "dd/MM/yyyy";

    // GENERAL STATE

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    // LOAD SETTINGS

    public async Task LoadSettingsAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            var settings =
                await _systemSettingService.GetAllAsync();

            var values = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var setting in settings)
            {
                string? knownKey = null;

                foreach (var defaultSetting in SystemSettingDefaults.Values)
                {
                    if (string.Equals(
                            defaultSetting.Key,
                            setting.Key,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        knownKey = defaultSetting.Key;
                        break;
                    }
                }

                if (knownKey is not null)
                {
                    values.TryAdd(
                        knownKey,
                        setting.Value ?? string.Empty);
                }
            }

            _originalValues.Clear();

            foreach (var setting in SystemSettingDefaults.Values)
            {
                _originalValues[setting.Key] =
                    values.TryGetValue(setting.Key, out var value)
                        ? value
                        : setting.Value;
            }

            LoadPropertyValues(_originalValues);

            StatusMessage = "System settings loaded successfully.";
        }
        catch (UnauthorizedAccessException)
        {
            // Session expiration is handled by DashboardWindow.
        }
        catch (Exception)
        {
            StatusMessage = "Unable to load system settings.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void LoadPropertyValues(
        IReadOnlyDictionary<string, string> values)
    {
        ClinicName = GetValue(
            values,
            SystemSettingKeys.Clinic.Name);

        ClinicLogoPath = GetValue(
            values,
            SystemSettingKeys.Clinic.LogoPath);

        ClinicAddress = GetValue(
            values,
            SystemSettingKeys.Clinic.Address);

        ClinicContactNumber = GetValue(
            values,
            SystemSettingKeys.Clinic.ContactNumber);

        ClinicEmail = GetValue(
            values,
            SystemSettingKeys.Clinic.Email);

        DefaultAppointmentDuration = GetValue(
            values,
            SystemSettingKeys.Appointments.DefaultDuration);

        AppointmentSlotIntervalMinutes = GetValue(
            values,
            SystemSettingKeys.Appointments.SlotIntervalMinutes);

        IsSmsEnabled = bool.TryParse(
            GetValue(values, SystemSettingKeys.Notifications.SmsEnabled),
            out bool smsEnabled) && smsEnabled;

        AreAppointmentRemindersEnabled = bool.TryParse(
            GetValue(values, SystemSettingKeys.Notifications.AppointmentReminders),
            out bool remindersEnabled) && remindersEnabled;

        TimeZone = GetValue(
            values,
            SystemSettingKeys.Regional.TimeZone);

        DateFormat = GetValue(
            values,
            SystemSettingKeys.Regional.DateFormat);
    }

    private static string GetValue(
        IReadOnlyDictionary<string, string> values,
        string key)
    {
        return values.TryGetValue(key, out var value)
            ? value
            : string.Empty;
    }

    // SAVE SETTINGS

    public async Task SaveSettingsAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            if (!int.TryParse(
                    DefaultAppointmentDuration,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int duration) ||
                duration < SystemSettingService.MinimumAppointmentDurationMinutes ||
                duration > SystemSettingService.MaximumAppointmentDurationMinutes)
            {
                StatusMessage =
                    $"Default appointment duration must be between " +
                    $"{SystemSettingService.MinimumAppointmentDurationMinutes} and " +
                    $"{SystemSettingService.MaximumAppointmentDurationMinutes} minutes.";

                return;
            }

            if (!int.TryParse(
                    AppointmentSlotIntervalMinutes,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int slotInterval) ||
                slotInterval < SystemSettingService.MinimumAppointmentSlotIntervalMinutes ||
                slotInterval > SystemSettingService.MaximumAppointmentSlotIntervalMinutes)
            {
                StatusMessage =
                    $"Appointment slot interval must be between " +
                    $"{SystemSettingService.MinimumAppointmentSlotIntervalMinutes} and " +
                    $"{SystemSettingService.MaximumAppointmentSlotIntervalMinutes} minutes.";

                return;
            }

            var updatedValues = new Dictionary<string, string>(
                StringComparer.Ordinal)
            {
                [SystemSettingKeys.Clinic.Name] = ClinicName.Trim(),
                [SystemSettingKeys.Clinic.LogoPath] = ClinicLogoPath.Trim(),
                [SystemSettingKeys.Clinic.Address] = ClinicAddress.Trim(),
                [SystemSettingKeys.Clinic.ContactNumber] = ClinicContactNumber.Trim(),
                [SystemSettingKeys.Clinic.Email] = ClinicEmail.Trim(),

                [SystemSettingKeys.Appointments.DefaultDuration] =
                    duration.ToString(CultureInfo.InvariantCulture),

                [SystemSettingKeys.Appointments.SlotIntervalMinutes] =
                    slotInterval.ToString(CultureInfo.InvariantCulture),

                [SystemSettingKeys.Notifications.SmsEnabled] =
                    IsSmsEnabled.ToString().ToLowerInvariant(),

                [SystemSettingKeys.Notifications.AppointmentReminders] =
                    AreAppointmentRemindersEnabled.ToString().ToLowerInvariant(),

                [SystemSettingKeys.Regional.TimeZone] = TimeZone.Trim(),
                [SystemSettingKeys.Regional.DateFormat] = DateFormat.Trim()
            };

            bool regionalSettingsChanged =
                HasSettingChanged(
                    updatedValues,
                    SystemSettingKeys.Regional.TimeZone) ||
                HasSettingChanged(
                    updatedValues,
                    SystemSettingKeys.Regional.DateFormat);

            bool clinicBrandingChanged =
                HasSettingChanged(
                    updatedValues,
                    SystemSettingKeys.Clinic.Name) ||
                HasSettingChanged(
                    updatedValues,
                    SystemSettingKeys.Clinic.LogoPath);

            var changedValues = new Dictionary<string, string>(
                StringComparer.Ordinal);

            foreach (var setting in updatedValues)
            {
                if (HasSettingChanged(updatedValues, setting.Key))
                {
                    changedValues.Add(setting.Key, setting.Value);
                }
            }

            // Save every changed setting in one database transaction.
            await _systemSettingService.SaveBatchAsync(changedValues);

            // Update the local baseline after the database save succeeds.
            foreach (var setting in updatedValues)
            {
                _originalValues[setting.Key] = setting.Value;
            }

            if (clinicBrandingChanged)
            {
                ClinicBrandingSaved?.Invoke(this, EventArgs.Empty);
            }

            // Apply regional settings only after the database transaction succeeds.
            if (regionalSettingsChanged)
            {
                try
                {
                    await _regionalSettingsService.RefreshAsync();
                }
                catch (Exception)
                {
                    StatusMessage =
                        "Settings were saved successfully, but regional settings " +
                        "could not be refreshed. Please restart the application.";

                    return;
                }
            }

            StatusMessage = "System settings saved successfully.";
        }
        catch (UnauthorizedAccessException)
        {
            // Session expiration is handled by DashboardWindow.
        }
        catch (ArgumentException ex)
        {
            StatusMessage = ex.Message;
        }
        catch (Exception)
        {
            StatusMessage =
                "Unable to save system settings. No changes were committed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool HasSettingChanged(
        IReadOnlyDictionary<string, string> updatedValues,
        string key)
    {
        return updatedValues.TryGetValue(key, out var updatedValue) &&
               (!_originalValues.TryGetValue(key, out var originalValue) ||
                !string.Equals(
                    originalValue,
                    updatedValue,
                    StringComparison.Ordinal));
    }
}
