using MaternityManagementSystem.Models;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Tests;

public sealed class RestoreWorkflowPolicyTests
{
    private static DatabaseBackupValidationResult Eligible(
        BackupAuthenticityStatus authenticity = BackupAuthenticityStatus.Verified) =>
        new(DatabaseBackupValidationStatus.Eligible, "Eligible", "backup.db", null, null, 0)
        { Authenticity = authenticity };

    [Fact]
    public void InvalidIncompatibleAndTimedOutBackupsCannotProceed()
    {
        foreach (DatabaseBackupValidationStatus status in new[]
                 {
                     DatabaseBackupValidationStatus.InvalidSqliteDatabase,
                     DatabaseBackupValidationStatus.IncompatibleDatabaseVersion,
                     DatabaseBackupValidationStatus.ValidationTimedOut
                 })
        {
            var result = Eligible() with { Status = status };
            Assert.False(RestoreWorkflowPolicy.CanRequestRestore(result, true, true, false));
        }
    }

    [Fact]
    public void UnsignedBackupRequiresSeparateAcknowledgement()
    {
        var result = Eligible(BackupAuthenticityStatus.Unverified);
        Assert.True(RestoreWorkflowPolicy.CanAcknowledge(result));
        Assert.False(RestoreWorkflowPolicy.CanRequestRestore(result, false, true, false));
        Assert.True(RestoreWorkflowPolicy.CanRequestRestore(result, true, true, false));
    }

    [Fact]
    public void AcknowledgementCannotOverrideFailedValidationOrAuthenticity()
    {
        var invalid = Eligible(BackupAuthenticityStatus.Unverified) with
        { Status = DatabaseBackupValidationStatus.ForeignKeyIntegrityFailure };
        var failedAuthenticity = Eligible(BackupAuthenticityStatus.Failed);
        Assert.False(RestoreWorkflowPolicy.CanRequestRestore(invalid, true, true, false));
        Assert.False(RestoreWorkflowPolicy.CanAcknowledge(invalid));
        Assert.False(RestoreWorkflowPolicy.CanRequestRestore(failedAuthenticity, true, true, false));
    }

    [Fact]
    public void FinalConfirmationAndIdleStateAreRequired()
    {
        var result = Eligible();
        Assert.False(RestoreWorkflowPolicy.CanRequestRestore(result, false, false, false));
        Assert.False(RestoreWorkflowPolicy.CanRequestRestore(result, false, true, true));
        Assert.True(RestoreWorkflowPolicy.CanRequestRestore(result, false, true, false));
    }
}
