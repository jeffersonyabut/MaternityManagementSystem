using System.Windows;
using System.Windows.Controls;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Views;

public partial class HardwareDiagnosticsView : UserControl
{
    private readonly HardwareDiagnosticsViewModel _viewModel;
    private readonly string _traceId = Guid.NewGuid().ToString("N")[..8];
    private int _disposeStarted;

    public HardwareDiagnosticsView(HardwareDiagnosticsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Unloaded += HardwareDiagnosticsView_Unloaded;
        TraceLifecycle("view created");
    }

    private async void HardwareDiagnosticsView_Unloaded(
        object sender,
        RoutedEventArgs e)
    {
        TraceLifecycle("Unloaded event received");
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
        {
            TraceLifecycle("duplicate Unloaded event ignored");
            return;
        }

        Unloaded -= HardwareDiagnosticsView_Unloaded;
        TraceLifecycle("disposing view model from Unloaded");
        try
        {
            await _viewModel.DisposeAsync();
            TraceLifecycle("view model disposed after Unloaded");
        }
        catch (Exception exception)
        {
            TraceLifecycle("view model disposal failed", exception);
        }
    }

    private void TraceLifecycle(string eventName, Exception? exception = null)
    {
        string message =
            $"[{DateTimeOffset.UtcNow:O}] [ESP32-View {_traceId}] {eventName}; " +
            $"dispatcherThread={Dispatcher.CheckAccess()}";
        if (exception is not null)
        {
            message += $"; exceptionType={exception.GetType().FullName}";
        }

        System.Diagnostics.Trace.WriteLine(message);
    }
}
