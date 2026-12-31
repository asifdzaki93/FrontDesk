using System.ComponentModel;
using System.Diagnostics;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FrontDesk.Views.Dialogs;

public sealed partial class CatalogDialog : ContentDialog
{
    public CatalogDialogViewModel ViewModel { get; }
    public ItemQuoteDto? SelectedToAdd => ViewModel.SelectedToAdd;
    public BundleDto? SelectedBundleToAdd => ViewModel.SelectedBundleToAdd;

    public CatalogDialog(IKasirApiClient api, StoreRuntimeSettings? storeSettings = null)
    {
        ViewModel = new CatalogDialogViewModel(api, storeSettings);
        DataContext = ViewModel;
        InitializeComponent();

        DialogKeyboardHelper.WireSelectorBarShortcuts(this, CatalogSelectorBar, [CatalogTabPanel, BundleTabPanel]);
        DialogKeyboardHelper.WireSearchBoxToList(
            SearchBox,
            ItemsListView,
            onSearchEnter: ViewModel.SearchAsync,
            onCommitSelection: () =>
            {
                ViewModel.CommitSelection();
                Hide();
            });

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Opened += async (_, _) =>
        {
            SearchBox.Focus(FocusState.Programmatic);
            await ViewModel.InitializeAsync();
        };
        Closed += (_, _) =>
        {
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            ViewModel.Dispose();
        };
    }

    private void OnSelectorSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        ViewModel.SelectedTabIndex = sender.SelectedItem is not null ? sender.Items.IndexOf(sender.SelectedItem) : 0;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ViewModel.ProductImageUrl)) return;
        if (string.IsNullOrWhiteSpace(ViewModel.ProductImageUrl))
        {
            ProductImage.Source = null;
            return;
        }
        try
        {
            ProductImage.Source = new BitmapImage(new Uri(ViewModel.ProductImageUrl));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[CatalogDialog] Product image load failed: {ex.Message}");
        }
    }

    private void OnItemsDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ViewModel.SelectedItem is not null)
        {
            ViewModel.CommitSelection();
            Hide();
        }
    }

    private void OnBundlesDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ViewModel.SelectedBundle is not null)
        {
            ViewModel.CommitSelection();
            Hide();
        }
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args) =>
        ViewModel.CommitSelection();
}

