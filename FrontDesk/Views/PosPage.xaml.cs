using System.ComponentModel;
using System.Diagnostics;
using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;
using FrontDesk.Services;
using FrontDesk.ViewModels;
using FrontDesk.Views.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;

namespace FrontDesk.Views;

public enum PosWorkspaceMode
{
    Kasir = 0,
    PriceTag = 1,
    InternalUsage = 2
}

public sealed partial class PosPage : Page
{
    public PosPageViewModel ViewModel { get; }
    private readonly IDialogService _dialogs;
    private readonly INavigationService _navigation;
    private CustomerDisplayWindow? _customerDisplay;
    private Storyboard? _spotlightFlashStoryboard;
    private PosWorkspaceMode _currentMode = PosWorkspaceMode.Kasir;

    public PosPage()
    {
        InitializeComponent();
        UseSystemFocusVisuals = true;

        ViewModel = App.GetService<PosPageViewModel>();
        _dialogs = ViewModel.Dialogs;
        _navigation = ViewModel.Navigation;

        PriceTagWorkspace.RequestBackToPos += () => _ = SwitchWorkspaceModeAsync(PosWorkspaceMode.Kasir);
        PriceTagWorkspace.StatusNotificationRequested += msg => ViewModel.StatusBanner = msg;
        InternalUsageWorkspace.RequestBackToPos += () => _ = SwitchWorkspaceModeAsync(PosWorkspaceMode.Kasir);
        InternalUsageWorkspace.StatusNotificationRequested += msg => ViewModel.StatusBanner = msg;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.CartUpdated -= OnCartUpdated;
        ViewModel.CartUpdated += OnCartUpdated;
        ViewModel.ScanSucceeded -= OnScanSucceeded;
        ViewModel.ScanSucceeded += OnScanSucceeded;
        ViewModel.ScanFailed -= OnScanFailed;
        ViewModel.ScanFailed += OnScanFailed;
        ViewModel.DisplayScaleUpdated -= OnDisplayScaleUpdated;
        ViewModel.DisplayScaleUpdated += OnDisplayScaleUpdated;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        _navigation.WindowClosing -= OnMainWindowClosing;
        _navigation.WindowClosing += OnMainWindowClosing;

        ApplyRightPanelScaleWidth();
        ApplyBarcodeErrorVisualState();
        App.MainWindow?.SetCloseGuard(() => ConfirmExitOrLogoutAsync(isLogout: false));

        try
        {
            // Cek kondisi sesi sebelumnya SEBELUM penanda sesi aktif ditimpa
            bool wasAbruptExit = ViewModel.CheckPreviousAbruptExit(out var prevMarker);
            var recoverableDraft = ViewModel.GetRecoverableDraft();

            await ViewModel.InitializeAsync();
            if (!IsLoaded) return;

            ViewModel.MarkSessionStarted();

            if (wasAbruptExit && ViewModel.HasActiveShift)
            {
                ViewModel.StatusBanner =
                    $"Sesi sebelumnya tertutup mendadak — Shift {ViewModel.Session.ActiveShift!.Notrans} otomatis dilanjutkan.";
            }
            else if (wasAbruptExit && !string.IsNullOrWhiteSpace(prevMarker?.ActiveShiftNotrans))
            {
                ViewModel.StatusBanner =
                    $"Sesi sebelumnya tertutup mendadak. Periksa status shift {prevMarker.ActiveShiftNotrans}.";
            }

            if (ViewModel.Session.StoreSettings.AktifSetoranKasir && !ViewModel.HasActiveShift)
            {
                var dlg = new OpenShiftDialog(ViewModel.Api, ViewModel.CashierDisplay);
                if (await _dialogs.ShowDialogAsync(dlg) == ContentDialogResult.Primary && dlg.OpenedShift is not null)
                {
                    ViewModel.Session.ActiveShift = dlg.OpenedShift;
                    ViewModel.RefreshHeaderInfo();
                }
            }

            if (recoverableDraft is { Items.Count: > 0 })
            {
                decimal estTotal = recoverableDraft.Items.Sum(i => Math.Max(0m, (i.Qty * i.HargaSatuan) - i.DiskonNominal));
                var id = System.Globalization.CultureInfo.GetCultureInfo("id-ID");
                var restoreDlg = new ContentDialog
                {
                    Title = "Pulihkan Keranjang Sebelumnya?",
                    Content = new TextBlock
                    {
                        Text = $"Ditemukan draft keranjang yang belum selesai pada sesi sebelumnya ({recoverableDraft.SavedAt:dd/MM/yyyy HH:mm}):\n\n"
                             + $"• Pelanggan: {recoverableDraft.NamaPelanggan}\n"
                             + $"• Jumlah Item: {recoverableDraft.Items.Count} item\n"
                             + $"• Estimasi Total: Rp {estTotal.ToString("N0", id)}\n\n"
                             + "Ingin memulihkan item tersebut ke layar kasir?",
                        TextWrapping = TextWrapping.Wrap,
                        MaxWidth = 460
                    },
                    PrimaryButtonText = "Pulihkan Keranjang",
                    CloseButtonText = "Buang Draft",
                    DefaultButton = ContentDialogButton.Primary
                };

                var restoreRes = await _dialogs.ShowDialogAsync(restoreDlg, 460);
                if (restoreRes == ContentDialogResult.Primary)
                    await ViewModel.RestoreCartDraftAsync(recoverableDraft);
                else
                    ViewModel.DiscardCartDraft();
            }

            bool shouldOpenDualDisplay = ViewModel.Session.Terminal.DualDisplayFollowServer
                ? (ViewModel.Session.StoreSettings.AktifDualDisplay || ViewModel.Session.Terminal.DualScreenEnabled)
                : ViewModel.Session.Terminal.DualScreenEnabled;
            if (shouldOpenDualDisplay)
                OpenCustomerDisplay();

            var printSvc = App.GetService<Simpos.Printing.ISimposPrintService>();
            printSvc.Queue.QueueChanged -= OnPrintQueueChanged;
            printSvc.Queue.QueueChanged += OnPrintQueueChanged;
            UpdatePrintQueueBadge();

            FocusBarcode();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PosPage] OnLoaded error: {ex.Message}");
            ViewModel.ErrorBanner = $"Gagal menginisialisasi kasir: {ex.Message}";
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.MainWindow?.SetCloseGuard(null);
        ViewModel.CartUpdated -= OnCartUpdated;
        ViewModel.ScanSucceeded -= OnScanSucceeded;
        ViewModel.ScanFailed -= OnScanFailed;
        ViewModel.DisplayScaleUpdated -= OnDisplayScaleUpdated;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _navigation.WindowClosing -= OnMainWindowClosing;

        _spotlightFlashStoryboard?.Stop();
        _spotlightFlashStoryboard = null;

        App.GetService<Simpos.Printing.ISimposPrintService>().Queue.QueueChanged -= OnPrintQueueChanged;
        CloseCustomerDisplay();
        ViewModel.Dispose();
    }

    private void OnPrintQueueChanged(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(UpdatePrintQueueBadge);

    private void UpdatePrintQueueBadge()
    {
        if (PrintQueueButton is null) return;
        var q = App.GetService<Simpos.Printing.ISimposPrintService>().Queue;
        int count = q.PendingCount;
        PrintQueueButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PrintQueueText.Text = $"Antrean: {count}";
        var first = q.GetPendingJobs().FirstOrDefault();
        PrintQueueDetailText.Text = first is null
            ? "Tidak ada cetakan tertunda."
            : $"{count} cetakan tertunda. Terakhir: {first.Title} ({first.LastError ?? "printer offline"}).";
    }

    private async void OnRetryPrintQueueClick(object sender, RoutedEventArgs e)
    {
        var svc = App.GetService<Simpos.Printing.ISimposPrintService>();
        var (ok, fail) = await svc.RetryAllPendingAsync();
        ViewModel.StatusBanner = fail == 0
            ? $"{ok} cetakan antrean berhasil dikirim ulang!"
            : $"Antrean: {ok} berhasil, {fail} masih gagal.";
        UpdatePrintQueueBadge();
    }

    private void OnClearPrintQueueClick(object sender, RoutedEventArgs e)
    {
        var q = App.GetService<Simpos.Printing.ISimposPrintService>().Queue;
        foreach (var j in q.GetPendingJobs())
            q.CancelJob(j.JobId);
        UpdatePrintQueueBadge();
    }

    private void OnMainWindowClosing() => CloseCustomerDisplay();

    private void OnDisplayScaleUpdated() => ApplyRightPanelScaleWidth();

    private void ApplyRightPanelScaleWidth()
    {
        RightCheckoutColumn.Width = new GridLength(ViewModel.RightPanelWidth);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.IsSpotlightError))
            ApplyBarcodeErrorVisualState();
    }

    private void ApplyBarcodeErrorVisualState()
    {
        string borderKey = ViewModel.IsSpotlightError ? "StatusDangerFgBrush" : "CardBorderBrush";
        BarcodeBarBorder.BorderThickness = ViewModel.IsSpotlightError ? new Thickness(2) : new Thickness(1);
        if (Helpers.ThemeResourceHelper.TryGetBrush(this, borderKey) is { } b)
            BarcodeBarBorder.BorderBrush = b;
    }

    private void FocusBarcode()
    {
        if (!IsLoaded || _dialogs.IsDialogOpen) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsLoaded && !_dialogs.IsDialogOpen)
                BarcodeInputBox.Focus(FocusState.Programmatic);
        });
    }

    /// <summary>
    /// Flash aksen hijau singkat (250ms, sekali jalan) pada Spotlight agar sudut mata kasir menangkap scan berhasil.
    /// </summary>
    private void OnScanSucceeded()
    {
        if (!IsLoaded) return;
        if (ViewModel.Session.Terminal.ScanBeepEnabled)
        {
            try
            {
                ElementSoundPlayer.Play(ElementSoundKind.Focus);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[PosPage] ElementSoundPlayer failed: {ex.Message}");
            }
        }
        _spotlightFlashStoryboard?.Stop();

        var anim = new DoubleAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new EasingDoubleKeyFrame
        {
            KeyTime = TimeSpan.FromMilliseconds(50),
            Value = 1.0,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame
        {
            KeyTime = TimeSpan.FromMilliseconds(260),
            Value = 0.0,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        });

        Storyboard.SetTarget(anim, SpotlightFlashOverlay);
        Storyboard.SetTargetProperty(anim, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        _spotlightFlashStoryboard = sb;
        sb.Begin();
    }

    private void OnScanFailed()
    {
        ApplyBarcodeErrorVisualState();
        if (!ViewModel.Session.Terminal.ScanBeepEnabled)
            return;
        try
        {
            ElementSoundPlayer.Play(ElementSoundKind.GoBack);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PosPage] ElementSoundPlayer failed: {ex.Message}");
        }
    }

    private void OnCartUpdated()
    {
        _customerDisplay?.UpdateTotals(ViewModel.GrandTotal, ViewModel.CartPromoText);
        if (ViewModel.SelectedCartItem is not null && IsLoaded)
            CartListView.ScrollIntoView(ViewModel.SelectedCartItem);
    }

    // ─── Standing Display Scale Quick Switchers ──────────────────────────────
    private async void OnScaleStandarClick(object sender, RoutedEventArgs e) =>
        await ViewModel.SetDisplayScaleAsync(PosDisplayScale.Standar);

    private async void OnScaleBerdiriClick(object sender, RoutedEventArgs e) =>
        await ViewModel.SetDisplayScaleAsync(PosDisplayScale.Berdiri);

    private async void OnScaleEkstraBesarClick(object sender, RoutedEventArgs e) =>
        await ViewModel.SetDisplayScaleAsync(PosDisplayScale.EkstraBesar);

    // ─── Dedicated Barcode Input (Pencarian barang lewat F10) ────────────────
    private async void BarcodeInputBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;

        e.Handled = true;
        try
        {
            ViewModel.BarcodeInput = BarcodeInputBox.Text;
            await ViewModel.ScanOrAddItemAsync();
            FocusBarcode();
        }
        catch (Exception ex)
        {
            ViewModel.ErrorBanner = ex.Message;
        }
    }

    private async void BarcodeInputBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(BarcodeInputBox.Text))
            return;

        try
        {
            if (e.Key == VirtualKey.Down && ViewModel.CartItems.Count > 0)
            {
                e.Handled = true;
                int idx = ViewModel.SelectedCartItem is not null ? ViewModel.CartItems.IndexOf(ViewModel.SelectedCartItem) : -1;
                ViewModel.SelectedCartItem = ViewModel.CartItems[Math.Min(ViewModel.CartItems.Count - 1, idx + 1)];
            }
            else if (e.Key == VirtualKey.Up && ViewModel.CartItems.Count > 0)
            {
                e.Handled = true;
                int idx = ViewModel.SelectedCartItem is not null ? ViewModel.CartItems.IndexOf(ViewModel.SelectedCartItem) : ViewModel.CartItems.Count;
                ViewModel.SelectedCartItem = ViewModel.CartItems[Math.Max(0, idx - 1)];
            }
            else if (ViewModel.SelectedCartItem is { } selected)
            {
                if (e.Key is VirtualKey.Add or (VirtualKey)187)
                {
                    e.Handled = true;
                    await ViewModel.ChangeItemQtyAsync(selected, 1m);
                }
                else if (e.Key is VirtualKey.Subtract or (VirtualKey)189)
                {
                    e.Handled = true;
                    await ViewModel.ChangeItemQtyAsync(selected, -1m);
                }
                else if (e.Key == VirtualKey.Delete)
                {
                    e.Handled = true;
                    await ViewModel.RemoveCartItemAsync(selected);
                }
            }
        }
        catch (Exception ex)
        {
            ViewModel.ErrorBanner = ex.Message;
        }
    }

    // ─── Cart Table Handlers (Safe against ListView Recycling) ───────────────
    private async void CartListView_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (ViewModel.SelectedCartItem is not { } selected) return;
        try
        {
            if (e.Key == VirtualKey.Delete)
            {
                e.Handled = true;
                await ViewModel.RemoveCartItemAsync(selected);
                FocusBarcode();
            }
            else if (e.Key == VirtualKey.Add)
            {
                e.Handled = true;
                await ViewModel.ChangeItemQtyAsync(selected, 1m);
            }
            else if (e.Key == VirtualKey.Subtract)
            {
                e.Handled = true;
                await ViewModel.ChangeItemQtyAsync(selected, -1m);
            }
        }
        catch (Exception ex)
        {
            ViewModel.ErrorBanner = ex.Message;
        }
    }

    private async void UnitCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { Tag: CartItemModel row, SelectedValue: string sat })
            return;

        if (string.Equals(row.SatuanJual, sat, StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            await ViewModel.ChangeItemUnitAsync(row, sat);
        }
        catch (Exception ex)
        {
            ViewModel.ErrorBanner = ex.Message;
        }
    }

    private async void CartQtyBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (sender.Tag is not CartItemModel row)
            return;

        if (double.IsNaN(args.NewValue) || double.IsInfinity(args.NewValue))
        {
            sender.Value = (double)row.Qty;
            return;
        }

        decimal nextQty = Math.Round((decimal)args.NewValue, 2, MidpointRounding.AwayFromZero);
        if (Math.Abs(nextQty - row.Qty) < 0.0001m)
            return;

        try
        {
            await ViewModel.SetItemQtyAsync(row, nextQty);
            if (ViewModel.CartItems.Contains(row) && Math.Abs(row.Qty - nextQty) > 0.0001m)
                sender.Value = (double)row.Qty;
        }
        catch (Exception ex)
        {
            ViewModel.ErrorBanner = ex.Message;
        }
    }

    private async void OnRemoveItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CartItemModel row })
        {
            await ViewModel.RemoveCartItemAsync(row);
            FocusBarcode();
        }
    }

    // ─── Dialog Orchestration (100% Guarded via IDialogService) ──────────────
    private async Task RunModalFlowAsync(Func<Task> flow, bool refocusBarcode = true)
    {
        if (_dialogs.IsDialogOpen) return;
        try
        {
            await flow();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PosPage] Modal flow error: {ex.Message}");
            ViewModel.ErrorBanner = ex.Message;
        }
        finally
        {
            if (refocusBarcode)
                FocusBarcode();
        }
    }

    private Task EditLineAsync(CartItemModel? row) => RunModalFlowAsync(async () =>
    {
        row ??= ViewModel.SelectedCartItem;
        if (row is null)
        {
            ViewModel.ErrorBanner = "Pilih baris keranjang terlebih dahulu.";
            return;
        }

        bool isPriv = ViewModel.Session.CurrentUser?.IsAdminOrSupervisor == true;
        bool canPrice = isPriv || ViewModel.Session.StoreSettings.IjinUserUpdateJual;
        bool canDisc = isPriv || ViewModel.Session.StoreSettings.IjinUserUpdateDiskon;

        var dlg = new CartLineEditDialog(row, canPrice, canDisc);
        if (await _dialogs.ShowDialogAsync(dlg) == ContentDialogResult.Primary)
        {
            if (!string.Equals(row.SatuanJual, dlg.NewUnit, StringComparison.OrdinalIgnoreCase))
                await ViewModel.ChangeItemUnitAsync(row, dlg.NewUnit);

            row.Qty = dlg.NewQty;
            if (canPrice && dlg.NewHarga != row.HargaSatuan)
            {
                row.HargaOverride = dlg.NewHarga;
                row.HargaSatuan = dlg.NewHarga;
                row.SumberHarga = "Override";
            }
            if (canDisc)
            {
                row.HasManualDiscount = dlg.NewDiscPct > 0m || dlg.NewDiscRp > 0m;
                row.DiskonPersen = dlg.NewDiscPct;
                row.DiskonNominal = dlg.NewDiscRp;
            }
            if (!string.IsNullOrWhiteSpace(dlg.SupervisorOverrideToken))
                ViewModel.ActiveSupervisorOverrideToken = dlg.SupervisorOverrideToken;
            row.RecalcSubtotal();
            ViewModel.RefreshSpotlightForSelected();
            await ViewModel.RecalculateTotalsAsync();
        }
    });

    private Task OpenPaymentAsync() => RunModalFlowAsync(async () =>
    {
        if (ViewModel.CartItems.Count == 0)
        {
            ViewModel.ErrorBanner = "Keranjang masih kosong.";
            return;
        }

        var dlg = new PaymentDialog(ViewModel);
        await _dialogs.ShowDialogAsync(dlg);
        if (dlg.CustomerChangedInDialog && dlg.CreatedSale is null)
            ViewModel.CurrentCustomer = dlg.SelectedCustomer;
        if (dlg.CreatedSale is not { } sale)
            return;

        _customerDisplay?.ShowThankYou(sale.Kembalian, ViewModel.StoreName);
        ViewModel.SendVfdUpdate("TERIMA KASIH", $"Kembali Rp {sale.Kembalian:N0}");

        string? hwErr = null;
        if (dlg.ShouldOpenDrawer && !ViewModel.Hardware.OpenCashDrawer(ViewModel.Session.Terminal, out var drawerErr))
            hwErr = drawerErr ?? "Laci kasir gagal dibuka.";

        if (dlg.ShouldPrintReceipt)
        {
            bool useServerPrint = ViewModel.Session.Terminal.UseServerPrintBehavior;
            bool autoPrint = useServerPrint ? ViewModel.Session.StoreSettings.AutoCetakStruk : ViewModel.Session.Terminal.LocalAutoPrint;
            bool askConfirm = useServerPrint
                ? (!autoPrint && ViewModel.Session.StoreSettings.KonfirmasiCetak)
                : (!autoPrint && ViewModel.Session.Terminal.PrinterConfirm);

            bool doPrint = true;
            if (askConfirm)
            {
                string promptMsg = $"Transaksi {sale.Notrans} tersimpan!\nCetak struk sekarang?"
                    + (sale.GetVoucher ? $"\n(Termasuk Voucher Promo: {sale.GetVoucherKode})" : "");
                doPrint = await _dialogs.ShowConfirmAsync("Konfirmasi Cetak Struk", promptMsg, "Cetak", "Lewati");
            }
            if (doPrint)
            {
                var (ok, printErr) = await ViewModel.PrintReceiptAsync(sale.Notrans);
                if (!ok) hwErr = string.IsNullOrEmpty(hwErr) ? printErr : $"{hwErr} | {printErr}";
            }
        }

        ViewModel.RecordCompletedSale(sale);
        ViewModel.StatusBanner = $"Transaksi {sale.Notrans} tersimpan! Kembalian: Rp {sale.Kembalian:N0}";
        ViewModel.ResetTransaction(preserveRecentChangeCallout: true);
        if (!string.IsNullOrWhiteSpace(hwErr))
            ViewModel.ErrorBanner = hwErr;
        await ViewModel.RefreshPendingCountAsync();

        if (ViewModel.Session.StoreSettings.TampilBhpTransaksi)
        {
            bool openBhp = await _dialogs.ShowConfirmAsync(
                "Pemakaian BHP Transaksi",
                $"Transaksi {sale.Notrans} selesai.\nCatat pemakaian bahan habis pakai (BHP) sekarang?",
                "Buka Workspace BHP",
                "Lewati");
            if (openBhp)
                await SwitchWorkspaceModeAsync(PosWorkspaceMode.InternalUsage);
        }
    });

    private Task OpenSearchItemAsync() => RunModalFlowAsync(async () =>
    {
        var dlg = new SearchItemDialog(ViewModel.Api, ViewModel.Session.StoreSettings);
        var res = await _dialogs.ShowDialogAsync(dlg);
        if ((res == ContentDialogResult.Primary || dlg.SelectedItem is not null) && dlg.SelectedItem is not null)
            await ViewModel.AddItemByCodeAsync(dlg.SelectedItem.KodeBarang, 1m, null);
    });

    private Task OpenCatalogAsync() => RunModalFlowAsync(async () =>
    {
        if (!ViewModel.CanCatalog) return;
        var dlg = new CatalogDialog(ViewModel.Api, ViewModel.Session.StoreSettings);
        var res = await _dialogs.ShowDialogAsync(dlg);
        if (res == ContentDialogResult.Primary || dlg.SelectedBundleToAdd is not null || dlg.SelectedToAdd is not null)
        {
            if (dlg.SelectedBundleToAdd is not null)
                await ViewModel.AddItemByCodeAsync(dlg.SelectedBundleToAdd.KodeBarang, 1m, null);
            else if (dlg.SelectedToAdd is not null)
                await ViewModel.AddItemByCodeAsync(dlg.SelectedToAdd.KodeBarang, 1m, null);
        }
    });

    private Task OpenSelectCustomerAsync() => RunModalFlowAsync(async () =>
    {
        await SelectCustomerFlowCoreAsync();
    });

    private async Task SelectCustomerFlowCoreAsync()
    {
        var dlg = new SearchCustomerDialog(ViewModel.Api);
        var res = await _dialogs.ShowDialogAsync(dlg);
        if (dlg.RequestNewMember)
        {
            await CreateNewMemberFlowCoreAsync();
            return;
        }
        if (!string.IsNullOrWhiteSpace(dlg.RequestEditCustomerCode))
        {
            var st = await ViewModel.Api.GetCustomerStatusAsync(dlg.RequestEditCustomerCode);
            if (st.Success && st.Data is not null)
            {
                var editDlg = new QuickMemberDialog(ViewModel.Api, st.Data, ViewModel.Session.StoreSettings.MasaAktifMemberBulan);
                if (await _dialogs.ShowDialogAsync(editDlg) == ContentDialogResult.Primary)
                    await ViewModel.SetCustomerAsync(dlg.RequestEditCustomerCode);
            }
            return;
        }
        if ((res is ContentDialogResult.Primary or ContentDialogResult.Secondary || !string.IsNullOrWhiteSpace(dlg.SelectedCustomerCode))
            && !string.IsNullOrWhiteSpace(dlg.SelectedCustomerCode))
        {
            await ViewModel.SetCustomerAsync(dlg.SelectedCustomerCode);
        }
    }

    private async Task CreateNewMemberFlowCoreAsync()
    {
        if (!ViewModel.CanNewMember) return;
        var dlg = new QuickMemberDialog(ViewModel.Api, existing: null, masaAktifMemberBulan: ViewModel.Session.StoreSettings.MasaAktifMemberBulan);
        if (await _dialogs.ShowDialogAsync(dlg) == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(dlg.SavedCustomerCode))
        {
            await ViewModel.SetCustomerAsync(dlg.SavedCustomerCode);
            ViewModel.StatusBanner = $"Member baru '{dlg.SavedCustomerCode}' berhasil didaftarkan & dipilih.";
        }
    }

    private Task OpenRecallPendingAsync() => RunModalFlowAsync(async () =>
    {
        var dlg = new PendingListDialog(
            ViewModel.Api,
            ViewModel.StoreName,
            ViewModel.Session.StoreSettings.Alamat,
            ViewModel.Session.StoreSettings.Telp,
            ViewModel.Session.Terminal.ReceiptColumns);
        var res = await _dialogs.ShowDialogAsync(dlg);
        if ((res == ContentDialogResult.Primary || !string.IsNullOrWhiteSpace(dlg.RecallNotrans)) && !string.IsNullOrWhiteSpace(dlg.RecallNotrans))
        {
            var detailRes = await ViewModel.Api.GetPendingDetailAsync(dlg.RecallNotrans);
            if (detailRes.Success)
            {
                ViewModel.ResetTransaction();
                ViewModel.ActivePendingNotrans = dlg.RecallNotrans;
                await ViewModel.SetCustomerAsync(detailRes.Data.KodePelanggan);
                foreach (var it in detailRes.Data.Items)
                    await ViewModel.RestorePendingLineAsync(it);
                ViewModel.StatusBanner = $"Transaksi Pending {dlg.RecallNotrans} berhasil di-recall.";
            }
        }
        await ViewModel.RefreshPendingCountAsync();
    });

    private Task SavePendingWithPrintPromptAsync() => RunModalFlowAsync(async () =>
    {
        if (ViewModel.CartItems.Count == 0)
        {
            ViewModel.ErrorBanner = "Keranjang masih kosong.";
            return;
        }
        var snapshotItems = ViewModel.CartItems.Select(x => (x.NamaBarang, x.Qty, x.SatuanJual, x.HargaSatuan)).ToList();
        var custName = ViewModel.CurrentCustomer.NamaPelanggan;
        var savedNo = await ViewModel.SavePendingTransactionAsync();
        if (!string.IsNullOrWhiteSpace(savedNo))
        {
            bool doPrint = await _dialogs.ShowConfirmAsync(
                "Cetak Order Pending?",
                $"Transaksi disimpan ke Pending ({savedNo}).\nApakah akan mencetak slip Order Pending?",
                primaryText: "Cetak",
                closeText: "Tidak");

            if (doPrint)
            {
                var txt = ReceiptFormatter.FormatPendingOrderText(ViewModel.StoreName, savedNo, custName, snapshotItems, ViewModel.Session.Terminal.ReceiptColumns);
                if (!ViewModel.Hardware.PrintRawEscPos(ViewModel.Session.Terminal.PrinterName, ReceiptFormatter.BuildEscPosBytes(txt), out var printErr))
                    ViewModel.ErrorBanner = printErr ?? "Printer slip pending gagal mencetak.";
            }
        }
    });

    private Task CancelTransactionWithAuthAsync() => RunModalFlowAsync(async () =>
    {
        if (ViewModel.CartItems.Count == 0) return;
        if (ViewModel.Session.CurrentUser is { IsAdminOrSupervisor: false })
        {
            var authDlg = new SupervisorAuthDialog(ViewModel.Api, "Batalkan Transaksi");
            await _dialogs.ShowDialogAsync(authDlg);
            if (!authDlg.IsAuthorized) return;
            await ViewModel.Api.RecordPosAuditEventAsync(
                "CART",
                $"Batalkan transaksi kasir ({ViewModel.CartItems.Count} item)",
                "DELETE",
                authDlg.OverrideToken);
        }
        else
        {
            bool ok = await _dialogs.ShowConfirmAsync(
                "Batalkan Transaksi",
                $"Kosongkan keranjang ({ViewModel.CartItems.Count} item)?",
                primaryText: "Ya, Kosongkan",
                closeText: "Batal",
                defaultButton: ContentDialogButton.Close);
            if (!ok) return;
        }
        ViewModel.ResetTransaction();
        ViewModel.StatusBanner = "Transaksi dibatalkan.";
    });

    private async Task<bool> RequireSupervisorCoreAsync(string actionTitle)
    {
        if (ViewModel.Session.CurrentUser?.IsAdminOrSupervisor == true) return true;
        var auth = new SupervisorAuthDialog(ViewModel.Api, actionTitle);
        await _dialogs.ShowDialogAsync(auth);
        return auth.IsAuthorized;
    }

    private async Task<bool> EnsureMemberSelectedCoreAsync()
    {
        if (ViewModel.CurrentCustomer.IsMember) return true;
        await SelectCustomerFlowCoreAsync();
        return ViewModel.CurrentCustomer.IsMember;
    }

    private async Task OpenRedeemPointsCoreAsync()
    {
        if (!ViewModel.CanRedeemPoints) return;
        if (!await EnsureMemberSelectedCoreAsync()) return;
        var dlg = new RedeemPointsDialog(
            ViewModel.Api,
            ViewModel.CurrentCustomer,
            ViewModel.Session.StoreSettings.NilaiPoin,
            ViewModel.Session.StoreSettings.GudangPenjualan,
            ViewModel.Hardware,
            ViewModel.Session.Terminal,
            ViewModel.StoreName);
        await _dialogs.ShowDialogAsync(dlg);
        if (!string.IsNullOrWhiteSpace(dlg.ResultMessage))
        {
            ViewModel.StatusBanner = dlg.ResultMessage;
            await ViewModel.SetCustomerAsync(ViewModel.CurrentCustomer.KodePelanggan);
        }
    }

    private async void OnModeKasirClick(object sender, RoutedEventArgs e)
    {
        SyncModeToggleButtons(_currentMode);
        await SwitchWorkspaceModeAsync(PosWorkspaceMode.Kasir);
    }

    private async void OnModePriceTagClick(object sender, RoutedEventArgs e)
    {
        SyncModeToggleButtons(_currentMode);
        await SwitchWorkspaceModeAsync(PosWorkspaceMode.PriceTag);
    }

    private async void OnModeBhpClick(object sender, RoutedEventArgs e)
    {
        SyncModeToggleButtons(_currentMode);
        await SwitchWorkspaceModeAsync(PosWorkspaceMode.InternalUsage);
    }

    private async void OnKasirModeShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        a.Handled = true;
        await SwitchWorkspaceModeAsync(PosWorkspaceMode.Kasir);
    }

    private async void OnEscapeShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (_dialogs.IsDialogOpen || _currentMode == PosWorkspaceMode.Kasir)
            return;

        a.Handled = true;
        await SwitchWorkspaceModeAsync(PosWorkspaceMode.Kasir);
    }

    private async Task SwitchWorkspaceModeAsync(PosWorkspaceMode target)
    {
        if (_dialogs.IsDialogOpen)
        {
            SyncModeToggleButtons(_currentMode);
            return;
        }

        if (_currentMode == target)
        {
            SyncModeToggleButtons(target);
            FocusActiveWorkspaceInput();
            return;
        }

        if (target == PosWorkspaceMode.PriceTag && !ViewModel.CanPriceTag)
        {
            SyncModeToggleButtons(_currentMode);
            return;
        }

        if (target == PosWorkspaceMode.InternalUsage)
        {
            bool authorized = await RequireSupervisorCoreAsync("Pemakaian Barang Internal");
            if (!authorized)
            {
                SyncModeToggleButtons(_currentMode);
                FocusActiveWorkspaceInput();
                return;
            }
        }

        _currentMode = target;
        KasirWorkspaceGrid.Visibility = target == PosWorkspaceMode.Kasir ? Visibility.Visible : Visibility.Collapsed;
        PriceTagWorkspace.Visibility = target == PosWorkspaceMode.PriceTag ? Visibility.Visible : Visibility.Collapsed;
        InternalUsageWorkspace.Visibility = target == PosWorkspaceMode.InternalUsage ? Visibility.Visible : Visibility.Collapsed;
        SyncModeToggleButtons(target);

        if (target == PosWorkspaceMode.PriceTag)
            PriceTagWorkspace.Activate();
        else if (target == PosWorkspaceMode.InternalUsage)
            InternalUsageWorkspace.Activate();
        else
            FocusBarcode();
    }

    private void SyncModeToggleButtons(PosWorkspaceMode mode)
    {
        if (ModeKasirBtn is null || ModePriceTagBtn is null || ModeBhpBtn is null) return;
        ModeKasirBtn.IsChecked = mode == PosWorkspaceMode.Kasir;
        ModePriceTagBtn.IsChecked = mode == PosWorkspaceMode.PriceTag;
        ModeBhpBtn.IsChecked = mode == PosWorkspaceMode.InternalUsage;
    }

    private void FocusActiveWorkspaceInput()
    {
        switch (_currentMode)
        {
            case PosWorkspaceMode.PriceTag:
                PriceTagWorkspace.FocusInput();
                break;
            case PosWorkspaceMode.InternalUsage:
                InternalUsageWorkspace.FocusInput();
                break;
            default:
                FocusBarcode();
                break;
        }
    }

    // ─── UI Click & KeyboardAccelerator Bindings ─────────────────────────────
    private async void OnEditLineClick(object sender, RoutedEventArgs e) => await EditLineAsync((sender as FrameworkElement)?.Tag as CartItemModel);
    private async void OnEditLineShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (_currentMode != PosWorkspaceMode.Kasir) return;
        a.Handled = true;
        await EditLineAsync(null);
    }
    private async void OnPayClick(object sender, RoutedEventArgs e) => await OpenPaymentAsync();
    private async void OnPayShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (_dialogs.IsDialogOpen) return;
        a.Handled = true;
        switch (_currentMode)
        {
            case PosWorkspaceMode.PriceTag:
                await PriceTagWorkspace.TriggerPrintAsync();
                break;
            case PosWorkspaceMode.InternalUsage:
                await InternalUsageWorkspace.TriggerSaveAsync();
                break;
            default:
                await OpenPaymentAsync();
                break;
        }
    }
    private async void OnCatalogClick(object sender, RoutedEventArgs e) => await OpenCatalogAsync();
    private async void OnCatalogShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (_currentMode != PosWorkspaceMode.Kasir) return;
        a.Handled = true;
        await OpenCatalogAsync();
    }
    private async void OnSearchItemClick(object sender, RoutedEventArgs e) => await OpenSearchItemAsync();
    private async void OnSearchItemShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (_dialogs.IsDialogOpen) return;
        a.Handled = true;
        switch (_currentMode)
        {
            case PosWorkspaceMode.PriceTag:
                await PriceTagWorkspace.TriggerSearchAsync();
                break;
            case PosWorkspaceMode.InternalUsage:
                await InternalUsageWorkspace.TriggerSearchAsync();
                break;
            default:
                await OpenSearchItemAsync();
                break;
        }
    }
    private async void OnSelectCustomerClick(object sender, RoutedEventArgs e) => await OpenSelectCustomerAsync();
    private async void OnSelectCustomerShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (_currentMode != PosWorkspaceMode.Kasir) return;
        a.Handled = true;
        await OpenSelectCustomerAsync();
    }
    private async void OnPendingShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (_dialogs.IsDialogOpen) return;
        a.Handled = true;
        if (_currentMode == PosWorkspaceMode.PriceTag)
            await PriceTagWorkspace.TriggerSavePdfAsync();
        else if (_currentMode == PosWorkspaceMode.Kasir)
            await SavePendingWithPrintPromptAsync();
    }
    private async void OnSavePendingClick(object sender, RoutedEventArgs e) => await SavePendingWithPrintPromptAsync();
    private async void OnRecallPendingClick(object sender, RoutedEventArgs e) => await OpenRecallPendingAsync();
    private async void OnRecallPendingShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (_currentMode != PosWorkspaceMode.Kasir) return;
        a.Handled = true;
        await OpenRecallPendingAsync();
    }
    private async void OnCancelTransactionClick(object sender, RoutedEventArgs e) => await CancelTransactionWithAuthAsync();
    private async void OnCancelTransactionShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (_dialogs.IsDialogOpen) return;
        a.Handled = true;
        switch (_currentMode)
        {
            case PosWorkspaceMode.PriceTag:
                PriceTagWorkspace.TriggerClearQueue();
                break;
            case PosWorkspaceMode.InternalUsage:
                InternalUsageWorkspace.TriggerClearQueue();
                break;
            default:
                await CancelTransactionWithAuthAsync();
                break;
        }
    }

    private void OnOpenDrawerShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        a.Handled = true;
        if (_dialogs.IsDialogOpen) return;
        ViewModel.OpenCashDrawer();
        FocusBarcode();
    }

    private async void OnPettyCashClick(object sender, RoutedEventArgs e) => await OpenPettyCashAsync();
    private async void OnPettyCashShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a) { a.Handled = true; await OpenPettyCashAsync(); }
    private Task OpenPettyCashAsync() => RunModalFlowAsync(async () =>
    {
        if (!ViewModel.CanPettyCash) return;
        await _dialogs.ShowDialogAsync(new PettyCashDialog(ViewModel.Api, ViewModel.Hardware, ViewModel.Session.Terminal, ViewModel.StoreName));
    });

    private async void OnRedeemPointsShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        a.Handled = true;
        await RunModalFlowAsync(OpenRedeemPointsCoreAsync);
    }

    private async void OnRedeemPointsClick(object sender, RoutedEventArgs e) =>
        await RunModalFlowAsync(OpenRedeemPointsCoreAsync);

    private async void OnPriceTagClick(object sender, RoutedEventArgs e) =>
        await SwitchWorkspaceModeAsync(PosWorkspaceMode.PriceTag);

    private async void OnRenewMemberClick(object sender, RoutedEventArgs e) => await RunModalFlowAsync(async () =>
    {
        if (!ViewModel.CurrentCustomer.IsMember) return;
        var dlg = new QuickMemberDialog(ViewModel.Api, ViewModel.CurrentCustomer, ViewModel.Session.StoreSettings.MasaAktifMemberBulan);
        if (await _dialogs.ShowDialogAsync(dlg) == ContentDialogResult.Primary)
        {
            await ViewModel.SetCustomerAsync(ViewModel.CurrentCustomer.KodePelanggan);
            ViewModel.StatusBanner = "Data & masa berlaku kartu member diperbarui.";
        }
    });

    private async void OnNewMemberClick(object sender, RoutedEventArgs e) =>
        await RunModalFlowAsync(CreateNewMemberFlowCoreAsync);

    private async void OnMemberPointsClick(object sender, RoutedEventArgs e) => await RunModalFlowAsync(async () =>
    {
        if (!ViewModel.CanMemberPoints) return;
        if (!await EnsureMemberSelectedCoreAsync()) return;
        bool canAdj = ViewModel.Session.CurrentUser?.IsAdminOrSupervisor == true;
        var dlg = new MemberPointsDialog(ViewModel.Api, ViewModel.CurrentCustomer, ViewModel.Session.StoreSettings.NilaiPoin, canAdj);
        await _dialogs.ShowDialogAsync(dlg);
        if (dlg.PointsAdjusted)
            await ViewModel.SetCustomerAsync(ViewModel.CurrentCustomer.KodePelanggan);
        if (dlg.RequestOpenRedeemPoints)
            await OpenRedeemPointsCoreAsync();
    });

    private async void OnGiveGiftClick(object sender, RoutedEventArgs e) => await RunModalFlowAsync(async () =>
    {
        if (!ViewModel.CanGiveGift) return;
        if (!await EnsureMemberSelectedCoreAsync()) return;
        var dlg = new GiveGiftDialog(ViewModel.Api, ViewModel.CurrentCustomer, ViewModel.Session.StoreSettings.GudangPenjualan, ViewModel.Hardware, ViewModel.Session.Terminal, ViewModel.StoreName);
        if (await _dialogs.ShowDialogAsync(dlg) == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(dlg.CreatedGiftNotrans))
            ViewModel.StatusBanner = $"Pemberian hadiah tersimpan ({dlg.CreatedGiftNotrans}).";
    });

    private async void OnActivePromosClick(object sender, RoutedEventArgs e) => await RunModalFlowAsync(async () =>
    {
        await _dialogs.ShowDialogAsync(new ActivePromosDialog(ViewModel.Api));
    });

    private async void OnReceivablesClick(object sender, RoutedEventArgs e) => await RunModalFlowAsync(async () =>
    {
        if (!ViewModel.CanReceivables) return;
        await _dialogs.ShowDialogAsync(new ReceivablePayDialog(ViewModel.Api, ViewModel.CurrentCustomer.KodePelanggan, ViewModel.Hardware, ViewModel.Session.Terminal, ViewModel.StoreName));
    });

    private async void OnInternalUsageClick(object sender, RoutedEventArgs e) =>
        await SwitchWorkspaceModeAsync(PosWorkspaceMode.InternalUsage);

    private async void OnServiceOrdersClick(object sender, RoutedEventArgs e) => await RunModalFlowAsync(async () =>
    {
        if (!ViewModel.CanService) return;
        await _dialogs.ShowDialogAsync(new ServiceOrdersDialog(ViewModel.Api, ViewModel.CurrentCustomer, ViewModel.Hardware, ViewModel.Session.Terminal, ViewModel.StoreName));
    });

    private async void OnCloseShiftClick(object sender, RoutedEventArgs e) => await RunModalFlowAsync(async () =>
    {
        if (!ViewModel.HasActiveShift)
        {
            var openDlg = new OpenShiftDialog(ViewModel.Api, ViewModel.CashierDisplay);
            if (await _dialogs.ShowDialogAsync(openDlg) == ContentDialogResult.Primary && openDlg.OpenedShift is not null)
            {
                ViewModel.Session.ActiveShift = openDlg.OpenedShift;
                ViewModel.RefreshHeaderInfo();
            }
            return;
        }

        var sumRes = await ViewModel.Api.GetShiftSummaryAsync(ViewModel.Session.ActiveShift!.Notrans);
        if (!sumRes.Success || sumRes.Data is null)
        {
            ViewModel.ErrorBanner = sumRes.Error ?? "Gagal memuat ringkasan shift.";
            return;
        }

        var closeDlg = new CloseShiftDialog(ViewModel, sumRes.Data);
        if (await _dialogs.ShowDialogAsync(closeDlg) == ContentDialogResult.Primary && closeDlg.ShiftClosed)
        {
            var closedNotrans = sumRes.Data.Notrans;
            ViewModel.Session.ActiveShift = null;
            ViewModel.RefreshHeaderInfo();
            ViewModel.StatusBanner = "Shift kasir berhasil ditutup & disetor.";
            if (!string.IsNullOrWhiteSpace(closeDlg.PrintWarning))
                ViewModel.ErrorBanner = closeDlg.PrintWarning;

            if (!string.IsNullOrWhiteSpace(closedNotrans)
                && await _dialogs.ShowConfirmAsync("Laporan Setoran PDF", $"Shift {closedNotrans} selesai.\nCetak atau buka Laporan Setoran Kasir (A4 PDF)?", "Cetak / Buka PDF", "Tutup"))
            {
                await DownloadAndPrintDocPdfAsync(
                    ct => ViewModel.Api.DownloadDepositPdfAsync(closedNotrans, ct),
                    $"Setoran Kasir {closedNotrans}",
                    Simpos.Printing.Models.DocumentPaperSize.A4);
            }
        }
    });

    private async Task<bool> RunCloseShiftDialogForExitAsync()
    {
        var sumRes = await ViewModel.Api.GetShiftSummaryAsync(ViewModel.Session.ActiveShift!.Notrans);
        if (!sumRes.Success || sumRes.Data is null)
        {
            ViewModel.ErrorBanner = sumRes.Error ?? "Gagal memuat ringkasan shift.";
            return false;
        }

        var closeDlg = new CloseShiftDialog(ViewModel, sumRes.Data);
        if (await _dialogs.ShowDialogAsync(closeDlg) == ContentDialogResult.Primary && closeDlg.ShiftClosed)
        {
            ViewModel.Session.ActiveShift = null;
            ViewModel.RefreshHeaderInfo();
            if (!string.IsNullOrWhiteSpace(closeDlg.PrintWarning))
                ViewModel.ErrorBanner = closeDlg.PrintWarning;
            return true;
        }

        return false;
    }

    private async Task<bool> ConfirmExitOrLogoutAsync(bool isLogout)
    {
        if (_dialogs.IsDialogOpen)
            return false;

        string actionLabel = isLogout ? "Logout" : "Keluar Aplikasi";
        var id = System.Globalization.CultureInfo.GetCultureInfo("id-ID");

        // Langkah 1: Pastikan keranjang belum dibayar tidak hilang tanpa sengaja
        if (ViewModel.CartItems.Count > 0)
        {
            var cartDlg = new ContentDialog
            {
                Title = "Keranjang Masih Berisi Barang",
                Content = new TextBlock
                {
                    Text = $"Terdapat {ViewModel.CartItems.Count} item di keranjang dengan total sementara Rp {ViewModel.GrandTotal.ToString("N0", id)}.\n\n"
                         + $"Pilih tindakan sebelum {actionLabel.ToLowerInvariant()}:",
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 480
                },
                PrimaryButtonText = "Simpan ke Pending (TP)",
                SecondaryButtonText = "Buang Keranjang",
                CloseButtonText = "Batal",
                DefaultButton = ContentDialogButton.Primary
            };

            var cartRes = await _dialogs.ShowDialogAsync(cartDlg, 480);
            if (cartRes == ContentDialogResult.Primary)
            {
                var savedNo = await ViewModel.SavePendingTransactionAsync();
                if (string.IsNullOrWhiteSpace(savedNo))
                    return false; // Gagal simpan pending -> batalkan keluar demi keamanan transaksi
            }
            else if (cartRes == ContentDialogResult.Secondary)
            {
                ViewModel.ResetTransaction();
                ViewModel.DiscardCartDraft();
            }
            else
            {
                FocusBarcode();
                return false;
            }
        }

        // Langkah 2: Cek Shift Kasir masih aktif
        if (ViewModel.HasActiveShift)
        {
            var shiftDlg = new ContentDialog
            {
                Title = "Shift Kasir Masih Aktif",
                Content = new TextBlock
                {
                    Text = $"Shift {ViewModel.Session.ActiveShift!.Notrans} masih terbuka.\n\n"
                         + "• Tutup Kasir: membuka form Setoran & Tutup Shift sebelum keluar.\n"
                         + "• Keluar Sementara: shift tetap aktif di server dan otomatis dilanjutkan saat login kembali.\n"
                         + "• Batal: kembali ke layar kasir.",
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 500
                },
                PrimaryButtonText = "Tutup Kasir",
                SecondaryButtonText = "Keluar Sementara",
                CloseButtonText = "Batal",
                DefaultButton = ContentDialogButton.Primary
            };

            var shiftRes = await _dialogs.ShowDialogAsync(shiftDlg, 500);
            if (shiftRes == ContentDialogResult.Primary)
            {
                bool closedShift = await RunCloseShiftDialogForExitAsync();
                if (!closedShift)
                {
                    FocusBarcode();
                    return false;
                }
            }
            else if (shiftRes != ContentDialogResult.Secondary)
            {
                FocusBarcode();
                return false;
            }
        }

        ViewModel.MarkCleanSessionExit();
        return true;
    }

    private async void OnReprintClick(object sender, RoutedEventArgs e) => await RunModalFlowAsync(async () =>
    {
        var dlg = new ReprintWithPreviewDialog(ViewModel.Api, ViewModel.Session.Terminal.ReceiptColumns);
        var res = await _dialogs.ShowDialogAsync(dlg);
        if ((res == ContentDialogResult.Primary || !string.IsNullOrWhiteSpace(dlg.SelectedNotrans)) && !string.IsNullOrWhiteSpace(dlg.SelectedNotrans))
        {
            var (ok, printErr) = await ViewModel.PrintReceiptAsync(dlg.SelectedNotrans);
            if (ok)
                ViewModel.StatusBanner = $"Struk {dlg.SelectedNotrans} dikirim ke printer.";
            else
                ViewModel.ErrorBanner = printErr;
        }
    });

    private async void OnReturnClick(object sender, RoutedEventArgs e) => await RunModalFlowAsync(async () =>
    {
        if (!ViewModel.CanReturn) return;
        if (ViewModel.Session.Terminal.AlertRetur && !await RequireSupervisorCoreAsync("Retur Penjualan")) return;
        var dlg = new ReturnSaleDialog(ViewModel.Api, ViewModel.StoreName, ViewModel.CashierDisplay, ViewModel.Session.Terminal.ReceiptColumns);
        if (await _dialogs.ShowDialogAsync(dlg) == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(dlg.CreatedReturnNotrans))
        {
            if (!string.IsNullOrWhiteSpace(dlg.ReturnSummaryText))
            {
                var bytes = ReceiptFormatter.BuildEscPosBytes(dlg.ReturnSummaryText, cutPaper: true);
                if (!ViewModel.Hardware.PrintRawEscPos(ViewModel.Session.Terminal.PrinterName, bytes, out var printErr))
                    ViewModel.ErrorBanner = printErr ?? "Printer struk retur gagal mencetak.";
            }
            ViewModel.StatusBanner = dlg.IsExchangeGoods
                ? $"Retur Tukar Barang {dlg.CreatedReturnNotrans} selesai — silakan scan barang pengganti."
                : $"Retur penjualan {dlg.CreatedReturnNotrans} berhasil diproses.";

            if (await _dialogs.ShowConfirmAsync("Bukti Retur PDF", $"Retur {dlg.CreatedReturnNotrans} tersimpan.\nCetak atau buka Bukti Retur (PDF)?", "Cetak / Buka PDF", "Tutup"))
            {
                var printSvc = App.GetService<Simpos.Printing.ISimposPrintService>();
                var paper = printSvc.Config.Document.PaperSize;
                string apiPaper = Simpos.Printing.Models.DocumentPaperSpecs.GetSpec(paper).ApiCode;
                await DownloadAndPrintDocPdfAsync(
                    ct => ViewModel.Api.DownloadReturnPdfAsync(dlg.CreatedReturnNotrans, apiPaper, ct),
                    $"Retur {dlg.CreatedReturnNotrans}",
                    paper);
            }
        }
    });

    private async Task DownloadAndPrintDocPdfAsync(
        Func<CancellationToken, Task<FrontDesk.Core.Contracts.ApiResult<byte[]>>> downloader,
        string docTitle,
        Simpos.Printing.Models.DocumentPaperSize paper)
    {
        var pdfRes = await downloader(CancellationToken.None);
        if (!pdfRes.Success || pdfRes.Data is null)
        {
            ViewModel.ErrorBanner = pdfRes.Error ?? $"Gagal mengunduh {docTitle}.";
            return;
        }

        var printSvc = App.GetService<Simpos.Printing.ISimposPrintService>();
        var res = await printSvc.PrintDocumentPdfAsync(pdfRes.Data, docTitle, paper);
        if (res.Success && res.UsedFallback)
            ViewModel.StatusBanner = $"{docTitle} dibuka di penampil PDF.";
        else if (res.Success)
            ViewModel.StatusBanner = $"{docTitle} dikirim ke printer dokumen.";
        else
            ViewModel.ErrorBanner = res.Error ?? $"Gagal mencetak {docTitle}.";
    }

    private async void OnTerminalSettingsClick(object sender, RoutedEventArgs e) => await RunModalFlowAsync(async () =>
    {
        var dlg = new TerminalSettingsDialog(ViewModel.Api, ViewModel.Hardware, ViewModel.Session.Terminal);
        if (await _dialogs.ShowDialogAsync(dlg) == ContentDialogResult.Primary)
        {
            Helpers.DisplayScaleHelper.ApplyScale(ViewModel.Session.Terminal.DisplayScale);
            ViewModel.RefreshHeaderInfo();
            ViewModel.StatusBanner = "Pengaturan terminal kasir berhasil disimpan.";
        }
    });

    private async void OnToggleTouchModeShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (_dialogs.IsDialogOpen) return;
        await ToggleTouchModeSafeAsync();
    }

    private async void OnToggleTouchModeClick(object sender, RoutedEventArgs e) =>
        await ToggleTouchModeSafeAsync();

    private async Task ToggleTouchModeSafeAsync()
    {
        try
        {
            await ViewModel.ToggleTouchModeAsync();
            FocusBarcode();
        }
        catch (Exception ex)
        {
            ViewModel.ErrorBanner = ex.Message;
        }
    }

    private void OnCalculatorClick(object sender, RoutedEventArgs e)
    {
        _navigation.LaunchCalculator();
        FocusBarcode();
    }

    private void OpenCustomerDisplay()
    {
        if (_customerDisplay is null)
        {
            _customerDisplay = new CustomerDisplayWindow(ViewModel.StoreName, ViewModel.CartItems);
            _customerDisplay.Closed += (_, _) => _customerDisplay = null;
            _customerDisplay.Activate();
        }
    }

    private void CloseCustomerDisplay()
    {
        if (_customerDisplay is not null)
        {
            var win = _customerDisplay;
            _customerDisplay = null;
            win.Close();
        }
    }

    private void OnToggleCustomerDisplayClick(object sender, RoutedEventArgs e)
    {
        if (_customerDisplay is null) OpenCustomerDisplay();
        else CloseCustomerDisplay();
        FocusBarcode();
    }

    private void OnToggleThemeClick(object sender, RoutedEventArgs e) => _navigation.ToggleTheme();

    private void OnToggleFullScreenClick(object sender, RoutedEventArgs e) => _navigation.ToggleFullScreen();

    private void OnToggleFullScreenShortcut(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        a.Handled = true;
        if (_dialogs.IsDialogOpen) return;
        _navigation.ToggleFullScreen();
    }

    private async void OnLogoutClick(object sender, RoutedEventArgs e)
    {
        if (!await ConfirmExitOrLogoutAsync(isLogout: true))
            return;
        CloseCustomerDisplay();
        ViewModel.CompleteCleanLogout();
    }
}
