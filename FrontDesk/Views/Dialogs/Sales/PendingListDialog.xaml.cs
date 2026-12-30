using FrontDesk.Core.Contracts;
using FrontDesk.Core.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FrontDesk.Views.Dialogs;

public sealed partial class PendingListDialog : ContentDialog
{
    public PendingListDialogViewModel ViewModel { get; }
    public string? RecallNotrans => ViewModel.RecallNotrans;

    public PendingListDialog(
        IKasirApiClient api,
        string storeName = "SIMPOS",
        string? storeAddress = null,
        string? storePhone = null,
        int columns = 40)
    {
        ViewModel = new PendingListDialogViewModel(api, storeName, storeAddress, storePhone, columns);
        DataContext = ViewModel;
        InitializeComponent();

        Opened += async (_, _) =>
        {
            await ViewModel.LoadAsync();
            PendingListView.Focus(FocusState.Programmatic);
        };
        Closed += (_, _) => ViewModel.Dispose();
    }

    private void OnListDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ViewModel.SelectedItem is not null)
        {
            ViewModel.CommitRecall();
            Hide();
        }
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args) =>
        ViewModel.CommitRecall();

    private async void OnSecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        var deferral = args.GetDeferral();
        try
        {
            await ViewModel.HandleDeleteClickAsync();
        }
        finally
        {
            deferral.Complete();
        }
    }
}

