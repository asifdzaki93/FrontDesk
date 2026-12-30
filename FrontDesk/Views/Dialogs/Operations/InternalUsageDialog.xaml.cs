using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FrontDesk.Views.Dialogs;

public sealed partial class InternalUsageDialog : ContentDialog
{
    public InternalUsageDialogViewModel ViewModel { get; }
    public string? CreatedNotrans => ViewModel.CreatedNotrans;

    public InternalUsageDialog(
        IKasirApiClient api,
        string gudang = "GD01",
        IHardwareBridgeService? hardware = null,
        TerminalSettings? terminal = null,
        string storeName = "SIMPOS")
    {
        ViewModel = new InternalUsageDialogViewModel(api, gudang, hardware, terminal, storeName);
        DataContext = ViewModel;
        InitializeComponent();

        Opened += (_, _) => KodeBox.Focus(FocusState.Programmatic);
        Closed += (_, _) => ViewModel.Dispose();
    }

    private async void OnKodeKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        await ViewModel.AddItemAsync();
    }

    private void OnRemoveLineClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: InternalUsageLineVm line })
            ViewModel.RemoveLine(line);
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

