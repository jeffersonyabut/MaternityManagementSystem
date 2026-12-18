using System;
using System.Linq;
using System.Printing;
using System.Windows;
using System.Windows.Documents;

namespace MaternityManagementSystem.Views.Reports;

internal static class ReportPdfExportService
{
    private const string PdfQueueName = "Microsoft Print to PDF";

    public static void Export(
        FixedDocument document,
        string printJobName,
        PageOrientation orientation,
        bool searchQueueByName = false,
        bool configureLetterPageTicket = true)
    {
        try
        {
            var printServer = new LocalPrintServer();
            var pdfQueue = searchQueueByName
                ? printServer.GetPrintQueues().FirstOrDefault(queue =>
                    queue.Name.Contains(
                        PdfQueueName,
                        StringComparison.OrdinalIgnoreCase))
                : printServer.GetPrintQueue(PdfQueueName);

            if (pdfQueue is null)
            {
                if (!searchQueueByName)
                {
                    throw new InvalidOperationException(
                        "The Microsoft Print to PDF queue could not be found.");
                }

                MessageBox.Show(
                    "Microsoft Print to PDF is not available on this computer.",
                    "PDF Export Unavailable",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            pdfQueue.Refresh();

            var printDialog = new System.Windows.Controls.PrintDialog
            {
                PrintQueue = pdfQueue
            };

            if (configureLetterPageTicket)
            {
                var printTicket = pdfQueue.DefaultPrintTicket
                    ?? new PrintTicket();

                printTicket.PageMediaSize =
                    new PageMediaSize(PageMediaSizeName.NorthAmericaLetter);
                printTicket.PageOrientation = orientation;
                printDialog.PrintTicket = printTicket;
            }

            // Send directly to the PDF queue. Showing PrintDialog here opens the
            // printer-selection workflow, which belongs exclusively to Print.
            // Microsoft Print to PDF presents its Save Output As dialog as the
            // queued document is rendered.
            printDialog.PrintDocument(
                document.DocumentPaginator,
                printJobName);
        }
        catch (Exception ex)
        {
            MaternityManagementSystem.Services.SafeUserFacingErrors.TraceFailure(
                "PDF report export",
                ex);
            if (searchQueueByName)
            {
                MessageBox.Show(
                    "PDF export failed. Confirm Microsoft Print to PDF is available and try again.",
                    "PDF Export Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            MessageBox.Show(
                "Unable to export using Microsoft Print to PDF. Confirm the printer is installed and enabled, then try again.",
                "PDF Export Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}
