using System.ComponentModel;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using FrontDesk.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FrontDesk.Views.Dialogs;

public sealed partial class CloseShiftDialog : ContentDialog
{
    public CloseShiftDialogViewModel ViewModel { get; }
    public bool ShiftClosed => ViewModel.ShiftClosed;
    public string? PrintWarning => ViewModel.PrintWarning;

    public CloseShiftDialog(PosPageViewModel posVm, SetoranSummaryDto summary)
    {
        ViewModel = new CloseShiftDialogViewModel(
            posVm.Api,
            posVm.Hardware,
            posVm.Session.Terminal,
            posVm.StoreName,
            posVm.CashierDisplay,
            summary);
        DataContext = ViewModel;
        InitializeComponent();

        DialogKeyboardHelper.WireSelectorBarShortcuts(this, ShiftSelectorBar, [DenomTabPanel, ExpenseTabPanel]);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ActualThemeChanged += (_, _) => ApplySelisihVisualState();
        Loaded += (_, _) => ApplySelisihVisualState();
        Closed += (_, _) =>
        {
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            ViewModel.Dispose();
        };
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.SelisihState))
            ApplySelisihVisualState();
    }

    private void ApplySelisihVisualState()
    {
        var (bgKey, fgKey) = ViewModel.SelisihState switch
        {
            < 0 => ("StatusDangerBgBrush", "StatusDangerFgBrush"),
            > 0 => ("StatusWarningBgBrush", "StatusWarningFgBrush"),
            _ => ("StatusSuccessBgBrush", "StatusSuccessFgBrush")
        };

        if (ThemeResourceHelper.TryGetBrush(this, bgKey) is { } bgBrush)
            SelisihCard.Background = bgBrush;
        if (ThemeResourceHelper.TryGetBrush(this, fgKey) is { } fgBrush)
        {
            SelisihLabelText.Foreground = fgBrush;
            SelisihValueText.Foreground = fgBrush;
        }
    }

    private void OnNumberBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is NumberBox nb)
            ShiftTouchNumpad.TargetNumberBox = nb;
    }

    private void OnRemoveExpenseClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ShiftExpenseItemVm row })
            ViewModel.RemoveExpenseRow(row);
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

