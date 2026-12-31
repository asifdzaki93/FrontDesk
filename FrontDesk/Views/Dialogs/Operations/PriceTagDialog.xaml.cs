using System.ComponentModel;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Simpos.Printing;
using Simpos.Printing.Models;
using Simpos.Printing.Pdf;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace FrontDesk.Views.Dialogs;

public sealed partial class PriceTagDialog : ContentDialog
{
    public PriceTagDialogViewModel ViewModel { get; }
    private readonly IKasirApiClient _api;
    private readonly ISimposPrintService _printService;
    private CancellationTokenSource? _previewCts;
    private bool _isInitializingUi = true;

    public PriceTagDialog(
        IKasirApiClient api,
        IHardwareBridgeService hardware,
        TerminalSettings terminal,
        StoreRuntimeSettings? storeSettings = null)
    {
        _api = api;
        _printService = App.GetService<ISimposPrintService>();
        ViewModel = new PriceTagDialogViewModel(api, hardware, terminal, storeSettings, _printService.Config.Label.Copies);
        DataContext = ViewModel;
        InitializeComponent();

        DialogKeyboardHelper.WireSearchBoxToList(SearchBox, ItemsListView, onSearchEnter: ViewModel.SearchAsync);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        Opened += async (_, _) =>
        {
            _isInitializingUi = true;
            try
            {
                _printService.ReloadConfig();
                var lp = _printService.Config.Label;
                ViewModel.CopiesDouble = Math.Clamp(lp.Copies, 1, 100);
                SelectComboByTag(PresetCombo, lp.LabelPreset);
                SelectComboByTag(TopInfoCombo, lp.LabelTopInfo);
                ShowStoreCheck.IsChecked = lp.LabelShowStoreName;
                ShowNameCheck.IsChecked = lp.LabelShowName;
                ShowPriceCheck.IsChecked = lp.LabelShowPrice;
                ShowUnitCheck.IsChecked = lp.LabelShowUnit;
                ShowPluCheck.IsChecked = lp.LabelShowPlu;
                ShowRackCheck.IsChecked = lp.LabelShowRackCode;
                TargetPrinterHint.Text = $"Target: {lp.GetTargetDisplay()} ({lp.LabelProtocol} · {lp.LabelPreset})";
                UpdateTopInfoAvailability();
            }
            finally
            {
                _isInitializingUi = false;
            }

            SearchBox.Focus(FocusState.Programmatic);
            await ViewModel.SearchAsync();
        };

        Closed += (_, _) =>
        {
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _previewCts?.Cancel();
            _previewCts?.Dispose();
            _previewCts = null;
            ViewModel.Dispose();
        };
    }

    private static void SelectComboByTag(ComboBox combo, string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return;
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem ci &&
                string.Equals(ci.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PriceTagDialogViewModel.SelectedItem))
            ScheduleLivePreview();
    }

    private void OnPreviewOptionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializingUi || TemplateCombo is null) return;
        UpdateTopInfoAvailability();
        ScheduleLivePreview();
    }

    private void OnPreviewCheckChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializingUi) return;
        ScheduleLivePreview();
    }

    private void UpdateTopInfoAvailability()
    {
        if (TopInfoCombo is null || TemplateCombo is null) return;
        string tpl = (TemplateCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "pricetag_normal";
        TopInfoCombo.IsEnabled = tpl == "barcode_label";
    }

    private (string PaperMode, string Preset, float WidthMm, float HeightMm, int Columns, float GapHMm, float GapVMm, float MarginLeftMm, float MarginTopMm) ResolveSelectedLayout()
    {
        string code = (PresetCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? _printService.Config.Label.LabelPreset;
        return code switch
        {
            "a4_3x7" => ("a4", code, 70f, 42.4f, 3, 0f, 0f, 0f, 0f),
            "a4_4x10" => ("a4", code, 52.5f, 29.7f, 4, 0f, 0f, 0f, 0f),
            "roll_1c_58x40" => ("roll", code, 58f, 40f, 1, 0f, 0f, 1.5f, 0f),
            "roll_1c_50x30" => ("roll", code, 50f, 30f, 1, 0f, 0f, 1.5f, 0f),
            "roll_1c_40x30" => ("roll", code, 40f, 30f, 1, 0f, 0f, 1.5f, 0f),
            "roll_2c_40x30" => ("roll", code, 40f, 30f, 2, 2f, 0f, 1.5f, 0f),
            "roll_2c_35x22" => ("roll", code, 35f, 22f, 2, 2f, 0f, 1.5f, 0f),
            "roll_3c_33x15" => ("roll", code, 33f, 15f, 3, 2f, 0f, 1.5f, 0f),
            _ => ("a4", "a4_3x8", 70f, 37f, 3, 0f, 0f, 0f, 0.5f)
        };
    }

    private object BuildPdfRequestBody(PriceTagItemRowVm row, int copies, string template, bool singleLabelZoomPreview = false)
    {
        var layout = ResolveSelectedLayout();
        string codeSource = (CodeSourceCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "barcode";
        string topInfo = (TopInfoCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "nama";

        // Untuk preview inline 1 label, pakai ukuran custom 1 kolom agar label mengisi 100% kanvas tanpa sisa kertas A4 kosong.
        float previewW = layout.WidthMm;
        float previewH = layout.HeightMm;
        if (singleLabelZoomPreview && template != "barcode_label" && previewH < 26f)
        {
            previewW = template == "pricetag_compact" ? 52.5f : 70f;
            previewH = template == "pricetag_compact" ? 29.7f : 37f;
        }

        return new
        {
            Items = new[] { new { KodeBarang = row.Dto.KodeBarang, Copies = singleLabelZoomPreview ? 1 : copies } },
            PaperMode = singleLabelZoomPreview ? "roll" : layout.PaperMode,
            Preset = singleLabelZoomPreview ? "custom" : layout.Preset,
            Template = template,
            LabelTopInfo = topInfo,
            LabelWidthMm = singleLabelZoomPreview ? previewW : layout.WidthMm,
            LabelHeightMm = singleLabelZoomPreview ? previewH : layout.HeightMm,
            Columns = singleLabelZoomPreview ? 1 : layout.Columns,
            HorizontalGapMm = singleLabelZoomPreview ? 0f : layout.GapHMm,
            VerticalGapMm = singleLabelZoomPreview ? 0f : layout.GapVMm,
            PageMarginLeftMm = singleLabelZoomPreview ? 0f : layout.MarginLeftMm,
            PageMarginTopMm = singleLabelZoomPreview ? 0f : layout.MarginTopMm,
            ShowStoreName = ShowStoreCheck.IsChecked == true,
            ShowName = ShowNameCheck.IsChecked == true,
            ShowPrice = ShowPriceCheck.IsChecked == true,
            ShowUnit = ShowUnitCheck.IsChecked == true,
            ShowPlu = ShowPluCheck.IsChecked == true,
            ShowRackCode = ShowRackCheck.IsChecked == true,
            ShowWholesalePrice = ShowWholesaleCheck.IsChecked == true,
            CodeSource = codeSource
        };
    }

    private void ScheduleLivePreview()
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        _previewCts = new CancellationTokenSource();
        var ct = _previewCts.Token;

        var sel = ViewModel.SelectedItem;
        if (sel is null)
        {
            PreviewLabelImage.Source = null;
            PreviewFallbackPanel.Visibility = Visibility.Collapsed;
            PreviewLoadingRing.IsActive = false;
            PreviewLoadingRing.Visibility = Visibility.Collapsed;
            return;
        }

        string template = (TemplateCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "pricetag_normal";
        var layout = ResolveSelectedLayout();
        string tplLabel = template switch
        {
            "pricetag_compact" => "Ringkas",
            "pricetag_promo" => "Promo",
            "barcode_label" => "Stiker Barcode",
            _ => "Price Tag Normal"
        };
        PreviewSpecText.Text = $"{layout.WidthMm:0.##}×{layout.HeightMm:0.##} mm · {tplLabel}";
        TargetPrinterHint.Text = $"Target: {_printService.Config.Label.GetTargetDisplay()} ({_printService.Config.Label.LabelProtocol} · {layout.Preset})";

        _ = RenderLivePreviewAsync(sel, template, ct);
    }

    private async Task RenderLivePreviewAsync(PriceTagItemRowVm sel, string template, CancellationToken ct)
    {
        try
        {
            PreviewLoadingRing.IsActive = true;
            PreviewLoadingRing.Visibility = Visibility.Visible;

            await Task.Delay(110, ct);

            var payload = BuildPdfRequestBody(sel, 1, template, singleLabelZoomPreview: true);
            var pdfRes = await _api.DownloadBarcodeLabelPdfAsync(payload, ct);
            if (ct.IsCancellationRequested) return;

            if (!pdfRes.Success || pdfRes.Data is null || pdfRes.Data.Length == 0)
            {
                PreviewLabelImage.Source = null;
                PreviewFallbackPanel.Visibility = Visibility.Visible;
                return;
            }

            using var pdfStream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(pdfStream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(pdfRes.Data);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            pdfStream.Seek(0);

            var pdfDoc = await PdfDocument.LoadFromStreamAsync(pdfStream);
            if (ct.IsCancellationRequested || pdfDoc.PageCount == 0) return;

            using var page = pdfDoc.GetPage(0);
            using var pageStream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(pageStream, new PdfPageRenderOptions { DestinationWidth = 680 });
            if (ct.IsCancellationRequested) return;

            pageStream.Seek(0);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(pageStream);
            if (ct.IsCancellationRequested) return;

            PreviewFallbackPanel.Visibility = Visibility.Collapsed;
            PreviewLabelImage.Source = bmp;
        }
        catch (OperationCanceledException)
        {
            // Normal ketika kasir berpindah item cepat dengan keyboard
        }
        catch
        {
            if (!ct.IsCancellationRequested)
            {
                PreviewLabelImage.Source = null;
                PreviewFallbackPanel.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                PreviewLoadingRing.IsActive = false;
                PreviewLoadingRing.Visibility = Visibility.Collapsed;
            }
        }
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
