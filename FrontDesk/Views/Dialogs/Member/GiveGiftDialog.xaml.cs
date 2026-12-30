using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Views.Dialogs;

public sealed partial class GiveGiftDialog : ContentDialog
{
    public GiveGiftDialogViewModel ViewModel { get; }
    public string? CreatedGiftNotrans => ViewModel.CreatedGiftNotrans;

    public GiveGiftDialog(
        IKasirApiClient api,
        CustomerStatusModel customer,
        string gudang = "GD01",
        IHardwareBridgeService? hardware = null,
        TerminalSettings? terminal = null,
        string storeName = "SIMPOS")
    {
        ViewModel = new GiveGiftDialogViewModel(api, customer, gudang, hardware, terminal, storeName);
        DataContext = ViewModel;
        InitializeComponent();

        DialogKeyboardHelper.WireSearchBoxToList(
            SearchBox,
            GiftListView,
            onSearchEnter: ViewModel.SearchAsync,
            onCommitSelection: () => ViewModel.TryAddSelectedToCart());

        Opened += async (_, _) =>
        {
            SearchBox.Focus(FocusState.Programmatic);
            await ViewModel.SearchAsync();
        };
        Closed += (_, _) => ViewModel.Dispose();
    }

    private void OnAddGiftClick(object sender, RoutedEventArgs e) => ViewModel.TryAddSelectedToCart();

    private void OnRemoveCartLineClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: GiftCartLineVm line })
            ViewModel.RemoveCartLine(line);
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

