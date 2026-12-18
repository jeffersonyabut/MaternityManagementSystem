
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Themes;
using SkiaSharp;
using System.Windows.Media;

namespace MaternityManagementSystem.ViewModels;

public partial class DashboardViewModel : ObservableObject
{
    private readonly IDashboardAnalyticsService _analyticsService;
    private EffectiveTheme _theme = EffectiveTheme.Light;

    [ObservableProperty]
    private int totalPatients;

    [ObservableProperty]
    private int activePregnancies;

    [ObservableProperty]
    private int deliveriesThisMonth;

    [ObservableProperty]
    private int todaysAppointments;

    [ObservableProperty]
    private int totalPrenatalVisits;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    private bool hasLoadedData;

    [ObservableProperty]
    private bool hasRegistrationData;

    [ObservableProperty]
    private bool hasPrenatalVisitData;

    [ObservableProperty]
    private bool hasAppointmentData;

    [ObservableProperty]
    private bool hasUpcomingAppointments;

    [ObservableProperty]
    private SolidColorPaint chartLegendTextPaint = new(SKColors.Black);

    [ObservableProperty]
    private SolidColorPaint chartTooltipTextPaint = new(SKColors.Black);

    [ObservableProperty]
    private SolidColorPaint chartTooltipBackgroundPaint = new(SKColors.White);

    [ObservableProperty]
    private SolidColorPaint chartLegendBackgroundPaint = new(SKColors.White);

    [ObservableProperty]
    private string? errorMessage;

    public bool IsInitialLoading => IsLoading && !HasLoadedData;

    public bool IsRefreshing => IsLoading && HasLoadedData;

    [ObservableProperty]
    private Axis[] registrationXAxis = { new Axis() };

    [ObservableProperty]
    private Axis[] registrationYAxis = { new Axis() };

    [ObservableProperty]
    private Axis[] prenatalXAxis = { new Axis() };

    [ObservableProperty]
    private Axis[] prenatalYAxis = { new Axis() };

    public ObservableCollection<MonthlyStatistic> MonthlyRegistrations { get; } = new();

    public ObservableCollection<MonthlyStatistic> MonthlyPrenatalVisits { get; } = new();

    public ObservableCollection<AppointmentStatusStatistic> AppointmentDistribution { get; } = new();

    public ObservableCollection<UpcomingAppointment> UpcomingAppointments { get; } = new();

    public ObservableCollection<ISeries> RegistrationSeries { get; } = new();

    public ObservableCollection<ISeries> PrenatalVisitSeries { get; } = new();

    public ObservableCollection<ISeries> AppointmentStatusSeries { get; } = new();

    public DashboardViewModel(IDashboardAnalyticsService analyticsService)
    {
        ArgumentNullException.ThrowIfNull(analyticsService);
        _analyticsService = analyticsService;
    }

    public void ApplyLightAppearance()
        => ApplyAppearance(EffectiveTheme.Light);

    public void ApplyAppearance(EffectiveTheme theme)
    {
        _theme = theme;
        ChartLegendTextPaint = new SolidColorPaint(GetSkiaColor(AccentColorRole.ChartPrimaryLabel));
        ChartTooltipTextPaint = new SolidColorPaint(GetSkiaColor(AccentColorRole.ChartPrimaryLabel));
        ChartTooltipBackgroundPaint = new SolidColorPaint(GetSkiaColor(AccentColorRole.ChartSurface));
        ChartLegendBackgroundPaint = new SolidColorPaint(GetSkiaColor(AccentColorRole.ChartSurface));
        if (HasLoadedData)
        {
            UpdateChartAppearance();
        }
    }

    partial void OnIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsInitialLoading));
        OnPropertyChanged(nameof(IsRefreshing));
    }

    partial void OnHasLoadedDataChanged(bool value)
    {
        OnPropertyChanged(nameof(IsInitialLoading));
        OnPropertyChanged(nameof(IsRefreshing));
    }

    public async Task LoadDashboardAsync()
    {
        if (IsLoading)
        {
            return;
        }

        try
        {
            IsLoading = true;
            ErrorMessage = null;

            var data = await _analyticsService.GetDashboardDataAsync();

            TotalPatients = data.TotalPatients;
            ActivePregnancies = data.ActivePregnancies;
            DeliveriesThisMonth = data.DeliveriesThisMonth;
            TodaysAppointments = data.TodaysAppointments;
            TotalPrenatalVisits = data.TotalPrenatalVisits;

            ReplaceItems(MonthlyRegistrations, data.MonthlyRegistrations);
            ReplaceItems(MonthlyPrenatalVisits, data.MonthlyPrenatalVisits);
            ReplaceItems(AppointmentDistribution, data.AppointmentDistribution);
            ReplaceItems(UpcomingAppointments, data.UpcomingAppointments);

            HasRegistrationData = MonthlyRegistrations.Any(item => item.Count > 0);
            HasPrenatalVisitData = MonthlyPrenatalVisits.Any(item => item.Count > 0);
            HasAppointmentData = AppointmentDistribution.Any(item => item.Count > 0);
            HasUpcomingAppointments = UpcomingAppointments.Count > 0;

            UpdateRegistrationChart();
            UpdatePrenatalVisitChart();
            UpdateAppointmentStatusChart();

            HasLoadedData = true;
        }
        catch (UnauthorizedAccessException)
        {
            // Allow DashboardWindow to handle session expiration.
            throw;
        }
        catch (Exception)
        {
            ErrorMessage =
                "Dashboard information could not be loaded. Please try again.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void UpdateRegistrationChart()
    {
        RegistrationSeries.Clear();

        SKColor seriesColor = GetSkiaColor(AccentColorRole.PatientChart);
        SKColor labelColor = GetSkiaColor(AccentColorRole.ChartLabel);
        SKColor gridColor = GetSkiaColor(AccentColorRole.ChartGrid);

        RegistrationSeries.Add(new LineSeries<int>
        {
            Name = "New Patients",
            Values = MonthlyRegistrations
                .Select(item => item.Count)
                .ToArray(),
            LineSmoothness = 0.35,
            Stroke = new SolidColorPaint(seriesColor)
            {
                StrokeThickness = 3
            },
            Fill = new SolidColorPaint(new SKColor(
                seriesColor.Red,
                seriesColor.Green,
                seriesColor.Blue,
                30)),
            GeometrySize = 10,
            GeometryFill = new SolidColorPaint(seriesColor),
            GeometryStroke = new SolidColorPaint(GetSkiaColor(AccentColorRole.ChartSurface))
            {
                StrokeThickness = 2
            }
        });

        RegistrationXAxis = new[]
        {
            new Axis
            {
                Labels = MonthlyRegistrations
                    .Select(item => item.Label)
                    .ToArray(),
                LabelsPaint = new SolidColorPaint(labelColor),
                TextSize = 11,
                SeparatorsPaint = null,
                ZeroPaint = new SolidColorPaint(gridColor)
            }
        };

        RegistrationYAxis = new[]
        {
            new Axis
            {
                MinLimit = 0,
                LabelsPaint = new SolidColorPaint(labelColor),
                TextSize = 11,
                SeparatorsPaint = new SolidColorPaint(gridColor)
                {
                    StrokeThickness = 1
                },
                ZeroPaint = new SolidColorPaint(gridColor)
            }
        };
    }

    private void UpdatePrenatalVisitChart()
    {
        PrenatalVisitSeries.Clear();

        SKColor seriesColor = GetSkiaColor(AccentColorRole.PrenatalChart);
        SKColor labelColor = GetSkiaColor(AccentColorRole.ChartLabel);
        SKColor gridColor = GetSkiaColor(AccentColorRole.ChartGrid);

        PrenatalVisitSeries.Add(new ColumnSeries<int>
        {
            Name = "Prenatal Visits",
            Values = MonthlyPrenatalVisits
                .Select(item => item.Count)
                .ToArray(),
            Fill = new SolidColorPaint(seriesColor),
            Stroke = null,
            Padding = 10,
            Rx = 6,
            Ry = 6
        });

        PrenatalXAxis = new[]
        {
            new Axis
            {
                Labels = MonthlyPrenatalVisits
                    .Select(item => item.Label)
                    .ToArray(),
                LabelsPaint = new SolidColorPaint(labelColor),
                TextSize = 11,
                SeparatorsPaint = null,
                ZeroPaint = new SolidColorPaint(gridColor)
            }
        };

        PrenatalYAxis = new[]
        {
            new Axis
            {
                MinLimit = 0,
                LabelsPaint = new SolidColorPaint(labelColor),
                TextSize = 11,
                SeparatorsPaint = new SolidColorPaint(gridColor)
                {
                    StrokeThickness = 1
                },
                ZeroPaint = new SolidColorPaint(gridColor)
            }
        };
    }

    private void UpdateAppointmentStatusChart()
    {
        AppointmentStatusSeries.Clear();

        var statuses = new[]
        {
            (Name: "Scheduled", Accent: AccentColorRole.AppointmentScheduled),
            (Name: "Confirmed", Accent: AccentColorRole.AppointmentConfirmed),
            (Name: "Completed", Accent: AccentColorRole.AppointmentCompleted),
            (Name: "Cancelled", Accent: AccentColorRole.AppointmentCancelled),
            (Name: "No-show", Accent: AccentColorRole.AppointmentNoShow)
        };

        foreach (var status in statuses)
        {
            int count = AppointmentDistribution
                .FirstOrDefault(item => item.Status == status.Name)?.Count ?? 0;

            AppointmentStatusSeries.Add(new PieSeries<int>
            {
                Name = status.Name,
                Values = new[] { count },
                IsHoverable = count > 0,
                IsVisibleAtLegend = true,
                MaxRadialColumnWidth = 40,
                Pushout = 2,
                Fill = new SolidColorPaint(GetSkiaColor(status.Accent)),
                Stroke = new SolidColorPaint(GetSkiaColor(AccentColorRole.ChartSurface))
                {
                    StrokeThickness = 3
                },
                AnimationsSpeed = TimeSpan.FromMilliseconds(500)
            });
        }
    }

    private void UpdateChartAppearance()
    {
        SKColor labelColor = GetSkiaColor(AccentColorRole.ChartLabel);
        SKColor gridColor = GetSkiaColor(AccentColorRole.ChartGrid);
        SKColor chartSurfaceColor = GetSkiaColor(AccentColorRole.ChartSurface);

        if (RegistrationSeries.OfType<LineSeries<int>>().FirstOrDefault() is { } registrationSeries)
        {
            SKColor seriesColor = GetSkiaColor(AccentColorRole.PatientChart);
            registrationSeries.Stroke = new SolidColorPaint(seriesColor)
            {
                StrokeThickness = 3
            };
            registrationSeries.Fill = new SolidColorPaint(new SKColor(
                seriesColor.Red,
                seriesColor.Green,
                seriesColor.Blue,
                30));
            registrationSeries.GeometryFill = new SolidColorPaint(seriesColor);
            registrationSeries.GeometryStroke = new SolidColorPaint(chartSurfaceColor)
            {
                StrokeThickness = 2
            };
        }

        if (PrenatalVisitSeries.OfType<ColumnSeries<int>>().FirstOrDefault() is { } prenatalSeries)
        {
            prenatalSeries.Fill = new SolidColorPaint(GetSkiaColor(AccentColorRole.PrenatalChart));
        }

        foreach (var series in AppointmentStatusSeries.OfType<PieSeries<int>>())
        {
            series.Stroke = new SolidColorPaint(chartSurfaceColor)
            {
                StrokeThickness = 3
            };
        }

        foreach (var axis in RegistrationXAxis.Concat(RegistrationYAxis)
                     .Concat(PrenatalXAxis).Concat(PrenatalYAxis))
        {
            axis.LabelsPaint = new SolidColorPaint(labelColor);
            if (axis.SeparatorsPaint is not null)
            {
                axis.SeparatorsPaint = new SolidColorPaint(gridColor)
                {
                    StrokeThickness = 1
                };
            }

            axis.ZeroPaint = new SolidColorPaint(gridColor)
            {
                StrokeThickness = 1
            };
        }
    }

    private static void ReplaceItems<T>(
        ObservableCollection<T> collection,
        IEnumerable<T> items)
    {
        collection.Clear();

        foreach (var item in items)
        {
            collection.Add(item);
        }
    }

    private SKColor GetSkiaColor(AccentColorRole role)
    {
        Color color = AccentColorCatalog.GetColor(role, _theme);

        return new SKColor(color.R, color.G, color.B, color.A);
    }
}
