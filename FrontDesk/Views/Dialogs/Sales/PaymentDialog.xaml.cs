using System.ComponentModel;
using System.Globalization;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using FrontDesk.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace FrontDesk.Views.Dialogs;

public sealed partial class PaymentDialog : ContentDialog
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");

    public PaymentDialogViewModel ViewModel { get; }
    public SaleCreatedDto? CreatedSale => ViewModel.CreatedSale;
    public CustomerStatusModel SelectedCustomer => ViewModel.CurrentCustomer;
    public bool CustomerChangedInDialog => ViewModel.CustomerChangedInDialog;
    public bool ShouldPrintReceipt => ViewModel.ShouldPrintReceipt;
    public bool ShouldOpenDrawer => ViewModel.ShouldOpenDrawer;

    public PaymentDialog(PosPageViewModel posVm)
    {
        ViewModel = new PaymentDialogViewModel(
            posVm.Api,
            posVm.Session,
            posVm.StoreName,
            posVm.CashierDisplay,
            posVm.CurrentCustomer,
            posVm.CartItems,
            posVm.SubtotalItems,
            posVm.GrandTotal,
            posVm.ActiveCartPromo,
            posVm.ActivePendingNotrans,
            posVm.Banks,
            posVm.ActiveSupervisorOverrideToken);
        DataContext = ViewModel;
        InitializeComponent();

        NumberBoxLiveHelper.AttachLiveTextChanged(TunaiBox, val => ViewModel.UpdateLiveTunai(val));

        DialogKeyboardHelper.WireSelectorBarShortcuts(
            this,
            PaymentSelectorBar,
            [TunaiTabPanel, KartuTabPanel, VoucherTabPanel, PoinTabPanel, KreditTabPanel],
            enableFunctionKeysF1ToF5: true);

        PaymentSelectorBar.SelectionChanged += (_, _) =>
        {
            if (PaymentSelectorBar.SelectedItem == PaymentSelectorBar.Items[4] && ViewModel.ShowInlineMemberPicker)
                MemberSearchBox.Focus(FocusState.Programmatic);
        };

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ActualThemeChanged += (_, _) => ApplySettlementVisualState();
        Loaded += (_, _) => ApplySettlementVisualState();
        Opened += (_, _) => TunaiBox.Focus(FocusState.Programmatic);
        Closed += (_, _) =>
        {
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            ViewModel.Dispose();
        };
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.SettlementState))
            ApplySettlementVisualState();
    }

    private void ApplySettlementVisualState()
    {
        var (bgKey, fgKey) = ViewModel.SettlementState switch
        {
            < 0 => ("StatusDangerBgBrush", "StatusDangerFgBrush"),
            > 0 => ("StatusWarningBgBrush", "StatusWarningFgBrush"),
            _ => ("StatusSuccessBgBrush", "StatusSuccessFgBrush")
        };

        if (ThemeResourceHelper.TryGetBrush(this, bgKey) is { } bgBrush)
            SettlementCard.Background = bgBrush;
        if (ThemeResourceHelper.TryGetBrush(this, fgKey) is { } fgBrush)
        {
            SettlementLabelText.Foreground = fgBrush;
            SettlementValueText.Foreground = fgBrush;
        }
    }

    private void OnNumberBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is NumberBox nb)
            PaymentTouchNumpad.TargetNumberBox = nb;
    }

    private void OnSmartCashClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SmartCashOptionVm opt })
            ViewModel.ApplySmartCash(opt.Amount);
    }

    private async void OnVoucherInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        await ViewModel.AddVoucherAsync();
    }

    private async void OnMemberSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        await ViewModel.SearchCreditMembersAsync();
    }

    private async void OnCreditMemberItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CustomerStatusModel member)
            await ViewModel.SelectCreditMemberAsync(member.KodePelanggan);
    }

    private async void OnPickVoucherClick(object sender, RoutedEventArgs e)
    {
        ActiveVouchersFlyout.Items.Clear();
        var active = await ViewModel.FetchActiveVouchersAsync();
        if (active.Count == 0)
        {
            ActiveVouchersFlyout.Items.Add(new MenuFlyoutItem { Text = "Tidak ada voucher aktif", IsEnabled = false });
            return;
        }

        foreach (var v in active)
        {
            var item = new MenuFlyoutItem { Text = $"{v.KodeVoucher} — Rp {v.Nilai.ToString("N0", Id)}" };
            item.Click += async (_, _) =>
            {
                ViewModel.VoucherInput = v.KodeVoucher;
                await ViewModel.AddVoucherAsync();
            };
            ActiveVouchersFlyout.Items.Add(item);
        }
    }

    private void OnRemoveVoucherClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: AppliedVoucherVm v })
            ViewModel.RemoveVoucher(v);
    }

    private void OnClearTenderClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TenderChipVm chip })
            chip.ClearAction?.Invoke();
    }

    private void OnPreviewReceiptClick(object sender, RoutedEventArgs e)
    {
        PreviewReceiptTextBlock.Text = ViewModel.BuildPreviewReceiptText();
    }

    private async void OnDialogKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.F12) return;
        e.Handled = true;
        if (await ViewModel.ProcessSaleAsync())
            Hide();
    }

    private async void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            if (!await ViewModel.ProcessSaleAsync())
                args.Cancel = true;
        }
        finally
        {
            deferral.Complete();
        }
    }
}

