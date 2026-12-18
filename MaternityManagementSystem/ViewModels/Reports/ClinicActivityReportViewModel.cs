
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using MaternityManagementSystem.Models.Reports;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Services.Reports;
using MaternityManagementSystem.Themes;
using SkiaSharp;
using System.Windows.Media;

namespace MaternityManagementSystem.ViewModels.Reports;

public partial class ClinicActivityReportViewModel : ObservableObject
{
    private readonly ClinicActivityReportService _reportService;
    private readonly RegionalSettingsService _regionalSettingsService;
    private EffectiveTheme _theme;

    [ObservableProperty]
    private DateTime? startDate;

    [ObservableProperty]
    private DateTime? endDate;

    [ObservableProperty]
    private ClinicActivityReport? report;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private Axis[] monthlyActivityXAxes = { new Axis() };

    [ObservableProperty]
    private Axis[] monthlyActivityYAxes = { new Axis() };

    public ObservableCollection<ISeries> MonthlyActivitySeries { get; } = new();

    public bool HasGeneratedReport => Report is not null;

    public bool IsNotLoading => !IsLoading;

    public bool HasMonthlyActivity =>
        Report is not null && Report.MonthlyActivity.Count > 0;

    public string GeneratedAtDisplay =>
        Report is null
            ? string.Empty
            : _regionalSettingsService.FormatDateTime(
                Report.GeneratedAtUtc);

    public string StartDateDisplay =>
        Report?.StartDate is DateOnly startDate
            ? _regionalSettingsService.FormatDate(startDate)
            : "All dates";

    public string EndDateDisplay =>
        Report?.EndDate is DateOnly endDate
            ? _regionalSettingsService.FormatDate(endDate)
            : "All dates";

    public ClinicActivityReportViewModel(
        ClinicActivityReportService reportService,
        RegionalSettingsService regionalSettingsService,
        EffectiveTheme theme = EffectiveTheme.Light)
    {
        ArgumentNullException.ThrowIfNull(reportService);
        ArgumentNullException.ThrowIfNull(regionalSettingsService);

        _reportService = reportService;
        _regionalSettingsService = regionalSettingsService;
        _theme = theme;
    }

    public void ApplyAppearance(EffectiveTheme theme)
    {
        _theme = theme;
        if (Report is not null) UpdateMonthlyActivityChart();
    }

    partial void OnReportChanged(ClinicActivityReport? value)
    {
        OnPropertyChanged(nameof(HasGeneratedReport));
        OnPropertyChanged(nameof(HasMonthlyActivity));
        OnPropertyChanged(nameof(GeneratedAtDisplay));
        OnPropertyChanged(nameof(StartDateDisplay));
        OnPropertyChanged(nameof(EndDateDisplay));

        UpdateMonthlyActivityChart();
    }

    partial void OnIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNotLoading));
    }

    private void UpdateMonthlyActivityChart()
    {
        MonthlyActivitySeries.Clear();

        if (Report is null || Report.MonthlyActivity.Count == 0)
        {
            MonthlyActivityXAxes = new[]
            {
                new Axis()
            };

            MonthlyActivityYAxes = new[]
            {
                new Axis()
            };

            return;
        }

        var monthlyData = Report.MonthlyActivity;

        MonthlyActivitySeries.Add(new ColumnSeries<int>
        {
            Name = "Patient Registrations",
            Values = monthlyData.Select(x => x.PatientRegistrations).ToArray(),
            Fill = new SolidColorPaint(GetSkiaColor(AccentColorRole.PatientChart)),
            Stroke = null,
            Padding = 5,
            Rx = 4,
            Ry = 4
        });

        MonthlyActivitySeries.Add(new ColumnSeries<int>
        {
            Name = "Pregnancy Records",
            Values = monthlyData.Select(x => x.PregnancyRecords).ToArray(),
            Fill = new SolidColorPaint(GetSkiaColor(AccentColorRole.ActivePregnancyMetric)),
            Stroke = null,
            Padding = 5,
            Rx = 4,
            Ry = 4
        });

        MonthlyActivitySeries.Add(new ColumnSeries<int>
        {
            Name = "Prenatal Visits",
            Values = monthlyData.Select(x => x.PrenatalVisits).ToArray(),
            Fill = new SolidColorPaint(GetSkiaColor(AccentColorRole.PrenatalChart)),
            Stroke = null,
            Padding = 5,
            Rx = 4,
            Ry = 4
        });

        MonthlyActivitySeries.Add(new ColumnSeries<int>
        {
            Name = "Laboratory Records",
            Values = monthlyData.Select(x => x.LaboratoryResults).ToArray(),
            Fill = new SolidColorPaint(GetSkiaColor(AccentColorRole.AppointmentCompleted)),
            Stroke = null,
            Padding = 5,
            Rx = 4,
            Ry = 4
        });

        MonthlyActivitySeries.Add(new ColumnSeries<int>
        {
            Name = "Appointments",
            Values = monthlyData.Select(x => x.Appointments).ToArray(),
            Fill = new SolidColorPaint(GetSkiaColor(AccentColorRole.AppointmentScheduled)),
            Stroke = null,
            Padding = 5,
            Rx = 4,
            Ry = 4
        });

        MonthlyActivityXAxes = new[]
        {
            new Axis
            {
                Labels = monthlyData
                    .Select(x => x.Month)
                    .ToArray(),

                LabelsPaint = new SolidColorPaint(
                    GetSkiaColor(AccentColorRole.ChartLabel)),

                TextSize = 11,
                SeparatorsPaint = null
            }
        };

        MonthlyActivityYAxes = new[]
        {
            new Axis
            {
                MinLimit = 0,

                LabelsPaint = new SolidColorPaint(
                    GetSkiaColor(AccentColorRole.ChartLabel)),

                TextSize = 11,

                SeparatorsPaint = new SolidColorPaint(
                    GetSkiaColor(AccentColorRole.ChartGrid))
                {
                    StrokeThickness = 1
                }
            }
        };
    }

    private SKColor GetSkiaColor(AccentColorRole role)
    {
        Color color = AccentColorCatalog.GetColor(role, _theme);
        return new SKColor(color.R, color.G, color.B, color.A);
    }

    [RelayCommand]
    private async Task GenerateReportAsync(
        CancellationToken cancellationToken)
    {
        if (IsLoading)
        {
            return;
        }

        if (StartDate.HasValue &&
            EndDate.HasValue &&
            StartDate.Value.Date > EndDate.Value.Date)
        {
            ErrorMessage =
                "The start date cannot be later than the end date.";

            return;
        }

        try
        {
            IsLoading = true;
            ErrorMessage = null;
            Report = null;

            DateOnly? reportStartDate = StartDate.HasValue
                ? DateOnly.FromDateTime(StartDate.Value)
                : null;

            DateOnly? reportEndDate = EndDate.HasValue
                ? DateOnly.FromDateTime(EndDate.Value)
                : null;

            Report = await _reportService.GenerateClinicActivityReportAsync(
                reportStartDate,
                reportEndDate,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = "Report generation was cancelled.";
        }
        catch (Exception ex)
        {
            MaternityManagementSystem.Services.SafeUserFacingErrors.TraceFailure(
                "clinic activity report generation",
                ex);
            ErrorMessage = "Unable to generate the clinic activity report. Please try again.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        StartDate = null;
        EndDate = null;
        Report = null;
        ErrorMessage = null;
    }
}
