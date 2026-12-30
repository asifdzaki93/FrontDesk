using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Views.Dialogs;

public sealed partial class MemberPointsDialog : ContentDialog
{
    public MemberPointsDialogViewModel ViewModel { get; }
    public bool RequestOpenRedeemPoints => ViewModel.RequestOpenRedeemPoints;
    public bool PointsAdjusted => ViewModel.PointsAdjusted;

    public MemberPointsDialog(IKasirApiClient api, CustomerStatusModel customer, decimal nilaiPerPoin, bool canAdjustPoints = false)
    {
        ViewModel = new MemberPointsDialogViewModel(api, customer, nilaiPerPoin, canAdjustPoints);
        DataContext = ViewModel;
        InitializeComponent();

        Opened += async (_, _) => await ViewModel.LoadHistoryAsync();
        Closed += (_, _) => ViewModel.Dispose();
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args) =>
        ViewModel.RequestOpenRedeemPoints = true;
}

