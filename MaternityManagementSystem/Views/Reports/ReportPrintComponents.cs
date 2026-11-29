using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace MaternityManagementSystem.Views.Reports;

/// <summary>
/// Shared paper presentation primitives for the landscape reports.
/// Report content, table schemas, and pagination remain owned by each report.
/// </summary>
internal static class ReportPrintComponents
{
    public const double LandscapePageWidth = 1056;
    public const double LandscapePageHeight = 816;
    public const double LandscapeMargin = 40;
    public const double LandscapeContentWidth = LandscapePageWidth - (LandscapeMargin * 2);
    public const double LandscapeFooterTop = LandscapePageHeight - 42;
    public const double LandscapeContentBottom = LandscapeFooterTop - 18;
    public const double LandscapeHeaderContentTop = 110;

    public static readonly Brush PrimaryTextBrush =
        CreateFrozenBrush(Color.FromRgb(32, 32, 32));

    public static readonly Brush SectionBackgroundBrush =
        CreateFrozenBrush(Color.FromRgb(245, 245, 245));

    public static readonly Brush BorderBrush =
        CreateFrozenBrush(Color.FromRgb(224, 224, 224));

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static FixedPage CreateLandscapePage()
    {
        return new FixedPage
        {
            Width = LandscapePageWidth,
            Height = LandscapePageHeight,
            Background = Brushes.White
        };
    }

    public static void AddReportHeader(
        FixedPage page,
        string clinicName,
        string reportTitle,
        string metadata,
        double metadataFontSize = 9)
    {
        AddText(
            page,
            clinicName,
            LandscapeMargin,
            24,
            LandscapeContentWidth,
            18,
            10,
            PrimaryTextBrush,
            FontWeights.Bold);

        AddText(
            page,
            reportTitle,
            LandscapeMargin,
            45,
            LandscapeContentWidth,
            25,
            16,
            Brushes.Black,
            FontWeights.Bold);

        AddText(
            page,
            metadata,
            LandscapeMargin,
            73,
            LandscapeContentWidth,
            18,
            metadataFontSize,
            Brushes.Gray,
            FontWeights.Normal);
    }

    public static void AddSectionHeading(
        FixedPage page,
        string title,
        double left,
        double top,
        double width)
    {
        var border = new Border
        {
            Width = width,
            Height = 30,
            Background = SectionBackgroundBrush,
            BorderBrush = BorderBrush,
            BorderThickness = new Thickness(0.5),
            Padding = new Thickness(8, 4, 8, 4),
            Child = new TextBlock
            {
                Text = title,
                FontFamily = new FontFamily("Arial"),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = PrimaryTextBrush,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        FixedPage.SetLeft(border, left);
        FixedPage.SetTop(border, top);
        page.Children.Add(border);
    }

    public static void AddPageFooter(
        FixedPage page,
        int pageNumber,
        int totalPages,
        string clinicName)
    {
        var separator = new Border
        {
            Width = LandscapeContentWidth,
            Height = 0.7,
            Background = Brushes.LightGray
        };

        FixedPage.SetLeft(separator, LandscapeMargin);
        FixedPage.SetTop(separator, LandscapeFooterTop);
        page.Children.Add(separator);

        AddText(
            page,
            clinicName,
            LandscapeMargin,
            LandscapeFooterTop + 5,
            LandscapeContentWidth / 2,
            18,
            8,
            Brushes.Gray,
            FontWeights.Normal);

        AddText(
            page,
            $"Page {pageNumber} of {totalPages}",
            LandscapeMargin + LandscapeContentWidth / 2,
            LandscapeFooterTop + 5,
            LandscapeContentWidth / 2,
            18,
            8,
            Brushes.Gray,
            FontWeights.Normal,
            TextAlignment.Right);
    }

    public static void AddTableCell(
        FixedPage page,
        string text,
        double left,
        double top,
        double width,
        double height,
        Brush background,
        Brush foreground,
        bool isHeader,
        double bodyFontSize)
    {
        var textBlock = new TextBlock
        {
            Text = text,
            FontFamily = new FontFamily("Arial"),
            FontSize = isHeader ? 8 : bodyFontSize,
            FontWeight = isHeader ? FontWeights.Bold : FontWeights.Normal,
            Foreground = foreground,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };

        var border = new Border
        {
            Width = width,
            Height = height,
            Background = background,
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(0.5),
            Padding = new Thickness(4, 2, 4, 2),
            Child = textBlock
        };

        FixedPage.SetLeft(border, left);
        FixedPage.SetTop(border, top);
        page.Children.Add(border);
    }

    public static void AddText(
        FixedPage page,
        string text,
        double left,
        double top,
        double width,
        double height,
        double fontSize,
        Brush foreground,
        FontWeight fontWeight,
        TextAlignment alignment = TextAlignment.Left)
    {
        var textBlock = new TextBlock
        {
            Text = text,
            Width = width,
            Height = height,
            FontFamily = new FontFamily("Arial"),
            FontSize = fontSize,
            FontWeight = fontWeight,
            Foreground = foreground,
            TextAlignment = alignment,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        FixedPage.SetLeft(textBlock, left);
        FixedPage.SetTop(textBlock, top);
        page.Children.Add(textBlock);
    }

    /// <summary>Measures wrapped Arial text using the typography used by fixed report pages.</summary>
    public static double MeasureWrappedTextHeight(
        string text,
        double width,
        double fontSize,
        FontWeight fontWeight)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (width <= 0 || fontSize <= 0)
        {
            throw new ArgumentOutOfRangeException(width <= 0 ? nameof(width) : nameof(fontSize));
        }

        var textBlock = new TextBlock
        {
            Text = string.IsNullOrEmpty(text) ? " " : text,
            Width = width,
            FontFamily = new FontFamily("Arial"),
            FontSize = fontSize,
            FontWeight = fontWeight,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.None,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            LineHeight = fontSize * 1.25
        };
        textBlock.Measure(new Size(width, double.PositiveInfinity));
        return Math.Max(fontSize * 1.25, Math.Ceiling(textBlock.DesiredSize.Height));
    }

    /// <summary>Returns the largest safe text prefix that fits the supplied measured height.</summary>
    public static string TakeFittingTextPrefix(
        string text,
        double width,
        double maxHeight,
        double fontSize,
        FontWeight fontWeight)
    {
        ArgumentNullException.ThrowIfNull(text);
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
            if (MeasureWrappedTextHeight(text[..middle], width, fontSize, fontWeight) <= maxHeight)
            {
                best = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        if (best == 0 && text.Length > 1 &&
            (char.IsHighSurrogate(text[0]) && char.IsLowSurrogate(text[1]) ||
             text[0] == '\r' && text[1] == '\n') &&
            MeasureWrappedTextHeight(text[..2], width, fontSize, fontWeight) <= maxHeight)
        {
            best = 2;
        }

        if (best == 0)
        {
            throw new InvalidOperationException("The available report page area cannot fit one line of text.");
        }

        if (best < text.Length)
        {
            var breakAt = text.LastIndexOfAny([' ', '\t', '\r', '\n'], best - 1, best);
            if (breakAt >= best * 0.75)
            {
                best = breakAt + 1;
            }
            if (best > 0 && best < text.Length &&
                (char.IsHighSurrogate(text[best - 1]) && char.IsLowSurrogate(text[best]) ||
                 text[best - 1] == '\r' && text[best] == '\n'))
            {
                best--;
            }

        }

        return text[..best];
    }
}
