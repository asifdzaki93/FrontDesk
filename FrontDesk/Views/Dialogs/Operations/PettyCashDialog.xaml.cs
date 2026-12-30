using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Views.Dialogs;

public sealed partial class PettyCashDialog : ContentDialog
{
    public PettyCashDialogViewModel ViewModel { get; }

    public PettyCashDialog(
        IKasirApiClient api,
        IHardwareBridgeService? hardware = null,
        TerminalSettings? terminal = null,
        string storeName = "SIMPOS")
    {
        ViewModel = new PettyCashDialogViewModel(api, hardware, terminal, storeName);
        DataContext = ViewModel;
        InitializeComponent();

        DialogKeyboardHelper.WireSelectorBarShortcuts(this, PettySelectorBar, [InputTabPanel, HistoryTabPanel, TransferTabPanel]);

        Opened += async (_, _) =>
        {
            NominalBox.Focus(FocusState.Programmatic);
            await ViewModel.RefreshAllAsync();
        };
        Closed += (_, _) => ViewModel.Dispose();
    }
}

