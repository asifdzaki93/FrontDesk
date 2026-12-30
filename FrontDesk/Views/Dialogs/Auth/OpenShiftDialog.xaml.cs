using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Views.Dialogs;

public sealed partial class OpenShiftDialog : ContentDialog
{
    public OpenShiftDialogViewModel ViewModel { get; }
    public ActiveShiftInfo? OpenedShift => ViewModel.OpenedShift;

    public OpenShiftDialog(IKasirApiClient api, string cashierName, bool? isTouchMode = null)
    {
        bool touch = isTouchMode ?? App.GetService<ISessionState>().Terminal.TouchMode;
        ViewModel = new OpenShiftDialogViewModel(api, cashierName, touch);
        DataContext = ViewModel;
        InitializeComponent();

        Opened += (_, _) => SaldoBox.Focus(FocusState.Programmatic);
        Closed += (_, _) => ViewModel.Dispose();
    }

    private void OnPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string raw } && decimal.TryParse(raw, out decimal amt))
            ViewModel.SetPreset(amt);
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

