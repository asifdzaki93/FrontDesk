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
            PortCashDrawer={s.PortCashDrawer}
            CashDrawerCode={string.Join(",", s.CashDrawerCode)}
            AKTIF_FAKTUR_MINI={(s.ReceiptColumns <= 32 ? 1 : 0)}

            [FrontDesk]
            ApiBaseUrl={s.ApiBaseUrl}
            PrinterName={s.PrinterName}
            ReceiptColumns={s.ReceiptColumns}
            TouchMode={(s.TouchMode ? 1 : 0)}
            DisplayScale={s.DisplayScale}
            """;

        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, content);
        File.Move(tempPath, path, overwrite: true);
    }
}
