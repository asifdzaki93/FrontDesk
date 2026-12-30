using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Views.Dialogs;

public sealed partial class ServiceOrdersDialog : ContentDialog
{
    public ServiceOrdersDialogViewModel ViewModel { get; }

    public ServiceOrdersDialog(
        IKasirApiClient api,
        CustomerStatusModel? currentCustomer = null,
        IHardwareBridgeService? hardware = null,
        TerminalSettings? terminal = null,
        string storeName = "SIMPOS")
    {
        ViewModel = new ServiceOrdersDialogViewModel(api, currentCustomer, hardware, terminal, storeName);
        DataContext = ViewModel;
        InitializeComponent();

        DialogKeyboardHelper.WireSelectorBarShortcuts(this, ServiceSelectorBar, [NewOrderTabPanel, ListOrdersTabPanel, InstallmentsTabPanel]);

        Opened += async (_, _) =>
        {
            ServiceCatalogCombo.Focus(FocusState.Programmatic);
            await ViewModel.LoadAllAsync();
        };
        Closed += (_, _) => ViewModel.Dispose();
    }
}

