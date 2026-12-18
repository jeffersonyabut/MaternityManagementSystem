
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Dialogs;

public partial class AppointmentManageDialog : GoldiModalWindow
{
    private Appointment? _appointment;
    private DateOnly _originalAppointmentDate;
    private TimeOnly _originalStartTime;
    private TimeSpan _originalDuration;
    private int _availabilityRequestId;
    private bool _isPopulatingFields;

    private readonly ObservableCollection<TimeOnly> _availableStartTimes = new();

    public AppointmentService? AppointmentService { get; set; }

    private static readonly string[] EditableStatuses =
    [
        "Scheduled",
        "Confirmed",
        "Completed",
        "No-show"
    ];

    public AppointmentManageDialog()
    {
        InitializeComponent();

        StatusComboBox.ItemsSource = EditableStatuses;

        Loaded += AppointmentManageDialog_Loaded;
    }

    private async void AppointmentManageDialog_Loaded(
        object sender,
        RoutedEventArgs e)
    {
        if (DataContext is not Appointment appointment)
        {
            MessageBox.Show(
                "The appointment record could not be loaded.",
                "Manage Appointment",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Close();
            return;
        }

        _appointment = appointment;
        _originalAppointmentDate = appointment.AppointmentDate;
        _originalStartTime = appointment.StartTime;
        int defaultDuration = AppointmentService is null
            ? SystemSettingService.DefaultAppointmentDurationMinutes
            : await AppointmentService.GetDefaultAppointmentDurationMinutesAsync();
        _originalDuration = appointment.EndTime is TimeOnly endTime &&
                            endTime > appointment.StartTime
            ? endTime.ToTimeSpan() - appointment.StartTime.ToTimeSpan()
            : TimeSpan.FromMinutes(defaultDuration);

        await PopulateFieldsAsync(appointment);
    }

    // POPULATE FIELDS

    private async Task PopulateFieldsAsync(Appointment appointment)
    {
        _isPopulatingFields = true;
        var patient = appointment.Patient;

        PatientNameText.Text = patient is null
            ? "Patient information unavailable"
            : string.Join(
                " ",
                new[]
                {
                    patient.FirstName,
                    patient.MiddleName,
                    patient.LastName
                }.Where(name => !string.IsNullOrWhiteSpace(name)));

        PatientNumberText.Text = patient is null
            ? "Patient number unavailable"
            : $"Patient No. {patient.PatientNumber}";

        AppointmentDatePicker.SelectedDate =
            appointment.AppointmentDate.ToDateTime(
                TimeOnly.MinValue);

        StartTimeComboBox.ItemsSource = _availableStartTimes;
        StartTimeComboBox.SelectedItem = appointment.StartTime;

        PurposeTextBox.Text = appointment.Purpose;
        NotesTextBox.Text = appointment.Notes ?? string.Empty;

        StatusComboBox.SelectedItem = appointment.Status;
        AttendanceStatusText.Text = appointment.AttendanceStatus.ToString();
        CorrectNoShowButton.Visibility = appointment.Status == "No-show"
            ? Visibility.Visible
            : Visibility.Collapsed;
        MarkArrivedButton.IsEnabled =
            !appointment.IsArchived &&
            appointment.AttendanceStatus == AppointmentAttendanceStatus.NotRecorded &&
            appointment.Status is "Scheduled" or "Confirmed";

        _isPopulatingFields = false;
        await RefreshAvailableStartTimesAsync(appointment.StartTime);
    }

    private async void AppointmentDatePicker_SelectedDateChanged(
        object sender,
        System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isPopulatingFields || _appointment is null)
        {
            return;
        }

        await RefreshAvailableStartTimesAsync(
            StartTimeComboBox.SelectedItem is TimeOnly selected ? selected : null);
    }

    private async Task RefreshAvailableStartTimesAsync(TimeOnly? requestedSelection)
    {
        int requestId = ++_availabilityRequestId;
        DateOnly? selectedDate = AppointmentDatePicker.SelectedDate is DateTime dateTime
            ? DateOnly.FromDateTime(dateTime)
            : null;

        StartTimeComboBox.IsEnabled = false;
        _availableStartTimes.Clear();
        StartTimeComboBox.SelectedItem = null;

        if (!selectedDate.HasValue || _appointment is null || AppointmentService is null)
        {
            AvailabilityMessageText.Text = "Select an appointment date to view available times.";
            return;
        }

        AvailabilityMessageText.Text = "Loading available appointment times...";
        try
        {
            bool unchangedSchedule =
                selectedDate.Value == _originalAppointmentDate &&
                requestedSelection == _originalStartTime;

            IReadOnlyList<TimeOnly> available =
                await AppointmentService.GetAvailableAppointmentStartTimesAsync(
                    selectedDate.Value,
                    excludingAppointmentId: _appointment.Id,
                    appointmentDuration: unchangedSchedule ? _originalDuration : null,
                    preserveStartTime: unchangedSchedule ? _originalStartTime : null);

            if (requestId != _availabilityRequestId)
            {
                return;
            }

            foreach (TimeOnly startTime in available)
            {
                _availableStartTimes.Add(startTime);
            }

            if (requestedSelection.HasValue &&
                _availableStartTimes.Contains(requestedSelection.Value))
            {
                StartTimeComboBox.SelectedItem = requestedSelection.Value;
                AvailabilityMessageText.Text = "Select an available start time.";
            }
            else if (requestedSelection.HasValue)
            {
                AvailabilityMessageText.Text =
                    "The previously selected time is no longer available. Choose another time.";
            }
            else
            {
                AvailabilityMessageText.Text = _availableStartTimes.Count == 0
                    ? "No appointment times are available on this date."
                    : "Select an available start time.";
            }

            StartTimeComboBox.IsEnabled = _availableStartTimes.Count > 0;
        }
        catch (Exception)
        {
            if (requestId == _availabilityRequestId)
            {
                _availableStartTimes.Clear();
                StartTimeComboBox.SelectedItem = null;
                AvailabilityMessageText.Text =
                    "Unable to load available times. Please try again.";
            }
        }
    }

    private async void MarkArrived_Click(object sender, RoutedEventArgs e)
    {
        await UpdateWorkflowAsync(async () =>
            await AppointmentService!.MarkAppointmentArrivedAsync(_appointment!.Id));
    }

    private async void CorrectNoShow_Click(object sender, RoutedEventArgs e)
    {
        if (_appointment is null || AppointmentService is null)
        {
            ShowError("Appointment correction service is unavailable.");
            return;
        }

        var reasonDialog = new CustomDialog { Owner = this };
        reasonDialog.Configure(
            title: "Correct No-show Status",
            message: "Correct this No-show to Completed. A reason is required and the original automatic detection will remain in the audit history.",
            confirmText: "Correct Status",
            cancelText: "Keep No-show",
            showCancel: true,
            showInput: true,
            inputPlaceholder: "Enter correction reason...",
            requireInput: true);
        reasonDialog.SetSemanticAppearance("i", "StatusWarningAccent");
        if (reasonDialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            await AppointmentService.CorrectNoShowToCompletedAsync(
                _appointment.Id,
                reasonDialog.InputValue.Trim());
            DialogResult = true;
            Close();
        }
        catch (Exception exception)
        {
            SafeUserFacingErrors.TraceFailure("appointment no-show correction", exception);
            ShowError(SafeUserFacingErrors.GetMessage(
                exception,
                "Goldi could not confirm the correction. Check the appointment status before trying again."));
        }
    }

    private async Task UpdateWorkflowAsync(Func<Task> update)
    {
        if (_appointment is null || AppointmentService is null)
        {
            ShowError("Appointment workflow service is unavailable.");
            return;
        }

        try
        {
            await update();
            _appointment = await AppointmentService.GetByIdAsync(_appointment.Id);
            if (_appointment is null)
            {
                ShowError("The appointment could not be reloaded.");
                return;
            }

            await PopulateFieldsAsync(_appointment);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            SafeUserFacingErrors.TraceFailure("appointment workflow update", ex);
            ShowError(SafeUserFacingErrors.GetMessage(
                ex,
                "Goldi could not confirm the appointment update. Check its current status before trying again."));
        }
    }

    // SAVE CHANGES

    private async void SaveChanges_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_appointment is null)
        {
            ShowError("No appointment is currently loaded.");
            return;
        }

        if (AppointmentService is null)
        {
            ShowError("Appointment service is unavailable.");
            return;
        }

        if (AppointmentDatePicker.SelectedDate is not DateTime selectedDate)
        {
            ShowError("Please select an appointment date.");
            return;
        }

        if (StartTimeComboBox.SelectedItem is not TimeOnly startTime)
        {
            ShowError(AvailabilityMessageText.Text);
            return;
        }

        if (string.IsNullOrWhiteSpace(PurposeTextBox.Text))
        {
            ShowError("Please enter the appointment purpose.");
            return;
        }

        if (StatusComboBox.SelectedItem is not string selectedStatus)
        {
            ShowError("Please select an appointment status.");
            return;
        }

        string updatedPurpose = PurposeTextBox.Text.Trim();

        string? updatedNotes = string.IsNullOrWhiteSpace(NotesTextBox.Text)
            ? null
            : NotesTextBox.Text.Trim();

        DateOnly updatedDate = DateOnly.FromDateTime(selectedDate);

        bool hasChanges =
            _appointment.AppointmentDate != updatedDate ||
            _appointment.StartTime != startTime ||
            _appointment.Purpose != updatedPurpose ||
            (_appointment.Notes ?? string.Empty) !=
                (updatedNotes ?? string.Empty) ||
            _appointment.Status != selectedStatus;

        if (!hasChanges)
        {
            MessageBox.Show(
                "No changes were detected. The appointment remains unchanged.",
                "No Changes to Save",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            return;
        }

        var updatedAppointment = new Appointment
        {
            Id = _appointment.Id,

            PatientId = _appointment.PatientId,
            PregnancyId = _appointment.PregnancyId,

            AppointmentDate = updatedDate,
            StartTime = startTime,
            Purpose = updatedPurpose,
            Notes = updatedNotes,

            Status = selectedStatus,

            CancellationReason = _appointment.CancellationReason
        };

        try
        {
            await AppointmentService.UpdateAppointmentAsync(
                updatedAppointment);

            ShowSuccess(
                "Appointment Updated",
                "The appointment details have been updated successfully.");

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            SafeUserFacingErrors.TraceFailure("appointment save", ex);
            ShowError(SafeUserFacingErrors.GetMessage(
                ex,
                "Goldi could not confirm the appointment update. Check its current status before trying again."));
        }
    }

    // CANCEL APPOINTMENT

    private async void CancelAppointment_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_appointment is null)
        {
            ShowError("No appointment is currently loaded.");
            return;
        }

        if (AppointmentService is null)
        {
            ShowError("Appointment service is unavailable.");
            return;
        }

        var reasonDialog = new CustomDialog
        {
            Owner = this
        };

        reasonDialog.Configure(
            title: "Cancel Appointment",
            message: "Please provide a reason for cancelling this appointment. This information will be saved in the appointment record.",
            confirmText: "Confirm Cancellation",
            cancelText: "Keep Appointment",
            showCancel: true,
            showInput: true,
            inputPlaceholder: "Enter cancellation reason...",
            requireInput: true);

        reasonDialog.SetSemanticAppearance("!", "StatusErrorAccent", destructive: true);

        if (reasonDialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            await AppointmentService.CancelAppointmentAsync(
                _appointment.Id,
                reasonDialog.InputValue.Trim());

            ShowSuccess(
                "Appointment Cancelled",
                "The appointment has been cancelled successfully.");

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            SafeUserFacingErrors.TraceFailure("appointment cancellation", ex);
            ShowError(SafeUserFacingErrors.GetMessage(
                ex,
                "Goldi could not confirm the cancellation. Check the appointment status before trying again."));
        }
    }

    // ARCHIVE APPOINTMENT

    private async void ArchiveAppointment_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_appointment is null)
        {
            ShowError("No appointment is currently loaded.");
            return;
        }

        if (AppointmentService is null)
        {
            ShowError("Appointment service is unavailable.");
            return;
        }

        var reasonDialog = new CustomDialog
        {
            Owner = this
        };

        reasonDialog.Configure(
            title: "Archive Appointment",
            message: "Please provide a reason for archiving this appointment. The record will be removed from the active appointment overview but retained in the system history.",
            confirmText: "Archive Appointment",
            cancelText: "Keep Appointment",
            showCancel: true,
            showInput: true,
            inputPlaceholder: "Enter archive reason...",
            requireInput: true);

        reasonDialog.SetSemanticAppearance("!", "StatusWarningAccent");

        if (reasonDialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            await AppointmentService.ArchiveAppointmentAsync(
                _appointment.Id,
                reasonDialog.InputValue.Trim());

            ShowSuccess(
                "Appointment Archived",
                "The appointment has been archived successfully.");

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            SafeUserFacingErrors.TraceFailure("appointment archive", ex);
            ShowError(SafeUserFacingErrors.GetMessage(
                ex,
                "Goldi could not confirm the archive. Check the appointment status before trying again."));
        }
    }

    // SUCCESS DIALOG

    private void ShowSuccess(
        string title,
        string message)
    {
        var successDialog = new CustomDialog
        {
            Owner = this
        };

        successDialog.Configure(
            title: title,
            message: message,
            confirmText: "Done",
            showCancel: false,
            showInput: false);

        successDialog.SetSemanticAppearance("✓", "StatusSuccessAccent");

        successDialog.ShowDialog();
    }

    // CLOSE

    private void CloseButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        Close();
    }

    // ERROR MESSAGE

    private void ShowError(string message)
    {
        MessageBox.Show(
            message,
            "Appointment Management",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }
}
