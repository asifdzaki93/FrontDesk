using FrontDesk.Core.Models;

namespace FrontDesk.Infrastructure.Config;

public static class TerminalSettingIniReader
{
    public const string AppDataFolderName = "SimposFrontDesk";

    public static string GetUserConfigPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, AppDataFolderName, "Setting.ini");
    }

    public static TerminalSettings Load(string? iniPath = null)
    {
        var settings = new TerminalSettings();
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(iniPath))
            candidates.Add(iniPath);

        // Prioritaskan konfigurasi user (%LocalAppData%\SimposFrontDesk\Setting.ini) sesuai Windows best practice,
        // lalu fallback ke direktori instalasi untuk migrasi awal.
        candidates.Add(GetUserConfigPath());
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "Setting.ini"));
        candidates.Add(Path.Combine(Directory.GetCurrentDirectory(), "Setting.ini"));
        candidates.Add(@"d:\Program Files (x86)\Software Kasir\Setting.ini");
        candidates.Add(@"c:\Program Files (x86)\Software Kasir\Setting.ini");

        var found = candidates.FirstOrDefault(File.Exists);
        if (found is null)
            return settings;

        string? section = null;
        foreach (var rawLine in File.ReadAllLines(found))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith(';') || line.StartsWith('#'))
                continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                continue;
            }
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;

            var key = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim();

            if (string.Equals(section, "Company", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("LastUser", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(val))
                    settings.LastUser = val;
            }
            else if (string.Equals(section, "Application", StringComparison.OrdinalIgnoreCase))
            {
                switch (key)
                {
                    case "TambahJmlBrgSama": settings.TambahJmlBrgSama = val == "1"; break;
                    case "CashierPrinterUSB": settings.CashierPrinterUSB = val == "1"; break;
                    case "PrinterConfirm": settings.PrinterConfirm = val == "1"; break;
                    case "AlertRetur": settings.AlertRetur = val == "1"; break;
                    case "HargaLbhRendah": settings.HargaLbhRendah = val == "1"; break;
                    case "LAYAR": settings.DualScreenEnabled = val == "1"; break;
                    case "ImagePreview": settings.ImagePreview = val != "0"; break;
                    case "ImageTimer":
                        if (int.TryParse(val, out int sec) && sec >= 1)
                            settings.ImageTimerSeconds = Math.Clamp(sec, 1, 60);
                        break;
                    case "PortCashDrawer":
                        if (!string.IsNullOrEmpty(val)) settings.PortCashDrawer = val;
                        break;
                    case "CashDrawerCode":
                        var parsed = ParseByteCsv(val);
                        if (parsed.Length > 0) settings.CashDrawerCode = parsed;
                        break;
                    case "AKTIF_FAKTUR_MINI":
                        if (val == "1") settings.ReceiptColumns = 32;
                        break;
                }
            }
            else if (string.Equals(section, "FrontDesk", StringComparison.OrdinalIgnoreCase))
            {
                switch (key)
                {
                    case "ApiBaseUrl":
                        if (!string.IsNullOrEmpty(val)) settings.ApiBaseUrl = val.TrimEnd('/');
                        break;
                    case "PrinterName":
                        if (!string.IsNullOrEmpty(val)) settings.PrinterName = val;
                        break;
                    case "ReceiptColumns":
                        if (int.TryParse(val, out int cols) && cols is 32 or 40) settings.ReceiptColumns = cols;
                        break;
                    case "TouchMode":
                        settings.TouchMode = val == "1";
                        break;
                    case "DisplayScale":
                        if (Enum.TryParse<PosDisplayScale>(val, ignoreCase: true, out var parsedScale))
                            settings.DisplayScale = parsedScale;
                        break;
                    case "DualDisplayMonitorIndex":
                        if (int.TryParse(val, out int monIdx) && monIdx >= 0)
                            settings.DualDisplayMonitorIndex = monIdx;
                        break;
                    case "DualDisplayFollowServer":
                        settings.DualDisplayFollowServer = val != "0";
                        break;
                    case "ScanBeepEnabled":
                        settings.ScanBeepEnabled = val != "0";
                        break;
                    case "UseServerPrintBehavior":
                        settings.UseServerPrintBehavior = val != "0";
                        break;
                    case "LocalAutoPrint":
                        settings.LocalAutoPrint = val != "0";
                        break;
                    case "LocalPrintLogoOnReceipt":
                        settings.LocalPrintLogoOnReceipt = val == "1";
                        break;
                    case "ReceiptEnabled":
                        settings.ReceiptEnabled = val != "0";
                        break;
                    case "DrawerEnabled":
                        settings.DrawerEnabled = val != "0";
                        break;
                    case "DrawerAutoOpenOnCash":
                        settings.DrawerAutoOpenOnCash = val != "0";
                        break;
                }
            }
        }

        return settings;
    }

    public static byte[] ParseByteCsv(string csv)
    {
        var list = new List<byte>();
        foreach (var part in (csv ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (byte.TryParse(part.Trim(), out byte b))
                list.Add(b);
        }
        return [.. list];
    }

    public static void SaveLocal(TerminalSettings s, string? targetPath = null)
    {
        var path = string.IsNullOrWhiteSpace(targetPath) ? GetUserConfigPath() : targetPath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var content = $"""
            [Company]
            LastUser={s.LastUser}

            [Application]
            TambahJmlBrgSama={(s.TambahJmlBrgSama ? 1 : 0)}
            CashierPrinterUSB={(s.CashierPrinterUSB ? 1 : 0)}
            PrinterConfirm={(s.PrinterConfirm ? 1 : 0)}
            AlertRetur={(s.AlertRetur ? 1 : 0)}
            HargaLbhRendah={(s.HargaLbhRendah ? 1 : 0)}
            LAYAR={(s.DualScreenEnabled ? 1 : 0)}
            ImagePreview={(s.ImagePreview ? 1 : 0)}
            ImageTimer={Math.Clamp(s.ImageTimerSeconds, 1, 60)}
            PortCashDrawer={s.PortCashDrawer}
            CashDrawerCode={string.Join(",", s.CashDrawerCode)}
            AKTIF_FAKTUR_MINI={(s.ReceiptColumns <= 32 ? 1 : 0)}

            [FrontDesk]
            ApiBaseUrl={s.ApiBaseUrl}
            PrinterName={s.PrinterName}
            ReceiptColumns={s.ReceiptColumns}
            TouchMode={(s.TouchMode ? 1 : 0)}
            DisplayScale={s.DisplayScale}
            DualDisplayMonitorIndex={s.DualDisplayMonitorIndex}
            DualDisplayFollowServer={(s.DualDisplayFollowServer ? 1 : 0)}
            ScanBeepEnabled={(s.ScanBeepEnabled ? 1 : 0)}
            UseServerPrintBehavior={(s.UseServerPrintBehavior ? 1 : 0)}
            LocalAutoPrint={(s.LocalAutoPrint ? 1 : 0)}
            LocalPrintLogoOnReceipt={(s.LocalPrintLogoOnReceipt ? 1 : 0)}
            ReceiptEnabled={(s.ReceiptEnabled ? 1 : 0)}
            DrawerEnabled={(s.DrawerEnabled ? 1 : 0)}
            DrawerAutoOpenOnCash={(s.DrawerAutoOpenOnCash ? 1 : 0)}
            """;

        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, content);
        File.Move(tempPath, path, overwrite: true);
    }
}
