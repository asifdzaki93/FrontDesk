using System.Globalization;
using System.Text;
using FrontDesk.Core.Models;

namespace FrontDesk.Core.Logic;

/// <summary>
/// Formatter struk thermal 40 kolom (80mm) dan 32 kolom (58mm) identik layout KASIR.exe (FrmBayarPenjualan & FrmZSetoranKasir).
/// </summary>
public static class ReceiptFormatter
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");

    public static string FormatSalesReceiptText(ReceiptData r, int columns = 40)
    {
        int w = columns <= 34 ? 32 : 40;
        string sep = new('-', w);
        var sb = new StringBuilder();

        void Center(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var t = text.Trim();
            if (t.Length >= w) { sb.AppendLine(t[..w]); return; }
            int pad = (w - t.Length) / 2;
            sb.AppendLine(new string(' ', pad) + t);
        }

        void Pair(string label, string value)
        {
            int space = Math.Max(1, w - label.Length - value.Length);
            sb.AppendLine(label + new string(' ', space) + value);
        }

        string Money(decimal v) => v.ToString("N0", Id);

        Center(r.StoreName);
        Center(r.StoreAddress);
        if (!string.IsNullOrWhiteSpace(r.StorePhone)) Center($"Tlp. {r.StorePhone}");
        Center(r.Header1);
        Center(r.Header2);
        Center(r.Header3);
        sb.AppendLine(sep);
        sb.AppendLine($"No.Faktur : {r.Notrans}");
        sb.AppendLine($"Tanggal   : {r.Tanggal}");
        sb.AppendLine($"Kasir     : {r.Kasir}");
        if (!string.IsNullOrWhiteSpace(r.Member) && !r.Member.Equals("Tunai", StringComparison.OrdinalIgnoreCase))
            sb.AppendLine($"Member    : {r.Member}");
        sb.AppendLine(sep);

        foreach (var it in r.Items)
        {
            string nm = it.Nama.Length > w ? it.Nama[..w] : it.Nama;
            sb.AppendLine(nm);
            string left = $"  {it.Qty:0.##} {it.Satuan} x {Money(it.Harga)}";
            string right = Money(it.Subtotal);
            Pair(left, right);
            if (it.Diskon > 0m)
                Pair("  Potongan", $"-{Money(it.Diskon)}");
        }

        sb.AppendLine(sep);
        Pair($"Item: {r.Items.Count}  Qty: {r.Items.Sum(x => x.Qty):0.##}", "");
        Pair("Total", Money(r.Subtotal));
        if (r.Diskon > 0m) Pair("Diskon", $"-{Money(r.Diskon)}");
        if (r.Potongan > 0m) Pair("Potongan", $"-{Money(r.Potongan)}");
        if (r.PpnNominal > 0m) Pair(r.PpnPersen > 0m ? $"PPN ({r.PpnPersen:0.##}%)" : "PPN", Money(r.PpnNominal));
        if (r.BiayaLain > 0m) Pair("Biaya Lain", Money(r.BiayaLain));
        if (r.AdminKartuNilai > 0m) Pair("Biaya Admin", Money(r.AdminKartuNilai));
        Pair("Grand Total", Money(r.GrandTotal));
        sb.AppendLine(sep);

        if (r.Dibayar > 0m) Pair("Bayar Tunai", Money(r.Dibayar));
        if (r.NilaiVoucher > 0m) Pair("Voucher", Money(r.NilaiVoucher));
        if (r.NilaiPoin > 0m) Pair("Poin", Money(r.NilaiPoin));
        if (r.NilaiKartu > 0m)
        {
            Pair(string.IsNullOrWhiteSpace(r.JenisKartu) ? "Kartu" : r.JenisKartu, Money(r.NilaiKartu));
            if (!string.IsNullOrWhiteSpace(r.NoRefBank)) Pair("No. Ref", r.NoRefBank);
        }
        if (r.TotalKredit > 0m)
        {
            Pair("Tagihan Kredit", Money(r.TotalKredit));
            if (!string.IsNullOrWhiteSpace(r.TglJatuhTempo)) Pair("Jatuh Tempo", r.TglJatuhTempo);
        }
        else
        {
            Pair("Kembali", Money(r.Kembalian));
        }

        if (r.TotalHemat > 0m)
        {
            sb.AppendLine(sep);
            Center($"ANDA HEMAT Rp. {Money(r.TotalHemat)}");
        }

        if (r.PoinDidapat > 0 || r.TotalPoinMember > 0)
        {
            sb.AppendLine(sep);
            if (r.PoinDidapat > 0) Pair("Anda mendapatkan", $"{r.PoinDidapat} poin");
            Pair("Total Poin Anda", $"{r.TotalPoinMember} poin");
        }

        sb.AppendLine(sep);
        Center(r.Footer1);
        Center(r.Footer2);
        Center(r.Footer3);

        // Slip Promo Voucher otomatis (identik FrmBayarPenjualan)
        if (!string.IsNullOrWhiteSpace(r.PromoVoucherKode))
        {
            sb.AppendLine();
            sb.AppendLine(sep);
            Center("Selamat!!! Anda Mendapatkan");
            Center("VOUCHER DISKON");
            Center($"Rp. {Money(r.PromoVoucherNilai)}");
            Pair("Kode Voucher", r.PromoVoucherKode);
            if (!string.IsNullOrWhiteSpace(r.PromoVoucherAkhir))
                Pair("Berlaku s/d", r.PromoVoucherAkhir);
            if (!string.IsNullOrWhiteSpace(r.PromoVoucherKet1))
                Center(r.PromoVoucherKet1);
            sb.AppendLine(sep);
        }

        return sb.ToString();
    }

    public static string FormatSetoranReceiptText(
        string storeName,
        string kasir,
        SetoranSummaryDto summary,
        IEnumerable<DenominationRow> tunaiRows,
        IEnumerable<DenominationRow> keluarRows,
        SetoranCalcResult calc,
        string catatan,
        int columns = 40)
    {
        int w = columns <= 34 ? 32 : 40;
        string sep = new('-', w);
        var sb = new StringBuilder();
        string Money(decimal v) => v.ToString("N0", Id);

        void Pair(string label, string value)
        {
            int space = Math.Max(1, w - label.Length - value.Length);
            sb.AppendLine(label + new string(' ', space) + value);
        }

        sb.AppendLine("LAPORAN KASIR");
        sb.AppendLine(storeName);
        sb.AppendLine($"No.Setor  : {summary.Notrans}");
        sb.AppendLine($"Kasir     : {kasir}");
        sb.AppendLine($"Tanggal   : {DateTime.Now:dd/MM/yyyy HH:mm}");
        sb.AppendLine(sep);
        sb.AppendLine("Setoran Kasir [Cash Drawer]");
        foreach (var d in tunaiRows.Where(x => x.Jml > 0))
            Pair($"  {Money(d.Nominal)} x {d.Jml}", Money(d.Subtotal));
        Pair("Total Setoran", Money(calc.TotalTunaiFisik));

        var expList = keluarRows.Where(x => x.Jml > 0 && x.Nominal > 0m).ToList();
        if (expList.Count > 0)
        {
            sb.AppendLine(sep);
            sb.AppendLine("Pengeluaran Kasir");
            foreach (var e in expList)
                Pair($"  {(string.IsNullOrWhiteSpace(e.Keterangan) ? "Keluar" : e.Keterangan)}", Money(e.Subtotal));
            Pair("Total Pengeluaran", Money(calc.TotalPengeluaran));
        }

        sb.AppendLine(sep);
        Pair("Modal Awal", Money(summary.SaldoAwal));
        Pair("Trans Brg", Money(summary.TotalTrans));
        Pair("Retur Jual", Money(summary.TotalRetur));
        Pair("Pengeluaran", Money(calc.TotalPengeluaran));
        Pair("Target Laci", Money(calc.ExpectedDrawer));
        Pair("Uang Fisik", Money(calc.TotalUangSetoran));
        Pair("Selisih", Money(calc.Selisih));
        sb.AppendLine(sep);
        Pair("Penjualan Kredit", Money(summary.TotalKredit));
        Pair("Penukaran Voucher", Money(summary.TotalVoucher));
        Pair("Kartu Kredit", Money(summary.TotalKartuKredit));
        Pair("Debet", Money(summary.TotalDebet));
        Pair("Penukaran Poin", Money(summary.TotalPoin));
        if (!string.IsNullOrWhiteSpace(catatan))
        {
            sb.AppendLine(sep);
            sb.AppendLine($"Catatan: {catatan}");
        }
        sb.AppendLine(sep);
        return sb.ToString();
    }

    public static string SanitizeForAsciiEscPos(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var replaced = input
            .Replace("×", "x")
            .Replace("—", "-")
            .Replace("–", "-")
            .Replace("•", "*")
            .Replace("·", "*")
            .Replace("“", "\"")
            .Replace("”", "\"")
            .Replace("‘", "'")
            .Replace("’", "'")
            .Replace("…", "...");

        var normalized = replaced.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (char c in normalized)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark)
                continue;
            sb.Append(c <= 0x7F ? c : ' ');
        }
        return sb.ToString();
    }

    public static byte[] BuildEscPosBytes(string plainText, bool cutPaper = true, byte[]? cashDrawerPulse = null)
    {
        var bytes = new List<byte>();
        bytes.AddRange([0x1B, 0x40]); // ESC @ Initialize printer
        if (cashDrawerPulse is { Length: > 0 })
            bytes.AddRange(cashDrawerPulse);
        var sanitized = SanitizeForAsciiEscPos(plainText);
        bytes.AddRange(Encoding.ASCII.GetBytes(sanitized));
        bytes.AddRange([0x0A, 0x0A, 0x0A]); // Feed 3 lines
        if (cutPaper)
            bytes.AddRange([0x1D, 0x56, 0x42, 0x00]); // GS V 66 0 Partial cut
        return [.. bytes];
    }

    private static string BuildSimpleReceipt(
        string storeName,
        string docTitle,
        IEnumerable<(string Label, string Value)> headers,
        IEnumerable<string> bodyLines,
        IEnumerable<(string Label, string Value)>? totals = null,
        string? footer = null,
        int columns = 40)
    {
        int w = columns <= 34 ? 32 : 40;
        string sep = new('-', w);
        var sb = new StringBuilder();
        void Center(string? t)
        {
            if (string.IsNullOrWhiteSpace(t)) return;
            var s = t.Trim();
            if (s.Length >= w) { sb.AppendLine(s[..w]); return; }
            sb.AppendLine(new string(' ', (w - s.Length) / 2) + s);
        }
        void Pair(string l, string v)
        {
            int sp = Math.Max(1, w - l.Length - v.Length);
            sb.AppendLine(l + new string(' ', sp) + v);
        }

        Center(storeName);
        Center(docTitle);
        sb.AppendLine(sep);
        foreach (var (l, v) in headers)
            sb.AppendLine($"{l,-10}: {v}");
        sb.AppendLine(sep);
        foreach (var line in bodyLines)
            sb.AppendLine(line.Length > w ? line[..w] : line);
        if (totals is not null)
        {
            sb.AppendLine(sep);
            foreach (var (l, v) in totals)
                Pair(l, v);
        }
        sb.AppendLine(sep);
        if (!string.IsNullOrWhiteSpace(footer))
            Center(footer);
        return sb.ToString();
    }

    public static string FormatReturnReceiptText(
        string storeName, string noRetur, string refNota, string metode, string kasir,
        IEnumerable<(string Nama, decimal Qty, decimal Harga)> items, decimal total, string? ket, int columns = 40)
    {
        var body = items.SelectMany(x => new[]
        {
            x.Nama,
            $"  {x.Qty:0.##} x Rp {x.Harga.ToString("N0", Id)} = Rp {(x.Qty * x.Harga).ToString("N0", Id)}"
        });
        return BuildSimpleReceipt(
            storeName, "BUKTI RETUR PENJUALAN",
            [("No.Retur", noRetur), ("Ref.Nota", refNota), ("Tanggal", DateTime.Now.ToString("dd/MM/yyyy HH:mm")), ("Kasir", kasir), ("Metode", metode)],
            body,
            [("TOTAL RETUR", $"Rp {total.ToString("N0", Id)}")],
            string.IsNullOrWhiteSpace(ket) ? "Terima Kasih" : ket, columns);
    }

    public static string FormatInstallmentReceiptText(
        string storeName, string pelanggan, string caraBayar, string? noRef,
        IEnumerable<(string Notrans, int Termin, decimal Bayar, decimal Pot, decimal Denda)> lines, int columns = 40)
    {
        decimal total = lines.Sum(x => x.Bayar + x.Denda - x.Pot);
        var body = lines.Select(x => $"{x.Notrans} (#{x.Termin}) : Rp {x.Bayar.ToString("N0", Id)}"
            + (x.Pot > 0 ? $" [Pot -{x.Pot:N0}]" : "")
            + (x.Denda > 0 ? $" [Denda +{x.Denda:N0}]" : ""));
        var hdr = new List<(string, string)> { ("Tanggal", DateTime.Now.ToString("dd/MM/yyyy HH:mm")), ("Pelanggan", pelanggan), ("Metode", caraBayar) };
        if (!string.IsNullOrWhiteSpace(noRef)) hdr.Add(("No.Ref", noRef));
        return BuildSimpleReceipt(
            storeName, "BUKTI PEMBAYARAN CICILAN", hdr, body,
            [("TOTAL BAYAR", $"Rp {total.ToString("N0", Id)}")], "Simpan sebagai bukti sah", columns);
    }

    public static string FormatPointRedeemReceiptText(
        string storeName, string notrans, string member, int totalPoin, string? voucherInfo,
        IEnumerable<(string Nama, decimal Qty, int Poin)> items, int columns = 40)
    {
        var body = items.Select(x => $"{x.Nama} ({x.Qty:0.##}) - {x.Poin * x.Qty:0} poin").ToList();
        if (!string.IsNullOrWhiteSpace(voucherInfo)) body.Add(voucherInfo);
        return BuildSimpleReceipt(
            storeName, "BUKTI PENUKARAN POIN",
            [("No.Trans", notrans), ("Tanggal", DateTime.Now.ToString("dd/MM/yyyy HH:mm")), ("Member", member)],
            body,
            [("TOTAL POIN", $"{totalPoin} poin")], "Terima Kasih", columns);
    }

    public static string FormatGiftReceiptText(
        string storeName, string notrans, string member, string ket,
        IEnumerable<(string Nama, decimal Qty)> items, int columns = 40)
    {
        var body = items.Select(x => $"{x.Nama} x {x.Qty:0.##}");
        return BuildSimpleReceipt(
            storeName, "BUKTI PEMBERIAN HADIAH",
            [("No.Trans", notrans), ("Tanggal", DateTime.Now.ToString("dd/MM/yyyy HH:mm")), ("Member", member), ("Ket", ket)],
            body, null, "Selamat Menikmati", columns);
    }

    public static string FormatServiceReceiptText(
        string storeName, string docTitle, string notrans, string pelanggan, string layanan,
        decimal biaya, decimal dp, string status, string ket, int columns = 40)
    {
        return BuildSimpleReceipt(
            storeName, docTitle,
            [("No.Order", notrans), ("Tanggal", DateTime.Now.ToString("dd/MM/yyyy HH:mm")), ("Pelanggan", pelanggan), ("Status", status)],
            [$"Layanan: {layanan}", string.IsNullOrWhiteSpace(ket) ? "-" : ket],
            [("BIAYA", $"Rp {biaya.ToString("N0", Id)}"), ("DP/BAYAR", $"Rp {dp.ToString("N0", Id)}"), ("SISA", $"Rp {Math.Max(0m, biaya - dp).ToString("N0", Id)}")],
            "Harap bawa bukti ini saat pengambilan", columns);
    }

    public static string FormatPendingOrderText(
        string storeName,
        string notrans,
        string pelanggan,
        IEnumerable<(string Nama, decimal Qty, string Sat, decimal Harga, decimal Diskon)> items,
        int columns = 40,
        string? storeAddress = null,
        string? storePhone = null,
        string? caraBayar = null)
    {
        int w = columns <= 34 ? 32 : 40;
        string sep = new('-', w);
        var sb = new StringBuilder();
        var itemList = items.ToList();

        void Center(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var t = text.Trim();
            if (t.Length >= w) { sb.AppendLine(t[..w]); return; }
            int pad = (w - t.Length) / 2;
            sb.AppendLine(new string(' ', pad) + t);
        }

        void Pair(string label, string value)
        {
            int space = Math.Max(1, w - label.Length - value.Length);
            sb.AppendLine(label + new string(' ', space) + value);
        }

        string Money(decimal v) => v.ToString("N0", Id);

        Center(storeName);
        Center(storeAddress);
        if (!string.IsNullOrWhiteSpace(storePhone)) Center($"Tlp. {storePhone}");
        Center("ORDER PENDING (BELUM BAYAR)");
        sb.AppendLine(sep);
        sb.AppendLine($"No.Pending: {notrans}");
        sb.AppendLine($"Tanggal   : {DateTime.Now:dd/MM/yyyy HH:mm}");
        sb.AppendLine($"Pelanggan : {(string.IsNullOrWhiteSpace(pelanggan) ? "Tunai" : pelanggan)}");
        if (!string.IsNullOrWhiteSpace(caraBayar))
            sb.AppendLine($"Cara Bayar: {caraBayar}");
        sb.AppendLine(sep);

        decimal estTotal = 0m;
        decimal totalDisc = 0m;
        foreach (var it in itemList)
        {
            decimal lineSub = Math.Max(0m, (it.Qty * it.Harga) - it.Diskon);
            estTotal += lineSub;
            totalDisc += it.Diskon;

            string nm = it.Nama.Length > w ? it.Nama[..w] : it.Nama;
            sb.AppendLine(nm);
            Pair($"  {it.Qty:0.##} {it.Sat} x {Money(it.Harga)}", Money(lineSub));
            if (it.Diskon > 0m)
                Pair("  Potongan", $"-{Money(it.Diskon)}");
        }

        sb.AppendLine(sep);
        Pair($"Item: {itemList.Count}  Qty: {itemList.Sum(x => x.Qty):0.##}", "");
        if (totalDisc > 0m)
            Pair("Total Diskon", $"-{Money(totalDisc)}");
        Pair("EST. TOTAL", Money(estTotal));
        sb.AppendLine(sep);
        Center("Bukan bukti pembayaran");
        Center("Silakan lanjutkan di kasir");
        return sb.ToString();
    }

    public static string FormatPendingOrderText(
        string storeName,
        string notrans,
        string pelanggan,
        IEnumerable<(string Nama, decimal Qty, string Sat, decimal Harga)> items,
        int columns = 40) =>
        FormatPendingOrderText(
            storeName,
            notrans,
            pelanggan,
            items.Select(x => (x.Nama, x.Qty, x.Sat, x.Harga, 0m)),
            columns);

    public static string FormatPettyCashReceiptText(
        string storeName, string notrans, string kelompok, string jenis, decimal nominal, string ket, string? noInv, int columns = 40)
    {
        var hdr = new List<(string, string)> { ("No.Kas", notrans), ("Tanggal", DateTime.Now.ToString("dd/MM/yyyy HH:mm")), ("Kelompok", kelompok), ("Jenis", jenis) };
        if (!string.IsNullOrWhiteSpace(noInv)) hdr.Add(("No.Inv", noInv));
        return BuildSimpleReceipt(
            storeName, "BUKTI KAS KECIL", hdr,
            [string.IsNullOrWhiteSpace(ket) ? "-" : ket],
            [("NOMINAL", $"Rp {nominal.ToString("N0", Id)}")], "SIMPOS Cash", columns);
    }

    public static string FormatInternalUsageText(
        string storeName, string notrans, string ket, IEnumerable<(string Kode, string Nama, decimal Qty)> items, int columns = 40)
    {
        return BuildSimpleReceipt(
            storeName, "BUKTI PEMAKAIAN INTERNAL",
            [("No.Trans", notrans), ("Tanggal", DateTime.Now.ToString("dd/MM/yyyy HH:mm")), ("Ket", ket)],
            items.Select(x => $"{x.Kode} {x.Nama} x {x.Qty:0.##}"),
            null, "Pemakaian Operasional Toko", columns);
    }
}

