using FrontDesk.Core.Contracts;
using FrontDesk.Core.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FrontDesk.Views.Dialogs;

public sealed partial class ReturnSaleDialog : ContentDialog
{
    public ReturnSaleDialogViewModel ViewModel { get; }
    public string? CreatedReturnNotrans => ViewModel.CreatedReturnNotrans;
    public string ReturnSummaryText => ViewModel.ReturnSummaryText;
    public bool IsExchangeGoods => ViewModel.IsExchangeGoods;

    public ReturnSaleDialog(IKasirApiClient api, string storeName = "SIMPOS", string cashierName = "Kasir", int columns = 40)
    {
        ViewModel = new ReturnSaleDialogViewModel(api, storeName, cashierName, columns);
        DataContext = ViewModel;
        InitializeComponent();

        Opened += (_, _) => NoRefBox.Focus(FocusState.Programmatic);
        Closed += (_, _) => ViewModel.Dispose();
    }

    private async void OnNoRefKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        await ViewModel.LoadInvoiceAsync();
    }

    private async void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            if (!await ViewModel.SubmitAsync())
                args.Cancel = true;
        }
        finally
        {
            deferral.Complete();
        }
    }
}

