using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Views.Dialogs;

public sealed partial class RedeemPointsDialog : ContentDialog
{
    public RedeemPointsDialogViewModel ViewModel { get; }
    public string? ResultMessage => ViewModel.ResultMessage;

    public RedeemPointsDialog(
        IKasirApiClient api,
        CustomerStatusModel customer,
        decimal nilaiPerPoin,
        string gudang = "GD01",
        IHardwareBridgeService? hardware = null,
        TerminalSettings? terminal = null,
        string storeName = "SIMPOS")
    {
        ViewModel = new RedeemPointsDialogViewModel(api, customer, nilaiPerPoin, gudang, hardware, terminal, storeName);
        DataContext = ViewModel;
        InitializeComponent();

        DialogKeyboardHelper.WireSelectorBarShortcuts(this, RedeemSelectorBar, [ItemTabPanel, VoucherTabPanel]);

        Opened += async (_, _) =>
        {
            await ViewModel.LoadRewardsAsync();
            RewardListView.Focus(FocusState.Programmatic);
        };
        Closed += (_, _) => ViewModel.Dispose();
    }

    private void OnRemoveCartLineClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: RedeemCartLineVm line })
            ViewModel.RemoveCartLine(line);
    }
}

