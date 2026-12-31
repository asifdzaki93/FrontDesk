using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Views.Dialogs;

public sealed partial class CartLineEditDialog : ContentDialog
{
    public CartLineEditDialogViewModel ViewModel { get; }
    public decimal NewQty => ViewModel.NewQty;
    public string NewUnit => ViewModel.NewUnit;
    public decimal NewHarga => ViewModel.NewHarga;
    public decimal NewDiscPct => ViewModel.NewDiscPct;
    public decimal NewDiscRp => ViewModel.NewDiscRp;
    public string? SupervisorOverrideToken => ViewModel.SupervisorOverrideToken;

    public CartLineEditDialog(CartItemModel item, bool canEditPrice, bool canEditDiscount)
    {
        var session = App.GetService<ISessionState>();
        var api = App.GetService<IKasirApiClient>();
        bool touch = session.Terminal.TouchMode;
        bool blockBelowCost = session.StoreSettings.BlockBelowCost;
        bool isPriv = session.CurrentUser?.IsAdminOrSupervisor == true;
        bool allowMultiUnit = session.StoreSettings.AktifMultiSatuan;
        ViewModel = new CartLineEditDialogViewModel(item, canEditPrice, canEditDiscount, touch, blockBelowCost, isPriv, api, allowMultiUnit);
        DataContext = ViewModel;
        InitializeComponent();

        Opened += (_, _) => QtyBox.Focus(FocusState.Programmatic);
        Closed += (_, _) => ViewModel.Dispose();
    }

    private void OnNumberBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is NumberBox nb)
            LineTouchNumpad.TargetNumberBox = nb;
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (!ViewModel.TryCommit())
            args.Cancel = true;
    }
}

