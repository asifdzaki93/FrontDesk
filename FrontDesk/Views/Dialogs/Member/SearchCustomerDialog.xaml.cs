using FrontDesk.Core.Contracts;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FrontDesk.Views.Dialogs;

public sealed partial class SearchCustomerDialog : ContentDialog
{
    public SearchCustomerDialogViewModel ViewModel { get; }
    public string? SelectedCustomerCode => ViewModel.SelectedCustomerCode;
    public bool RequestNewMember => ViewModel.RequestNewMember;
    public string? RequestEditCustomerCode => ViewModel.RequestEditCustomerCode;

    public SearchCustomerDialog(IKasirApiClient api)
    {
        ViewModel = new SearchCustomerDialogViewModel(api);
        DataContext = ViewModel;
        InitializeComponent();

        DialogKeyboardHelper.WireSearchBoxToList(
            SearchBox,
            ResultsListView,
            onSearchEnter: ViewModel.SearchAsync,
            onCommitSelection: () =>
            {
                ViewModel.CommitMemberSelection();
                Hide();
            });

        Opened += async (_, _) =>
        {
            SearchBox.Focus(FocusState.Programmatic);
            await ViewModel.SearchAsync();
        };
        Closed += (_, _) => ViewModel.Dispose();
    }

    private void OnNewMemberClick(object sender, RoutedEventArgs e)
    {
        ViewModel.RequestNewMember = true;
        Hide();
    }

    private void OnEditMemberClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string code })
        {
            ViewModel.RequestEditCustomerCode = code;
            Hide();
        }
    }

    private void OnListDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ViewModel.SelectedRow is not null)
        {
            ViewModel.CommitMemberSelection();
            Hide();
        }
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args) =>
        ViewModel.CommitMemberSelection();

    private void OnSecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args) =>
        ViewModel.CommitGeneralCustomer();
}

