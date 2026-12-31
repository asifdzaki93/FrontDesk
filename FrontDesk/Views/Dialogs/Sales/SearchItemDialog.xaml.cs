using System.ComponentModel;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FrontDesk.Views.Dialogs;

public sealed partial class SearchItemDialog : ContentDialog
{
    public SearchItemDialogViewModel ViewModel { get; }
    public ItemQuoteDto? SelectedItem => ViewModel.CommittedItem;
    private readonly DispatcherTimer _debounceTimer;
    private readonly Action<ItemQuoteDto>? _onQuickAppend;
    private bool _isInitializing = true;

    public SearchItemDialog(
        IKasirApiClient api,
        StoreRuntimeSettings? storeSettings = null,
        Action<ItemQuoteDto>? onQuickAppend = null)
    {
        _onQuickAppend = onQuickAppend;
        ViewModel = new SearchItemDialogViewModel(api, storeSettings);
        DataContext = ViewModel;
        InitializeComponent();

        if (_onQuickAppend is not null)
        {
            SecondaryButtonText = "Tambah & Lanjut";
            SecondaryButtonClick += OnSecondaryAppendClick;
        }

        _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _debounceTimer.Tick += async (_, _) =>
        {
            _debounceTimer.Stop();
            await ViewModel.SearchAsync();
        };

        DialogKeyboardHelper.WireSearchBoxToList(
            SearchBox,
            ResultsListView,
            onSearchEnter: async () =>
            {
                _debounceTimer.Stop();
                await ViewModel.SearchAsync();
            },
            onCommitSelection: () =>
            {
                ViewModel.CommitSelection();
                Hide();
            });

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        Opened += async (_, _) =>
        {
            SearchBox.Focus(FocusState.Programmatic);
            await ViewModel.SearchAsync();
            _isInitializing = false;
        };
        Closed += (_, _) =>
        {
            _debounceTimer.Stop();
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            ViewModel.Dispose();
        };
    }

    private void OnSearchBoxTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing) return;
        _debounceTimer.Stop();
        _debounceTimer.Start();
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
            CrashLogger.LogException("SearchItemDialog.ProductImage", ex);
            ProductImage.Source = null;
        }
    }

    private void OnListDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ViewModel.SelectedRow is not null)
        {
            ViewModel.CommitSelection();
            Hide();
        }
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args) =>
        ViewModel.CommitSelection();

    private void OnSecondaryAppendClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        ViewModel.CommitSelection();
        if (ViewModel.CommittedItem is { } item)
        {
            _onQuickAppend?.Invoke(item);
            ViewModel.ErrorMessage = null;
            Title = $"Cari Barang [F10] — Ditambahkan: {item.NamaBarang}";
        }
        SearchBox.SelectAll();
        SearchBox.Focus(FocusState.Programmatic);
    }
}
