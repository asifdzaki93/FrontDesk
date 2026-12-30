using FrontDesk.Core.Contracts;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Simpos.Printing;
using Simpos.Printing.Models;

namespace FrontDesk.Views.Dialogs;

public sealed partial class ReprintWithPreviewDialog : ContentDialog
{
    private readonly IKasirApiClient _api;
    public ReprintWithPreviewDialogViewModel ViewModel { get; }
    public string? SelectedNotrans => ViewModel.CommittedNotrans;

    public ReprintWithPreviewDialog(IKasirApiClient api, int columns)
    {
        _api = api;
        ViewModel = new ReprintWithPreviewDialogViewModel(api, columns);
        DataContext = ViewModel;
        InitializeComponent();

        DialogKeyboardHelper.WireSearchBoxToList(
            SearchBox,
            SalesListView,
            onSearchEnter: ViewModel.SearchAsync,
            onCommitSelection: () =>
            {
                ViewModel.CommitSelection();
                Hide();
            });

        Opened += async (_, _) =>
        {
            var svc = App.GetService<ISimposPrintService>();
            svc.ReloadConfig();
            DocPaperCombo.SelectedIndex = Math.Clamp((int)svc.Config.Document.PaperSize, 0, 3);
            SearchBox.Focus(FocusState.Programmatic);
            await ViewModel.SearchAsync();
        };
        Closed += (_, _) => ViewModel.Dispose();
    }

    private void OnListDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ViewModel.SelectedRow is not null)
        {
            ViewModel.CommitSelection();
            Hide();
        }
    }

    private void OnCopyReceiptClick(object sender, RoutedEventArgs e)
    {
        var dp = new DataPackage();
        dp.SetText(ViewModel.PreviewText ?? string.Empty);
        Clipboard.SetContent(dp);
    }

    private async void OnPrintInvoicePdfClick(object sender, RoutedEventArgs e) =>
        await PrintSelectedDocumentAsync(isDeliveryNote: false);

    private async void OnPrintDeliveryNotePdfClick(object sender, RoutedEventArgs e) =>
        await PrintSelectedDocumentAsync(isDeliveryNote: true);

    private async Task PrintSelectedDocumentAsync(bool isDeliveryNote)
    {
        var row = ViewModel.SelectedRow;
        if (row is null)
        {
            ViewModel.InfoMessage = string.Empty;
            ViewModel.ErrorMessage = "Pilih transaksi terlebih dahulu.";
            return;
        }

        ViewModel.ErrorMessage = string.Empty;
        ViewModel.InfoMessage = string.Empty;
        ViewModel.IsBusy = true;
        try
        {
            var printSvc = App.GetService<ISimposPrintService>();
            printSvc.ReloadConfig();
            var paper = (DocumentPaperSize)Math.Clamp(DocPaperCombo.SelectedIndex, 0, 3);
            string apiPaper = DocumentPaperSpecs.GetSpec(paper).ApiCode;

            var pdfRes = isDeliveryNote
                ? await _api.DownloadDeliveryNotePdfAsync(row.Notrans, apiPaper)
                : await _api.DownloadSalePdfAsync(row.Notrans, apiPaper);
            if (!pdfRes.Success || pdfRes.Data is null)
            {
                ViewModel.ErrorMessage = pdfRes.Error ?? "Gagal mengunduh PDF dokumen dari server.";
                return;
            }

            string title = isDeliveryNote ? $"Surat Jalan {row.Notrans}" : $"Faktur {row.Notrans}";
            var res = await printSvc.PrintDocumentPdfAsync(pdfRes.Data, title, paper);
            if (res.Success && res.UsedFallback)
                ViewModel.InfoMessage = $"{title} ({DocumentPaperSpecs.GetSpec(paper).DisplayName}) dibuka di penampil PDF.";
            else if (res.Success)
                ViewModel.InfoMessage = $"{title} berhasil dikirim ke printer dokumen.";
            else if (res.Queued)
                ViewModel.ErrorMessage = $"{title} masuk Antrean Cetak ({res.Error}).";
            else
                ViewModel.ErrorMessage = res.Error ?? $"Gagal mencetak {title}.";
        }
        finally
        {
            ViewModel.IsBusy = false;
        }
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args) =>
        ViewModel.CommitSelection();
}

