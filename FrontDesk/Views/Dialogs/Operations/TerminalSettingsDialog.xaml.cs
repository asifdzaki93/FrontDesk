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
        var storeSettings = App.GetService<ISessionState>().StoreSettings;
        ViewModel = new TerminalSettingsDialogViewModel(api, hardware, settings, storeSettings);
        _printService = App.GetService<ISimposPrintService>();
        DataContext = ViewModel;
        InitializeComponent();

        LoadPrinterProfiles();
        PopulateMonitors();

        DialogKeyboardHelper.WireSelectorBarShortcuts(
            this,
            SettingsSelectorBar,
            [PrinterTabPanel, LabelDocTabPanel, DrawerTabPanel, RulesTabPanel]);

        Opened += (_, _) => PrinterCombo.Focus(FocusState.Programmatic);
        Closed += (_, _) => ViewModel.Dispose();
    }

    private void PopulateMonitors()
    {
        try
        {
            var displays = Microsoft.UI.Windowing.DisplayArea.FindAll();
            if (displays.Count > 0)
            {
                ViewModel.MonitorOptions.Clear();
                for (int i = 0; i < displays.Count; i++)
                {
                    var d = displays[i];
                    var role = d.IsPrimary ? "Utama" : $"Sekunder {i + 1}";
                    ViewModel.MonitorOptions.Add($"Monitor {i + 1} ({role} • {d.WorkArea.Width}×{d.WorkArea.Height})");
                }
                ViewModel.SelectedDualDisplayMonitorIndex = Math.Clamp(ViewModel.SelectedDualDisplayMonitorIndex, 0, Math.Max(0, displays.Count - 1));
            }
        }
        catch { /* fallback default MonitorOptions */ }
    }

    private static int BaudToIndex(int baud) => baud switch
    {
        9600 => 0,
        19200 => 1,
        38400 => 2,
        57600 => 3,
        _ => 4
    };

    private static int IndexToBaud(int idx) => idx switch
    {
        0 => 9600,
        1 => 19200,
        2 => 38400,
        3 => 57600,
        _ => 115200
    };

    private void LoadPrinterProfiles()
    {
        _printService.ReloadConfig();
        var cfg = _printService.Config;

        ReceiptTransportCombo.SelectedIndex = (int)cfg.Receipt.Transport;
        ReceiptPortBox.Text = cfg.Receipt.PortName;
        ViewModel.SelectedReceiptBaudIndex = BaudToIndex(cfg.Receipt.SerialBaudRate);
        ReceiptHostBox.Text = cfg.Receipt.Host;
        ReceiptTcpPortBox.Value = cfg.Receipt.TcpPort;
        ReceiptFeedBox.Value = cfg.Receipt.FeedLinesAfter;
        ReceiptCopiesBox.Value = cfg.Receipt.Copies;
        ReceiptAutoCutCheck.IsChecked = cfg.Receipt.AutoCut;
        ViewModel.ReceiptEnabled = cfg.Receipt.Enabled;
        ViewModel.UseServerPrintBehavior = cfg.UseServerPrintBehavior;
        ViewModel.LocalAutoPrint = cfg.LocalAutoPrint;
        ViewModel.LocalPrintLogoOnReceipt = cfg.LocalPrintLogoOnReceipt;
        ViewModel.ScanBeepEnabled = cfg.ScanBeepEnabled;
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
        ViewModel.LabelCopiesDouble = Math.Clamp(cfg.Label.Copies, 1, 100);
        ViewModel.LabelShowStoreName = cfg.Label.LabelShowStoreName;
        ViewModel.LabelShowName = cfg.Label.LabelShowName;
        ViewModel.LabelShowPrice = cfg.Label.LabelShowPrice;
        ViewModel.LabelShowUnit = cfg.Label.LabelShowUnit;
        ViewModel.LabelShowPlu = cfg.Label.LabelShowPlu;
        ViewModel.LabelShowRackCode = cfg.Label.LabelShowRackCode;
        SelectPresetItem(cfg.Label.LabelPreset);
        UpdateLabelTransportVisibility();

        DocPrinterCombo.Text = cfg.Document.Name;
        DocPaperCombo.SelectedIndex = (int)cfg.Document.PaperSize;
        DocCopiesBox.Value = cfg.Document.Copies;
        DocFallbackOpenCheck.IsChecked = cfg.SilentFallbackToOpenPdf;

        ViewModel.DrawerEnabled = cfg.Drawer.Enabled;
        ViewModel.DrawerAutoOpenOnCash = cfg.Drawer.AutoOpenOnCash;
        ViewModel.SelectedDrawerBaudIndex = BaudToIndex(cfg.Drawer.SerialBaudRate);
        ViewModel.VfdEnabled = cfg.Vfd.Enabled;
        ViewModel.VfdPortName = cfg.Vfd.PortName;
        ViewModel.SelectedVfdBaudIndex = BaudToIndex(cfg.Vfd.BaudRate);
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

        cfg.Receipt.Enabled = ViewModel.ReceiptEnabled;
        cfg.Receipt.Transport = (PrinterTransportMode)Math.Clamp(ReceiptTransportCombo.SelectedIndex, 0, 2);
        cfg.Receipt.Name = PrinterCombo.Text?.Trim() ?? string.Empty;
        cfg.Receipt.PortName = string.IsNullOrWhiteSpace(ReceiptPortBox.Text) ? "LPT1" : ReceiptPortBox.Text.Trim();
        cfg.Receipt.SerialBaudRate = IndexToBaud(ViewModel.SelectedReceiptBaudIndex);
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
        cfg.Label.Copies = double.IsNaN(ViewModel.LabelCopiesDouble) ? 1 : Math.Clamp((int)Math.Round(ViewModel.LabelCopiesDouble), 1, 100);
        cfg.Label.LabelShowStoreName = ViewModel.LabelShowStoreName;
        cfg.Label.LabelShowName = ViewModel.LabelShowName;
        cfg.Label.LabelShowPrice = ViewModel.LabelShowPrice;
        cfg.Label.LabelShowUnit = ViewModel.LabelShowUnit;
        cfg.Label.LabelShowPlu = ViewModel.LabelShowPlu;
        cfg.Label.LabelShowRackCode = ViewModel.LabelShowRackCode;
        ApplyLabelPreset((LabelPresetCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "a4_3x8", cfg.Label);

        cfg.Document.Name = DocPrinterCombo.Text?.Trim() ?? string.Empty;
        cfg.Document.PaperSize = (DocumentPaperSize)Math.Clamp(DocPaperCombo.SelectedIndex, 0, 3);
        cfg.Document.Copies = double.IsNaN(DocCopiesBox.Value) ? 1 : Math.Clamp((int)DocCopiesBox.Value, 1, 10);

        cfg.Drawer.Enabled = ViewModel.DrawerEnabled;
        cfg.Drawer.AutoOpenOnCash = ViewModel.DrawerAutoOpenOnCash;
        cfg.Drawer.UseReceiptPrinter = ViewModel.CashierPrinterUsb;
        cfg.Drawer.PortName = string.IsNullOrWhiteSpace(ViewModel.PortCashDrawer) ? "USB1" : ViewModel.PortCashDrawer.Trim();
        cfg.Drawer.SerialBaudRate = IndexToBaud(ViewModel.SelectedDrawerBaudIndex);
        var code = TerminalSettings.ParseByteCsv(ViewModel.DrawerCodeCsv);
        if (code.Length > 0) cfg.Drawer.PulseCode = code;

        cfg.Vfd.Enabled = ViewModel.VfdEnabled;
        cfg.Vfd.PortName = string.IsNullOrWhiteSpace(ViewModel.VfdPortName) ? "COM2" : ViewModel.VfdPortName.Trim();
        cfg.Vfd.BaudRate = IndexToBaud(ViewModel.SelectedVfdBaudIndex);

        cfg.UseServerPrintBehavior = ViewModel.UseServerPrintBehavior;
        cfg.LocalAutoPrint = ViewModel.LocalAutoPrint;
        cfg.LocalPrintLogoOnReceipt = ViewModel.LocalPrintLogoOnReceipt;
        cfg.ScanBeepEnabled = ViewModel.ScanBeepEnabled;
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
        ReceiptPortGrid.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        ReceiptTcpGrid.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnTestVfdClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ErrorMessage = string.Empty;
        ViewModel.InfoMessage = string.Empty;
        _printService.SaveConfig(CollectConfigFromUi());
        var (ok, err) = await _printService.SendVfdMessageAsync("SELAMAT DATANG", "SIMPOS FRONTDESK OK");
        if (ok) ViewModel.InfoMessage = "Pesan uji coba terkirim ke VFD Pole Display!";
        else ViewModel.ErrorMessage = err ?? "Gagal mengirim pesan ke VFD Pole Display.";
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
