using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;
using Simpos.Printing;
using Simpos.Printing.Discovery;
using Simpos.Printing.Models;
using Simpos.Printing.Transports;

namespace FrontDesk.Infrastructure.Hardware;

/// <summary>
/// Adapter FrontDesk di atas shared library Simpos.Printing (multi-transport Spooler/COM/LPT/TCP 9100,
/// TSPL/ZPL, native Windows.Data.Pdf + GDI32, dan antrean cetak lokal non-blocking).
/// </summary>
public sealed class RawPrinterService : IHardwareBridgeService
{
    public ISimposPrintService PrintService { get; }

    public RawPrinterService(ISimposPrintService? printService = null)
    {
        PrintService = printService ?? new SimposPrintService();
    }

    public IReadOnlyList<string> GetInstalledPrinters() =>
        WindowsPrinterCatalog.GetInstalledPrinterNames();

    public string? GetDefaultPrinterName() =>
        WindowsPrinterCatalog.GetDefaultPrinterName();

    public bool PrintRawEscPos(string printerName, byte[] data, out string? error)
    {
        var cfgProfile = PrintService.Config.Receipt;
        if (!cfgProfile.Enabled)
        {
            error = null;
            return true;
        }

        var profile = cfgProfile.Clone();
        if (!string.IsNullOrWhiteSpace(printerName)
            && !string.Equals(printerName.Trim(), cfgProfile.Name?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            profile.Name = printerName.Trim();
            profile.Transport = PrinterTransportMode.WindowsSpooler;
        }

        var (ok, err) = RawTransports.SendAsync(profile, data, "SIMPOS FrontDesk Receipt").GetAwaiter().GetResult();
        if (!ok)
        {
            PrintService.Queue.Enqueue("Struk / Cetak Thermal", PrinterRole.Receipt, PrintJobKind.EscPosBytes, data, err);
        }
        error = err;
        return ok;
    }

    public bool OpenCashDrawer(TerminalSettings settings, out string? error)
    {
        var drawer = PrintService.Config.Drawer;
        if (!drawer.Enabled)
        {
            error = null;
            return true;
        }

        var code = drawer.PulseCode is { Length: > 0 }
            ? drawer.PulseCode
            : (settings.CashDrawerCode is { Length: > 0 } ? settings.CashDrawerCode : [27, 112, 0, 64, 240]);

        if (drawer.UseReceiptPrinter || settings.CashierPrinterUSB)
        {
            var profile = PrintService.Config.Receipt.Clone();
            if (string.IsNullOrWhiteSpace(profile.Name) && !string.IsNullOrWhiteSpace(settings.PrinterName))
                profile.Name = settings.PrinterName.Trim();
            var (ok, err) = RawTransports.SendAsync(profile, code, "SIMPOS Open Drawer").GetAwaiter().GetResult();
            error = err;
            return ok;
        }

        var port = !string.IsNullOrWhiteSpace(drawer.PortName) ? drawer.PortName : settings.PortCashDrawer;
        return RawTransports.SendViaDevicePort(port, code, out error, (uint)Math.Clamp(drawer.SerialBaudRate, 1200, 115200));
    }
}
