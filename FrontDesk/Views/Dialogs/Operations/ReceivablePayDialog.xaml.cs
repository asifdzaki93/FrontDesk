using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FrontDesk.Views.Dialogs;

public sealed partial class ReceivablePayDialog : ContentDialog
{
    public ReceivablePayDialogViewModel ViewModel { get; }

    public ReceivablePayDialog(
        IKasirApiClient api,
        string? initialCustomer = null,
        IHardwareBridgeService? hardware = null,
        TerminalSettings? terminal = null,
        string storeName = "SIMPOS")
    {
        ViewModel = new ReceivablePayDialogViewModel(api, initialCustomer, hardware, terminal, storeName);
        DataContext = ViewModel;
        InitializeComponent();

        Opened += async (_, _) =>
        {
            CustomerFilterBox.Focus(FocusState.Programmatic);
            await ViewModel.LoadAsync();
        };
        Closed += (_, _) => ViewModel.Dispose();
    }

    private async void OnFilterKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        await ViewModel.LoadAsync();
    }

    private async void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Dialog tetap terbuka setelah pelunasan agar kasir dapat melanjutkan pembayaran faktur lain.
        args.Cancel = true;
        var deferral = args.GetDeferral();
        try
        {
            await ViewModel.PaySelectedAsync();
        }
        finally
        {
            deferral.Complete();
        }
    }
}

