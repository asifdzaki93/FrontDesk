using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Simpos.Printing;
using Simpos.Printing.Models;
using Simpos.Printing.Pdf;

namespace FrontDesk.Views.Dialogs;

public sealed partial class PriceTagDialog : ContentDialog
{
    public PriceTagDialogViewModel ViewModel { get; }
    private readonly IKasirApiClient _api;
    private readonly ISimposPrintService _printService;

    public PriceTagDialog(IKasirApiClient api, IHardwareBridgeService hardware, TerminalSettings terminal)
    {
        _api = api;
        _printService = App.GetService<ISimposPrintService>();
        ViewModel = new PriceTagDialogViewModel(api, hardware, terminal);
        DataContext = ViewModel;
        InitializeComponent();

        DialogKeyboardHelper.WireSearchBoxToList(SearchBox, ItemsListView, onSearchEnter: ViewModel.SearchAsync);

        Opened += async (_, _) =>
        {
            _printService.ReloadConfig();
            var lp = _printService.Config.Label;
            TargetPrinterHint.Text = $"Target: {lp.GetTargetDisplay()} ({lp.LabelProtocol} · {lp.LabelPreset})";
            SearchBox.Focus(FocusState.Programmatic);
            await ViewModel.SearchAsync();
        };
        Closed += (_, _) => ViewModel.Dispose();
    }

    private object BuildPdfRequestBody(PriceTagItemRowVm row, int copies, string template)
    {
        var lp = _printService.Config.Label;
        return new
        {
            Items = new[] { new { KodeBarang = row.Dto.KodeBarang, Copies = copies } },
            PaperMode = lp.LabelPaperMode,
            Preset = lp.LabelPreset,
            Template = template,
            LabelTopInfo = lp.LabelTopInfo,
            LabelWidthMm = lp.LabelWidthMm,
            LabelHeightMm = lp.LabelHeightMm,
            Columns = lp.LabelColumns,
            HorizontalGapMm = lp.LabelGapHMm,
            VerticalGapMm = lp.LabelGapVMm,
            PageMarginLeftMm = lp.LabelMarginLeftMm,
            PageMarginTopMm = lp.LabelMarginTopMm,
            ShowStoreName = template != "barcode_label",
            ShowName = true,
            ShowPrice = true,
            ShowUnit = template != "barcode_label",
            ShowPlu = true,
            ShowRackCode = template != "barcode_label",
            CodeSource = "barcode"
        };
    }

    private async void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        var deferral = args.GetDeferral();
        try
        {
            ViewModel.ErrorMessage = string.Empty;
            ViewModel.InfoMessage = string.Empty;
            var sel = ViewModel.SelectedItem;
            if (sel is null)
            {
                ViewModel.ErrorMessage = "Pilih barang terlebih dahulu.";
                return;
            }

            int copies = Math.Clamp((int)Math.Round(double.IsNaN(ViewModel.CopiesDouble) ? 1 : ViewModel.CopiesDouble), 1, 100);
            string template = (TemplateCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "pricetag_normal";
            var labelItem = new PrintLabelItem(
                sel.Dto.KodeBarang,
                sel.Dto.KodeBarang,
                sel.Dto.NamaBarang,
                sel.Dto.HargaSatuan,
                sel.Dto.Satuan,
                "",
                copies);

            var res = await _printService.PrintLabelsAsync(
                [labelItem],
                async ct =>
                {
                    var pdfRes = await _api.DownloadBarcodeLabelPdfAsync(BuildPdfRequestBody(sel, copies, template), ct);
                    if (!pdfRes.Success || pdfRes.Data is null)
                        throw new InvalidOperationException(pdfRes.Error ?? "Gagal membuat PDF label.");
                    return pdfRes.Data;
                },
                $"Label {sel.Dto.KodeBarang}");

            if (res.Success)
                ViewModel.InfoMessage = $"{copies} label '{sel.Dto.NamaBarang}' berhasil dikirim ke printer label.";
            else if (res.Queued)
                ViewModel.ErrorMessage = $"Printer belum merespons. Label masuk Antrean Cetak ({res.Error}).";
            else
                ViewModel.ErrorMessage = res.Error ?? "Gagal mencetak label.";
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async void OnSecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        var deferral = args.GetDeferral();
        try
        {
            ViewModel.ErrorMessage = string.Empty;
            ViewModel.InfoMessage = string.Empty;
            var sel = ViewModel.SelectedItem;
            if (sel is null)
            {
                ViewModel.ErrorMessage = "Pilih barang terlebih dahulu.";
                return;
            }

            int copies = Math.Clamp((int)Math.Round(double.IsNaN(ViewModel.CopiesDouble) ? 1 : ViewModel.CopiesDouble), 1, 100);
            string template = (TemplateCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "pricetag_normal";
            var pdfRes = await _api.DownloadBarcodeLabelPdfAsync(BuildPdfRequestBody(sel, copies, template));
            if (!pdfRes.Success || pdfRes.Data is null)
            {
                ViewModel.ErrorMessage = pdfRes.Error ?? "Gagal membuat PDF label.";
                return;
            }

            var path = NativePdfPrintEngine.SavePdfToTempAndOpen(pdfRes.Data, $"label_{sel.Dto.KodeBarang}");
            ViewModel.InfoMessage = $"PDF label dibuka: {Path.GetFileName(path)}";
        }
        finally
        {
            deferral.Complete();
        }
    }
}
