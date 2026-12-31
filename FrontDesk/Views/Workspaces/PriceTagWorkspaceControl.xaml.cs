using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Services;
using FrontDesk.Views.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Simpos.Printing;
using Simpos.Printing.Models;
using Simpos.Printing.Pdf;
using Windows.Data.Pdf;
using Windows.Storage.Streams;
using Windows.System;

namespace FrontDesk.Views.Workspaces;

public sealed partial class PriceTagWorkspaceControl : UserControl
{
    public PriceTagWorkspaceViewModel ViewModel { get; }

    private readonly IKasirApiClient _api;
    private readonly ISessionState _session;
    private readonly IDialogService _dialogs;
    private readonly ISimposPrintService _printService;

    private CancellationTokenSource? _previewCts;
    private byte[]? _cachedSheetPdfBytes;
    private bool _isInitializingUi = true;
    private bool _hasLoadedDefaults;

    public event Action? RequestBackToPos;
    public event Action<string>? StatusNotificationRequested;

    public PriceTagWorkspaceControl()
    {
        _api = App.GetService<IKasirApiClient>();
        _session = App.GetService<ISessionState>();
        _dialogs = App.GetService<IDialogService>();
        _printService = App.GetService<ISimposPrintService>();

        var lp = _printService.Config.Label;
        ViewModel = new PriceTagWorkspaceViewModel(
            _api,
            _session.StoreSettings,
            printerTargetDisplay: $"Printer: {lp.GetTargetDisplay()} ({lp.LabelProtocol})",
            defaultTemplate: lp.LabelTemplate,
            defaultPreset: lp.LabelPreset,
            defaultTopInfo: lp.LabelTopInfo,
            defaultCopies: lp.Copies,
            showStoreName: lp.LabelShowStoreName,
            showName: lp.LabelShowName,
            showPrice: lp.LabelShowPrice,
            showUnit: lp.LabelShowUnit,
            showPlu: lp.LabelShowPlu,
            showRackCode: lp.LabelShowRackCode,
            showWholesalePrice: lp.LabelShowWholesalePrice);

        DataContext = ViewModel;
        InitializeComponent();

        ViewModel.PreviewInvalidated += OnPreviewInvalidated;
        ViewModel.ScanSucceeded += OnScanSucceeded;
        ViewModel.ScanFailed += OnScanFailed;

        Unloaded += (_, _) =>
        {
            ViewModel.PreviewInvalidated -= OnPreviewInvalidated;
            ViewModel.ScanSucceeded -= OnScanSucceeded;
            ViewModel.ScanFailed -= OnScanFailed;
            CancelPreview();
            ViewModel.Dispose();
        };
    }

    public void Activate()
    {
        if (!_hasLoadedDefaults)
        {
            _hasLoadedDefaults = true;
            _isInitializingUi = true;
            try
            {
                _printService.ReloadConfig();
                var lp = _printService.Config.Label;
                ViewModel.ApplyPrinterDefaults(
                    printerTargetDisplay: $"Printer: {lp.GetTargetDisplay()} ({lp.LabelProtocol})",
                    defaultPreset: lp.LabelPreset,
                    defaultTopInfo: lp.LabelTopInfo,
                    defaultCopies: lp.Copies,
                    showStoreName: lp.LabelShowStoreName,
                    showName: lp.LabelShowName,
                    showPrice: lp.LabelShowPrice,
                    showUnit: lp.LabelShowUnit,
                    showPlu: lp.LabelShowPlu,
                    showRackCode: lp.LabelShowRackCode);
                SelectComboByTag(TemplateCombo, ViewModel.SelectedTemplate);
                SelectComboByTag(PresetCombo, ViewModel.SelectedPreset);
                SelectComboByTag(CodeSourceCombo, ViewModel.SelectedCodeSource);
                SelectComboByTag(TopInfoCombo, ViewModel.SelectedTopInfo);
            }
            finally
            {
                _isInitializingUi = false;
            }
        }

        ScheduleLivePreview(invalidateCachedPdf: true);
        FocusInput();
    }

    public void FocusInput()
    {
        if (_dialogs.IsDialogOpen) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_dialogs.IsDialogOpen)
                ScanInputBox.Focus(FocusState.Programmatic);
        });
    }

    private void OnScanSucceeded()
    {
        if (_session.Terminal.ScanBeepEnabled)
        {
            try { ElementSoundPlayer.Play(ElementSoundKind.Focus); }
            catch { }
        }
        if (ViewModel.SelectedQueueItem is not null)
            QueueListView.ScrollIntoView(ViewModel.SelectedQueueItem);
    }

    private void OnScanFailed()
    {
        if (_session.Terminal.ScanBeepEnabled)
        {
            try { ElementSoundPlayer.Play(ElementSoundKind.GoBack); }
            catch { }
        }
    }

    private void OnPreviewInvalidated()
    {
        if (!_isInitializingUi)
            ScheduleLivePreview(invalidateCachedPdf: true);
    }

    private void OnPreviewOptionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializingUi || TemplateCombo is null) return;
        ViewModel.SelectedTemplate = (TemplateCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "pricetag_normal";
        ViewModel.SelectedPreset = (PresetCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "a4_3x8";
        ViewModel.SelectedCodeSource = (CodeSourceCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "barcode";
        ViewModel.SelectedTopInfo = (TopInfoCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "nama";
    }

    private void OnSinglePreviewModeClick(object sender, RoutedEventArgs e)
    {
        ViewModel.IsFullSheetPreview = false;
        SinglePreviewBtn.IsChecked = true;
        FullSheetPreviewBtn.IsChecked = false;
    }

    private void OnFullSheetPreviewModeClick(object sender, RoutedEventArgs e)
    {
        ViewModel.IsFullSheetPreview = true;
        SinglePreviewBtn.IsChecked = false;
        FullSheetPreviewBtn.IsChecked = true;
    }

    private void OnPrevPreviewPageClick(object sender, RoutedEventArgs e)
    {
        ViewModel.StepPreviewPage(-1);
        ScheduleLivePreview(invalidateCachedPdf: false);
    }

    private void OnNextPreviewPageClick(object sender, RoutedEventArgs e)
    {
        ViewModel.StepPreviewPage(1);
        ScheduleLivePreview(invalidateCachedPdf: false);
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

    private void CancelPreview()
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        _previewCts = null;
    }

    private void ScheduleLivePreview(bool invalidateCachedPdf)
    {
        CancelPreview();
        if (invalidateCachedPdf)
            _cachedSheetPdfBytes = null;

        if (ViewModel.QueueItems.Count == 0)
        {
            PreviewPdfImage.Source = null;
            PreviewEmptyPanel.Visibility = Visibility.Visible;
            PreviewLoadingRing.IsActive = false;
            PreviewLoadingRing.Visibility = Visibility.Collapsed;
            return;
        }

        _previewCts = new CancellationTokenSource();
        var ct = _previewCts.Token;
        _ = RenderLivePreviewAsync(ct);
    }

    private async Task RenderLivePreviewAsync(CancellationToken ct)
    {
        try
        {
            PreviewLoadingRing.IsActive = true;
            PreviewLoadingRing.Visibility = Visibility.Visible;
            PreviewEmptyPanel.Visibility = Visibility.Collapsed;

            byte[]? pdfBytes = null;
            bool fullSheet = ViewModel.IsFullSheetPreview;
            if (fullSheet && _cachedSheetPdfBytes is { Length: > 0 })
            {
                pdfBytes = _cachedSheetPdfBytes;
            }
            else
            {
                await Task.Delay(120, ct);
                var payload = ViewModel.BuildPdfPayload(singleLabelZoomPreview: !fullSheet);
                if (payload is null) return;

                var pdfRes = await _api.DownloadBarcodeLabelPdfAsync(payload, ct);
                if (ct.IsCancellationRequested) return;
                if (!pdfRes.Success || pdfRes.Data is null || pdfRes.Data.Length == 0)
                {
                    PreviewPdfImage.Source = null;
                    PreviewEmptyPanel.Visibility = Visibility.Visible;
                    return;
                }

                pdfBytes = pdfRes.Data;
                if (fullSheet)
                    _cachedSheetPdfBytes = pdfBytes;
            }

            using var pdfStream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(pdfStream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(pdfBytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            pdfStream.Seek(0);

            var pdfDoc = await PdfDocument.LoadFromStreamAsync(pdfStream);
            if (ct.IsCancellationRequested || pdfDoc.PageCount == 0) return;

            int pageCount = (int)pdfDoc.PageCount;
            ViewModel.PreviewTotalPages = pageCount;
            uint targetPage = fullSheet ? (uint)Math.Clamp(ViewModel.PreviewPageIndex, 0, pageCount - 1) : 0u;

            using var page = pdfDoc.GetPage(targetPage);
            using var pageStream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(pageStream, new PdfPageRenderOptions { DestinationWidth = fullSheet ? 780u : 700u });
            if (ct.IsCancellationRequested) return;

            pageStream.Seek(0);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(pageStream);
            if (ct.IsCancellationRequested) return;

            PreviewEmptyPanel.Visibility = Visibility.Collapsed;
            PreviewPdfImage.Source = bmp;
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (!ct.IsCancellationRequested)
            {
                PreviewPdfImage.Source = null;
                PreviewEmptyPanel.Visibility = Visibility.Visible;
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

    private async void ScanInputBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        ViewModel.ScanInput = ScanInputBox.Text;
        await ViewModel.ScanAndAddAsync();
        FocusInput();
    }

    private void ScanInputBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(ScanInputBox.Text)) return;

        if (e.Key == VirtualKey.Down && ViewModel.QueueItems.Count > 0)
        {
            e.Handled = true;
            int idx = ViewModel.SelectedQueueItem is not null ? ViewModel.QueueItems.IndexOf(ViewModel.SelectedQueueItem) : -1;
            ViewModel.SelectedQueueItem = ViewModel.QueueItems[Math.Min(ViewModel.QueueItems.Count - 1, idx + 1)];
        }
        else if (e.Key == VirtualKey.Up && ViewModel.QueueItems.Count > 0)
        {
            e.Handled = true;
            int idx = ViewModel.SelectedQueueItem is not null ? ViewModel.QueueItems.IndexOf(ViewModel.SelectedQueueItem) : ViewModel.QueueItems.Count;
            ViewModel.SelectedQueueItem = ViewModel.QueueItems[Math.Max(0, idx - 1)];
        }
        else if (ViewModel.SelectedQueueItem is { } sel)
        {
            if (e.Key is VirtualKey.Add or (VirtualKey)187)
            {
                e.Handled = true;
                ViewModel.ChangeItemCopies(sel, 1);
            }
            else if (e.Key is VirtualKey.Subtract or (VirtualKey)189)
            {
                e.Handled = true;
                ViewModel.ChangeItemCopies(sel, -1);
            }
            else if (e.Key == VirtualKey.Delete)
            {
                e.Handled = true;
                ViewModel.RemoveItem(sel);
            }
        }
    }

    private void QueueListView_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Delete && ViewModel.SelectedQueueItem is { } sel)
        {
            e.Handled = true;
            ViewModel.RemoveItem(sel);
            FocusInput();
        }
    }

    private void CopiesBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (sender.Tag is not PriceTagQueueItemModel row) return;
        if (double.IsNaN(args.NewValue) || double.IsInfinity(args.NewValue)) return;
        int val = Math.Clamp((int)Math.Round(args.NewValue), 1, 500);
        if (row.Copies != val)
            ViewModel.SetItemCopies(row, val);
    }

    private void OnRemoveRowClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is PriceTagQueueItemModel row)
            ViewModel.RemoveItem(row);
        FocusInput();
    }

    private async void OnSearchClick(object sender, RoutedEventArgs e) => await TriggerSearchAsync();
    private async void OnPrintAllClick(object sender, RoutedEventArgs e) => await TriggerPrintAsync();
    private async void OnSavePdfClick(object sender, RoutedEventArgs e) => await TriggerSavePdfAsync();
    private void OnBackToPosClick(object sender, RoutedEventArgs e) => RequestBackToPos?.Invoke();

    public void TriggerClearQueue()
    {
        ViewModel.ClearQueue();
        FocusInput();
    }

    public async Task TriggerSearchAsync()
    {
        var dlg = new SearchItemDialog(
            _api,
            _session.StoreSettings,
            onQuickAppend: item => _ = ViewModel.AddItemByCodeAsync(item.KodeBarang, 1));
        var res = await _dialogs.ShowDialogAsync(dlg);
        if ((res == ContentDialogResult.Primary || dlg.SelectedItem is not null) && dlg.SelectedItem is { } picked)
            await ViewModel.AddItemByCodeAsync(picked.KodeBarang, 1);
        FocusInput();
    }

    public async Task TriggerPrintAsync()
    {
        ViewModel.ErrorMessage = null;
        ViewModel.InfoMessage = null;

        if (ViewModel.QueueItems.Count == 0)
        {
            ViewModel.ErrorMessage = "Antrean label masih kosong. Scan atau cari barang terlebih dahulu.";
            FocusInput();
            return;
        }

        var payload = ViewModel.BuildPdfPayload(singleLabelZoomPreview: false);
        if (payload is null) return;

        var items = ViewModel.QueueItems
            .Select(x => new PrintLabelItem(x.KodeBarang, x.KodeBarang, x.NamaBarang, x.HargaJual, x.Satuan, string.Empty, x.Copies))
            .ToList();

        ViewModel.IsBusy = true;
        try
        {
            var res = await _printService.PrintLabelsAsync(
                items,
                async ct =>
                {
                    var pdfRes = await _api.DownloadBarcodeLabelPdfAsync(payload, ct);
                    if (!pdfRes.Success || pdfRes.Data is null)
                        throw new InvalidOperationException(pdfRes.Error ?? "Gagal membuat PDF label.");
                    return pdfRes.Data;
                },
                $"PriceTag ({ViewModel.TotalSku} SKU / {ViewModel.TotalCopies} label)");

            if (res.Success)
            {
                string msg = $"{ViewModel.TotalCopies} label ({ViewModel.TotalSku} SKU) berhasil dikirim ke printer label.";
                ViewModel.InfoMessage = msg;
                StatusNotificationRequested?.Invoke(msg);
            }
            else if (res.Queued)
            {
                ViewModel.ErrorMessage = $"Printer belum merespons. {ViewModel.TotalCopies} label masuk Antrean Cetak ({res.Error}).";
            }
            else
            {
                ViewModel.ErrorMessage = res.Error ?? "Gagal mencetak antrean label.";
            }
        }
        finally
        {
            ViewModel.IsBusy = false;
            FocusInput();
        }
    }

    public async Task TriggerSavePdfAsync()
    {
        ViewModel.ErrorMessage = null;
        ViewModel.InfoMessage = null;

        if (ViewModel.QueueItems.Count == 0)
        {
            ViewModel.ErrorMessage = "Antrean label masih kosong.";
            FocusInput();
            return;
        }

        var payload = ViewModel.BuildPdfPayload(singleLabelZoomPreview: false);
        if (payload is null) return;

        ViewModel.IsBusy = true;
        try
        {
            var pdfRes = await _api.DownloadBarcodeLabelPdfAsync(payload);
            if (!pdfRes.Success || pdfRes.Data is null)
            {
                ViewModel.ErrorMessage = pdfRes.Error ?? "Gagal membuat PDF label.";
                return;
            }

            var path = NativePdfPrintEngine.SavePdfToTempAndOpen(pdfRes.Data, $"pricetag_batch_{DateTime.Now:yyyyMMdd_HHmmss}");
            ViewModel.InfoMessage = $"PDF {ViewModel.TotalCopies} label ({ViewModel.TotalSku} SKU) dibuka: {Path.GetFileName(path)}";
        }
        finally
        {
            ViewModel.IsBusy = false;
            FocusInput();
        }
    }
}
