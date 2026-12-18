using System;

namespace MaternityManagementSystem.Services;

internal static class SafeUserFacingErrors
{
    private const string UserFacingMarker = "Goldi.UserFacingOperationError";

    public static ArgumentException Argument(string message, string? paramName = null) =>
        Mark(new ArgumentException(message, paramName));

    public static InvalidOperationException Rule(string message) =>
        Mark(new InvalidOperationException(message));

    public static string GetMessage(Exception exception, string fallback) =>
        exception.Data[UserFacingMarker] is true
            ? exception.Message
            : fallback;

    public static void TraceFailure(string operation, Exception exception) =>
        System.Diagnostics.Trace.WriteLine(
            $"Goldi operation failed; operation={operation}; " +
            $"exceptionType={exception.GetType().FullName}");

    private static T Mark<T>(T exception)
        where T : Exception
    {
        exception.Data[UserFacingMarker] = true;
        return exception;
    }
}
