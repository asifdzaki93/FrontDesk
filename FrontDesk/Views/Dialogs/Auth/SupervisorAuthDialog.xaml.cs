using FrontDesk.Core.Contracts;
using FrontDesk.Core.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FrontDesk.Views.Dialogs;

public sealed partial class SupervisorAuthDialog : ContentDialog
{
    public SupervisorAuthDialogViewModel ViewModel { get; }
    public bool IsAuthorized => ViewModel.IsAuthorized;
    public string? AuthorizedBy => ViewModel.AuthorizedBy;
    public string? AuthorizedId => ViewModel.AuthorizedId;
    public string? OverrideToken => ViewModel.OverrideToken;

    public SupervisorAuthDialog(IKasirApiClient api, string actionTitle)
    {
        ViewModel = new SupervisorAuthDialogViewModel(api, actionTitle);
        DataContext = ViewModel;
        InitializeComponent();

        Opened += (_, _) => PwdBox.Focus(FocusState.Programmatic);
        Closed += (_, _) => ViewModel.Dispose();
    }

    private async void PwdBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        if (await ViewModel.VerifyAsync())
            Hide();
    }

    private async void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            if (!await ViewModel.VerifyAsync())
                args.Cancel = true;
        }
        finally
        {
            deferral.Complete();
        }
    }
}

