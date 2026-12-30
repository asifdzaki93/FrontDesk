using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Simpos.Printing;
using Simpos.Printing.Models;

namespace FrontDesk.Views.Dialogs;

public sealed partial class TerminalSettingsDialog : ContentDialog
{
    public TerminalSettingsDialogViewModel ViewModel { get; }
    private readonly ISimposPrintService _printService;

    public TerminalSettingsDialog(IKasirApiClient api, IHardwareBridgeService hardware, TerminalSettings settings)
    {
        ViewModel = new TerminalSettingsDialogViewModel(api, hardware, settings);
        _printService = App.GetService<ISimposPrintService>();
        DataContext = ViewModel;
        InitializeComponent();

        LoadPrinterProfiles();

        DialogKeyboardHelper.WireSelectorBarShortcuts(
            this,
            SettingsSelectorBar,
            [PrinterTabPanel, LabelDocTabPanel, DrawerTabPanel, RulesTabPanel]);

        Opened += (_, _) => PrinterCombo.Focus(FocusState.Programmatic);
        Closed += (_, _) => ViewModel.Dispose();
    }

    private void LoadPrinterProfiles()
    {
        _printService.ReloadConfig();
        var cfg = _printService.Config;

        ReceiptTransportCombo.SelectedIndex = (int)cfg.Receipt.Transport;
        ReceiptPortBox.Text = cfg.Receipt.PortName;
        ReceiptHostBox.Text = cfg.Receipt.Host;
        ReceiptTcpPortBox.Value = cfg.Receipt.TcpPort;
        ReceiptFeedBox.Value = cfg.Receipt.FeedLinesAfter;
        ReceiptCopiesBox.Value = cfg.Receipt.Copies;
        ReceiptAutoCutCheck.IsChecked = cfg.Receipt.AutoCut;
        if (string.IsNullOrWhiteSpace(ViewModel.PrinterName) && !string.IsNullOrWhiteSpace(cfg.Receipt.Name))
            ViewModel.PrinterName = cfg.Receipt.Name;
        UpdateReceiptTransportVisibility();

        LabelProtocolCombo.SelectedIndex = (int)cfg.Label.LabelProtocol;
        LabelTransportCombo.SelectedIndex = (int)cfg.Label.Transport;
        LabelPrinterCombo.Text = cfg.Label.Name;
        LabelPortBox.Text = cfg.Label.PortName;
        LabelHostBox.Text = cfg.Label.Host;
        LabelTcpPortBox.Value = cfg.Label.TcpPort;
        LabelDpiCombo.SelectedIndex = cfg.Label.Dpi >= 280 ? 1 : 0;
        SelectPresetItem(cfg.Label.LabelPreset);
        UpdateLabelTransportVisibility();

        DocPrinterCombo.Text = cfg.Document.Name;
        DocPaperCombo.SelectedIndex = (int)cfg.Document.PaperSize;
        DocCopiesBox.Value = cfg.Document.Copies;
        DocFallbackOpenCheck.IsChecked = cfg.SilentFallbackToOpenPdf;
    }

    private void SelectPresetItem(string presetCode)
    {
        for (int i = 0; i < LabelPresetCombo.Items.Count; i++)
        {
            if (LabelPresetCombo.Items[i] is ComboBoxItem ci &&
                string.Equals(ci.Tag as string, presetCode, StringComparison.OrdinalIgnoreCase))
            {
                LabelPresetCombo.SelectedIndex = i;
                return;
            }
        }
        LabelPresetCombo.SelectedIndex = 0;
    }

    private SimposPrinterConfig CollectConfigFromUi()
    {
        var cfg = _printService.Config;

        cfg.Receipt.Transport = (PrinterTransportMode)Math.Clamp(ReceiptTransportCombo.SelectedIndex, 0, 2);
        cfg.Receipt.Name = PrinterCombo.Text?.Trim() ?? string.Empty;
        cfg.Receipt.PortName = string.IsNullOrWhiteSpace(ReceiptPortBox.Text) ? "LPT1" : ReceiptPortBox.Text.Trim();
        cfg.Receipt.Host = ReceiptHostBox.Text?.Trim() ?? string.Empty;
        cfg.Receipt.TcpPort = double.IsNaN(ReceiptTcpPortBox.Value) ? 9100 : Math.Clamp((int)ReceiptTcpPortBox.Value, 1, 65535);
        cfg.Receipt.ReceiptColumns = ViewModel.SelectedPaperSizeIndex == 1 ? 32 : 40;
        cfg.Receipt.FeedLinesAfter = double.IsNaN(ReceiptFeedBox.Value) ? 2 : Math.Clamp((int)ReceiptFeedBox.Value, 0, 10);
        cfg.Receipt.Copies = double.IsNaN(ReceiptCopiesBox.Value) ? 1 : Math.Clamp((int)ReceiptCopiesBox.Value, 1, 5);
        cfg.Receipt.AutoCut = ReceiptAutoCutCheck.IsChecked == true;

        cfg.Label.LabelProtocol = (LabelProtocol)Math.Clamp(LabelProtocolCombo.SelectedIndex, 0, 2);
        cfg.Label.Transport = (PrinterTransportMode)Math.Clamp(LabelTransportCombo.SelectedIndex, 0, 2);
        cfg.Label.Name = LabelPrinterCombo.Text?.Trim() ?? string.Empty;
        cfg.Label.PortName = string.IsNullOrWhiteSpace(LabelPortBox.Text) ? "LPT1" : LabelPortBox.Text.Trim();
        cfg.Label.Host = LabelHostBox.Text?.Trim() ?? string.Empty;
        cfg.Label.TcpPort = double.IsNaN(LabelTcpPortBox.Value) ? 9100 : Math.Clamp((int)LabelTcpPortBox.Value, 1, 65535);
        cfg.Label.Dpi = LabelDpiCombo.SelectedIndex == 1 ? 300 : 203;
        ApplyLabelPreset((LabelPresetCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "a4_3x8", cfg.Label);

        cfg.Document.Name = DocPrinterCombo.Text?.Trim() ?? string.Empty;
        cfg.Document.PaperSize = (DocumentPaperSize)Math.Clamp(DocPaperCombo.SelectedIndex, 0, 3);
        cfg.Document.Copies = double.IsNaN(DocCopiesBox.Value) ? 1 : Math.Clamp((int)DocCopiesBox.Value, 1, 10);

        cfg.Drawer.UseReceiptPrinter = ViewModel.CashierPrinterUsb;
        cfg.Drawer.PortName = string.IsNullOrWhiteSpace(ViewModel.PortCashDrawer) ? "USB1" : ViewModel.PortCashDrawer.Trim();
        var code = TerminalSettings.ParseByteCsv(ViewModel.DrawerCodeCsv);
        if (code.Length > 0) cfg.Drawer.PulseCode = code;

        cfg.PrinterConfirm = ViewModel.PrinterConfirm;
        cfg.SilentFallbackToOpenPdf = DocFallbackOpenCheck.IsChecked == true;
        return cfg;
    }

    private static void ApplyLabelPreset(string code, PrinterProfile p)
    {
        p.LabelPreset = code;
        (p.LabelPaperMode, p.LabelWidthMm, p.LabelHeightMm, p.LabelColumns, p.LabelGapHMm, p.LabelGapVMm) = code switch
        {
            "a4_3x7" => ("a4", 70f, 42.4f, 3, 0f, 0f),
            "a4_4x10" => ("a4", 52.5f, 29.7f, 4, 0f, 0f),
            "roll_1c_58x40" => ("roll", 58f, 40f, 1, 0f, 2f),
            "roll_1c_50x30" => ("roll", 50f, 30f, 1, 0f, 2f),
            "roll_1c_40x30" => ("roll", 40f, 30f, 1, 0f, 2f),
            "roll_2c_40x30" => ("roll", 40f, 30f, 2, 2f, 2f),
            "roll_2c_35x22" => ("roll", 35f, 22f, 2, 2f, 2f),
            "roll_3c_33x15" => ("roll", 33f, 15f, 3, 2f, 2f),
            _ => ("a4", 70f, 37f, 3, 0f, 0f)
        };
    }

    private void OnReceiptTransportChanged(object sender, SelectionChangedEventArgs e) => UpdateReceiptTransportVisibility();
    private void OnLabelTransportChanged(object sender, SelectionChangedEventArgs e) => UpdateLabelTransportVisibility();
    private void OnLabelProtocolChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LabelTransportCombo is null) return;
        if (LabelProtocolCombo.SelectedIndex == 0)
            LabelTransportCombo.SelectedIndex = 0; // PDF Driver selalu lewat Windows Spooler
    }

    private void UpdateReceiptTransportVisibility()
    {
        if (PrinterCombo is null) return;
        int idx = ReceiptTransportCombo.SelectedIndex;
        PrinterCombo.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        ReceiptPortBox.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        ReceiptTcpGrid.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateLabelTransportVisibility()
    {
        if (LabelPrinterCombo is null) return;
        int idx = LabelTransportCombo.SelectedIndex;
        LabelPrinterCombo.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        LabelPortBox.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        LabelTcpGrid.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnTestReceiptClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ErrorMessage = string.Empty;
        ViewModel.InfoMessage = string.Empty;
        _printService.SaveConfig(CollectConfigFromUi());
        var res = await _printService.TestPrintAsync(PrinterRole.Receipt);
        if (res.Success) ViewModel.InfoMessage = "Test print struk berhasil dikirim!";
        else ViewModel.ErrorMessage = res.Error ?? "Test print struk gagal.";
    }

    private async void OnTestLabelClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ErrorMessage = string.Empty;
        ViewModel.InfoMessage = string.Empty;
        _printService.SaveConfig(CollectConfigFromUi());
        var res = await _printService.TestPrintAsync(PrinterRole.Label);
        if (res.Success) ViewModel.InfoMessage = "Test label berhasil dikirim!";
        else ViewModel.ErrorMessage = res.Error ?? "Test label gagal.";
    }

    private async void OnTestDocClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ErrorMessage = string.Empty;
        ViewModel.InfoMessage = string.Empty;
        _printService.SaveConfig(CollectConfigFromUi());
        var res = await _printService.TestPrintAsync(PrinterRole.Document);
        if (res.Success) ViewModel.InfoMessage = $"Printer dokumen siap: {_printService.Config.Document.GetTargetDisplay()}";
        else ViewModel.ErrorMessage = res.Error ?? "Printer dokumen tidak ditemukan.";
    }

    private async void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            var cfg = CollectConfigFromUi();
            _printService.SaveConfig(cfg);
            ViewModel.PrinterName = cfg.Receipt.Name;
            if (!await ViewModel.SaveAsync())
                args.Cancel = true;
        }
        finally
        {
            deferral.Complete();
        }
    }
}
