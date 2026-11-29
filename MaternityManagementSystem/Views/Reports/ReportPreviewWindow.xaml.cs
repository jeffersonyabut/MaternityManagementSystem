using System;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace MaternityManagementSystem.Views.Reports;

public partial class ReportPreviewWindow : Window
{
    private readonly FixedDocument _document;
    private readonly string _printJobName;
    private readonly PageOrientation _pdfOrientation;
    private readonly bool _searchPdfQueueByName;
    private readonly bool _configurePdfPageTicket;

    public ReportPreviewWindow(
        FixedDocument document,
        string title,
        string printJobName,
        PageOrientation pdfOrientation,
        Window? owner,
        bool searchPdfQueueByName = false,
        bool configurePdfPageTicket = true)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(printJobName);

        InitializeComponent();

        _document = document;
        _printJobName = printJobName;
        _pdfOrientation = pdfOrientation;
        _searchPdfQueueByName = searchPdfQueueByName;
        _configurePdfPageTicket = configurePdfPageTicket;

        Title = title;
        ReportDocumentViewer.Document = document;
        Owner = owner;
        WindowStartupLocation = owner is null
            ? WindowStartupLocation.CenterScreen
            : WindowStartupLocation.CenterOwner;

        PrintButton.Click += PrintButton_Click;
        SavePdfButton.Click += SavePdfButton_Click;
    }

    private void PrintButton_Click(object sender, RoutedEventArgs e)
    {
        var printDialog = new PrintDialog();

        if (printDialog.ShowDialog() == true)
        {
            printDialog.PrintDocument(
                _document.DocumentPaginator,
                _printJobName);
        }
    }

    private void SavePdfButton_Click(object sender, RoutedEventArgs e)
    {
        ReportPdfExportService.Export(
            _document,
            _printJobName,
            _pdfOrientation,
            _searchPdfQueueByName,
            _configurePdfPageTicket);
    }
}
