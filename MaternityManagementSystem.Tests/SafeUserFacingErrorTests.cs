using MaternityManagementSystem.Models;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Tests;

public sealed class SafeUserFacingErrorTests
{
    [Fact]
    public void UnexpectedException_UsesSafeFallbackInsteadOfTechnicalMessage()
    {
        var exception = new InvalidOperationException(
            "SQLite failure at C:\\ProgramData\\Goldi\\clinic.db; SELECT * FROM Patients");

        string message = SafeUserFacingErrors.GetMessage(
            exception,
            "Unable to complete this operation.");

        Assert.Equal("Unable to complete this operation.", message);
        Assert.DoesNotContain("clinic.db", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SELECT", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ApplicationAuthoredValidationError_PreservesUsefulMessage()
    {
        ArgumentException exception = SafeUserFacingErrors.Argument(
            "This username is already taken.");

        string message = SafeUserFacingErrors.GetMessage(
            exception,
            "Unable to create the account.");

        Assert.Equal("This username is already taken.", message);
        Assert.IsType<ArgumentException>(exception);
    }

    [Fact]
    public void HardwareConnectionFailure_DoesNotExposeExceptionDetails()
    {
        var exception = new InvalidOperationException(
            "C:\\internal\\Goldi\\clinic.db: SQLITE_ERROR");

        string message = HardwareDiagnosticsViewModel.DescribeConnectionFailure(exception);

        Assert.DoesNotContain("clinic.db", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SQLITE_ERROR", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HardwareCommunicationSummary_DoesNotExposeRawPayloadOrException()
    {
        var error = new Esp32CommunicationError(
            "PARSE_FAILED",
            "Patient payload raw value",
            new IOException("C:\\private\\serial.log"));

        string message = HardwareDiagnosticsViewModel.FormatCommunicationError(error);

        Assert.DoesNotContain("Patient payload", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("serial.log", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PARSE_FAILED", message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(DatabaseRestoreOutcome.Completed, DatabaseRestoreState.Completed)]
    [InlineData(DatabaseRestoreOutcome.RecoveryRequired, DatabaseRestoreState.RecoveryRequired)]
    [InlineData(DatabaseRestoreOutcome.RolledBack, DatabaseRestoreState.RolledBack)]
    [InlineData(DatabaseRestoreOutcome.Rejected, DatabaseRestoreState.AbortedBeforeReplacement)]
    public void RestoreStatus_DoesNotExposeResultPathsOrRawDetails(
        DatabaseRestoreOutcome outcome,
        DatabaseRestoreState state)
    {
        var result = new DatabaseRestoreResult(
            "synthetic-operation",
            state,
            outcome,
            BackupAuthenticityStatus.Unverified,
            "SQLite error at C:\\ProgramData\\Goldi\\clinic.db",
            "C:\\ProgramData\\Goldi\\Backups\\safety.db",
            "C:\\ProgramData\\Goldi\\restore.journal.json");

        string message = SystemSettingsViewModel.FormatRestoreStatusMessage(result);

        Assert.DoesNotContain("clinic.db", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("safety.db", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("restore.journal", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SQLite error", message, StringComparison.OrdinalIgnoreCase);
    }
}
