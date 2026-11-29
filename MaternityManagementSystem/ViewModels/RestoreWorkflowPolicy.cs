using MaternityManagementSystem.Models;

namespace MaternityManagementSystem.ViewModels;

/// <summary>Pure eligibility rules shared by the restore UI and its tests.</summary>
public static class RestoreWorkflowPolicy
{
    public static bool CanAcknowledge(DatabaseBackupValidationResult? validation) =>
        validation is { IsEligible: true, Authenticity: BackupAuthenticityStatus.Unverified };

    public static bool CanRequestRestore(
        DatabaseBackupValidationResult? validation,
        bool authenticityAcknowledged,
        bool finalConfirmation,
        bool isBusy) =>
        !isBusy &&
        validation is { IsEligible: true, Authenticity: not BackupAuthenticityStatus.Failed } &&
        (validation.Authenticity != BackupAuthenticityStatus.Unverified || authenticityAcknowledged) &&
        finalConfirmation;
}
