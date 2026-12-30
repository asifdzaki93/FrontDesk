using FrontDesk.Core.Contracts;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace FrontDesk.Views.Dialogs;

public sealed partial class ActivePromosDialog : ContentDialog
{
    public ActivePromosDialogViewModel ViewModel { get; }
    public string? SelectedVoucherCode => ViewModel.SelectedVoucherCode;

    public ActivePromosDialog(IKasirApiClient api, bool pickVoucherMode = false)
    {
        ViewModel = new ActivePromosDialogViewModel(api, pickVoucherMode);
        DataContext = ViewModel;
        InitializeComponent();

        DialogKeyboardHelper.WireSelectorBarShortcuts(this, PromoSelectorBar, [PromoTabPanel, VoucherTabPanel]);
        if (pickVoucherMode)
            PromoSelectorBar.SelectedItem = VoucherTabItem;

        Opened += async (_, _) => await ViewModel.LoadAsync();
        Closed += (_, _) => ViewModel.Dispose();
    }

    private void OnCopyVoucherClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string code })
        {
            var dp = new DataPackage();
            dp.SetText(code);
            Clipboard.SetContent(dp);
        }
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args) =>
        ViewModel.CommitSelection();
}

