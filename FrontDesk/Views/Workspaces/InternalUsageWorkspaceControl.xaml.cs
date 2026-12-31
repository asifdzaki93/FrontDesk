using FrontDesk.Core.Contracts;
using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Services;
using FrontDesk.Views.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FrontDesk.Views.Workspaces;

public sealed partial class InternalUsageWorkspaceControl : UserControl
{
    public InternalUsageWorkspaceViewModel ViewModel { get; }

    private readonly IKasirApiClient _api;
    private readonly ISessionState _session;
    private readonly IDialogService _dialogs;
    private readonly IHardwareBridgeService _hardware;

    public event Action? RequestBackToPos;
    public event Action<string>? StatusNotificationRequested;

    public InternalUsageWorkspaceControl()
    {
        _api = App.GetService<IKasirApiClient>();
        _session = App.GetService<ISessionState>();
        _dialogs = App.GetService<IDialogService>();
        _hardware = App.GetService<IHardwareBridgeService>();

        var storeName = string.IsNullOrWhiteSpace(_session.StoreSettings.NamaPerusahaan)
            ? "SIMPOS"
            : _session.StoreSettings.NamaPerusahaan;

        ViewModel = new InternalUsageWorkspaceViewModel(_api, _session.StoreSettings, storeName)
        {
            ReceiptColumns = _session.Terminal.ReceiptColumns
        };

        DataContext = ViewModel;
        InitializeComponent();

        ViewModel.ScanSucceeded += OnScanSucceeded;
        ViewModel.ScanFailed += OnScanFailed;

        Unloaded += (_, _) =>
        {
            ViewModel.ScanSucceeded -= OnScanSucceeded;
            ViewModel.ScanFailed -= OnScanFailed;
            ViewModel.Dispose();
        };
    }

    public void Activate()
    {
        ViewModel.ReceiptColumns = _session.Terminal.ReceiptColumns;
        if (!string.IsNullOrWhiteSpace(_session.StoreSettings.GudangPenjualan) && ViewModel.QueueItems.Count == 0)
            ViewModel.KodeGudang = _session.StoreSettings.GudangPenjualan;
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
                ViewModel.ChangeQty(sel, sel.Qty + 1m);
            }
            else if (e.Key is VirtualKey.Subtract or (VirtualKey)189)
            {
                e.Handled = true;
                ViewModel.ChangeQty(sel, Math.Max(1m, sel.Qty - 1m));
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

    private void UnitCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox cb || cb.Tag is not InternalUsageQueueItemModel row) return;
        if (cb.SelectedValue is not string unitCode || string.Equals(unitCode, row.SatuanJual, StringComparison.OrdinalIgnoreCase))
            return;

        if (!ViewModel.ChangeUnit(row, unitCode))
            cb.SelectedValue = row.SatuanJual;
    }

    private void QtyBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (sender.Tag is not InternalUsageQueueItemModel row) return;
        if (double.IsNaN(args.NewValue) || double.IsInfinity(args.NewValue)) return;

        decimal newQty = Math.Round(Convert.ToDecimal(args.NewValue), 2);
        if (newQty == row.Qty) return;

        if (!ViewModel.ChangeQty(row, newQty))
            sender.Value = (double)row.Qty;
    }

    private void OnRemoveRowClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is InternalUsageQueueItemModel row)
            ViewModel.RemoveItem(row);
        FocusInput();
    }

    private async void OnSearchClick(object sender, RoutedEventArgs e) => await TriggerSearchAsync();
    private async void OnSaveClick(object sender, RoutedEventArgs e) => await TriggerSaveAsync();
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
            onQuickAppend: item => _ = ViewModel.AddItemByCodeAsync(item.KodeBarang, 1m));
        var res = await _dialogs.ShowDialogAsync(dlg);
        if ((res == ContentDialogResult.Primary || dlg.SelectedItem is not null) && dlg.SelectedItem is { } picked)
            await ViewModel.AddItemByCodeAsync(picked.KodeBarang, 1m);
        FocusInput();
    }

    public async Task TriggerSaveAsync()
    {
        bool ok = await ViewModel.SubmitAsync();
        if (ok && !string.IsNullOrWhiteSpace(ViewModel.LastCreatedNotrans))
        {
            string notrans = ViewModel.LastCreatedNotrans;
            if (ViewModel.ShouldPrintReceipt)
            {
                var txt = ViewModel.BuildPrintableReceiptText(notrans);
                var bytes = ReceiptFormatter.BuildEscPosBytes(txt);
                if (!_hardware.PrintRawEscPos(_session.Terminal.PrinterName, bytes, out var printErr))
                    ViewModel.ErrorMessage = $"Tersimpan ({notrans}), namun cetak gagal: {printErr}";
            }
            StatusNotificationRequested?.Invoke($"Pemakaian BHP tersimpan ({notrans}).");
        }
        FocusInput();
    }
}
