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

    public QuickMemberDialog(IKasirApiClient api, CustomerStatusModel? existing = null, decimal masaAktifMemberBulan = 12m)
    {
        ViewModel = new QuickMemberDialogViewModel(api, existing, masaAktifMemberBulan);
        DataContext = ViewModel;
        InitializeComponent();

        Opened += async (_, _) =>
        {
            await ViewModel.InitializeAsync();
            if (ViewModel.IsEditMode) NamaBox.Focus(FocusState.Programmatic);
            else NamaBox.Focus(FocusState.Programmatic);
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

