using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Models.Reports;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels.Reports;

namespace MaternityManagementSystem.Views.Reports;

/// <summary>
/// Composes the Prenatal Visit report as portrait fixed pages. Pagination and
/// content remain specific to this report; the preview and both print paths
/// consume the same resulting FixedDocument.
/// </summary>
internal sealed class PrenatalVisitReportDocumentComposer
{
    private const double PageWidth = 816;
    private const double PageHeight = 1056;
    private const double Margin = 45;
    private const double ContentWidth = PageWidth - (Margin * 2);
    private const double FooterTop = PageHeight - 56;
    private const double ContentBottom = FooterTop - 18;
    private const double CellHorizontalPadding = 9;
    private const double CellVerticalPadding = 8;
    private const double SectionHeadingHeight = 28;
    private const double TableHeaderHeight = 32;

    private static readonly Brush PrimaryBrush =
        CreateFrozenBrush(Color.FromRgb(38, 38, 38));

    private static readonly Brush LightNeutralBrush =
        CreateFrozenBrush(Color.FromRgb(245, 245, 245));

    private static readonly Brush BorderBrush =
        CreateFrozenBrush(Color.FromRgb(224, 224, 224));

    private readonly PrenatalVisitReport _report;
    private readonly RegionalSettingsService _regionalSettingsService;
    private readonly List<FixedPage> _pages = [];
    private FixedPage _currentPage = null!;
    private double _currentTop;
    private double _pageContentTop;

    private PrenatalVisitReportDocumentComposer(
        PrenatalVisitReport report,
        RegionalSettingsService regionalSettingsService)
    {
        _report = report;
        _regionalSettingsService = regionalSettingsService;
        CreatePage();
    }

    public static FixedDocument Compose(
        PrenatalVisitReport report,
        RegionalSettingsService regionalSettingsService)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(regionalSettingsService);
        ArgumentNullException.ThrowIfNull(report.Patient);
        ArgumentNullException.ThrowIfNull(report.Pregnancy);
        ArgumentNullException.ThrowIfNull(report.PrenatalVisit);

        var composer = new PrenatalVisitReportDocumentComposer(
            report,
            regionalSettingsService);

        composer.AddPatientInformation();
        composer.AddPregnancyInformation();
        composer.AddVisitDetails();
        composer.AddVitalSigns();
        composer.AddLaboratoryResults();
        composer.AddEndMarker();

        return composer.BuildDocument();
    }

    private void CreatePage()
    {
        _currentPage = new FixedPage
        {
            Width = PageWidth,
            Height = PageHeight,
            Background = Brushes.White
        };
        _pages.Add(_currentPage);

        var y = 22d;
        AddPositionedText(
            "Goldi · Clinic Management",
            Margin,
            y,
            ContentWidth,
            15,
            10,
            PrimaryBrush,
            FontWeights.Bold,
            "header");
        y += 22;

        AddPositionedText(
            "PRENATAL VISIT REPORT",
            Margin,
            y,
            ContentWidth,
            26,
            18,
            Brushes.Black,
            FontWeights.Bold,
            "header");
        y += 32;

        var context =
            $"Patient: {GetPatientName()}  |  Patient No.: {Display(_report.Patient.PatientNumber)}  |  " +
            $"Visit date: {FormatDate(_report.PrenatalVisit.VisitDate)}";
        var contextHeight = MeasureTextHeight(context, ContentWidth, 9, FontWeights.SemiBold);
        AddPositionedText(
            context,
            Margin,
            y,
            ContentWidth,
            contextHeight,
            9,
            Brushes.Black,
            FontWeights.SemiBold,
            "header-context");
        y += contextHeight + 4;

        var generated = $"Generated: {FormatDateTime(_report.GeneratedAtUtc)}";
        var generatedHeight = MeasureTextHeight(generated, ContentWidth, 8, FontWeights.Normal);
        AddPositionedText(
            generated,
            Margin,
            y,
            ContentWidth,
            generatedHeight,
            8,
            Brushes.Gray,
            FontWeights.Normal,
            "header");
        y += generatedHeight + 5;

        var generatedBy = ReportPrintComponents.GetGeneratedByText();
        var generatedByHeight = MeasureTextHeight(
            generatedBy,
            ContentWidth,
            10,
            FontWeights.Normal);
        AddPositionedText(
            generatedBy,
            Margin,
            y,
            ContentWidth,
            generatedByHeight,
            10,
            Brushes.Black,
            FontWeights.Normal,
            "header");
        y += generatedByHeight + 5;

        if (_pages.Count > 1)
        {
            const string continuation = "CONTINUED FROM PREVIOUS PAGE";
            AddPositionedText(
                continuation,
                Margin,
                y,
                ContentWidth,
                13,
                8,
                Brushes.Gray,
                FontWeights.Bold,
                "header-continuation");
            y += 15;
        }

        var rule = new Border
        {
            Width = ContentWidth,
            Height = 0.7,
            Background = BorderBrush,
            Tag = "header"
        };
        FixedPage.SetLeft(rule, Margin);
        FixedPage.SetTop(rule, y + 2);
        _currentPage.Children.Add(rule);
        _currentTop = y + 14;
        _pageContentTop = _currentTop;

        if (_currentTop + 36 > ContentBottom)
        {
            throw new InvalidOperationException(
                "Prenatal Visit report identity is too long to fit in the page header.");
        }
    }

    private void AddPatientInformation()
    {
        var primaryFields = new[]
        {
            ("Patient Number", Display(_report.Patient.PatientNumber)),
            ("Patient Name", GetPatientName())
        };
        AddSectionHeading("1. PATIENT INFORMATION", GetRequiredFieldRowHeight(primaryFields));
        AddFieldRow(primaryFields);
        AddFieldRow(
            ("Date of Birth", FormatDate(_report.Patient.DateOfBirth)),
            ("Sex", Display(_report.Patient.Sex)),
            ("Contact Number", Display(_report.Patient.ContactNumber)));
    }

    private void AddPregnancyInformation()
    {
        var fields = new[]
        {
            ("Pregnancy Status", Display(_report.Pregnancy.Status)),
            ("Last Menstrual Period", FormatDate(_report.Pregnancy.LastMenstrualPeriod)),
            ("Estimated Due Date", FormatDate(_report.Pregnancy.EstimatedDueDate))
        };
        AddSectionHeading("2. PREGNANCY INFORMATION", GetRequiredFieldRowHeight(fields));
        AddFieldRow(fields);
    }

    private void AddVisitDetails()
    {
        var visitDate = ("Visit Date", FormatDate(_report.PrenatalVisit.VisitDate));
        AddSectionHeading("3. PRENATAL VISIT DETAILS", GetRequiredFieldRowHeight(visitDate));
        AddFieldRow(visitDate);
        AddWrappedValue(
            "Clinical Notes",
            Display(_report.PrenatalVisit.Notes),
            ContentWidth,
            9,
            "clinical-notes");
    }

    private void AddVitalSigns()
    {
        var rows = _report.VitalSigns.Select(vital => new TableRow(
            [
                FormatDateTime(vital.RecordedAtUtc),
                $"{FormatNumber(vital.SystolicBloodPressure)}/{FormatNumber(vital.DiastolicBloodPressure)}",
                FormatNumber(vital.HeartRate),
                FormatNumber(vital.RespiratoryRate),
                FormatNumber(vital.TemperatureCelsius),
                FormatNumber(vital.OxygenSaturation),
                FormatNumber(vital.WeightKg),
                FormatNumber(vital.FetalHeartRate)
            ])).ToList();

        AddTableSection(
            "4. VITAL SIGNS",
            $"Total vital sign records: {_report.TotalVitalSigns}",
            ["Recorded", "Blood Pressure", "Heart Rate", "Resp. Rate", "Temp. °C", "SpO₂", "Weight", "Fetal HR"],
            rows,
            [100, 100, 65, 65, 65, 55, 70, 70],
            "No records available.",
            "Vital sign");
    }

    private void AddLaboratoryResults()
    {
        var rows = _report.LaboratoryResults.Select(result => new TableRow(
            [
                PrenatalVisitReportViewModel.GetLaboratoryStatusDisplay(result.Status),
                FormatDate(result.RequestedDate),
                FormatDate(result.TestDate),
                Display(result.TestName),
                PrenatalVisitReportViewModel.GetLaboratoryResultDisplay(result.Status, result.Result),
                Display(result.Unit),
                Display(result.ReferenceRange),
                Display(result.Notes)
            ])).ToList();

        AddTableSection(
            "5. LABORATORY RECORDS",
            $"Total Laboratory Records: {_report.TotalLaboratoryResults}",
            ["Status", "Requested Date", "Test Date", "Test Name", "Result", "Unit", "Reference Range", "Notes"],
            rows,
            [96, 76, 76, 100, 100, 48, 100, 130],
            "No laboratory records linked to this visit.",
            "Laboratory");
    }

    private void AddFieldRow(params (string Label, string Value)[] fields)
    {
        var columnWidth = ContentWidth / fields.Length;
        var fieldHeights = GetFieldValueHeights(fields, columnWidth);
        var rowHeight = 27 + fieldHeights.Max();

        if (rowHeight > ContentBottom - _pageContentTop)
        {
            foreach (var field in fields)
            {
                AddWrappedValue(field.Label, field.Value, ContentWidth, 9, "field-value");
            }

            return;
        }

        EnsureSpace(rowHeight);
        for (var index = 0; index < fields.Length; index++)
        {
            var left = Margin + index * columnWidth;
            AddPositionedText(
                fields[index].Label,
                left,
                _currentTop,
                columnWidth - 8,
                13,
                8,
                Brushes.Gray,
                FontWeights.Normal,
                "field-label");
            AddPositionedText(
                fields[index].Value,
                left,
                _currentTop + 16,
                columnWidth - 10,
                fieldHeights[index],
                9,
                Brushes.Black,
                FontWeights.SemiBold,
                "field-value");
        }

        _currentTop += rowHeight;
    }

    private double GetRequiredFieldRowHeight(params (string Label, string Value)[] fields)
    {
        var columnWidth = ContentWidth / fields.Length;
        var rowHeight = 27 + GetFieldValueHeights(fields, columnWidth).Max();
        return rowHeight > ContentBottom - _pageContentTop ? 45 : rowHeight;
    }

    private static double[] GetFieldValueHeights(
        (string Label, string Value)[] fields,
        double columnWidth)
    {
        return fields.Select(field =>
            MeasureTextHeight(field.Value, columnWidth - 10, 9, FontWeights.SemiBold)).ToArray();
    }

    private void AddWrappedValue(
        string label,
        string value,
        double width,
        double fontSize,
        string tag)
    {
        var remaining = value;
        var firstChunk = true;

        while (remaining.Length > 0 || firstChunk)
        {
            var displayedLabel = firstChunk ? label : $"{label} (continued)";
            var labelHeight = MeasureTextHeight(displayedLabel, width, 8, FontWeights.Normal);
            var minimumTextHeight = MeasureTextHeight("M", width, fontSize, FontWeights.Normal);
            EnsureSpace(labelHeight + minimumTextHeight + 7);

            AddPositionedText(
                displayedLabel,
                Margin,
                _currentTop,
                width,
                labelHeight,
                8,
                Brushes.Gray,
                FontWeights.Normal,
                "field-label");
            _currentTop += labelHeight + 2;

            var availableHeight = ContentBottom - _currentTop - 5;
            var chunk = TakeFittingPrefix(remaining, width, availableHeight, fontSize, FontWeights.Normal);
            var chunkHeight = MeasureTextHeight(chunk, width, fontSize, FontWeights.Normal);
            AddPositionedText(
                chunk,
                Margin,
                _currentTop,
                width,
                chunkHeight,
                fontSize,
                Brushes.Black,
                FontWeights.Normal,
                tag);
            _currentTop += chunkHeight + 5;
            remaining = remaining[chunk.Length..];
            firstChunk = false;

            if (remaining.Length > 0)
            {
                CreatePage();
            }
        }
    }

    private void AddTableSection(
        string title,
        string totalLabel,
        string[] headers,
        IReadOnlyList<TableRow> rows,
        double[] widths,
        string emptyMessage,
        string rowKind)
    {
        var fullRowCapacity = Math.Max(
            25,
            ContentBottom - _pageContentTop - SectionHeadingHeight - 8 - 22 - TableHeaderHeight);
        var measuredFirstRowHeight = rows.Count == 0
            ? 25
            : MeasureRowHeight(rows[0].Values, widths);
        var firstRowHeight = rows.Count == 0 || measuredFirstRowHeight <= fullRowCapacity
            ? measuredFirstRowHeight
            : Math.Min(40, fullRowCapacity);
        var headerReserve = rows.Count == 0 ? 0 : TableHeaderHeight;
        var required = SectionHeadingHeight + 13 + 7 + headerReserve + firstRowHeight;
        EnsureSpace(required);
        AddSectionHeading(title, requiredAfterHeading: 20 + headerReserve + firstRowHeight);
        AddPositionedText(
            totalLabel,
            Margin,
            _currentTop,
            ContentWidth,
            16,
            9,
            Brushes.Gray,
            FontWeights.Normal,
            "section-summary");
        _currentTop += 22;

        if (rows.Count == 0)
        {
            AddPositionedText(
                emptyMessage,
                Margin,
                _currentTop,
                ContentWidth,
                24,
                9,
                Brushes.Gray,
                FontWeights.Normal,
                "empty-state");
            _currentTop += 32;
            return;
        }

        AddTableHeader(headers, widths);

        for (var index = 0; index < rows.Count; index++)
        {
            AddTableRow(rows[index], index, title, headers, widths, rowKind);
        }
    }

    private void AddTableRow(
        TableRow row,
        int rowIndex,
        string title,
        string[] headers,
        double[] widths,
        string rowKind)
    {
        var height = MeasureRowHeight(row.Values, widths);
        var maxRowHeight = Math.Max(
            25,
            ContentBottom - _pageContentTop - SectionHeadingHeight - 8 - 22 - TableHeaderHeight);

        if (height > maxRowHeight)
        {
            AddOversizedRow(row, rowIndex, title, headers, widths, rowKind);
            return;
        }

        if (_currentTop + height > ContentBottom)
        {
            StartContinuedTable(title, headers, widths, height);
        }

        AddTableCells(row, rowIndex, widths, height, rowKind);
        _currentTop += height;
    }

    private void AddOversizedRow(
        TableRow row,
        int rowIndex,
        string title,
        string[] headers,
        double[] widths,
        string rowKind)
    {
        var remaining = row.Values.ToArray();
        var segmentIndex = 0;

        while (remaining.Any(value => value.Length > 0))
        {
            var continuationLabel = $"{rowKind} record {rowIndex + 1}" +
                (segmentIndex == 0 ? " (continued across pages)" : " (continued)");
            var labelHeight = MeasureTextHeight(continuationLabel, ContentWidth, 8, FontWeights.SemiBold);
            var minimumSegmentHeight = MeasureTextHeight("M", ContentWidth, 8, FontWeights.Normal) +
                CellVerticalPadding;
            if (_currentTop + labelHeight + 3 + minimumSegmentHeight > ContentBottom)
            {
                StartContinuedTable(title, headers, widths, 28);
            }

            AddPositionedText(
                continuationLabel,
                Margin,
                _currentTop,
                ContentWidth,
                labelHeight,
                8,
                PrimaryBrush,
                FontWeights.SemiBold,
                "record-continuation");
            _currentTop += labelHeight + 3;

            var maxTextHeight = ContentBottom - _currentTop - CellVerticalPadding;
            var chunks = new string[remaining.Length];
            var chunkHeights = new double[remaining.Length];
            for (var cellIndex = 0; cellIndex < remaining.Length; cellIndex++)
            {
                chunks[cellIndex] = TakeFittingPrefix(
                    remaining[cellIndex],
                    widths[cellIndex] - CellHorizontalPadding,
                    maxTextHeight,
                    8,
                    FontWeights.Normal);
                chunkHeights[cellIndex] = MeasureTextHeight(
                    chunks[cellIndex],
                    widths[cellIndex] - CellHorizontalPadding,
                    8,
                    FontWeights.Normal);
            }

            var segmentHeight = chunkHeights.Max() + CellVerticalPadding;
            if (segmentHeight > ContentBottom - _currentTop)
            {
                throw new InvalidOperationException(
                    "Prenatal Visit report could not fit a continued table segment on a page.");
            }

            AddTableCells(
                new TableRow(chunks),
                rowIndex,
                widths,
                segmentHeight,
                rowKind,
                segmentIndex);
            _currentTop += segmentHeight;

            for (var cellIndex = 0; cellIndex < remaining.Length; cellIndex++)
            {
                remaining[cellIndex] = remaining[cellIndex][chunks[cellIndex].Length..];
            }

            segmentIndex++;
            if (remaining.Any(value => value.Length > 0))
            {
                StartContinuedTable(title, headers, widths, 28);
            }
        }
    }

    private void StartContinuedTable(
        string title,
        string[] headers,
        double[] widths,
        double minimumRowHeight)
    {
        CreatePage();
        AddSectionHeading(
            $"{title} (CONTINUED)",
            requiredAfterHeading: TableHeaderHeight + minimumRowHeight);
        AddTableHeader(headers, widths);
    }

    private void AddTableHeader(string[] headers, double[] widths)
    {
        EnsureSpace(TableHeaderHeight + 22);
        var x = Margin;
        for (var index = 0; index < headers.Length; index++)
        {
            AddTableCell(
                headers[index],
                x,
                _currentTop,
                widths[index],
                TableHeaderHeight,
                Brushes.Transparent,
                PrimaryBrush,
                FontWeights.Bold,
                8,
                "table-header");
            x += widths[index];
        }

        _currentTop += TableHeaderHeight;
    }

    private void AddTableCells(
        TableRow row,
        int rowIndex,
        double[] widths,
        double height,
        string rowKind,
        int segmentIndex = 0)
    {
        var x = Margin;
        for (var cellIndex = 0; cellIndex < row.Values.Length; cellIndex++)
        {
            var rowTag = rowKind.ToLowerInvariant().Replace(' ', '-');
            var cellTag = $"{rowTag}-row-{rowIndex}-segment-{segmentIndex}-cell-{cellIndex}";
            AddTableCell(
                row.Values[cellIndex],
                x,
                _currentTop,
                widths[cellIndex],
                height,
                segmentIndex % 2 == 1 ? Brushes.White : Brushes.WhiteSmoke,
                Brushes.Black,
                FontWeights.Normal,
                8,
                cellTag);
            x += widths[cellIndex];
        }
    }

    private void AddTableCell(
        string text,
        double left,
        double top,
        double width,
        double height,
        Brush background,
        Brush foreground,
        FontWeight fontWeight,
        double fontSize,
        string tag)
    {
        var textBlock = CreateTextBlock(text, width - CellHorizontalPadding, fontSize, foreground, fontWeight);
        textBlock.Height = Math.Max(1, height - 5);
        textBlock.Margin = new Thickness(0);
        textBlock.VerticalAlignment = VerticalAlignment.Center;
        textBlock.Tag = tag;

        var border = new Border
        {
            Width = width,
            Height = height,
            Background = background,
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(0.5),
            Padding = new Thickness(4, 2, 4, 2),
            Child = textBlock,
            Tag = tag
        };
        FixedPage.SetLeft(border, left);
        FixedPage.SetTop(border, top);
        _currentPage.Children.Add(border);
    }

    private void AddSectionHeading(string title, double requiredAfterHeading = 0)
    {
        EnsureSpace(SectionHeadingHeight + requiredAfterHeading + 6);
        var border = new Border
        {
            Width = ContentWidth,
            Height = SectionHeadingHeight,
            Background = LightNeutralBrush,
            BorderBrush = BorderBrush,
            BorderThickness = new Thickness(0.5),
            Padding = new Thickness(8, 4, 8, 4),
            Child = new TextBlock
            {
                Text = title,
                FontFamily = new FontFamily("Arial"),
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = PrimaryBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.None
            },
            Tag = "content-section"
        };
        FixedPage.SetLeft(border, Margin);
        FixedPage.SetTop(border, _currentTop);
        _currentPage.Children.Add(border);
        _currentTop += SectionHeadingHeight + 8;
    }

    private void AddEndMarker()
    {
        const string marker = "END OF PRENATAL VISIT REPORT";
        var height = MeasureTextHeight(marker, ContentWidth, 10, FontWeights.Bold) + 4;
        EnsureSpace(height + 6);
        AddPositionedText(
            marker,
            Margin,
            _currentTop,
            ContentWidth,
            height,
            10,
            PrimaryBrush,
            FontWeights.Bold,
            "end-marker",
            TextAlignment.Center);
        _currentTop += height + 6;
    }

    private FixedDocument BuildDocument()
    {
        var document = new FixedDocument();
        document.DocumentPaginator.PageSize = new Size(PageWidth, PageHeight);

        for (var index = 0; index < _pages.Count; index++)
        {
            AddFooter(_pages[index], index + 1, _pages.Count);
            document.Pages.Add(new PageContent { Child = _pages[index] });
        }

        return document;
    }

    private void AddFooter(FixedPage page, int pageNumber, int totalPages)
    {
        var line = new Border
        {
            Width = ContentWidth,
            Height = 0.7,
            Background = BorderBrush,
            Tag = "footer"
        };
        FixedPage.SetLeft(line, Margin);
        FixedPage.SetTop(line, FooterTop - 11);
        page.Children.Add(line);

        AddTextToPage(
            page,
            "Goldi · Clinic Management",
            Margin,
            FooterTop,
            ContentWidth / 3,
            17,
            8,
            Brushes.Gray,
            FontWeights.Normal,
            "footer");
        AddTextToPage(
            page,
            $"Page {pageNumber} of {totalPages}",
            Margin + ContentWidth / 3,
            FooterTop,
            ContentWidth / 3,
            17,
            8,
            Brushes.Gray,
            FontWeights.Normal,
            "footer",
            TextAlignment.Center);
        AddTextToPage(
            page,
            "Confidential Clinical Record",
            Margin + (ContentWidth * 2 / 3),
            FooterTop,
            ContentWidth / 3,
            17,
            8,
            Brushes.Gray,
            FontWeights.Normal,
            "footer",
            TextAlignment.Right);
    }

    private void EnsureSpace(double requiredHeight)
    {
        if (requiredHeight > ContentBottom - _pageContentTop)
        {
            throw new InvalidOperationException(
                "A Prenatal Visit report block exceeds the usable page height and must be split before placement.");
        }

        if (_currentTop + requiredHeight > ContentBottom)
        {
            CreatePage();
            if (_currentTop + requiredHeight > ContentBottom)
            {
                throw new InvalidOperationException(
                    "A Prenatal Visit report block cannot fit within the usable page area.");
            }
        }
    }

    private void AddPositionedText(
        string text,
        double left,
        double top,
        double width,
        double height,
        double fontSize,
        Brush foreground,
        FontWeight fontWeight,
        string tag,
        TextAlignment alignment = TextAlignment.Left)
    {
        AddTextToPage(
            _currentPage,
            text,
            left,
            top,
            width,
            height,
            fontSize,
            foreground,
            fontWeight,
            tag,
            alignment);
    }

    private static void AddTextToPage(
        FixedPage page,
        string text,
        double left,
        double top,
        double width,
        double height,
        double fontSize,
        Brush foreground,
        FontWeight fontWeight,
        string tag,
        TextAlignment alignment = TextAlignment.Left)
    {
        var block = CreateTextBlock(text, width, fontSize, foreground, fontWeight);
        block.Height = height;
        block.TextAlignment = alignment;
        block.VerticalAlignment = VerticalAlignment.Top;
        block.Tag = tag;
        FixedPage.SetLeft(block, left);
        FixedPage.SetTop(block, top);
        page.Children.Add(block);
    }

    private static TextBlock CreateTextBlock(
        string text,
        double width,
        double fontSize,
        Brush foreground,
        FontWeight fontWeight)
    {
        return new TextBlock
        {
            Text = text,
            Width = width,
            FontFamily = new FontFamily("Arial"),
            FontSize = fontSize,
            FontWeight = fontWeight,
            Foreground = foreground,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.None,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            LineHeight = fontSize * 1.25
        };
    }

    private static double MeasureTextHeight(
        string text,
        double width,
        double fontSize,
        FontWeight fontWeight)
    {
        var block = CreateTextBlock(text, width, fontSize, Brushes.Black, fontWeight);
        block.Measure(new Size(width, double.PositiveInfinity));
        return Math.Max(fontSize * 1.25, Math.Ceiling(block.DesiredSize.Height));
    }

    private static double MeasureRowHeight(string[] values, double[] widths)
    {
        var maximum = 0d;
        for (var index = 0; index < values.Length; index++)
        {
            maximum = Math.Max(
                maximum,
                MeasureTextHeight(values[index], widths[index] - CellHorizontalPadding, 8, FontWeights.Normal));
        }

        return maximum + CellVerticalPadding;
    }

    private static string TakeFittingPrefix(
        string text,
        double width,
        double maxHeight,
        double fontSize,
        FontWeight fontWeight)
    {
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var low = 1;
        var high = text.Length;
        var best = 0;
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            var measured = MeasureTextHeight(text[..middle], width, fontSize, fontWeight);
            if (measured <= maxHeight)
            {
                best = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        if (best == 0)
        {
            throw new InvalidOperationException(
                "The available page area is too small to place one line of Prenatal Visit report text.");
        }

        if (best < text.Length)
        {
            var lastBreak = text.LastIndexOfAny([' ', '\t', '\r', '\n'], best - 1, best);
            if (lastBreak >= best * 0.75)
            {
                best = lastBreak + 1;
            }

            if (best > 0 && best < text.Length &&
                char.IsHighSurrogate(text[best - 1]) && char.IsLowSurrogate(text[best]))
            {
                best--;
            }

            if (best > 0 && best < text.Length && text[best - 1] == '\r' && text[best] == '\n')
            {
                best--;
            }

            if (best == 0)
            {
                best = text.Length > 1 && char.IsHighSurrogate(text[0]) && char.IsLowSurrogate(text[1])
                    ? 2
                    : 1;
            }
        }

        return text[..best];
    }

    private string GetPatientName()
    {
        return string.Join(
            " ",
            new[]
            {
                _report.Patient.FirstName,
                _report.Patient.MiddleName,
                _report.Patient.LastName
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private string FormatDate(DateOnly? date)
    {
        return PrenatalVisitReportViewModel.GetLaboratoryDateDisplay(
            date,
            _regionalSettingsService);
    }

    private string FormatDate(DateOnly date)
    {
        return _regionalSettingsService.FormatDate(date);
    }

    private string FormatDateTime(DateTime date)
    {
        return _regionalSettingsService.FormatDateTime(date);
    }

    private static string FormatNumber<T>(T? value)
        where T : struct, IFormattable
    {
        return value.HasValue
            ? value.Value.ToString(null, CultureInfo.CurrentCulture)
            : "—";
    }

    private static string Display(string? value)
    {
        return PrenatalVisitReportViewModel.GetLaboratoryValueDisplay(value);
    }

    private static Brush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private const double ContentTop = 145;

    private sealed record TableRow(string[] Values);
}
