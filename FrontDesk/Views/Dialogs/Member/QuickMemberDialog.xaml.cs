using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Views.Dialogs;

public sealed partial class QuickMemberDialog : ContentDialog
{
    public QuickMemberDialogViewModel ViewModel { get; }
    public string? SavedCustomerCode => ViewModel.SavedCustomerCode;

    public QuickMemberDialog(IKasirApiClient api, CustomerStatusModel? existing = null)
    {
        ViewModel = new QuickMemberDialogViewModel(api, existing);
        DataContext = ViewModel;
        InitializeComponent();

        Opened += (_, _) =>
        {
            if (ViewModel.IsEditMode) NamaBox.Focus(FocusState.Programmatic);
            else KodeBox.Focus(FocusState.Programmatic);
        };
        Closed += (_, _) => ViewModel.Dispose();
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

